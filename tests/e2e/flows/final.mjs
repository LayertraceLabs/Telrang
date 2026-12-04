// The final date (DESIGN.md §35.1): the owner picks one of the dates poll's options on its results page (list view, a
// plain form), confirms "Pick and close" on the open poll, and the poll closes; the "Final" badge marks the option in all
// three layouts; an anonymous visitor sees the final line on the vote page and gets the calendar file; the owner clears it.
export const name = 'final-date';

export async function run({ app, browser, state, check, defer }) {
  const page = state.admin; // the dates poll's owner
  const id = state.polls.dates;
  const toList = async () => {
    await page.clickText('List', '.dates-switch label');
    await page.waitFor(`!!document.querySelector('.dates-list [data-final-pick], .dates-list [data-final-clear]') && document.querySelector('.dates-list').offsetParent !== null`, 'the list view');
  };

  await page.goto(`/p/${id}/results`);
  await toList();
  const picks = await page.eval(`document.querySelectorAll('.dates-list [data-final-pick]').length`);
  check('owner: Pick final date on every list row', picks === 3, String(picks));
  const key = await page.eval(`document.querySelector('.dates-list [data-final-pick]').dataset.finalPick`);
  await page.click(`.dates-list [data-final-pick="${key}"]`);
  await page.waitFor(`!!document.querySelector('.final-confirm')`, 'the confirm line');
  check('open poll: the confirm line says the poll closes', await page.eval(`document.querySelector('.final-confirm').innerText.includes('Picking closes the poll.')`),
    await page.eval(`document.querySelector('.final-confirm').innerText`));
  await page.clickText('Pick and close', '.final-confirm button');
  await page.waitFor(`location.pathname === '/p/${id}/results' && !!document.querySelector('[data-final-line="q1"]')`, 'the final line');
  check('picked and closed', await page.eval(`[...document.querySelectorAll('.badge')].some(b => b.textContent.trim() === 'Closed')`));
  const badges = await page.eval(`[...document.querySelectorAll('[data-final]')].map(b => b.closest('[data-panel]')?.dataset.panel).join()`);
  check('Final badge in the calendar, list and timeline', badges === 'calendar,list,timeline', badges);
  check('the best-date highlight stays a separate mark', await page.eval(`!document.querySelector('[data-final].dates-best-badge')`));

  // ---- an anonymous visitor: the line on the vote page, the calendar file ----
  const ctx = await browser.newUserContext();
  defer(() => browser.removeUserContext(ctx));
  const visitor = await browser.newPage({ base: app.base, userContext: ctx });
  defer(() => visitor.close());
  await visitor.goto(`/p/${id}`);
  check('visitor: the final line on the vote page', await visitor.eval(`document.querySelector('[data-final-line="q1"]')?.innerText.includes('Final')`),
    await visitor.eval('document.body.innerText.slice(0, 400)'));
  check('visitor: no pick buttons', await visitor.eval(`!document.querySelector('[data-final-pick], [data-final-clear]')`));
  const ics = await visitor.eval(`fetch(document.querySelector('[data-final-line] a[download]').href)
    .then(async r => r.status + ' ' + r.headers.get('content-type') + ' ' + (await r.text()).split('\\r\\n').slice(0, 1).join())`);
  check('visitor: the calendar file', ics === '200 text/calendar; charset=utf-8 BEGIN:VCALENDAR', ics);

  // ---- the owner clears it ----
  await toList();
  await page.click('.dates-list [data-final-clear]');
  await page.waitFor(`location.pathname === '/p/${id}/results' && !document.querySelector('[data-final-line]') && !document.querySelector('[data-final]')`, 'the pick cleared');
  check('cleared: logged', await page.eval(`document.querySelector('.change-log')?.innerText.includes('Final date cleared')`));
}
