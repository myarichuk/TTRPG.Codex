// Arranging on the page (docs/BOOK_EXPORT.md 67): a stain, a picture, a note or a box is clicked in the preview, then dragged, sized and turned, and
// its markup gets the values Homebrewery's own would have (top, left, width, rotate). Nothing is stored beside the text: what is selected is what the
// cursor is in, and each gesture is one edit.

// What holds the book together, or is only a sign to the theme: it is arranged only when the GM wrote a place in it. Any other block can be, whichever
// theme or brew it comes from.
const STRUCTURE = new Set(['chapter', 'entry', 'toc', 'index', 'wide', 'columnSplit', 'page-border', 'properties', 'frontCover', 'insideCover', 'partCover', 'backCover']);
const PICTURES = new Set(['portrait', 'place', 'spot']);
// The generator's own picture blocks, which the theme places.
const FIXED = new Set(['cover-art', 'chapter-art']);
const PLACE = ['position', 'top', 'left', 'right', 'bottom'];
const MARK = 'book-at-';

// ---- The markup ----

// Comments and code are text, whatever is written in them.
const blank = text => text.replace(/<!--[\s\S]*?(?:-->|$(?![\s\S]))|^(```+|~~~+)[^\n]*\n[\s\S]*?(?:^\1[^\n]*$|$(?![\s\S]))|(`+)(?!`)[^\n]*?[^`\n]\2(?!`)/gm, m => m.replace(/[^\n]/g, ' '));

/** The names and values of a block's opening line or a picture's braces, as marked-hbfm splits them; written back, only what changed differs. */
export const properties = text => (text.match(/(?:[^, ":=]+|[:=](?:"[^"]*"|))+/g) || []).map(t => {
  const i = t.indexOf(':');
  return i < 0 || t.includes('=') ? [t, null] : [t.slice(0, i), t.slice(i + 1).replace(/^"|"$/g, '')];
});
const written = list => list.map(([k, v]) => v == null ? k : `${k}:${/^[\w\-()#%.]*$/.test(v) ? v : `"${v}"`}`).join(',');
export const value = (list, name) => list?.find(p => p[0] === name)?.[1] ?? null;

const IMAGE = String.raw`!\[(?:\\.|[^\]\\\n])*\]\((?:[^()\n]|\([^()\n]*\))*\)(?: *\{((?:[:=]"[^"\n]*"|[^"\n{}])*)\})?`;
const TOKEN = new RegExp(String.raw`\{\{((?:[:=]"[^"\n]*"|[^"\s{}])*)|${IMAGE}`, 'g');

/**
 * What can be arranged in a chapter's text, in order: `kind` (stain, mask, picture, note, box), `at` and `to` (the whole of it), `block` and `image`:
 * where the values of each stand and what they are ({from, to, list}). A mask holds a picture, and has both.
 */
export function placed(markdown) {
  const text = blank(markdown);
  const out = [];
  let skip = 0;
  for (const m of text.matchAll(TOKEN)) {
    const at = m.index, end = at + m[0].length;
    if (m[1] === undefined) {
      // A picture block's own picture goes where its block goes.
      if (at < skip) continue;
      out.push({ kind: 'picture', at, to: end, image: braces(m[0], m[2], at) });
      continue;
    }
    const list = properties(m[1]);
    const names = list.filter(p => p[1] === null).map(p => p[0]);
    const to = closing(text, at);
    if (!to) continue;
    if (names.some(n => FIXED.has(n))) { skip = to; continue; }
    const block = { from: at + 2, to: end, list };
    const mask = names.find(n => /^imageMask(Edge|Corner|Center)\w*$/.test(n));
    const stain = names.find(n => /^watercolor\d*$/.test(n));
    if (mask) {
      const image = new RegExp(IMAGE).exec(text.slice(end, to));
      skip = to;
      out.push({ kind: 'mask', name: mask, at, to, block, image: image ? braces(image[0], image[1], end + image.index) : null });
    } else if (stain) out.push({ kind: 'stain', name: stain, at, to, block });
    else if (names.some(n => PICTURES.has(n))) { skip = to; out.push({ kind: 'picture', at, to, block }); }
    else if (list.some(p => PLACE.includes(p[0])) || !names.some(n => STRUCTURE.has(n)) && alone(text, at, end)) out.push({ kind: names.includes('note') ? 'note' : 'box', at, to, block });
  }
  return out;
}

// A block, and not some words given a class within a line ("{{color:red so}}"): its opening has its line to itself.
const alone = (text, at, end) => /(?:^|\n)[ \t]*$/.test(text.slice(Math.max(0, at - 40), at)) && /^(?:}})?[ \t]*(?:\n|$)/.test(text.slice(end, end + 40));

// A picture's braces: where what is in them stands, or where they would be.
function braces(all, inner, at) {
  const end = at + all.length;
  return inner === undefined ? { from: end, to: end, list: [], none: true } : { from: end - 1 - inner.length, to: end - 1, list: properties(inner), braced: true };
}

// Where the block that opens at `at` closes; 0 while it does not (it is being typed).
function closing(text, at) {
  let depth = 0;
  for (const m of text.slice(at).matchAll(/\{\{|\}\}/g)) if ((depth += m[0] === '{{' ? 1 : -1) === 0) return at + m.index + 2;
  return 0;
}

/** The chapters with a class (`book-at-N`) on everything that can be arranged, so the drawn element says which of `items` it is. */
export function marked(chapters) {
  const items = [];
  return {
    items,
    chapters: chapters.map(c => {
      let out = '', from = 0;
      for (const item of placed(c.markdown)) {
        const n = MARK + (items.push({ ...item, section: c.section }) - 1);
        const spot = item.block ?? item.image;
        // After the block's name; before a block's values when it has none ("{{columns:2").
        const cut = item.block && spot.list[0]?.[1] === null ? spot.from + (/^[^,:=\s]*/.exec(c.markdown.slice(spot.from, spot.to))[0].length) : spot.from;
        out += c.markdown.slice(from, cut) + (item.block ? (cut > spot.from ? ',' + n : n + ',') : spot.none ? `{${n}}` : spot.list.length ? n + ',' : n);
        from = cut;
      }
      return { ...c, markdown: out + c.markdown.slice(from) };
    })
  };
}

/** A mark that ended up in the words after all (markup the renderer reads as text) is taken out of them. */
export function unmark(root) {
  if (!root.textContent.includes(MARK)) return;
  const walk = root.ownerDocument.createTreeWalker(root, 4);
  while (walk.nextNode()) walk.currentNode.data = walk.currentNode.data.replace(/\{book-at-\d+\}|,book-at-\d+|book-at-\d+,?/g, '');
}

/** Which of a block's lines (0 is its first) holds the words drawn as `words`: a list's item, a table's row, a paragraph in a box. */
export function lineOf(lines, words) {
  const letters = t => t.replace(/\]\([^)]*\)|\{\{[^\s{}]*/g, '').replace(/[^\p{L}\p{N}]/gu, '').toLowerCase();
  const start = letters(words ?? '').slice(0, 24);
  return start ? Math.max(0, lines.findIndex(l => { const t = letters(l); return t && (t.includes(start) || t.length > 3 && start.startsWith(t)); })) : 0;
}

/** The edits that give `part` (an item's block or image) new values; a null takes one out. */
export function edits(part, values) {
  const list = part.list.map(p => [...p]);
  for (const [k, v] of Object.entries(values)) {
    const i = list.findIndex(p => p[0] === k && p[1] !== null);
    if (v == null) { if (i >= 0) list.splice(i, 1); } else if (i >= 0) list[i][1] = v; else list.push([k, v]);
  }
  const text = written(list);
  // Braces with nothing in them would print.
  if (part.braced && !text) return [{ from: part.from - 1, to: part.to + 1, insert: '' }];
  return [{ from: part.from, to: part.to, insert: part.none ? (text ? `{${text}}` : '') : text }];
}

const PX = { px: 1, '': 1, cm: 96 / 2.54, mm: 96 / 25.4, in: 96, pt: 96 / 72 };
const unit = v => /[a-z%]*$/i.exec(v)[0];
const round = (n, u) => String(Number(n.toFixed(u === 'px' || u === '' ? 0 : u === 'mm' || u === '%' || u === 'pt' ? 1 : 2)));
/** `v` moved by `d` pixels in the unit it is written in (`whole`: what 100% is); null for a value that is not a plain length. */
export function add(v, d, whole) {
  const u = unit(v), n = parseFloat(v);
  if (!Number.isFinite(n) || !(u === '%' || u in PX)) return null;
  return round(n + (u === '%' ? d / whole * 100 : d / PX[u]), u) + (u || 'px');
}
/** `v` times `f`, in its own unit. */
export function times(v, f) {
  const u = unit(v), n = parseFloat(v);
  return Number.isFinite(n) && (u === '%' || u in PX) ? round(n * f, u) + (u || 'px') : null;
}

// ---- The page ----

const CSS = `
#book-arrange-layer { position: absolute; top: 0; left: 0; overflow: clip; pointer-events: none; z-index: 2147483000; }
#book-arrange, #book-arrange-hint { position: absolute; box-sizing: border-box; margin: 0; border-radius: 2px; }
#book-arrange { outline: 2px solid #b3541e; outline-offset: 2px; box-shadow: 0 0 0 4px rgba(255, 255, 255, .7); cursor: move; touch-action: none; pointer-events: auto; }
#book-arrange:focus-visible { outline-width: 3px; }
#book-arrange-hint { outline: 2px dashed rgba(179, 84, 30, .75); pointer-events: none; }
#book-arrange[hidden], #book-arrange-hint[hidden] { display: none; }
#book-arrange i { position: absolute; width: 14px; height: 14px; margin: -7px; background: #fff; border: 2px solid #b3541e; touch-action: none; }
#book-arrange i::after { content: ""; position: absolute; inset: -8px; }
#book-arrange [data-act=size] { bottom: 0; right: 0; cursor: nwse-resize; }
#book-arrange.start [data-act=size] { right: auto; left: 0; cursor: nesw-resize; }
#book-arrange [data-act=turn] { top: -20px; left: 50%; border-radius: 50%; cursor: grab; }
.book-arrange-hover, .book-arrange-hover * { cursor: pointer; }
@media print { #book-arrange-layer { display: none; } }`;

/**
 * Arranging in one editor. `api`: text() (the chapter's text, null when it cannot be edited now), section(), cursor(), go(section) (opens a chapter),
 * edit(changes, cursor), bar (the toolbar's element, or null), labels, shape(name) (a stain's width to height), signal (ends it all).
 */
export function arranger(frame, api) {
  const { bar, labels, signal } = api;
  let doc = null, root = null, layer = null, box = null, hint = null;
  let items = [], sel = null, dropped = null, edge = false, gesture = null, timer = 0;

  const elementOf = n => root?.querySelector('.' + MARK + n) ?? null;
  const scale = () => { const p = root.querySelector('.page'); return p ? p.getBoundingClientRect().width / p.offsetWidth || 1 : 1; };
  // What is moved: a mask's picture, not the page-sized block round it.
  const target = (item, el) => item.kind === 'mask' ? el.querySelector('img, .art-missing') ?? el : el;
  const part = item => item.kind === 'mask' ? item.image ?? item.block : item.block ?? item.image;

  function angle(el) {
    const cs = doc.defaultView.getComputedStyle(el);
    const m = /^matrix\(([^,]+),([^,]+)/.exec(cs.transform);
    return (parseFloat(cs.rotate) || 0) + (m ? Math.atan2(+m[2], +m[1]) * 180 / Math.PI : 0);
  }

  // Where an item is on the screen, before it is turned; a stain as tall as its shape, for its box is 2000 pixels, and a masked picture cut to the page.
  function place(item, el) {
    const t = target(item, el), k = scale(), r = t.getBoundingClientRect(), turned = angle(t);
    let w = t.offsetWidth * k, h = t.offsetHeight * k;
    let x = r.left + (r.width - w) / 2, y = r.top + (r.height - h) / 2;
    if (item.kind === 'stain') {
      const aspect = api.shape(item.name);
      const shown = Math.min(h, w / aspect);
      w = Math.min(w, h * aspect);
      h = shown;
    } else if (item.kind === 'mask') {
      const p = el.closest('.page').getBoundingClientRect();
      const right = Math.min(x + w, p.right), bottom = Math.min(y + h, p.bottom);
      x = Math.max(x, p.left); y = Math.max(y, p.top);
      w = Math.max(24, right - x); h = Math.max(24, bottom - y);
    }
    return { x, y, w, h, turned };
  }

  function put(node, b) {
    const s = doc.scrollingElement;
    // As large as the pages and no larger: a frame that sticks out of the page would make them scroll sideways.
    layer.style.width = layer.style.height = '0';
    const { scrollWidth, scrollHeight } = s;
    layer.style.width = `${scrollWidth}px`;
    layer.style.height = `${scrollHeight}px`;
    Object.assign(node.style, { left: `${b.x + s.scrollLeft}px`, top: `${b.y + s.scrollTop}px`, width: `${b.w}px`, height: `${b.h}px`, rotate: `${b.turned}deg` });
    node.hidden = false;
  }

  /** What the cursor is in, found in the text as it is now; and the element drawn for it, when the drawing is of this text. */
  function find() {
    const text = api.text(), at = api.cursor();
    if (text == null || at == null || !root) return null;
    const all = placed(text);
    let i = -1;
    all.forEach((x, n) => { if (x.at < at && at < x.to && (i < 0 || x.at >= all[i].at)) i = n; });
    if (i < 0) return null;
    const own = items.map((x, n) => [x, n]).filter(([x]) => x.section === api.section());
    const el = own.length === all.length && own[i][0].kind === all[i].kind ? elementOf(own[i][1]) : null;
    return el ? { ...all[i], el, index: i } : null;
  }

  function show() {
    const now = find();
    if (now && now.at === dropped) return hide();
    dropped = null;
    if (!now || !now.el.getClientRects().length || !now.el.offsetWidth && !now.el.offsetHeight) return hide(); // some blocks draw nothing
    if (!sel || sel.at !== now.at || sel.kind !== now.kind) edge = false;
    sel = now;
    const at = part(sel);
    const absolute = doc.defaultView.getComputedStyle(target(sel, sel.el)).position === 'absolute';
    const right = absolute ? value(at.list, 'right') !== null && value(at.list, 'left') === null : doc.defaultView.getComputedStyle(sel.el).direction === 'rtl';
    box.classList.toggle('start', right);
    box.setAttribute('aria-label', `${labels[sel.kind] || sel.kind}. ${labels.keys || ''}`);
    put(box, place(sel, sel.el));
    if (!bar) return;
    bar.hidden = false;
    const name = bar.querySelector('[data-arrange-name]');
    if (name.textContent !== (labels[sel.kind] || '')) name.textContent = labels[sel.kind] || '';
    const colours = doc.defaultView.getComputedStyle(sel.el);
    for (const el of bar.querySelectorAll('[data-for]')) {
      const uses = el.dataset.for.split(' ');
      el.hidden = !(uses.includes(sel.kind) || uses.includes('lifted') && sel.kind !== 'stain' && sel.kind !== 'mask' && value(at.list, 'position') === 'absolute');
    }
    for (const el of bar.querySelectorAll('[data-do=picture], [data-do=edge]')) el.setAttribute('aria-pressed', String((el.dataset.do === 'edge') === edge));
    if (sel.kind === 'stain' && !bar.contains(document.activeElement?.closest('input') ?? null)) {
      bar.querySelector('[data-do=colour]').value = hex(colours.backgroundColor);
      bar.querySelector('[data-do=strength]').value = String(Math.round(parseFloat(colours.opacity) * 100));
    }
  }

  function hide() {
    sel = null;
    if (box) box.hidden = true;
    if (bar && !bar.hidden) bar.hidden = true;
  }

  // The smallest thing under a point: a note on a stain is the note. One that fills most of the page is meant only where nothing else is.
  function hit(x, y, on) {
    if (api.text() == null) return -1;
    let best = -1, area = Infinity;
    items.forEach((item, n) => {
      const el = elementOf(n);
      if (!el || !el.getClientRects().length) return;
      const b = place(item, el), a = -b.turned * Math.PI / 180;
      const dx = x - b.x - b.w / 2, dy = y - b.y - b.h / 2;
      const inside = Math.abs(dx * Math.cos(a) - dy * Math.sin(a)) <= b.w / 2 && Math.abs(dx * Math.sin(a) + dy * Math.cos(a)) <= b.h / 2;
      const p = el.closest('.page').getBoundingClientRect();
      if (!inside || x < p.left || x > p.right || y < p.top || y > p.bottom || b.w * b.h >= area) return;
      if (b.w * b.h > p.width * p.height / 2 && on !== box && !el.contains(on) && !on?.matches?.('.page, .columnWrapper')) return;
      best = n;
      area = b.w * b.h;
    });
    return best;
  }

  async function pick(n) {
    const { section } = items[n];
    const own = items.filter((x, i) => x.section === section && i < n).length;
    const top = doc.scrollingElement.scrollTop;
    if (section !== api.section()) await api.go(section);
    const text = api.text();
    const item = section === api.section() && text != null ? placed(text)[own] : null;
    if (!item) return;
    dropped = null;
    api.edit([], item.at + 1);
    doc.scrollingElement.scrollTop = top;
    show();
    box.focus({ preventScroll: true });
  }

  // ---- A gesture: from where the thing is, to where it is taken; the page shows it at once, the text gets it at the end ----

  function begin(act) {
    // As the text has it now: an undo may have changed it since it was drawn.
    const item = sel && api.text() != null ? find() : null;
    if (!item) return null;
    const t = target(item, item.el), k = scale(), at = part(item), list = at.list;
    const cs = doc.defaultView.getComputedStyle(t);
    const whole = t.offsetParent ?? item.el.closest('.page');
    const from = place(item, item.el);
    const g = { item, act, k, from, values: {}, blocks: {}, moved: false };
    const live = (el, values) => { for (const [name, v] of Object.entries(values)) el.style.setProperty(name, v); };
    let start = null;
    const lift = () => {
      const have = name => value(list, name);
      start = {};
      if (cs.position !== 'absolute') {
        // Out of the text's flow, where it stands: its width stays, and its place is measured from wherever its page counts from.
        start.position = 'absolute';
        if (have('width') === null) start.width = `${Math.round(t.offsetWidth)}px`;
      }
      const x = have('right') !== null && have('left') === null ? 'right' : 'left', y = have('bottom') !== null && have('top') === null ? 'bottom' : 'top';
      if (start.position || add(have(x) ?? '', 0, 1) === null || add(have(y) ?? '', 0, 1) === null) {
        const a = t.getBoundingClientRect();
        live(t, { ...start, left: '0px', top: '0px', right: 'auto', bottom: 'auto' });
        const b = t.getBoundingClientRect();
        start.left = `${Math.round((a.left - b.left) / k)}px`;
        start.top = `${Math.round((a.top - b.top) / k)}px`;
      } else {
        start[x] = have(x);
        start[y] = have(y);
      }
    };
    const size = f => {
      const w = value(list, 'width'), h = value(list, 'height'), out = {};
      if (w !== null) out.width = times(w, f);
      if (h !== null) out.height = times(h, f);
      if (!out.width && !out.height) out.width = `${Math.round(from.w / k * f)}px`;
      return out;
    };
    const own = name => parseFloat(value(item.block.list, name) ?? '') || 0;
    const onEdge = edge && item.kind === 'mask';

    g.to = (dx, dy, extra = {}) => {
      g.moved = true;
      dx /= k; dy /= k;
      const page = item.el.closest('.page');
      if (act === 'move' && onEdge) {
        if (/Edge/.test(item.name)) {
          const r = own('--rotation') * Math.PI / 180, v = value(item.block.list, '--offset') ?? '0%';
          const d = -Math.sin(r) * dx + Math.cos(r) * dy;
          g.blocks = { '--offset': add(v, unit(v) === '%' ? d : -d, page.offsetHeight) ?? v };
        } else {
          g.blocks = {
            '--offsetX': add(value(item.block.list, '--offsetX') ?? '0%', dx, page.offsetWidth) ?? '0%',
            '--offsetY': add(value(item.block.list, '--offsetY') ?? '0%', -dy, page.offsetHeight) ?? '0%'
          };
        }
        live(item.el, g.blocks);
      } else if (act === 'move') {
        if (!start) lift();
        const v = g.values = { ...start };
        if (v.right !== undefined) v.right = add(v.right, -dx, whole.clientWidth); else v.left = add(v.left, dx, whole.clientWidth);
        if (v.bottom !== undefined) v.bottom = add(v.bottom, -dy, whole.clientHeight); else v.top = add(v.top, dy, whole.clientHeight);
        live(t, v);
      } else if (act === 'size') {
        const a = from.turned * Math.PI / 180, side = box.classList.contains('start') ? -1 : 1;
        const w = from.w / k, f = Math.max(24 / w, 1 + side * (dx * Math.cos(a) + dy * Math.sin(a)) / w);
        if (onEdge) {
          g.blocks = Object.fromEntries(['--scaleX', '--scaleY'].map(n => [n, String(Number(((own(n) || 1) * f).toFixed(2)))]));
          live(item.el, g.blocks);
        } else live(t, g.values = size(f));
      } else {
        const base = item.kind === 'mask' ? own('--rotation') : from.turned;
        let d = Math.round(((base + extra.turn) % 360 + 540) % 360 - 180);
        if (extra.steps) d = Math.round(d / 15) * 15; else if (Math.abs(d) < 2 && !extra.exact) d = 0;
        if (item.kind === 'mask') live(item.el, g.blocks = { '--rotation': String(d) });
        else {
          g.values = { rotate: `${d}deg` };
          // A stain's box is 2000 pixels tall: with no height it would turn about a point far below the shape.
          if (item.kind === 'stain' && value(list, 'height') === null) g.values.height = `${Math.round(from.h / k)}px`;
          live(t, g.values);
        }
      }
      put(box, place(item, item.el));
    };
    g.end = () => {
      if (g.moved) change(item, g.values, g.blocks);
    };
    return g;
  }

  /** Writes values into the item's markup as one edit. The item is found again in the text: it may have moved while the gesture lasted. */
  function change(item, values, blocks = {}) {
    const text = api.text();
    const now = text == null ? null : find();
    if (!now || now.kind !== item.kind) return;
    const out = [];
    if (Object.keys(blocks).length && now.block) out.push(...edits(now.block, blocks));
    if (Object.keys(values).length) out.push(...edits(part(now), values));
    api.edit(out, now.at + 1);
  }

  function key(ev) {
    if (ev.key === 'Escape') {
      ev.preventDefault();
      settle();
      dropped = sel?.at ?? null;
      hide();
      api.focus();
      return;
    }
    if (!sel || ev.ctrlKey || ev.metaKey) return;
    if ((ev.key === 'Delete' || ev.key === 'Backspace') && ev.currentTarget === box) { ev.preventDefault(); settle(); act('delete'); return; }
    const step = ev.shiftKey ? 10 : 1;
    const by = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[ev.key];
    if (!by) return;
    ev.preventDefault();
    const doing = !ev.altKey ? 'move' : by[0] ? 'turn' : 'size';
    if (gesture?.act !== doing || !gesture.keys) { settle(); gesture = begin(doing); if (!gesture) return; gesture.keys = [0, 0]; }
    gesture.keys[0] += by[0];
    gesture.keys[1] += by[1];
    const [x, y] = gesture.keys, k = gesture.k, side = box.classList.contains('start') ? -1 : 1;
    if (doing === 'move') gesture.to(x * k, y * k);
    else if (doing === 'turn') gesture.to(0, 0, { turn: x, exact: true });
    else { const a = gesture.from.turned * Math.PI / 180; gesture.to(-y * k * Math.cos(a) * side, -y * k * Math.sin(a) * side); }
    clearTimeout(timer);
    // One edit for a run of presses.
    timer = setTimeout(settle, 500);
  }

  function settle() {
    clearTimeout(timer);
    const g = gesture;
    gesture = null;
    if (g?.keys) g.end();
  }

  function press(ev) {
    if (ev.button || !sel) return;
    ev.preventDefault();
    box.focus({ preventScroll: true });
    settle();
    const doing = ev.target.dataset.act || 'move', x0 = ev.clientX, y0 = ev.clientY;
    const g = gesture = begin(doing);
    if (!g) return;
    const r = g.from, cx = r.x + r.w / 2, cy = r.y + r.h / 2;
    const aim = e => Math.atan2(e.clientY - cy, e.clientX - cx) * 180 / Math.PI;
    const a0 = aim(ev);
    box.setPointerCapture(ev.pointerId);
    const move = e => {
      const dx = e.clientX - x0, dy = e.clientY - y0;
      if (gesture !== g || !g.moved && Math.hypot(dx, dy) < 4) return;
      g.to(dx, dy, { turn: aim(e) - a0, steps: e.shiftKey });
    };
    const up = e => {
      box.removeEventListener('pointermove', move);
      box.removeEventListener('pointerup', up);
      box.removeEventListener('pointercancel', up);
      if (gesture !== g) return;
      gesture = null;
      if (g.moved) return g.end();
      // A press without a drag: what lies on the selected thing (a picture on a note) can still be reached.
      const n = doing === 'move' ? hit(e.clientX, e.clientY, box) : -1;
      if (n >= 0 && elementOf(n) !== sel?.el) pick(n);
    };
    box.addEventListener('pointermove', move);
    box.addEventListener('pointerup', up);
    box.addEventListener('pointercancel', up);
  }

  // ---- The toolbar ----

  function act(what, input) {
    const now = sel && find(), text = api.text();
    if (!now || text == null) return;
    if (what === 'picture' || what === 'edge') { edge = what === 'edge'; show(); }
    else if (what === 'shape') {
      const [, name, n] = /^(\D+)(\d*)$/.exec(now.name) ?? [];
      if (!name) return;
      const next = name + ((Number(n) || 1) % api.shapes(name) + 1);
      const from = now.block.from + text.slice(now.block.from, now.block.to).indexOf(now.name);
      api.edit([{ from, to: from + now.name.length, insert: next }], now.at + 1);
    } else if (what === 'colour' || what === 'strength') {
      const values = what === 'colour' ? { 'background-color': input.value } : { opacity: `${input.value}%` };
      if (input.live) for (const [k, v] of Object.entries(values)) now.el.style.setProperty(k, v);
      else change(now, values);
    } else if (what === 'back') change(now, Object.fromEntries(PLACE.map(k => [k, null])));
    else if (what === 'copy') {
      const at = part(now), left = value(at.list, 'left'), shift = left !== null && add(left, 24, 816);
      let copy = text.slice(now.at, now.to);
      if (shift) { const [e] = edits(at, { left: shift }); copy = copy.slice(0, e.from - now.at) + e.insert + copy.slice(e.to - now.at); }
      api.edit([{ from: now.to, to: now.to, insert: '\n\n' + copy }], now.to + 3);
    } else if (what === 'delete') {
      // The line it stood on goes too, when nothing else is on it.
      let { at, to } = now;
      if ((at === 0 || text[at - 1] === '\n') && text[to] === '\n') while (text[to] === '\n' && to - now.to < 2) to++;
      api.edit([{ from: at, to, insert: '' }], at);
      hide();
      api.focus();
    }
  }

  if (bar) {
    bar.addEventListener('click', ev => {
      const b = ev.target.closest('button[data-do]');
      if (b && b.dataset.do !== 'move') { settle(); act(b.dataset.do); }
    }, { signal });
    bar.addEventListener('input', ev => { if (ev.target.dataset.do) act(ev.target.dataset.do, { value: ev.target.value, live: true }); }, { signal });
    bar.addEventListener('change', ev => { if (ev.target.dataset.do) act(ev.target.dataset.do, { value: ev.target.value }); }, { signal });
    // The arrow keys work on the move button too: the frame round the thing is inside the pages, a long way off with the keyboard.
    bar.querySelector('[data-do=move]').addEventListener('keydown', key, { signal });
  }

  return {
    /** The frame holds its page: the outline and its handles go in beside the book. */
    attach() {
      doc = frame.contentDocument;
      root = doc.getElementById('brew');
      const style = doc.createElement('style');
      style.textContent = CSS;
      doc.head.append(style);
      hint = doc.createElement('div');
      hint.id = 'book-arrange-hint';
      hint.hidden = true;
      box = doc.createElement('div');
      box.id = 'book-arrange';
      box.hidden = true;
      box.tabIndex = 0;
      box.setAttribute('role', 'group');
      box.innerHTML = '<i data-act="turn"></i><i data-act="size"></i>';
      layer = doc.createElement('div');
      layer.id = 'book-arrange-layer';
      layer.append(hint, box);
      doc.body.append(layer);
      box.addEventListener('pointerdown', press);
      box.addEventListener('keydown', key);
      doc.addEventListener('pointermove', ev => {
        if (gesture || ev.pointerType === 'touch') return;
        const n = box.contains(ev.target) ? -1 : hit(ev.clientX, ev.clientY, ev.target);
        root.classList.toggle('book-arrange-hover', n >= 0);
        if (n < 0) hint.hidden = true; else put(hint, place(items[n], elementOf(n)));
      });
      doc.addEventListener('pointerleave', () => { hint.hidden = true; });
    },
    /** The pages were drawn again, from chapters that `marked` gave these items. */
    drawn(list) {
      items = list;
      // One the drawing overtook has lost the element it moved: what it did so far is written.
      const g = gesture;
      gesture = null;
      clearTimeout(timer);
      if (g?.moved) g.end();
      if (hint) hint.hidden = true;
      if (box) show();
    },
    /** The pages were scaled, or the cursor moved. */
    refresh() { if (box && !gesture) show(); },
    /** The thing the cursor went into, brought into view: its frame, as a stain's element reaches far below the shape. One picked in the pages is in
     * view, and moving it from under the pointer would lose the drag that follows. */
    reveal() {
      if (sel && doc.activeElement !== box) box.scrollIntoView({ block: 'nearest' });
      return !!sel;
    },
    /** A click in the pages: true when it was on something that can be arranged. */
    click(ev) {
      if (box?.contains(ev.target)) return true;
      const n = hit(ev.clientX, ev.clientY, ev.target);
      if (n < 0) return false;
      pick(n);
      return true;
    },
    /** A drag or a run of arrow keys is on: the pages wait with drawing themselves again. */
    busy: () => !!gesture,
    settle
  };
}

const hex = c => '#' + (c.match(/[\d.]+/g) || [0, 0, 0]).slice(0, 3).map(x => Math.round(+x).toString(16).padStart(2, '0')).join('');
