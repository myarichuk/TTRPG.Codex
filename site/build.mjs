#!/usr/bin/env node
// Builds the website into site/dist: a plain static site for GitHub Pages.
//
//   src/content/<lang>/site.json   chrome and the home page (every language has the same shape)
//   src/content/<lang>/search.json what people type for a thing the site calls something else (assets/search.js)
//   src/content/<lang>/<page>.md   long-form pages (install, guide and the pages under it, make-a-system, whats-new) with a small front matter
//   the newest release              the cards of the game systems page (tools/release.mjs)
//   src/assets/                    CSS, JS, fonts, screenshots (copied as they are)
//
// Markdown extras: `[[ui:Some.Key]]` prints a button or menu name exactly as the app shows it in that
// language (read from the app's .resx files; an unknown key fails the build), `![caption](shot:name)`
// places a screenshot in that language, `> [!NOTE]` / `[!TIP]` / `[!WARNING]` make callouts, and a
// heading ending in `{#id}` gets a stable id that is the same in every language. `[text](#id)` finds the id on
// this page or on any page of the guide, and `[text](/install/#id)` is a page of the site in the same language.
import { cp, mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { Marked } from 'marked';
import hljs from 'highlight.js/lib/core';
import hljsYaml from 'highlight.js/lib/languages/yaml';
import hljsBash from 'highlight.js/lib/languages/bash';
import hljsJs from 'highlight.js/lib/languages/javascript';
import { loadRelease } from './tools/release.mjs';
import { loadStrings } from './tools/resx.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const SRC = join(here, 'src');
const DIST = join(here, 'dist');
const REPO = 'https://github.com/myarichuk/TTRPG.Codex';
const SITE_URL = (process.env.SITE_URL || 'https://myarichuk.github.io/TTRPG.Codex/').replace(/\/?$/, '/');
const LANGS = ['en', 'ru', 'he'];
// The guide's pages, in reading order, in the groups that `ui.guideGroups` names. Its front page comes before them.
const GUIDE_GROUPS = [['first-session', 'join'], ['characters', 'world', 'library', 'scripts', 'encounters'], ['table', 'book'], ['ai', 'settings', 'server']].map((g) => g.map((p) => `guide/${p}`));
const GUIDE = ['guide', ...GUIDE_GROUPS.flat()];
const DOCS = ['install', ...GUIDE, 'make-a-system'];
const PAGES = [...DOCS, 'whats-new', 'privacy']; // long pages; the last two are not in the reading order
// Code is coloured here, at build time (highlight.js, pinned in package.json); the page ships no script for it.
hljs.registerLanguage('yaml', hljsYaml);
hljs.registerLanguage('bash', hljsBash);
hljs.registerLanguage('js', hljsJs);
hljs.registerAliases(['sh', 'shell', 'zsh'], { languageName: 'bash' });
const problems = [];
const fail = (msg) => problems.push(msg);

// ---- inputs -------------------------------------------------------------------------------------
const read = (...p) => readFile(join(SRC, ...p), 'utf8');
const readJson = async (...p) => JSON.parse(await read(...p));

const icons = new Map();
{
  const razor = await readFile(join(here, '..', 'src', 'Codex.Web', 'Components', 'Layout', 'LucideIcon.razor'), 'utf8');
  for (const m of razor.matchAll(/\["([a-z0-9-]+)"\]\s*=\s*"((?:[^"\\]|\\.)*)"/g)) icons.set(m[1], m[2].replace(/\\"/g, '"'));
}
const icon = (name, cls = '') => {
  if (!icons.has(name)) { fail(`unknown icon "${name}" (the set is the one in LucideIcon.razor)`); return ''; }
  if (!/^[Mm][\d\s.,a-zA-Z-]*$/.test(icons.get(name))) fail(`icon "${name}" is not path data; LucideIcon.razor may have changed its format`);
  return `<svg class="icon ${cls}" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="${icons.get(name)}"/></svg>`;
};

const release = await loadRelease();
const shotSizes = await readJson('assets', 'shots', 'manifest.json');
const artSizes = await readJson('assets', 'art', 'manifest.json');
const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

const content = {};
for (const lang of LANGS) {
  const t = await readJson('content', lang, 'site.json');
  const docs = {};
  for (const d of PAGES) docs[d] = parseFrontMatter(await read('content', lang, `${d}.md`));
  const ui = await loadStrings(lang);
  content[lang] = { t: resolveUi(t, ui, lang), docs, ui, words: await readJson('content', lang, 'search.json') };
}

// A string in site.json may quote a button as {{ui:Some.Key}}; it is replaced by the app's own label.
function resolveUi(node, ui, lang) {
  if (typeof node === 'string') {
    return node.replace(/\{\{ui:([A-Za-z0-9_.-]+)\}\}/g, (_, key) => {
      if (!ui.has(key) || !ui.translated.has(key)) { fail(`${lang}: {{ui:${key}}} is not a translated key in the app's resources`); return key; }
      return ui.get(key);
    });
  }
  if (Array.isArray(node)) return node.map((x) => resolveUi(x, ui, lang));
  if (node && typeof node === 'object') return Object.fromEntries(Object.entries(node).map(([k, v]) => [k, resolveUi(v, ui, lang)]));
  return node;
}

function parseFrontMatter(text) {
  const m = /^---\n([\s\S]*?)\n---\n/.exec(text);
  if (!m) throw new Error('missing front matter');
  const meta = Object.fromEntries(m[1].split('\n').map((l) => { const i = l.indexOf(':'); return [l.slice(0, i).trim(), l.slice(i + 1).trim()]; }));
  return { meta, body: text.slice(m[0].length) };
}

// Every language must carry the same keys and list lengths as English, so no page silently falls back.
function sameShape(a, b, path, lang) {
  if (Array.isArray(a)) {
    if (!Array.isArray(b) || a.length !== b.length) return fail(`${lang}: ${path} should be a list of ${a.length}`);
    a.forEach((x, i) => sameShape(x, b[i], `${path}[${i}]`, lang));
  } else if (a && typeof a === 'object') {
    if (!b || typeof b !== 'object') return fail(`${lang}: ${path} should be an object`);
    for (const k of Object.keys(a)) { if (!(k in b)) fail(`${lang}: missing ${path}.${k}`); else sameShape(a[k], b[k], `${path}.${k}`, lang); }
    for (const k of Object.keys(b)) if (!(k in a)) fail(`${lang}: ${path}.${k} has no English counterpart`);
  } else if (typeof b !== typeof a || (typeof b === 'string' && !b.trim())) fail(`${lang}: ${path} is empty or the wrong type`);
}
for (const lang of LANGS.filter((l) => l !== 'en')) sameShape(content.en.t, content[lang].t, 't', lang);

// Section ids in the long-form pages must match across languages, so a language switch keeps the anchor.
const idsOf = (md) => [...md.matchAll(/^#{2,3} .*\{#([\w-]+)\}\s*$/gm)].map((m) => m[1]).join(',');
for (const d of PAGES) for (const lang of LANGS.filter((l) => l !== 'en')) {
  if (idsOf(content.en.docs[d].body) !== idsOf(content[lang].docs[d].body)) fail(`${lang}/${d}.md: section ids differ from English`);
}

// ---- urls ---------------------------------------------------------------------------------------
const dirOf = (lang, slug) => `${lang === 'en' ? '' : `${lang}/`}${slug ? `${slug}/` : ''}`;
const depth = (dir) => (dir ? dir.split('/').filter(Boolean).length : 0);
const rootOf = (dir) => '../'.repeat(depth(dir));
const link = (fromDir, toDir) => (rootOf(fromDir) + toDir) || './';

// Where each section of the guide lives, so a link needs only its id. A page's own name (#book) is its top.
const guideIds = new Map(GUIDE.slice(1).map((d) => [d.slice('guide/'.length), { slug: d, hash: '' }]));
for (const d of GUIDE) for (const id of idsOf(content.en.docs[d].body).split(',').filter(Boolean)) {
  if (guideIds.has(id) && !(guideIds.get(id).slug === d)) fail(`${d}.md: the id "${id}" is already used by ${guideIds.get(id).slug}`);
  guideIds.set(id, { slug: d, hash: `#${id}` });
}
function hrefFor(href, lang, slug) {
  const dir = dirOf(lang, slug);
  if (href.startsWith('/')) { const [path, hash] = href.slice(1).split('#'); return link(dir, dirOf(lang, path.replace(/\/$/, ''))) + (hash ? `#${hash}` : ''); }
  if (!href.startsWith('#') || !GUIDE.includes(slug)) return href;
  const to = guideIds.get(href.slice(1));
  if (!to) { fail(`${lang}/${slug}.md: no section "${href}" in the guide`); return href; }
  return to.slug === slug ? to.hash || '#main' : link(dir, dirOf(lang, to.slug)) + to.hash;
}

// ---- markdown -----------------------------------------------------------------------------------
function markdownFor(lang, slug) {
  const { t, ui } = content[lang];
  const root = rootOf(dirOf(lang, slug));
  let toc = [];

  const shotFigure = (name, caption) => {
    const known = lang !== 'en' && shotSizes[name] && existsShot(lang, name) ? lang : 'en';
    if (!shotSizes[name]) { fail(`${lang}: unknown screenshot "${name}"`); return ''; }
    const [w, h] = shotSizes[name];
    const src = `${root}assets/shots/${known}/${name}.webp`;
    const phone = name.startsWith('phone-');
    return `<figure class="shot${phone ? ' shot-phone' : ''}"><button class="zoom" type="button" data-caption="${esc(caption)}" aria-label="${esc(t.ui.zoom)}: ${esc(caption)}"><img src="${src}" width="${w}" height="${h}" alt="${esc(caption)}" loading="lazy" decoding="async"></button><figcaption aria-hidden="true">${esc(caption)}</figcaption></figure>`;
  };

  const marked = new Marked({
    gfm: true,
    extensions: [{
      name: 'ui', level: 'inline',
      start: (src) => src.indexOf('[[ui:'),
      tokenizer(src) { const m = /^\[\[ui:([A-Za-z0-9_.-]+)\]\]/.exec(src); return m ? { type: 'ui', raw: m[0], key: m[1] } : undefined; },
      renderer(tok) {
        if (!ui.has(tok.key) || !ui.translated.has(tok.key)) { fail(`${lang}: [[ui:${tok.key}]] is not a translated key in the app's resources`); return tok.key; }
        return `<span class="ui">${esc(ui.get(tok.key))}</span>`;
      },
    }],
    renderer: {
      heading({ tokens, depth: level }) {
        let html = this.parser.parseInline(tokens);
        const m = /\s*\{#([\w-]+)\}\s*$/.exec(html);
        if (m) html = html.slice(0, m.index);
        if (level <= 3) {
          if (!m) fail(`${lang}: heading "${html.replace(/<[^>]+>/g, '')}" has no {#id}`);
          else toc.push({ level, id: m[1], text: html.replace(/<[^>]+>/g, '') });
        }
        return `<h${level}${m ? ` id="${m[1]}"` : ''}>${html}</h${level}>\n`;
      },
      code({ text, lang: info }) {
        const name = (info || '').trim().split(/\s+/)[0];
        const colored = name && hljs.getLanguage(name) ? hljs.highlight(text, { language: name, ignoreIllegals: true }).value : esc(text);
        // A block with a long line scrolls sideways; make it reachable from the keyboard.
        const scrolls = text.split('\n').some((l) => l.length > 64);
        return `<div class="codeblock"><pre${scrolls ? ' tabindex="0"' : ''}><code${name ? ` class="language-${esc(name)}"` : ''}>${colored}</code></pre>` +
          `<button class="btn btn-small copy" type="button" data-copy data-copied="${esc(t.ui.copied)}">${icon('copy')}<span data-label>${esc(t.ui.copy)}</span></button></div>\n`;
      },
      blockquote({ tokens }) {
        const html = this.parser.parse(tokens);
        const m = /^<p>\[!(NOTE|TIP|WARNING)\](?:\s|<br>)*/.exec(html);
        if (!m) return `<blockquote>${html}</blockquote>\n`;
        const kind = m[1].toLowerCase();
        const glyph = { note: 'info', tip: 'sparkles', warning: 'alert-triangle' }[kind];
        return `<aside class="callout callout-${kind}"><p class="callout-title">${icon(glyph)}${esc(t.callouts[kind])}</p><p>${html.slice(m[0].length)}</aside>\n`;
      },
      image({ href, text }) {
        if (href.startsWith('shot:')) return shotFigure(href.slice(5), text);
        return `<img src="${esc(href)}" alt="${esc(text)}" loading="lazy">`;
      },
      paragraph({ tokens }) {
        const onlyImages = tokens.length > 0 && tokens.every((x) => x.type === 'image' || (x.type === 'text' && !x.raw.trim()));
        if (onlyImages) {
          const figures = tokens.filter((x) => x.type === 'image').map((x) => this.image(x));
          return figures.length > 1 ? `<div class="shot-pair">${figures.join('')}</div>\n` : `${figures[0]}\n`;
        }
        return `<p>${this.parser.parseInline(tokens)}</p>\n`;
      },
      link({ href, title, tokens }) {
        const text = this.parser.parseInline(tokens);
        const external = /^https?:/.test(href);
        return `<a href="${esc(hrefFor(href, lang, slug))}"${title ? ` title="${esc(title)}"` : ''}${external ? ' rel="noopener"' : ''}>${text}</a>`;
      },
    },
  });
  return { render: (md) => { toc = []; const html = marked.parse(md); return { html, toc }; } };
}

const shotFiles = new Set((await readdir(join(SRC, 'assets', 'shots'), { recursive: true })).map((f) => f.replace(/\\/g, '/')));
const existsShot = (lang, name) => shotFiles.has(`${lang}/${name}.webp`);

// ---- page shell ---------------------------------------------------------------------------------
const langNames = { en: 'English', ru: 'Русский', he: 'עברית' };
const langShort = { en: 'EN', ru: 'РУ', he: 'עב' };
// Paper is the default; the home page is painted for paper and has no dark version.
const themeScript = `try{var t=localStorage.getItem('codex-site-theme');document.documentElement.setAttribute('data-theme',t==='dark'?'dark':'light')}catch(e){}`;

// `lost` is the page for an address that does not exist. It is served at any depth, so its links start at <base>, and the other
// languages' links go to their home pages.
function shell({ lang, slug, title, description, body, jsonLd, lost = false }) {
  const { t } = content[lang];
  const dir = dirOf(lang, slug);
  const root = rootOf(dir);
  const same = lost ? '' : slug; // this page in another language
  const abs = (l) => `${SITE_URL}${dirOf(l, same)}`;
  const navItems = [
    ['', 'home', t.nav.home],
    ['install', 'install', t.nav.install],
    ['systems', 'systems', t.nav.systems],
    ['guide', 'guide', t.nav.guide],
    ['make-a-system', 'make-a-system', t.nav['make-a-system']],
  ];
  const page = slug || 'home';
  const banners = LANGS.filter((l) => l !== lang).map((l) => {
    const b = content[l].t.banner;
    return `<div class="lang-banner" data-for="${l}" hidden lang="${l}" dir="${l === 'he' ? 'rtl' : 'ltr'}"><div class="wrap"><span>${esc(b.text)}</span><a class="btn btn-small" href="${link(dir, dirOf(l, slug))}" hreflang="${l}" data-lang-link>${esc(b.cta)}</a><button type="button">${esc(b.dismiss)}</button></div></div>`;
  }).join('');
  return `<!doctype html>
<html lang="${lang}" dir="${lang === 'he' ? 'rtl' : 'ltr'}" data-theme="light">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
${lost ? `<base href="${new URL(SITE_URL).pathname}${dir}">` : ''}
<title>${esc(title)}</title>
<meta name="description" content="${esc(description)}">
${lost ? '<meta name="robots" content="noindex">' : `<link rel="canonical" href="${abs(lang)}">
${LANGS.map((l) => `<link rel="alternate" hreflang="${l}" href="${abs(l)}">`).join('\n')}
<link rel="alternate" hreflang="x-default" href="${abs('en')}">`}
<meta property="og:type" content="website">
<meta property="og:site_name" content="TTRPG.Codex">
<meta property="og:title" content="${esc(title)}">
<meta property="og:description" content="${esc(description)}">
<meta property="og:url" content="${abs(lang)}">
<meta property="og:image" content="${SITE_URL}assets/og.jpg">
<meta property="og:locale" content="${t.locale}">
<meta name="twitter:card" content="summary_large_image">
<meta name="theme-color" content="#212829">
<link rel="icon" href="${root}assets/icon.svg" type="image/svg+xml">
<link rel="icon" href="${root}assets/favicon.png" sizes="32x32" type="image/png">
<link rel="preload" href="${root}assets/fonts/im-fell-english/im-fell-english-latin-400-normal.woff2" as="font" type="font/woff2" crossorigin>
<link rel="stylesheet" href="${root}assets/fonts.css">
<link rel="stylesheet" href="${root}assets/site.css">
${slug ? `<script>${themeScript}</script>` : ''}
${jsonLd ? `<script type="application/ld+json">${JSON.stringify(jsonLd)}</script>` : ''}
</head>
<body${slug ? '' : ' class="home"'}>
${lost ? '' : `<a class="skip" href="#main">${esc(t.nav.skip)}</a>`}
${slug === '' ? banners : ''}
<header class="site-header${slug ? '' : ' night'}">
<div class="wrap header-row">
<a class="brand" href="${link(dir, dirOf(lang, ''))}" aria-label="TTRPG.Codex — ${esc(t.nav.home)}"><img src="${root}assets/icon.svg" alt="" width="36" height="36"><span class="brand-name">TTRPG.Codex</span></a>
<nav class="nav" id="site-nav" aria-label="${esc(t.nav.label)}">
${navItems.map(([s, key, label]) => `<a href="${link(dir, dirOf(lang, s))}"${page === key ? ' aria-current="page"' : slug.startsWith(`${key}/`) ? ' aria-current="true"' : ''}>${esc(label)}</a>`).join('\n')}
<a href="${REPO}" rel="noopener">${esc(t.nav.github)}</a>
</nav>
<div class="tools">
<button class="icon-btn" type="button" data-search-open hidden aria-label="${esc(t.ui.search)}" aria-keyshortcuts="Control+K Meta+K" title="${esc(t.ui.search)}">${icon('search')}</button>
<div class="lang-switch" role="group" aria-label="${esc(t.nav.language)}">
${LANGS.map((l) => `<a href="${link(dir, dirOf(l, same))}" lang="${l}" hreflang="${l}" data-lang-link${l === lang ? ' aria-current="true"' : ''} title="${langNames[l]}"><span aria-hidden="true">${langShort[l]}</span><span class="visually-hidden">${langNames[l]}</span></a>`).join('')}
</div>
${slug ? `<button class="icon-btn theme-toggle" type="button" data-theme-toggle aria-label="${esc(t.nav.theme)}"><span class="sun">${icon('sun')}</span><span class="moon">${icon('moon')}</span></button>` : ''}
<button class="icon-btn menu-btn" type="button" data-menu-toggle aria-expanded="false" aria-controls="site-nav" aria-label="${esc(t.nav.menu)}">${icon('menu')}</button>
</div>
</div>
</header>
<main id="main">
${body}
</main>
${footer(lang, dir, slug, same)}
<dialog class="lightbox" aria-label="${esc(t.ui.zoom)}"><div class="bar"><span class="cap"></span><button class="icon-btn" type="button" data-close aria-label="${esc(t.ui.close)}">${icon('x')}</button></div><img alt=""></dialog>
<dialog class="search-box" aria-label="${esc(t.ui.search)}"><form class="search" role="search" data-search="${root}assets/search/${lang}.json" data-base="${link(dir, dirOf(lang, ''))}" data-none="${esc(t.ui.searchNone)}" data-found="${esc(t.ui.searchFound)}" data-many="${esc(t.ui.searchMany)}">
<div class="search-row">${icon('search')}<input id="search" type="search" autocomplete="off" spellcheck="false" aria-label="${esc(t.ui.search)}" placeholder="${esc(t.ui.search)}"><button class="icon-btn" type="button" data-close aria-label="${esc(t.ui.close)}">${icon('x')}</button></div>
<p role="status">${esc(t.ui.searchHint)}</p><ul></ul></form></dialog>
<script src="${root}assets/site.js" defer></script>
</body>
</html>
`;
}

function footer(lang, dir, slug, same) {
  const { t } = content[lang];
  return `<footer class="site-footer${slug ? '' : ' night'}"><div class="wrap">
<div class="footer-grid">
<div><p><strong class="brand-name" style="font-size:1.3rem;color:var(--text)">TTRPG.Codex</strong></p><p>${esc(t.footer.tagline)}</p><p>${esc(t.footer.license)}</p></div>
<div><h2>${esc(t.footer.project)}</h2><ul>
<li><a href="${REPO}" rel="noopener">${esc(t.footer.source)}</a></li>
<li><a href="${REPO}/releases" rel="noopener">${esc(t.footer.releases)}</a></li>
<li><a href="${REPO}/issues" rel="noopener">${esc(t.footer.issues)}</a></li>
<li><a href="${REPO}/blob/main/LEGAL.md" rel="noopener">${esc(t.footer.legal)}</a></li>
<li><a href="${link(dir, dirOf(lang, 'privacy'))}">${esc(t.footer.privacy)}</a></li>
<li><a href="${REPO}/tree/main/docs" rel="noopener">${esc(t.footer.docs)}</a></li>
</ul></div>
<div><h2>${esc(t.footer.site)}</h2><ul>
<li><a href="${link(dir, dirOf(lang, 'install'))}">${esc(t.nav.install)}</a></li>
<li><a href="${link(dir, dirOf(lang, 'systems'))}">${esc(t.nav.systems)}</a></li>
<li><a href="${link(dir, dirOf(lang, 'guide'))}">${esc(t.nav.guide)}</a></li>
<li><a href="${link(dir, dirOf(lang, 'make-a-system'))}">${esc(t.nav['make-a-system'])}</a></li>
<li><a href="${link(dir, dirOf(lang, 'whats-new'))}">${esc(content[lang].docs['whats-new'].meta.title)}</a></li>
${LANGS.filter((l) => l !== lang).map((l) => `<li><a href="${link(dir, dirOf(l, same))}" lang="${l}" hreflang="${l}">${langNames[l]}</a></li>`).join('\n')}
</ul></div>
</div>
<p class="footer-base">${esc(t.footer.base)} ${esc(t.footer.art)}</p>
</div></footer>`;
}

// Decoration beside text that says the same, so the alt text is empty.
const picture = (root, name, sizes, { eager = false } = {}) => {
  if (!artSizes[name]) return '';
  const [w, h] = artSizes[name];
  const src = `${root}assets/art/${name}`;
  return `<img class="art art-${name}" src="${src}.webp" srcset="${src}-small.webp ${Math.floor(w / 2)}w, ${src}.webp ${w}w" sizes="${sizes}" width="${w}" height="${h}" alt=""${eager ? ' fetchpriority="high"' : ' loading="lazy"'} decoding="async">`;
};

// The download buttons, on the home page and the install page. They lead to the newest release's page; site.js points them at the files and
// adds the sizes. On a phone there is nothing to install, so a way to send the page to the computer comes first.
function downloads(lang, slug) {
  const { t } = content[lang];
  const d = t.download;
  const dir = dirOf(lang, slug);
  const button = (b, cls, glyph = '') => `<a class="${cls}" href="${REPO}/releases/latest" data-asset="${b.asset}">${glyph}<span>${esc(b.label)}</span><span class="size" dir="ltr" data-asset-size></span></a>`;
  return `<div data-release="https://api.github.com/repos/myarichuk/TTRPG.Codex/releases/latest">
<div class="panel on-phone" data-on-phone hidden><h3>${esc(d.phone.title)}</h3><p>${esc(d.phone.text)}</p><div class="cta-row"><button class="btn btn-primary" type="button" data-share="${link(dir, dirOf(lang, 'install'))}" data-copied="${esc(d.phone.copied)}">${esc(d.phone.send)}</button><a class="btn" href="${link(dir, dirOf(lang, 'guide/join'))}">${esc(d.phone.player)}</a></div></div>
<p class="release-line" hidden><span>${esc(d.latest)}</span><span data-release-version></span><span>${esc(d.published)} <span data-release-date></span></span><a href="${link(dir, dirOf(lang, 'whats-new'))}">${esc(content[lang].docs['whats-new'].meta.title)}</a></p>
<div class="platforms">${d.platforms.map((p) => `<div class="platform" data-os="${p.os}"><span class="pill" hidden>${esc(d.recommended)}</span><h3>${esc(p.name)}</h3><p class="sub">${esc(p.sub)}</p><div class="actions">${button(p.primary, 'btn btn-primary', icon('download'))}${button(p.secondary, 'btn')}</div></div>`).join('')}</div>
</div>`;
}

// ---- home ---------------------------------------------------------------------------------------
// The page follows the sample campaign from the screenshots. Paintings live in assets/art (tools/optimize-art.py adds one);
// a slot without its picture is left out, and the layout closes up around it.
function homePage(lang) {
  const { t } = content[lang];
  const dir = dirOf(lang, '');
  const root = rootOf(dir);
  const shot = (name, alt, cls = '') => {
    const useLang = existsShot(lang, name) ? lang : 'en';
    const [w, h] = shotSizes[name];
    const phone = name.startsWith('phone-');
    return `<figure class="shot${phone ? ' shot-phone' : ''}${cls}"><button class="zoom" type="button" data-caption="${esc(alt)}" aria-label="${esc(t.ui.zoom)}: ${esc(alt)}"><img src="${root}assets/shots/${useLang}/${name}.webp" width="${w}" height="${h}" alt="${esc(alt)}" loading="lazy" decoding="async"></button></figure>`;
  };
  const art = (name, sizes, options) => picture(root, name, sizes, options);
  const installHref = link(dir, dirOf(lang, 'install'));
  const text = (s, to) => `<h2>${esc(s.title)}</h2><p>${esc(s.text)}</p>${to ? `<p class="more"><a href="${link(dir, dirOf(lang, 'guide'))}${to}">${esc(s.link)}</a></p>` : ''}`;

  const hero = `<section class="hero night">${art('harbour', '100vw', { eager: true })}<div class="wrap"><div class="hero-text">
<h1>${esc(t.hero.title)}</h1>
<p class="lead">${esc(t.hero.lead)}</p>
<div class="cta-row"><a class="btn btn-primary" href="#download">${icon('download')}${esc(t.hero.primary)}</a><a class="btn" href="#play">${esc(t.hero.secondary)}</a></div>
<p>${esc(t.hero.note)} <a href="${link(dir, dirOf(lang, 'guide/join'))}">${esc(t.hero.player)}</a></p>
</div></div></section>`;

  const why = `<section class="scene" id="why"><div class="wrap">
<div class="scene-head">${text(t.why)}</div>
<div class="needs">${t.why.items.map((i) => `<div><h3>${esc(i.term)}</h3><p>${esc(i.text)}</p></div>`).join('')}</div>
</div></section>`;

  const play = `<section class="scene" id="play"><div class="wrap">
<div class="scene-head">${text(t.play, 'table/')}</div>
${art('fight', '(max-width: 1120px) 100vw, 1080px')}
<div class="duel">${art('aria', '(max-width: 860px) 80vw, 320px')}${shot('table', t.play.alt, ' shot-crop')}${art('wraith', '(max-width: 860px) 100vw, 400px')}</div>
</div></section>`;

  const notebook = `<section class="scene" id="notebook"><div class="wrap">
<div class="scene-head">${text(t.notebook, 'table/#notebook')}</div>
${shot('notebook', t.notebook.alt)}
</div></section>`;

  const desk = art('desk', '(max-width: 860px) 100vw, 660px');
  const plot = `<section class="scene" id="plot"><div class="wrap pair">
${desk ? `${desk}<div class="stack">${text(t.plot, 'world/')}${shot('wiki-page', t.plot.alt)}</div>` : `<div class="stack">${text(t.plot, 'world/')}</div>${shot('wiki-page', t.plot.alt)}`}
</div></section>`;

  const side = (s) => `<div class="stack"><h3><span class="knows">${esc(s.label)}</span> ${esc(s.name)}</h3><p>${esc(s.text)}</p></div>`;
  const secrets = `<section class="secrets night" id="secrets"><div class="wrap">
<div class="scene-head">${text(t.secrets, 'world/#wiki-secrets')}</div>
<div class="faces">${side(t.secrets.players)}${art('bell-ringer', '(max-width: 860px) 100vw, 460px')}${side(t.secrets.gm)}</div>
</div></section>`;

  const pocket = `<section class="scene" id="pocket"><div class="wrap pair">
<div class="stack">${text(t.pocket, 'join/')}${art('party', '(max-width: 860px) 100vw, 560px')}</div>
<div class="phones">${shot('phone-table', t.pocket.altTable)}${shot('phone-sheet', t.pocket.altSheet)}</div>
</div></section>`;

  const entry = (e) => `<p><strong>${esc(e.term)}</strong> ${esc(e.text)}${e.link ? `. <a href="${esc(e.link.href)}"${/^https:/.test(e.link.href) ? ' rel="noopener"' : ''}>${esc(e.link.label)}</a>` : ''}</p>`;
  const book = `<section class="scene" id="book"><div class="wrap pair pair-top">
<div class="stat-block"><h2><bdi>TTRPG.Codex</bdi></h2><p class="kind">${esc(t.block.kind)}</p>${t.block.facts.map(entry).join('')}<h3>${esc(t.block.actionsTitle)}</h3>${t.block.actions.map(entry).join('')}</div>
<div class="stack">${text(t.book, 'book/')}${shot('book-pages', t.book.alt)}</div>
</div></section>`;

  const download = `<section class="download night" id="download">${art('morning', '100vw')}<div class="wrap">
<div class="section-head"><h2>${esc(t.download.title)}</h2><p class="lead">${esc(t.download.lead)}</p></div>
${downloads(lang, '')}
<p>${esc(t.wip)}</p>
<p>${esc(t.download.unsigned)} <a href="${installHref}">${esc(t.download.installLink)}</a> · <a href="${REPO}/releases" rel="noopener">${esc(t.download.allReleases)}</a> · <a href="${installHref}#source">${esc(t.download.fromSource)}</a></p>
</div></section>`;

  const jsonLd = {
    '@context': 'https://schema.org', '@type': 'SoftwareApplication', name: 'TTRPG.Codex', applicationCategory: 'GameApplication',
    operatingSystem: 'Windows, macOS, Linux', description: t.meta.description, url: `${SITE_URL}${dir}`, inLanguage: lang,
    offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' }, license: 'https://polyformproject.org/licenses/noncommercial/1.0.0', image: `${SITE_URL}assets/og.jpg`,
  };
  return shell({ lang, slug: '', title: t.meta.title, description: t.meta.description, jsonLd, body: [hero, why, play, notebook, plot, secrets, pocket, book, download].join('\n') });
}

// The top of a long page: the title on a painting, or on plain paper while the page has none.
function docHead(lang, slug, title, lead, art = `head-${slug}`) {
  const image = picture(link(dirOf(lang, slug), ''), art, '100vw', { eager: true });
  return `<div class="doc-head${image ? ' painted night' : ''}">${image}<div class="wrap"><h1>${esc(title)}</h1><p class="lead">${esc(lead)}</p></div></div>`;
}

// What the SRD that comes with the app holds, counted the way systems.json counts the others.
const srd = join(here, '..', 'content', 'systems', 'srd5e', 'packs', 'srd-5.2.1');
const srdCounts = Object.fromEntries(await Promise.all(Object.entries({ class: 'classes', species: 'species', background: 'backgrounds', feat: 'feats', spell: 'spells', monster: 'monsters', 'magic-item': 'magic-items' })
  .map(async ([type, folder]) => [type, (await readdir(join(srd, folder))).filter((f) => f.endsWith('.yaml')).length])));

// ---- game systems -------------------------------------------------------------------------------
// One card for the system inside the app and one for each the newest release offers as a download.
function systemsPage(lang) {
  const { t } = content[lang];
  const g = t.gameSystems;
  const dir = dirOf(lang, 'systems');
  const list = new Intl.ListFormat(lang, { type: 'conjunction' });
  const number = new Intl.NumberFormat(lang);
  const legal = (s) => (/^https:\/\//.test(s.licenseUrl || '') ? `<a href="${esc(s.licenseUrl)}" rel="noopener">${esc(s.license)}</a>` : esc(s.license));
  // The same rounding as sizeText in site.js, which refreshes it.
  const size = (bytes) => new Intl.NumberFormat(lang, { style: 'unit', unit: bytes < 1e6 ? 'kilobyte' : 'megabyte', maximumFractionDigits: bytes < 1e6 ? 0 : 1 }).format(bytes / (bytes < 1e6 ? 1e3 : 1e6));
  const facts = (s) => {
    const counts = Object.entries(g.contentTypes).filter(([type]) => s.contents?.[type]).map(([type, label]) => `<li>${esc(label)}: <bdi>${number.format(s.contents[type])}</bdi></li>`);
    const rows = [
      s.version && [g.version, `<bdi data-system-version>${esc(s.version)}</bdi>`],
      counts.length && [g.contents, `<ul>${counts.join('')}</ul>`],
      s.languages?.length && [g.languages, esc(list.format(s.languages.map((l) => g.languageNames[l] ?? l)))],
      s.license && [g.license, legal(s)],
    ].filter(Boolean);
    return `<dl>${rows.map(([k, v]) => `<div><dt>${esc(k)}</dt><dd>${v}</dd></div>`).join('')}</dl>`;
  };
  const credits = (s) => (s.attribution ? `<details><summary>${esc(g.credits)}</summary><p lang="en" dir="ltr">${esc(s.attribution)}</p></details>` : '');
  const builtIn = { license: 'CC-BY-4.0', licenseUrl: 'https://creativecommons.org/licenses/by/4.0/legalcode', languages: LANGS, contents: srdCounts };
  const cards = [
    `<article class="panel system"><h3>${esc(g.builtIn.name)}</h3><p>${esc(g.builtIn.text)}</p>${facts(builtIn)}<p class="included">${icon('check')}${esc(g.included)}</p></article>`,
    ...release.systems.map((s) => `<article class="panel system" data-system="${esc(s.id)}"><h3><bdi>${esc(s.name)}</bdi></h3><p>${g.about[s.id] ? esc(g.about[s.id]) : `<span lang="en" dir="ltr">${esc(s.description ?? '')}</span>`}</p>${facts(s)}${credits(s)}<p><a class="btn btn-primary" href="${esc(s.href)}" data-system-file aria-label="${esc(g.download)}: ${esc(s.name)}">${icon('download')}${esc(g.download)}&nbsp;<span class="size">(<bdi data-system-size>${esc(size(s.size))}</bdi>)</span></a></p></article>`),
  ];
  const steps = (list) => `<ol>${list.map((s) => `<li>${esc(s)}</li>`).join('')}</ol>`;
  const { app, file } = g.install;
  const body = `${docHead(lang, 'systems', g.title, g.lead)}
<section class="section" id="list" aria-label="${esc(g.listTitle)}" data-release="https://api.github.com/repos/myarichuk/TTRPG.Codex/releases/latest"><div class="wrap">
<div class="section-head"><h2>${esc(g.listTitle)}</h2></div>
<div class="systems">${cards.join('\n')}</div>
</div></section>
<section class="section section-alt" id="install"><div class="wrap">
<div class="section-head"><h2>${esc(g.install.title)}</h2></div>
<div class="two-col">
<div class="panel system-how"><h3>${esc(app.title)}</h3>${steps(app.steps)}<p><a href="http://localhost:5080/systems/get" rel="noopener">${esc(app.open)}</a><br><span class="muted">${esc(app.openNote)}</span></p></div>
<div class="panel system-how"><h3>${esc(file.title)}</h3>${steps(file.steps)}</div>
</div>
<p class="muted" style="margin-block-start:1.5rem">${esc(g.install.note)}</p>
</div></section>
<section class="section" id="make"><div class="wrap"><div class="section-head"><h2>${esc(g.make.title)}</h2><p class="lead">${esc(g.make.text)}</p></div>
<p><a class="btn" href="${link(dir, dirOf(lang, 'make-a-system'))}">${esc(g.make.link)}</a></p></div></section>`;
  return shell({ lang, slug: 'systems', title: `${g.title} — TTRPG.Codex`, description: g.description, body });
}

// ---- documentation pages ------------------------------------------------------------------------
const rendered = new Map();
const render = (lang, slug) => {
  const key = `${lang}/${slug}`;
  if (!rendered.has(key)) rendered.set(key, markdownFor(lang, slug).render(content[lang].docs[slug].body));
  return rendered.get(key);
};

const plain = (html) => html.replace(/<figure[\s\S]*?<\/figure>|<button[\s\S]*?<\/button>/g, ' ').replace(/<\/?(?:span|strong|em|a|code|bdi)\b[^>]*>/g, '').replace(/<[^>]+>/g, ' ')
  .replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim();

// The sections of the guide, the install page and the page about making a system fold: a closed one shows its heading and how its text begins. On a page with `layout: steps` they are
// numbered steps, all but the last section: the first is open, and a button leads to the next. `open: a, b` in the front matter names
// sections that start open. site.js opens the section a link points into.
function fold(html, t, steps, open) {
  const wrap = (part, level, inner) => {
    const [h] = new RegExp(`^<h${level} id="[^"]+">[\\s\\S]*?</h${level}>`).exec(part);
    const body = part.slice(h.length);
    return { h, body: inner(body), hint: `<span class="hint" aria-hidden="true">${esc(plain(body.split('<h3 id=')[0]).slice(0, 160))}</span>` };
  };
  const parts = html.split(/(?=<h2 id=")/);
  const intro = parts[0].startsWith('<h2 id="') ? '' : parts.shift();
  return intro + parts.map((part, i) => {
    const { h, body, hint } = wrap(part, 2, (rest) => {
      const [start, ...subs] = rest.split(/(?=<h3 id=")/);
      return start + subs.map((sub) => { const s = wrap(sub, 3, (x) => x); return `<details class="fold fold-sub"><summary>${s.h}${s.hint}</summary><div class="fold-body">${s.body}</div></details>`; }).join('');
    });
    const next = steps && i < parts.length - 2 ? `<p><button class="btn btn-small" type="button" data-next-step hidden>${esc(t.ui.nextStep)}</button></p>` : '';
    return `<details class="fold"${(steps && i === 0) || open.includes(/id="([^"]+)"/.exec(h)[1]) ? ' open' : ''}><summary>${h}${hint}</summary><div class="fold-body">${body}${next}</div></details>`;
  }).join('\n');
}

function docPage(lang, slug) {
  const { t, docs } = content[lang];
  const dir = dirOf(lang, slug);
  const { meta } = docs[slug];
  const { html, toc } = render(lang, slug);
  const inGuide = GUIDE.includes(slug);
  const sections = `<ol>${toc.map((h) => `<li${h.level === 3 ? ' class="sub"' : ''}><a href="#${h.id}">${h.text}</a></li>`).join('')}</ol>`;
  // Inside the guide the sidebar lists its pages, with the open one's sections under it.
  const pageItem = (d) => `<li${d === slug ? ' class="open"' : ''}><a href="${link(dir, dirOf(lang, d))}"${d === slug ? ' aria-current="page"' : ''}>${esc(docs[d].meta.title)}</a>${d === slug && toc.length ? sections : ''}</li>`;
  const pages = `<ol class="pages">${pageItem('guide')}</ol>${GUIDE_GROUPS.map((g, n) => `<p class="group">${esc(t.ui.guideGroups[n])}</p><ol class="pages">${g.map(pageItem).join('')}</ol>`).join('')}`;
  const cards = slug === 'guide' ? GUIDE_GROUPS.map((g, n) => `<h2 class="cards-title">${esc(t.ui.guideGroups[n])}</h2><ul class="cards${n === 0 ? ' cards-start' : ''}">${g.map((d) => `<li><a href="${link(dir, dirOf(lang, d))}"><strong>${esc(docs[d].meta.title)}</strong><span>${esc(docs[d].meta.lead)}</span></a></li>`).join('')}</ul>`).join('\n') : '';
  const steps = meta.layout === 'steps';
  const folds = inGuide || meta.open;
  const foldAll = folds && toc.length > 2 && !steps ? `<p class="fold-all"><button class="btn btn-small" type="button" data-fold-all data-close="${esc(t.ui.closeAll)}" hidden>${esc(t.ui.openAll)}</button></p>` : '';
  const searchButton = `<button class="search-open" type="button" data-search-open hidden>${icon('search')}<span>${esc(t.ui.search)}</span><kbd aria-hidden="true">Ctrl K</kbd></button>`;
  const i = DOCS.indexOf(slug);
  const neighbour = (d, label) => (i >= 0 && d ? `<a href="${link(dir, dirOf(lang, d))}"><small>${esc(label)}</small>${esc(docs[d].meta.title)}</a>` : '<span></span>');
  const label = inGuide ? t.nav.guide : t.ui.toc;
  // Links to the time when the guide was one page (guide/#table) go on to the page that holds the section now.
  const moved = slug === 'guide' ? ` data-moved="${esc(JSON.stringify(Object.fromEntries([...guideIds].filter(([, to]) => to.slug !== 'guide').map(([id, to]) => [id, link(dir, dirOf(lang, to.slug)) + to.hash]))))}"` : '';
  const bodyHtml = `${docHead(lang, slug, meta.title, meta.lead)}
<div class="wrap doc-layout"${moved}>
<aside class="toc" aria-label="${esc(label)}">${searchButton}<h2>${esc(label)}</h2>${inGuide ? pages : sections}</aside>
<article class="prose${steps ? ' steps' : ''}">
<details class="toc-mobile"><summary>${esc(label)}</summary>${inGuide ? pages : sections}</details>
${cards}${foldAll}${(folds ? fold(html, t, steps, (meta.open ?? '').split(/,\s*/)) : html).replace('<!-- downloads -->', downloads(lang, slug))}
<div class="doc-nav">${neighbour(DOCS[i - 1], t.ui.previous)}${neighbour(DOCS[i + 1], t.ui.next)}</div>
<p class="muted" style="margin-block-start:2rem"><a href="${REPO}/edit/main/site/src/content/${lang}/${slug}.md" rel="noopener">${esc(t.ui.edit)}</a></p>
</article>
</div>`;
  return shell({ lang, slug, title: `${meta.title} — TTRPG.Codex`, description: meta.description, body: bodyHtml });
}

// What the search box reads: one row for each section of every long page and each game system, as [page, heading, address, text], and
// the words of search.json.
function searchIndex(lang) {
  const { t, docs, words } = content[lang];
  const g = t.gameSystems;
  const rows = DOCS.flatMap((d) => render(lang, d).html.split(/(?=<h[23] id=")/).map((part) => {
    const h = /^<h[23] id="([^"]+)">([\s\S]*?)<\/h[23]>/.exec(part);
    return [docs[d].meta.title, h ? plain(h[2]) : '', dirOf('en', d) + (h ? `#${h[1]}` : ''), h ? plain(part.slice(h[0].length)) : `${docs[d].meta.lead} ${plain(part)}`];
  }));
  const systems = [[g.title, '', 'systems/', g.lead], [g.title, g.builtIn.name, 'systems/#list', g.builtIn.text], ...release.systems.map((s) => [g.title, s.name, 'systems/#list', g.about[s.id] ?? s.description ?? ''])];
  // One row for "What's new": its short lines about old versions would push the guide's own sections down.
  const news = docs['whats-new'].meta;
  return { ...words, rows: [...rows, ...systems, [news.title, '', 'whats-new/', news.lead]] };
}

// The page for an address that does not exist, in every language at once: the address may not say which one was wanted.
function lostPage() {
  const { lost } = content.en.t;
  const line = (lang) => { const l = content[lang].t.lost; return `<li lang="${lang}" dir="${lang === 'he' ? 'rtl' : 'ltr'}"><h2>${esc(lang === 'en' ? langNames.en : l.title)}</h2><p>${esc(l.text)}</p><a class="btn${lang === 'en' ? ' btn-primary' : ''}" href="${link('404/', dirOf(lang, ''))}">${esc(l.home)}</a></li>`; };
  const body = `${docHead('en', '404', lost.title, lost.lead, 'head-systems')}
<div class="wrap"><ul class="lost">${LANGS.map(line).join('')}</ul></div>`;
  return shell({ lang: 'en', slug: '404', title: `${lost.title} — TTRPG.Codex`, description: `${lost.title}. ${lost.text}`, body, lost: true });
}

// ---- write --------------------------------------------------------------------------------------
await rm(DIST, { recursive: true, force: true });
await cp(join(SRC, 'assets'), join(DIST, 'assets'), { recursive: true });
const write = async (rel, text) => { const f = join(DIST, rel); await mkdir(dirname(f), { recursive: true }); await writeFile(f, text); };

const urls = [];
for (const lang of LANGS) {
  await write(`${dirOf(lang, '')}index.html`, homePage(lang));
  urls.push('');
  await write(`${dirOf(lang, 'systems')}index.html`, systemsPage(lang));
  for (const slug of PAGES) await write(`${dirOf(lang, slug)}index.html`, docPage(lang, slug));
  await write(`assets/search/${lang}.json`, JSON.stringify(searchIndex(lang)));
}
const slugs = ['', 'systems', ...PAGES];
await write('sitemap.xml', `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">
${slugs.flatMap((s) => LANGS.map((l) => `<url><loc>${SITE_URL}${dirOf(l, s)}</loc>${LANGS.map((a) => `<xhtml:link rel="alternate" hreflang="${a}" href="${SITE_URL}${dirOf(a, s)}"/>`).join('')}<xhtml:link rel="alternate" hreflang="x-default" href="${SITE_URL}${dirOf('en', s)}"/></url>`)).join('\n')}
</urlset>
`);
await write('robots.txt', `User-agent: *\nAllow: /\nSitemap: ${SITE_URL}sitemap.xml\n`);
await write('.nojekyll', '');
await write('404.html', lostPage());

if (problems.length) {
  console.error(`\n${problems.length} problem(s):\n${[...new Set(problems)].map((p) => `  - ${p}`).join('\n')}\n`);
  process.exit(1);
}
console.log(`Built ${LANGS.length * slugs.length} pages into ${DIST}`);
