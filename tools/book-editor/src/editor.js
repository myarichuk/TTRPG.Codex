// The book editor's browser half (docs/BOOK_EXPORT.md 41): CodeMirror for a chapter's Markdown and for the GM's stylesheet, and the live
// preview of the whole book in a sandboxed frame. The server owns the draft: this module holds the chapters' text while the dialog is open,
// tells the server when a chapter changed (a small call), and hands the text over as a stream when the server asks for it, so a long
// chapter never has to fit in one message.
import { EditorView, basicSetup } from 'codemirror';
import { EditorState, Compartment, StateField, StateEffect } from '@codemirror/state';
import { keymap, gutter, GutterMarker, Decoration, Direction, MatchDecorator, ViewPlugin } from '@codemirror/view';
import { startCompletion } from '@codemirror/autocomplete';
import { indentWithTab } from '@codemirror/commands';
import { markdown } from '@codemirror/lang-markdown';
import { css } from '@codemirror/lang-css';
import { HighlightStyle, syntaxHighlighting } from '@codemirror/language';
import { tags } from '@lezer/highlight';
import { unifiedMergeView, getOriginalDoc, getChunks, acceptChunk, rejectChunk, goToNextChunk, goToPreviousChunk } from '@codemirror/merge';
import { reviewDiffConfig } from './review-diff.js';
import { layout, brew, brewMap, outlineOf, pageStarts, pageNumbers } from './render.js';
import { assist } from './assist.js';
import { chips, setChips, placeEdit, referenced } from './chips.js';
import { arranger, lineOf, marked, unmark } from './arrange.js';

// The Markdown's and the stylesheet's colours from the app's own palette (CSS variables), so the editor is dark or light as the app is.
const bookHighlight = syntaxHighlighting(HighlightStyle.define([
  { tag: tags.heading, color: 'var(--accent)', fontWeight: 'bold' },
  { tag: [tags.link, tags.url], color: 'var(--arcane)' },
  { tag: tags.emphasis, fontStyle: 'italic' },
  { tag: tags.strong, fontWeight: 'bold' },
  { tag: [tags.processingInstruction, tags.meta, tags.contentSeparator, tags.labelName], color: 'var(--text-3)' },
  { tag: tags.quote, color: 'var(--text-2)' },
  { tag: [tags.keyword, tags.propertyName, tags.tagName], color: 'var(--accent)' },
  { tag: [tags.string, tags.number, tags.atom, tags.color], color: 'var(--arcane)' },
  { tag: tags.comment, color: 'var(--text-3)', fontStyle: 'italic' }
]));

const editors = new Map();
let counter = 0;

// The stains and picture masks (shapes.js), fetched when a book first uses one.
let shapes = null;
let shapesAsked = null;
function askShapes() {
  shapesAsked ??= fetch(new URL('./shapes.json', import.meta.url)).then(r => r.ok ? r.json() : null).catch(() => null)
    .then(async got => {
      shapes = got;
      if (!got) shapesAsked = null;
      // A stain's box says nothing of how tall its shape is.
      await Promise.all((got?.watercolor ?? []).map(async (uri, i) => {
        const img = new Image();
        img.src = uri;
        await img.decode().then(() => { stainAspects[i] = img.naturalWidth / img.naturalHeight; }, () => {});
      }));
      return got;
    });
  return shapesAsked;
}
const stainAspects = [];

function debounce(fn, ms) {
  let t = 0;
  const run = (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); };
  run.now = (...a) => { clearTimeout(t); fn(...a); };
  run.cancel = () => clearTimeout(t);
  return run;
}

/**
 * Opens the editor in `host`, the preview in `frame`. `book` = { chapters: [{section, markdown}], css, shell, artUrl, current, rtl, assist }.
 * `book.assist` = { on, help, slots, dm }: the suggestions and hover help (assist.js), and whether they start on.
 * `dotnet` gets Changed(section) after typing stops, and CssChanged() for the stylesheet.
 */
export async function open(host, frame, book, dotnet, labels) {
  // One editor per host: one still opening (a theme picked twice in quick succession) is closed before another is made, or both would stay.
  // The same book opened again (another theme): what was typed and not yet saved goes on in the new one, with the cursor.
  const bookKey = KEPT + (book.artUrl || location.pathname) + '#';
  let typed = null;
  for (const [other, s] of editors) {
    if (s.host !== host) continue;
    if (s.bookKey === bookKey && !s.stopped) typed = { chapters: new Map([...s.pending].map(x => [x, textOf(other, x)])), css: s.cssPending ? s.css : null,
      cursor: s.mode === 'md' && !s.review && s.view.hasFocus && s.current === book.current ? s.view.state.selection.main : null };
    close(other);
  }
  if (typed) {
    book = { ...book, chapters: book.chapters.map(c => typed.chapters.has(c.section) ? { ...c, markdown: typed.chapters.get(c.section) } : c), css: typed.css ?? book.css };
  }
  const id = 'e' + (++counter);
  const state = { host, frame, dotnet, chapters: book.chapters.map(c => ({ ...c })), css: book.css || '', current: book.current, mode: 'md',
    art: {}, rendering: false, again: false, labels: labels || {}, follow: book.follow !== false, zoom: book.zoom === '100' ? '100' : 'fit',
    outlines: new Map(), sent: new Map(), dom: null, aimed: null, breakPages: [] };
  editors.set(id, state);
  state.id = id;
  state.dm = !!book.assist?.dm;
  state.shell = book.shell;

  const language = new Compartment();
  const locked = new Compartment();
  const setup = new Compartment();
  const themeLock = new Compartment();
  const assisting = new Compartment();
  // The chips under the entries' headings and the names after "art:" (docs/BOOK_EXPORT.md 53) come and go with the suggestions and help.
  state.chipData = book.chips || null;
  const spot = book.assist?.help?.spot;
  const names = new Map((book.assist?.slots || []).map(s => [s.key, s.kind === 'spot' && spot ? spot.replace('{0}', s.label) : s.label]));
  const chipping = chips({
    // The editor's own lock (an AI edit asked for or under review) greys the chips' buttons too.
    data: () => state.chipData ? { ...state.chipData, locked: !!state.lockedOn } : null,
    labels: () => state.labels.chip || {},
    names,
    act: (kind, key) => dotnet.invokeMethodAsync('Chip', kind, key),
    quote: key => dotnet.invokeMethodAsync('ChipQuote', key),
    upload: key => {
      // The page's own file field takes the picture (a stream, as the tray's does); the server is told first which place it is for.
      const field = document.getElementById('book-chip-file');
      if (!field) return;
      field.value = '';
      dotnet.invokeMethodAsync('ChipUploadFor', key);
      field.click();
    },
    place: chip => placeArt(id, state.current, chip.key, chip.block)
  });
  const assistance = book.assist ? [...assist(book.assist.help || {}, book.assist.slots || [], !!book.assist.dm), ...chipping] : [];
  state.assistance = assistance;
  state.assistOn = !!book.assist?.on;
  // A Hebrew draft: each line takes its own direction from its first letters, so Hebrew prose reads from the right and a line of markup
  // ({{frontCover}}, \page, an entry's marker) reads as written instead of mirrored around its punctuation.
  // (plaintext bidi sets each line's direction; perLineTextDirection makes CodeMirror read it back for the cursor and selection.)
  const direction = book.rtl
    ? [EditorView.contentAttributes.of({ dir: 'rtl' }), EditorView.perLineTextDirection.of(true), EditorView.theme({ '.cm-line': { unicodeBidi: 'plaintext' } }), markupIsolates]
    : [];
  // What was typed and not yet handed to the server: chapters by section, and the stylesheet.
  // A chapter stays in the list until the server says it saved the very text that is here now (`saved`): a call that never arrives (the connection
  // dropped) or a save that failed is sent again, so the text is not left unsaved under a header that says Saved.
  state.pending = new Set();
  state.cssPending = false;
  state.revs = new Map();
  state.readRevs = new Map();
  state.bookKey = bookKey;
  // A call can be refused at once (no connection), fail later, or vanish with a connection that died unnoticed: each time, it is sent again.
  const tell = (...call) => { try { dotnet.invokeMethodAsync(...call).catch(() => {}); } catch { /* sent again */ } };
  const changed = debounce(() => {
    if (state.stopped) return;
    state.resend();
    for (const section of state.pending) tell('Changed', section);
    if (state.cssPending) tell('CssChanged');
  }, 900);
  state.resend = debounce(() => { if (!state.stopped && (state.pending.size || state.cssPending)) changed.now(); }, 5000);
  // The text itself is copied to this tab's storage while it is unsaved, so a page that has to load again can offer it back (`kept`).
  state.keep = debounce(() => keepUnsaved(state), 400);
  const repaint = debounce(() => preview(id), 350);
  // The pictures at web addresses the text names: the server keeps copies of these and of no others. Told once typing rests, so an address is
  // not fetched half written.
  state.web = '';
  state.webSoon = debounce(web => {
    if (!editors.has(id) || state.web === web.join('\n')) return;
    state.web = web.join('\n');
    // (With whether anything was typed yet: what failed before the book opened is listed, but opens no panel.)
    dotnet.invokeMethodAsync('WebPictures', web, state.revs.size > 0);
  }, 1500);
  state.closed = new AbortController();
  state.arrange = arranger(frame, {
    bar: host.closest('[data-book-editor]')?.querySelector('[data-arrange]') ?? null,
    labels: state.labels.arrange || {},
    signal: state.closed.signal,
    section: () => state.current,
    // Not in a stylesheet, a locked editor, a review, or the finished pages.
    text: () => state.mode !== 'md' || state.review || !state.view || state.view.state.readOnly || frame.closest('.reading') ? null : state.view.state.doc.toString(),
    cursor: () => state.view?.state.selection.main.head ?? null,
    go: section => go(state, section),
    edit: (changes, cursor) => state.view.dispatch({ changes, selection: { anchor: cursor }, userEvent: 'input.arrange', scrollIntoView: true }),
    focus: () => state.view.focus(),
    shape: name => stainAspects[((Number(/\d+$/.exec(name)?.[0]) || 1) - 1) % (stainAspects.length || 1)] || 1,
    shapes: name => shapes?.[name]?.length || 1
  });
  // A wider or narrower frame (the window resized) scales the pages again; nothing is drawn again.
  state.resized = new ResizeObserver(() => { const r = frame.contentDocument?.getElementById('brew'); if (r) { fitWidth(frame, r, state.zoom); state.arrange.refresh(); } });
  state.resized.observe(frame);
  // Leaving the tab sends what is waiting at once; closing it with text the server has not got asks first.
  const leaving = () => { if (state.pending.size || state.cssPending) { keepUnsaved(state); changed.now(); } };
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') leaving(); }, { signal: state.closed.signal });
  window.addEventListener('pagehide', leaving, { signal: state.closed.signal });
  // (Not after a conflict: nothing here will be saved, the text is kept in this tab, and the way out is to load the page again.)
  window.addEventListener('beforeunload', ev => {
    if (!state.pending.size && !state.cssPending) return;
    keepUnsaved(state);
    if (!state.stopped) { ev.preventDefault(); ev.returnValue = ''; }
  }, { signal: state.closed.signal });
  state.changed = changed;
  const outlineSoon = debounce(() => reportOutline(state, state.current), 300);
  const cursorMoved = debounce(() => { state.arrange.refresh(); if (!state.arrange.reveal()) followCursor(state); }, 200);
  state.outlineSoon = outlineSoon;
  state.view = new EditorView({
    parent: host,
    state: EditorState.create({
      doc: text(state),
      extensions: [setup.of(basicSetup), bookHighlight, keymap.of([indentWithTab]), EditorView.lineWrapping, direction, language.of(markdown()), locked.of([]), themeLock.of([]), pageGutter(state), assisting.of(book.assist?.on ? assistance : []), helpTheme,
        EditorView.updateListener.of(u => {
          // A chapter put into the editor (shown, replaced by the server) is not typing: it must not be saved back.
          if (u.selectionSet && !state.loading && !state.review) cursorMoved();
          if (!u.docChanged || state.loading) return;
          const value = u.state.doc.toString();
          // The theme's sheet is read-only; nothing typed there (there is no way to) is ever written to a chapter or the GM's sheet.
          if (state.mode === 'theme') return;
          if (state.mode === 'css') { state.css = value; state.cssPending = true; touch(state, null); } else { chapter(state).markdown = value; state.pending.add(state.current); touch(state, state.current); outlineSoon(); }
          changed();
          repaint();
        })]
    })
  });
  state.language = language;
  state.locked = locked;
  state.setup = setup;
  state.themeLock = themeLock;
  state.assisting = assisting;
  state.direction = direction;

  if (typed) {
    for (const section of typed.chapters.keys()) if (state.chapters.some(c => c.section === section)) { state.pending.add(section); touch(state, section); }
    if (typed.css != null) { state.cssPending = true; touch(state, null); }
    if (state.pending.size || state.cssPending) { keepUnsaved(state); changed(); }
    if (typed.cursor) {
      const end = state.view.state.doc.length;
      state.view.dispatch({ selection: { anchor: Math.min(typed.cursor.anchor, end), head: Math.min(typed.cursor.head, end) }, scrollIntoView: true });
      state.view.focus();
    }
  }
  // The mark an editor before this one left on.
  unsavedMark(state);

  // The editor can be typed in from here on, so the server gets its id now and not once the pages are drawn: until then it had the id of the editor before
  // this one, and what was typed meanwhile was not saved.
  drawFirst(state, book).catch(e => console.error(e));
  return id;
}

// The pages drawn for the first time: the shell in the frame, the edition's pictures, then the chapters.
async function drawFirst(state, book) {
  const { id, frame, dotnet } = state;
  if (!await loadShell(frame, book.shell)) return;
  try {
    const answer = await fetch(book.artUrl, { credentials: 'same-origin', cache: 'no-store' });
    if (answer.ok && editors.has(id)) {
      // The pictures by slot, and the ones the book leaves out (the Problems tab names them).
      const got = await answer.json();
      state.art = got.art || {};
      dotnet.invokeMethodAsync('ArtLeftOut', got.leftOut || []);
    }
  } catch {
    // No pictures in the preview; the book still draws, with empty boxes where they go.
  }
  if (!editors.has(id)) return;
  listen(state);
  // The Theme tab reads its sheet from the frame, which held the theme before until now.
  if (state.mode === 'theme') load(state, text(state));
  for (const c of state.chapters) reportOutline(state, c.section);
  await preview(id);
  if (editors.has(id)) scrollTo(state, state.current);
}

let shells = 0;

/** Puts the shell in the frame and waits until it is there: false when another was put in meanwhile. A frame starts with an empty page, and Firefox drops a
 * shell put in before that page has loaded: its "load" is then the only one, so a "load" without the shell puts it in again. The frame is sandboxed with no
 * script; allow-same-origin only so this page can draw into it and measure what it drew. */
async function loadShell(frame, shell) {
  const mark = frame.dataset.shell = String(++shells);
  const marked = shell.replace('id="brew"', `id="brew" data-shell="${mark}"`);
  do {
    frame.srcdoc = marked;
    await new Promise(r => frame.addEventListener('load', r, { once: true }));
  } while (frame.dataset.shell === mark && frame.contentDocument?.getElementById('brew')?.dataset.shell !== mark);
  return frame.dataset.shell === mark;
}

// The chapters as the preview draws them: during a review, the chapter with only the changes accepted so far.
function shown(state) {
  const r = state.review;
  if (!r) return state.chapters;
  return state.chapters.map(c => c.section !== r.section ? c
    : { ...c, markdown: c.markdown.slice(0, r.from) + getOriginalDoc(r.view.state).toString() + c.markdown.slice(r.to) });
}

function chapter(state) {
  return state.chapters.find(c => c.section === state.current) || { markdown: '' };
}

function text(state) {
  return state.mode === 'css' ? state.css : state.mode === 'theme' ? themeText(state) : chapter(state).markdown;
}

// The active theme's sheet, as the preview's frame holds it, without what cannot be copied: faces and pictures are data in the sheet, thousands
// of characters each, and the server adds a theme's faces itself. Laid out over lines when the sheet came as one.
function readable(css) {
  let out = css.replace(/@font-face\s*{[^{}]*}/g, '').replace(/[^;{}]*url\(\s*["']?data:[^)]*\)[^;}]*;?/gi, '');
  if (out.split('\n').length < 20) out = out.replace(/\s*{\s*/g, ' {\n  ').replace(/;\s*(?!})/g, ';\n  ').replace(/\s*}\s*/g, '\n}\n');
  return out.replace(/\n{3,}/g, '\n\n').trim() + '\n';
}

function themeText(state) {
  const el = state.frame.contentDocument?.getElementById('theme');
  return readable(el?.textContent || '');
}

/** The theme's rules added at the end of the GM's own sheet, as one edit that saves like typing (the sheet is never replaced). */
export function copyTheme(id) {
  const state = editors.get(id);
  if (!state) return false;
  const note = state.labels.copied || 'Copied from the theme';
  state.css = (state.css.replace(/\s+$/, '') + `\n\n/* ${note} */\n` + themeText(state)).replace(/^\s+/, '');
  state.cssPending = true;
  touch(state, null);
  state.changed();
  preview(id);
  return true;
}

function load(state, value) {
  state.loading = true;
  try {
    state.view.dispatch({ changes: { from: 0, to: state.view.state.doc.length, insert: value } });
  } finally {
    state.loading = false;
  }
}

/** Suggestions and hover help on or off (docs/BOOK_EXPORT.md 47), at once, in the open editor. The stylesheet never has them: they are the book's
 * blocks, not CSS. */
export function setAssist(id, on) {
  const state = editors.get(id);
  if (!state) return;
  state.assistOn = !!on;
  state.view.dispatch({ effects: state.assisting.reconfigure(on && state.mode === 'md' ? state.assistance : []) });
  ghosts(state);
}

/**
 * The entries' picture places as the server reads them now (docs/BOOK_EXPORT.md 53): `data` = { chips: [{key, section, label, block, pictured,
 * idea}], model, price, drawAsk, busy, locked }. The chips under the headings and the ghost frames in the preview are drawn from it.
 */
export function setChipData(id, data) {
  const state = editors.get(id);
  if (!state) return;
  state.chipData = data;
  state.view.dispatch({ effects: setChips.of(null) });
  ghosts(state);
}

/**
 * Puts a place's picture block under its entry's heading, as one edit that saves and undoes like typing. 'placed'; 'present' when the chapter
 * already points at the picture or has no such entry; 'busy' when the chapter is locked or under review (the chip then offers to put it in).
 */
export function placeArt(id, section, key, block) {
  const state = editors.get(id);
  const c = state?.chapters.find(x => x.section === section);
  if (!c) return 'present';
  const edit = placeEdit(c.markdown, key, block);
  if (!edit) return 'present';
  if (state.mode === 'md' && state.current === section) {
    if (state.review || state.lockedOn) return 'busy';
    state.view.dispatch({ changes: { from: edit.at, insert: edit.insert }, userEvent: 'input.art' });
    return 'placed';
  }

  // A chapter that is not the one shown: its text takes the block and is saved like typing (there is no editor history to undo it from).
  if (state.review?.section === section) return 'busy';
  c.markdown = c.markdown.slice(0, edit.at) + edit.insert + c.markdown.slice(edit.at);
  state.pending.add(section);
  touch(state, section);
  state.changed();
  reportOutline(state, section);
  preview(id);
  return 'placed';
}

// Where a suggested picture would sit, as a dashed frame over the page (docs/BOOK_EXPORT.md 53). It is laid over the page, outside its text, so
// no line moves and the pages stay the ones the PDF prints; it is drawn here only, after the layout, and is in neither the text nor the PDF.
function ghosts(state) {
  const doc = state.frame.contentDocument;
  const root = doc?.getElementById('brew');
  if (!root) return;
  for (const old of root.querySelectorAll('[data-ghost]')) old.remove();
  const data = state.chipData;
  if (!state.assistOn || !data?.chips?.length) return;
  const text = new Map(shown(state).map(c => [c.section, c.markdown]));
  for (const chip of data.chips) {
    if (chip.pictured || !chip.idea) continue;
    const markdown = text.get(chip.section);
    if (markdown == null || referenced(markdown, chip.key)) continue;
    const mark = doc.getElementById('e-' + chip.key);
    const page = mark?.closest('.page');
    if (!page || !page.offsetWidth) continue;
    // The entry's heading follows its marker; the frame starts under it.
    let block = mark;
    while (block.parentElement && !block.parentElement.classList.contains('columnWrapper') && block.parentElement !== page) block = block.parentElement;
    const heading = block.nextElementSibling && /^H[1-6]$/.test(block.nextElementSibling.tagName) ? block.nextElementSibling : block;
    const scale = page.getBoundingClientRect().width / page.offsetWidth || 1;
    const p = page.getBoundingClientRect();
    const h = heading.getBoundingClientRect();
    const column = h.width / scale;
    // The size the built-in themes give the block: a portrait floats at the far side, 38% of the column and at most 32 mm, three by four; a
    // place's picture is the column wide and at most 62 mm tall.
    const mm = 96 / 25.4;
    const portrait = chip.block.startsWith('{{portrait');
    const width = portrait ? Math.min(column * 0.38, 32 * mm) : column;
    let height = portrait ? width * 4 / 3 : Math.min(width * 0.5, 62 * mm);
    const top = (h.bottom - p.top) / scale + 2;
    // No line moves for a frame, so it keeps to its own entry: it ends where the next entry on the page starts below it.
    for (const next of page.querySelectorAll('[id^="e-"]')) {
      if (!(mark.compareDocumentPosition(next) & 4)) continue;
      const nextTop = (next.getBoundingClientRect().top - p.top) / scale;
      if (nextTop > top + 1) height = Math.max(6 * mm, Math.min(height, nextTop - top - 2));
      break;
    }
    const rtl = doc.defaultView.getComputedStyle(page).direction === 'rtl';
    const left = (h.left - p.left) / scale + (portrait && !rtl ? column - width : 0);
    const ghost = doc.createElement('div');
    ghost.dataset.ghost = chip.key;
    ghost.textContent = chip.label;
    const s = ghost.style;
    s.position = 'absolute';
    s.left = left + 'px';
    s.top = top + 'px';
    s.width = width + 'px';
    s.height = height + 'px';
    s.boxSizing = 'border-box';
    s.border = '2px dashed rgba(90, 90, 90, .75)';
    s.borderRadius = '2mm';
    s.background = 'rgba(255, 255, 255, .35)';
    s.color = 'rgba(60, 60, 60, .9)';
    s.font = '7pt sans-serif';
    s.padding = '1mm';
    s.textAlign = 'center';
    s.pointerEvents = 'none';
    s.zIndex = '20';
    s.overflow = 'hidden';
    page.append(ghost);
  }
}

// In a right-to-left book a link's address and a block's opening are read left to right as one piece each: without that, "[words](#ch-...)" in a
// Hebrew sentence is drawn with its address cut up and put around the words.
const isolate = Decoration.mark({ attributes: { style: 'unicode-bidi: isolate', dir: 'ltr' }, bidiIsolate: Direction.LTR });
const isolated = new MatchDecorator({ regexp: /\]\((?:[^()\n]|\([^()\n]*\))*\)|\{\{[^\s{}]+|\}\}/g,
  decorate: (add, from, to, m) => m[0][0] === ']' ? add(from + 1, to, isolate) : add(from, to, isolate) });
const markupIsolates = ViewPlugin.fromClass(class {
  constructor(view) { this.decorations = isolated.createDeco(view); }
  update(u) { this.decorations = isolated.updateDeco(u, this.decorations); }
}, { decorations: v => v.decorations, provide: p => EditorView.bidiIsolatedRanges.of(view => view.plugin(p)?.decorations || Decoration.none) });

// The hover help's box: the editor's own colours, a readable width.
const helpTheme = EditorView.theme({ '.cm-book-help': { padding: '4px 8px', maxWidth: '22rem', fontSize: '.85em', lineHeight: '1.35' } });

/** What is waiting to be saved, taken out of the queue: the server saves it itself, and knows when it is done (before closing, printing,
 * or acting on a chapter). */
export function flush(id) {
  const state = editors.get(id);
  if (!state) return { sections: [], css: false };
  state.changed.cancel();
  // They stay in the list until each is saved (`saved`); one the server could not save is sent again.
  state.resend();
  return { sections: [...state.pending], css: state.cssPending };
}

// ---- What is unsaved: the server's word that it is saved, the copy kept meanwhile, and a draft changed elsewhere ----

const KEPT = 'codex.book.unsaved:';
const SHEET = '~style';
const store = fn => { try { return fn(window.sessionStorage); } catch { return null; } };

// A chapter (or the stylesheet, null) changed: counted, so a save of older text does not pass for a save of this one.
function touch(state, section) {
  const key = section ?? SHEET;
  state.revs.set(key, (state.revs.get(key) || 0) + 1);
  unsavedMark(state);
  state.keep();
}

function unsavedMark(state) {
  const mark = state.host.closest('[data-book-editor]')?.querySelector('[data-unsaved]');
  if (mark) mark.hidden = !(state.pending.size || state.cssPending) || !!state.stopped;
}

function keepUnsaved(state) {
  store(s => {
    for (const section of state.pending) s.setItem(state.bookKey + section, textOf(state.id, section));
    if (state.cssPending) s.setItem(state.bookKey + SHEET, state.css);
  });
}

/** The server saved a chapter (or the stylesheet, `section` null) as it last read it: when nothing was typed since, it is no longer waiting. */
export function saved(id, section) {
  const state = editors.get(id);
  if (!state) return;
  const key = section ?? SHEET;
  if ((state.readRevs.get(key) || 0) !== (state.revs.get(key) || 0)) return;
  if (section == null) state.cssPending = false; else state.pending.delete(section);
  store(s => s.removeItem(state.bookKey + key));
  unsavedMark(state);
}

/** The chapters (and "~style") this tab holds unsaved text of from before the page was loaded again, where it differs from what the server has. */
export function kept(id) {
  const state = editors.get(id);
  if (!state) return [];
  const out = [];
  store(s => {
    for (let i = s.length - 1; i >= 0; i--) {
      const key = s.key(i);
      if (!key?.startsWith(state.bookKey)) continue;
      const section = key.slice(state.bookKey.length);
      const now = section === SHEET ? state.css : state.chapters.find(c => c.section === section)?.markdown;
      if (now == null || now === s.getItem(key)) s.removeItem(key); else out.push(section);
    }
  });
  return out;
}

/** Puts the kept text back (`back`), as typing that is saved like any other, or lets go of it. */
export function restoreKept(id, back) {
  const state = editors.get(id);
  if (!state) return;
  for (const section of kept(id)) {
    const text = store(s => s.getItem(state.bookKey + section));
    store(s => s.removeItem(state.bookKey + section));
    if (!back || text == null) continue;
    const sheet = section === SHEET;
    const shown = sheet ? state.mode === 'css' : state.mode === 'md' && state.current === section;
    if (shown) { state.view.dispatch({ changes: { from: 0, to: state.view.state.doc.length, insert: text }, userEvent: 'input.restore' }); continue; }
    if (sheet) { state.css = text; state.cssPending = true; } else { state.chapters.find(c => c.section === section).markdown = text; state.pending.add(section); reportOutline(state, section); }
    touch(state, sheet ? null : section);
    state.changed();
  }
  preview(id);
}

/** The draft was changed in another tab: nothing more is saved from this one, so it takes no more typing and stops asking the server to save. */
export function conflict(id) {
  const state = editors.get(id);
  if (!state) return;
  state.stopped = true;
  state.changed.cancel();
  state.resend.cancel();
  keepUnsaved(state);
  unsavedMark(state);
  lock(id, true);
}

/** The More menu's keys (bound once): the first item takes the focus when it opens, Up, Down, Home and End move through the items, Escape gives the
 * focus back to the button, and a click anywhere else closes it. */
export function menuKeys() {
  if (menuBound) return;
  menuBound = true;
  const button = () => document.getElementById('book-draft-more');
  const items = () => [...document.querySelectorAll('.book-draft-menu [role^=menuitem]:not(:disabled)')];
  const first = (tries = 20) => { const all = items(); if (all.length) all[0].focus(); else if (tries > 0) setTimeout(() => first(tries - 1), 25); };
  document.addEventListener('click', ev => {
    const b = button();
    if (!b) return;
    const open = b.getAttribute('aria-expanded') === 'true';
    if (b.contains(ev.target)) { if (!open) first(); } else if (open && !ev.target.closest?.('.book-draft-more')) b.click();
  }, true);
  document.addEventListener('keydown', ev => {
    if (!ev.target.closest?.('.book-draft-more') || ev.altKey || ev.ctrlKey || ev.metaKey) return;
    const all = items();
    if (!all.length) return;
    const at = all.indexOf(document.activeElement);
    const to = { ArrowDown: all[(at + 1) % all.length], ArrowUp: all[(at + all.length - 1) % all.length] ?? all[all.length - 1], Home: all[0], End: all[all.length - 1] }[ev.key];
    if (to) { ev.preventDefault(); to.focus(); } else if (ev.key === 'Escape') button()?.focus();
  }, true);
}
let menuBound = false;

/** The edition's pictures read again (one was put in or taken out in the dock), and the preview drawn with them. */
export async function refreshArt(id, artUrl) {
  const state = editors.get(id);
  if (!state) return;
  try {
    const answer = await fetch(artUrl, { credentials: 'same-origin', cache: 'no-store' });
    if (!answer.ok) return;
    const got = await answer.json();
    state.art = got.art || {};
    state.dotnet.invokeMethodAsync('ArtLeftOut', got.leftOut || []);
  } catch {
    return;
  }
  await preview(id);
}

/** Shows a chapter's text (`tab` 'text'), the GM's stylesheet ('style', or `section` null) or the theme's sheet, read-only ('theme'). */
export function show(id, section, tab) {
  const state = editors.get(id);
  if (!state) return;
  const was = state.mode;
  state.mode = tab === 'theme' ? 'theme' : tab === 'style' || (section == null && !tab) ? 'css' : 'md';
  if (section != null) state.current = section;
  state.view.dispatch({ effects: [state.language.reconfigure(state.mode === 'md' ? markdown() : css()),
    state.assisting.reconfigure(state.assistOn && state.mode === 'md' ? state.assistance : []),
    state.themeLock.reconfigure(state.mode === 'theme' ? [EditorState.readOnly.of(true), EditorView.editable.of(false)] : [])] });
  // Undo does not reach past this: it would bring the last chapter's text back into this one, and save it there.
  state.view.dispatch({ effects: state.setup.reconfigure([]) });
  load(state, text(state));
  state.view.dispatch({ effects: state.setup.reconfigure(basicSetup) });
  if (state.mode !== 'theme') state.view.focus();
  state.arrange.refresh();
  if (state.mode === 'md') {
    refreshBreaks(state);
    if (was !== 'md' || section != null) scrollTo(state, state.current);
  }
}

/** The server replaced a chapter (Regenerate, undo, another tab): the editor and the preview take its text. `keepTyped`: not when the chapter has
 * text here that is still to be saved. */
export async function replace(id, section, markdown, keepTyped) {
  const state = editors.get(id);
  if (!state || (keepTyped && state.pending.has(section))) return;
  // The chapter under review was replaced: the review is of text that is gone.
  if (state.review?.section === section) finish(id, 'none');
  const c = state.chapters.find(x => x.section === section);
  if (c) c.markdown = markdown; else state.chapters.push({ section, markdown });
  // What the server sent is now the text: nothing of this chapter is waiting to be saved.
  state.pending.delete(section);
  store(s => s.removeItem(state.bookKey + section));
  unsavedMark(state);
  if (state.mode === 'md' && state.current === section) load(state, markdown);
  reportOutline(state, section);
  await preview(id);
}

/** The chapters changed as a set (a chapter added or removed): order and text. */
export async function chapters(id, list) {
  const state = editors.get(id);
  if (!state) return;
  state.chapters = list.map(c => ({ ...c }));
  for (const c of state.chapters) reportOutline(state, c.section);
  await preview(id);
}

/** The chapters' titles, as the overflow line names a page (a chapter added, renamed or removed). */
export function titles(id, map) {
  const state = editors.get(id);
  if (state) state.labels.titles = map;
}

/** A chapter's text (or the stylesheet's, `section` null). */
function textOf(id, section) {
  const state = editors.get(id);
  if (!state) throw new Error('No such editor.');
  return section == null ? state.css : (state.chapters.find(c => c.section === section) || { markdown: '' }).markdown;
}

/** How long the text is: Blazor takes no stream of no bytes, so empty text (the GM deleted it all) is read as this, not as a stream. */
export function length(id, section) {
  const state = editors.get(id);
  // The server reads the text next, to save it: `saved` then knows which text that was.
  if (state) state.readRevs.set(section ?? SHEET, state.revs.get(section ?? SHEET) || 0);
  return textOf(id, section).length;
}

/** The text as bytes, for the server to read as a stream. */
export function read(id, section) {
  return new TextEncoder().encode(textOf(id, section));
}

/** A text field's value as bytes, read by the server as a stream (the theme wizard's pasted stylesheet: a message to the server is capped at
 * 32 KB, and a theme with its fonts written in is far more). */
export function fieldBytes(field) {
  return new TextEncoder().encode(field.value);
}

/** A text field filled from the server (a theme opened for editing). */
export function setField(field, value) {
  field.value = value;
}

/** The GM's stylesheet, cleaned by the server, as the preview should apply it. */
export function style(id, cleaned) {
  const state = editors.get(id);
  if (!state) return;
  const doc = state.frame.contentDocument;
  const el = doc && doc.getElementById('gm-css');
  if (el) el.textContent = cleaned;
  preview(id);
}

async function preview(id) {
  const state = editors.get(id);
  if (!state) return;
  // One drawing at a time; typing during one asks for one more after it, not one per key.
  if (state.rendering) { state.again = true; return; }
  if (state.arrange.busy()) { setTimeout(() => preview(id), 200); return; }
  state.rendering = true;
  try {
    const doc = state.frame.contentDocument;
    const root = doc && doc.getElementById('brew');
    if (!root) return;
    const scroller = doc.scrollingElement;
    const top = scroller ? scroller.scrollTop : 0;
    const { chapters, items } = marked(shown(state));
    const marks = { nonce: 'c' + Math.random().toString(36).slice(2, 10), at: [] };
    const result = await layout(doc, root, chapters, state.art, shapes, marks);
    unmark(root);
    // The marks for arranging add no lines, so a line of what was drawn is that line of the chapter.
    const map = brewMap(chapters), all = brew(chapters);
    state.lines = marks.at.map(at => {
      const c = at < 0 ? null : map.find(c => at >= c.start && at <= c.start + c.length);
      return c ? { section: c.section, line: all.slice(c.start, at).split('\n').length } : null;
    });
    if (result.shapes && !shapes) askShapes().then(got => { if (got) preview(id); });
    state.webSoon(result.web);
    fitWidth(state.frame, root, state.zoom);
    if (scroller) scroller.scrollTop = top;
    mapDom(state, root);
    ghosts(state);
    state.arrange.drawn(items);
    const box = state.host.closest('[data-book-editor]');
    const status = box?.querySelector('[data-overflow]');
    if (status) {
      // Each page that prints cut off, with its chapter: "page 7 (Cast)".
      const titles = state.labels.titles || {};
      const pages = result.overflow.map(o => o.section && titles[o.section] ? `${o.page} (${titles[o.section]})` : String(o.page));
      status.textContent = pages.length ? (state.labels.overflow || '').replace('{0}', pages.join(', ')) : '';
      status.hidden = pages.length === 0;
    }
    // Pages the drawing continued by itself: Fit pages would write those breaks into the text.
    const runOn = box?.querySelector('[data-run-on]');
    if (runOn) {
      runOn.textContent = result.runOn ? (state.labels.runOn || '').replace('{0}', String(result.runOn)) : '';
      runOn.hidden = !result.runOn;
    }
  } finally {
    state.rendering = false;
    if (state.again) { state.again = false; preview(id); }
  }
}

// The pages scaled to the frame's width. A transform moves nothing on the page (the fit above measured the same lines); the space the
// unscaled pages would take below is given back.
/**
 * The theme wizard's preview (docs/BOOK_EXPORT.md 41.22): `shell` drawn in `frame` with `markdown` laid out in it, no editor and no pictures.
 * The frame is sandboxed with no script, as the editor's is; this page draws into it.
 */
export async function sample(frame, shell, markdown) {
  if (!await loadShell(frame, shell)) return 0;
  const doc = frame.contentDocument;
  const root = doc && doc.getElementById('brew');
  if (!root) return 0;
  let result = await layout(doc, root, markdown, {}, shapes);
  if (result.shapes && !shapes && await askShapes()) result = await layout(doc, root, markdown, {}, shapes);
  fitWidth(frame, root);
  return result.pages;
}

function fitWidth(frame, root, zoom) {
  const page = root.querySelector('.page');
  if (!page) return;
  const scale = zoom === '100' ? 1 : Math.min(1, (frame.clientWidth - 24) / page.offsetWidth);
  root.style.transformOrigin = 'top center';
  root.style.transform = scale < 1 ? `scale(${scale})` : '';
  root.style.marginBottom = scale < 1 ? `${-(1 - scale) * root.offsetHeight}px` : '';
}

function scrollTo(state, section) {
  const doc = state.frame.contentDocument;
  const target = doc && doc.getElementById('ch-' + section);
  // A chapter that starts below the top of a page (`pack`) is shown from its own title.
  if (target) (target.classList.contains('run-on') ? target : target.closest('.page'))?.scrollIntoView({ block: 'start' });
  else if (doc && doc.scrollingElement && section === 'front') doc.scrollingElement.scrollTop = 0;
}

// ---- Outline, sync between the text and the pages, snippets (docs/BOOK_EXPORT.md 52) ----

// The headings of a chapter, read again only when its text changed.
function outlineFor(chapter) {
  const cached = state_outline.get(chapter.section);
  if (cached && cached.text === chapter.markdown) return cached.list;
  const list = outlineOf(chapter.markdown);
  state_outline.set(chapter.section, { text: chapter.markdown, list });
  return list;
}
const state_outline = new Map();

const MAX_HEADINGS = 150;

/** Tells the server a chapter's `##` and `###` headings (title and place in the list), when they changed since it was last told. */
function reportOutline(state, section) {
  const c = state.chapters.find(x => x.section === section);
  if (!c) return;
  const all = outlineFor(c);
  const items = [];
  all.forEach((h, index) => { if ((h.level === 2 || h.level === 3) && items.length < MAX_HEADINGS) items.push({ level: h.level, text: h.text, index }); });
  const key = JSON.stringify(items);
  if (state.sent.get(section) === key) return;
  state.sent.set(section, key);
  state.dotnet.invokeMethodAsync('Outline', section, items);
}

// The heading elements of the drawn book, and the pages with the number each prints; the chapters' headings counted in the same order.
function mapDom(state, root) {
  const pages = [...root.querySelectorAll('.page')];
  // The contents' own heading counts too: the outline reads it as a heading, and so must this list, or every heading after it is one off.
  const headings = [...root.querySelectorAll('h1,h2,h3,h4,h5,h6')];
  const numbers = pageNumbers(root);
  const bases = new Map();
  let n = 0;
  for (const c of shown(state)) { bases.set(c.section, n); n += outlineFor(c).length; }
  state.dom = { root, pages, headings, numbers, bases };
  // An aim taken at the old drawing (a heading just typed was not in it yet) does not count for this one.
  state.domVersion = (state.domVersion || 0) + 1;
  refreshBreaks(state);
  pageStatus(state);
}

function headingElement(state, section, index) {
  const dom = state.dom;
  if (!dom || !dom.headings.length) return null;
  const base = dom.bases.get(section);
  if (base === undefined) return null;
  // The counts can disagree (a heading the drawing makes or drops); the nearest one is the answer, never an error.
  return dom.headings[Math.min(dom.headings.length - 1, base + index)];
}

function scrollPreviewTo(state, el) {
  if (!el) return;
  el.scrollIntoView({ block: 'start' });
}

// The printed number of each "\page" line of the chapter shown, for the gutter.
function refreshBreaks(state) {
  const dom = state.dom;
  const numbers = [];
  if (dom && state.mode === 'md') {
    const chapters = shown(state);
    const map = brewMap(chapters);
    const at = chapters.findIndex(c => c.section === state.current);
    if (at >= 0) {
      const starts = pageStarts(brew(chapters));
      // One page for each the text starts: not one the drawing continued, and one more for each chapter it moved up (`pack`).
      const source = dom.pages.flatMap(p => Array((p.hasAttribute('data-fitted') ? 0 : 1) + Number(p.dataset.packed || 0)).fill(p));
      const text = chapters[at].markdown;
      if (source.length === starts.length) {
        for (const m of text.matchAll(/^\\page(?:break)?(?: *\{[^\n{}]*\})?$/gm)) {
          const index = starts.indexOf(map[at].start + m.index);
          numbers.push(index >= 0 ? dom.numbers[dom.pages.indexOf(source[index])] : null);
        }
      }
    }
  }
  state.breakPages = numbers;
  state.view.dispatch({ effects: setBreaks.of(numbers) });
}

const setBreaks = StateEffect.define();

class PageMarker extends GutterMarker {
  constructor(text) { super(); this.text = text; }
  eq(other) { return other.text === this.text; }
  toDOM() { const el = document.createElement('span'); el.className = 'cm-book-pageno'; el.textContent = this.text; return el; }
}

// The lines that are page breaks, and the number the page that starts there prints ("p. 4").
function pageGutter(state) {
  const breaks = StateField.define({
    create: s => ({ lines: breakLines(s.doc), pages: [] }),
    update(v, tr) {
      let { lines, pages } = v;
      if (tr.docChanged) lines = breakLines(tr.state.doc);
      for (const e of tr.effects) if (e.is(setBreaks)) pages = e.value;
      return lines === v.lines && pages === v.pages ? v : { lines, pages };
    }
  });
  return [breaks, gutter({
    class: 'cm-book-pages',
    lineMarker(view, line) {
      if (state.mode !== 'md') return null;
      const v = view.state.field(breaks);
      const i = v.lines.indexOf(view.state.doc.lineAt(line.from).number);
      const n = i >= 0 ? v.pages[i] : null;
      return n == null ? null : new PageMarker((state.labels.pageNo || 'p. {0}').replace('{0}', String(n)));
    },
    lineMarkerChange: u => u.docChanged || u.transactions.some(t => t.effects.some(e => e.is(setBreaks)))
  })];
}

function breakLines(doc) {
  const lines = [];
  for (let i = 1; i <= doc.lines; i++) if (/^\\page(?:break)?(?: *\{[^\n{}]*\})?$/.test(doc.line(i).text)) lines.push(i);
  return lines;
}

// The nearest heading above the cursor in the chapter shown: its place in the chapter's list, or -1 before the first.
function cursorHeading(state) {
  const head = state.view.state.selection.main.head;
  const list = outlineFor({ section: state.current, markdown: chapter(state).markdown });
  let index = -1;
  for (let i = 0; i < list.length && list[i].offset <= head; i++) index = i;
  return index;
}

/**
 * The two arrows between the text and the pages (as Homebrewery has them), for when following is off or the two have drifted apart.
 * `toSource` false: the pages go to where the cursor is. True: the cursor goes to what the pages show (the first heading in view, or else the
 * last one above it, opening its chapter if it is another). False when there is nothing to go to (a stylesheet, a review under way).
 */
export async function jump(id, toSource) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md' || state.review || !state.dom) return false;
  if (!toSource) {
    const index = cursorHeading(state);
    state.aimed = state.current + ':' + index + ':' + state.domVersion;
    if (index < 0) scrollTo(state, state.current);
    else scrollPreviewTo(state, headingElement(state, state.current, index));
    return true;
  }

  const view = state.frame.contentWindow;
  const height = view ? view.innerHeight : 0;
  let found = -1;
  for (let i = 0; i < state.dom.headings.length; i++) {
    const top = state.dom.headings[i].getBoundingClientRect().top;
    if (top < 0) { found = i; continue; }
    // The first heading in view wins over the one that scrolled off above it.
    if (top < height) found = i;
    break;
  }
  if (found < 0) return false;
  let section = null, index = 0;
  for (const [s, base] of state.dom.bases) if (base <= found) { section = s; index = found - base; }
  if (section == null) return false;
  await pick(state, section, index);
  return true;
}

// The preview follows the cursor: to the page holding the nearest heading above it, only when that heading changed.
function followCursor(state) {
  if (!state.follow || state.mode !== 'md' || state.review || !state.dom) return;
  const index = cursorHeading(state);
  const key = state.current + ':' + index + ':' + state.domVersion;
  if (state.aimed === key) return;
  state.aimed = key;
  if (index < 0) scrollTo(state, state.current);
  else scrollPreviewTo(state, headingElement(state, state.current, index));
}

/** The editor's cursor moved to a heading (an outline row, or a click in the preview). `force`: the preview goes there even with following off. */
export function goTo(id, section, index) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md' || state.current !== section) return false;
  const c = chapter(state);
  const h = outlineFor({ section, markdown: c.markdown })[index];
  if (!h) return false;
  const pos = Math.min(h.offset, state.view.state.doc.length);
  state.view.dispatch({ selection: { anchor: pos }, scrollIntoView: true });
  state.view.focus();
  state.aimed = section + ':' + index + ':' + state.domVersion;
  scrollPreviewTo(state, headingElement(state, section, index));
  return true;
}

/** Following on or off (the preview header's toggle). */
export function setFollow(id, on) {
  const state = editors.get(id);
  if (!state) return;
  state.follow = !!on;
  state.aimed = null;
}

/** Fit width or 100%. */
export function setZoom(id, zoom) {
  const state = editors.get(id);
  if (!state) return;
  state.zoom = zoom === '100' ? '100' : 'fit';
  const root = state.frame.contentDocument?.getElementById('brew');
  if (root) fitWidth(state.frame, root, state.zoom);
  state.arrange.refresh();
}

// A click in the pages selects what can be arranged there (docs/BOOK_EXPORT.md 67), or else moves the cursor to the heading above the click; the page under the top of the preview is named in the header.
function listen(state) {
  const doc = state.frame.contentDocument;
  if (!doc) return;
  state.arrange.attach();
  doc.addEventListener('click', ev => {
    // A link in the contents: followed by itself, it would open the app in the frame (a link's address counts from the page the frame is in). The
    // finished pages go to its chapter; beside the text, a click goes to where the line is written, as any other.
    const link = ev.target.closest?.('a[href^="#"]');
    if (link) ev.preventDefault();
    if (state.frame.closest('.reading')) {
      if (link) doc.getElementById(link.getAttribute('href').slice(1))?.scrollIntoView({ block: 'start' });
      return;
    }
    if (state.arrange.click(ev)) return;
    if (!state.follow || state.mode !== 'md' || state.review || !state.dom) return;
    const target = ev.target;
    if (!(target instanceof doc.defaultView.Node)) return;
    const written = writtenAt(state, target);
    if (written) { pickLine(state, written, target); return; }
    let found = -1;
    state.dom.headings.forEach((h, i) => { if (h === target || h.contains(target) || (h.compareDocumentPosition(target) & 4)) found = i; });
    if (found < 0) return;
    let section = null, index = 0;
    for (const [s, base] of state.dom.bases) if (base <= found) { section = s; index = found - base; }
    if (section == null) return;
    pick(state, section, index);
  });
  const status = () => pageStatus(state);
  doc.addEventListener('scroll', status, { passive: true });
}

// Opens another chapter's text; the pages stay where they are, for it was picked on them.
async function go(state, section) {
  const scroller = state.frame.contentDocument.scrollingElement, top = scroller.scrollTop;
  await state.dotnet.invokeMethodAsync('PreviewPicked', section);
  scroller.scrollTop = top;
}

// Where the block an element belongs to is written: { section, line, end }, or null (the page's own ground, a line the variables made).
function writtenAt(state, target) {
  const block = target.closest('[data-fm]');
  const n = block ? Number(block.dataset.fm.split('-')[1]) : -1;
  const at = state.lines?.[n];
  if (!at) return null;
  const next = state.lines.slice(n + 1).find(x => x && (x.section !== at.section || x.line > at.line));
  return { ...at, end: next?.section === at.section ? next.line - 1 : Infinity };
}

async function pickLine(state, { section, line, end }, target) {
  if (section !== state.current) await go(state, section);
  if (state.current !== section || state.mode !== 'md') return;
  const doc = state.view.state.doc;
  const lines = doc.toString().split('\n').slice(line - 1, end);
  const at = doc.line(Math.min(line + lineOf(lines, target.closest('li, tr, p, h1, h2, h3, h4, h5, h6, dt, dd')?.textContent), doc.lines)).from;
  state.view.dispatch({ selection: { anchor: at }, effects: EditorView.scrollIntoView(at, { y: 'center' }) });
  state.view.focus();
  // The pages were what was clicked: following the cursor does not move them.
  state.aimed = section + ':' + cursorHeading(state) + ':' + state.domVersion;
}

async function pick(state, section, index) {
  const listLength = outlineFor(state.chapters.find(c => c.section === section) || { section, markdown: '' }).length;
  if (index >= listLength) return;
  if (section !== state.current) await go(state, section);
  if (state.current !== section) return;
  const h = outlineFor({ section, markdown: chapter(state).markdown })[index];
  if (!h) return;
  state.aimed = section + ':' + index + ':' + state.domVersion;
  state.view.dispatch({ selection: { anchor: Math.min(h.offset, state.view.state.doc.length) }, scrollIntoView: true });
  state.view.focus();
}

// "Page 3 of 12" in the preview's header: the page at the top of the frame. Written as text, not announced.
function pageStatus(state) {
  const dom = state.dom;
  const box = state.host.closest('[data-book-editor]');
  const out = box?.querySelector('[data-page-status]');
  if (!out || !dom || !dom.pages.length) return;
  const top = state.frame.contentDocument.scrollingElement?.scrollTop ?? 0;
  const view = state.frame.contentWindow;
  let at = 0;
  dom.pages.forEach((p, i) => { if (p.getBoundingClientRect().top <= (view ? view.innerHeight / 3 : 0) + 1 || top === 0 && i === 0) at = i; });
  out.textContent = (state.labels.pageOf || 'Page {0} of {1}').replace('{0}', String(at + 1)).replace('{1}', String(dom.pages.length));
}

/**
 * Puts a snippet in at the cursor, on lines of its own, as one edit (it saves and undoes like typing). `markup` is a BookSnippet's: `{title}` and the
 * like become the placeholder words, and what is selected takes the place of `{text}`, or of a picture's `{caption}`. A snippet with neither goes in
 * after the selection. False when the editor does not take one (a stylesheet, a locked editor).
 */
export function snippet(id, markup) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md' || state.review || state.view.state.readOnly) return false;
  // The party edition has no secret block; nothing there offers one, and the editor refuses one.
  if (markup.startsWith('{{secret') && !state.dm) return false;
  const words = state.labels.snippet || {};
  const view = state.view;
  const range = view.state.selection.main;
  const own = markup.includes('{text}') ? 'text' : markup.includes('{caption}') ? 'caption' : null;
  const from = own ? range.from : range.to;
  const line = view.state.doc.lineAt(from);
  const lead = from === line.from ? '' : '\n';
  const picked = own ? view.state.sliceDoc(range.from, range.to) : '';
  const body = picked || (own && words[own]) || '';
  const [head, tail = ''] = (own ? markup.split(`{${own}}`) : [markup]).map(t => t.replace(/\{(\w+)\}/g, (_, k) => words[k] ?? k));
  const insert = lead + head + body + tail + '\n';
  const start = from + lead.length + head.length;
  // The picture's key is the editor's to suggest (after "art:"), so the slot is chosen from this edition's own.
  const art = insert.indexOf('(art:)');
  view.dispatch({ changes: { from, to: range.to, insert }, userEvent: 'input.snippet', scrollIntoView: true,
    // A stain goes in selected, so it can be dragged at once: what is selected on the page is what the cursor is in.
    selection: art >= 0 ? { anchor: from + art + 5 } : own && !picked ? { anchor: start, head: start + body.length }
      : { anchor: /^\{\{watercolor/.test(markup) ? from + lead.length + 3 : from + insert.length } });
  view.focus();
  if (art >= 0 && state.assistOn) startCompletion(view);
  return true;
}

/**
 * The cheat sheet's example (docs/BOOK_EXPORT.md 66): `markdown` drawn in `frame` with this draft's theme and the GM's stylesheet, close up on the
 * block, or the upper half of the page. A picture is the first this edition has, or the empty box a place without one shows.
 */
export async function example(id, frame, markdown, page) {
  const state = editors.get(id);
  if (!state) return;
  const turn = frame.dataset.turn = String(Number(frame.dataset.turn || 0) + 1);
  if (frame.dataset.editor !== id || !frame.contentDocument?.getElementById('brew')) {
    if (!await loadShell(frame, state.shell)) return;
    frame.dataset.editor = id;
  }
  if (frame.dataset.turn !== turn) return;
  const doc = frame.contentDocument, root = doc.getElementById('brew');
  const css = doc.getElementById('gm-css'), now = state.frame.contentDocument?.getElementById('gm-css');
  if (css && now && css.textContent !== now.textContent) css.textContent = now.textContent;
  const picture = Object.keys(state.art).find(key => state.art[key] && !/^https?:/.test(key));
  const text = picture ? markdown.replace('(art:)', `(art:${picture})`) : markdown;
  const drawn = await layout(doc, root, text, state.art, shapes);
  if (drawn.shapes && !shapes && await askShapes() && frame.dataset.turn === turn) await layout(doc, root, text, state.art, shapes);
  if (frame.dataset.turn !== turn) return;
  const watched = fits.has(frame);
  fits.set(frame, () => closeUp(frame, root, page));
  fits.get(frame)();
  if (!watched) new ResizeObserver(() => fits.get(frame)()).observe(frame);
}
// How each example's frame is fitted now; it is again when the panel is made taller.
const fits = new WeakMap();

function closeUp(frame, root, page) {
  const doc = frame.contentDocument;
  const sheet = root.querySelector('.page');
  const el = page ? sheet : [...(sheet?.querySelectorAll('.columnWrapper > *') ?? [])].find(e => e.offsetHeight);
  if (!el || !frame.clientWidth) return;
  doc.documentElement.style.overflow = 'hidden';
  root.style.transform = 'none';
  const at = root.getBoundingClientRect(), box = el.getBoundingClientRect();
  const margin = page ? 8 : 20;
  const height = page ? box.height / 2 : box.height;
  const scale = Math.min(1.15, (frame.clientWidth - 2 * margin) / box.width, (frame.clientHeight - 2 * margin) / height);
  root.style.transformOrigin = '0 0';
  root.style.transform = `translate(${(frame.clientWidth - box.width * scale) / 2 - at.left - (box.left - at.left) * scale}px, ${(frame.clientHeight - height * scale) / 2 - at.top - (box.top - at.top) * scale}px) scale(${scale})`;
}

/**
 * The outline tree's keys (docs/BOOK_EXPORT.md 52): Up and Down move through the rows, Home and End to the first and last, Right opens a chapter
 * (or goes into it) and Left closes it (or goes to its chapter); Left and Right swap on a right-to-left page. Enter and Space are the buttons' own.
 * Bound once to each tree on the page, and safe to call after every draw.
 */
export function treeKeys(rtl) {
  for (const tree of document.querySelectorAll('[data-book-tree]')) {
    if (tree.dataset.bound) continue;
    tree.dataset.bound = '1';
    const rows = () => [...tree.querySelectorAll('[role=treeitem]')].filter(r => !r.disabled);
    // Only the row the focus is on is a tab stop.
    tree.addEventListener('focusin', ev => {
      const row = ev.target.closest?.('[role=treeitem]');
      if (row) for (const r of tree.querySelectorAll('[role=treeitem]')) r.tabIndex = r === row ? 0 : -1;
    });
    tree.addEventListener('keydown', ev => {
      const row = ev.target.closest?.('[role=treeitem]');
      if (!row || ev.altKey || ev.ctrlKey || ev.metaKey) return;
      const all = rows();
      const at = all.indexOf(row);
      const level = Number(row.getAttribute('aria-level'));
      const chapterOf = r => r.closest('.book-tree-chapter');
      const toggle = () => chapterOf(row)?.querySelector('.book-tree-toggle');
      const forward = rtl ? 'ArrowLeft' : 'ArrowRight';
      let target = null;
      if (ev.key === 'ArrowDown') target = all[Math.min(all.length - 1, at + 1)];
      else if (ev.key === 'ArrowUp') target = all[Math.max(0, at - 1)];
      else if (ev.key === 'Home') target = all[0];
      else if (ev.key === 'End') target = all[all.length - 1];
      else if (ev.key === 'ArrowRight' || ev.key === 'ArrowLeft') {
        const opens = ev.key === forward;
        if (level === 1 && row.getAttribute('aria-expanded') === 'false' && opens) { toggle()?.click(); }
        else if (level === 1 && row.getAttribute('aria-expanded') === 'true' && !opens) { toggle()?.click(); }
        else if (level === 1 && opens) target = all[at + 1] && Number(all[at + 1].getAttribute('aria-level')) > 1 ? all[at + 1] : null;
        else if (level > 1 && !opens) target = chapterOf(row)?.querySelector('[role=treeitem][aria-level="1"]');
        else return;
      } else return;
      ev.preventDefault();
      target?.focus();
    });
  }
}

/** The cursor at a place of the chapter shown, after `text` put in there (a heading to write under), ready to type. */
export function writeAt(id, section, at, text) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md' || state.current !== section || state.review) return;
  const pos = Math.min(at, state.view.state.doc.length);
  const back = text ? 0 : /\s*$/.exec(state.view.state.sliceDoc(0, pos))[0].length;
  state.view.dispatch({ changes: { from: pos, insert: text }, selection: { anchor: pos - back + text.length }, scrollIntoView: true, userEvent: 'input.snippet' });
  state.view.focus();
}

/** The editor's selection in the chapter shown: where it starts and ends, and its text (the server checks it is what it stores there). Null
 * for the stylesheet. Nothing selected: from equals to, and the server takes the whole chapter. */
export function selection(id) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md') return null;
  const range = state.view.state.selection.main;
  return { section: state.current, from: range.from, to: range.to, text: state.view.state.sliceDoc(range.from, range.to) };
}

/** Typing on or off: off while an AI edit is asked for and while it is reviewed, so what the model was sent is still what is there. */
export function lock(id, on) {
  const state = editors.get(id);
  if (!state) return;
  // A draft changed elsewhere stays locked, whatever ends meanwhile.
  on = on || !!state.stopped;
  state.lockedOn = !!on;
  state.view.dispatch({ effects: [state.locked.reconfigure(on ? [EditorState.readOnly.of(true), EditorView.editable.of(false)] : []), setChips.of(null)] });
}

/**
 * Shows an AI edit for review (docs/BOOK_EXPORT.md 41.4): the passage in a read-only view of its own, each change with Accept and Reject, deleted
 * text struck through and new text marked, word by word inside a changed line. The chapter's editor is locked and hidden meanwhile, and the
 * preview draws the chapter with only the changes accepted so far. Nothing is saved until finish(). False (and nothing shown) when the
 * chapter's text there is no longer what the model was sent.
 */
export function review(id, proposal, labels) {
  const state = editors.get(id);
  if (!state || state.mode !== 'md' || state.review || state.current !== proposal.section) return false;
  const doc = state.view.state.doc;
  if (proposal.to > doc.length || doc.sliceString(proposal.from, proposal.to) !== proposal.original) return false;
  lock(id, true);
  const holder = state.host.ownerDocument.createElement('div');
  holder.className = 'book-draft-review-code';
  holder.dataset.testid = 'book-draft-review-code';
  state.host.after(holder);
  state.host.hidden = true;
  const words = labels || {};
  // The count of changes left goes in the review bar, which the server draws just after this returns: until it is there, try again shortly.
  const count = (tries = 40) => {
    const left = state.host.closest('[data-book-editor]')?.querySelector('[data-review-left]');
    if (!left) { if (tries > 0 && state.review?.view === view) setTimeout(() => count(tries - 1), 50); return; }
    const n = view ? getChunks(view.state)?.chunks.length ?? 0 : 0;
    left.textContent = (words.left || '{0}').replace('{0}', String(n));
  };
  const repaint = debounce(() => preview(id), 250);
  let view = null;
  view = new EditorView({
    parent: holder,
    state: EditorState.create({
      doc: proposal.replacement,
      extensions: [basicSetup, bookHighlight, EditorView.lineWrapping, state.direction, markdown(), EditorState.readOnly.of(true),
        EditorState.phrases.of({ Accept: words.accept || 'Accept', Reject: words.reject || 'Reject' }),
        unifiedMergeView({ original: proposal.original, highlightChanges: true, gutter: true, mergeControls: true, syntaxHighlightDeletions: false,
          diffConfig: reviewDiffConfig }),
        // From the keyboard: Alt-Down and Alt-Up go from change to change, Ctrl-Enter accepts the one at the cursor, Ctrl-Backspace rejects it.
        keymap.of([
          { key: 'Alt-ArrowDown', run: goToNextChunk },
          { key: 'Alt-ArrowUp', run: goToPreviousChunk },
          { key: 'Mod-Enter', run: v => acceptChunk(v) },
          { key: 'Mod-Backspace', run: v => rejectChunk(v) }
        ]),
        EditorView.contentAttributes.of({ 'aria-label': words.label || '' }),
        EditorView.updateListener.of(u => { if (u.docChanged || u.transactions.some(t => t.effects.length)) { count(); repaint(); } })]
    })
  });
  state.review = { section: proposal.section, from: proposal.from, to: proposal.to, original: proposal.original, view, holder };
  count();
  view.focus();
  preview(id);
  return true;
}

/**
 * Ends a review. `how` is 'accepted' (only the changes accepted), 'all' (every change not rejected), or 'none'. What is kept goes into the
 * chapter as one change, as if typed: it is saved like typing, and Ctrl-Z in the editor takes it back.
 */
export function finish(id, how) {
  const state = editors.get(id);
  const r = state?.review;
  if (!r) return false;
  const text = how === 'all' ? r.view.state.doc.toString() : how === 'accepted' ? getOriginalDoc(r.view.state).toString() : r.original;
  r.view.destroy();
  r.holder.remove();
  state.review = null;
  state.host.hidden = false;
  lock(id, false);
  if (text !== r.original && state.mode === 'md' && state.current === r.section) {
    state.view.dispatch({ changes: { from: r.from, to: r.to, insert: text }, selection: { anchor: r.from + text.length }, scrollIntoView: true, userEvent: 'input.ai' });
  } else {
    preview(id);
  }
  state.view.focus();
  return text !== r.original;
}

/**
 * Ends a review without writing into the chapter, and returns the text kept ('accepted' or 'all'), or null for 'none'. For "Bring up to date"
 * (docs/BOOK_EXPORT.md 41.18): the server saves the kept text together with the chapter's new base, and the page then puts it in the editor,
 * so it is not in the editor's undo history (Ctrl-Z there would bring back the old text over the new base, and the notice would not come back).
 * The chapter stays locked until the page unlocks it.
 */
export function take(id, how) {
  const state = editors.get(id);
  const r = state?.review;
  if (!r) return null;
  const text = how === 'all' ? r.view.state.doc.toString() : how === 'accepted' ? getOriginalDoc(r.view.state).toString() : null;
  r.view.destroy();
  r.holder.remove();
  state.review = null;
  state.host.hidden = false;
  preview(id);
  return text;
}

export function close(id) {
  const state = editors.get(id);
  if (!state) return;
  if (state.review) { state.review.view.destroy(); state.review.holder.remove(); state.review = null; }
  state.changed.cancel();
  state.resend.cancel();
  state.keep.cancel();
  state.resized.disconnect();
  state.closed.abort();
  state.view.destroy();
  editors.delete(id);
}
