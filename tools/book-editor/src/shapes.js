// Homebrewery's stains ({{watercolor3}}) and picture masks ({{imageMaskEdge2}}, {{imageMaskCorner5}}, {{imageMaskCenter1}}) by their own names
// (docs/BOOK_EXPORT.md 63). Blank's rules for them are Homebrewery's; the shapes are ours, drawn by tools/book-editor/shapes/draw.py, because
// Homebrewery's pictures have no licence. A shape is a picture whose transparency is the mask. blank.less reads each as a variable
// (`--book-watercolor3`), so a brew's own CSS that gives a name another mask still wins.

// How many of each Homebrewery has. Fewer of ours stand for them, over and over.
const NAMES = { watercolor: 12, imageMaskEdge: 8, imageMaskCorner: 37, imageMaskCenter: 16 };
const USED = '[class*="watercolor"], [class*="imageMask"]';

/** Our shape for one of Homebrewery's names, or undefined: `shapes` = { watercolor: [data URL, …], imageMaskEdge: […], … }. */
export function shapeFor(shapes, name, number) {
  const ours = shapes?.[name];
  return ours?.length ? ours[(number - 1) % ours.length] : undefined;
}

/** Gives the page the shapes its text uses, and only those. Returns whether it uses any (the editor fetches the shapes for the first one). */
export function placeShapes(doc, root, shapes) {
  const names = new Set();
  let used = false;
  for (const el of root.querySelectorAll(USED)) {
    used = true;
    for (const c of el.classList) {
      const [, name, n] = /^(watercolor|imageMask(?:Edge|Corner|Center))(\w*)$/.exec(c) ?? [];
      if (!name) continue;
      if (/^\d+$/.test(n) && n >= 1 && n <= NAMES[name]) names.add(`${name}${Number(n)}`);
      // A stain Homebrewery has no picture for is its first one there.
      else if (name === 'watercolor') names.add('watercolor1');
      else if (n === 'special') names.add('imageMaskCenterspecial');
    }
  }
  let style = doc.getElementById('book-shapes');
  if (!style) {
    style = doc.createElement('style');
    style.id = 'book-shapes';
    doc.head.append(style);
  }
  const rules = [...names].map(full => {
    const [, name, n] = /^(\D+?)(\d+|special)$/.exec(full);
    const uri = shapeFor(shapes, name, n === 'special' ? 1 : Number(n));
    return uri ? `--book-${full}:url(${uri});` : '';
  }).join('');
  const css = rules ? `:root{${rules}}` : '';
  if (style.textContent !== css) style.textContent = css;
  return used;
}

// ---- For the PDF: the shapes cut into the pictures ----
// Chrome writes a CSS mask into a PDF as a soft mask over a group, which some viewers draw wrong (docs/BOOK_EXPORT.md 46) and which leaves a
// hairline round the picture. A picture with its own transparency has neither trouble, so each stain and masked picture becomes one.

// 150 dots per inch: paintings, and a page of one at 300 takes 15 MB with its transparency.
const SCALE = 150 / 96;
const MAX_SIDE = 4096;

/** Every stain and masked picture as a plain picture with transparency. One that cannot be cut (another kind of mask, words inside) keeps its mask. */
export async function cutShapes(doc, root) {
  // A brew's CSS masks pictures of its own too (a chapter's opening picture), and those before the shapes round them.
  for (const el of [...root.querySelectorAll('img'), ...root.querySelectorAll(USED)]) {
    try {
      const cs = doc.defaultView.getComputedStyle(el);
      const mask = /^url\("(data:image\/[^"]+)"\)(?:, none)*$/.exec(cs.maskImage || cs.webkitMaskImage)?.[1];
      if (!mask) continue;
      const shape = await load(doc, mask);
      if (el.localName === 'img' || el.matches('[class*="imageMask"]')) await cutPictures(doc, el, cs, shape);
      else cutStain(doc, el, cs, shape);
    } catch (e) {
      console.warn('A shape is printed as a mask', e);
    }
  }
}

async function load(doc, uri) {
  const img = doc.createElement('img');
  img.src = uri;
  await img.decode();
  return img;
}

function cutStain(doc, el, cs, shape) {
  if (cs.backgroundImage !== 'none' || el.childElementCount || el.textContent.trim()) return;
  const [tile] = tiles(el, cs, shape);
  if (!tile || !/no-repeat/.test(cs.maskRepeat || cs.webkitMaskRepeat)) return;
  // The shape's own pixels are all the detail there is.
  const canvas = board(doc, tile.w, tile.h, Math.min(SCALE, Math.max(1, shape.naturalWidth / tile.w)));
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = cs.backgroundColor;
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.globalCompositeOperation = 'destination-in';
  ctx.drawImage(shape, 0, 0, canvas.width, canvas.height);
  set(el, { 'background': `url(${canvas.toDataURL('image/png')}) ${tile.x}px ${tile.y}px / ${tile.w}px ${tile.h}px no-repeat` });
  unmask(el);
}

async function cutPictures(doc, el, cs, shape) {
  const images = el.localName === 'img' ? [el] : [...el.querySelectorAll('img')];
  if (!images.length || el.textContent.trim()) return;
  const page = el.offsetParent;
  const place = matrix(doc, el, page);
  const cut = images.filter(i => i.naturalWidth && i.offsetWidth && i.offsetHeight).map(img => {
    const w = img.offsetWidth, h = img.offsetHeight;
    const scale = Math.min(SCALE, MAX_SIDE / Math.max(w, h));
    // The mask, as it falls on this picture's own box.
    const mask = board(doc, w, h, scale);
    const m = mask.getContext('2d');
    const to = matrix(doc, img, page).inverse().multiply(place);
    m.setTransform(new DOMMatrix().scale(scale).multiply(to));
    m.beginPath();
    m.rect(0, 0, el.offsetWidth, el.offsetHeight);
    m.clip();
    // A little over each other, or a line shows where two meet.
    for (const t of tiles(el, cs, shape)) m.drawImage(shape, t.x, t.y, t.w + 0.5, t.h);
    const canvas = board(doc, w, h, scale);
    const ctx = canvas.getContext('2d');
    const at = fitted(doc.defaultView.getComputedStyle(img), img, w, h);
    ctx.imageSmoothingQuality = 'high';
    ctx.scale(scale, scale);
    ctx.drawImage(img, at.x, at.y, at.w, at.h);
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.globalCompositeOperation = 'destination-in';
    ctx.drawImage(mask, 0, 0);
    return { img, w, h, uri: canvas.toDataURL('image/png') };
  });
  for (const { img, w, h, uri } of cut) {
    set(img, { width: `${w}px`, height: `${h}px`, 'max-width': 'none', 'max-height': 'none', 'min-width': '0', 'min-height': '0', 'object-fit': 'fill' });
    img.src = uri;
    await img.decode();
  }
  unmask(el);
}

function board(doc, w, h, scale) {
  const canvas = doc.createElement('canvas');
  canvas.width = Math.max(1, Math.round(w * scale));
  canvas.height = Math.max(1, Math.round(h * scale));
  return canvas;
}

function set(el, styles) {
  for (const [name, value] of Object.entries(styles)) el.style.setProperty(name, value, 'important');
}

function unmask(el) {
  set(el, { '-webkit-mask-image': 'none', 'mask-image': 'none' });
}

// A computed length against `whole`: "50%", "12px", "calc(50% - 12px)".
function length(text, whole) {
  let sum = 0;
  for (const [, sign, n, unit] of text.replace(/calc\(|\)/g, '').matchAll(/([-+]?)\s*(-?[\d.]+(?:e-?\d+)?)(%|px)/g)) {
    sum += (sign === '-' ? -1 : 1) * Number(n) * (unit === '%' ? whole / 100 : 1);
  }
  return sum;
}

// "a b" at the space that is not inside calc().
const pair = text => text.split(',')[0].trim().match(/calc\([^)]*\)|\S+/g) ?? [];

/** Where the mask's shape falls in the element's box, as the browser lays it: once, or side by side for `repeat-x`. */
function tiles(el, cs, shape) {
  const W = el.offsetWidth, H = el.offsetHeight, ratio = shape.naturalWidth / shape.naturalHeight;
  const size = pair(cs.maskSize || cs.webkitMaskSize);
  let w, h;
  if (size[0] === 'contain' || size[0] === 'cover') {
    w = (size[0] === 'contain') === (W / H < ratio) ? W : H * ratio;
    h = w / ratio;
  } else {
    const auto = v => !v || v === 'auto';
    w = auto(size[0]) ? (auto(size[1]) ? shape.naturalWidth : length(size[1], H) * ratio) : length(size[0], W);
    h = auto(size[1]) ? w / ratio : length(size[1], H);
  }
  if (!(w > 0 && h > 0)) return [];
  const at = pair(cs.maskPosition || cs.webkitMaskPosition);
  let x = length(at[0] ?? '0px', W - w);
  const y = length(at[1] ?? '50%', H - h);
  const repeat = (cs.maskRepeat || cs.webkitMaskRepeat).split(',')[0].trim();
  if (/^no-repeat/.test(repeat)) return [{ x, y, w, h }];
  if (!/^repeat-x|^repeat no-repeat/.test(repeat)) throw new Error('mask-repeat: ' + repeat);
  const all = [];
  for (x -= Math.ceil(x / w) * w; x < W; x += w) all.push({ x, y, w, h });
  return all;
}

/** An element's own box to the box of `stop`, one of its containing blocks. */
function matrix(doc, el, stop) {
  let m = new DOMMatrix();
  for (let e = el; e !== stop; e = e.offsetParent) {
    if (!e) throw new Error('not placed on the page');
    const cs = doc.defaultView.getComputedStyle(e);
    const [ox, oy] = cs.transformOrigin.split(' ').map(parseFloat);
    const own = cs.transform === 'none' ? new DOMMatrix() : new DOMMatrix(cs.transform);
    m = new DOMMatrix().translate(e.offsetLeft + ox, e.offsetTop + oy).multiply(own).translate(-ox, -oy).multiply(m);
  }
  return m;
}

/** Where the picture is drawn in its box (`object-fit`, `object-position`). */
function fitted(cs, img, w, h) {
  const nw = Number(img.naturalWidth), nh = Number(img.naturalHeight);
  if (cs.objectFit === 'fill') return { x: 0, y: 0, w, h };
  const k = cs.objectFit === 'cover' ? Math.max(w / nw, h / nh) : cs.objectFit === 'none' ? 1
    : cs.objectFit === 'scale-down' ? Math.min(1, w / nw, h / nh) : Math.min(w / nw, h / nh);
  const at = pair(cs.objectPosition);
  return { x: length(at[0] ?? '50%', w - nw * k), y: length(at[1] ?? '50%', h - nh * k), w: nw * k, h: nh * k };
}
