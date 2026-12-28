#!/usr/bin/env python3
"""Converts the SRD 5.2.1 rules glossary, and the parts of "Playing the Game" and "Spells" it only points to or leaves out, into rule entries: the English ones into the
srd-5.2.1 pack and the Russian ones into its translation pack. Source: OmnisGM's transcription and translation (CC BY 4.0, (c) 2026 Petr
Radilov / OmnisGM, https://github.com/OmnisGM-App/OmnisGM-Rules, src/dnd/srd-5.2/{en,ru}).

usage: import_glossary.py <omnisgm srd-5.2 dir> <srd-5.2.1 pack dir> <srd-5.2.1-ru pack dir>

The English and Russian files are line for line the same, so everything is paired by position. "See also" sentences are left out: half of
them name chapters the pack does not have. The Hebrew pack's rule/glossary.yaml is translated by hand from the English output.

Codex.ContentImport keeps the file this writes when it makes the English pack again.
"""
import os, re, sys

from omnisgm_common import scalar

# Glossary headings that are entries of another kind already (conditions, alignments, damage types, skills), or that hold no rule to look up.
SKIP = {"adventure", "alignment", "areas-of-knowledge", "campaign", "character-sheet", "creature", "damage", "damage-types", "encounter",
        "experience-points", "hazard", "monster", "nonplayer-character", "object", "player-character", "save", "skill", "spell", "stat-block", "weapon"}

# Glossary entries whose rule stands in "Playing the Game": the text of these headings (by their English line) follows the entry's own.
MORE = {
    "action": ["## Actions"],
    "advantage": ["#### They Don’t Stack", "#### Interactions with Rerolls"],
    "cover": ["### Cover"],
    "death-saving-throw": ["#### Death Saving Throws"],
    "difficulty-class": ["#### Difficulty Class"],
    "healing": ["### Healing"],
    "initiative": ["#### Initiative"],
    "opportunity-attacks": ["#### Opportunity Attacks"],
    "proficiency": ["## Proficiency", "### The Bonus Doesn’t Stack"],
    "resistance": ["#### No Stacking", "#### Order of Application"],
    "saving-throw": ["#### Half Damage"],
    "size": ["#### Creature Size"],
    "stable": ["#### Stabilizing a Character"],
    "temporary-hit-points": ["#### Lose Temporary Hit Points First", "#### Duration", "#### They Don’t Stack"],
}

# "Playing the Game" headings that become entries of their own: the entry's heading, then the headings under it to take along.
OWN = [
    ("combat-step-by-step", "#### Combat Step by Step", []),
    ("your-turn", "#### Your Turn", []),
    ("breaking-up-your-move", "#### Breaking Up Your Move", []),
    ("moving-around-other-creatures", "#### Moving around Other Creatures", []),
    ("dropping-prone", "#### Dropping Prone", []),
    ("unseen-attackers", "> ### Unseen Attackers and Targets", []),
    ("range", "#### Range", []),
    ("ranged-attacks-in-close-combat", "#### Ranged Attacks in Close Combat", []),
    ("mounted-combat", "### Mounted Combat", ["#### Mounting and Dismounting", "#### Controlling a Mount", "#### Falling Off"]),
    ("underwater-combat", "### Underwater Combat", ["#### Impeded Weapons", "#### Fire Resistance"]),
    ("dropping-to-0-hit-points", "### Dropping to 0 Hit Points", ["#### Instant Death", "#### Falling Unconscious"]),
    ("travel-pace", "#### Travel Pace", []),
]

# The same for "Spells".
SPELLS = [
    ("casting-in-armor", "> ### Casting in Armor", []),
    ("casting-time", "### Casting Time", ["#### One Spell with a Spell Slot per Turn", "#### Reaction and Bonus Action Triggers", "#### Longer Casting Times"]),
    ("combining-spell-effects", "#### Combining Spell Effects", []),
    ("components", "### Components", ["#### Verbal (V)", "#### Somatic (S)", "#### Material (M)"]),
    ("one-spell-with-a-spell-slot-per-turn", "#### One Spell with a Spell Slot per Turn", []),
    ("spell-slots", "#### Spell Slots", ["#### Casting without Slots", "#### Using a Higher-Level Spell Slot"]),
]

CATEGORIES = {"Action": "Action", "Area of Effect": "Area of Effect", "Attitude": "Attitude", "Hazard": "Hazard"}


def lines(path):
    return open(path, encoding="utf-8").read().replace("\r\n", "\n").split("\n")


def slug(s):
    return re.sub(r"[^a-z0-9]+", "-", re.sub(r"['’]", "", s.lower())).strip("-")


def body_range(en, start):
    """The lines under a heading, up to the next heading. A heading in a "> " box ends with the box, and boxes inside a plain section are left out."""
    boxed = en[start].startswith(">")
    out = []
    for i in range(start + 1, len(en)):
        if boxed != en[i].startswith(">"):
            if boxed:
                break
            continue
        if re.match(r"^(> ?)?#", en[i]):
            break
        out.append(i)
    return out


# Slips of the transcription, and the one sentence of "Your Turn" that only says where in the chapter to read on.
FIXES = [("an obstruction—such as a wall is between", "an obstruction—such as a wall—is between"), ("player or GM whose turn it is decides", "player or GM—whose turn it is decides"),
         ("HalfCover", "Half Cover"), ("crea tures", "creatures"), ("such as the *Cure Wounds* or by a *Potion of Healing*, spell or a", "such as the *Cure Wounds* spell or a *Potion of Healing*, or by a"),
         ("The main actions you can take are listed in “Actions” earlier in “Playing the Game.” A character’s", "A character’s"),
         (" “Movement and Position” later in “Playing the Game” gives the rules for movement.", ""), (" “Gameplay Toolbox” has rules that affect which pace you can choose in certain types of terrain.", ""),
         (" \"Gameplay Toolbox\" (\"Combat Encounters\") provides guidance to the GM on using CR while planning potential combat encounters.", ""),
         (", as explained in \"Character Creation.\"", "."), (", which are defined in more detail in “Rules Glossary.”", "."),
         (" (described in “Character Creation”)", ""), (" (explained in “Damage and Healing”)", ""), (" The combat rules in \"Playing the Game\" explain how to roll Initiative.", ""),
         (" Правила боя в «Процессе игры» объясняют, как бросать инициативу.", ""), (", как объясняется в «Создании персонажа»", ""),
         ("Основные действия, которые вы можете совершить, перечислены в разделе «Действия» ранее в «Как играть». ", ""),
         (" «Перемещение и позиция» далее в «Как играть» даёт правила перемещения.", ""), (" (описано в «Создании персонажа»)", ""), (" (объяснено в «Урон и лечение»)", ""),
         (" «Инструментарий игрового процесса» («Боевые столкновения») даёт МИ рекомендации по использованию ПО при планировании потенциальных боевых столкновений.", ""),
         (" «Инструменты ведения игры» содержат правила, влияющие на выбор темпа в определённых типах местности.", ""), (" (Long Rest; в переводе Hobby World — «Продолжительный отдых»)", ""), ("Хиты (Хиты)", "Хиты"), (", которые подробнее описаны в «Глоссарии правил»", "")]


# The Russian tables of these entries turn pounds and gallons into kilograms and litres. The pack keeps the SRD's units, as the text around them does.
UNITS = [("3,4 кг ", "7,5 фнт."), ("6,8 кг ", "15 фнт."), ("13,6 кг", "30 фнт."), ("27,2 кг", "60 фнт."), ("54,4 кг", "120 фнт."), ("108,8 кг", "240 фнт."),
         ("100 г ", "¼ фунта"), ("450 г ", "1 фунт"), ("1,8 кг", "4 фунта"), ("7,2 кг", "16 фунтов"), ("29 кг", "64 фунта"),
         ("240 л", "64 галлона"), ("60 л", "16 галлонов"), ("15 л", "4 галлона"), ("4 л ", "1 галлон"), ("1 л ", "¼ галлона")]


def clean(text):
    for metric, unit in UNITS:
        text = re.sub(r"(?m)(?<=[ ])" + re.escape(metric) + r"(?=[ |]|$)", unit + " ", text)
    for wrong, right in FIXES:
        text = text.replace(wrong, right)
    text = re.sub(r"\s*\*(?:See also|См\. также)\*(?:\s*(?:\"[^\"]*\"|“[^”]*”|«[^»]*»|\((?:[^)]*)\)|and|и|,|\.))+", "", text)
    text = re.sub(r"\s*\((?:see|см\.)[^)]*\)", "", text)              # "(see “Rules Glossary”)": there are no chapters here to see
    text = re.sub(r"\*\*_(.+?)_\*\*", r"**\1**", text)
    text = re.sub(r"(?m)^(?:Table|Таблица): (.+)$", r"**\1**", text)
    return re.sub(r"\n{3,}", "\n\n", text).strip()


def text_of(ls, rows):
    return clean("\n".join(re.sub(r"^> ?", "", ls[i]).rstrip() for i in rows))


def find(en, heading, after=0):
    return next(i for i in range(after, len(en)) if en[i].strip() == heading)


def before_the_lists(ls):
    """The spells themselves stand in each language's own alphabetical order."""
    return ls[:next(i for i, l in enumerate(ls) if l.startswith("## Cantrips") or l.startswith("## Заговоры"))]


def title(line):
    return re.sub(r"\s*\[.*", "", re.sub(r"^(> ?)?#+ ", "", line)).strip()


def main():
    omnis, pack, russian = sys.argv[1:4]
    glossary = {lang: lines(os.path.join(omnis, lang, "08_RulesGlossary.md")) for lang in ("en", "ru")}
    playing = {lang: lines(os.path.join(omnis, lang, "01_PlayingTheGame.md")) for lang in ("en", "ru")}
    spells = {lang: before_the_lists(lines(os.path.join(omnis, lang, "07_Spells.md"))) for lang in ("en", "ru")}
    for book in (glossary, playing, spells):
        assert [l.startswith("#") for l in book["en"]] == [l.startswith("#") for l in book["ru"]], "the two languages are no longer line for line the same"

    entries = []                                                        # (id, category, {lang: (name, text)})
    for i, line in enumerate(glossary["en"]):
        if not line.startswith("#### ") or slug(title(line)) in SKIP or "[Condition]" in line:
            continue
        sid, tag = slug(title(line)), re.search(r"\[(.+)\]", line)
        rows = body_range(glossary["en"], i)
        if sid == "study":                                              # its table stands under a heading of its own
            rows += body_range(glossary["en"], find(glossary["en"], "#### Areas of Knowledge"))
        texts = {}
        for lang in ("en", "ru"):
            parts = [text_of(glossary[lang], rows)]
            for heading in MORE.get(sid, []):
                # "They Don't Stack" stands under Advantage and again under Temporary Hit Points.
                at = find(playing["en"], heading, find(playing["en"], "### Temporary Hit Points") if sid == "temporary-hit-points" else 0)
                parts.append(text_of(playing[lang], body_range(playing["en"], at)))
            texts[lang] = (title(glossary[lang][i]), "\n\n".join(parts))
        entries.append((sid, CATEGORIES[tag.group(1)] if tag else "Rules Glossary", texts))

    for chapter, book, own in (("Playing the Game", playing, OWN), ("Spells", spells, SPELLS)):
        for sid, heading, under in own:
            texts = {}
            for lang in ("en", "ru"):
                at = find(book["en"], heading)
                parts = [text_of(book[lang], body_range(book["en"], at))]
                for sub in under:
                    j = find(book["en"], sub, at)
                    parts.append(f"**{title(book[lang][j])}.** " + text_of(book[lang], body_range(book["en"], j)))
                texts[lang] = (title(book[lang][at]), "\n\n".join(parts))
            entries.append((sid, chapter, texts))

    ids = [e[0] for e in entries]
    taken = {f[:-5] for f in os.listdir(os.path.join(pack, "rules"))}
    assert len(ids) == len(set(ids)) and not taken & set(ids), "an id is used twice"

    def write(path, lang, english):
        with open(path, "w", encoding="utf-8") as f:
            for sid, category, texts in sorted(entries, key=lambda e: e[0]):
                name, text = texts[lang]
                f.write(f"- id: {sid}\n" + ("  type: rule\n" if english else "") + f"  name: {scalar(name)}\n")
                f.write("  description: |-\n" + "".join(("    " + l if l else "") + "\n" for l in text.split("\n")))
                if english:
                    f.write(f"  properties:\n    category: {category}\n")

    write(os.path.join(pack, "rules", "glossary.yaml"), "en", True)
    write(os.path.join(russian, "rule", "glossary.yaml"), "ru", False)
    print(f"{len(entries)} entries, {sum(len(e[2]['en'][1].split()) for e in entries)} English words")


main()
