/* What rules and hotkeys can do. Each setting is listed once: its name, its kind and its choices. The kind decides
   how it is chosen and put in words. An action is { t: setting, v: value }; a hotkey's also has how, and among which values. */

import { $$, confirm, esc, icon, iconButton, menu } from './dom.js';
import { minus, readNumber } from './fields.js';
import {
  DX1_OPTIONS,
  FIXED,
  FIXED_WITHIN,
  KNOB_ACTIONS,
  MOST_BALANCE,
  NO_EQ,
  PHONES,
  S,
  balanceName,
  eqName,
  filters,
  idleKnob,
  inputs,
  isDx1,
  kiloHertz,
  numbered,
  outputKey,
  outputs,
  peqs,
} from './state.js';
import { snap } from './volume.js';

const quiet = (key) => () => Math.min(-30, S.v[key] ?? -30);

/* kind: switch (1 or 0), list (one of options, as [value, name]), balance (the same, from left to right), db, percent, or none, which only is there or isn't.
   start: the value it begins with, if it isn't how the DAC is set.
   options can be given a value to keep, even if it isn't there now.
   menu: its name under its heading in the menu, where that says enough. */
const RATES = [44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000];
const ratesOf = ({ formats }) => (formats.length ? [...new Set(formats.map(([rate]) => rate))] : RATES);
/** With one that isn't there now, such as a screen that is off, as long as it is what was chosen. */
const and = (all, kept) => (kept == null || all.includes(kept) ? all : [...all, kept]);
const SHARED = {
  eq: {
    name: 'EAPO profile',
    kind: 'list',
    options: () => [...S.eqs, NO_EQ].map((name) => [name, eqName(name)]),
    start: () => (S.eq === NO_EQ && S.eqs[0]) || S.eq,
  },
  eqOn: {
    get name() {
      return S.localPeq ? 'Local PEQ' : 'EAPO EQ';
    },
    kind: 'switch',
  },
  scene: {
    name: 'Recall local scene',
    kind: 'list',
    options: () => Array.from({ length: S.dac.scenes }, (_, i) => [i + 1, 'C' + (i + 1)]),
    start: () => 1,
  },
  snapshot: {
    name: 'Recall snapshot',
    kind: 'list',
    options: () => S.snapshots.map((name) => [name, name]),
    start: () => S.snapshot ?? S.snapshots[0],
  },
  outs: { name: 'Output', kind: 'list', options: () => outputs(), start: () => S.v[outputKey()] },
  input: { name: 'Input', kind: 'list', options: () => numbered(inputs()) },
  gain: { name: 'Headphone gain', kind: 'list', options: () => numbered(['Low', 'High']) },
  filter: { name: 'PCM filter', kind: 'list', options: () => numbered(filters()) },
  bright: { name: 'Screen brightness', kind: 'list', options: () => numbered(['1', '2', '3']) },
  vol: { name: 'Line out / headphones volume', kind: 'db', start: quiet('vol') },
  mute: { name: 'DAC mute', kind: 'switch' },
  micMute: { name: 'Microphone mute', kind: 'switch' },
  micVol: { name: 'Microphone volume', kind: 'percent', start: () => S.micVol ?? 50 },
  power: { name: 'DAC power', kind: 'switch' },
  remote: { name: 'Remote control', kind: 'switch' },
  notify: { name: 'Notification (forced)', kind: 'none' },
  rate: {
    name: 'Sample rate',
    kind: 'list',
    options: (kept) => and(ratesOf(S), kept).map((hz) => [hz, kiloHertz(hz)]),
    start: () => S.rate,
  },
};

const dx1List = (name, key) => ({ name, kind: 'list', options: () => numbered(DX1_OPTIONS[key]) });
const balances = Array.from({ length: 4 * MOST_BALANCE + 1 }, (_, i) => i / 2 - MOST_BALANCE).map((db) => [db, balanceName(db)]);
const DX1 = {
  peq: { name: 'Local PEQ profile', kind: 'list', options: () => numbered(peqs()) },
  peqRoute: dx1List('Local PEQ output routing', 'peqRoute'),
  bal: { name: 'Line out / headphones balance', kind: 'balance', options: () => balances },
  optBal: { name: 'Optical balance', kind: 'balance', options: () => balances },
  optVol: { name: 'Optical volume', kind: 'db', start: quiet('optVol') },
  fixed: { name: FIXED, kind: 'switch' },
  link: { name: 'Link LO/HP and OPT volumes', kind: 'switch' },
  optMode: dx1List('Optical input mode', 'optMode'),
  target: dx1List('Volume to control', 'target'),
  show: dx1List('Screen shows', 'show'),
  off: dx1List('Screen off after', 'off'),
  standby: dx1List('Auto standby', 'standby'),
  k1: dx1List('Knob single press', 'press'),
  k2: dx1List('Knob double press', 'press'),
  arrow: dx1List('Remote ◀ ▶ keys', 'arrow'),
  rmute: dx1List('Remote mute key', 'rmute'),
};

/** The DX5 II's own settings come from the app as a table. */
function dx5(key) {
  const found = S.dac.settings?.find((s) => s.key === key);
  return found && { name: found.label, kind: 'list', options: () => numbered(found.options) };
}

const UNKNOWN = { name: 'Not on this DAC', kind: 'list', options: () => [] };
export const setting = (t) => SHARED[t] ?? (isDx1() ? DX1[t] : dx5(t)) ?? UNKNOWN;

/* The menus for adding something, column by column under the headings of DAC settings: what is used often, and advanced.
   'rules' is what rules do, 'conditions' what they wait for, and 'tray' the menu of the tray icon. */
const SCREEN = 'Screen and power';
const HAND = [
  ['Remote', ['remote', 'arrow', 'rmute']],
  ['Knob', ['k1', 'k2']],
];
const KEYS = [
  [
    ['EQ', ['eq', 'peq', 'eqOn']],
    ['Snapshots', ['snapshot']],
    ['Local scenes', ['scene']],
    ['Input', ['input']],
  ],
  [
    ['Output', ['outs', 'gain', 'filter']],
    ['Volume', ['vol', 'optVol', 'mute']],
  ],
  [
    [SCREEN, ['bright', 'power']],
    ['Microphone', ['micVol', 'micMute']],
    ['Windows', ['rate']],
  ],
];
const KEYS_ADVANCED = [
  [
    ['EQ', ['peqRoute']],
    ['Input', ['optMode']],
    ['Volume', ['fixed', 'link', 'target', 'bal', 'optBal']],
  ],
  [[SCREEN, ['show', 'off', 'standby']]],
  HAND,
];
const MENUS = {
  conditions: [
    [
      [['DAC', ['input', 'out', 'scene']]],
      [['Programs', ['run', 'full']]],
      [['Time', ['time', 'day']]],
      [
        ['PC', ['idle', 'lock']],
        ['Windows', ['rate']],
      ],
    ],
    [
      [
        ['EQ', ['eq', 'peq', 'peqRoute', 'eqOn']],
        ['Input', ['optMode']],
        ['Output', ['gain', 'filter']],
      ],
      [['Volume', ['fixed', 'link', 'target', 'vol', 'optVol', 'bal', 'optBal', 'mute']]],
      [
        [SCREEN, ['bright', 'show', 'off', 'standby', 'power']],
        ['Microphone', ['micVol', 'micMute']],
      ],
      HAND,
    ],
  ],
  rules: [
    [
      [
        ['EQ', ['eq', 'peq']],
        ['Input', ['input']],
        ['Output', ['outs', 'gain']],
      ],
      [
        ['Volume', ['vol', 'optVol', 'mute']],
        ['Microphone', ['micVol', 'micMute']],
      ],
      [
        [SCREEN, ['bright', 'power']],
        ['Windows', ['rate']],
        ['Notification', ['notify']],
      ],
    ],
    [
      [
        ['EQ', ['peqRoute']],
        ['Input', ['optMode']],
        ['Output', ['filter']],
      ],
      [
        ['Volume', ['fixed', 'link', 'target', 'bal', 'optBal']],
        [SCREEN, ['show', 'off', 'standby']],
      ],
      HAND,
    ],
  ],
  hotkeys: [[...KEYS.slice(0, 2), [...KEYS[2], ['Notification', ['notify']]]], KEYS_ADVANCED],
  tray: [KEYS, KEYS_ADVANCED],
};

/** Adds the rest of the DX5 II's own settings, which it lists itself, to the advanced ones. */
function withRest(usual, advanced) {
  const listed = [...usual, ...advanced].flat().flatMap(([, keys]) => keys);
  const headings = { Display: SCREEN, Power: SCREEN };
  const headingOf = ({ key, card }) => (card !== 'Keys' ? (headings[card] ?? card) : key.startsWith('remote') ? 'Remote' : 'Knob');
  const columns = advanced.map((column) => column.map(([heading, keys]) => [heading, [...keys]]));
  for (const own of S.dac.settings) {
    if (own.key === 'out' || listed.includes(own.key)) continue;
    const heading = headingOf(own);
    const group = columns.flat().find(([name]) => name === heading);
    if (group) group[1].push(own.key);
    else columns[0].push([heading, [own.key]]);
  }
  return columns;
}

/** For the EQ that isn't used: Settings says whether it is Equalizer APO's or the DAC's own. */
export const unusable = (t) => (S.localPeq ? t === 'eq' : t === 'peq' || t === 'peqRoute');

/** A snapshot sets everything, so it is the only thing that is done. Notifying goes along with it. */
const isAlone = (t, used) => {
  const others = used.filter((other) => other !== 'notify');
  return t !== 'notify' && (t === 'snapshot' ? others.length > 0 : others.includes('snapshot'));
};

const whyUnusable = () => `EQ mode is ${S.localPeq ? 'Local PEQ' : 'Equalizer APO'} in App settings`;

function whyNot(key, used) {
  const why = unusable(key)
    ? whyUnusable()
    : used.includes(key)
      ? 'Already added'
      : isAlone(key, used)
        ? 'A snapshot cannot be combined with other actions'
        : key === 'snapshot' && !S.snapshots.length
          ? 'No snapshots'
          : '';
  return { disabled: !!why, why };
}

/**
 * Opens the menu for adding to where: one of MENUS. used: what is there already, which is greyed out.
 * known: the settings that only exist there.
 */
export function addMenu(button, where, used, nameOf, add, known = {}) {
  const [usual, advanced] = MENUS[where];
  const exists = (t) => t in known || setting(t) !== UNKNOWN;
  const ready = (columns) =>
    columns
      .map((column) =>
        column
          .map(([heading, keys]) => [heading, keys.filter(exists)])
          .filter(([, keys]) => keys.length)
          .map(([heading, keys]) => ({
            heading,
            items: keys.map((key) => ({
              key,
              label: nameOf(key),
              ...whyNot(key, used),
              act: () => add(key),
            })),
          })),
      )
      .filter((column) => column.length);
  menu(button, ready(usual), undefined, ready(isDx1() ? advanced : withRest(usual, advanced)));
}
export const menuName = (t) => setting(t).menu ?? setting(t).name;

export function startValue(t) {
  const { kind, start } = setting(t);
  if (kind === 'none') return 1;
  return start ? start() : kind === 'switch' ? 1 : (S.v[t] ?? 0);
}

/* ---- numbers ---- */
/* The values that are typed in, and how far a key can move one at a time. */
const NUMBERS = {
  db: { min: -99, max: 0, step: 0.5, unit: 'dB', fit: (v) => snap(-Math.abs(v)) }, // 30 means -30, never full volume
  percent: { min: 0, max: 100, step: 1, unit: '%', fit: (v) => Math.max(0, Math.min(100, Math.round(v))) },
};
const STEPS = {
  db: { min: 1, max: 30, step: 0.5, unit: 'dB' },
  percent: { min: 1, max: 100, step: 1, unit: '%' },
  balance: { min: 0.5, max: MOST_BALANCE, step: 0.5, unit: 'dB' },
};

/** The least a volume can move: half a dB, or a whole one below -10, where the DAC has no halves. */
const LEAST = 0.5;

/* ---- in words ---- */

export function valueName(t, v) {
  const { kind, options } = setting(t);
  if (NUMBERS[kind]) return minus(v) + NUMBERS[kind].unit;
  if (kind === 'switch') return v ? 'On' : t === 'power' ? 'Standby' : 'Off';
  return options(v).find(([value]) => value === v)?.[1] ?? '';
}

/** An action as [what it changes, how]. Only the second if that says it all. */
export function say({ t, v, how = 'set' }) {
  const { name, kind } = setting(t);
  if (kind === 'none') return ['', name];
  const words = waysOf(t).find((way) => isWay(way, { t, how, v }))?.[2];
  switch (how) {
    case 'set':
      return [name, valueName(t, v)];
    case 'hold':
      return [name, kind === 'switch' ? words : valueName(t, v) + ' while held'];
    case 'choose':
      return [name, CHOOSE[2]];
    case 'up':
    case 'down':
      return [name, isLeast({ t, how, v }) ? words : `${words} ${v}${STEPS[kind].unit}`];
    default:
      return [name, waysOf(t).find(([h]) => h === how)[2]];
  }
}
export const describe = (action) => say(action).filter(Boolean).join(' ');

/** Actions in a row of a list. lost: the settings that another rule decides. winner: the name of that rule. */
export const sayHtml = (actions, lost = [], winner = () => '') =>
  actions
    .map((action) => {
      const [name, value] = say(action);
      const why = unusable(action.t)
        ? whyUnusable()
        : lost.includes(action.t) && (winner(action.t) ? `Set by the rule ${winner(action.t)}` : 'Changed since the rule started');
      return `<span${why ? ` class="lost" data-why="${esc(why)}"` : ''}>${name ? `<i>${esc(name)}</i>` : ''}${esc(value)}</span>`;
    })
    .join('');

/* A rule or hotkey notifies if Settings says so, or if "Notification (forced)" is one of its actions. That is kept apart from them. */
export const withNotify = ({ do: actions, notify }) => (notify ? [...actions, { t: 'notify', v: 1 }] : actions);
export const splitNotify = (actions) => ({
  do: actions.filter(({ t }) => t !== 'notify'),
  notify: actions.some(({ t }) => t === 'notify'),
});

/* ---- controls ---- */
/** list: [value, name, whether it can't be chosen now]. chosen: -1 if what it was isn't there any more. */
export const select = (part, label, list, chosen) =>
  `<select data-part="${part}" aria-label="${label}">${chosen === -1 ? '<option value="" selected hidden>Choose</option>' : ''}` +
  list
    .map(
      ([value, name, off]) =>
        `<option value="${esc(value)}"${value === chosen ? ' selected' : ''}${off ? ' disabled' : ''}>${esc(name)}</option>`,
    )
    .join('') +
  '</select>';
/** unit is shown behind it. */
export const number = (label, v, { min, max, step, unit }) =>
  `<label class="number"><input inputmode="decimal" data-part="v" aria-label="${label}" data-min="${min}" data-max="${max}" data-step="${step}" value="${minus(v)}">${unit.trim()}</label>`;

/** One condition or action in an editor. needed: something else in it does not work without it. */
export const part = (label, controls, { bad, and, needed } = {}) =>
  `<div class="part${bad ? ' bad' : ''}"><span>${and ? '<i>and</i>' : ''}${esc(label)}</span><div>${controls}${needed ? '<span class="kept"></span>' : iconButton('x', 'Remove')}</div></div>`;
export const addButton = (label) => `<button data-add aria-haspopup="menu">${icon('plus')}${label}</button>`;

/** Chooses one of a setting's options. The list numbers them. cannot: whether one can't be chosen. */
export const optionControl = (label, options, v, cannot = () => false) =>
  select(
    'v',
    label,
    options.map((option, i) => [i, option[1], cannot(option[0]) || (KNOB_ACTIONS.includes(option) && idleKnob(option[0]))]),
    options.findIndex(([value]) => value === v),
  );

/* Some settings only make sense together, so an action brings along the other one, where it can be seen before it is saved. Fixed 0 dB
   plays at full volume, so its outputs are chosen with it, and headphones can't play at it. Two volumes can't be linked. */
const sets = (t) => (a) => a.t === t && (a.how ?? 'set') === 'set';
const hasPhones = (bits) => (bits & PHONES) !== 0;

/** Adds what the actions need, and takes away what was only added for one that is gone. inHotkey: they have a how. */
export function complete(actions, inHotkey) {
  if (!isDx1()) return;
  const how = inHotkey ? { how: 'set' } : {};
  // it stands right below what needs it
  const off = (t, needed, by) => {
    const action = actions.find((a) => a.t === t);
    if (needed && !action) actions.splice(actions.findLastIndex((a) => by.includes(a.t)) + 1, 0, { t, ...how, v: 0, needed, added: true });
    else if (needed) Object.assign(action, how, { v: 0, needed });
    else if (action?.added) actions.splice(actions.indexOf(action), 1);
    else if (action) delete action.needed;
  };
  const fixed = actions.some((a) => a.t === 'fixed' && a.v === 1);
  let outs = actions.find((a) => a.t === 'outs');
  if (fixed && !outs) actions.push((outs = { t: 'outs', ...how, v: S.v.mask & ~PHONES || null, added: true }));
  else if (fixed && (!sets('outs')(outs) || hasPhones(outs.v))) {
    Object.assign(outs, how, { v: null });
    delete outs.among;
  } else if (!fixed && outs?.added && outs.needed) actions.splice(actions.indexOf(outs), 1);
  outs = actions.find((a) => a.t === 'outs');
  if (outs) outs.needed = fixed;
  if (!fixed) off('fixed', !!outs && sets('outs')(outs) && hasPhones(outs.v), ['outs']);
  off('link', actions.some(sets('vol')) && actions.some(sets('optVol')), ['vol', 'optVol']);
}

/** What still has to be chosen in one of them. */
export const unchosen = (actions) => (actions.some((a) => a.t === 'outs' && a.v === null) ? 'Choose an output' : '');

const USED = { rules: 'while this rule is active', hotkeys: 'when this hotkey is used', tray: 'when this menu item is used' };

/** Before fixed 0 dB is added. Used later, it asks nothing. */
export const mayFix = (where) =>
  confirm(
    `Add ${FIXED_WITHIN}?`,
    `Line out and optical will play at full volume ${USED[where]}, and the headphone output will be disabled.`,
    'Add',
  );

/** Chooses the value an action sets. actions: all of the same rule or hotkey. */
export function valueControl({ t, v, needed }, actions = []) {
  const { name, kind, options } = setting(t);
  if (kind === 'none') return '';
  if (needed && v === 0) return `<select disabled aria-label="${name}"><option>Off</option></select>`;
  if (t === 'outs' && actions.some((a) => a.t === 'fixed' && a.v === 1)) return optionControl(name, options(), v, hasPhones);
  if (NUMBERS[kind]) return number(name, v, NUMBERS[kind]);
  if (kind === 'switch') return select('v', name, numbered([valueName(t, 1), valueName(t, 0)]), 1 - v);
  return optionControl(name, options(v), v);
}

/** The value that was chosen in it. raw: what the control says. */
export function readValue({ t, v }, raw) {
  const { kind, options } = setting(t);
  if (NUMBERS[kind]) return isNaN(readNumber(raw)) ? v : NUMBERS[kind].fit(readNumber(raw));
  return kind === 'switch' ? 1 - raw : options(v)[raw][0];
}

/* Next and previous can go through what the DAC's own knob does: "Options to cycle through" on DAC settings. */
const SAME = 'Same as "Options to cycle through" in DAC settings';
const CYCLED = ['scene', 'outs', 'filter'];
const followsDac = ({ t, how, among }) => among === null && t !== 'eq' && how !== 'choose';

/** What the DAC steps through for a setting. */
function cycled(t) {
  const lists = {
    scene: ['cycScene', setting(t).options()],
    filter: ['cycFilter', setting(t).options()],
    outs: S.v.fixed ? ['cycFixed', outputs(true)] : ['cycOutput', outputs()],
  };
  const [key, list] = lists[t];
  return list.filter((_, i) => (S.v[key] >> i) & 1).map(([value]) => value);
}

const numberHows = (by, up = 'Increase by', down = 'Decrease by') => [
  ['up', by, up],
  ['down', by, down],
  ['set', null, 'Set to'],
  ['hold', null, 'While held'],
];

/* How a hotkey or an item of the tray menu can change each kind of setting: [how, value if that is fixed, words]. */
const HOWS = {
  switch: [
    ['toggle', 1, 'Toggle'],
    ['set', 1, 'Enable'],
    ['set', 0, 'Disable'],
    ['hold', 1, 'On while held'],
    ['hold', 0, 'Off while held'],
  ],
  list: [
    ['set', null, 'Set to'],
    ['next', null, 'Next'],
    ['previous', null, 'Previous'],
    ['hold', null, 'While held'],
  ],
  db: numberHows(1).toSpliced(2, 0, ['up', LEAST, 'Increase by minimum step'], ['down', LEAST, 'Decrease by minimum step']),
  percent: numberHows(5),
  balance: numberHows(1, 'Move right by', 'Move left by'),
  none: [['set', 1, '']],
};
/* The DAC is on or in standby. */
const POWER = [
  ['toggle', 1, 'Toggle'],
  ['set', 1, 'Turn on'],
  ['set', 0, 'Put in standby'],
  ['hold', 1, 'On while held'],
  ['hold', 0, 'Standby while held'],
];
/* Only with its outputs, so nothing that depends on how it is now. */
const FIXED_WAYS = HOWS.switch.slice(1, 3);
const waysOf = (t) => (t === 'power' ? POWER : t === 'fixed' ? FIXED_WAYS : HOWS[setting(t).kind]);
const CHOOSE = ['choose', null, 'Choose from a list'];

/** The ways there are. where: 'hotkeys' or 'tray'. chooses: another action of the same item opens a list already. */
function hows(t, where, chooses) {
  const all = waysOf(t);
  const only = t === 'snapshot' ? all.filter(([how]) => how === 'set') : null;
  if (only) return where === 'tray' ? [CHOOSE, ...only] : only;
  // no scene to go back to when the key is let go
  if (where === 'hotkeys') return all.filter(([how]) => !(t === 'scene' && how === 'hold'));
  const lists = !chooses && (t === 'eq' || t === 'scene' || t === 'rate' || t in S.dac.choices);
  return [...(lists ? [CHOOSE] : []), ...all.filter(([how]) => how !== 'hold')];
}

const isStep = (how) => how === 'up' || how === 'down';
const isLeast = ({ t, how, v }) => isStep(how) && setting(t).kind === 'db' && v === LEAST;
const isMove = (how) => how === 'next' || how === 'previous' || how === 'choose'; // goes through several values

/** Whether an action is one of the ways above. A switch has a way for on and one for off, and a volume one for its least step. */
function isWay([how, fixed], action) {
  if (how !== action.how) return false;
  if (isStep(how)) return (fixed === LEAST) === isLeast(action);
  return setting(action.t).kind !== 'switch' || how === 'toggle' || fixed === action.v;
}

/** What an action starts as when the user picks one of the ways a key can change its setting. */
function withHow(action, index, list) {
  const { t } = action;
  const [how, fixed] = list[index];
  // a value that still makes sense stays
  const keeps = fixed === null && action.v != null && !isStep(action.how) && !isMove(action.how);
  const steps = isStep(how) && isStep(action.how) && fixed !== LEAST && !isLeast(action);
  const next = { t, how, v: steps || keeps ? action.v : (fixed ?? startValue(t)) };
  if (isMove(how)) {
    // null: every one, also EQs that are made later; for next and previous of anything else, what the DAC goes through
    const every =
      t === 'eq' || how === 'choose'
        ? null
        : setting(t)
            .options()
            .map(([value]) => value);
    const alike = isMove(action.how) && (how === 'choose') === (action.how === 'choose');
    next.among = alike ? action.among : (action.among ?? every);
  }
  return next;
}

function howControls(action, list, actions) {
  const { t, how, v, needed } = action;
  const { name, kind } = setting(t);
  if (kind === 'none' || (needed && v === 0)) return valueControl(action);
  if (needed) return valueControl(action, actions);
  const chosen = list.findIndex((one) => isWay(one, action));
  const way = select('how', `How ${name} changes`, numbered(list.map(([, , words]) => words)), chosen);
  if (list.length === 1) return valueControl(action);
  if (kind === 'switch') return way;
  if (isLeast(action)) return way;
  if (isStep(how)) return way + number('Step', v, STEPS[kind]);
  if (!isMove(how)) return way + valueControl(action);
  return `${way}<button type="button" class="among" aria-haspopup="menu">${amongLabel(action)}${icon('down')}</button>`;
}

function amongLabel(action) {
  const { t, among } = action;
  if (followsDac(action)) return SAME;
  const all = setting(t).options().length;
  return !among || among.length === all ? 'All' : `${among.length} of ${all}`;
}

/**
 * The menu for the values a key goes through. At least two stay ticked. Some can follow the DAC instead; the ticks then
 * show what it goes through now. changed: called after every change; again: opens the menu anew.
 */
function amongMenu(action, changed, again) {
  const { t } = action;
  const options = setting(t).options();
  const values = options.map(([value]) => value);
  const follows = followsDac(action);
  const chooses = action.how === 'choose';
  const every = chooses ? values : t === 'eq' ? S.eqs : follows ? cycled(t) : values;
  const ticks = options.map(([value, name]) => ({
    label: name,
    checked: (action.among ?? every).includes(value),
    disabled: follows,
    act: () => {
      const now = action.among ?? every;
      const on = !now.includes(value);
      if (!on && now.length < 3) return true;
      const next = values.filter((other) => (other === value ? on : now.includes(other)));
      const all = chooses || (t === 'eq' && !next.includes(NO_EQ));
      action.among = all && next.length === every.length ? null : next;
      changed();
      return on;
    },
  }));
  if (chooses || !isDx1() || !CYCLED.includes(t)) return ticks;
  const follow = {
    label: SAME,
    checked: follows,
    closes: true,
    act: () => {
      action.among = !follows ? null : every.length > 1 ? every : values;
      changed();
      again();
    },
  };
  return [[{ items: [follow] }, { items: ticks }]];
}

function readStep({ t, v }, raw) {
  const { min, max, step } = STEPS[setting(t).kind];
  return Math.max(min, Math.min(max, Math.round((readNumber(raw) || v) / step) * step));
}

/**
 * The list of actions in the editor of a hotkey or an item of the tray menu (where). actions is changed in place.
 * html: the list; click and change: what happened in it. refresh shows the editor anew.
 */
export function actionEditor(where, actions, dialog, refresh) {
  const waysOf = (action) =>
    hows(
      action.t,
      where,
      actions.some((other) => other !== action && other.how === 'choose'),
    );
  const at = (element) => $$('[data-list=do] .part', dialog).indexOf(element.closest('.part'));

  function add(button) {
    const used = actions.map((a) => a.t);
    addMenu(button, where, used, menuName, async (t) => {
      if (t === 'fixed' && !(await mayFix(where))) return;
      const action = { t };
      actions.push(withHow(action, 0, waysOf(action)));
      refresh();
    });
  }

  // the ticks change only the button's own words
  function chooseAmong(button, action) {
    const showLabel = () => (button.firstChild.textContent = amongLabel(action));
    menu(
      button,
      amongMenu(action, showLabel, () => chooseAmong(button, action)),
    );
  }

  return {
    html: () => {
      complete(actions, true);
      return actions.map((a) => part(setting(a.t).name, howControls(a, waysOf(a), actions), a)).join('') + addButton('Add action');
    },
    click(button) {
      if (button.matches('[data-add]')) return add(button);
      const place = at(button);
      if (place < 0) return;
      if (button.matches('.among')) return chooseAmong(button, actions[place]);
      actions.splice(place, 1);
      refresh();
    },
    async change(target) {
      const place = at(target);
      if (place < 0) return;
      const action = actions[place];
      if (target.dataset.part === 'how') {
        const next = withHow(action, +target.value, waysOf(action));
        if (action.t !== 'fixed' || !next.v || (await mayFix(where))) actions[place] = next;
      } else action.v = isStep(action.how) ? readStep(action, target.value) : readValue(action, target.value);
      refresh();
    },
  };
}
