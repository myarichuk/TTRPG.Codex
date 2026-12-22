// What the newest release offers: its tag and the game systems in its systems.json, the list the app itself reads.
//
// The build that publishes the site sets SITE_RELEASE=required, and then a release that cannot be read fails the build.
// Any other build (a pull request, a laptop with no connection) falls back to src/systems-sample.json and says so.
import { readFile } from 'node:fs/promises';

const API = 'https://api.github.com/repos/myarichuk/TTRPG.Codex/releases/latest';
const DOWNLOADS = 'https://github.com/myarichuk/TTRPG.Codex/releases/download/';
const FILE = /^system-[a-z0-9_-]+-[0-9A-Za-z.+-]+\.zip$/; // SystemCatalogFile.IsArchiveName in the app

async function get(url, headers = {}) {
  const r = await fetch(url, { headers: { 'User-Agent': 'ttrpg-codex-site', ...headers }, signal: AbortSignal.timeout(20_000) });
  if (!r.ok) throw new Error(`${url} answered ${r.status}`);
  return r.json();
}

async function newest() {
  const token = process.env.GITHUB_TOKEN;
  const release = await get(API, { Accept: 'application/vnd.github+json', ...(token ? { Authorization: `Bearer ${token}` } : {}) });
  const url = (name) => release.assets.find((a) => a.name === name)?.browser_download_url;
  const list = url('systems.json');
  if (!list) throw new Error(`release ${release.tag_name} has no systems.json`);
  const catalog = await get(list);
  if (catalog.format !== 1 || !Array.isArray(catalog.systems)) throw new Error('systems.json has a format this site does not read');
  for (const s of catalog.systems) if (!FILE.test(s.file) || !url(s.file)) throw new Error(`release ${release.tag_name} lists "${s.file}" but does not carry it`);
  return { tag: release.tag_name, systems: catalog.systems };
}

export async function loadRelease() {
  const sample = JSON.parse(await readFile(new URL('../src/systems-sample.json', import.meta.url), 'utf8'));
  let found = sample;
  try {
    found = await newest();
    // Releases up to 2.1.0 list fewer facts about a system; take the missing ones from the sample when it is the same version.
    found.systems = found.systems.map((s) => ({ ...sample.systems.find((x) => x.id === s.id && x.version === s.version), ...s }));
  } catch (e) {
    if (process.env.SITE_RELEASE === 'required') throw new Error(`Cannot read the newest release: ${e.message}`);
    console.warn(`Using the sample list of game systems (${e.message})`);
  }
  return { tag: found.tag, systems: found.systems.map((s) => ({ ...s, href: `${DOWNLOADS}${encodeURIComponent(found.tag)}/${encodeURIComponent(s.file)}` })) };
}
