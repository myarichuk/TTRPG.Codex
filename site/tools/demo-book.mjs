// The chapter the GM adds to the demo campaign's own edition of the book, once per language: what the book looks like after an evening
// in its editor (a banner, read-aloud text, a sidebar, a table, a secret and a stat block). Only the words differ between the languages;
// `chapterText` lays them out. The creature and its numbers are made up for this campaign.
const words = {
  en: {
    title: 'The Last Ferry',
    intro: 'Saltmere lives by its tide tables, and for three nights the tide tables have been wrong. The sea leaves an hour early, the boats settle in the mud, and somewhere under the harbour a bell begins to ring. This chapter takes the party from the quay to the chapel door.',
    quay: 'The Quay at Low Tide',
    quayRead: 'The water is gone. Boats lean on their keels in the black mud, and the lamps along the quay burn blue. Far out, where there should be waves, a roof stands dripping in the last of the light. Then the bell rings, once.',
    quayText: 'Odessa Vale waits by the ferry post with a lantern and a ledger she will not open. She offers forty silver for an answer and sixty for silence. A character who asks about the last ferry sees her hand close over the book.',
    quayMore: 'The Tide Guild has two men watching from the net loft. They will not stop anyone. They only want to know who goes out, and to count how many come back.',
    noteTitle: 'Running the Tide',
    note: 'The sea returns one hour after the first bell. Put a die on the table and turn it down each time the party stops to argue. They will argue faster.',
    secret: 'The Bell-Ringer is Odessa\'s brother. He rings to warn the boats, and will stop only when Captain Marrow\'s ledger is read aloud at the altar.',
    crossing: 'The Crossing',
    crossingText: 'It is half a mile over the mud, or a short row along the channel. Roll once on the table for each way the party chooses, and again if they turn back for something they forgot.',
    head: ['d6', 'What the tide left behind'],
    rows: ['A boot, laced, with sand poured neatly to the brim', 'Two Drowned Sailors, still arguing over an oar', 'A chest that knocks back', 'The ferry\'s nameplate, polished this morning', 'Something long and scaled, turning in the channel', 'Nothing. The bell stops while they look'],
    crossingMore: 'On a five, the boat has company until it reaches the chapel wall. The serpent is curious and not yet hungry. Lamplight changes its mind.',
    nave: 'The Drowned Nave',
    naveRead: 'The door stands open. Pews float against the ceiling as if the sea had never left, and candles burn under the water. Someone is sitting in the front row.',
    naveText: 'The water in here obeys the bell and not the tide. Between two tolls the nave is dry; on each toll it fills to the rafters for the length of a breath. The Brine Wraith keeps to the choir and comes down with the water.',
    sailors: 'Three Drowned Sailors sit among the pews. They rise if anyone touches the altar, takes a candle or speaks the name Marrow. They do not follow anyone past the door.',
    loft: 'The Bell Loft',
    loftText: 'A stair of forty wet steps winds up the tower. At the top a tall figure in a soaked cloak leans on the rope, pulls, and counts under his breath. He has reached eleven. He always stops there.',
    found: 'Behind the altar the party can find:',
    items: ['Captain Marrow\'s ledger, dry as the day it was written', 'A purse of ninety silver, all of it green', 'A child\'s drawing of a ferry, with twelve people aboard'],
    after: 'If the party reads the ledger aloud, the names in it answer from the pews, one by one, and leave by the open door. The last to go is the ferryman. He leaves the rope swinging.',
    shore: 'Back on Shore',
    shoreText: 'Word reaches the tavern before the boat does. The Tide Guild has a map on the table and a route it wants sailed, and Captain Marrow buys the first round. He asks what the party found behind the altar. He asks it twice.',
    shoreMore: 'If they show him the ledger he laughs, pays, and is gone by morning. If they lie, he only smiles at their lantern. From then on somebody rows after them every night, always at the same distance.',
    beast: {
      name: 'Brine Wraith', type: 'Medium undead, neutral evil',
      stats: [['AC', '13'], ['HP', '58 (9d8 + 18)'], ['Speed', '30 ft., swim 40 ft.']],
      abilities: ['STR', 'DEX', 'CON', 'INT', 'WIS', 'CHA'],
      more: [['Senses', 'darkvision 60 ft., passive Perception 11'], ['CR', '4 (XP 1,100; PB +2)']],
      traits: [['Born of the Tide.', 'While it is in water, the wraith cannot be grappled or restrained.']],
      actions: 'Actions',
      attacks: [['Multiattack.', 'The wraith makes two Cold Grasp attacks.'], ['Cold Grasp.', 'Melee Attack Roll: +5, reach 5 ft. Hit: 14 (2d10 + 3) necrotic damage.'], ['Toll (Recharge 5–6).', 'Constitution Saving Throw: DC 12, each creature within 30 feet. Failure: the target is deafened for 1 minute and falls prone.']],
    },
  },
  ru: {
    title: 'Последний паром',
    intro: 'Солтмир живёт по таблицам приливов, и три ночи подряд таблицы лгут. Море уходит на час раньше, лодки ложатся в ил, и где-то под гаванью начинает звонить колокол. Эта глава ведёт отряд от причала к дверям часовни.',
    quay: 'Причал в отлив',
    quayRead: 'Воды больше нет. Лодки лежат на боку в чёрном иле, а фонари вдоль причала горят синим. Вдали, где должны быть волны, в последнем свете стоит мокрая крыша. И тогда колокол звонит. Один раз.',
    quayText: 'Одесса Вейл ждёт у паромного столба с фонарём и книгой, которую не желает открывать. За ответ она даёт сорок серебряных, за молчание шестьдесят. Стоит спросить о последнем пароме, и её рука ложится на обложку.',
    quayMore: 'С чердака для сетей следят двое из Гильдии прилива. Они никого не остановят. Им нужно знать, кто ушёл, и сосчитать, сколько вернулось.',
    noteTitle: 'Как вести прилив',
    note: 'Море вернётся через час после первого удара. Положите на стол кость и убавляйте её каждый раз, когда отряд начинает спорить. Спорить станут быстрее.',
    secret: 'Звонарь — брат Одессы. Он звонит, чтобы предупредить лодки, и умолкнет, только когда у алтаря прочтут вслух книгу капитана Морроу.',
    crossing: 'Переправа',
    crossingText: 'Полмили по илу или короткий путь на вёслах по протоке. Бросьте по таблице один раз за выбранную дорогу и ещё раз, если отряд вернётся за чем-то забытым.',
    head: ['d6', 'Что оставил прилив'],
    rows: ['Зашнурованный сапог, доверху полный песка', 'Два утонувших моряка всё ещё спорят из-за весла', 'Сундук, который стучит в ответ', 'Табличка с парома, начищенная сегодня утром', 'Что-то длинное и чешуйчатое в протоке', 'Ничего. Пока они смотрят, колокол молчит'],
    crossingMore: 'Если выпало пять, у лодки есть спутник до самой стены часовни. Змей любопытен и пока не голоден. Свет фонаря это меняет.',
    nave: 'Затопленный неф',
    naveRead: 'Дверь открыта. Скамьи плавают под потолком, словно море и не уходило, а под водой горят свечи. В первом ряду кто-то сидит.',
    naveText: 'Вода здесь слушается колокола, а не прилива. Между ударами неф сух; с каждым ударом он на один вдох заполняется до стропил. Призрак прибоя держится на хорах и спускается вместе с водой.',
    sailors: 'Среди скамей сидят три утонувших моряка. Они встанут, если кто-то коснётся алтаря, возьмёт свечу или произнесёт имя Морроу. За порог они не выходят.',
    loft: 'Звонница',
    loftText: 'Сорок мокрых ступеней вьются вверх по башне. Наверху высокая фигура в промокшем плаще налегает на верёвку, тянет и шёпотом считает. Счёт дошёл до одиннадцати. Дальше он не идёт никогда.',
    found: 'За алтарём можно найти:',
    items: ['Книгу капитана Морроу, сухую, как в день первой записи', 'Кошель, а в нём девяносто позеленевших серебряных', 'Детский рисунок: паром и двенадцать человек на борту'],
    after: 'Если прочесть книгу вслух, имена из неё отзываются со скамей, одно за другим, и уходят в открытую дверь. Последним уходит паромщик. Верёвка ещё качается.',
    shore: 'Снова на берегу',
    shoreText: 'Слух приходит в таверну раньше лодки. У Гильдии прилива на столе карта и путь, который нужно пройти, а первую кружку ставит капитан Морроу. Он спрашивает, что отряд нашёл за алтарём. Спрашивает дважды.',
    shoreMore: 'Если показать ему книгу, он засмеётся, заплатит и к утру исчезнет. Если солгать, он только улыбнётся их фонарю. С тех пор каждую ночь кто-то гребёт следом, всегда на одном расстоянии.',
    beast: {
      name: 'Призрак прибоя', type: 'Средняя нежить, нейтрально-злая',
      stats: [['Класс брони', '13'], ['Очки здоровья', '58 (9d8 + 18)'], ['Скорость', '30 футов, плавание 40 футов']],
      abilities: ['СИЛ', 'ЛОВ', 'ТЕЛ', 'ИНТ', 'МУД', 'ХАР'],
      more: [['Чувства', 'тёмное зрение 60 футов; пассивная Внимательность 11'], ['ПО', '4 (ОО 1100; БМ +2)']],
      traits: [['Рождённый приливом.', 'Пока призрак в воде, его нельзя схватить или опутать.']],
      actions: 'Действия',
      attacks: [['Мультиатака.', 'Призрак дважды атакует Холодной хваткой.'], ['Холодная хватка.', 'Бросок рукопашной атаки: +5, досягаемость 5 футов. Попадание: 14 (2d10 + 3) некротического урона.'], ['Набат (перезарядка 5–6).', 'Спасбросок Телосложения: СЛ 12, каждое существо в пределах 30 футов. Провал: цель глохнет на 1 минуту и падает ничком.']],
    },
  },
  he: {
    title: 'המעבורת האחרונה',
    intro: 'סולטמיר חיה לפי לוחות הגאות, וכבר שלושה לילות שהלוחות טועים. הים נסוג שעה מוקדם מדי, הסירות שוקעות בבוץ, ואי שם מתחת לנמל מתחיל לצלצל פעמון. הפרק הזה מוביל את החבורה מהמזח אל דלת הקפלה.',
    quay: 'המזח בשעת שפל',
    quayRead: 'המים אינם. הסירות נשענות על צידן בבוץ השחור, והפנסים לאורך המזח בוערים בכחול. הרחק, במקום שבו אמורים להיות גלים, ניצב גג נוטף באור האחרון. ואז הפעמון מצלצל, פעם אחת.',
    quayText: 'אודסה וייל מחכה ליד עמוד המעבורת עם פנס ועם פנקס שהיא מסרבת לפתוח. היא מציעה ארבעים מטבעות כסף תמורת תשובה, ושישים תמורת שתיקה. מי ששואל על המעבורת האחרונה רואה את ידה נסגרת על הפנקס.',
    quayMore: 'שני אנשים מגילדת הגאות צופים מעליית הרשתות. הם לא יעצרו אף אחד. הם רק רוצים לדעת מי יוצא, ולספור כמה חוזרים.',
    noteTitle: 'להריץ את הגאות',
    note: 'הים חוזר שעה אחרי הצלצול הראשון. הניחו קובייה על השולחן והורידו אותה באחד בכל פעם שהחבורה עוצרת להתווכח. הם יתווכחו מהר יותר.',
    secret: 'הצלצלן הוא אחיה של אודסה. הוא מצלצל כדי להזהיר את הסירות, ויפסיק רק כשיקריאו בקול ליד המזבח את הפנקס של הקפטן מארו.',
    crossing: 'החצייה',
    crossingText: 'חצי מייל בבוץ, או חתירה קצרה לאורך התעלה. הטילו פעם אחת בטבלה על הדרך שהחבורה בוחרת, ופעם נוספת אם הם חוזרים לקחת משהו ששכחו.',
    head: ['d6', 'מה השאירה הגאות'],
    rows: ['מגף שרוך היטב, מלא בחול עד השפה', 'שני מלחים טבועים, עדיין רבים על משוט', 'תיבה שדופקת בחזרה', 'שלט השם של המעבורת, ממורק מהבוקר', 'משהו ארוך וקשקשי מסתובב בתעלה', 'כלום. הפעמון שותק כל עוד הם מביטים'],
    crossingMore: 'בתוצאה חמש, לסירה יש ליווי עד קיר הקפלה. הנחש סקרן, ועדיין לא רעב. אור של פנס משנה את דעתו.',
    nave: 'האולם הטבוע',
    naveRead: 'הדלת פתוחה. ספסלים צפים צמוד לתקרה כאילו הים מעולם לא עזב, ונרות בוערים מתחת למים. מישהו יושב בשורה הראשונה.',
    naveText: 'המים כאן מצייתים לפעמון ולא לגאות. בין צלצול לצלצול האולם יבש; בכל צלצול הוא מתמלא עד הקורות למשך נשימה אחת. רוח הגלים שוכנת ביציע ויורדת יחד עם המים.',
    sailors: 'שלושה מלחים טבועים יושבים בין הספסלים. הם קמים אם מישהו נוגע במזבח, לוקח נר או אומר את השם מארו. מעבר לדלת הם לא רודפים אחרי איש.',
    loft: 'עליית הפעמון',
    loftText: 'ארבעים מדרגות רטובות מתפתלות במעלה המגדל. למעלה דמות גבוהה במעיל ספוג נשענת על החבל, מושכת וסופרת בלחש. הספירה הגיעה לאחת עשרה. שם היא תמיד נעצרת.',
    found: 'מאחורי המזבח אפשר למצוא:',
    items: ['את הפנקס של הקפטן מארו, יבש כביום שנכתב', 'ארנק ובו תשעים מטבעות כסף, כולם ירוקים', 'ציור של ילד: מעבורת ועליה שנים עשר אנשים'],
    after: 'אם החבורה קוראת את הפנקס בקול, השמות שבו עונים מהספסלים, אחד אחד, ויוצאים בדלת הפתוחה. האחרון שיוצא הוא איש המעבורת. החבל עוד מתנדנד אחריו.',
    shore: 'בחזרה על החוף',
    shoreText: 'השמועה מגיעה לפונדק לפני הסירה. לגילדת הגאות יש מפה על השולחן ומסלול שצריך להפליג בו, והקפטן מארו מזמין את הסיבוב הראשון. הוא שואל מה החבורה מצאה מאחורי המזבח. הוא שואל פעמיים.',
    shoreMore: 'אם יראו לו את הפנקס, הוא יצחק, ישלם וייעלם עד הבוקר. אם ישקרו, הוא רק יחייך אל הפנס שלהם. מאותו לילה מישהו חותר אחריהם בכל לילה, תמיד באותו מרחק.',
    beast: {
      name: 'רוח גלים', type: 'אל־מת בינוני, רע וניטרלי',
      stats: [['דרגת שריון', '13'], ['נקודות חיים', '58 (9d8 + 18)'], ['מהירות', '30 רגל, שחייה 40 רגל']],
      abilities: ['כוח', 'זרז', 'חוס', 'תבנ', 'חכמ', 'כרז'],
      more: [['חושים', 'ראיית חושך 60 רגל, הבחנה קבועה 11'], ['אתגר', '4 (נק״נ 1,100; תוסף שליטה +2)']],
      traits: [['ילידת הגאות.', 'כל עוד הרוח במים, אי אפשר לאחוז או לרסן אותה.']],
      actions: 'פעולות',
      attacks: [['התקפות מרובות.', 'הרוח תוקפת פעמיים באחיזה קרה.'], ['אחיזה קרה.', 'התקפה בקרב פנים אל פנים: +5, הישג 5 רגל. פגיעה: 14 (2d10 + 3) נזק נקרוטי.'], ['צלצול (טעינה מחדש 5–6).', 'זריקת הצלה של חוסן: דרגת קושי 12, כל יצור בטווח 30 רגל. כישלון: היעד מתחרש לדקה ונופל שרוע.']],
    },
  },
};

const SCORES = ['10 (+0)', '16 (+3)', '14 (+2)', '10 (+0)', '12 (+1)', '15 (+2)'];

export const bookChapter = (lang) => words[lang];

/** The chapter's text after its title. `art` holds the picture places' keys in this edition: the banner's (the serpent), the harbour's, the tavern's and the wraith's. */
export function chapterText(lang, art) {
  const w = words[lang];
  const b = w.beast;
  const pairs = (list) => list.map(([label, value]) => `**${label}** ${value}`).join('\n\n');
  const named = (list) => list.map(([label, value]) => `***${label}*** ${value}`).join('\n\n');
  const table = (head, rows) => [head, head.map(() => ':---'), ...rows].map((r) => `| ${r.join(' | ')} |`).join('\n');
  return `
{{chapter-art
![${w.title}](art:${art.serpent})
}}

${w.intro}

## ${w.quay}

{{descriptive
${w.quayRead}
}}

${w.quayText}

{{place
![${w.quay}](art:${art.harbour})
}}

${w.quayMore}

\\column

{{note
##### ${w.noteTitle}
${w.note}
}}

{{secret
${w.secret}
}}

## ${w.crossing}

${w.crossingText}

${table(w.head, w.rows.map((r, i) => [i + 1, r]))}

${w.crossingMore}

{{width:4cm,margin-left:2cm,margin-right:2cm,mix-blend-mode:multiply,--gd-art-grade:grayscale(1)
![${b.name}](art:${art['wraith-full']})
}}

\\page

## ${w.nave}

{{descriptive
${w.naveRead}
}}

${w.naveText}

${w.sailors}

## ${w.loft}

${w.loftText}

${w.found}

${w.items.map((x) => `- ${x}`).join('\n')}

\\column

{{monster,frame
## ${b.name}
*${b.type}*
___
${pairs(b.stats)}
___
${table(b.abilities, [SCORES])}
___
${pairs(b.more)}
___
${named(b.traits)}

### ${b.actions}

${named(b.attacks)}
}}

${w.after}

{{place,wide
![${w.shore}](art:${art.tavern})
}}

## ${w.shore}

${w.shoreText}

\\column

${w.shoreMore}
`;
}
