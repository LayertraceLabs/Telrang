// "Only if" rules on one page (DESIGN.md §35.3), live: a question or group whose rule looks at a question on the same page
// carries the rule in data-show-if; this module shows or hides it as the voter answers. The server decides everything
// else and judges the posted answers again; without JS every item shows with its rule as a line (data-show-line).
//
// The evaluator mirrors Core's (Conditions.Visible): questions are walked in page order; a rule holds when any case holds,
// a case when all its tests hold. A test on a question that is hidden (or not on the page and not shown, per the server's
// facts in data-show-facts) is false, with or without "not"; otherwise the source's answer is matched and "not" inverts:
// choice = any ticked option picked ("_other" = Other), ranked = the first choice is a ticked option, number = within the
// bounds (exact decimal comparison), no options and no bounds = answered. A hidden item is disabled too, so its fields
// neither block the browser's own checks (required) nor are posted.
//
// The rule and the facts are data (JSON in attributes), never code.

const OTHER = '_other';

// White space as the server counts it (.NET char.IsWhiteSpace: string.Trim, IsNullOrWhiteSpace). Not JS's \s, which also
// takes U+FEFF: text of only U+FEFF is an answer to the server, so it must be one here too.
const WS = '\\t\\n\\v\\f\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000';
const TRIM = new RegExp(`^[${WS}]+|[${WS}]+$`, 'g');
const netTrim = text => (text ?? '').replace(TRIM, '');

// A whole number as .NET int.TryParse(NumberStyles.None) reads it (ranked positions, points): ASCII digits, at most int.MaxValue.
const INT_MAX = 2147483647;
const wholeNumber = text => /^[0-9]+$/.test(text) && Number(text) <= INT_MAX ? Number(text) : null;

// The largest decimal (decimal.MaxValue): a longer number does not parse on the server and is no answer.
const DECIMAL_MAX = '79228162514264337593543950335';

/** Answered as Core's Answer.From counts it, per type, from the fields of one question. */
function readAnswer(fieldset) {
  const type = fieldset.dataset.qType;
  const prefix = fieldset.dataset.qPrefix ?? '';
  const values = [];
  for (const el of fieldset.querySelectorAll('input[name], select[name], textarea[name]')) {
    if (el.matches(':disabled') || !el.name.startsWith(prefix)) continue;
    if ((el.type === 'checkbox' || el.type === 'radio') && !el.checked) continue;
    if (el.tagName === 'SELECT') {
      for (const o of el.selectedOptions) values.push([el.name.slice(prefix.length), o.value]);
    } else {
      values.push([el.name.slice(prefix.length), el.value]);
    }
  }
  const all = name => values.filter(([n]) => n === name).map(([, v]) => v);
  // Trimmed and cut as BallotForm reads them (12 characters for a position or points, 64 for a number).
  const options = () => values.filter(([n]) => n.startsWith('o.')).map(([n, v]) => [n.slice(2), netTrim(v).slice(0, 12)]);
  switch (type) {
    case 'choice': {
      const picked = all('c').filter(v => v !== '' && v !== OTHER);
      const other = all('c').includes(OTHER);
      return { a: picked.length > 0 || other, p: picked, o: other };
    }
    case 'ranked': {
      // Positions as BallotForm.ToRanked reads them: whole numbers from 1, no ties, not also banned; anything else is no ballot.
      const banned = new Set(values.filter(([n]) => n.startsWith('b.')).map(([n]) => n.slice(2)));
      const ranked = [];
      for (const [key, raw] of options()) {
        if (raw === '') continue;
        const position = wholeNumber(raw);
        if (position === null || position < 1) return { a: false, p: [] };
        ranked.push([position, key]);
      }
      if (new Set(ranked.map(([p]) => p)).size !== ranked.length || ranked.some(([, k]) => banned.has(k))) return { a: false, p: [] };
      ranked.sort((x, y) => x[0] - y[0]);
      return { a: ranked.length > 0, p: ranked.map(([, k]) => k) };
    }
    case 'points': {
      // BallotForm.ToPoints: one field that is no whole number makes no ballot at all.
      const given = options().filter(([, v]) => v !== '');
      if (given.some(([, v]) => wholeNumber(v) === null)) return { a: false };
      return { a: given.some(([, v]) => wholeNumber(v) > 0) };
    }
    case 'dates':
      return { a: options().some(([, v]) => v === 'yes' || v === 'maybe') };
    case 'text':
      return { a: all('text').some(v => netTrim(v) !== '') };
    case 'number': {
      const raw = netTrim(netTrim(all('number')[0] ?? '').slice(0, 64));
      const n = parseDecimal(raw);
      return n === null ? { a: false } : { a: true, n: raw };
    }
    default:
      return { a: false };
  }
}

/** An invariant decimal (sign, digits, one point) as {neg, int, frac}, or null. */
function parseDecimal(text) {
  const m = /^([+-]?)([0-9]*)(?:\.([0-9]*))?$/.exec(text ?? '');
  if (!m || text.length > 64 || (m[2] === '' && (m[3] ?? '') === '')) return null;
  const int = m[2].replace(/^0+/, '');
  const frac = (m[3] ?? '').replace(/0+$/, '');
  // Beyond decimal.MaxValue decimal.TryParse fails: no number (digits past 28 decimals are not rounded here; DESIGN §35.3).
  if (int.length > DECIMAL_MAX.length || (int.length === DECIMAL_MAX.length && (int > DECIMAL_MAX || (int === DECIMAL_MAX && frac !== '')))) return null;
  return { neg: m[1] === '-' && (int !== '' || frac !== ''), int, frac };
}

/** Compares two decimals exactly: -1, 0 or 1. */
function compare(a, b) {
  if (a.neg !== b.neg) return a.neg ? -1 : 1;
  const sign = a.neg ? -1 : 1;
  if (a.int.length !== b.int.length) return (a.int.length < b.int.length ? -1 : 1) * sign;
  if (a.int !== b.int) return (a.int < b.int ? -1 : 1) * sign;
  const len = Math.max(a.frac.length, b.frac.length);
  const fa = a.frac.padEnd(len, '0');
  const fb = b.frac.padEnd(len, '0');
  if (fa === fb) return 0;
  return (fa < fb ? -1 : 1) * sign;
}

/** Whether the answer of a shown question meets the test, before "not" (Core's Conditions.Matches). */
function matches(type, test, answer) {
  const options = test.o ?? [];
  const answered = !!answer?.a;
  switch (type) {
    case 'choice':
      if (options.length === 0) return answered;
      return answered && ((answer.p ?? []).some(k => options.includes(k)) || (!!answer.o && options.includes(OTHER)));
    case 'ranked':
      if (options.length === 0) return answered;
      return answered && (answer.p ?? []).length > 0 && options.includes(answer.p[0]);
    case 'number': {
      if (test.lo == null && test.hi == null) return answered;
      const n = answered ? parseDecimal(answer.n) : null;
      if (n === null) return false;
      const lo = test.lo == null ? null : parseDecimal(test.lo);
      const hi = test.hi == null ? null : parseDecimal(test.hi);
      return (lo === null || compare(n, lo) >= 0) && (hi === null || compare(n, hi) <= 0);
    }
    default:
      return answered;
  }
}

function parse(json, fallback) {
  try {
    return json ? JSON.parse(json) : fallback;
  } catch {
    return fallback;
  }
}

function setShown(el, shown) {
  if (shown && !el.dataset.showHidden) return;
  if (shown) delete el.dataset.showHidden;
  else el.dataset.showHidden = '1';
  el.hidden = !shown;
  el.disabled = !shown;
}

/**
 * The line is for a browser without JS: an item judged here (its line marked "live" by the server) appears and disappears
 * instead. A line marked "fixed" (the preview: a rule on an earlier page) stays, also inside a live group.
 */
function syncLines(root) {
  for (const line of root.querySelectorAll('[data-show-line]')) line.hidden = line.dataset.showLine === 'live';
}

/** Walks the page's questions in order and shows or hides every item with a rule. */
function evaluate(root) {
  const facts = parse(root.dataset.showFacts, {});
  const questions = [...root.querySelectorAll('fieldset[data-q]')];
  const byKey = new Map(questions.map(q => [q.dataset.q, q]));
  const shown = new Map(); // question key -> shown, for the questions walked so far
  const groups = new Map(); // group element -> shown
  const rules = new Map(); // element -> parsed rule

  const ruleOf = el => {
    if (!rules.has(el)) rules.set(el, parse(el.dataset.showIf, null));
    return rules.get(el);
  };
  const test = t => {
    const field = byKey.get(t.q);
    let type, answer;
    if (field) {
      if (!shown.get(t.q)) return false; // hidden, or not walked yet
      type = field.dataset.qType;
      answer = readAnswer(field);
    } else {
      const fact = facts?.[t.q];
      if (!fact?.s) return false;
      type = fact.t;
      answer = fact;
    }
    return matches(type, t, answer) !== !!t.not;
  };
  const holds = rule => !Array.isArray(rule) || rule.length === 0 || rule.some(c => Array.isArray(c) && c.every(test));

  for (const q of questions) {
    const group = q.parentElement?.closest('fieldset[data-group]');
    let groupShown = true;
    if (group && root.contains(group)) {
      if (!groups.has(group)) groups.set(group, !group.hasAttribute('data-show-if') || holds(ruleOf(group)));
      groupShown = groups.get(group);
    }
    const own = !q.hasAttribute('data-show-if') || holds(ruleOf(q));
    shown.set(q.dataset.q, groupShown && own);
    setShown(q, own);
  }
  for (const group of root.querySelectorAll('fieldset[data-group]')) setShown(group, groups.get(group) ?? true);
}

export function init(root) {
  if (root.dataset.showReady) return;
  root.dataset.showReady = '1';
  syncLines(root);
  let pending = false;
  const later = () => {
    if (pending) return;
    pending = true;
    // After the other modules (ranking, points, dates) have written their fields for the same event.
    setTimeout(() => {
      pending = false;
      evaluate(root);
    }, 0);
  };
  for (const type of ['input', 'change', 'click', 'keyup', 'pointerup', 'drop']) root.addEventListener(type, later);
  evaluate(root);
}

/** The editor's preview (DESIGN.md §35.3): the same evaluator on a re-rendered page, the root around the marker. */
export function refreshFrom(marker) {
  refresh(marker?.closest?.('[data-show-root]'));
}

/** Judges the rules again after a re-render; init is idempotent. */
export function refresh(root) {
  if (!root) return;
  init(root);
  syncLines(root);
  evaluate(root);
}
