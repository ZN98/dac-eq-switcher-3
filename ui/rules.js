/* Rules: when every condition holds, do these things. The app runs them; this is the list and the editor. */

import { $, $$, askName, confirm, esc, fill, icon, iconButton, menu, pointer, unused } from './dom.js';
import { call, send } from './host.js';
import { LOUD, NO_EQ, S, filters, inputs, isDx1, outputKey, outputName, outputs, snap } from './state.js';

const IS = ['is', 'is not'];
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const EVERY_DAY = 127;
const WORKDAYS = 31;
const LEVELS = ['Low', 'High'];

/* A condition reads as a sentence: its name, one of two verbs (op 0 or 1) and its value.
   kind says which control it gets; start is the value it begins with. */
const CONDITIONS = {
  out: { name: 'Output', kind: 'output', start: () => S.v[outputKey()] },
  input: { name: 'Input', kind: 'one', options: inputs, start: () => S.v.input },
  gain: { name: 'Headphone gain', kind: 'one', options: () => LEVELS, start: () => S.v.gain },
  run: { name: 'Program running', kind: 'program', start: () => '' },
  front: { name: 'Program in front', kind: 'program', start: () => '' },
  full: { name: 'Full-screen program', kind: 'verb', verbs: ['is open', 'is not open'], start: () => 1 },
  time: { name: 'Time', kind: 'time', start: () => ['22:00', '07:00'] },
  day: { name: 'Day', kind: 'days', start: () => WORKDAYS },
  idle: { name: 'PC idle', kind: 'minutes', verbs: ['for more than', 'for less than'], start: () => 10 },
  lock: { name: 'PC', menuName: 'PC locked', kind: 'verb', verbs: ['is locked', 'is not locked'], start: () => 1 },
};

const quiet = (key) => () => Math.min(-30, S.v[key] ?? -30);
const ACTIONS = {
  eq: { name: 'EQ profile', kind: 'eq', start: () => (S.eq === NO_EQ && S.eqs[0]) || S.eq },
  outs: { name: 'Output', kind: 'output', start: () => S.v[outputKey()] },
  input: { name: 'Input', kind: 'one', options: inputs, start: () => S.v.input },
  vol: { name: 'Volume', kind: 'db', start: quiet('vol') },
  cap: { name: 'Volume limit', kind: 'db', start: () => -20 },
  optVol: { name: 'Optical volume', kind: 'db', start: quiet('optVol') },
  mute: { name: 'Mute', kind: 'switch', start: () => 1 },
  gain: { name: 'Headphone gain', kind: 'one', options: () => LEVELS, start: () => S.v.gain },
  filter: { name: 'PCM filter', kind: 'one', options: filters, start: () => S.v.filter },
  bright: { name: 'Brightness', kind: 'one', options: () => ['1', '2', '3'], start: () => S.v.bright },
  power: { name: 'DAC power', kind: 'switch', start: () => 1 },
  micMute: { name: 'Microphone mute', kind: 'switch', start: () => 1 },
};
const COMMON_CONDITIONS = { out: 'Output', input: 'Input', run: 'Program' };
const COMMON_ACTIONS = { eq: 'EQ profile', outs: 'Output', vol: 'Volume', gain: 'Headphone gain' };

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
    case 'output':
      return `${name} ${IS[op]} ${outputName(v)}`;
    case 'one':
      return `${name} ${IS[op]} ${options()[v]}`;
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

function describeAction({ t, v }) {
  const { name, kind, options } = ACTIONS[t];
  switch (kind) {
    case 'eq':
      return v === NO_EQ ? v : 'EQ: ' + v;
    case 'output':
      return `${name}: ${outputName(v)}`;
    case 'db':
      return `${name}: ${v} dB`;
    case 'switch':
      return name + (v ? ' on' : ' off');
    default:
      return `${name}: ${t === 'filter' ? 'F-' + (v + 1) : options()[v]}`;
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
  const does = rule.do.map((a) => `<span class="${S.lost[i].includes(a.t) ? 'lost' : ''}">${esc(describeAction(a))}</span>`).join('');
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

const select = (part, label, list, chosen) =>
  `<select data-part="${part}" aria-label="${label}">${list.map(([value, name]) => `<option value="${esc(value)}"${value === chosen ? ' selected' : ''}>${esc(name)}</option>`).join('')}</select>`;
const numbered = (list) => list.map((name, i) => [i, name]);
const group = (label, list, isOn, extra = '') =>
  `<div class="group ${extra}" role="group" aria-label="${label}">${list.map((name, i) => `<button type="button" data-v="${i}" aria-pressed="${isOn(i)}" class="${isOn(i) ? 'on' : ''}">${name}</button>`).join('')}</div>`;
const number = (label, v, min, max, step) =>
  `<input type="number" data-part="v" aria-label="${label}" min="${min}" max="${max}" step="${step}" value="${v}">`;

function conditionControls({ t, op, v }) {
  const { name, kind, options, verbs = IS } = CONDITIONS[t];
  const verb = select('op', 'Match', numbered(verbs), op);
  switch (kind) {
    case 'output':
      return verb + select('v', name, outputs(), v);
    case 'one':
      return verb + select('v', name, numbered(options()), v);
    case 'verb':
      return verb;
    case 'minutes':
      return `${verb}${number(name, v, 1, 600, 1)}minutes`;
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

function actionControls({ t, v }) {
  const { name, kind, options } = ACTIONS[t];
  switch (kind) {
    case 'eq':
      return select(
        'v',
        name,
        [...S.eqs, NO_EQ].map((eq) => [eq, eq]),
        v,
      );
    case 'output':
      return select('v', name, outputs(), v);
    case 'db':
      return `${number(name, v, -99, 0, 0.5)}dB`;
    case 'switch':
      return group(name, ['On', 'Off'], (i) => i !== v);
    default: {
      const list = options();
      return list.length < 4 && list.every((o) => o.length < 8) ? group(name, list, (i) => i === v) : select('v', name, numbered(list), v);
    }
  }
}

/** Menu entries: the usual ones, a line, all the others. What is already used isn't offered again. */
function choices(all, common, used, add) {
  const entry = (key) => ({ key, label: common[key] ?? all[key].menuName ?? all[key].name, act: () => add(key) });
  const free = Object.keys(all).filter((key) => key !== 'front' && !used.includes(key) && (isDx1() || key !== 'optVol'));
  const first = free.filter((key) => key in common).map(entry);
  const rest = free.filter((key) => !(key in common)).map(entry);
  return first.length && rest.length ? [...first, null, ...rest] : [...first, ...rest];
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

  const actionMenu = () =>
    choices(
      ACTIONS,
      COMMON_ACTIONS,
      rule.do.map((a) => a.t),
      (t) => {
        const own = (type) => rule.do.find((a) => a.t === type)?.v;
        let v = ACTIONS[t].start();
        if (t === 'vol') v = Math.min(v, own('cap') ?? 0);
        if (t === 'cap') v = Math.max(v, own('vol') ?? -99);
        rule.do.push({ t, v });
        refresh();
      },
    );
  const conditionMenu = () =>
    choices(
      CONDITIONS,
      COMMON_CONDITIONS,
      rule.when.map((c) => c.t).filter((t) => t !== 'run'),
      (t) => {
        rule.when.push({ t, op: 0, v: CONDITIONS[t].start() });
        refresh();
      },
    );

  function refresh() {
    const scrolled = $$('section', dialog).map((section) => section.scrollTop);
    const wrong = conflicts(rule);
    const line = (label, controls, bad) =>
      `<div class="part${bad ? ' bad' : ''}"><span>${label}</span><div>${controls}${iconButton('x', 'Remove')}</div></div>`;
    dialog.innerHTML =
      `<div class="title"><input type="text" maxlength="40" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(rule.name)}"></div><div class="sides"><section data-list="when"><h2>When</h2>` +
      rule.when
        .map((c, k) => line(CONDITIONS[c.t].kind === 'program' ? 'Program' : CONDITIONS[c.t].name, conditionControls(c), wrong.w.has(k)))
        .join('<div class="and">and</div>') +
      '<button class="btn" data-add aria-haspopup="menu">Add condition</button></section><section data-list="do"><h2>Do this</h2>' +
      rule.do.map((a, k) => line(ACTIONS[a.t].name, actionControls(a), wrong.d.has(k))).join('') +
      (actionMenu().length ? '<button class="btn" data-add aria-haspopup="menu">Add action</button>' : '') +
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
      return menu(button, button.closest('[data-list]').dataset.list === 'when' ? conditionMenu() : actionMenu());
    const { side, at } = partOf(button);
    const part = rule[side][at];
    if (button.matches('.ic')) rule[side].splice(at, 1);
    else if (button.matches('[data-browse]')) part.v = (await call('program')) ?? part.v;
    else if (part.t === 'day') part.v ^= 1 << button.dataset.v;
    else part.v = ACTIONS[part.t].kind === 'switch' ? 1 - button.dataset.v : +button.dataset.v;
    refresh();
  };

  dialog.onchange = async ({ target }) => {
    if (target.matches('.title input')) return void (rule.name = rule.name.trim());
    if (target.matches('[data-restore]')) return void (rule.keep = !target.checked);
    const { side, at } = partOf(target);
    const part = rule[side][at];
    const kind = (side === 'when' ? CONDITIONS : ACTIONS)[part.t].kind;
    const value = target.value;
    switch (target.dataset.part) {
      case 'op':
        part.op = +value;
        break;
      case 'state':
        part.t = value > 1 ? 'front' : 'run';
        part.op = value & 1;
        break;
      case 'from':
      case 'to':
        if (value) part.v[target.dataset.part === 'from' ? 0 : 1] = value;
        break;
      default:
        if (kind === 'eq') part.v = value;
        else if (kind === 'minutes') part.v = Math.max(1, Math.min(600, Math.round(+value || 0)));
        else if (kind === 'db') {
          part.v = snap(+value || 0);
          const ask = part.t !== 'cap' && part.v > LOUD;
          if (ask && !(await confirm(`Set ${ACTIONS[part.t].name.toLowerCase()} to ${part.v} dB?`, 'That may be loud.', 'Keep')))
            part.v = LOUD;
        } else part.v = +value;
    }
    refresh();
  };

  refresh();
  dialog.autofocus = !isNew; // rather than the name
  dialog.showModal();
  if (isNew) $('.title input', dialog).select();
}
