// Text for the screens added after the first set (more-shots.mjs), in the voice of demo-data.mjs. Everything here is typed into the app.
const script = (log) => `export function onDamaged(ev, sheet, ctx) {
  if (ctx.me.uses < 1 || ev.damageType !== "cold") return [];
  return [
    { uses: { by: -1 } },
    { heal: { amount: sheet.values.level } },
    { log: "${log}" }
  ];
}`;

export const more = {
  en: {
    find: 'grappled',
    newcomer: 'Wren Tallow',
    letter: 'The ferry stops at dusk. Do not wait for me on the quay.',
    story: { name: 'The bell rope', lines: [['aria', 'I wrap the bell rope round the wraith and pull.', '1d20+5'], ['bram', 'I kick the bell loose from its beam.', '1d20+5']] },
    feat: { name: 'Gift of the Tide', text: 'When cold damage would slow you, the sea gives some of it back. You regain hit points equal to your level. You can do this twice, and you regain all uses on a long rest.', script: script('The tide gives back what the cold took') },
    build: {
      ask: 'Who in Saltmere wants the bell to keep ringing? Give me a faction, someone to meet and a place.',
      reply: 'Three entries are ready to review. They share one secret: somebody is paid to ring the bell.',
      entries: [
        { ref: 'f', kind: 'wiki', pageKind: 'faction', name: 'The Low Lanterns', text: 'Wreckers who hang false lights on the rocks. The bell covers the sound of their oars, so they want it to ring until spring.' },
        { ref: 'n', kind: 'npc', name: 'Sister Halle', text: 'She tends the harbour shrine and sells candles that burn green. She knows the hour of every tide, and who pays the bell-ringer.' },
        { ref: 'p', kind: 'place', name: 'The Candle Cellar', text: 'A dry room under the shrine with crates marked for ships that never arrived. A tunnel runs from here to the water.' },
      ],
    },
  },
  ru: {
    find: 'схваченный',
    newcomer: 'Рен Талоу',
    letter: 'Паром не ходит после заката. Не ждите меня на причале.',
    story: { name: 'Верёвка колокола', lines: [['aria', 'Обматываю призрака верёвкой колокола и тяну.', '1d20+5'], ['bram', 'Выбиваю колокол из балки ногой.', '1d20+5']] },
    feat: { name: 'Дар прилива', text: 'Когда вас ранит холод, море возвращает часть отнятого. Вы восстанавливаете здоровье в размере своего уровня. Так можно сделать дважды, а после долгого отдыха применения возвращаются.', script: script('Прилив вернул то, что забрал холод') },
    build: {
      ask: 'Кому в Солтмире выгодно, чтобы колокол звонил? Нужны фракция, персонаж и место.',
      reply: 'Три записи готовы к проверке. У них одна общая тайна: звонарю кто-то платит.',
      entries: [
        { ref: 'f', kind: 'wiki', pageKind: 'faction', name: 'Низкие фонари', text: 'Мародёры, которые вешают на скалах ложные огни. Звон заглушает их вёсла, поэтому им нужно, чтобы колокол звонил до весны.' },
        { ref: 'n', kind: 'npc', name: 'Сестра Халле', text: 'Присматривает за портовым святилищем и продаёт свечи с зелёным пламенем. Знает час каждого прилива и того, кто платит звонарю.' },
        { ref: 'p', kind: 'place', name: 'Свечной погреб', text: 'Сухая комната под святилищем. Здесь стоят ящики для кораблей, которые так и не пришли. Отсюда к воде ведёт ход.' },
      ],
    },
  },
  he: {
    find: 'אחוז',
    newcomer: 'רן טאלו',
    letter: 'המעבורת לא יוצאת אחרי השקיעה. אל תחכו לי על הרציף.',
    story: { name: 'חבל הפעמון', lines: [['aria', 'אני כורכת את חבל הפעמון סביב הרפאים ומושכת.', '1d20+5'], ['bram', 'אני בועט בפעמון ומשחרר אותו מהקורה.', '1d20+5']] },
    feat: { name: 'מתנת הגאות', text: 'כשנזק קור פוגע בך, הים מחזיר לך חלק ממנו. נקודות הפגיעה שלך עולות כמספר הדרגה שלך. אפשר לעשות זאת פעמיים, וכל השימושים חוזרים אחרי מנוחה ארוכה.', script: script('הגאות החזירה את מה שהקור לקח') },
    build: {
      ask: 'מי בסולטמיר רוצה שהפעמון ימשיך לצלצל? נחוצים לי פלג, דמות לפגוש ומקום.',
      reply: 'שלוש רשומות מוכנות לבדיקה. יש להן סוד אחד משותף: מישהו משלם כדי שהפעמון יצלצל.',
      entries: [
        { ref: 'f', kind: 'wiki', pageKind: 'faction', name: 'הפנסים הנמוכים', text: 'בוזזים שתולים אורות כוזבים על הסלעים. הצלצול מסתיר את רעש המשוטים שלהם, ולכן הם רוצים שהפעמון יצלצל עד האביב.' },
        { ref: 'n', kind: 'npc', name: 'האחות האלה', text: 'מטפלת במקדש הנמל ומוכרת נרות שבוערים בירוק. היא יודעת את שעת כל גאות, וגם מי משלם למצלצל.' },
        { ref: 'p', kind: 'place', name: 'מרתף הנרות', text: 'חדר יבש מתחת למקדש, ובו ארגזים של ספינות שלא הגיעו. מנהרה יורדת מכאן אל המים.' },
      ],
    },
  },
};
