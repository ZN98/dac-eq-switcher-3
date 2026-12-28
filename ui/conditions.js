/* What a rule waits for: each kind of condition, in words and in the editor. A condition is { t: what, op: verb, v: value }. */

import { number, optionControl, readValue, select, setting, valueControl, valueName } from './actions.js';
import { readNumber, readTime } from './fields.js';
import { S, isDx1, numbered, outputKey } from './state.js';

const IS = ['is', 'is not'];
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
const EVERY_DAY = 127;
const WORKDAYS = 31;

/* The DX1 II's outputs can play together. "is": these and no others. */
const AMONG = [...IS, 'includes', 'does not include'];

/* A condition reads as a sentence: its name, a verb (op; odd ones say no) and its value.
   kind says which control it gets; start is the value it begins with. of: the setting it waits for, which has the rest. */
export const CONDITIONS = {
  out: { of: 'outs', start: () => S.v[outputKey()] },
  input: { of: 'input', start: () => S.v.input },
  gain: { of: 'gain', start: () => S.v.gain },
  run: { name: 'Program', kind: 'program', start: () => '' },
  front: { name: 'Program in front', kind: 'program', start: () => '' },
  full: { name: 'Full-screen program', said: 'A full-screen program', kind: 'verb', verbs: ['is open', 'is not open'], start: () => 1 },
  time: { name: 'Time', kind: 'time', start: () => ['22:00', '07:00'] },
  day: { name: 'Day', kind: 'days', start: () => WORKDAYS },
  scene: { of: 'scene', name: 'Local scene', start: () => 1 },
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
export function condition(t) {
  const special = CONDITIONS[t];
  if (special) return special.of ? { ...setting(special.of), ...special } : special;
  const own = setting(t);
  if (t === 'power') return { ...own, kind: 'verb', verbs: ['is on', 'is in standby'], start: () => 1 };
  if (own.kind === 'switch') return { ...own, kind: 'verb', verbs: ['is on', 'is off'], start: () => 1 };
  if (own.kind === 'db' || own.kind === 'percent') return { ...own, kind: 'level', verbs: LEVEL, start: () => (t === 'micVol' ? 50 : -30) };
  return { ...own, kind: 'list', start: () => own.start?.() ?? S.v[t] ?? own.options()[0]?.[0] };
}

/** Whether a condition would hold if its setting were v. */
export function holdsWith({ t, op, v: wanted }, v) {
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
export function describeCondition({ t, op, v }, when) {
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

/** Its name in the menu for adding one, and in the editor. A program is called by its own name once it is chosen. */
export const conditionName = (t) => ({ out: 'Output', input: 'Input' })[t] ?? condition(t).menu ?? condition(t).name;
export const titleOf = ({ t, v }) => (condition(t).kind === 'program' ? program(v) || 'Program' : condition(t).name);

/* ---- in the editor ---- */
const dayHtml = (bits) => (name, i) => {
  const on = (bits >> i) & 1;
  return `<button data-v="${i}" aria-label="${name}" aria-pressed="${!!on}"${on ? ' class="on"' : ''}>${name[0]}</button>`;
};

/** What it is made of in the editor. when: every condition of the rule. */
export function conditionControls({ t, op, v }, when) {
  const { name, kind, options, verbs = t === 'out' && isDx1() ? AMONG : IS } = condition(t);
  const verb = select('op', 'Match', numbered(verbs), op);
  switch (kind) {
    case 'list':
      return verb + optionControl(t, name, options(), v);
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

/** Changes a condition to what was chosen. part: which of its controls; value: what that says. */
export function readCondition(c, part, value) {
  switch (part) {
    case 'op':
      c.op = +value;
      break;
    case 'state':
      c.t = value > 1 ? 'front' : 'run';
      c.op = value & 1;
      break;
    case 'from':
      c.v[0] = readTime(value) ?? c.v[0];
      break;
    case 'to':
      c.v[1] = readTime(value) ?? c.v[1];
      break;
    default:
      if (c.t === 'idle') c.v = Math.max(1, Math.min(600, Math.round(readNumber(value) || c.v)));
      else c.v = CONDITIONS[c.t] ? condition(c.t).options()[value][0] : readValue(c, value);
  }
}

/** Turns a day on or off. */
export const turnDay = (c, day) => (c.v ^= 1 << day);
