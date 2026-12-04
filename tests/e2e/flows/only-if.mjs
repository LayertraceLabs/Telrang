// "Only if" rules (DESIGN.md §35.3): a rule is built in the editor by ticking (a question on its page: only if Coming? is
// No; a page: only if Coming? is Yes), the preview follows it live, and on the vote page the same-page follow-up appears
// and disappears as the voter answers (js/show-if.js) while the conditional page is skipped or shown by the server. The
// browser and the server must agree: what the browser shows, the server asks for (a shown required question blocks
// Next); what it hides, the server neither asks for nor stores.
import fs from 'node:fs';
import { formAge } from './setup.mjs';
import { addFromSimple } from './structured-editor.mjs';

export const name = 'only-if';

const field = f => `.editor-form [id$="-f-${f.replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '')}"]`;

async function outline(page, label) {
  const ok = await page.eval(`(() => { document.querySelectorAll('[data-e2e-target]').forEach(e => e.removeAttribute('data-e2e-target'));
    const b = [...document.querySelectorAll('.editor-outline .outline-item')].find(b => b.querySelector('.outline-label')?.textContent.trim() === ${JSON.stringify(label)});
    b?.setAttribute('data-e2e-target', ''); return !!b; })()`);
  if (!ok) throw new Error(`no outline item "${label}": ${await page.eval(`[...document.querySelectorAll('.outline-label')].map(l => l.textContent.trim()).join(' | ')`)}`);
  await page.click('[data-e2e-target]');
  await page.waitFor(`document.querySelector('.editor-outline .outline-item.selected .outline-label')?.textContent.trim() === ${JSON.stringify(label)}`, `"${label}" selected`);
}

const waitPlace = (page, text) =>
  page.waitFor(`document.querySelector('.editor-item-place')?.textContent.trim() === ${JSON.stringify(text)}`, `the item "${text}"`)
    .catch(async e => { throw new Error(`${e.message}: ${await page.eval(`document.querySelector('.editor-item-place')?.textContent.trim() ?? ''`)}`); });

async function options(page, labels) {
  for (const [i, v] of labels.entries()) {
    if (i >= await page.eval(`document.querySelectorAll('.editor-option-main input').length`)) {
      await page.clickText('Add option', 'button');
      await page.waitFor(`document.querySelectorAll('.editor-option-main input').length > ${i}`, 'a new option row');
    }
    await page.fill(`.editor-option:nth-child(${i + 1}) .editor-option-main input`, v);
  }
}

const type = (page, label) => page.clickText(label, '[aria-label="Question type"] label');

/** The rule line under an outline item. */
const ruleLine = (page, label) => page.eval(`[...document.querySelectorAll('.editor-outline .outline-item')]
  .find(b => b.querySelector('.outline-label')?.textContent.trim() === ${JSON.stringify(label)})?.querySelector('.outline-rule')?.textContent.trim() ?? ''`);

/** Ticks a chip of the selected item's "Only if" control: the option `chip` of the question `question`. */
async function tick(page, question, chip) {
  await page.clickText(chip, `.editor-only-if [aria-label=${JSON.stringify(question)}] .only-if-chip`);
}

async function addRule(page, question, chip, line, item) {
  await page.clickText('Add rule', '.editor-only-if button');
  await page.waitFor(`!!document.querySelector('.editor-only-if .only-if-chip')`, 'the rule rows');
  await tick(page, question, chip);
  await page.waitFor(`[...document.querySelectorAll('.editor-outline .outline-rule')].some(r => r.textContent.trim() === ${JSON.stringify(line)})`, `the rule line "${line}"`)
    .catch(async e => { throw new Error(`${e.message}: ${await ruleLine(page, item)}`); });
}

const steps = page => page.eval(`[...document.querySelectorAll('.vote-pages li')].map(li => li.textContent.trim()).join('|')`);
const onPage = (page, text) => page.waitFor(`document.querySelector('[aria-current="step"]')?.textContent.trim() === ${JSON.stringify(text)}`, `page "${text}"`, 15_000)
  .catch(async e => { throw new Error(`${e.message}: ${await steps(page)} ${await page.eval(`document.querySelector('[role=alert]')?.textContent ?? ''`)}`); });
/** The follow-up's fieldset is shown (JS judged its rule true). */
const followUpShown = page => page.eval(`(() => { const f = document.querySelector('fieldset[data-q="q2"]'); return !!f && !f.hidden && !f.disabled; })()`);

export async function run({ app, browser, state, check, tolerate, defer }) {
  const page = state.admin;

  // ---- build it in the editor, by ticking ----
  await page.gotoInteractive('/polls/new');
  await page.waitFor(`!!document.querySelector('.editor-form .editor-help-row button')`, 'the editor');
  const title = 'Dinner (e2e only if)';
  await page.fill(field('title'), title);
  await addFromSimple(page, 'Add page');
  await waitPlace(page, 'Page 2 · Question 2 of 2');
  await type(page, 'Choice');
  await page.fill(field('questions[1].prompt'), 'Food');
  await options(page, ['Vegan', 'Fish']);

  await outline(page, title);
  check('first page: no "Only if" control', await page.eval(`!document.querySelector('.editor-only-if')`));
  await type(page, 'Choice');
  await page.fill(field('questions[0].prompt'), 'Coming?');
  await page.click(field('questions[0].required'));
  await options(page, ['Yes', 'No', 'Maybe']);
  await page.waitFor(`[...document.querySelectorAll('.outline-label')].some(l => l.textContent.trim() === 'Coming?')`, 'the question renamed');

  await page.interactive(); // the outline is still re-rendering after the last field: a click now can land on a button being replaced
  await page.clickText('Add question', '.editor-outline .editor-addbar button');
  await waitPlace(page, 'Page 1 · Question 2 of 3');
  await type(page, 'Text');
  await page.waitFor(`!!document.querySelector('${field('questions[1].multiline')}')`, 'the text settings');
  await page.fill(field('questions[1].prompt'), 'Why not?');
  await page.click(field('questions[1].required'));
  check('a question: its rule looks at the questions before it', await page.eval(`[...document.querySelectorAll('.editor-only-if .only-if-question, .editor-only-if button')].some(b => b.textContent.trim() === 'Add rule')`));
  await addRule(page, 'Coming?', 'No', 'Only if Coming? is No', 'Why not?');
  check('the chip is ticked', await page.eval(`[...document.querySelectorAll('.editor-only-if .only-if-chip')].some(c => c.textContent.trim() === 'No' && c.getAttribute('aria-pressed') === 'true')`));
  // is / is not turns the row around, and back.
  await page.clickText('is not', '.editor-only-if .only-if-not-btn');
  await page.waitFor(`[...document.querySelectorAll('.editor-outline .outline-rule')].some(r => r.textContent.trim() === 'Only if Coming? is not No')`, 'is not');
  await page.clickText('is', '.editor-only-if .only-if-not-btn');
  await page.waitFor(`[...document.querySelectorAll('.editor-outline .outline-rule')].some(r => r.textContent.trim() === 'Only if Coming? is No')`, 'is again');

  // A ticked option that is removed stays as a chip of its own until it is unticked.
  await tick(page, 'Coming?', 'Maybe');
  await page.waitFor(`[...document.querySelectorAll('.editor-outline .outline-rule')].some(r => r.textContent.trim() === 'Only if Coming? is No or Maybe')`, 'No or Maybe');
  await outline(page, 'Coming?');
  await page.click('[aria-label="Remove option 3"]');
  await page.waitFor(`document.querySelectorAll('.editor-option-main input').length === 2`, 'Maybe removed');
  await outline(page, 'Why not?');
  await page.waitFor(`[...document.querySelectorAll('.editor-only-if .only-if-chip-dead')].some(c => c.textContent.trim() === 'Removed option')`, 'the removed option as a chip');
  check('a removed option: its tick shows with the rule\'s error', await page.eval(`(document.querySelector('.editor-only-if .invalid-feedback')?.textContent.trim() ?? '').length > 0`),
    await page.eval(`document.querySelector('.editor-only-if')?.innerText ?? ''`));
  await page.clickText('Removed option', '.editor-only-if .only-if-chip-dead');
  await page.waitFor(`!document.querySelector('.editor-only-if .only-if-chip-dead')`, 'the dead tick gone');
  await page.waitFor(`[...document.querySelectorAll('.editor-outline .outline-rule')].some(r => r.textContent.trim() === 'Only if Coming? is No')`, 'back to No');
  check('a removed option: unticked on its own, the row stays', await page.eval(`[...document.querySelectorAll('.editor-only-if .only-if-chip')].some(c => c.textContent.trim() === 'No' && c.getAttribute('aria-pressed') === 'true')`));

  for (const [label, value] of [['1 · Page 1', 'Attending'], ['2 · Page 2', 'Diet']]) {
    await outline(page, label);
    await page.fill(field(`pages[${label[0] - 1}].title`), value);
    await page.waitFor(`[...document.querySelectorAll('.outline-label')].some(l => l.textContent.trim() === ${JSON.stringify(`${label[0]} · ${value}`)})`, `page ${value}`);
  }
  await addRule(page, 'Coming?', 'Yes', 'Only if Coming? is Yes', '2 · Diet');
  check('a page: its rule looks at earlier pages only', await page.eval(`![...document.querySelectorAll('.editor-only-if .only-if-question')].some(b => b.textContent.trim() === 'Food')`));

  // A same-page rule on page 2 too (the preview moves between two live pages).
  await page.interactive(); // the outline is still re-rendering after the last field: a click now can land on a button being replaced
  await page.clickText('Add question', '.editor-outline .editor-addbar button');
  await waitPlace(page, 'Page 2 · Question 4 of 4');
  await type(page, 'Text');
  await page.waitFor(`!!document.querySelector('${field('questions[3].multiline')}')`, 'the text settings');
  await page.fill(field('questions[3].prompt'), 'Allergy');
  await addRule(page, 'Food', 'Vegan', 'Only if Food is Vegan', 'Allergy');

  await page.clickText('Add page', '.editor-outline .editor-addbar button');
  await waitPlace(page, 'Page 3 · Question 5 of 5');
  await type(page, 'Text');
  await page.waitFor(`!!document.querySelector('${field('questions[4].multiline')}')`, 'the text settings');
  await page.fill(field('questions[4].prompt'), 'Anything else');
  await outline(page, '3 · Page 3');
  await page.fill(field('pages[2].title'), 'Last');
  await page.waitFor(`[...document.querySelectorAll('.outline-label')].some(l => l.textContent.trim() === '3 · Last')`, 'page Last');

  // ---- the preview: the same-page rule is live ----
  await page.click('[role=tab][id$="-tab-Preview"]');
  await page.waitFor(`!!document.querySelector('.editor-preview-card [data-show-root], .editor-preview-card[data-show-root]')`, 'the preview with a rule');
  const previewItem = prompt => `[...document.querySelectorAll('.editor-preview-card fieldset[data-q]')].find(f => f.querySelector('legend')?.textContent.includes(${JSON.stringify(prompt)}))`;
  await page.waitFor(`${previewItem('Why not?')}?.hidden === true`, 'preview: Why not? hidden before an answer');
  await page.clickText('No', '.editor-preview-card label');
  await page.waitFor(`${previewItem('Why not?')}?.hidden === false`, 'preview: Why not? shown after No');
  check('preview: the follow-up follows the answer', true);
  // Page 2 has a live rule as well: it is judged as soon as the page shows, without an answer first.
  await page.clickText('2 · Diet', '.preview-pages button');
  await page.waitFor(`document.querySelector('.editor-preview-card')?.textContent.includes('Only if Coming? is Yes')`, 'preview: the page rule line');
  await page.waitFor(`${previewItem('Allergy')}?.hidden === true`, 'preview page 2: Allergy judged on arrival');
  await page.clickText('Vegan', '.editor-preview-card label');
  await page.waitFor(`${previewItem('Allergy')}?.hidden === false`, 'preview page 2: Allergy after Vegan');
  check('preview: a second live page is judged', true);
  await page.clickText('1 · Attending', '.preview-pages button');
  await page.waitFor(`${previewItem('Why not?')}?.hidden === true`, 'preview: back on page 1, judged again');

  // ---- create ----
  await page.click('[role=tab][id$="-tab-Questions"]');
  await page.interactive();
  await page.clickText('Create poll', 'button');
  await page.waitFor(`/^\\/polls\\/[^/]+\\/share$/.test(location.pathname)`, 'the share page after Create poll', 20_000)
    .catch(async e => { throw new Error(`${e.message}: ${await page.eval(`document.querySelector('.editor-form')?.innerText.slice(0, 2000) ?? ''`)}`); });
  const id = (await page.eval('location.pathname')).split('/')[2];
  check('poll with rules created', !!id);

  // ---- vote with JS ----
  const ctx = await browser.newUserContext();
  defer(() => browser.removeUserContext(ctx));
  const voter = await browser.newPage({ base: app.base, userContext: ctx });
  defer(() => voter.close());
  await voter.goto(`/p/${id}`);
  await onPage(voter, '1 · Attending');
  await voter.waitFor(`document.querySelector('fieldset[data-q="q2"]')?.hidden === true`, 'Why not? hidden until No');
  check('vote: the pages that apply so far', (await steps(voter)) === '1 · Attending|2 · Last', await steps(voter));
  check('vote: the rule line is for no-JS only', await voter.eval(`[...document.querySelectorAll('[data-show-line]')].every(l => l.hidden)`));
  await voter.click('input[name="q1.c"][value="no"]');
  await voter.waitFor(`(() => { const f = document.querySelector('fieldset[data-q="q2"]'); return !!f && !f.hidden; })()`, 'Why not? after No');
  check('vote: the follow-up appears live', await followUpShown(voter));

  // Shown, so asked for: the browser's own required check holds Next back (hidden, below, it does not).
  check('vote: the shown follow-up is required', await voter.eval(`document.querySelector('[name="q2.text"]').matches(':required:invalid')`));
  await voter.clickText('Next', '.vote-submit-bar button');
  await voter.settled();
  check('vote: Next waits for it', await voter.eval(`document.querySelector('[aria-current="step"]')?.textContent.trim() === '1 · Attending'`));
  await voter.fill('[name="q2.text"]', 'Busy');
  await voter.clickText('Next', '.vote-submit-bar button');
  await onPage(voter, '2 · Last');
  check('vote: No skips Diet', (await steps(voter)) === '1 · Attending|2 · Last', await steps(voter));

  // Back, Yes: the follow-up hides and is not posted; Diet now applies.
  await voter.clickText('Back', '.vote-submit-bar button');
  await onPage(voter, '1 · Attending');
  check('vote: Back keeps the follow-up\'s answer', await voter.eval(`document.querySelector('[name="q2.text"]')?.value === 'Busy'`));
  await voter.click('input[name="q1.c"][value="yes"]');
  await voter.waitFor(`document.querySelector('fieldset[data-q="q2"]')?.hidden === true`, 'Why not? hidden after Yes');
  check('vote: the hidden follow-up is disabled', await voter.eval(`document.querySelector('fieldset[data-q="q2"]').disabled`));
  await voter.clickText('Next', '.vote-submit-bar button');
  await onPage(voter, '2 · Diet');
  check('vote: Yes shows Diet', (await steps(voter)) === '1 · Attending|2 · Diet|3 · Last', await steps(voter));
  await voter.click('input[name="q3.c"][value="vegan"]');
  await voter.clickText('Next', '.vote-submit-bar button');
  await onPage(voter, '3 · Last');
  await formAge(voter);
  await voter.clickText('Submit ballot', '.vote-submit-bar button');
  await voter.waitFor(`location.search === '?saved=1'`, 'the saved response', 15_000);
  const summary = await voter.eval('document.body.innerText');
  check('vote: the hidden answer was not stored', summary.includes('Vegan') && !summary.includes('Busy'), summary.slice(0, 800));

  // ---- results: the rule lines ----
  await page.goto(`/p/${id}/results`);
  await page.waitFor(`document.readyState === 'complete' && !!document.querySelector('.results-question')`, 'the results');
  check('results: the rule lines', await page.eval(`(() => { const t = document.body.innerText; return t.includes('Only if Coming? is No') && t.includes('Only if Coming? is Yes'); })()`));

  // ---- parity: js/show-if.js against the table ShowIfParityTests runs through Core ----
  const table = JSON.parse(fs.readFileSync(new URL('../../show-if-cases.json', import.meta.url), 'utf8'));
  const judged = await page.eval(`(async () => {
    const m = await import('/js/show-if.js');
    const out = [];
    for (const c of ${JSON.stringify(table.cases)}) {
      const root = document.createElement('form');
      root.hidden = true;
      root.dataset.showRoot = '';
      root.dataset.showFacts = '{}';
      const groups = new Map();
      for (const q of c.questions) {
        const f = document.createElement('fieldset');
        f.dataset.q = q.key;
        f.dataset.qType = q.type;
        f.dataset.qPrefix = q.key + '.';
        if (q.showIf) f.dataset.showIf = JSON.stringify(q.showIf);
        for (const [name, value] of c.fields) {
          if (!name.startsWith(q.key + '.')) continue;
          const input = document.createElement('input');
          input.type = 'hidden';
          input.name = name;
          input.value = value;
          f.append(input);
        }
        let parent = root;
        if (q.group) {
          if (!groups.has(q.group)) {
            const g = document.createElement('fieldset');
            g.dataset.group = q.group;
            const rule = (c.groups ?? []).find(x => x.key === q.group)?.showIf;
            if (rule) g.dataset.showIf = JSON.stringify(rule);
            root.append(g);
            groups.set(q.group, g);
          }
          parent = groups.get(q.group);
        }
        parent.append(f);
      }
      document.body.append(root);
      m.refresh(root);
      const visible = [...root.querySelectorAll('fieldset[data-q]')]
        .filter(f => !f.hidden && !f.parentElement.closest('fieldset[data-group]')?.hidden).map(f => f.dataset.q);
      out.push(JSON.stringify([c.name, visible]));
      root.remove();
    }
    return out;
  })()`);
  const wrong = judged.map(j => JSON.parse(j)).filter(([name, visible]) =>
    JSON.stringify(visible) !== JSON.stringify(table.cases.find(c => c.name === name).visible));
  check(`parity: js/show-if.js judges all ${table.cases.length} cases of the shared table as Core does`,
    judged.length === table.cases.length && wrong.length === 0, JSON.stringify(wrong));

  // ---- without JS: the follow-up shows with its rule line; the server judges it as the browser did ----
  // As in the vote-pages flow: every app script fails to load from here on (Firefox has no per-context scripting switch).
  const restore = await browser.failRequests(url => /^\/(js|lib|_framework)\//.test(new URL(url).pathname));
  defer(restore);
  tolerate(/\.js|module|script/i, 'the app\'s scripts are made to fail on purpose (no JS)');
  const plainContext = await browser.newUserContext();
  defer(() => browser.removeUserContext(plainContext));
  const plain = await browser.newPage({ base: app.base, userContext: plainContext });
  defer(() => plain.close());
  await plain.goto(`/p/${id}`);
  await onPage(plain, '1 · Attending');
  check('no JS: the follow-up and its rule line show', await followUpShown(plain)
    && await plain.eval(`[...document.querySelectorAll('[data-show-line]')].some(l => !l.hidden && l.textContent.trim() === 'Only if Coming? is No')`));
  await plain.click('input[name="q1.c"][value="yes"]');
  await plain.fill('[name="q2.text"]', 'Typed anyway');
  await plain.clickText('Next', '.vote-submit-bar button');
  await onPage(plain, '2 · Diet');
  await plain.click('input[name="q3.c"][value="fish"]');
  await plain.clickText('Next', '.vote-submit-bar button');
  await onPage(plain, '3 · Last');
  await formAge(plain);
  await plain.clickText('Submit ballot', '.vote-submit-bar button');
  await plain.waitFor(`location.search === '?saved=1'`, 'the saved response', 15_000);
  const plainSummary = await plain.eval('document.body.innerText');
  check('no JS: the answer to the hidden follow-up was not stored', plainSummary.includes('Fish') && !plainSummary.includes('Typed anyway'), plainSummary.slice(0, 800));
}
