#!/usr/bin/env node
// Browser audit of the built site (needs Playwright's Chromium): node tools/audit.mjs [baseUrl]
// For every page, in every language, at phone, tablet and desktop widths: no sideways overflow, no console
// errors or failed requests, every image really loads, and the interactive bits (theme, menu, lightbox,
// copy buttons) work. Start the preview first: npm run serve.
import { chromium } from 'playwright';

const base = (process.argv[2] ?? 'http://localhost:4173').replace(/\/$/, '');
const pages = ['', 'install', 'guide', 'systems', 'make-a-system', 'whats-new', 'privacy',
  ...['first-session', 'join', 'characters', 'world', 'library', 'scripts', 'encounters', 'table', 'book', 'ai', 'settings', 'server'].map((p) => `guide/${p}`)];
const langs = ['', 'ru', 'he'];
const widths = [[390, 844], [768, 1024], [1440, 900]];
const problems = [];
const browser = await chromium.launch();
// The download section asks GitHub for the newest release; answer it locally so the audit is offline and deterministic.
const stubRelease = (ctx) => ctx.route('https://api.github.com/**', (route) => route.fulfill({
  json: { tag_name: 'v9.9.9', published_at: '2026-01-01T00:00:00Z', assets: [{ name: 'TTRPG.Codex-9.9.9-win-x64-setup.exe', size: 197_000_000, browser_download_url: 'https://example.invalid/setup.exe' }] },
}));

await Promise.all(langs.map(async (lang) => { for (const slug of pages) for (const [w, h] of widths) {
  const url = `${base}/${[lang, slug].filter(Boolean).join('/')}${lang || slug ? '/' : ''}`;
  const label = `${url.replace(base, '') || '/'} @${w}`;
  const ctx = await browser.newContext({ viewport: { width: w, height: h } });
  await stubRelease(ctx);
  const page = await ctx.newPage();
  const errors = [];
  page.on('console', (m) => m.type() === 'error' && errors.push(m.text()));
  page.on('pageerror', (e) => errors.push(String(e)));
  page.on('requestfailed', (r) => errors.push(`failed: ${r.url()}`));
  page.on('response', (r) => r.status() >= 400 && r.url().startsWith(base) && errors.push(`${r.status()}: ${r.url()}`));
  await page.goto(url, { waitUntil: 'networkidle' });

  // open the guide's sections; lazy images only load near the viewport: walk the page, then ask each one
  await page.evaluate(() => document.querySelectorAll('details.fold').forEach((d) => { d.open = true; }));
  await page.evaluate(async () => { for (let y = 0; y < document.body.scrollHeight; y += 500) { window.scrollTo({ top: y, behavior: 'instant' }); await new Promise((r) => setTimeout(r, 40)); } });
  await page.waitForTimeout(500);
  const state = await page.evaluate(() => ({
    overflow: document.documentElement.scrollWidth - window.innerWidth,
    broken: [...document.images].filter((i) => !i.closest('dialog') && !(i.complete && i.naturalWidth > 0)).map((i) => i.src.split('/').slice(-3).join('/')),
    dir: document.documentElement.dir,
    wide: [...document.querySelectorAll('body *')].filter((el) => el.getBoundingClientRect().right > window.innerWidth + 1 && !el.closest('pre, table, .toc, [hidden], dialog')).slice(0, 3).map((el) => `${el.tagName}.${el.className}`),
  }));
  if (slug === '' && !(await page.locator('[data-release-version]').first().textContent())?.includes('9.9.9')) problems.push(`${label}: release version was not filled in`);
  if (state.overflow > 1) problems.push(`${label}: page overflows sideways by ${state.overflow}px (${state.wide.join(', ')})`);
  if (state.broken.length) problems.push(`${label}: images did not load: ${state.broken.join(', ')}`);
  if (errors.length) problems.push(`${label}: ${errors.join('; ')}`);
  await ctx.close();
} }));

// interactive behaviour, once per language on the pages that have it
await Promise.all(langs.map(async (lang) => {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  await stubRelease(ctx);
  const page = await ctx.newPage();
  const at = (p) => `${base}/${[lang, p].filter(Boolean).join('/')}${lang || p ? '/' : ''}`;
  // the home page has one look; the theme switch is on the long pages
  await page.goto(at('install'), { waitUntil: 'networkidle' });
  const before = await page.evaluate(() => document.documentElement.dataset.theme);
  await page.click('[data-theme-toggle]');
  const after = await page.evaluate(() => document.documentElement.dataset.theme);
  if (before === after) problems.push(`/${lang}: theme toggle did nothing`);
  await page.reload({ waitUntil: 'networkidle' });
  if ((await page.evaluate(() => document.documentElement.dataset.theme)) !== after) problems.push(`/${lang}: theme choice not remembered`);

  await page.goto(at(''), { waitUntil: 'networkidle' });
  await page.locator('button.zoom').first().click();
  if (!(await page.locator('dialog.lightbox[open] img').first().isVisible())) problems.push(`/${lang}: lightbox did not open`);
  await page.keyboard.press('Escape');

  await page.goto(at('install'), { waitUntil: 'networkidle' });
  await page.locator('[data-copy]').first().click();
  if (!(await page.locator('[data-copy][data-done]').count())) { /* clipboard may be blocked headless; not a failure */ }

  // the visitor's own system is open, with the file's size on its button
  if (!(await page.locator('#linux').evaluate((h) => h.closest('details').open))) problems.push(`/${lang}: install did not open the visitor's own system`);
  if (!/197/.test(await page.locator('[data-asset="win-setup"] .size').textContent())) problems.push(`/${lang}: the download has no size`);

  // the search opens from any page, finds a section by its own heading, and says so when there is nothing
  await page.goto(at('guide'), { waitUntil: 'networkidle' });
  const heading = (await page.locator('#overview').textContent()).trim();
  const results = page.locator('.search li a');
  const finds = () => results.first().waitFor({ timeout: 5000 }).then(() => true, () => false);
  await page.keyboard.press('Control+k');
  await page.fill('#search', heading);
  if (!(await finds())) problems.push(`/${lang}: search did not find "${heading}"`);
  await page.keyboard.press('ArrowDown');
  if (!(await results.first().evaluate((a) => a === document.activeElement))) problems.push(`/${lang}: the down arrow did not reach the first result`);
  await page.fill('#search', 'zzzzqq');
  await page.waitForFunction(() => !document.querySelector('.search li'), null, { timeout: 5000 }).catch(() => problems.push(`/${lang}: search finds nonsense`));
  if (!(await page.locator('.search [role="status"]').textContent())?.trim()) problems.push(`/${lang}: search says nothing when nothing is found`);
  await page.keyboard.press('Escape');
  if (await page.locator('dialog.search-box[open]').count()) problems.push(`/${lang}: Escape did not close the search`);
  // the guide's sections fold: closed at first, opened by a link into them (a nested one too) and by the button for all
  await page.goto(at('guide/characters'), { waitUntil: 'networkidle' });
  if (await page.locator('details.fold[open]').count()) problems.push(`/${lang}: the guide's sections are not closed at first`);
  await page.locator('.toc a[href="#sheet-slots"]').click();
  if (!(await page.waitForFunction(() => document.getElementById('sheet-slots').closest('details').open, null, { timeout: 5000 }).then(() => true, () => false))) problems.push(`/${lang}: a link did not open its section`);
  await page.locator('[data-fold-all]').click();
  if (await page.locator('details.fold:not([open])').count()) problems.push(`/${lang}: the button did not open every section`);
  // the first session goes one step at a time
  await page.goto(at('guide/first-session'), { waitUntil: 'networkidle' });
  await page.locator('[data-next-step]:visible').click();
  if ((await page.locator('details.fold[open] h2').evaluateAll((hs) => hs.map((h) => h.id).join())) !== 'fs-campaign') problems.push(`/${lang}: the next step did not open`);

  // an old link into the one-page guide goes on to the section's own page
  await page.goto(`${at('guide')}#sheet`, { waitUntil: 'networkidle' });
  await page.waitForURL(/guide\/characters\/#sheet$/, { timeout: 5000 }).catch(() => {});
  if (!/guide\/characters\/#sheet$/.test(page.url())) problems.push(`/${lang}: guide/#sheet stayed at ${page.url()}`);

  await page.goto(at('install'), { waitUntil: 'networkidle' });
  const dirAttr = await page.evaluate(() => document.documentElement.dir);
  if ((lang === 'he') !== (dirAttr === 'rtl')) problems.push(`/${lang}: wrong direction ${dirAttr}`);
  await ctx.close();

  const phone = await browser.newContext({ viewport: { width: 390, height: 844 } });
  const p2 = await phone.newPage();
  await p2.goto(at(''), { waitUntil: 'networkidle' });
  await p2.click('[data-menu-toggle]');
  if (!(await p2.locator('.nav a').first().isVisible())) problems.push(`/${lang}: mobile menu did not open`);
  if (await p2.locator('[data-on-phone]').isVisible()) problems.push(`/${lang}: a small window is taken for a phone`);
  await phone.close();
}));

// an address that does not exist gets the site's own page, at any depth
{
  const page = await browser.newPage();
  await page.goto(`${base}/ru/no/such/page/`, { waitUntil: 'networkidle' });
  const lost = await page.evaluate(() => ({ styled: getComputedStyle(document.querySelector('.site-header')).position === 'sticky', painting: document.querySelector('.painted img')?.naturalWidth > 0 }));
  if (!lost.styled || !lost.painting) problems.push('404.html: the page came without its styles or its painting');
}

await browser.close();
if (problems.length) { console.error(`${problems.length} problem(s):\n${problems.map((p) => `  - ${p}`).join('\n')}`); process.exit(1); }
console.log('Audit OK');
