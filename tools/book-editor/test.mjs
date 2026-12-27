// Checks of the renderer's bundle against hostile drafts, run with `npm test` after `npm run build` (jsdom stands in for a browser; it has no
// layout, so fitting is tested in the C# suite, which drives a real one).
import { JSDOM } from 'jsdom';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// The shipped bundle, not the source: it is what the editor and the print browser run (and the bundle has no expr-eval).
vm.runInThisContext(readFileSync(new URL('../../src/Codex.Web/wwwroot/lib/book/book-render.js', import.meta.url), 'utf8'));
const { pagesHtml, clean, pictures, brew, brewMap, numberPages, footPages, number, pageNumbers, draw, unfit, insertBreaks, isFitted, FIT_CLASS } = globalThis.CodexBook;

const dom = new JSDOM('<!doctype html><div id="brew"></div>');
const doc = dom.window.document;
globalThis.CSS = { escape: s => s };

function drawn(markdown, art = {}) {
  const box = doc.createElement('div');
  box.append(doc.importNode(clean(doc, pagesHtml(markdown)), true));
  pictures(box, art);
  return box;
}

const key = 's0123456789abcdef01234567';
const hostile = String.raw`# Title

<script>window.PWNED=1</script>

<img src=x onerror="window.PWNED=2">

<iframe src="https://evil.example"></iframe>

<svg><script>1</script></svg>

<a href="https://evil.example/CANARY_LINK">outside</a> <a href="javascript:alert(1)">js</a> <a href="#ch-cast">inside</a>

<div style="background:url(https://evil.example/CANARY_STYLE)">styled</div>

<div style="color:red">red</div>

<form action="https://evil.example"><input name=a></form>

<meta http-equiv="refresh" content="0;url=https://evil.example">

<style>body{background:url(https://evil.example/CANARY_SHEET)}</style>

<object data="https://evil.example"></object>

<link rel=stylesheet href="https://evil.example/x.css">

![picture](https://evil.example/CANARY_IMG.png)

![data](data:image/png;base64,AAAA)

![slot](art:${key})

![other](art:${'s' + 'f'.repeat(24)})

<img data-art="${key}">

<p onclick="x()" class="ok" id="fine">para</p>

{{wide,background:url(https://evil.example/CANARY_BLOCK)
block
}}
`;

const html = drawn(hostile, { [key]: 'data:image/png;base64,iVBORw0KGgo=' }).innerHTML;
for (const bad of ['<script', 'onerror', '<iframe', '<svg', 'javascript:', '<form', '<input', '<meta', '<style', '<object', '<link', 'onclick']) {
  assert.ok(!html.includes(bad), `"${bad}" survived: ${html}`);
}
// An address may stay as words a GM typed; it is never an attribute (a link, a picture, a style) that the page would follow.
const box = doc.createElement('div');
box.innerHTML = html;
for (const el of box.querySelectorAll('*')) {
  for (const { name, value } of [...el.attributes]) {
    assert.ok(!/evil\.example|CANARY/.test(value), `${el.localName} ${name}="${value}" survived`);
  }
}
assert.ok(html.includes('href="#ch-cast"'), 'a link inside the book stays');
assert.ok(html.includes('style="color:red"'), 'a harmless style stays');
assert.ok(html.includes('src="data:image/png;base64,iVBORw0KGgo="'), 'a slot the edition has a picture for shows it');
assert.equal((html.match(/<img/g) || []).length, 1, 'only the resolved slot is a picture: ' + html);
assert.ok(html.includes('class="art-missing"'), 'a slot with no picture is a marked box');
assert.ok(html.includes('class="ok" id="fine"'));

// A picture value that is not a plain data image is never written.
const odd = drawn(`![x](art:${key})`, { [key]: 'data:image/png;base64,AAA" onerror="x' }).innerHTML;
assert.ok(!odd.includes('<img'), odd);
const remote = drawn(`![x](art:${key})`, { [key]: 'https://evil.example/a.png' }).innerHTML;
assert.ok(!remote.includes('evil'), remote);

// Pages: one per \page, chapters joined by one.
const book = brew([{ markdown: '# A\n\ntext' }, { markdown: '# B\n\n\\page\n\nmore' }]);
assert.equal(drawn(book).querySelectorAll('.page').length, 3);

// Secret blocks are a styled block, and ":::" is not ours (Homebrewery reads it as a definition list): the generator never writes it.
assert.ok(drawn('{{secret\nThe truth.\n}}').querySelector('.block.secret'));

// "$[...]" maths is Homebrewery's (src/safe-math.js, not expr-eval, which is not in the bundle): sums and the listed functions work; a name
// that is not a listed function, a member, a string or anything else is left as written, and nothing runs.
globalThis.PWNED = undefined;
const maths = drawn('[hp]: 9\n\nHit points: $[2+3*hp]; $[floor(hp/2)]; $[toRomans(hp)]; $[signed(-hp)].\n\n'
  + '$[constructor.constructor("globalThis.PWNED=1")()] $[constructor(1)] $[__proto__(1)] $[toString(1)] $[hasOwnProperty(1)] $[valueOf()] '
  + '$[' + '('.repeat(400) + '1' + ')'.repeat(400) + '] $[1e999999]').innerHTML;
assert.equal(globalThis.PWNED, undefined);
assert.ok(maths.includes('Hit points: 29; 4; IX; -9.'), 'maths was done: ' + maths);
assert.ok(maths.includes('proto</strong>(1)]'), '__proto__ was left as written (in bold: it is Markdown)');
for (const name of ['constructor(1)', 'toString(1)', 'hasOwnProperty(1)', 'valueOf()']) assert.ok(maths.includes('$[' + name + ']'), name + ' was left as written');
assert.ok(maths.includes('$[((('), 'too deep is left as written');

// A variable set on a later page is known on an earlier one, as in Homebrewery's editor, though the print browser renders the brew once.
assert.ok(drawn('The $[ship] sails.\n\n\\page\n\n[ship]: Tern').innerHTML.includes('The Tern sails.'));

// A page's own classes and styles, as Homebrewery reads them from its \page line: a plain class goes on the page (the sheet's dark pages
// are "\page {reliquary}"); a style that could load anything is dropped, and a class that is not a plain name is left out, never the page's own.
const styled = drawn('first\n\n\\page {reliquary,soot}\n\ndark\n\n\\page {background:url(https://evil.example/CANARY_PAGE),bad"onclick=x}\n\nthird\n\n\\page {color:#a00}\n\nfourth');
const stp = [...styled.querySelectorAll('.page')];
assert.equal(stp.length, 4);
assert.equal(stp[1].className, 'page reliquary soot');
assert.ok(stp[2].classList.contains('page') && !stp[2].hasAttribute('style'), stp[2].outerHTML.slice(0, 200));
assert.ok(!styled.innerHTML.includes('CANARY_PAGE') && !styled.innerHTML.includes('onclick'), styled.innerHTML);
assert.equal(stp[3].getAttribute('style'), 'color:#a00');

// What the generator writes for a break in campaign text ("\\\\page", escaped) is words on the page, not a break.
const escaped = drawn('Bio\n\n\\\\page {display:none}\n\\\\column\n');
assert.equal(escaped.querySelectorAll('.page').length, 1);
assert.equal(escaped.querySelectorAll('.columnSplit').length, 1, 'only the filler column: ' + escaped.innerHTML);
assert.ok(escaped.textContent.includes('\\page') && escaped.textContent.includes('\\column'), escaped.innerHTML);

// Page numbers as Homebrewery's Blank counts them: every page counts (the cover too) unless it skips, a reset page is 1; the renderer gives
// each page Homebrewery's number element, except covers and pages whose text placed one; contents lines take the counted number, in
// Homebrewery's two-span shape.
const numbered = drawn('{{frontCover}}\n\n# Book\n\n\\page\n\n{{toc,wide\n# Contents\n\n- [Lore](#ch-lore)\n}}\n\n\\page\n\n{{skipCounting}}\n\nmap\n\n\\page\n\n{{chapter,#ch-lore\n# Lore\n}}\n\n\\page\n\n{{pageNumber,auto}}\n\n{{resetCounting}}\n\nafter');
assert.deepEqual(pageNumbers(numbered), [1, 2, 2, 3, 1]);
numberPages(numbered);
const pagesOf = [...numbered.querySelectorAll('.page')];
assert.deepEqual(pagesOf.map(p => p.querySelectorAll('.pageNumber').length), [0, 1, 1, 1, 1], 'one number a page, none on the cover');
assert.ok(pagesOf[1].lastElementChild.matches('.pageNumber.auto'), 'beside the columns, not in them');
number(numbered);
const line = numbered.querySelector('.toc a');
assert.equal(line.innerHTML, '<span class="toc-words">Lore</span><span class="toc-page">3</span>');
number(numbered);
assert.equal(numbered.querySelector('.toc a').innerHTML, line.innerHTML, 'numbering again changes nothing');

// The running footer: each page the name of the chapter it is in, from the drawn page's own h1; a chapter that starts mid-page names that
// page; none on the cover or the contents, none where the text wrote its own footnote; beside the columns, and never markup.
const footed = drawn('{{frontCover}}\n\n# Book\n\n\\page\n\n{{toc,wide\n# Contents\n}}\n\n\\page\n\n{{chapter,#ch-lore\n# Lore <i>&amp;</i> Legend\n}}\n\ntext\n\n\\page\n\nmore\n\n{{chapter,#ch-cast\n# Cast\n}}\n\n\\page\n\nstill cast\n\n\\page\n\n{{footnote MINE}}\n\nown');
footPages(footed);
const feet = [...footed.querySelectorAll('.page')].map(p => [...p.querySelectorAll('.footnote')].map(f => f.textContent));
assert.deepEqual(feet, [[], [], ['Lore & Legend'], ['Cast'], ['Cast'], ['MINE']], JSON.stringify(feet));
const foot = footed.querySelectorAll('.page')[3].lastElementChild;
assert.ok(foot.matches('.footnote.auto') && foot.children.length === 0, foot.outerHTML);
footPages(footed);
assert.equal(footed.querySelectorAll('.footnote.auto').length, 3, 'footing again adds nothing');

// Fit pages (41.15). Marking a drawing for it changes no HTML: the same brews, drawn with and without the marks, are the same once the marks are
// taken off, so a rule such as "h1 + p" sees the page as it prints. And each mark points at the line its block starts on.
const unmark = html => html.replace(/ data-fm="[^"]*"/g, '');
const fitBrews = [
  hostile,
  '{{frontCover}}\n\n# Book\n\n\\page\n\n{{chapter,#ch-lore\n# Lore\n}}\n\n## The Tide\nNo blank line after the heading.\n\n- one\n- two\n\n  still two\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n{{note\n##### Note\nInside a block.\n}}\n\n\\column\n\nAfter the column.\n\n```\ncode\n```\n\n> quoted\n\n<div class="wide">\n\nraw div\n\n</div>\n\nTerm\n:: Definition\n',
  '[gold]: 12\n\nThe hoard holds $[gold] coins.\n\n\\page {reliquary}\n\nSecond page, $[gold * 2] coins.\n',
];
for (const md of fitBrews) {
  const marks = { nonce: 'ftest', at: [] };
  const marked = pagesHtml(md, marks);
  assert.equal(unmark(marked), pagesHtml(md), 'marks change nothing else');
  const box = doc.createElement('div');
  box.append(doc.importNode(clean(doc, marked, 'ftest'), true));
  const tagged = [...box.querySelectorAll('[data-fm]')];
  assert.ok(tagged.length > 3, 'blocks are tagged: ' + tagged.length);
  for (const el of tagged) {
    const at = marks.at[Number(el.dataset.fm.split('-')[1])];
    if (at < 0) continue;
    assert.ok(at === 0 || md[at - 1] === '\n', 'a mark is the start of a line: ' + at);
    const text = md.slice(at, md.indexOf('\n', at) < 0 ? undefined : md.indexOf('\n', at));
    assert.ok(text.trim().length > 0, 'a mark is a line with words: ' + JSON.stringify(text));
  }
  // The heading of the second brew is found where it is, though no blank line follows it.
  if (md.includes('## The Tide')) {
    const h = [...box.querySelectorAll('h2')].find(e => e.textContent.includes('The Tide'));
    assert.equal(marks.at[Number(h.dataset.fm.split('-')[1])], md.indexOf('## The Tide'));
    const col = [...box.querySelectorAll('.columnSplit[data-fm]')].find(c => c.nextElementSibling?.textContent.includes('After the column'));
    assert.equal(marks.at[Number(col.dataset.fm.split('-')[1])], md.indexOf('\\column'));
  }
}
// A mark typed into the draft, or one of another drawing, is dropped like any other attribute; so is every mark when nothing is being fitted.
const typed = doc.createElement('div');
typed.append(doc.importNode(clean(doc, pagesHtml('<p data-fm="ftest-0">typed</p>\n\n<p data-fm="other2-1">other</p>\n\n<p data-fm="ftest2-x">bad</p>'), 'ftest2'), true));
assert.equal(typed.querySelectorAll('[data-fm]').length, 0, typed.innerHTML);
assert.equal(drawn('# A\n\ntext').querySelectorAll('[data-fm]').length, 0);

// The chapters' places in the brew, and each drawn page's chapter.
const chs = [{ section: 'front', markdown: 'Cover  \n\n' }, { section: 'lore', markdown: '# Lore\n\nOne\n\n\\page\n\nTwo' }];
const map = brewMap(chs);
const whole = brew(chs);
assert.equal(whole.slice(map[1].start, map[1].start + map[1].length), chs[1].markdown);
const root = doc.getElementById('brew');
draw(doc, root, chs, {});
assert.deepEqual([...root.querySelectorAll('.page')].map(p => p.dataset.section), ['front', 'lore', 'lore']);

// The breaks Fit pages writes: "\page {fitted}" (with the continued page's classes), taken out again exactly, and only those: the GM's own stay.
assert.ok(isFitted('\\page {fitted}') && isFitted('\\page {reliquary,fitted}') && isFitted('  \\page {fitted}  '));
assert.ok(!isFitted('\\page') && !isFitted('\\page {reliquary}') && !isFitted('\\page {fittedx}') && !isFitted('text \\page {fitted}'));
for (const [text, at] of [['A\n\nB', 3], ['A\nB', 2], ['A\n\n\nB', 4], ['# A\n\n\\page\n\nB\n\nC', 15]]) {
  const fitted = insertBreaks(text, [{ at }]);
  assert.equal(unfit(fitted), text, JSON.stringify(fitted));
  assert.equal(insertBreaks(unfit(fitted), [{ at }]), fitted, 'fitting again writes the same text');
}
assert.equal(insertBreaks('A\n\nB', [{ at: 3, classes: ['reliquary'] }]), 'A\n\n\\page {reliquary,fitted}\n\nB');
assert.equal(unfit('A\n\n\\page\n\nB\n\n\\page {fitted}\n\nC'), 'A\n\n\\page\n\nB\n\nC');
// A fitted break draws a page like any other, and the page does not get the class.
const fp = drawn('A\n\n\\page {reliquary,fitted}\n\nB');
assert.equal(fp.querySelectorAll('.page')[1].className, 'page reliquary');
assert.equal(FIT_CLASS, 'fitted');

// ---- A pasted Homebrewery brew (docs/BOOK_EXPORT.md 63) ----
{
  const png = 'data:image/png;base64,AAAA';
  const { outlineOf, webAddress, placeShapes, shapeFor } = globalThis.CodexBook;
  // A picture keeps the size and place the brew gives it: marked-hbfm writes `--HB_src:url(...)` into the same style.
  const slot = drawn(`![x](art:${key}){position:absolute,top:20px,width:50%}`, { [key]: png }).querySelector('img');
  assert.equal(slot.style.top, '20px');
  assert.equal(slot.style.width, '50%');
  assert.ok(!/url|HB_src/i.test(slot.getAttribute('style')));
  // Only what is unsafe goes, and it goes wherever it stands in the style.
  const mixed = drawn('<div class="m" style="color:red;background:url(https://evil.example/a;b.png);top:3px;x:u\\72l(a)">t</div>').querySelector('.m');
  assert.equal(mixed.getAttribute('style').replace(/\s/g, ''), 'color:red;top:3px');

  // A web picture shows the server's copy and nothing else, under the address in one form.
  assert.equal(webAddress('http://i.example/a b.png#x'), 'https://i.example/a%20b.png');
  assert.equal(webAddress('//i.example/a.png'), 'https://i.example/a.png');
  for (const no of ['/assets/a.png', 'a.png', 'data:image/png;base64,AA', 'javascript:1', 'ftp://i.example/a', 'https://u:p@i.example/a.png', 'https://i.example/' + 'a'.repeat(2050)]) assert.equal(webAddress(no), null);
  const box = doc.createElement('div');
  box.append(doc.importNode(clean(doc, pagesHtml('![a](https://i.example/a.png){width:30px}\n\n![b](http://i.example/b.png)\n\n![a](https://i.example/a.png)')), true));
  assert.deepEqual(pictures(box, { 'https://i.example/a.png': png.replace(';base64', ';width=900;base64') }), ['https://i.example/a.png', 'https://i.example/b.png']);
  assert.equal(box.querySelectorAll('img').length, 2);
  assert.equal(box.querySelector('img').dataset.width, '900');
  assert.equal(box.querySelector('.art-missing').textContent, 'b');
  assert.ok(!box.innerHTML.includes('i.example'));

  // Stains and masks: only the shapes in use, ours over and over for Homebrewery's higher numbers, its first stain for one it has not.
  const ours = { watercolor: ['data:w1', 'data:w2'], imageMaskCorner: ['data:c1', 'data:c2', 'data:c3'] };
  assert.equal(shapeFor(ours, 'imageMaskCorner', 5), 'data:c2');
  const stains = drawn('{{watercolor2,top:20px}}\n\n{{watercolor14}}\n\n{{imageMaskCorner37,--rotation:90\n![x](art:none)\n}}');
  assert.equal(stains.querySelector('.watercolor2').style.top, '20px');
  assert.equal(placeShapes(doc, stains, null), true);
  assert.equal(doc.getElementById('book-shapes').textContent, '');
  placeShapes(doc, stains, ours);
  assert.equal(doc.getElementById('book-shapes').textContent, ':root{--book-watercolor2:url(data:w2);--book-watercolor1:url(data:w1);--book-imageMaskCorner37:url(data:c1);}');
  assert.equal(placeShapes(doc, drawn('plain'), ours), false);
  assert.equal(doc.getElementById('book-shapes').textContent, '');
  const shipped = JSON.parse(readFileSync(new URL('../../src/Codex.Web/wwwroot/lib/book/shapes.json', import.meta.url), 'utf8'));
  assert.deepEqual(Object.entries(shipped).map(([k, v]) => [k, v.length]), [['watercolor', 12], ['imageMaskEdge', 8], ['imageMaskCorner', 12], ['imageMaskCenter', 8]]);

  // Contents that write their own numbers keep them, and only them.
  const own = drawn('{{toc,wide\n- [{{ Intro}}{{ 5}}](#p1)\n- [Plain](#p1)\n}}');
  number(own);
  assert.deepEqual([...own.querySelectorAll('.toc a')].map(a => a.textContent.replace(/\s+/g, ' ').trim()), ['Intro5', 'Plain1']);
  assert.deepEqual(outlineOf('### [{{ Credits}}{{ 3}}](#p3)').map(h => h.text), ['Credits 3']);
}

console.log('book renderer: all checks passed');

// ---- The outline (docs/BOOK_EXPORT.md 52): headings as the renderer reads them ----
{
  const { outlineOf, pageStarts } = globalThis.CodexBook;
  const md = "# T\n\n{{secret\n## In secret\ntext\n}}\n\n```\n## fenced\n```\n\nSetext\n------\n\n<h2>raw</h2>\n\n\\page\n\n### After break\n\nمرحبا\n=====\n";
  const heads = outlineOf(md);
  assert.deepEqual(heads.map(h => [h.level, h.text, h.page]), [[1, 'T', 0], [2, 'In secret', 0], [2, 'Setext', 0], [2, 'raw', 0], [3, 'After break', 1], [1, 'مرحبا', 1]],
    'a fence hides its heading; a setext heading, a heading in a secret and a raw one are seen');
  for (const h of heads.filter(h => h.text !== 'raw' && h.text !== 'Setext')) assert.ok(md.slice(h.offset).startsWith('#') || md.slice(h.offset).startsWith('مرحبا'), 'offset of ' + h.text);
  assert.ok(md.slice(heads[2].offset).startsWith('Setext'));
  assert.ok(md.slice(heads[3].offset).startsWith('<h2>'));
  assert.deepEqual(pageStarts(md), [0, md.indexOf('\\page')]);
  assert.deepEqual(outlineOf(''), []);
  // A title is words only, and cut short.
  const long = outlineOf('# **Bold** [link](https://evil.example/x) <b>x</b> ' + 'a'.repeat(300));
  assert.ok(!/[*<\]]|evil/.test(long[0].text) && long[0].text.length <= 120);
  // A "\page" inside a fence still splits (as the renderer splits), and what the split leaves of the fence is code to the preview and to the outline.
  assert.deepEqual(outlineOf('# A\n\n```\n\\page\n```\n\n## B').map(h => h.text), ['A']);
}
