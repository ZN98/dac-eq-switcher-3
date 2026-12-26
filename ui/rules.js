/* Rules: when every condition holds, do these things. The app runs them; this is the list and the editor. */

import {
  actionMenu,
  addMenu,
  describe,
  group,
  menuName,
  number,
  numbered,
  optionControl,
  part,
  readValue,
  select,
  setting,
  startValue,
  valueControl,
} from './actions.js';
import { $, $$, askName, confirm, esc, fill, icon, menu, pointer, unused } from './dom.js';
import { call, send } from './host.js';
import { NO_EQ, S, outputKey } from './state.js';

const IS = ['is', 'is not'];
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const EVERY_DAY = 127;
const WORKDAYS = 31;

/* A condition reads as a sentence: its name, one of two verbs (op 0 or 1) and its value.
   kind says which control it gets; start is the value it begins with. */
const CONDITIONS = {
  out: { ...setting('outs'), start: () => S.v[outputKey()] },
  input: { ...setting('input'), start: () => S.v.input },
  gain: { ...setting('gain'), start: () => S.v.gain },
  run: { name: 'Program', kind: 'program', start: () => '' },
  front: { name: 'Program in front', kind: 'program', start: () => '' },
  full: { name: 'Full-screen program', kind: 'verb', verbs: ['is open', 'is not open'], start: () => 1 },
  time: { name: 'Time', menu: 'Time of day', kind: 'time', start: () => ['22:00', '07:00'] },
  day: { name: 'Day', kind: 'days', start: () => WORKDAYS },
  idle: { name: 'PC idle', menu: 'Idle', kind: 'minutes', verbs: ['for more than', 'for less than'], start: () => 10 },
  lock: { name: 'PC', menu: 'Locked', kind: 'verb', verbs: ['is locked', 'is not locked'], start: () => 1 },
};

const CONDITION_MENU = [
  [
    ['DAC', ['input', 'out', 'gain']],
    ['Programs', ['run', 'full']],
  ],
  [
    ['Time', ['time', 'day']],
    ['PC', ['idle', 'lock']],
  ],
];

/* ---- in words ---- */
const program = (file) => file.replace(/\.exe$/i, '');

function days(bits) {
  if (bits === WORKDAYS) return 'Mon to Fri';
  if (bits === EVERY_DAY) return 'any day';
  return DAYS.filter((_, i) => (bits >> i) & 1).join(' or ');
}

function describeCondition({ t, op, v }) {
  const { name, kind, options, verbs } = CONDITIONS[t];
  switch (kind) {
    case 'list':
      return `${name} ${IS[op]} ${options().find(([value]) => value === v)?.[1] ?? ''}`;
    case 'program':
      return `${program(v)} ${IS[op]} ${t === 'front' ? 'in front' : 'open'}`;
    case 'verb':
      return `${name} ${verbs[op]}`;
    case 'minutes':
      return `PC is idle ${verbs[op]} ${v} minutes`;
    case 'time':
      return `Time is between ${v[0]} and ${v[1]}`;
    default:
      return `Day is ${days(v)}`;
  }
}

/** Rules from version 2 have no name; they are called by what they wait for. */
export const ruleName = (rule) => rule.name || rule.when.map(describeCondition).join(' and ');

const names = () => S.rules.map(ruleName);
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
  const own = ruleName(S.rules[i]);
  const name = await askRuleName('Rename rule', own, 'Rename', own);
  if (name) change(S.rules.map((rule, k) => (k === i ? { ...rule, name } : rule)));
}

async function duplicate(i) {
  const name = await askRuleName('Duplicate rule', unused(ruleName(S.rules[i]), names()), 'Duplicate');
  if (name) change(S.rules.toSpliced(i + 1, 0, { ...S.rules[i], name }));
}

async function remove(i) {
  const sure = await confirm('Delete this rule?', '', 'Delete');
  if (sure) change(S.rules.toSpliced(i, 1));
  return sure;
}

const lowerFirst = (text) => text[0].toLowerCase() + text.slice(1);

function ruleHtml(rule, i) {
  const live = S.live.includes(i);
  const when = rule.when
    .map((c) => (CONDITIONS[c.t].kind === 'program' || c.t === 'lock' ? describeCondition(c) : lowerFirst(describeCondition(c))))
    .join(' and ');
  const does = rule.do.map((a) => `<span class="${S.lost[i].includes(a.t) ? 'lost' : ''}">${esc(describe(a))}</span>`).join('');
  return `<div class="rule${rule.on ? '' : ' no'}" data-i="${i}">
    <button class="open" aria-label="Edit rule: ${esc(ruleName(rule))}"></button>
    <button class="grip" aria-label="Move rule, position ${i + 1}">${icon('grip')}</button>
    <div class="who"><b>${esc(ruleName(rule))}</b>${rule.name ? `<span>When ${esc(when)}</span>` : ''}</div>
    <svg class="i arrow"><use href="#i-to"/></svg><div class="say">${does}</div>
    <b class="live">${live ? 'Active' : ''}</b><input type="checkbox" class="sw" aria-label="Rule on"${rule.on ? ' checked' : ''}></div>`;
}

export function render() {
  if (list.querySelector('.drag')) return;
  const focused = list.contains(document.activeElement) && document.activeElement;
  const at = focused && [focused.closest('.rule').dataset.i, focused.className];
  if (fill(list, S.rules.map(ruleHtml).join('')) && at) list.children[at[0]]?.getElementsByClassName(at[1])[0]?.focus();
  fill($('#default'), [NO_EQ, ...S.eqs].map((name) => `<option>${esc(name)}</option>`).join(''));
  $('#default').value = S.def;
  $('#defaultLive').textContent = S.heldEq ? '' : 'Active';
}

/** Moves a rule along with the mouse, and stores the new order when it is let go. */
function drag(rule) {
  rule.classList.add('drag');
  const over = (e) => {
    const other = [...list.children].find(
      (r) => r !== rule && e.clientY > r.getBoundingClientRect().top && e.clientY < r.getBoundingClientRect().bottom,
    );
    if (!other) return;
    const { top, height } = other.getBoundingClientRect();
    const down = rule.compareDocumentPosition(other) & Node.DOCUMENT_POSITION_FOLLOWING;
    if (down && e.clientY > top + height / 2) other.after(rule);
    if (!down && e.clientY < top + height / 2) other.before(rule);
  };
  const stop = () => {
    removeEventListener('pointermove', over);
    rule.classList.remove('drag');
    list.filled = null; // the page moved it itself
    change([...list.children].map((r) => S.rules[r.dataset.i]));
  };
  addEventListener('pointermove', over);
  addEventListener('pointerup', stop, { once: true });
}

export function setUp() {
  const which = (e) => +e.target.closest('.rule')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('.open')) edit(which(e));
    else if (e.target.closest('.sw')) change(S.rules.map((rule, k) => (k === which(e) ? { ...rule, on: e.target.checked } : rule)));
  };
  list.onpointerdown = (e) => {
    if (!e.target.closest('.grip') || e.button) return;
    e.preventDefault();
    drag(e.target.closest('.rule'));
  };
  list.onkeydown = (e) => {
    const to = which(e) + { ArrowUp: -1, ArrowDown: 1 }[e.key];
    if (!e.target.closest('.grip') || !S.rules[to]) return;
    e.preventDefault();
    move(which(e), to);
    list.children[to].querySelector('.grip').focus();
  };
  list.oncontextmenu = (e) => {
    e.preventDefault();
    const i = which(e);
    if (!S.rules[i]) return;
    menu(
      pointer(e),
      [
        { label: 'Edit', act: () => edit(i) },
        { label: 'Rename', act: () => rename(i) },
        { label: 'Duplicate', act: () => duplicate(i) },
        i > 0 && { label: 'Move up', act: () => move(i, i - 1) },
        i < S.rules.length - 1 && { label: 'Move down', act: () => move(i, i + 1) },
        { label: 'Delete', act: () => remove(i) },
      ].filter(Boolean),
    );
  };
  $('#default').onchange = (e) => send('eq.default', { name: e.target.value });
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
      const programs = CONDITIONS[a.t].kind === 'program' && CONDITIONS[b.t].kind === 'program';
      if (programs && a.v && a.v === b.v && !a.op && b.op && (b.t === 'run' || a.t === b.t)) w.add(i).add(k);
    }),
  );
  when.forEach((c, i) => {
    // an action that ends its own rule
    const k = does.findIndex((a) => (a.t === 'outs' ? 'out' : a.t) === c.t);
    if (k >= 0 && !!c.op === (does[k].v === c.v)) {
      w.add(i);
      d.add(k);
    }
  });
  const volume = does.findIndex((a) => a.t === 'vol');
  const limit = does.findIndex((a) => a.t === 'cap');
  if (volume >= 0 && limit >= 0 && does[volume].v > does[limit].v) d.add(volume).add(limit);
  return { w, d };
}

/** What keeps a rule from being saved. A space: something is still missing, which is plain to see. others: the other rules' names. */
function problem(rule, others) {
  if (others.some((name) => name.toLowerCase() === rule.name.trim().toLowerCase())) return 'That name is already used';
  if (!rule.name.trim()) return ' ';
  if (!rule.when.length || !rule.do.length) return ' ';
  if (rule.when.some((c) => c.v === '')) return 'Choose a program';
  if (rule.when.some((c) => c.t === 'day' && !c.v)) return 'Choose a day';
  const { w, d } = conflicts(rule);
  return w.size || d.size ? 'Rule conflict' : '';
}

function conditionControls({ t, op, v }) {
  const { name, kind, options, verbs = IS } = CONDITIONS[t];
  const verb = select('op', 'Match', numbered(verbs), op);
  switch (kind) {
    case 'list':
      return verb + optionControl(name, options(), v);
    case 'verb':
      return verb;
    case 'minutes':
      return `${verb}${number(name, v, { min: 1, max: 600, step: 1, unit: 'minutes' })}`;
    case 'program':
      return (
        select(
          'state',
          'State',
          numbered(['is open', 'is not open', 'is in front', 'is not in front'].slice(0, t === 'front' && op ? 4 : 3)),
          (t === 'front' ? 2 : 0) + op,
        ) +
        (v ? `<span class="program">${esc(program(v))}</span>` : '') +
        '<button type="button" class="btn" data-browse>Browse…</button>'
      );
    case 'time':
      return `between<input type="time" data-part="from" value="${v[0]}" aria-label="From">and<input type="time" data-part="to" value="${v[1]}" aria-label="To">`;
    default:
      return `is${group('Days', ['M', 'T', 'W', 'T', 'F', 'S', 'S'], (i) => (v >> i) & 1, 'days')}`;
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
  rule.name = ruleName(rule);
  const others = names().toSpliced(i, 1);
  const dialog = $('#ruleDialog');
  const save = (rules) => {
    change(rules);
    dialog.close();
  };

  function addAction(button) {
    const { usual, advanced } = actionMenu('rules');
    const used = rule.do.map((a) => a.t);
    const add = (t) => {
      const own = (type) => rule.do.find((a) => a.t === type)?.v;
      let v = startValue(t);
      if (t === 'vol') v = Math.min(v, own('cap') ?? 0);
      if (t === 'cap') v = Math.max(v, own('vol') ?? -99);
      rule.do.push({ t, v });
      refresh();
    };
    menu(button, addMenu(usual, used, menuName, add), undefined, addMenu(advanced, used, menuName, add));
  }

  function addCondition(button) {
    const used = rule.when.map((c) => c.t).filter((t) => t !== 'run'); // several programs are fine
    const nameOf = (t) => ({ out: 'Output', input: 'Input' })[t] ?? CONDITIONS[t].menu ?? CONDITIONS[t].name;
    const add = (t) => {
      rule.when.push({ t, op: 0, v: CONDITIONS[t].start() });
      refresh();
    };
    menu(button, addMenu(CONDITION_MENU, used, nameOf, add));
  }

  function refresh() {
    const scrolled = $$('section', dialog).map((section) => section.scrollTop);
    const wrong = conflicts(rule);
    dialog.innerHTML =
      `<div class="title"><input type="text" maxlength="40" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(rule.name)}"></div><div class="sides"><section data-list="when"><h2>When</h2>` +
      rule.when
        .map((c, k) => part(CONDITIONS[c.t].kind === 'program' ? 'Program' : CONDITIONS[c.t].name, conditionControls(c), wrong.w.has(k)))
        .join('<div class="and">and</div>') +
      '<button class="btn" data-add aria-haspopup="menu">Add condition</button></section><section data-list="do"><h2>Do this</h2>' +
      rule.do.map((a, k) => part(setting(a.t).name, valueControl(a), wrong.d.has(k))).join('') +
      '<button class="btn" data-add aria-haspopup="menu">Add action</button>' +
      `<label class="opt">Restore previous settings when the rule ends<input type="checkbox" class="sw" data-restore${rule.keep ? '' : ' checked'}></label></section></div>` +
      `<div class="foot row">${isNew ? '' : '<button class="btn" data-delete>Delete</button>'}<span class="push problem" role="status"></span>` +
      `<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>`;
    $$('section', dialog).forEach((section, k) => (section.scrollTop = scrolled[k] ?? 0));
    showProblem();
  }

  function showProblem() {
    const why = problem(rule, others);
    $('.problem', dialog).textContent = why;
    $('.main', dialog).disabled = !!why;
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
    if (button.matches('.main') && !isNew && !S.rules[i].name && rule.name === names()[i]) rule.name = ''; // still without one
    if (button.matches('.main')) return save(isNew ? [...S.rules, rule] : S.rules.with(i, rule));
    if (button.matches('[data-delete]')) return (await remove(i)) && dialog.close();
    if (button.matches('[data-add]'))
      return button.closest('[data-list]').dataset.list === 'when' ? addCondition(button) : addAction(button);
    const { side, at } = partOf(button);
    const chosen = rule[side][at];
    if (button.matches('.ic')) rule[side].splice(at, 1);
    else if (button.matches('[data-browse]')) chosen.v = (await call('program')) ?? chosen.v;
    else if (chosen.t === 'day') chosen.v ^= 1 << button.dataset.v;
    else choose(side, chosen, button.dataset.v);
    refresh();
  };

  /** Takes over what a control for one of a few choices says. */
  const choose = (side, chosen, raw) => {
    chosen.v = side === 'when' ? CONDITIONS[chosen.t].options()[raw][0] : readValue(chosen, raw);
  };

  dialog.onchange = ({ target }) => {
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
        if (value) chosen.v[target.dataset.part === 'from' ? 0 : 1] = value;
        break;
      default:
        if (chosen.t === 'idle') chosen.v = Math.max(1, Math.min(600, Math.round(+value || 0)));
        else choose(side, chosen, value);
    }
    refresh();
  };

  refresh();
  dialog.autofocus = !isNew; // rather than the name
  dialog.showModal();
  if (isNew) $('.title input', dialog).select();
}
