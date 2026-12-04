// Dates slots in the viewer's zone (DESIGN.md §35.2): a dates poll in America/New_York, seen by an anonymous visitor
// whose browser runs in Europe/Amsterdam (the harness's Firefox zone). js/dates.js shows each timed slot's second line
// and the line naming both zones, on the vote page and on the results page; a whole day gets none.
export const name = 'viewer-zone';

const field = f => `.editor-form [id$="-f-${f}"]`;

export async function run({ app, browser, state, check, defer }) {
  const page = state.admin;
  // In July both zones keep summer time: 19:00–21:00 EDT is 01:00–03:00 CEST on the next day.
  const year = new Date().getUTCFullYear() + 1;
  const date = `${year}-07-10`;
  const nextDay = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'][new Date(Date.UTC(year, 6, 11)).getUTCDay()];

  await page.gotoInteractive('/polls/new');
  await page.waitFor(`!!document.querySelector('.editor-form .editor-help-row button')`, 'the editor');
  await page.clickText('Dates', 'label');
  await page.waitFor(`!!document.querySelector('.editor-calendar')`, 'the calendar');
  await page.fill(field('title'), 'Call across the ocean (e2e)');
  await page.fill(field('timezone'), 'America/New_York');
  await page.clickText('Text', '[aria-label="Options editor"] label');
  await page.waitFor(`!!document.querySelector('textarea.editor-options-text')`, 'the dates text');
  await page.fill('textarea.editor-options-text', `${date} 19:00-21:00\n${year}-07-12\n`);
  await page.click('.editor-form label[for$="-results-2"]');
  await page.interactive();
  await page.clickText('Create poll', 'button');
  await page.waitFor(`/^\\/polls\\/[^/]+\\/share$/.test(location.pathname)`, 'the share page after Create poll', 20_000);
  const id = (await page.eval('location.pathname')).split('/')[2];
  check('dates poll in New York created', !!id);

  const ctx = await browser.newUserContext();
  defer(() => browser.removeUserContext(ctx));
  const visitor = await browser.newPage({ base: app.base, userContext: ctx });
  defer(() => visitor.close());
  check('the browser runs in Amsterdam', await visitor.eval('Intl.DateTimeFormat().resolvedOptions().timeZone') === 'Europe/Amsterdam');

  const expected = `${nextDay} 01:00–03:00 your time`;
  for (const path of [`/p/${id}`, `/p/${id}/results`]) {
    await visitor.goto(path);
    await visitor.waitFor(`!!document.querySelector('[data-utc]:not([hidden])')`, `the local line on ${path}`).catch(() => { });
    const zones = await visitor.eval(`[...document.querySelectorAll('[data-dates-zones]:not([hidden])')].map(e => e.textContent).join('|')`);
    check(`${path}: the zones line`, zones === 'Poll time: America/New_York · your time: Europe/Amsterdam', zones);
    const lines = await visitor.eval(`[...new Set([...document.querySelectorAll('[data-utc]:not([hidden])')].map(e => e.textContent))].join('|')`);
    check(`${path}: the slot in the browser's zone`, lines === expected, `${lines} (expected ${expected})`);
    const hiddenOnly = await visitor.eval(`document.querySelectorAll('[data-utc]').length === document.querySelectorAll('[data-utc]:not([hidden])').length`);
    check(`${path}: one line per layout, none for the whole day`, hiddenOnly && await visitor.eval(`document.querySelectorAll('[data-utc]').length`) === 3);
  }
}
