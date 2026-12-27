/* Rules: when every condition holds, do these things. The app runs them; this is the list and the editor. */

import {
  addButton,
  addMenu,
  complete,
  mayFix,
  menuName,
  number,
  optionControl,
  part,
  readValue,
  sayHtml,
  select,
  setting,
  splitNotify,
  startValue,
  unchosen,
  unusable,
  valueControl,
  valueName,
  withNotify,
} from './actions.js';
import {
  $,
  $$,
  askName,
  confirm,
  deleteButton,
  emptyHtml,
  esc,
  fill,
  icon,
  menu,
  note,
  openEditor,
  pointer,
  sortable,
  tellMissing,
  unused,
} from './dom.js';
import { readNumber, readTime } from './fields.js';
import { call, send } from './host.js';
import { S, isDx1, numbered, outputKey } from './state.js';

const IS = ['is', 'is not'];
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const EVERY_DAY = 127;
const WORKDAYS = 31;

/* The DX1 II's outputs can play together. "is": these and no others. */
const AMONG = [...IS, 'includes', 'does not include'];

/* A condition reads as a sentence: its name, a verb (op; odd ones say no) and its value.
   kind says which control it gets; start is the value it begins with. */
const CONDITIONS = {
  out: { ...setting('outs'), start: () => S.v[outputKey()] },
  input: { ...setting('input'), start: () => S.v.input },
  gain: { ...setting('gain'), start: () => S.v.gain },
  run: { name: 'Program', kind: 'program', start: () => '' },
  front: { name: 'Program in front', kind: 'program', start: () => '' },
  full: { name: 'Full-screen program', said: 'A full-screen program', kind: 'verb', verbs: ['is open', 'is not open'], start: () => 1 },
  time: { name: 'Time', kind: 'time', start: () => ['22:00', '07:00'] },
  day: { name: 'Day', kind: 'days', start: () => WORKDAYS },
  scene: { ...setting('scene'), name: 'Local scene' },
  idle: {
    name: 'PC not used or playing',
    kind: 'minutes',
    verbs: ['for more than', 'for less than'],
    start: () => 10,
  },
  lock: { name: 'PC', menu: 'PC locked', kind: 'verb', verbs: ['is locked', 'is not locked'], start: () => 1 },
};

/* Any other setting can be waited for too. A switch is on or off; a volume is compared; the rest is one of a list. */
const LEVEL = ['is more than', 'is less than'];
function condition(t) {
  if (CONDITIONS[t]) return CONDITIONS[t];
  const own = setting(t);
  if (t === 'power') return { ...own, kind: 'verb', verbs: ['is on', 'is in standby'], start: () => 1 };
  if (own.kind === 'switch') return { ...own, kind: 'verb', verbs: ['is on', 'is off'], start: () => 1 };
  if (own.kind === 'db' || own.kind === 'percent') return { ...own, kind: 'level', verbs: LEVEL, start: () => (t === 'micVol' ? 50 : -30) };
  return { ...own, kind: 'list', start: () => own.start?.() ?? S.v[t] ?? own.options()[0]?.[0] };
}

/** The name of a rule that the one at a place would go round in circles with, if there is one. */
const undoing = (rules, at) => rules[at].on && call('rules.check', { rules, at });
const conflictWith = (name) => `Rule conflict with ${name}: they would keep undoing each other`;

/** Whether a condition would hold if its setting were v. */
function holdsWith({ t, op, v: wanted }, v) {
  if (condition(t).kind === 'level') return op & 1 ? v < wanted : v > wanted;
  const same = op > 1 ? (v & wanted) === wanted : v === wanted;
  return same !== !!(op & 1);
}

/* ---- in words ---- */
const program = (file) => file.replace(/\.exe$/i, '');

function days(bits) {
  if (bits === WORKDAYS) return 'Mon to Fri';
  if (bits === EVERY_DAY) return 'any day';
  return DAYS.filter((_, i) => (bits >> i) & 1).join(' or ');
}

/** A time over midnight belongs to the day it starts on. */
const overnight = (when) => when.some(({ t, v }) => t === 'time' && v[0] > v[1]);

/** when: every condition of the rule. */
function describeCondition({ t, op, v }, when) {
  const { name, said, kind, options, verbs } = condition(t);
  switch (kind) {
    case 'list':
      return `${name} ${AMONG[op]} ${options().find(([value]) => value === v)?.[1] ?? ''}`;
    case 'program':
      return `${program(v)} ${IS[op]} ${t === 'front' ? 'in front' : 'open'}`;
    case 'verb':
      return `${said ?? name} ${verbs[op]}`;
    case 'level':
      return `${name} ${verbs[op]} ${valueName(t, v)}`;
    case 'minutes':
      return `${name} ${verbs[op]} ${v}min`;
    case 'time':
      return `Time is between ${v[0]} and ${v[1]}`;
    default:
      return `${overnight(when) ? 'Starts on' : 'Day is'} ${days(v)}`;
  }
}

const names = () => S.rules.map(({ name }) => name);
const askRuleName = (title, value, ok, own) => askName({ title, value, ok, own, taken: names(), max: 40 });

/* ---- the list ---- */
const list = $('#rules');
const change = (rules) => send('rules', { rules });

function move(from, to) {
  const rules = [...S.rules];
  rules.splice(to, 0, ...rules.splice(from, 1));
  change(rules);
}

async function rename(i) {
  const own = S.rules[i].name;
  const name = await askRuleName('Rename rule', own, 'Rename', own);
  if (name) change(S.rules.map((rule, k) => (k === i ? { ...rule, name } : rule)));
}

async function duplicate(i) {
  const name = await askRuleName('Duplicate rule', unused(S.rules[i].name, names()), 'Duplicate');
  if (name) change(S.rules.toSpliced(i + 1, 0, { ...S.rules[i], name }));
}

async function remove(i) {
  const sure = await confirm(`Delete the rule ${S.rules[i].name}?`, '', 'Delete');
  if (sure) change(S.rules.toSpliced(i, 1));
  return sure;
}

const lowerFirst = (text) => (/^[A-Z][a-z -]/.test(text) ? text[0].toLowerCase() + text.slice(1) : text);

/** The rule that sets something now: the highest one that is active. */
const decides = (t) => S.rules[S.live.find((i) => S.rules[i].do.some((a) => a.t === t) && !S.lost[i].includes(t))]?.name;

function ruleHtml(rule, i) {
  // a rule that only sets the EQ that isn't used does nothing
  const live = S.live.includes(i) && withNotify(rule).some(({ t }) => !unusable(t));
  const when = rule.when
    .map((c) =>
      condition(c.t).kind === 'program' || c.t === 'lock' ? describeCondition(c, rule.when) : lowerFirst(describeCondition(c, rule.when)),
    )
    .join(' and ');
  return `<div class="rule${rule.on ? '' : ' no'}" data-i="${i}">
    <button class="open" aria-label="Edit rule: ${esc(rule.name)}"></button>
    <button class="grip" aria-label="Move rule, position ${i + 1}"><span>${i + 1}</span>${icon('grip')}</button>
    <div class="who"><b>${esc(rule.name)}</b><span>When ${esc(when)}</span></div>
    <div class="say">${sayHtml(withNotify(rule), S.lost[i], decides)}</div>
    <b class="live">${live ? 'Active' : ''}</b><button class="ic more" aria-label="More for ${esc(rule.name)}" aria-haspopup="menu">${icon('more')}</button><input type="checkbox" class="sw" aria-label="Rule on"${rule.on ? ' checked' : ''}></div>`;
}

export function render() {
  if (list.querySelector('.drag')) return;
  const focused = list.contains(document.activeElement) && document.activeElement;
  const at = focused && [focused.closest('.rule').dataset.i, focused.className];
  if (
    fill(
      list,
      S.rules.map(ruleHtml).join('') ||
        emptyHtml(
          'No rules',
          'Create one to change the DAC, the EAPO profile or the Local PEQ profile automatically, for example when a program is open.',
          'New rule',
        ),
    ) &&
    at
  )
    list.children[at[0]]?.getElementsByClassName(at[1])[0]?.focus();
}

async function turn(at, box) {
  const rules = S.rules.with(at, { ...S.rules[at], on: box.checked });
  const other = await undoing(rules, at);
  if (!other) return change(rules);
  box.checked = false;
  note(conflictWith(other));
}

const more = (opener, i) =>
  menu(opener, [
    { label: 'Edit', act: () => edit(i) },
    { label: 'Rename', act: () => rename(i) },
    { label: 'Duplicate', act: () => duplicate(i) },
    { label: 'Move up', disabled: !i, act: () => move(i, i - 1) },
    { label: 'Move down', disabled: i === S.rules.length - 1, act: () => move(i, i + 1) },
    { label: 'Delete', act: () => remove(i) },
  ]);

export function setUp() {
  const which = (e) => +e.target.closest('.rule')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('[data-new]')) return edit(0);
    if (e.target.closest('.open, .lost')) edit(which(e));
    else if (e.target.closest('.more')) more(e.target.closest('.more'), which(e));
    else if (e.target.closest('.sw') && e.target.checked && incomplete(S.rules[which(e)])) {
      e.target.checked = false;
      edit(which(e));
    } else if (e.target.closest('.sw')) turn(which(e), e.target);
  };
  sortable(list, '.rule', (order) => change(order.map((k) => S.rules[k])));
  list.oncontextmenu = (e) => {
    e.preventDefault();
    if (S.rules[which(e)]) more(pointer(e), which(e));
  };
  $('#newRule').onclick = () => edit(S.rules.length);
}

/* ---- the editor ---- */

/** Conditions and actions that contradict each other, by position. */
function conflicts({ when, do: does }) {
  const w = new Set();
  const d = new Set();
  when.forEach((a, i) =>
    when.forEach((b, k) => {
      // a program that has to be open and closed, or in front and closed
      const programs = condition(a.t).kind === 'program' && condition(b.t).kind === 'program';
      if (programs && a.v && a.v === b.v && !a.op && b.op && (b.t === 'run' || a.t === b.t)) w.add(i).add(k);
    }),
  );
  when.forEach((c, i) => {
    // an action that ends its own rule
    const k = does.findIndex((a) => (a.t === 'outs' ? 'out' : a.t) === c.t);
    if (k < 0 || holdsWith(c, does[k].v)) return;
    w.add(i);
    d.add(k);
  });
  return { w, d };
}

/** What still has to be chosen. A profile that was deleted leaves an empty place. */
function incomplete({ when, do: does }) {
  if ([...when, ...does].some(({ t, v }) => t === 'eq' && !v)) return 'Choose an EAPO profile';
  if (unchosen(does)) return unchosen(does);
  if (when.some(({ v }) => v === '')) return 'Choose a program';
  if (when.some(({ t, v }) => t === 'day' && !v)) return 'Choose a day';
  return when.some(({ t, v }) => t === 'time' && v[0] === v[1]) ? 'Choose two different times' : '';
}

/** What a rule still needs before it can be saved. */
function missing(rule) {
  if (!rule.name.trim()) return 'Enter a name';
  if (!rule.when.length) return 'Add a condition';
  return rule.do.length ? incomplete(rule) : 'Add an action';
}

/** What is wrong with it. others: the other rules' names. */
function problem(rule, others) {
  if (others.some((name) => name.toLowerCase() === rule.name.trim().toLowerCase())) return 'Name already used';
  const { w, d } = conflicts(rule);
  if (d.size) return 'Rule conflict: this action would end its own rule';
  return w.size ? 'Rule conflict: these conditions cannot be true together' : '';
}

const dayHtml = (bits) => (name, i) => {
  const on = (bits >> i) & 1;
  return `<button data-v="${i}" aria-label="${name}" aria-pressed="${!!on}"${on ? ' class="on"' : ''}>${name[0]}</button>`;
};

function conditionControls({ t, op, v }, when) {
  const { name, kind, options, verbs = t === 'out' && isDx1() ? AMONG : IS } = condition(t);
  const verb = select('op', 'Match', numbered(verbs), op);
  switch (kind) {
    case 'list':
      return verb + optionControl(name, options(), v);
    case 'verb':
      return verb;
    case 'level':
      return verb + valueControl({ t, v });
    case 'minutes':
      return verb + number(name, v, { min: 1, max: 600, step: 1, unit: 'min' });
    case 'program':
      return (
        select(
          'state',
          'State',
          numbered(['is open', 'is not open', 'is in front', 'is not in front'].slice(0, t === 'front' && op ? 4 : 3)),
          (t === 'front' ? 2 : 0) + op,
        ) + '<button type="button" class="text" data-browse>Browse…</button>'
      );
    case 'time':
      return (
        '<span class="verb">is between</span><span class="times">' +
        `<input inputmode="decimal" data-time data-part="from" value="${v[0]}" aria-label="From">and<input inputmode="decimal" data-time data-part="to" value="${v[1]}" aria-label="To"></span>`
      );
    default:
      return `<span class="verb">${overnight(when) ? 'starts on' : 'is'}</span><div class="group days" role="group" aria-label="Days">${DAYS.map(dayHtml(v)).join('')}</div>`;
  }
}

function freeRuleName() {
  let n = 1;
  while (names().includes('Rule ' + n)) n++;
  return 'Rule ' + n;
}

/** Opens a rule, or a new one if there is none at that place. */
function edit(i) {
  const isNew = !S.rules[i];
  const rule = isNew ? { name: freeRuleName(), on: true, keep: false, when: [], do: [] } : structuredClone(S.rules[i]);
  rule.do = withNotify(rule);
  const others = names().toSpliced(i, 1);
  const dialog = $('#ruleDialog');
  const save = async (rules) => {
    const other = await undoing(rules, i);
    if (other) return tellMissing(dialog, conflictWith(other), true);
    change(rules);
    dialog.close();
  };

  function addAction(button) {
    addMenu(
      button,
      'rules',
      rule.do.map((a) => a.t),
      menuName,
      async (t) => {
        if (t === 'fixed' && !(await mayFix('rules'))) return;
        rule.do.push({ t, v: startValue(t) });
        refresh();
      },
    );
  }

  function addCondition(button) {
    const used = rule.when.map((c) => c.t).filter((t) => t !== 'run'); // several programs are fine
    const nameOf = (t) => ({ out: 'Output', input: 'Input' })[t] ?? condition(t).menu ?? condition(t).name;
    const add = (t) => {
      rule.when.push({ t, op: 0, v: condition(t).start() });
      refresh();
    };
    addMenu(button, 'conditions', used, nameOf, add, CONDITIONS);
  }

  /** A program is called by its name once it is chosen. */
  const partName = ({ t, v }) => (condition(t).kind === 'program' ? program(v) || 'Program' : condition(t).name);

  function refresh() {
    const scrolled = $$('section', dialog).map((section) => section.scrollTop);
    complete(rule.do);
    const wrong = conflicts(rule);
    dialog.innerHTML =
      `<div class="title"><input type="text" maxlength="40" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(rule.name)}">` +
      '<span class="problem" role="status"></span><button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>' +
      '<div class="sides"><section data-list="when"><h2>When</h2>' +
      rule.when.map((c, k) => part(partName(c), conditionControls(c, rule.when), { bad: wrong.w.has(k), and: k })).join('') +
      addButton('Add condition') +
      '</section><section data-list="do"><h2>Do this</h2>' +
      rule.do.map((a, k) => part(setting(a.t).name, valueControl(a, rule.do), { bad: wrong.d.has(k), needed: a.needed })).join('') +
      addButton('Add action') +
      `</section></div><div class="strip">${isNew ? '' : deleteButton}<label class="push">Restore previous settings when the rule ends` +
      `<input type="checkbox" class="sw" data-restore${rule.keep ? '' : ' checked'}></label></div>`;
    $$('section', dialog).forEach((section, k) => (section.scrollTop = scrolled[k] ?? 0));
    showProblem();
  }

  function showProblem() {
    const wrong = problem(rule, others);
    tellMissing(dialog, wrong || missing(rule), !!wrong);
  }

  dialog.oninput = ({ target }) => {
    if (!target.matches('.title input')) return;
    rule.name = target.value;
    showProblem();
  };

  /** The condition or action that something in the window belongs to. */
  const partOf = (element) => {
    const side = element.closest('[data-list]').dataset.list;
    return { side, at: $$('.part', element.closest('section')).indexOf(element.closest('.part')) };
  };

  dialog.onclick = async ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('[data-cancel]')) return dialog.close();
    if (button.matches('.main')) {
      const ready = { ...rule, ...splitNotify(rule.do) };
      return save(isNew ? [...S.rules, ready] : S.rules.with(i, ready));
    }
    if (button.matches('[data-delete]')) return (await remove(i)) && dialog.close();
    if (button.matches('[data-add]'))
      return button.closest('[data-list]').dataset.list === 'when' ? addCondition(button) : addAction(button);
    const { side, at } = partOf(button);
    const chosen = rule[side][at];
    if (button.matches('.ic')) rule[side].splice(at, 1);
    else if (button.matches('[data-browse]')) chosen.v = (await call('program')) ?? chosen.v;
    else chosen.v ^= 1 << button.dataset.v; // a day
    refresh();
  };

  dialog.onchange = async ({ target }) => {
    if (target.matches('.title input')) return void (rule.name = rule.name.trim());
    if (target.matches('[data-restore]')) return void (rule.keep = !target.checked);
    const { side, at } = partOf(target);
    const chosen = rule[side][at];
    const value = target.value;
    switch (target.dataset.part) {
      case 'op':
        chosen.op = +value;
        break;
      case 'state':
        chosen.t = value > 1 ? 'front' : 'run';
        chosen.op = value & 1;
        break;
      case 'from':
      case 'to':
        chosen.v[target.dataset.part === 'from' ? 0 : 1] = readTime(value) ?? chosen.v[target.dataset.part === 'from' ? 0 : 1];
        break;
      default:
        if (chosen.t === 'idle') chosen.v = Math.max(1, Math.min(600, Math.round(readNumber(value) || chosen.v)));
        else if (side === 'when' && CONDITIONS[chosen.t]) chosen.v = CONDITIONS[chosen.t].options()[value][0];
        else {
          const v = readValue(chosen, value);
          if (side === 'when' || chosen.t !== 'fixed' || !v || (await mayFix('rules'))) chosen.v = v;
        }
    }
    refresh();
  };

  refresh();
  openEditor(dialog);
  if (isNew) $('.title input', dialog).select();
}
