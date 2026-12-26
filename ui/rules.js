/* Rules: when every condition holds, do these things. The app runs them; this is the list and the editor. */

import {
  addButton,
  addMenu,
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
  unusable,
  valueControl,
  valueName,
  withNotify,
} from './actions.js';
import { $, $$, askName, confirm, deleteButton, emptyHtml, esc, fill, icon, menu, pointer, sortable, unused } from './dom.js';
import { call, send } from './host.js';
import { NO_EQ, S, isDx1, numbered, outputKey } from './state.js';

const IS = ['is', 'is not'];
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const EVERY_DAY = 127;
const WORKDAYS = 31;

/* The DX1 II's outputs can play together. "is": these and no others. */
const AMONG = [...IS, 'includes', "doesn't include"];

/* A condition reads as a sentence: its name, a verb (op; odd ones say no) and its value.
   kind says which control it gets; start is the value it begins with. */
const CONDITIONS = {
  out: { ...setting('outs'), start: () => S.v[outputKey()] },
  input: { ...setting('input'), start: () => S.v.input },
  gain: { ...setting('gain'), start: () => S.v.gain },
  run: { name: 'Program', kind: 'program', start: () => '' },
  front: { name: 'Program in front', kind: 'program', start: () => '' },
  full: { name: 'Full-screen program', said: 'A full-screen program', kind: 'verb', verbs: ['is open', 'is not open'], start: () => 1 },
  time: { name: 'Time', menu: 'Time of day', kind: 'time', start: () => ['22:00', '07:00'] },
  day: { name: 'Day', kind: 'days', start: () => WORKDAYS },
  idle: { name: 'PC idle', menu: 'Idle', kind: 'minutes', verbs: ['for more than', 'for less than'], start: () => 10 },
  lock: { name: 'PC', menu: 'Locked', kind: 'verb', verbs: ['is locked', 'is not locked'], start: () => 1 },
};

/* Any other setting can be waited for too. A switch is on or off; a volume is compared; the rest is one of a list. */
const ABOVE = ['is above', 'is at most'];
function condition(t) {
  if (CONDITIONS[t]) return CONDITIONS[t];
  const own = setting(t);
  if (own.kind === 'switch') return { ...own, kind: 'verb', verbs: ['is on', 'is off'], start: () => 1 };
  if (own.kind === 'db' || own.kind === 'percent') return { ...own, kind: 'level', verbs: ABOVE, start: () => (t === 'micVol' ? 50 : -30) };
  return { ...own, kind: 'list', start: () => own.start?.() ?? S.v[t] ?? own.options()[0]?.[0] };
}

/** Whether a condition would hold if its setting were v. */
function holdsWith({ t, op, v: wanted }, v) {
  const same = condition(t).kind === 'level' ? v > wanted : op > 1 ? (v & wanted) === wanted : v === wanted;
  return same !== !!(op & 1);
}

/* ---- in words ---- */
const program = (file) => file.replace(/\.exe$/i, '');

function days(bits) {
  if (bits === WORKDAYS) return 'Mon to Fri';
  if (bits === EVERY_DAY) return 'any day';
  return DAYS.filter((_, i) => (bits >> i) & 1).join(' or ');
}

function describeCondition({ t, op, v }) {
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
      return `PC is idle ${verbs[op]} ${v} minutes`;
    case 'time':
      return `Time is between ${v[0]} and ${v[1]}`;
    default:
      return `Day is ${days(v)}`;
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
  const sure = await confirm('Delete this rule?', '', 'Delete');
  if (sure) change(S.rules.toSpliced(i, 1));
  return sure;
}

const lowerFirst = (text) => (/^[A-Z][a-z -]/.test(text) ? text[0].toLowerCase() + text.slice(1) : text);

function ruleHtml(rule, i) {
  // a rule that only sets the EQ that isn't used does nothing
  const live = S.live.includes(i) && withNotify(rule).some(({ t }) => t !== unusable());
  const when = rule.when
    .map((c) => (condition(c.t).kind === 'program' || c.t === 'lock' ? describeCondition(c) : lowerFirst(describeCondition(c))))
    .join(' and ');
  return `<div class="rule${rule.on ? '' : ' no'}" data-i="${i}">
    <button class="open" aria-label="Edit rule: ${esc(rule.name)}"></button>
    <button class="grip" aria-label="Move rule, position ${i + 1}"><span>${i + 1}</span>${icon('grip')}</button>
    <div class="who"><b>${esc(rule.name)}</b><span>When ${esc(when)}</span></div>
    <div class="say">${sayHtml(withNotify(rule), S.lost[i])}</div>
    <b class="live">${live ? 'Active' : ''}</b><input type="checkbox" class="sw" aria-label="Rule on"${rule.on ? ' checked' : ''}></div>`;
}

export function render() {
  if (list.querySelector('.drag')) return;
  const focused = list.contains(document.activeElement) && document.activeElement;
  const at = focused && [focused.closest('.rule').dataset.i, focused.className];
  if (
    fill(
      list,
      S.rules.map(ruleHtml).join('') ||
        emptyHtml('No rules', 'Create one to change the DAC or the EQ by itself, for example when a program is open.', 'New rule'),
    ) &&
    at
  )
    list.children[at[0]]?.getElementsByClassName(at[1])[0]?.focus();
  fill($('#default'), [NO_EQ, ...S.eqs].map((name) => `<option>${esc(name)}</option>`).join(''));
  $('#default').value = S.def;
  $('#default').disabled = S.localPeq;
  $('#defaultLive').textContent = S.heldEq || S.localPeq ? '' : 'Active';
}

export function setUp() {
  const which = (e) => +e.target.closest('.rule')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('[data-new]')) return edit(0);
    if (e.target.closest('.open')) edit(which(e));
    else if (e.target.closest('.sw') && e.target.checked && incomplete(S.rules[which(e)])) {
      e.target.checked = false;
      edit(which(e));
    } else if (e.target.closest('.sw')) change(S.rules.map((rule, k) => (k === which(e) ? { ...rule, on: e.target.checked } : rule)));
  };
  sortable(list, '.rule', (order) => change(order.map((k) => S.rules[k])));
  list.oncontextmenu = (e) => {
    e.preventDefault();
    const i = which(e);
    if (!S.rules[i]) return;
    menu(pointer(e), [
      { label: 'Edit', act: () => edit(i) },
      { label: 'Rename', act: () => rename(i) },
      { label: 'Duplicate', act: () => duplicate(i) },
      { label: 'Move up', disabled: !i, act: () => move(i, i - 1) },
      { label: 'Move down', disabled: i === S.rules.length - 1, act: () => move(i, i + 1) },
      { label: 'Delete', act: () => remove(i) },
    ]);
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
  if ([...when, ...does].some(({ t, v }) => t === 'eq' && !v)) return 'Choose a profile';
  if (when.some(({ v }) => v === '')) return 'Choose a program';
  if (when.some(({ t, v }) => t === 'day' && !v)) return 'Choose a day';
  return when.some(({ t, v }) => t === 'time' && v[0] === v[1]) ? 'Choose two different times' : '';
}

/** What keeps a rule from being saved. A space: something is still missing, which is plain to see. others: the other rules' names. */
function problem(rule, others) {
  if (others.some((name) => name.toLowerCase() === rule.name.trim().toLowerCase())) return 'That name is already used';
  if (!rule.name.trim()) return ' ';
  if (!rule.when.length || !rule.do.length) return ' ';
  const why = incomplete(rule);
  if (why) return why;
  const { w, d } = conflicts(rule);
  return w.size || d.size ? 'Rule conflict' : '';
}

const dayHtml = (bits) => (name, i) => {
  const on = (bits >> i) & 1;
  return `<button data-v="${i}" aria-label="${name}" aria-pressed="${!!on}"${on ? ' class="on"' : ''}>${name[0]}</button>`;
};

function conditionControls({ t, op, v }) {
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
        `<input type="time" data-part="from" value="${v[0]}" aria-label="From">and<input type="time" data-part="to" value="${v[1]}" aria-label="To"></span>`
      );
    default:
      return `<span class="verb">is</span><div class="group days" role="group" aria-label="Days">${DAYS.map(dayHtml(v)).join('')}</div>`;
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
  const save = (rules) => {
    change(rules);
    dialog.close();
  };

  function addAction(button) {
    addMenu(
      button,
      'rules',
      rule.do.map((a) => a.t),
      menuName,
      (t) => {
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
    const wrong = conflicts(rule);
    dialog.innerHTML =
      `<div class="title"><input type="text" maxlength="40" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(rule.name)}">` +
      '<span class="problem" role="status"></span><button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>' +
      '<div class="sides"><section data-list="when"><h2>When</h2>' +
      rule.when.map((c, k) => part(partName(c), conditionControls(c), wrong.w.has(k), k)).join('') +
      addButton('Add condition') +
      '</section><section data-list="do"><h2>Do this</h2>' +
      rule.do.map((a, k) => part(setting(a.t).name, valueControl(a), wrong.d.has(k))).join('') +
      addButton('Add action') +
      `</section></div><div class="strip">${isNew ? '' : deleteButton}<label class="push">Restore previous settings when the rule ends` +
      `<input type="checkbox" class="sw" data-restore${rule.keep ? '' : ' checked'}></label></div>`;
    $$('section', dialog).forEach((section, k) => (section.scrollTop = scrolled[k] ?? 0));
    showProblem();
  }

  function showProblem() {
    const why = problem(rule, others);
    $('.problem', dialog).textContent = why.trim();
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
        else if (side === 'when' && CONDITIONS[chosen.t]) chosen.v = CONDITIONS[chosen.t].options()[value][0];
        else chosen.v = readValue(chosen, value);
    }
    refresh();
  };

  refresh();
  dialog.autofocus = !isNew; // rather than the name
  dialog.showModal();
  if (isNew) $('.title input', dialog).select();
}
