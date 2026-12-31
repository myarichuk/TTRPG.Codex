// Finds sections of the site for what a visitor types. site.js loads it the first time the search opens; tools/check.mjs runs it too.
//
// The index is assets/search/<lang>.json: `rows` of [page, heading, address, text], `ignore` (words that say nothing: how, the) and
// `synonyms` ({ "loot": ["items"] }: what people type, and what the site calls it).
//
// A typed word finds the words that begin with it, so "camp" finds "campaign". Endings are cut from it first ("levelling", "кампании"), and
// in Hebrew the letters joined to the front of a word are set aside. A word that finds nothing is taken for a slip of the finger.
const WORD = /[\p{L}\p{N}]+/gu;
const FINALS = { ך: 'כ', ם: 'מ', ן: 'נ', ף: 'פ', ץ: 'צ' };
export const fold = (s) => s.toLowerCase().normalize('NFKD').replace(/[\p{M}'’]/gu, '').replace(/[ךםןףץ]/g, (c) => FINALS[c]);
const wordsOf = (s) => fold(s).match(WORD) ?? [];

const ENDINGS = {
  en: /(?:ings?|ed|es|s)$/,
  // written as `fold` leaves them: й is и, ё is е
  ru: /(?:иями|ями|ами|ого|его|ому|ему|ыми|ими|ить|ать|ять|еть|ов|ев|еи|ои|ии|ыи|ая|яя|ое|ее|ые|ие|ую|юю|ам|ям|ах|ях|ом|ем|ия|ию|ть|а|я|о|е|ы|и|у|ю|ь)$/,
  he: /(?:יות|ות|ימ)$/,
};
const stem = (word, lang) => { const cut = word.replace(ENDINGS[lang], ''); return cut.length >= (lang === 'he' ? 3 : 4) ? cut : word; };
const bare = (word) => (word.length > 3 && /^[והבלמשכ]/.test(word) ? word.slice(1) : '');

// How many letters to add, drop, change or swap to get from a to b.
function distance(a, b) {
  const d = Array.from({ length: a.length + 1 }, (_, i) => [i]);
  for (let j = 1; j <= b.length; j++) d[0][j] = j;
  for (let i = 1; i <= a.length; i++) for (let j = 1; j <= b.length; j++) {
    d[i][j] = Math.min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
    if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1]) d[i][j] = Math.min(d[i][j], d[i - 2][j - 2] + 1);
  }
  return d[a.length][b.length];
}

/** Reads the index once and answers with a function: query => [{ page, heading, url, text, words }], the best first. `words` are the words it found. */
export function searcher({ rows, ignore, synonyms }, lang) {
  const vocabulary = new Map(); // word => Map(row number => how much it counts there)
  rows.forEach(([page, heading, , text], n) => {
    const add = (s, weight) => wordsOf(s).forEach((w) => {
      if (!vocabulary.has(w)) vocabulary.set(w, new Map());
      const at = vocabulary.get(w);
      at.set(n, (at.get(n) ?? 0) + weight);
    });
    add(heading || page, 40);
    if (heading) add(page, 8);
    add(text, 1);
  });
  const all = [...vocabulary.keys()];
  const skip = new Set(ignore.flatMap(wordsOf));
  const meanings = Object.entries(synonyms).map(([said, meant]) => [wordsOf(said).join(' '), meant.map((m) => wordsOf(m).join(' '))]);

  // A short Hebrew root begins many words, so what follows a root that was cut must be an ending too: הערות finds הערה, not הערכה.
  const begins = (start, exact, cut) => {
    const fits = (w) => (exact ? w === start : w.startsWith(start) && (!cut || /^[יהותמ]*$/.test(w.slice(start.length))));
    return all.filter((w) => fits(w) || (lang === 'he' && fits(bare(w))));
  };
  const find = (word) => {
    const start = stem(word, lang);
    let found = begins(start, start.length < 3, lang === 'he' && start !== word);
    if (!found.length && lang === 'he' && bare(word)) found = begins(stem(bare(word), lang), false, true);
    if (!found.length && word.length > 4) {
      const near = all.map((w) => [w, Math.abs(w.length - word.length) > 2 ? 9 : distance(word, w)]).filter(([, d]) => d <= (word.length > 7 ? 2 : 1));
      const least = Math.min(...near.map(([, d]) => d));
      found = near.filter(([, d]) => d === least).map(([w]) => w);
    }
    return found;
  };

  const run = (query) => {
    const said = query.split(' ').filter(Boolean);
    const useful = said.filter((w) => !skip.has(w));
    const finds = (useful.length ? useful : said).map((w) => [w, find(w)]);
    const hits = new Map(); // row number => { score, terms, words }
    for (const [term, found] of finds) {
      const best = new Map();
      for (const w of found) for (const [n, count] of vocabulary.get(w)) best.set(n, (best.get(n) ?? 0) + Math.min(count, 44) * (w === term || (lang === 'he' && bare(w) === term) ? 1.5 : 1));
      for (const [n, score] of best) {
        const hit = hits.get(n) ?? { score: 0, terms: 0, words: new Set() };
        hit.score += Math.min(score, 70);
        hit.terms += 1;
        found.forEach((w) => hit.words.add(w));
        hits.set(n, hit);
      }
    }
    // every word, or as many of them as any section has
    const most = Math.max(0, ...[...hits.values()].map((h) => h.terms));
    return new Map([...hits].filter(([, h]) => h.terms === most));
  };

  return (typed) => {
    const query = wordsOf(typed).join(' ');
    const asked = new Set([query]);
    for (const [said, meant] of meanings) if (` ${query} `.includes(` ${said} `)) meant.forEach((m) => asked.add(` ${query} `.replace(` ${said} `, ` ${m} `).trim()));
    const found = new Map();
    for (const q of asked) for (const [n, hit] of run(q)) if (hit.score > (found.get(n)?.score ?? 0)) found.set(n, hit);
    return [...found].sort(([a, x], [b, y]) => y.score - x.score || a - b).map(([n, { words }]) => { const [page, heading, url, text] = rows[n]; return { page, heading, url, text, words }; });
  };
}

/** The part of a section's text around the first word that was found, as [text, found] pieces. */
export function excerpt(text, words, length = 110) {
  const places = [...text.matchAll(WORD)].filter((m) => words.has(fold(m[0])));
  const start = places.length && places[0].index > 40 ? text.lastIndexOf(' ', places[0].index - 30) + 1 : 0;
  const end = text.length > start + length ? text.lastIndexOf(' ', start + length) : text.length;
  const pieces = [[start ? '… ' : '', false]];
  let at = start;
  for (const m of places.filter((p) => p.index >= start && p.index + p[0].length <= end)) {
    pieces.push([text.slice(at, m.index), false], [m[0], true]);
    at = m.index + m[0].length;
  }
  pieces.push([text.slice(at, end) + (end < text.length ? '…' : ''), false]);
  return pieces.filter(([s]) => s);
}
