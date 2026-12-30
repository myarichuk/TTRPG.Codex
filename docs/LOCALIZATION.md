# Localization

TTRPG.Codex ships in English, Russian and Hebrew (right-to-left). Three layers are translated, each in the
way that suits it. The golden rule for all of them: **keys, ids and logic stay in the original language; only
display text is translated**, because the rules engine compares stored values (class names, dropdown values,
tags) against pack data.

## 1. The interface (web app and launcher)

- Text lives in `src/Codex.Localization/Resources/` as `.resx` files, one set per *area*: `Strings.Combat.resx`
  (English, neutral), `Strings.Combat.ru.resx`, `Strings.Combat.he.resx`. A key's first segment names its area
  (`Combat.Round` is in `Strings.Combat*.resx`); keys with no area file live in `Strings.resx`. Adding an
  area is just adding the three files; there is no registration. Do not name an area with two letters (it
  could collide with a culture code).
- In a Razor component the injected `L` (`Localizer`) looks text up: `@L["Combat.Round"]`, or with arguments
  `L["Combat.Hp", current, max]`. Keys must be string literals at the call site. A test
  (`LocalizationTests`) fails if a key used in source is missing, if the three languages disagree on keys or
  `{0}` placeholders, or if a value is empty.
- Counted text uses ICU-style plurals, with the right categories per language (ru: one/few/many/other,
  he: one/two/other): `{0, plural, one{# round} other{# rounds}}`; `#` is the number. Build a sentence as one
  message with placeholders; never glue fragments together, because word order differs.
- Errors a user should read are thrown as `LocalizedException(key, args)` and shown with `L.Describe(ex)`;
  the exception's `Message` stays English for logs.
- The session log stores each event as `EventMessage`s (an `Event.*` key plus arguments) and renders them for the reader
  with `SessionEvent.Text(L, EventTerms.For(...))`. Arguments that are game terms (conditions, damage types, rests, pools,
  slots, users) are passed as `EventTerm`s so they are shown through the system translation; the stored English stays
  for logs and the AI digest. Hebrew event sentences avoid gendered verbs ("{0}: …", construct nouns).
- Never render resource text through `MarkupString`. Split sentences around markup instead.
- Right-to-left: `<html dir>` follows the language and the CSS uses logical properties (`margin-inline-start`,
  `inset-inline-end`, `text-align: start`). Use `<LucideIcon>` for arrows (back/next icons mirror
  automatically) and wrap dice and number tokens inside sentences in `<bdi>`.
- The language is chosen with the header/sign-in picker (`/set-culture`, cookie + remembered on the user),
  else the install default the launcher passes as `Codex:DefaultCulture`, else the browser's
  `Accept-Language`.
- The launcher keeps its language in `launcher.json` (`Language`, default: the OS language), relabels live and
  starts the server with `Codex__DefaultCulture`.
- AI features write in the reader's language (`AiPrompts.StyleFor`); image prompts stay English.
- Keep terms consistent with [i18n-glossary.md](i18n-glossary.md). Machine-drafted translations want a native
  review before a release.

## 2. A game system's labels

`system.yaml` can have siblings `system.ru.yaml`, `system.he.yaml` (any two-letter language tag) holding display
text keyed by the keys the system already uses (attribute/resource/field keys, entity `type`s, condition
names, dropdown values). See `SystemTranslation` for the shape and `content/systems/srd5e/system.ru.yaml`
for an example. Beyond field labels it carries the words the sheet prints from the rules: `categories` (headings of field groups, including the built-in
`Attributes` and `Resources`), `maxSuffix` (the "max" in "Hit Points (max)"), and under `sheetRules` the `listDescriptions`, `derivedDescriptions`, `bonusesLabel`,
`increasesLabel` and `messages` (a rule condition's `message`, keyed by its English text). A test fails when a language lacks one of them.
Messages the rules engine itself raises carry a key and arguments (`RuleViolation.Key`/`Args`, resources `Actor.Rule.*`) and the sheet words them
in the reader's language, naming entries by their translated names (`EntryDisplay.Show`); the same goes for the lines of the armor class breakdown.
A resource may carry an `abbreviation` (srd5e hit points: `HP`, `ОЗ`, `נ״ח` with the gershayim U+05F4), which the table's hit point badge prints
after the numbers ("20/20 ОЗ"); without one it prints the label, then the key. As for a field, a translated resource label with no
`abbreviation` of its own is shown whole, never with the English short form. The numbers sit in a `<bdi>` so they read as one pair in a right-to-left page.
At the table a feature's counter (the Use / Regain row on a creature's card) is named, and its rules text read, from the localized entry
(`EntryDisplay`, as the sheet's features list is named); the commands it sends keep the entry's own words, so the shared log stays one language.
`SystemDefinition.Localize(culture)` returns a display copy; the UI uses
`ISystemCatalog.GetLocalizedDefinition`. Rules code uses the original: the copy keeps each attribute's original
words (`CanonicalLabel`) so rules that match "Intelligence" or "INT" in pack data still work, and dropdown
values are shown with `FieldDefinition.Display(value)` but stored unchanged.

## 3. Content packs

A **translation pack** is a pack whose manifest has `locale` (`ru`) and `translationOf` (the pack it
translates, also listed in `dependencies`). It uses the same type folders as the pack it translates and each
file lists `id` plus the display text to translate: `name`, `description`, `flavor` (and `habitat`/`behavior`)
and free-text or table properties. It never replaces or hides an entry, so rules keep running on the original;
`IContentRegistry.Localize(entry, culture)` overlays the text at display time (falling back ru-RU → ru → the
original) and `Search(..., culture)` matches both the translated and the original name. Translation packs must
be sibling folders of the pack they translate, because the SRD importer regenerates (and deletes)
`packs/srd-5.2.1`. `content/systems/srd5e/packs/codex-flavor-ru` is an example.

A creature added from a pack (Library, Bestiary, quick add, a prepared encounter) is stored under its translated name in the language of the
GM who adds it (`CastService.CopyName`). From then on the name is table data, like one the GM types: every player reads the same name, and
changing the app's language later does not rename it. A complex hazard's actor, which only the GM sees, keeps the original name.

What is translated today (all machine-drafted; the English text stays authoritative):

| | Russian | Hebrew |
|---|---|---|
| UI, launcher, system labels | yes | yes |
| Names and lore of classes, subclasses, species, backgrounds, feats, conditions (`codex-flavor-<lang>`) | yes | yes |
| Flavor of spells | yes | yes (names too, in `srd-5.2.1-he`) |
| Flavor of creatures and magic items | yes | yes |
| Rules text and names: classes, subclasses, species, backgrounds, feats, conditions, rule entries (`srd-5.2.1-<lang>`) | yes (OmnisGM, CC BY 4.0) | yes (own draft) |
| Rules text and names: spells | yes | yes |
| Rules text and names: creatures, magic items, equipment | yes | yes (own draft) |
| Warlock invocations | yes (own draft) | yes (own draft) |
| Hazards: the eight SRD ones (`srd-5.2.1-<lang>`) and the two homebrew ones (`codex-hazards-<lang>`) | yes (own draft) | yes (own draft) |

`TranslationGapTests` keeps it so: it runs the checker over every shipped pack, and fails when an SRD entry, a sentence in it or a word on its card stays in English. A single
word that a card shows ("Finesse", "Slashing", a price's "gp") is translated under `values` in `system.<lang>.yaml`; in "1d8 Slashing (two-handed: 1d10)" each word between the numbers is looked up by itself.

A translation pack cannot change what a restated row says outside its words: for a collection property the loader keeps the original's value for every key of a row but the words (`name`, `text`, `description`, `action`, `needs`, `lasts`, `area`, `depth`, `severity`; nested rows, such as a feature's `options`, are held to the same), drops a property whose number of rows differs, and logs a warning naming the pack, entry and property. A key a translation leaves out is copied from the original without a warning, so a row can be restated with its words only. A hazard's `conditions` rows name a condition in `name`; that stays a word to the guard, so keep it as written.

The srd5e species `lineages` rows (elf, gnome, goliath, tiefling, dragonborn) and the Circle of the Land's land `options` are translated in both packs: the overlay replaces the whole property and `EntryDisplay.Row` matches rows by index, so a translation must list every row, in the English order, with `name` and `description` only (never `choose`). The Forged in the Dark SRD (`fitd-srd`) has `system.ru.yaml` / `system.he.yaml` and the packs `srd-fitd-2017-ru` / `-he` (machine drafts, terms in [i18n-glossary.md](i18n-glossary.md)); sheet-kind labels (tracks, action rows, layout sections) have no translation section yet, so their words sit under `values`.

Hebrew terminology follows the community Hebrew SRD (5esrd.co.il) as a vocabulary reference only: see
[i18n-he-terms.md](i18n-he-terms.md) for every term decision and [i18n-he-native-review.md](i18n-he-native-review.md) for the names a Hebrew speaker should confirm (languages, weapon masteries and properties, class and subclass feature names; all creature, item and equipment names are in [i18n-he-names.md](i18n-he-names.md)). The Hebrew drafts keep numbers, dice (`8d6`) and units (feet)
exactly as in the English so the checker can verify them; `tools/Codex.TranslationCheck/translator-prompt-he*.md` (spells, character options, creatures, items and equipment),
`prepare_flavor.py`, `merge_he_batches.py` and `harmonize_he_gear.py` (makes gear words in creatures and items match the equipment names) are the pipeline. Properties whose values are English display words used as data
(`school`, `classes`, `size`, tags) stay canonical and are shown through the system's value translations.
