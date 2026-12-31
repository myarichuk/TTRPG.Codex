// The code editor over a script's text box (Monaco, in lib/monaco). The text box stays the form's field: the editor writes into it and raises its change event, so
// without the editor (a phone, which Monaco does not support, or a failed load) the box itself is there and everything still works.
const VS = '/lib/monaco/vs';
const FONT = 'ui-monospace, "Cascadia Mono", Consolas, monospace';
let loading, serial = 0;

const usable = () => matchMedia('(pointer: fine) and (min-width: 768px)').matches;

const script = src => new Promise((ok, fail) => {
    const tag = document.createElement('script');
    tag.src = src;
    tag.onload = ok;
    tag.onerror = () => fail(new Error(src));
    document.head.append(tag);
});

async function start() {
    // The editor's own words come in Russian too; its Hebrew does not exist, so those readers get English menus.
    if (document.documentElement.lang.startsWith('ru')) await script(`${VS}/nls/lang/ru.js`);
    await script(`${VS}/loader.js`);
    window.require.config({ paths: { vs: VS } });
    await new Promise((ok, fail) => window.require(['vs/editor/editor.main'], ok, fail));
    const js = monaco.typescript.javascriptDefaults;
    js.setCompilerOptions({ target: monaco.typescript.ScriptTarget.ES2020, module: monaco.typescript.ModuleKind.ESNext, lib: ['es2020'], allowJs: true, checkJs: true, allowNonTsExtensions: true });
    js.setDiagnosticsOptions({ noSuggestionDiagnostics: true });
    theme();
    new MutationObserver(theme).observe(document.documentElement, { attributeFilter: ['data-theme'] });
    return monaco;
}

const load = () => loading ??= start().catch(error => { loading = undefined; throw error; });

function theme() {
    const css = getComputedStyle(document.documentElement);
    const color = name => css.getPropertyValue(name).trim();
    monaco.editor.defineTheme('codex', {
        base: document.documentElement.getAttribute('data-theme') === 'light' ? 'vs' : 'vs-dark', inherit: true, rules: [],
        colors: {
            'editor.background': color('--surface'), 'editor.foreground': color('--text'), 'editorLineNumber.foreground': color('--text-3'), 'editorCursor.foreground': color('--accent'),
            'editorWidget.background': color('--surface-2'), 'editorWidget.border': color('--border'), 'menu.background': color('--surface-2'), 'menu.foreground': color('--text'),
            'menu.border': color('--border'), 'menu.selectionBackground': color('--surface-3'), 'menu.selectionForeground': color('--text'), 'focusBorder': color('--accent')
        }
    });
    monaco.editor.setTheme('codex');
}

// A new function with its type above it, which is what makes the names inside it known.
let snippets;
function offer(functions) {
    snippets?.dispose();
    snippets = monaco.languages.registerCompletionItemProvider('javascript', {
        provideCompletionItems(model, position) {
            const word = model.getWordUntilPosition(position);
            if (model.getLineContent(position.lineNumber).slice(0, word.startColumn - 1).trim()) return { suggestions: [] };
            const range = { startLineNumber: position.lineNumber, endLineNumber: position.lineNumber, startColumn: word.startColumn, endColumn: word.endColumn };
            const used = model.getValue();
            return {
                suggestions: functions.filter(f => !new RegExp(`\\b${f.name}\\b`).test(used.replace(word.word, ''))).map(f => ({
                    label: f.name, detail: f.about, kind: monaco.languages.CompletionItemKind.Snippet, insertTextRules: monaco.languages.CompletionItemInsertTextRule.InsertAsSnippet, range,
                    insertText: `/** @type {${f.type}} */\nexport function ${f.name}(ev, sheet, ctx) {\n  return [\n    $0\n  ];\n}`
                }))
            };
        }
    });
}

const options = { theme: 'codex', automaticLayout: true, minimap: { enabled: false }, scrollBeyondLastLine: false, fontFamily: FONT, fontSize: 13, tabSize: 2, fixedOverflowWidgets: true,
    lineNumbersMinChars: 3, scrollbar: { alwaysConsumeMouseWheel: false } };

/** Puts the editor in `host` in place of `box`; null when this browser keeps the box. `keys` says how Tab leaves the editor. */
export async function attach(box, host, keys, settings) {
    if (!usable()) return null;
    await load();
    if (!box.isConnected) return null;
    monaco.typescript.javascriptDefaults.setExtraLibs([{ content: settings.typings, filePath: 'file:///codex.d.ts' }]);
    offer(settings.functions);
    const model = monaco.editor.createModel(box.value, 'javascript', monaco.Uri.parse(`file:///ability-${++serial}.js`));
    model.setEOL(monaco.editor.EndOfLineSequence.LF);
    const hadFocus = document.activeElement === box;
    // The right-click menu is drawn beside the editor, not in it: this class gives it the theme's colours too.
    host.classList.add('monaco-component');
    host.hidden = keys.hidden = false;
    const plain = box.closest('[data-plain]');
    plain.hidden = true;
    const own = { ...options, readOnly: settings.readOnly, ariaLabel: settings.label };
    let editor, diff, before;
    if (settings.before == null) {
        editor = monaco.editor.create(host, { ...own, model });
    } else {
        before = monaco.editor.createModel(settings.before, 'javascript', monaco.Uri.parse(`file:///ability-${serial}-before.js`));
        before.setEOL(monaco.editor.EndOfLineSequence.LF);
        diff = monaco.editor.createDiffEditor(host, { ...own, originalAriaLabel: settings.beforeLabel, modifiedAriaLabel: settings.label, renderSideBySideInlineBreakpoint: 700, ignoreTrimWhitespace: false });
        diff.setModel({ original: before, modified: model });
        editor = diff.getModifiedEditor();
    }
    const fit = () => { host.style.height = `${Math.min(Math.max(editor.getContentHeight(), diff?.getOriginalEditor().getContentHeight() ?? 0, 160), 480)}px`; };
    editor.onDidContentSizeChange(fit);
    fit();
    let timer;
    const send = () => {
        clearTimeout(timer);
        if (box.value === model.getValue()) return;
        box.value = model.getValue();
        box.dispatchEvent(new Event('change', { bubbles: true }));
    };
    model.onDidChangeContent(() => { clearTimeout(timer); timer = setTimeout(send, 500); });
    // The editor tells of its own blur a moment late, after a very short click (a tap, a voice command) on Save has already sent the form. The page's event comes before the click.
    host.addEventListener('focusout', send);
    const label = document.querySelector(`label[for="${CSS.escape(box.id)}"]`);
    const focus = () => editor.focus();
    label?.addEventListener('click', focus);
    if (hadFocus) editor.focus();
    return {
        setValue(text) { if (model.getValue() !== text) { box.value = text; editor.executeEdits('codex', [{ range: model.getFullModelRange(), text }]); } },
        dispose() {
            clearTimeout(timer);
            host.removeEventListener('focusout', send);
            label?.removeEventListener('click', focus);
            diff?.setModel(null);
            (diff ?? editor).dispose();
            model.dispose();
            before?.dispose();
        }
    };
}
