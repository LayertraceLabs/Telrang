// Dates ballot (DatesVote.razor, DatesCell.razor, DESIGN.md §21.1). The form's fields are a radio group per option
// (o.{key}: yes / maybe / no), repeated in the three layouts under the same name, so the browser keeps one answer per
// option; without JS the layout switch is a submit button that re-renders. This module switches the layout
// client-side (moving each answer's check into the new layout), replaces the calendar and timeline radios by one
// button per cell that cycles no → yes → maybe → no, and keeps the tally current. Radios are found by data-field and
// checking one unchecks the option's others itself: the home page example (DESIGN.md §23.2) renders them without names
// (so nothing can be posted) and has no form; its layout switch is plain buttons, rendered hidden ([data-view-switch]).
const icons = { yes: 'check', maybe: 'question', no: 'x' };

export function init(root) {
  if (root.dataset.ready) return;
  root.dataset.ready = '1';

  const allowMaybe = root.dataset.maybe === 'true';
  const scope = root.closest('form, [data-ballot]');
  const live = root.querySelector('[data-announce]');
  const shown = root.querySelector('[data-shown-view]');
  const tally = scope?.querySelector('[data-tally]');
  const panels = [...root.querySelectorAll('[data-panel]')];
  const activePanel = () => panels.find(p => !p.hidden) ?? panels[0];
  const cells = panel => [...panel.querySelectorAll('[data-dates-cell]')];
  const keys = [...new Set(cells(root).map(c => c.dataset.key))];
  const pre = CSS.escape(root.dataset.prefix ?? ''); // the question's field prefix in a poll with several questions (§34.4)
  const radios = key => root.querySelectorAll(`input[data-field="${pre}o.${CSS.escape(key)}"]`);
  const answer = key => [...radios(key)].find(r => r.checked)?.value ?? 'no';

  const announce = message => {
    live.textContent = '';
    setTimeout(() => { live.textContent = message; }, 30);
  };

  const next = v => v === 'no' ? 'yes' : v === 'yes' && allowMaybe ? 'maybe' : 'no';

  // Shows a cell's answer: its radio, its state class and, in compact layouts, the cycle button.
  function show(cell, value) {
    // One answer per option across the three layouts (what a shared name does in the vote form).
    for (const r of radios(cell.dataset.key)) r.checked = r.closest('[data-dates-cell]') === cell && r.value === value;
    cell.dataset.state = value;
    const button = cell.querySelector('[data-cycle]');
    if (!button) return;
    button.classList.remove('dates-cell-yes', 'dates-cell-maybe', 'dates-cell-no');
    button.classList.add(`dates-cell-${value}`);
    button.setAttribute('aria-pressed', value === 'yes' ? 'true' : 'false');
    const use = button.querySelector('use');
    if (use) use.setAttribute('href', use.getAttribute('href').replace(/#.*$/, '#' + icons[value]));
    button.querySelector('[data-cycle-text]').textContent = `${cell.dataset.label}: ${value}`;
  }

  function refreshTally() {
    if (!tally) return;
    const values = keys.map(answer);
    const yes = values.filter(v => v === 'yes').length;
    const maybe = values.filter(v => v === 'maybe').length;
    tally.textContent = allowMaybe ? `${yes} yes · ${maybe} maybe` : `${yes} yes`;
  }

  function switchTo(view) {
    const target = panels.find(p => p.dataset.panel === view);
    if (!target || !target.hidden) return;
    const values = new Map(keys.map(k => [k, answer(k)]));
    for (const p of panels) p.hidden = p !== target;
    for (const cell of cells(target)) show(cell, values.get(cell.dataset.key));
    for (const b of root.querySelectorAll('[data-view]')) {
      const on = b.dataset.view === view;
      b.classList.toggle('active', on);
      b.setAttribute('aria-pressed', on ? 'true' : 'false');
    }
    if (shown) shown.value = view;
  }

  root.addEventListener('click', e => {
    const viewButton = e.target.closest('[data-view]');
    if (viewButton) {
      e.preventDefault();
      switchTo(viewButton.dataset.view);
      return;
    }
    const cycle = e.target.closest('[data-cycle]');
    if (!cycle) return;
    const cell = cycle.closest('[data-dates-cell]');
    const value = next(answer(cell.dataset.key));
    show(cell, value);
    refreshTally();
    announce(`${cell.dataset.label}: ${value}.`);
  });

  root.addEventListener('change', e => {
    const cell = e.target.closest?.('[data-dates-cell]');
    if (!cell) return;
    show(cell, e.target.value);
    refreshTally();
  });

  root.classList.add('dates-js');
  for (const s of root.querySelectorAll('[data-view-switch]')) s.hidden = false;
  for (const button of root.querySelectorAll('[data-cycle]')) button.hidden = false;
  for (const cell of cells(activePanel())) show(cell, answer(cell.dataset.key));
  refreshTally();
}

// DESIGN.md §35.2: a timed slot's second line in the browser's zone. The server renders the slots in the poll's zone and
// a hidden placeholder per slot ([data-utc]: the start in UTC, [data-utc-end], the poll-zone day and wall time); a slot that
// reads differently in the browser's zone gets "20:00 your time" (with the weekday when the day differs), and the views
// one line naming both zones. Runs when the module loads (vote page through vote.js, results page directly) and again
// after the owner's live results replace the page's content (results-live.js).
const weekday = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

export function localTimes(scope = document) {
  let zone;
  try { zone = Intl.DateTimeFormat().resolvedOptions().timeZone; } catch { return; }
  if (!zone) return;
  for (const line of scope.querySelectorAll('[data-dates-zones]')) {
    const views = line.closest('[data-dates-views]');
    const poll = line.dataset.pollZone;
    if (!views || !poll || poll === zone) continue;
    let parts;
    try {
      parts = new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
    } catch { continue; }
    const local = iso => {
      const p = Object.fromEntries(parts.formatToParts(new Date(iso)).map(x => [x.type, x.value]));
      return { day: `${p.year}-${p.month}-${p.day}`, time: `${p.hour}:${p.minute}` };
    };
    let shown = 0;
    for (const slot of views.querySelectorAll('[data-utc]')) {
      const start = local(slot.dataset.utc);
      if (start.day === slot.dataset.day && start.time === slot.dataset.wall) continue;
      const day = start.day === slot.dataset.day ? '' : weekday[new Date(`${start.day}T12:00:00Z`).getUTCDay()] + ' ';
      const end = slot.dataset.utcEnd ? '–' + local(slot.dataset.utcEnd).time : '';
      slot.textContent = `${day}${start.time}${end} your time`;
      slot.hidden = false;
      shown++;
    }
    if (shown > 0) {
      line.textContent = `Poll time: ${poll} · your time: ${zone}`;
      line.hidden = false;
    }
  }
}

localTimes();
document.addEventListener('telrang:results-replaced', e => localTimes(e.target instanceof Element ? e.target : document));
