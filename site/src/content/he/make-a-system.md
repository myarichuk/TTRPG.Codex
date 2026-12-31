---
title: בונים מערכת משלכם
lead: מערכת משחק ב-TTRPG.Codex היא תיקייה של קובצי טקסט פשוטים. במדריך הזה בונים מערכת קטנה מאפס, שלב אחר שלב, וטוענים ובודקים אותה.
open: what
description: מדריך למפתחים לכתיבת מערכת משחק ב-TTRPG.Codex: קובץ system.yaml, שדות ופריסה של דף הדמות, ערכים מחושבים, רשימות, יכולות עם מתאמים, שימושים ובחירות, רגעים, תרגומים, בדיקה, טעינה וטעויות נפוצות.
---

> [!NOTE]
> טיוטת תרגום מכונה: דובר שפת אם עדיין לא קרא את הדף. בלוקי הקוד זהים לגרסה האנגלית, והטקסט האנגלי הוא הקובע.

אין צורך לכתוב קוד. אם אתם יכולים לקרוא קובץ YAML, אתם יכולים לתאר משחק: המספרים בדף הדמות, מה שהשחקנים בוחרים ממנו, ומה עושה כל בחירה. האפליקציה קוראת את הקבצים האלה ובונה מהם את הדף, את הספרייה ואת השולחן.

זהו מדריך צעד אחר צעד. לכל מפתח, עם הסוג וברירת המחדל שלו, יש את [המפרט המלא](https://github.com/myarichuk/TTRPG.Codex/blob/main/docs/SYSTEM_YAML_REFERENCE.md). הוא נוצר מהאפליקציה עצמה, ולכן הוא תמיד מדויק.

## מהי מערכת {#what}

מערכת היא תיקייה תחת `content/systems/`. בה קובץ `system.yaml` אחד, ולצדו כל מספר של **חבילות תוכן**.

| חלק | מה זה |
| --- | --- |
| `system.yaml` | החוקים כנתונים: מה דף הדמות מכיל, איך מחשבים את המספרים שבו, אילו סוגי רשומות יש בספרייה, ואילו רגעים חשובים למשחק. |
| `system.ru.yaml`, `system.he.yaml` | אופציונלי. המילים של אותה מערכת בשפה אחרת. |
| `packs/<שם>/` | רשומות הספרייה: מקצועות, כישרונות, לחשים, מפלצות, כל מה שיש במערכת שלכם. כל רשומה היא קובץ YAML קטן. |
| `spec.yaml` | אופציונלי. בדיקות שאתם כותבים, למשל "הדף הזה צריך להסתכם ב-8". |

במאגר יש ארבע מערכות שאפשר לקרוא תוך כדי עבודה. הן הדוגמאות הטובות ביותר, כי הן אמיתיות:

- מערכת SRD 5.2.1: `content/systems/srd5e/system.yaml`
- מערכת Forged in the Dark SRD: `content/systems/fitd-srd/system.yaml`
- מערכת Four Degrees: `content/systems/four-degrees/system.yaml`, עם סקריפט קטן ומבודד, `rules.js`, לחוקים שנתונים לא יכולים לבטא
- מערכת Black Flag Reference Document: `content/systems/bfrd/system.yaml`, מערכת d20 שדומה לראשונה, עם משאב משלה, מזל

הגרסה של האפליקציה כוללת את הראשונה. שלוש האחרות יוצאות לצדה, ומנהל השרת מתקין אותן מתוך האפליקציה ([מערכות משחק נוספות](/install/#systems)). מערכת משלכם נכנסת מקובץ zip (ראו [״טוענים באפליקציה״](#load)).

הקטעים שלהלן לקוחים מהן כשזה מתאים, וממשחק קטן ומומצא בשם **Lantern Run** שאנחנו בונים יחד.

> [!NOTE]
> מערכת מתארת חוקים, לא ספר. כתבו במילים שלכם, ואל תעתיקו טקסט, שמות או עולם של מו״ל אחר. אם המערכת שלכם מבוססת על מסמך מורשה, ציינו זאת בבלוק `license`, כפי שעושות המערכות המובנות.

## מתחילים בתיקייה {#folder}

צרו את התיקייה הזו ליד המערכות המובנות:

```text
content/systems/lantern-run/
  system.yaml
  packs/
    core/
      manifest.yaml
      talents/
        deep-pockets.yaml
```

כל מה שהטוען צריך נמצא ב-`system.yaml`. מתחילים בתיאור המערכת:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/myarichuk/TTRPG.Codex/main/docs/schema/system.schema.json
id: lantern-run
name: Lantern Run
version: 0.1.0
description: >-
  A small dice game about delving into old tunnels with a single lantern between you.
license:
  name: CC0-1.0
  url: https://creativecommons.org/publicdomain/zero/1.0/
```

השורה הראשונה היא הערה, וכדאי לשמור עליה. עורך עם שרת שפה של YAML (VS Code עם תוסף YAML, או עורך של JetBrains) קורא אותה, משלים מפתחות תוך כדי הקלדה ומסמן בקו תחתון מפתח עם שגיאת כתיב.

רק `id` ו-`name` הם חובה. ה-`id` הוא מפתח המערכת: אותיות קטנות, ספרות, `-` או `_`. קמפיינים זוכרים אותו, אז בחרו פעם אחת ואל תשנו לעולם. את `version` צריך לשנות: כשהחוקים משתנים, העלו אותה, ושליט המבוך של כל קמפיין יראה מה השתנה.

## מתארים את העולם ואת האויבים {#world}

כמה שורות על העולם שהחוקים שלכם מניחים. שליטי מבוך קוראים אותן בעמוד ״[[ui:Layout.Nav.About]]״, ותכונות ה-AI מקבלות אותן בכל בקשה, כדי שבמשחק סייברפאנק לא יופיעו קוסמים ופונדקים:

```yaml
setting:
  summary: >-
    Neighbours with more nerve than sense explore the old tunnels under their town, and come back changed, or late.
  genres: [spooky adventure]
  tone: [tense, warm]
  technology: "lanterns, rope and hand tools"
  places: [flooded galleries, a forgotten station]
  enemies: [a tunnel robber, a pack of blind rats, a thing that puts out lights]
```

כתבו סוגים, לא שמות: ״ראש כנופיה״, ולא דמות מעולם שיצא לאור. את `summary` ואת `enemies` כדאי למלא תמיד. בלעדיהם המערכת עובדת, אבל האפליקציה מדווחת על בעיה, כי ל-AI נשאר רק לנחש את הז׳אנר. כשתיאור הקמפיין אומר אחרת, הקמפיין קובע.

## קובעים אילו רשומות יש {#types}

חבילות מכילות רשומות ספרייה, ו-`entityTypes` קובע אילו סוגים יכולים להיות. ב-Lantern Run יש סוג אחד, הכישרון:

```yaml
entityTypes:
  - { type: talent, label: Talent, pluralLabel: Talents, folder: talents, playerFacing: true }

conditions: [Shaken, Lost]
```

`folder` הוא התיקייה בתוך החבילה שבה נמצאות רשומות מהסוג הזה. `playerFacing: true` מאפשר לשחקנים לראות אותן בבוררים שלהם. `conditions` ממלא את בורר המצבים בשולחן החי. סוג אחד יכול גם לציין `campaignConditions: true`. אז הרשומות הביתיות של שליט המבוך מהסוג הזה הופכות למצבים של הקמפיין שלו ומופיעות באותו בורר (כך עושות מערכת SRD ו-Four Degrees בסוג המצב שלהן).

ב-Lantern Run אין סוג ליצורים, ולכן האפליקציה מוסיפה סוג פשוט: שליט המבוך עדיין יכול לכתוב שודד מנהרות, לשמור אותו ב״[[ui:Page.Campaign.Section.Bestiary]]״ ולהוסיף אותו לדמויות. לנתוני משחק משלכם, הוסיפו סוג עם `actorBlueprint: true` והשדות שהמשחק שלכם צריך.

מערכת Forged in the Dark SRD עושה אותו דבר, ולחלק מהסוגים יש שדות נוספים:

```yaml
entityTypes:
  - { type: crew-upgrade, label: Crew upgrade, pluralLabel: Crew upgrades, folder: crew-upgrades, fields: [{ key: cost, label: Upgrade boxes, type: Number }] }
```

אם רשומה מחזיקה מספרים שגדלים לפי דרגה, כמו תאי הלחשים של מקצוע, הגדירו את השדה כ-`Collection` ופרטו את ה-`columns` שלו:

```yaml
      - key: spellcasting
        label: Spellcasting Table
        type: Collection
        columns:
          - { key: level, label: Level, type: Number, min: 1, max: 20 }
          - { key: cantrips, label: Cantrips, type: Number }
          - { key: slots, label: Slots }
```

כשיש עמודת `level` ולצידה רק מספרים וטקסטים קצרים, טופס התוכן הביתי והספרייה מציגים אותו כטבלה. בלי `columns` כל שורה היא שם ותיאור, ואי אפשר להקליד את המספרים.

## מוסיפים דף דמות {#sheet}

**סוג דף** הוא סוג אחד של דף דמות. במערכת יכולים להיות כמה: במערכת Forged in the Dark SRD יש דף נוכל ודף צוות. אצלנו יש אחד, הצוללן. כל מה שקשור לדף נמצא תחתיו.

```yaml
sheetKinds:
  - kind: delver
    label: Delver
    role: player
```

### קבוצה של מיומנויות {#skills}

**רשימה ממופתחת** היא קבוצה קבועה של דברים בעלי שם, ולכל אחד שדות משלו. מיומנויות מתאימות לזה היטב. כאן לכל מיומנות יש דירוג מ-0 עד 3, שמצויר בנקודות, ו-`group` שנשתמש בו עוד מעט:

```yaml
    keyedLists:
      - key: skills
        label: Skills
        itemFields: [{ key: rating, type: Number, min: 0, max: 3, display: dots }]
        keys:
          - { key: climb,  label: Climb,  group: body }
          - { key: fight,  label: Fight,  group: body }
          - { key: sneak,  label: Sneak,  group: wits }
          - { key: tinker, label: Tinker, group: wits }
```

במערכת Forged in the Dark SRD יש שתים-עשרה פעולות בדיוק בצורה הזו.

### ערך מחושב {#derived}

**ערך** הוא מספר בדף. תנו לו `formula` והאפליקציה תחשב אותו מחדש בכל שינוי. נוסחאות קוראות ערכים אחרים, רשימות ממופתחות ורשימות. זו סופרת את המיומנויות שיש בהן לפחות נקודה אחת:

```yaml
    values:
      - { key: trained, label: Trained skills, formula: "count(skills, s => s.rating >= 1)" }
      - { key: packMax, label: Pack slots, formula: "4 + trained", modifiers: packMax }
```

`packMax` מתחיל ב-4 ומוסיף אחד על כל מיומנות מאומנת. השורה `modifiers: packMax` אומרת שכל דבר אחר בדף שמכוון אל `packMax` נוסף מעליו. נשתמש בזה עוד מעט.

במערכת SRD 5.2.1 אותו רעיון כתוב כנוסחה של שורה אחת:

```yaml
    - { key: proficiencyBonus, label: Proficiency Bonus, formula: "2 + (level - 1) / 4", category: Combat }
```

אפשר להוסיף לערך `description`, והדף יציג אותו כשמצביעים על המספר, מעל דרך החישוב: `description: How many skills are trained.` משפט אחד מספיק.

החשבון הוא במספרים שלמים. `floor`, `ceil`, `max` ו-`min` זמינים כשצריך.

### דברים שעולים ויורדים {#tracks}

**מד** הוא מספר שמשתנה במשחק ויש לו גבולות: נקודות חיים, לחץ, שמן בפנס.

```yaml
    tracks:
      - { key: lantern, label: Lantern oil, max: 6, start: max, display: boxes }
      - { key: nerve, label: Nerve, max: 5, display: boxes }
```

מד יכול לעשות יותר מלספור. במערכת Forged in the Dark SRD מד לחץ מלא מתאפס ומוסיף טראומה אחת, והשחקן בוחר איזו:

```yaml
      - key: stress
        label: Stress
        max: 9
        display: boxes
        overflow: { into: trauma, by: 1, then: reset, ask: { who: player, choices: [Cold, Haunted, Obsessed, Paranoid, Reckless, Soft, Unstable, Vicious] } }
```

### פורסים את הדף {#layout}

בלי `layout` האפליקציה מציגה כל ערך, מד ורשימה בזה אחר זה. פריסה מחלקת אותם ללשוניות, כל אחת מקטע עם וידג׳טים:

```yaml
    layout:
      - { section: Skills, widgets: [{ widget: table, key: skills, groupBy: group, columns: [rating] }, { widget: values, keys: [trained, packMax] }] }
      - { section: Condition, widgets: [{ widget: track, key: lantern }, { widget: track, key: nerve }, { widget: moments }] }
      - { section: Talents, widgets: [{ widget: list, key: talents }, { widget: features }] }
```

הווידג׳טים שכאן הם `table`, `values`, `track`, `list`, `moments` ו-`features`. בכל מקטע צריך לפחות וידג׳ט אחד. השאר מפורטים במפרט.

## נותנים לדף משהו לבחור {#features}

**רשימה** מכילה בחירות מהספרייה: מקצועות, כישרונות, לחשים. **מקור יכולות** אומר שלרשומות שנבחרו ברשימה יש חוקים משלהן. הוסיפו את שניהם לצוללן:

```yaml
    features:
      - { list: talents }

    lists:
      - key: talents
        label: Talents
        type: talent
```

עכשיו החוקים לא נמצאים ב-`system.yaml` בכלל. הם נמצאים בכל כישרון, בקובץ משלו תחת `properties`. יכולת יכולה לעשות שלושה דברים.

### לשנות מספר: `modifiers` {#modifiers}

`packs/core/talents/deep-pockets.yaml`:

```yaml
id: deep-pockets
type: talent
name: Deep pockets
description: You always find room for one more thing.
properties:
  modifiers:
    - target: packMax
      amount: 2
```

למי שבוחר את הכישרון הזה יש שני מקומות נוספים בתרמיל. ה-`target` הוא מפתח של ערך. ה-`amount` הוא מספר או נוסחה. היכולת Mule במערכת Forged in the Dark SRD היא אותו קובץ עם יעד אחר ובונוס קטן יותר:

```yaml
properties:
  modifiers:
  - target: LoadMax
    amount: 2
```

בהתקפה, בהצלה, בבדיקה וביוזמה, `amount` יכול להיות גם מילה. כך מערכת ה-SRD גורמת ליצור מורעל להטיל גרוע יותר:

```yaml
conditionEffects:
  Poisoned:
    modifiers:
      - { target: attack, amount: disadvantage }
      - { target: check, amount: disadvantage }
```

האפליקציה מטילה שתי קוביות, מבטלת יתרון מול חיסרון ואומרת לשחקן מאיפה הגיע כל אחד. המילים פועלות גם ב-`modifiers` של יכולת, במערכות שבהן בדיקה היא קובייה אחת.

### לתת משהו להוציא: `uses` {#uses}

**שימוש** הוא מונה בדף שיכולת נותנת, כמו "פעם אחת בכל חניה". החלק `recovers` אומר מתי הוא מתמלא מחדש:

```yaml
id: second-wind
type: talent
name: Second wind
description: Once per camp, shake off a scare.
properties:
  uses:
    key: second-wind
    max: 1
    recovers:
      - on: camp
```

`camp` אינו מובנה. נצהיר עליו בשלב הבא. גם מנוחה, `initiative` ו-`dawn` עובדים ב-`on`. בזעם במערכת SRD 5.2.1 חלק מהשימושים חוזרים אחרי מנוחה אחת וכולם אחרי אחרת, והמקסימום הוא נוסחה של דרגת הדמות:

```yaml
    uses:
      key: rage
      max: 'classLevel >= 17 ? 6 : classLevel >= 12 ? 5 : classLevel >= 6 ? 4 : classLevel >= 3 ? 3 : 2'
      recovers:
      - on: Short Rest
        amount: 1
      - on: Long Rest
```

### כמה יכולות חולקות מאגר אחד: `spends` {#spends}

מאגר שייך ליכולת שב-`uses` שלה כתוב ה-`key` שלו. כל יכולת אחרת יכולה להוציא ממנו אם היא כותבת את אותו מפתח ב-`spends`. כך הנזיר במערכת SRD 5.2.1 משלם על Stunning Strike. נקודות המיקוד עצמן הן ה-`uses` של יכולת מוקדמת יותר:

```yaml
  - name: Stunning Strike
    level: 5
    spends:
      key: focus-points
      amount: 1
```

היכולת מקבלת כפתור משלה בדף, והכפתור מוריד את הנקודה. עם `amount: ask` השחקן אומר כמה להוציא. גם תת-מקצוע, כישרון או תוכן ביתי יכולים להוציא מהמאגר, כל עוד לדמות יש היכולת שהמאגר שייך לה.

אם במערכת שלכם יש `slotPools`, תאי לחשים עובדים באותה דרך. המפתח הוא מפתח המאגר והדרגה: `slots_1` הוא תא מדרגה 1, ו-`slots_2` תא מדרגה 2.
אם סוג דף סופר משהו ששייך לדמות עצמה כמסלול (`track`), למשל `luck`, יכולת יכולה להוציא גם ממנו, לפי המפתח של המסלול:

```yaml
    spends:
      key: luck
      amount: 1
```

זה עובד במסלול שהמערכת כבר מאפשרת לשחקן להוציא ממנו, דרך `rollSpends` או דרך פעולה.

במערכת שיש בה נקודות חיים ב-`sheetRules`, שימוש יכול גם לרפא את מי שמשתמש בו:

```yaml
    uses:
      key: second-wind
      max: 2
      recoversOn: [Long Rest]
      heals: { count: 1, sides: 10, plus: classLevel }
```

### מציעים מצב למטרה: `imposes` {#imposes}

יכולת יכולה לשים מצב על מישהו אחר. כתבו עם מה המטרה עושה הצלה, מה המספר שצריך להגיע אליו ואילו מצבים:

```yaml
  - name: Stunning Strike
    level: 5
    spends: { key: focus-points, amount: 1 }
    imposes:
      save: con
      dc: 8 + proficiencyBonus + mod(wis)
      conditions:
        - { name: Stunned, rounds: 1 }
```

שום דבר לא קורה מעצמו. שימוש ביכולת מוסיף שורה ליומן ההטלות, ושם שליט המבוך בוחר מטרות, מטיל את ההצלות שלהן ומאשר מי מקבל את המצב. הנוסחה יכולה להשתמש במתאמי תכונות ובערכי `derived` של הדף. כשאין הצלה, השמיטו את `save` ואת `dc`. ביכולת שיש לה `imposes` בלי `uses` ובלי `spends` אפשר להשתמש ללא הגבלה.

- `rounds` הוא מספר התורות של המטרה שהמצב נמשך. בלעדיו המצב נשאר עד שמישהו מסיר אותו.
- `repeatSave: true` מאפשר למטרה לחזור על ההצלה כדי לסיים את המצב.
- `value` מיועד למצב עם מספר, למשל Frightened 2. האפליקציה לא סופרת לו סבבים, ולכן צריך להסיר אותו ידנית.
- `on: { success: 1, failure: 2, criticalFailure: 3 }` נותן כמות אחרת לכל תוצאה, במערכת שיש בה יותר משתי תוצאות. ערך 0 ליד `failure` עדיין מציע את המצב, אבל לא מסמן אותו מראש.

לחש או נשק עושים אותו דבר ב-`use` שלהם. ההצלה והמספר שלה נלקחים משם:

```yaml
    use:
      save: wis
      conditions:
        - { name: Paralyzed, rounds: 10, repeatSave: true }
```

### כותבים מה שימוש דורש מהתור: `takes` {#takes}

רשמו את המילים של המשחק שלכם, ותנו ליכולת אחת מהן, למשל `takes: Bonus Action`. הדף מציג אותה ליד הכפתור:

```yaml
sheetRules:
  actionCosts: [Action, Bonus Action, Reaction]
```

ללחשים, הוסיפו `timeProperty: castingTime` לרשומה שתחת `actions`, והדף יקרא את המחיר מהשדה של הלחש עצמו. האפליקציה רק מציגה את המחיר, ולא סופרת מה הדמות עשתה בתור. את המילים מתרגמים תחת `values` בקובצי התרגום.

### מסבירים למה המאגר משמש: `poolNotes` {#pool-notes}

מפתח ומספר לא אומרים לאף אחד מתי נקודה אחת היא מחיר הוגן. במערכת עם `sheetRules`, הוסיפו משפט או שניים לכל מאגר:

```yaml
sheetRules:
  poolNotes:
    focus-points: >-
      The Monk's ki: one for each monk level, all back on a short rest.
      One point buys an extra strike or a dodge.
```

המפתחות הם אלה שמופיעים ב-`uses` וב-`slotPools`. הבינה המלאכותית ב[בונה העולם](/guide/ai/#build) קוראת את ההערות האלה לפני שהיא כותבת מקצוע או יכולת, יחד עם גודל המאגר, מה ממלא אותו ומה כבר מוציא ממנו. לכן כתבו מה המאגר מייצג במשחק, כמה מהר הוא מתמלא ומה נקודה אחת קונה בדרך כלל. כתבו `description` גם לשדות שלכם, כי הבינה המלאכותית קוראת גם אותם. השחקנים לא רואים את ההערות.

### נותנים לשחקן לבחור: `adds` {#choice}

שורת `adds` נותנת משהו לדף, וכשיש בה `choice`, השחקן מחליט מה. הכישרון הזה נותן לשחקן לבחור מיומנות אחת:

```yaml
id: specialist
type: talent
name: Specialist
description: Pick one skill. You are known for it.
properties:
  adds:
    - to: skills
      choice: specialty
      choose: 1
```

היכולת Expertise במערכת Forged in the Dark SRD כתובה בדיוק כך. ה-`choice` הוא שם משלכם לבחירה. הדף שומר אותו, מציג בורר, ואומר לשחקן כל עוד הבחירה פתוחה.

בחירה יכולה גם לבחור רשומות ספרייה ולקרוא בחירה קודמת. זה הכישרון Magic Initiate ממערכת SRD 5.2.1, מקוצר: קודם בוחרים רשימת לחשים, ואז שני לחשונים ממנה.

```yaml
  adds:
  - choice: spell-list
    choose: 1
    from:
    - Cleric
    - Druid
    - Wizard
  - to: grantedSpells
    choice: cantrips
    choose: 2
    where:
    - property: level
      equals: 0
    - property: classes
      containsChoice: spell-list
```

לשורה הראשונה אין `to`, ולכן היא לא מוסיפה דבר לדף: היא רק ערך ששורות אחרות יכולות לקרוא. כתבו אותה לפני השורות שתלויות בה. כשמשהו אחר בדף כבר קובע את הבחירה, כמו הרקע Acolyte שנותן את Magic Initiate עם רשימת הכוהן, מקור היכולות מציין ב-`fixedChoices` היכן זה כתוב, והדף לא שואל.

### מלווים דמות חדשה שלב אחר שלב {#creation}

אפשר לבנות דמות שחקן חדשה שלב אחר שלב. מערכת עם `sheetRules` מקבלת את השלבים מהחוקים שלה: שלב למקצוע ולכל שדה אחר שמכיל רשומת ספרייה אחת, ואחריהם התכונות, הרשימות, הציוד והסיפור של הדמות. כדי לבחור את השלבים בעצמכם, או במערכת שבנויה רק על סוגי דפים, פרטו אותם ב-`creation`, לצד `layout`. הרשימה שלכם מחליפה את זו של האפליקציה. בסוג דף, לשלב יכול להיות גם `asks`: `label` ו-`left`, נוסחה שאומרת כמה עוד נשאר לבחור, למשל `asks: [{ label: Dots, left: "4 - sum(skills, s => s.rating)" }]`. כל שלב הוא מקטע, עם `hint` מתחת לכותרת:

```yaml
    creation:
      - { section: Skills, icon: list-checks, hint: What you are good at., widgets: [{ widget: table, key: skills, groupBy: group, columns: [rating] }] }
      - { section: Talents, icon: star, hint: What sets you apart., widgets: [{ widget: list, key: talents }, { widget: features }] }
```

השלבים משתמשים באותם וידג׳טים של הדף, ולכן אותם חוקים מגבילים כל בחירה, והבחירות ש-`adds` מבקש נשארות ב-`features`. למערכת עם `sheetRules`, כמו D&D, יש שלושה נוספים: `entry` מציג את רשומות הספרייה של שדה ככרטיסים, `entry-text` מצטט את הרשומה שנבחרה, ו-`choices` מכיל את הבחירות של הרשומות שב-`keys` שלו. עם `columns` הווידג׳ט `entry` מפרט את התכונות האלה של הרשומה שנבחרה, ועם `method` הווידג׳ט `attributes` קובע באיזו שיטה דמויות חדשות מתחילות. האפליקציה אומרת מה עוד חסר בכל שלב ומוסיפה סיכום בסוף. מערכת בלי `sheetRules` ובלי `creation` פותחת מיד את הדף.

## מוסיפים רגע {#moments}

**רגע** הוא זמן בעל שם שבו מונים חוזרים. מנוחות, `initiative` ו-`dawn` כבר קיימים. הצהירו על רגע משלכם ב-`system.yaml`:

```yaml
moments:
  - { key: camp, label: Camp }
```

זה מספיק כדי ש-`second-wind` יתמלא מחדש. הווידג׳ט `moments` בפריסה שלנו נותן לדף כפתור **Camp**, והלחיצה עליו ממלאת מחדש כל מונה עם `on: camp`.

רגע יכול גם להופעל מעצמו כשערך משתנה. רגע בחירת העומס במערכת Forged in the Dark SRD מופעל כשהשחקן קובע את הערך `load` של הדף:

```yaml
moments:
  - { key: downtime, label: Downtime }
  - { key: loadChosen, label: Load chosen, onSet: load }
```

## קובעים היכן המכה פוגעת {#hit-locations}

אם השריון או הפציעות במשחק שלכם תלויים במקום הפגיעה, רשמו את המקומות ב-`system.yaml`:

```yaml
damageLocations:
  - { key: torso, label: Torso }
  - { key: head, label: Head }
```

בתיבת הנזק שבשולחן תופיע אז הרשימה ״[[ui:Combat.HitLocation]]״. המקום הראשון הוא זה שבשימוש כשאף אחד לא בוחר. המטפל `damage` או `damaged` קורא את הבחירה בתור `ev.location`, כך שפגיעה בראש יכולה לשחוק רק את שריון הראש. מערכת שלא רושמת מקומות לא שואלת.

## מוציאים ממאגר על הטלה {#roll-spends}

בחלק מהמשחקים שחקן יכול לשלם כדי לשנות הטלה שכבר ראה. אם לסוג הדף יש מד כמו `luck`, אז `rollSpends` ב-`system.yaml` מוסיף את הכפתורים ליד ההטלה:

```yaml
rollSpends:
  - { key: luck, label: Spend Luck, spend: { track: luck, by: ask }, add: spent }
  - { key: luckReroll, label: Roll again, spend: { track: luck, by: 3 } }
```

הראשון שואל כמה נקודות להוציא ומוסיף אותן לתוצאה. השני עולה 3 נקודות ומטיל שוב. עם `keep: higher` נשארת הטובה מבין שתי ההטלות. אפשר לבטל כל אחד מהם, והנקודות חוזרות.

כדי לתת נקודות על הטלה, ענו לאירוע `rolled` בסקריפט. ב-`system.yaml`:

```yaml
events:
  rolled: { script: rules.js#onRolled }
```

וב-`rules.js` שלידו, נקודה על הטלת הצלה שנכשלה, פעם אחת בתור:

```js
export function onRolled(ev, sheet, ctx) {
  if (ev.kind !== "save" || ev.passed !== false || ev.changedThisTurn) return [];
  return [{ set: { track: "luck", to: sheet.tracks.luck + 1 } }];
}
```

השורה `about` אומרת במילים פשוטות מה הסקריפט עושה. הבינה המלאכותית של בונה העולם לא מריצה את הקוד שלכם, ולכן זה כל מה שהיא יודעת עליו. כתבו שורה כזאת לכל סקריפט שמשנה דף:

```yaml
events:
  rolled: { script: rules.js#onRolled, about: "A failed save gives 1 Luck, once a turn." }
```

בהטלה משלכם מתוך `rolls`, `ev.kind` הוא המפתח שלה ו-`ev.inputs` מכיל את מה שנבחר עבורה, ולכן לעיתים קרובות מספיקה שורה ב-`system.yaml`. השורה הזאת מסמנת נקודת ניסיון על כל פעולה נואשת:

```yaml
events:
  rolled:
    - { when: "ev.kind == 'action' && ev.inputs.position == 'desperate'", intents: [{ mark: { track: xp } }] }
```

האירוע מגיע רק על הטלה שהאפליקציה יודעת לקבוע את תוצאתה: בדיקה צריכה `dice.checkRoll`, והטלה משלכם צריכה `outcomes`. הטלה סודית לא מפעילה אותו, כי נקודה חדשה הייתה מסגירה את התוצאה.

## המניפסט של החבילה {#manifest}

לכל חבילה יש `manifest.yaml` שאומר לאיזו מערכת היא שייכת:

```yaml
id: lantern-core
name: Lantern Run talents
version: 0.1.0
systemId: lantern-run
kind: rules
license:
  name: CC0-1.0
  url: https://creativecommons.org/publicdomain/zero/1.0/
```

`systemId` חייב להתאים ל-`id` של המערכת. בלעדיו אין לחבילה לאן ללכת.

## מתרגמים {#translations}

תרגום לעולם לא משנה את החוקים. מפתחות, מזהים ונוסחאות נשארים באנגלית, ורק המילים שאנשים קוראים מתורגמות.

שימו את המילים של המערכת בקובץ אח על שם השפה, `system.ru.yaml`. הוא משתמש באותם מפתחות, והתוויות של הדף עצמו (הסוג, המיומנויות, המדדים והמקטעים) הולכות תחת `values`, ונמצאות לפי המילה האנגלית שלהן:

```yaml
name: Забег с фонарём
description: Небольшая игра на кубах о спуске в старые туннели с одним фонарём на всех.
entityTypes:
  talent:
    label: Талант
    pluralLabel: Таланты
conditions:
  Shaken: Напуган
  Lost: Заблудился
values:
  Delver: Исследователь
  Skills: Навыки
  Climb: Лазание
  Lantern oil: Масло в фонаре
  Camp: Привал
```

הרשומות מקבלות **חבילת תרגום**, תיקיית אח של החבילה שהיא מתרגמת. יש בה אותן תיקיות סוגים, וכל קובץ מונה רשומות לפי `id` ורק את הטקסט להצגה:

```yaml
id: lantern-core-ru
name: Lantern Run talents, Русский
version: 0.1.0
systemId: lantern-run
kind: translation
locale: ru
translationOf: lantern-core
dependencies: [lantern-core]
```

`packs/core-ru/talent/talent-01.yaml`:

```yaml
- id: deep-pockets
  name: Глубокие карманы
  description: В вашем снаряжении всегда найдётся место ещё для одной вещи.
```

עברית היא אותו דבר עם `system.he.yaml`. האפליקציה מציגה את הדף מימין לשמאל מעצמה.

> [!TIP]
> תרגום מכונה הוא טיוטה ראשונה טובה. כתבו זאת בתיאור החבילה, ובקשו מדובר שפת אם לקרוא אותו לפני ששיתפתם.

## בודקים {#check}

אין צורך להפעיל את האפליקציה כדי לגלות אם מערכת נטענת. הבודק טוען אותה כמו השרת ומדפיס מה לא בסדר. נדרשים .NET SDK ועותק של המאגר:

```bash
dotnet run --project tools/Codex.SystemCheck -- \
  content/systems/lantern-run
```

הרצה טובה מדפיסה `LOADED`. כל דבר שלא מוצא חן בעיניו הוא שורת `PROBLEM`: מפתח שהאפליקציה לא קוראת, סקריפט חסר, רשימה שלא קיימת. תקנו כל אחת. מפתח עם שגיאת כתיב אינו נחשב לתקלה: האפליקציה פשוט מתעלמת ממנו, והבודק הוא הדרך למצוא אותו.

אפשר גם לכתוב ציפיות, בדיקות קטנות ב-`spec.yaml` שהבודק מריץ בשבילכם:

```yaml
system: lantern-run
sheets:
  mara:
    kind: delver
    lists:
      skills: { climb: { rating: 2 }, sneak: { rating: 1 } }
      talents: [{ id: deep-pockets }]
expectations:
  - id: lantern.trained-counts-skills-with-dots
    sheet: mara
    expect: { values: { trained: 2 } }
  - id: lantern.deep-pockets-adds-two-slots
    sheet: mara
    expect: { values: { packMax: 8 } }
```

למארה יש שתי מיומנויות מאומנות, ולכן בתרמיל שלה יש 4 + 2 מקומות, ו-Deep pockets מוסיף עוד 2. הבודק מדפיס `PASS` על כל ציפייה שמתקיימת, ו-`FAIL` עם מה שיצא במקום, על כל ציפייה שלא.

## טוענים באפליקציה {#load}

יש שתי דרכים, לפי האופן שבו מפעילים את האפליקציה.

**מקוד המקור.** האפליקציה קוראת את התיקייה `content/` של המאגר, ולכן תיקייה ששמתם שם היא מערכת. בפיתוח האפליקציה עוקבת אחרי התיקייה וטוענת מחדש מעצמה כמה שניות אחרי השמירה. אם זה לא קרה, פתחו את [[ui:Page.About.Title]] ולחצו על [[ui:Page.About.Reload]].

**אפליקציה מותקנת.** צרו קובץ zip של תיקיית המערכת, ואז ב-[[ui:Page.About.Title]] השתמשו ב-[[ui:Page.About.Install]] ובחרו את הקובץ. הבודק יוצר את ה-zip בשבילכם:

```bash
dotnet run --project tools/Codex.SystemCheck -- \
  content/systems/lantern-run --pack lantern-run.zip
```

הדף אומר מה ה-zip מחליף ומה השתנה עוד לפני שמשהו מותקן, והתקנה שלא נטענת מוחזרת למצבה הקודם. כברירת מחדל רק מנהל השרת יכול להתקין.

אחר כך לחצו על [[ui:Page.Home.New]], תנו שם לקמפיין ובחרו את המערכת שלכם. פתחו דף ונסו:

1. תנו לצוללן כמה נקודות במיומנויות וראו איך "Trained skills" ו-"Pack slots" משתנים.
2. הוסיפו את הכישרון "Deep pockets". מקומות התרמיל עולים בשניים.
3. הוסיפו את "Specialist" ובחרו מיומנות כשהדף מבקש.
4. הוסיפו את "Second wind", השתמשו בו, ואז לחצו על **Camp** וראו אותו חוזר.

כשאתם משנים את החוקים, העלו את `version`. שליט המבוך של הקמפיין יראה מה השתנה בפעם הבאה שיפתח אותו.

## טעויות נפוצות {#mistakes}

- **האפליקציה מתעלמת בשקט ממפתח עם שגיאת כתיב.** `moddifiers` לא נכשל, הוא פשוט לא עושה כלום. הריצו את הבודק אחרי כל שינוי, והשאירו את הערת הסכמה כדי שהעורך יתפוס אותה קודם.
- **שינוי ה-`id`.** קמפיינים מוצאים את המערכת שלהם לפיו. את `name` אפשר לשנות כרצונכם, את `id` לעולם לא.
- **שכחתם להעלות את `version`.** שחקנים ושליטי מבוך לא יכולים לדעת שהחוקים השתנו.
- **מתאם שאף דבר לא קורא.** ה-`target` של יכולת חייב להיות מפתח של ערך, וערך קולט מתאמים רק כשהוא מציין את המפתח של עצמו ב-`modifiers`, כמו `packMax` למעלה. בלי השורה הזו הכישרון נטען כרגיל ולא משנה דבר.
- **מתאמים של יצורים שנקראים כערכי תכונה.** אם לדמויות במשחק יש ערכי תכונה, אבל אצל היצורים מודפסים מתאמים (`+5`), הוסיפו לסוג היצור `attributesAreModifiers: true`. בלי זה, ‎+5 מודפס נחשב לערך תכונה של 5.
- **מצהירים על רגע ולא משתמשים בו, או משתמשים באחד שלא הוצהר.** ל-`recovers: [{ on: camp }]` צריך את `camp` ב-`moments` (או מנוחה בשם הזה).
- **מקטע פריסה בלי וידג׳טים.** בכל מקטע צריך לפחות אחד.
- **`choice` שקורא בחירה מאוחרת יותר.** כתבו קודם את הבחירה שאחרות קוראות.
- **מתרגמים מפתחות.** ב-`system.ru.yaml` ובחבילת תרגום, מזהים, מפתחות, נוסחאות ו-`target` נשארים באנגלית. רק טקסט להצגה משתנה. ורשימת שורות מתורגמת חייבת להכיל כל שורה, באותו סדר.
- **חבילת תרגום בתוך החבילה שהיא מתרגמת.** שימו אותה בתיקיית אח.
- **מעתיקים טקסט של מו״ל.** חוקים אינם המילים שמישהו כתב עליהם. כתבו במילים שלכם ושמרו על בלוק הרישיון ישר.

## לאן הלאה {#next}

- [המפרט המלא של `system.yaml`](https://github.com/myarichuk/TTRPG.Codex/blob/main/docs/SYSTEM_YAML_REFERENCE.md), כל מפתח וסוג.
- [מערכות וחבילות תוכן](https://github.com/myarichuk/TTRPG.Codex/blob/main/docs/CONTENT_PACKS.md), פורמט החבילה ואיך עובדות הטעינה והגרסאות.
- המערכות שלמעלה, שמשתמשות כמעט בכל מה שתואר כאן.
- [דיווח חדש](https://github.com/myarichuk/TTRPG.Codex/issues) אם חוק שאתם רוצים אי אפשר לכתוב לא כנתונים ולא כסקריפט קטן.
