// Arranging on the page (src/arrange.js, docs/BOOK_EXPORT.md 67): what in a chapter's text can be arranged, the edit that gives it a value, and the
// mark that ties what is drawn to its markup, which must not change what is drawn.
import assert from 'node:assert/strict';
import { add, edits, lineOf, marked, placed, properties, times, value } from './src/arrange.js';
import { pagesHtml } from './src/render.js';

const text = [
  '{{watercolor3,top:100px,left:90px,width:260px}}', '',
  '{{imageMaskEdge2,--offset:7cm,--rotation:0', '  ![A map](https://x.test/a.png){position:absolute,bottom:0,left:0,height:100%}', '}}', '',
  '{{note,scrap,rotate:4deg', '##### Title', 'Words with ![Vera](art:s1) in them.', '}}', '',
  '{{portrait,oval', '![Vera](art:s2)', '}}', '',
  '{{cover-art', '![Cover](art:s3)', '}}', '', '{{chapter,#ch-one', '# One', '}}', '',
  '![A \\] b](art:s4){width:80px}', '', '```', '{{note', 'code', '}}', '```', '', '`{{note}}`', '<!-- One line', '{{note', 'x', '}} -->', '',
  '{{logo,position:absolute,top:1cm,font-family:"Some, Face"', 'x', '}}', '', '{{note', 'still being typed'
].join('\n');

const items = placed(text);
assert.deepEqual(items.map(i => i.kind), ['stain', 'mask', 'note', 'picture', 'picture', 'picture', 'box']);
assert.equal(text.slice(items[1].at, items[1].to).split('\n').length, 3);
assert.equal(value(items[1].image.list, 'height'), '100%');
assert.equal(value(items[1].block.list, '--offset'), '7cm');
assert.equal(value(items[6].block.list, 'font-family'), 'Some, Face');

// Any block, whatever its name and theme; not what holds the book together, unless it is placed by hand, and not words given a class in a line.
const kinds = t => placed(t).map(i => i.kind);
for (const t of ['{{myframe,blue\nx\n}}', '{{seal}}\n', '{{\nx\n}}', '{{columns:2\nx\n}}', '{{wide,top:1cm\nx\n}}']) assert.deepEqual(kinds(t), ['box'], t);
for (const t of ['{{wide\nx\n}}', '{{frontCover}}', '{{page-border,vine}}', 'so {{color:red words}} here', '{{footnote PART 1}}']) assert.deepEqual(kinds(t), [], t);

const apply = (t, list) => [...list].sort((a, b) => b.from - a.from).reduce((s, e) => s.slice(0, e.from) + e.insert + s.slice(e.to), t);
// A value is changed, added or taken out where it stands, and the rest is as it was written.
let now = apply(text, edits(items[0].block, { left: '120px', rotate: '5deg', height: null }));
assert.ok(now.startsWith('{{watercolor3,top:100px,left:120px,width:260px,rotate:5deg}}\n'));
now = apply(text, edits(items[6].block, { top: '2cm' }));
assert.ok(now.includes('{{logo,position:absolute,top:2cm,font-family:"Some, Face"\n'));
assert.equal(now.length, text.length);
// A picture with no braces gets them, and braces left empty go.
now = apply(text, edits(items[3].image, { width: '90px' }));
assert.ok(now.includes('![Vera](art:s1){width:90px} in them'));
now = apply(text, edits(items[5].image, { width: null }));
assert.ok(now.includes('![A \\] b](art:s4)\n'));
assert.deepEqual(properties('a,b:1px,--x:"1, 2"'), [['a', null], ['b', '1px'], ['--x', '1, 2']]);

// In the unit it is written in.
assert.equal(add('1cm', 96 / 2.54, 0), '2cm');
assert.equal(add('10%', 50, 500), '20%');
assert.equal(add('10', 5, 0), '15px');
assert.equal(add('auto', 5, 0), null);
assert.equal(times('200px', 1.5), '300px');

// The line of a block that was clicked: an item, a row, a paragraph; the first when the words cannot be told.
const block = ['| Ship | Lost |', '|:--|:--|', '| Gannet | 1311 |', '- **Quick** [fox](#one)', 'שלום עולם'];
assert.equal(lineOf(block, 'Gannet 1311'), 2);
assert.equal(lineOf(block, 'Quick fox\n'), 3);
assert.equal(lineOf(block, 'שלום עולם'), 4);
assert.equal(lineOf(block, 'Something else'), 0);
assert.equal(lineOf(block, undefined), 0);

// Marked and drawn, every brew is the same page as without marks, and every item is on it once.
const same = md => {
  const m = marked([{ section: 'one', markdown: md }]);
  const html = pagesHtml(m.chapters[0].markdown);
  // The braces a picture is given put its attributes in another order; nothing else differs.
  const plain = t => t.replace(/ ?\bbook-at-\d+\b/g, '').replace(/ class=""/g, '')
    .replace(/<img ([^>]*)>/g, (_, a) => `<img ${(a.match(/[\w-]+="[^"]*"/g) || []).sort().join(' ')}>`);
  assert.equal(plain(html), plain(pagesHtml(md)));
  m.items.forEach((_, n) => assert.equal(html.match(new RegExp(`\\bbook-at-${n}\\b`, 'g'))?.length, 1, `item ${n}`));
  return m.items.length;
};
assert.equal(same(text), 7);
// Images and blocks where Markdown nests them.
same('{{wide,credits\n{{columns:2\nx\n}}\n}}\n\n{{myframe\ny\n}}\n\n{{\nz\n}}');
same('- a ![x](art:s1)\n- b\n\n| ![y](art:s2) | z |\n|:--|:--|\n| {{note a}} | b |\n\n> ![q](art:s3)\n\n{{note\n{{quote\nWords\n}}\n}}\n\n[![l](art:s4)](#one)\n\n![s](art:s5) {width:80px}\n\n![t](art:s6)\n{width:80px}\n');
console.log('arrange: ok');
