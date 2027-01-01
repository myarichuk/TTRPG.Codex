# TTRPG.Codex website

The project site on GitHub Pages: a landing page, an install guide and a usage guide, in English, Russian and
Hebrew (right to left). It is a small static generator with no framework: `build.mjs` turns Markdown and JSON
into plain HTML, one stylesheet, one small script. Every page works without JavaScript.

```sh
cd site
npm ci               # marked (the Markdown parser); Playwright only for capturing screenshots
npm run build        # writes site/dist
node tools/check.mjs # links, anchors, alt text, language and direction (also runs in CI)
npm run serve        # build, then preview at http://localhost:4173/
node tools/audit.mjs # browser audit of the preview: overflow, images, theme, lightbox, menu
```

## Layout

| Path | What |
|---|---|
| `src/content/<lang>/site.json` | Navigation, footer and every section of the home page. All languages share one shape; the build fails if a key is missing. |
| `src/content/<lang>/install.md`, `guide.md`, `make-a-system.md`, `whats-new.md`, `privacy.md` | The long pages, in Markdown with a small front matter. |
| `src/content/<lang>/search.json` | Words the search skips, and synonyms: what people type, and what the site calls it. |
| `src/content/<lang>/guide/*.md` | The pages of the guide. `GUIDE` in `build.mjs` sets their order; a new page goes there and in `tools/audit.mjs`. |
| `src/systems-sample.json` | The game systems page's list for a build that cannot read the newest release. |
| `src/assets/` | CSS, JS (`site.js`, and `search.js` for the matching), fonts, the app's icon, the paper texture and brush edge, the screenshots, and the paintings (`art/`). |
| `tools/` | Screenshot capture, optimiser, preview server, checks. |
| `build.mjs` | The generator. |

## Writing content

- **App labels are never typed by hand.** `[[ui:Campaign.Settings.Export]]` in Markdown (or `{{ui:...}}` inside a
  `site.json` string) prints the button or menu name exactly as the app shows it, in that page's language, read
  from `src/Codex.Localization/Resources/*.resx`. An unknown or untranslated key fails the build, and the labels
  cannot drift when the app is renamed.
- `![Caption](shot:table)` places a screenshot (`phone-*` ones in a phone frame); the language's own capture is used.
- `> [!NOTE]`, `> [!TIP]` and `> [!WARNING]` make callouts.
- Every `##` and `###` heading ends in `{#id}`. The ids must be identical in every language, so switching language
  keeps the reader's place; the build checks this.
- Link to a section of the guide with its id alone, `[Conditions](#conditions)`: the build finds the page it is on. Ids
  are therefore unique across the guide. Other pages are `/install/#players`, from the site's root in the same language.
- The sections of the guide, the install page and the page about making a system fold. A closed one shows its heading and how its text begins, so begin with the point. `layout: steps`
  in the front matter numbers the sections and shows one at a time; the last one is not a step ("What can wait"). `open: a, b` names sections that
  start open, and makes a page outside the guide fold.
- `<!-- downloads -->` in a page is the download buttons, the same as on the home page. The sizes come from the newest release.
- Write for someone who has not used the app: plain and friendly, neither a brochure nor a story. Say GM, not DM.
- Code blocks are coloured at build time by highlight.js (pinned in `package.json`; `yaml` and `bash`, with `sh`, `shell`
  and `zsh` as aliases). Tag a fence with its language; the page ships no script for it. The colours are in `site.css`
  (`--hl-*`) and are at least 4.5:1 on the code background in both themes. Keep code blocks identical in every language.
- Icons come from the app's own Lucide set (`LucideIcon.razor`).
- Use the terms in `docs/i18n-glossary.md`. Prefer plural or neutral Hebrew, as the app does.

## Search

The magnifying glass on every page, or Ctrl+K, opens it. The build writes one row for each section into `assets/search/<lang>.json`,
and `src/assets/search.js` does the matching: beginnings of words, endings cut off for each language, one or two wrong letters, and the
synonyms of `search.json`. When the site uses its own word for something people call by another name, add it there.
`tools/check.mjs` fails on a synonym that leads nowhere or changes nothing.

## The game systems page

`/systems/` has one card for the system inside the app and one for each system the newest release carries, read from its
`systems.json` while the site is built (`tools/release.mjs`). So a system appears there once it is released, not before.

- Describe a new system in `gameSystems.about.<id>` of every `site.json`. Without that, the card shows the English
  description from `system.yaml`.
- `gameSystems.contentTypes` names the entry types a card counts, in the order shown. A type not listed is left out.
- A build with no connection uses `src/systems-sample.json` and says so. The build that publishes sets
  `SITE_RELEASE=required`, and fails instead.

## What's new

`/whats-new/` is `src/content/<lang>/whats-new.md`, one section for each version, newest first. The release notes on GitHub are pull
request titles; this page is written by hand for people who play.

- With a change people will notice, add a line to the top section, "After <the newest version>", in every language. It is true both
  before and after the release, so the site can be published at any time.
- When the first change after a release comes, turn that section's heading into the version and its date (`{#v2-9-0}`), and start a new
  "After" section above it. Name the new section in `open:` in the front matter.

## Adding a language

Add the code to `LANGS` in `build.mjs`, the names in `langNames`/`langShort`, a `src/content/<code>/` folder with
the files above, and the language to the screenshot script. Add the culture to the app first
(`docs/LOCALIZATION.md`); the labels come from its resources.

## Screenshots

They are captured from the real app, in each language, so the site never shows a mock-up.

```sh
# 1. a throwaway app with the test-seed endpoint on (never enable this on a real install)
ASPNETCORE_URLS=http://127.0.0.1:5199 Codex__DataDirectory=/tmp/codex-shots \
Codex__EnableTestSeedEndpoint=true dotnet run --project src/Codex.Web

# 2. drive it (needs a fresh data directory every time, because the demo users are fixed)
node site/tools/capture-screenshots.mjs --base http://127.0.0.1:5199 --langs en,ru,he

# 3. WebP + size manifest into src/assets
python3 site/tools/optimize-screenshots.py site/.capture
```

The demo campaign (names, texts, languages) is `tools/demo-data.mjs`. The chapter the script writes into the GM's
edition of the book, for the printed-pages picture, is `tools/demo-book.mjs`. The campaign's pictures are in `tools/demo-art/`. If a screen changes, rerun and commit the
WebP files.

Options for step 2: `--book-only true` sets the campaign up and takes only the book's screens (the finished pages,
the pictures tray and the editor: its chapters, Ask AI, the party leak check and a stale chapter); `--encounters-only true` does the same for the prepared-encounter screens (the Encounters list, the editor and the
table's picker); `--notes-only true` does it for the session notebook; `--more-only true` does it for the nine screens of `tools/more-shots.mjs`
(a map, items, "Show the players", character creation, lookup, Improvise, the homebrew form, an ability's script and a world
builder proposal; their texts are in `tools/demo-more.mjs`); `--chrome <path>`
uses an installed Chrome when Playwright's own browser is not downloaded; `--python <path>` picks the Python that
has Pillow. The printed-pages picture (`book-pages`) also needs poppler's `pdftoppm`, and is skipped without it.
Nothing in the script asks a real model or draws a picture, and it never types a key: the AI and picture screens are
taken before any run, and the world builder's proposal is answered by a small stand-in inside `tools/more-shots.mjs`.
Use a fresh data directory for every run.

## Paintings

The home page has eight places for a painting: `harbour`, `fight`, `aria`, `wraith`, `desk`, `bell-ringer`, `party` and `morning`.
The long pages have one each, for the band at the top: `head-install`, `head-systems`, `head-guide` and `head-make-a-system`,
and room for `head-whats-new` and `head-privacy`, which have no picture yet
(wide, about 2.6:1, with the subject right of the middle, because the title is on the left).
A place with no picture is left out of the page, so they can arrive one at a time. The page for a wrong address (`404.html`) borrows `head-systems`.

```sh
python3 site/tools/optimize-art.py aria ~/Downloads/aria.png   # resizes, writes two WebP sizes and art/manifest.json
```

`fight`, `aria`, `wraith`, `desk` and `party` sit on the page's paper with a multiply blend, so paint them on pure white with loose edges.

Run the tool for one picture at a time. Keep lettering out of the pictures, because the Hebrew page mirrors them. They are
decoration, so they have an empty `alt`; whatever a picture tells must also be in the text.

The picture shown when someone shares a link, `src/assets/og.jpg`, is a 1200×630 screenshot of the top of the English
home page without its menu and buttons. Take it again when `harbour` changes.

The home page has one look, paper with night scenes. The long pages open on paper too, and have a switch to a dark theme.

## Deployment

The site is published **only with a release**, and is built from that release's own files, so it never describes something
people cannot download yet. `release.yml` starts `.github/workflows/pages.yml` when it publishes a release, and
`site-after-release.yml` does when a draft is published by hand. A merge to `main` publishes nothing; pull requests build and
check the site.

To correct the published site between releases, run **Actions > Website > Run workflow** and pick `main` under
"What to publish". The other choice publishes the latest release again. The run's title says which it was. In the repository
settings, set **Pages > Source** to **GitHub Actions** once.
