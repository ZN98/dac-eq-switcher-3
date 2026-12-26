/* What rules and hotkeys can do. Each setting is listed once: its name, its kind and its choices. The kind decides
   how it is chosen and put in words. An action is { t: setting, v: value }; a hotkey's also has how, and among which values. */

import { $$, esc, icon, iconButton, menu } from './dom.js';
import {
  DX1_OPTIONS,
  KNOB_ACTIONS,
  MOST_BALANCE,
  NO_EQ,
  S,
  balanceName,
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
   start: the value it begins with, if it isn't how the DAC is set. short: its value in few words.
   menu: its name under its heading in the menu, where that says enough. */
const RATES = [44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000];
const SHARED = {
  eq: {
    name: 'EAPO profile',
    kind: 'list',
    options: () => [...S.eqs, NO_EQ].map((name) => [name, name]),
    start: () => (S.eq === NO_EQ && S.eqs[0]) || S.eq,
  },
  eqOn: { name: 'EQ', menu: 'EQ on/off', kind: 'switch' },
  scene: {
    name: 'Scene',
    kind: 'list',
    options: () => Array.from({ length: S.dac.scenes }, (_, i) => [i + 1, 'C' + (i + 1)]),
    start: () => 1,
  },
  outs: { name: 'Output', menu: 'Play through', kind: 'list', options: () => outputs(), start: () => S.v[outputKey()] },
  input: { name: 'Input', menu: 'Source', kind: 'list', options: () => numbered(inputs()) },
  gain: { name: 'Headphone gain', kind: 'list', options: () => numbered(['Low', 'High']) },
  filter: { name: 'PCM filter', kind: 'list', options: () => numbered(filters()), short: (v) => 'F-' + (v + 1) },
  bright: { name: 'Brightness', kind: 'list', options: () => numbered(['1', '2', '3']) },
  vol: { name: 'Line out / headphones volume', menu: 'Line out / headphones', kind: 'db', start: quiet('vol') },
  mute: { name: 'DAC mute', kind: 'switch' },
  micMute: { name: 'Microphone mute', kind: 'switch' },
  micVol: { name: 'Microphone volume', kind: 'percent', start: () => S.micVol ?? 50 },
  power: { name: 'DAC power', kind: 'switch' },
  remote: { name: 'Remote control', kind: 'switch' },
  notify: { name: 'Force notify', kind: 'none' },
  rate: { name: 'Sample rate', kind: 'list', options: () => RATES.map((hz) => [hz, kiloHertz(hz)]) },
};

const dx1List = (name, key, menu) => ({ name, menu, kind: 'list', options: () => numbered(DX1_OPTIONS[key]) });
const balances = Array.from({ length: 4 * MOST_BALANCE + 1 }, (_, i) => i / 2 - MOST_BALANCE).map((db) => [db, balanceName(db)]);
const DX1 = {
  peq: { name: 'Local PEQ', kind: 'list', options: () => numbered(peqs()) },
  bal: { name: 'Analog balance', kind: 'balance', options: () => balances },
  optBal: { name: 'Optical balance', kind: 'balance', options: () => balances },
  optVol: { name: 'Optical volume', menu: 'Optical output', kind: 'db', start: quiet('optVol') },
  fixed: { name: 'Fixed 0 dB', kind: 'switch' },
  link: { name: 'Link volumes', kind: 'switch' },
  optMode: dx1List('Optical input mode', 'optMode'),
  target: dx1List('Knob adjusts', 'target'),
  show: dx1List('Screen shows', 'show'),
  off: dx1List('Turn screen off after', 'off'),
  standby: dx1List('Auto standby', 'standby'),
  k1: dx1List('Knob single press', 'press', 'Single press'),
  k2: dx1List('Knob double press', 'press', 'Double press'),
  arrow: dx1List('Remote ◀ ▶ keys', 'arrow', '◀ ▶ keys'),
  rmute: dx1List('Remote mute key', 'rmute', 'Mute key'),
};

/** The DX5 II's own settings come from the app as a table. */
function dx5(key) {
  const found = S.dac.settings?.find((s) => s.key === key);
  return found && { name: found.label, kind: 'list', options: () => numbered(found.options) };
}

const UNKNOWN = { name: 'Not on this DAC', kind: 'list', options: () => [] };
export const setting = (t) => SHARED[t] ?? (isDx1() ? DX1[t] : dx5(t)) ?? UNKNOWN;

/* The menus for adding something, column by column under the headings of DAC settings: what is used often, and advanced.
   'rules' is what rules do, 'conditions' what they wait for, and 'tray' the menu of the tray icon. Fixed 0 dB is only
   waited for: set by mistake it would play at full volume. */
const SCREEN = 'Display and power';
const HAND = [
  ['Remote', ['remote', 'arrow', 'rmute']],
  ['Knob', ['target', 'k1', 'k2']],
];
const KEYS = [
  [
    ['EQ', ['eq', 'peq', 'eqOn']],
    ['Scenes', ['scene']],
    ['Input', ['input']],
  ],
  [
    ['Output', ['outs', 'gain', 'filter']],
    ['Volume', ['vol', 'optVol', 'mute']],
  ],
  [
    [SCREEN, ['bright', 'power']],
    ['Microphone', ['micVol', 'micMute']],
  ],
];
const KEYS_ADVANCED = [
  [
    ['Input', ['optMode']],
    ['Volume', ['link', 'bal', 'optBal']],
  ],
  [[SCREEN, ['show', 'off', 'standby']]],
  HAND,
];
const MENUS = {
  conditions: [
    [
      [['DAC', ['input', 'out', 'scene', 'rate']]],
      [['Programs', ['run', 'full']]],
      [['Time', ['time', 'day']]],
      [['PC', ['idle', 'lock']]],
    ],
    [
      [
        ['EQ', ['eq', 'peq', 'eqOn']],
        ['Input', ['optMode']],
        ['Output', ['gain', 'filter']],
      ],
      [['Volume', ['fixed', 'link', 'vol', 'optVol', 'bal', 'optBal', 'mute']]],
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
        ['Notification', ['notify']],
      ],
    ],
    [
      [
        ['Input', ['optMode']],
        ['Output', ['filter']],
      ],
      [
        ['Volume', ['link', 'bal', 'optBal']],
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

/** The EQ that isn't used: Settings says whether it is Equalizer APO's or the DAC's own. */
export const unusable = () => (S.localPeq ? 'eq' : 'peq');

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
              disabled: used.includes(key) || key === unusable(),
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
  db: { min: -99, max: 0, step: 0.5, unit: ' dB', fit: snap },
  percent: { min: 0, max: 100, step: 1, unit: '%', fit: (v) => Math.max(0, Math.min(100, Math.round(v))) },
};
const STEPS = {
  db: { min: 0.5, max: 30, step: 0.5, unit: ' dB' },
  percent: { min: 1, max: 100, step: 1, unit: '%' },
  balance: { min: 0.5, max: MOST_BALANCE, step: 0.5, unit: ' dB' },
};

/* ---- in words ---- */
const minus = (number) => String(number).replace('-', '−');

export function valueName(t, v) {
  const { kind, options, short } = setting(t);
  if (NUMBERS[kind]) return minus(v) + NUMBERS[kind].unit;
  if (kind === 'switch') return v ? 'On' : 'Off';
  return short ? short(v) : (options().find(([value]) => value === v)?.[1] ?? '');
}

/** An action as [what it changes, how]. Only the second if that says it all. */
export function say({ t, v, how = 'set' }) {
  const { name, kind } = setting(t);
  if (kind === 'none') return ['', name];
  const words = HOWS[kind].find(([h, fixed]) => h === how && (kind !== 'switch' || fixed === v))?.[2];
  switch (how) {
    case 'set':
      return [name, valueName(t, v)];
    case 'hold':
      return [name, kind === 'switch' ? words : valueName(t, v) + ' while held'];
    case 'choose':
      return [name, CHOOSE[2]];
    case 'up':
    case 'down':
      return [name, `${words} ${v}${STEPS[kind].unit}`];
    default:
      return [name, HOWS[kind].find(([h]) => h === how)[2]];
  }
}
export const describe = (action) => say(action).filter(Boolean).join(' ');

/** Actions in a row of a list. lost: the settings that another rule decides. */
export const sayHtml = (actions, lost = []) =>
  actions
    .map((action) => {
      const [name, value] = say(action);
      return `<span${lost.includes(action.t) || action.t === unusable() ? ' class="lost"' : ''}>${name ? `<i>${esc(name)}</i>` : ''}${esc(value)}</span>`;
    })
    .join('');

/* A rule or hotkey notifies if Settings says so, or if "Force notify" is one of its actions. That is kept apart from them. */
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
  `<label class="number"><input type="number" data-part="v" aria-label="${label}" min="${min}" max="${max}" step="${step}" value="${v}">${unit.trim()}</label>`;

/** One condition or action in an editor. */
export const part = (label, controls, bad, and) =>
  `<div class="part${bad ? ' bad' : ''}"><span>${and ? '<i>and</i>' : ''}${esc(label)}</span><div>${controls}${iconButton('x', 'Remove')}</div></div>`;
export const addButton = (label) => `<button data-add aria-haspopup="menu">${icon('plus')}${label}</button>`;

/** Chooses one of a setting's options. The list numbers them. */
export const optionControl = (label, options, v) =>
  select(
    'v',
    label,
    options.map((option, i) => [i, option[1], KNOB_ACTIONS.includes(option) && idleKnob(option[0])]),
    options.findIndex(([value]) => value === v),
  );

/** Chooses the value an action sets. */
export function valueControl({ t, v }) {
  const { name, kind, options } = setting(t);
  if (kind === 'none') return '';
  if (NUMBERS[kind]) return number(name, v, NUMBERS[kind]);
  if (kind === 'switch') return select('v', name, numbered(['On', 'Off']), 1 - v);
  return optionControl(name, options(), v);
}

/** The value that was chosen in it. raw: what the control says. */
export function readValue({ t }, raw) {
  const { kind, options } = setting(t);
  if (NUMBERS[kind]) return NUMBERS[kind].fit(+raw || 0);
  return kind === 'switch' ? 1 - raw : options()[raw][0];
}

/* Next and previous can go through what the DAC's own knob does: "Options to cycle through" on DAC settings. */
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
    ['set', 1, 'Turn on'],
    ['set', 0, 'Turn off'],
    ['hold', 1, 'On while held'],
    ['hold', 0, 'Off while held'],
  ],
  list: [
    ['set', null, 'Set to'],
    ['next', null, 'Next'],
    ['previous', null, 'Previous'],
    ['hold', null, 'While held'],
  ],
  db: numberHows(1),
  percent: numberHows(5),
  balance: numberHows(1, 'Move right by', 'Move left by'),
  none: [['set', 1, '']],
};
const CHOOSE = ['choose', null, 'Choose from a list'];

/** The ways there are. where: 'hotkeys' or 'tray'. chooses: another action of the same item opens a list already. */
function hows(t, where, chooses) {
  const all = HOWS[setting(t).kind];
  // no scene to go back to when the key is let go
  if (where === 'hotkeys') return all.filter(([how]) => !(t === 'scene' && how === 'hold'));
  const lists = !chooses && (t === 'eq' || t === 'scene' || t in S.dac.choices);
  return [...(lists ? [CHOOSE] : []), ...all.filter(([how]) => how !== 'hold')];
}

const isStep = (how) => how === 'up' || how === 'down';
const isMove = (how) => how === 'next' || how === 'previous' || how === 'choose'; // goes through several values

/** What an action starts as when the user picks one of the ways a key can change its setting. */
function withHow(action, index, list) {
  const { t } = action;
  const [how, fixed] = list[index];
  // a value that still makes sense stays
  const keeps = fixed === null && action.v != null && !isStep(action.how) && !isMove(action.how);
  const steps = isStep(how) && isStep(action.how);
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

function howControls(action, list) {
  const { t, how, v } = action;
  const { name, kind } = setting(t);
  if (kind === 'none') return '';
  const chosen = list.findIndex(([h, fixed]) => h === how && (kind !== 'switch' || how === 'toggle' || fixed === v));
  const way = select('how', `How ${name} changes`, numbered(list.map(([, , words]) => words)), chosen);
  if (kind === 'switch') return way;
  if (isStep(how)) return way + number('Step', v, STEPS[kind]);
  if (!isMove(how)) return way + valueControl(action);
  return `${way}<button type="button" class="among" aria-haspopup="menu">${amongLabel(action)}${icon('down')}</button>`;
}

function amongLabel(action) {
  const { t, among } = action;
  if (followsDac(action)) return 'Same as DAC';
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
    label: 'Same as "Options to cycle through"',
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

function readStep({ t }, raw) {
  const { min, max, step } = STEPS[setting(t).kind];
  return Math.max(min, Math.min(max, Math.round((+raw || 1) / step) * step));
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
    addMenu(button, where, used, menuName, (t) => {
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
    html: () => actions.map((a) => part(setting(a.t).name, howControls(a, waysOf(a)))).join('') + addButton('Add action'),
    click(button) {
      if (button.matches('[data-add]')) return add(button);
      const place = at(button);
      if (place < 0) return;
      if (button.matches('.among')) return chooseAmong(button, actions[place]);
      actions.splice(place, 1);
      refresh();
    },
    change(target) {
      const place = at(target);
      if (place < 0) return;
      const action = actions[place];
      if (target.dataset.part === 'how') actions[place] = withHow(action, +target.value, waysOf(action));
      else action.v = isStep(action.how) ? readStep(action, target.value) : readValue(action, target.value);
      refresh();
    },
  };
}
