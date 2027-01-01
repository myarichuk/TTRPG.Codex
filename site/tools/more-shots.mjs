// The screens after the main set: a map, the items page, "Show the players", character creation, the lookup box, Improvise, the
// homebrew form, an ability's script and a world builder proposal. They run last, because they add things the other shots should not show.
import { createServer } from 'node:http';
import { join } from 'node:path';
import { more } from './demo-more.mjs';

/** Answers like a chat model with a fixed proposal, so the review screen can be shown without a key or a request to anyone. */
function standInModel({ reply, entries }) {
  let asked = 0;
  const server = createServer((req, res) => {
    req.resume();
    req.on('end', () => {
      const chunk = (delta, finish_reason = null) => `data: ${JSON.stringify({ id: 'r', object: 'chat.completion.chunk', created: 1, model: 'demo', choices: [{ index: 0, delta, finish_reason }] })}\n\n`;
      const first = asked++ === 0;
      res.writeHead(200, { 'content-type': 'text/event-stream' });
      res.end((first
        ? chunk({ role: 'assistant', tool_calls: [{ index: 0, id: 'c1', type: 'function', function: { name: 'propose_changes', arguments: JSON.stringify({ entries }) } }] }) + chunk({}, 'tool_calls')
        : chunk({ role: 'assistant', content: reply }) + chunk({}, 'stop')) + 'data: [DONE]\n\n');
    });
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve({ url: `http://127.0.0.1:${server.address().port}/v1`, close: () => server.close() })));
}

export async function moreShots({ dm, d, lang, run, campaignId, art, post, shoot: take, interactive, settle }) {
  const m = more[lang];
  const id = (testId) => dm.getByTestId(testId);
  const shoot = (name) => take(dm, lang, name);
  const size = (height, width = 1100) => dm.setViewportSize({ width, height });
  const open = async (path) => { await dm.goto(path.startsWith('/') ? path : `/campaigns/${campaignId}/${path}`); await interactive(dm); };
  const again = async () => { await dm.reload(); await interactive(dm); }; // without the notes that say what was just done
  const top = () => dm.evaluate(() => window.scrollTo(0, 0));

  // The region's map, with both places pinned and shown to the players.
  await size(940);
  await open('world');
  await id('add-region-map').first().click();
  await id('map-no-picture').waitFor();
  await settle(dm, 800);
  await id('map-file').setInputFiles(join(art, 'harbour.jpg'));
  await id('map-image').waitFor();
  await dm.locator('.map-stage[style*=transform]').waitFor();
  await id('map-toggle-shown').click();
  for (const [place, x, y] of [[d.places[0].name, 0.2, 0.7], [d.places[1].name, 0.42, 0.3]]) { // clear of the side panel, which lies over the map (on the left in Hebrew)
    await id('map-off-row').filter({ hasText: place }).getByTestId('map-place').click();
    await id('map-placing').waitFor();
    const box = await id('map-viewport').boundingBox();
    await dm.mouse.click(box.x + box.width * (lang === 'he' ? 1 - x : x), box.y + box.height * y);
    await id('map-on-row').filter({ hasText: place }).waitFor();
  }
  await again();
  await dm.locator('.map-stage[style*=transform]').waitFor();
  await shoot('map');

  await size(1150);
  await open('items');
  for (const [to, type, entry] of [['aria', 'equipment', 'longsword'], ['aria', 'equipment', 'shield'], ['bram', 'equipment', 'dagger'], [null, 'equipment', 'potion-of-healing'], [null, 'equipment', 'lantern-hooded'], [null, 'magic-item', 'bag-of-holding']]) {
    await id('give-to').selectOption(to ? `${to}-${run}` : 'stash');
    await id('give-type').selectOption(type);
    await settle(dm, 300);
    for (const option = dm.locator(`[data-option="${entry}"]`); !(await option.count());) {
      await id('give-options').locator('> li:not([data-option]) button').click(); // the next page of the list
      await settle(dm, 400);
    }
    await dm.locator(`[data-option="${entry}"] button`).click();
    await settle(dm, 600);
  }
  await id('give-to').selectOption('stash');
  await id('coins-gp').fill('120');
  await id('coins-gp').press('Tab');
  await id('coins-give').click();
  await settle(dm, 600);
  await again();
  await shoot('items');

  // Outside a fight, with the harbour's picture and a letter held up; the GM sees what the players see.
  await size(900);
  await open('table');
  if (await id('start-table').count()) await id('start-table').click();
  await id('show-open').click();
  await id('show-panel').waitFor();
  await id('show-choice').filter({ hasText: d.region }).first().click();
  await id('show-title').fill(d.places[0].name);
  await id('show-text').fill(m.letter);
  await id('show-text').press('Tab');
  await id('show-it').click();
  await id('shown-picture').waitFor();
  await settle(dm, 800);
  await top();
  await shoot('shown');
  await id('show-stop').click();

  await size(900);
  await open('table');
  await id('improvise').click();
  await id('story-panel').waitFor();
  await id('story-name').fill(m.story.name);
  await id('story-name').press('Tab');
  for (const [who, text, dice] of m.story.lines) {
    await id('story-who').selectOption(`${who}-${run}`);
    await id('story-text').fill(text);
    await id('story-dice').fill(dice);
    await id('story-add').click();
    await settle(dm, 600);
  }
  await id('story-panel').evaluate((el) => window.scrollTo(0, el.getBoundingClientRect().top + window.scrollY - 90));
  await shoot('improvise');
  await id('story-done').click();

  await size(820);
  await open('table');
  await id('lookup-open').first().click();
  await id('lookup-input').fill(m.find);
  await id('lookup-result').first().waitFor();
  await dm.keyboard.press('Enter');
  await id('lookup-entry').waitFor();
  await shoot('lookup');
  await id('lookup-close').click();

  await size(1150);
  await open('cast');
  await id('create-character').click();
  await id('create-character-kind').selectOption('PlayerCharacter');
  await id('create-character-name').fill(m.newcomer);
  await id('create-character-guided').click();
  await id('guide-title').waitFor();
  await id('entry-pick-wizard').check();
  await settle(dm, 900);
  await top();
  await shoot('creation');

  await post('/test/seed/homebrew', [{ campaignId, entryId: `tide-${run}`, type: 'feat', name: m.feat.name, description: m.feat.text, isPublished: true, properties: { uses: { key: 'tide', max: 2, recoversOn: ['Long Rest'] }, script: m.feat.script } }]);
  await size(900);
  await open(`library/feat/tide-${run}?homebrew=1`);
  await id('edit-homebrew').click();
  await id('homebrew-editor').waitFor();
  await settle(dm, 800);
  await id('homebrew-next').click();
  await id('homebrew-next').click();
  await settle(dm, 800);
  await id('feature-grants-summary').click();
  const showAt = (testId) => id(testId).evaluate((el) => el.scrollIntoView({ block: 'start' }));
  await settle(dm, 500);
  await showAt('feature-grants-summary');
  await shoot('homebrew');
  await showAt('grant-script');
  await size(1150, 1280); // wide and tall enough for the code and what the try answers
  await id('script-try-amount').fill('12');
  await id('script-try-type').selectOption('cold');
  await id('script-try-run').click();
  await settle(dm, 900);
  await showAt('grant-script');
  await shoot('ability-script');

  const model = await standInModel(m.build);
  try {
    await size(900);
    await open('/settings/ai');
    await id('ai-add-provider').click();
    await settle(dm, 600);
    await id('ai-kind').selectOption('custom');
    await id('ai-name').fill('Demo');
    await id('ai-url').fill(model.url);
    await id('ai-model').fill('demo');
    await id('ai-save').click();
    await id('ai-provider-list').getByText('Demo').first().waitFor();
    await size(900, 1280);
    await open('build');
    await id('world-chat-input').fill(m.build.ask);
    await id('world-chat-send').click();
    await id('world-proposal-card').first().waitFor({ timeout: 60_000 });
    await settle(dm, 2500);
    await shoot('world-proposal');
  } finally { model.close(); }
}
