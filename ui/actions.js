/* What rules and hotkeys can change. Each setting is listed once: its name, its kind and its choices. The kind decides
   how it is chosen and put in words. An action is { t: setting, v: value }; a hotkey's also has how, and among which values. */

import { $$, esc, icon, iconButton, menu } from './dom.js';
import { DX1_OPTIONS, MOST_BALANCE, NO_EQ, S, balanceName, filters, inputs, isDx1, outputKey, outputs } from './state.js';
import { snap } from './volume.js';

export const numbered = (names) => names.map((name, i) => [i, name]);
const quiet = (key) => () => Math.min(-30, S.v[key] ?? -30);

/* kind: switch (1 or 0), list (one of options, as [value, name]), balance (the same, from left to right), db or percent.
   start: the value it begins with, if it isn't how the DAC is set. short: its value in few words.
   menu: its name under its heading in the menu, where that says enough. */
const RATES = [44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000];
const SHARED = {
  eq: {
    name: 'EQ profile',
    kind: 'list',
    options: () => [...S.eqs, NO_EQ].map((name) => [name, name]),
    start: () => (S.eq === NO_EQ && S.eqs[0]) || S.eq,
  },
  eqOn: { name: 'EQ', menu: 'EQ on/off', kind: 'switch' },
  scene: {
    name: 'Scene',
    menu: 'Recall scene',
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
  cap: { name: 'Volume limit', kind: 'db', start: () => -20 },
  mute: { name: 'DAC mute', menu: 'DAC', kind: 'switch' },
  micMute: { name: 'Microphone mute', menu: 'Microphone', kind: 'switch' },
  micVol: { name: 'Microphone volume', menu: 'Microphone', kind: 'percent', start: () => S.micVol ?? 50 },
  power: { name: 'DAC power', kind: 'switch' },
  remote: { name: 'Remote', menu: 'Remote on/off', kind: 'switch' },
  rate: { name: 'Sample rate', kind: 'list', options: () => RATES.map((hz) => [hz, hz / 1000 + ' kHz']) },
};

const dx1List = (name, key, menu) => ({ name, menu, kind: 'list', options: () => numbered(DX1_OPTIONS[key]) });
const balances = Array.from({ length: 4 * MOST_BALANCE + 1 }, (_, i) => i / 2 - MOST_BALANCE).map((db) => [db, balanceName(db)]);
const DX1 = {
  bal: { name: 'Analog balance', menu: 'Analog', kind: 'balance', options: () => balances },
  optBal: { name: 'Optical balance', menu: 'Optical', kind: 'balance', options: () => balances },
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

/* The menu for adding an action, column by column, with the headings and the order of DAC settings. */
const MENU = [
  [
    ['EQ', ['eq', 'eqOn']],
    ['Volume', ['fixed', 'link', 'vol', 'optVol', 'cap', 'micVol']],
    ['Balance', ['bal', 'optBal']],
    ['Mute', ['mute', 'micMute']],
  ],
  [
    ['Scenes', ['scene']],
    ['Input', ['input', 'optMode', 'rate']],
    ['Output', ['outs', 'gain', 'filter', 'crossfeed']],
  ],
  [
    ['Knob', ['target', 'k1', 'k2']],
    ['Remote', ['remote', 'arrow', 'rmute']],
    ['Display', ['bright', 'show', 'home', 'off']],
    ['Power', ['power', 'standby']],
  ],
];
const SET_ONCE = ['bal', 'optBal', 'optMode', 'standby', 'k1', 'k2', 'remote', 'arrow', 'rmute'];
// fixed 0 dB: set by mistake it would play at full volume
const ONLY_READ = ['fixed', 'rate'];
/* without: what one of the two can't do, or has another way for (No EQ is one of the EQ profiles).
   advanced: what is usually set once and left alone. */
const FOR = {
  hotkeys: { without: ['cap', ...ONLY_READ], advanced: [...SET_ONCE, 'off'] },
  tray: { without: ['cap', ...ONLY_READ], advanced: [...SET_ONCE, 'off'] },
  rules: { without: ['scene', 'eqOn', ...ONLY_READ], advanced: [...SET_ONCE, 'show', 'home'] }, // what rules can wait for besides the usual conditions, which have a menu of their own
  conditions: { without: ['cap', 'input', 'outs', 'gain'], advanced: MENU.flat().flatMap(([, keys]) => keys) },
};

/** The rest of the DX5 II's own settings, under the headings of its cards. */
function dx5Rest() {
  const listed = MENU.flat().flatMap(([, keys]) => keys);
  const headingOf = ({ key, card }) => (card !== 'Keys' ? card : key.startsWith('remote') ? 'Remote' : 'Knob');
  return S.dac.settings.filter(({ key }) => key !== 'out' && !listed.includes(key)).map((s) => [headingOf(s), s.key]);
}

/** Puts groups into columns of about the same height. */
function spread(groups, count) {
  const columns = Array.from({ length: count }, () => []);
  const height = (column) => column.reduce((sum, [, keys]) => sum + keys.length + 1, 0);
  for (const group of groups) columns.reduce((low, column) => (height(column) < height(low) ? column : low)).push(group);
  return columns;
}

/** The menu for 'rules' (what they do), 'conditions' (what they wait for), 'hotkeys' or 'tray' (the menu of the tray icon), as columns for addMenu: the usual settings and the advanced ones. */
export function actionMenu(where) {
  const { without, advanced } = FOR[where];
  const rest = isDx1() ? [] : dx5Rest();
  const pick =
    (wanted) =>
    ([heading, keys]) => [heading, keys.filter((t) => setting(t) !== UNKNOWN && !without.includes(t) && wanted(t))];
  return {
    usual: MENU.map((column) => column.map(pick((t) => !advanced.includes(t)))),
    advanced: spread(
      MENU.flat()
        .map(pick((t) => advanced.includes(t)))
        .map(([heading, keys]) => [heading, [...keys, ...rest.filter(([own]) => own === heading).map(([, key]) => key)]])
        .filter(([, keys]) => keys.length),
      where === 'conditions' ? 4 : 3,
    ),
  };
}
export const menuName = (t) => setting(t).menu ?? setting(t).name;

export function startValue(t) {
  const { kind, start } = setting(t);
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
export function valueName(t, v) {
  const { kind, options, short } = setting(t);
  if (NUMBERS[kind]) return v + NUMBERS[kind].unit;
  if (kind === 'switch') return v ? 'on' : 'off';
  return short ? short(v) : (options().find(([value]) => value === v)?.[1] ?? '');
}

export function describe(action) {
  const { t, v, how = 'set', among } = action;
  const { name, kind } = setting(t);
  const value = () => valueName(t, v);
  switch (how) {
    case 'toggle':
      return `${name}: toggle`;
    case 'next':
    case 'previous': {
      if (followsDac(action)) return `${name}: ${how}, same as DAC`;
      const some = among && among.length < setting(t).options().length;
      if (!some) return `${name}: ${how}`;
      return `${name}: ${how} of ` + (among.length > 3 ? among.length : among.map((a) => valueName(t, a)).join(', '));
    }
    case 'choose':
      return `${name}: choose from a list`;
    case 'up':
    case 'down': {
      const [, , words] = HOWS[kind].find(([h]) => h === how);
      return `${name}: ${words.toLowerCase()} ${v}${STEPS[kind].unit}`;
    }
    default: {
      const words = kind === 'switch' ? `${name} ${value()}` : t === 'eq' && v === NO_EQ ? v : `${name}: ${value()}`;
      return words + (how === 'hold' ? ' while held' : '');
    }
  }
}

/* ---- controls ---- */
export const select = (part, label, list, chosen) =>
  `<select data-part="${part}" aria-label="${label}">${list.map(([value, name]) => `<option value="${esc(value)}"${value === chosen ? ' selected' : ''}>${esc(name)}</option>`).join('')}</select>`;
export const group = (label, names, isOn, extra = '') =>
  `<div class="group ${extra}" role="group" aria-label="${label}">${names.map((name, i) => `<button type="button" data-v="${i}" aria-pressed="${isOn(i)}" class="${isOn(i) ? 'on' : ''}">${name}</button>`).join('')}</div>`;
/** unit is shown behind it. */
export const number = (label, v, { min, max, step, unit }) =>
  `<input type="number" data-part="v" aria-label="${label}" min="${min}" max="${max}" step="${step}" value="${v}">${unit.trim()}`;

/* Whether a rule or hotkey notifies: as Settings says (null), or whatever that says always or never. */
const NOTIFY = [null, true, false];
export const notifyControl = (value) =>
  `<label class="opt">Notification<select data-notify>${['As in Settings', 'On', 'Off'].map((name, i) => `<option value="${i}"${NOTIFY[i] === (value ?? null) ? ' selected' : ''}>${name}</option>`).join('')}</select></label>`;
export const readNotify = (raw) => NOTIFY[raw];

/** One condition or action in an editor. */
export const part = (label, controls, bad) =>
  `<div class="part${bad ? ' bad' : ''}"><span>${label}</span><div>${controls}${iconButton('x', 'Remove')}</div></div>`;

/** Chooses one of a setting's options: side by side if they are few and short. The controls number them. */
export function optionControl(label, options, v) {
  const names = options.map(([, name]) => name);
  const chosen = options.findIndex(([value]) => value === v);
  return names.length < 4 && names.every((name) => name.length < 8)
    ? group(label, names, (i) => i === chosen)
    : select('v', label, numbered(names), chosen);
}

/** Chooses the value an action sets. */
export function valueControl({ t, v }) {
  const { name, kind, options } = setting(t);
  if (NUMBERS[kind]) return number(name, v, NUMBERS[kind]);
  if (kind === 'switch') return group(name, ['On', 'Off'], (i) => i !== v);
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
  const chosen = list.findIndex(([h, fixed]) => h === how && (kind !== 'switch' || how === 'toggle' || fixed === v));
  const way = select('how', `How ${name} changes`, numbered(list.map(([, , words]) => words)), chosen);
  if (kind === 'switch') return way;
  if (isStep(how)) return way + number('Step', v, STEPS[kind]);
  if (!isMove(how)) return way + valueControl(action);
  return `${way}<button type="button" class="btn among" aria-haspopup="menu">${amongLabel(action)}${icon('down')}</button>`;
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

/** The columns of a menu for adding a condition or an action. What is used already is greyed out. */
export const addMenu = (columns, used, nameOf, add) =>
  columns
    .map((column) =>
      column
        .filter(([, keys]) => keys.length)
        .map(([heading, keys]) => ({
          heading,
          items: keys.map((key) => ({ key, label: nameOf(key), disabled: used.includes(key), act: () => add(key) })),
        })),
    )
    .filter((column) => column.length);

/**
 * The list of actions in the editor of a hotkey or an item of the tray menu (where). actions is changed in place.
 * html: the list; click and change: what happened in it, false if it wasn't for this. refresh shows the editor anew.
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
    const { usual, advanced } = actionMenu(where);
    const used = actions.map((a) => a.t);
    const added = (t) => {
      const action = { t };
      actions.push(withHow(action, 0, waysOf(action)));
      refresh();
    };
    menu(button, addMenu(usual, used, menuName, added), undefined, addMenu(advanced, used, menuName, added));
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
    html: () =>
      actions.map((a) => part(setting(a.t).name, howControls(a, waysOf(a)))).join('') +
      '<button class="btn" data-add aria-haspopup="menu">Add action</button>',
    click(button) {
      if (button.matches('[data-add]')) return add(button);
      const place = at(button);
      if (place < 0) return false;
      if (button.matches('.among')) return chooseAmong(button, actions[place]);
      if (button.matches('.ic')) actions.splice(place, 1);
      else actions[place].v = readValue(actions[place], button.dataset.v);
      refresh();
    },
    change(target) {
      const place = at(target);
      if (place < 0) return false;
      const action = actions[place];
      if (target.dataset.part === 'how') actions[place] = withHow(action, +target.value, waysOf(action));
      else action.v = isStep(action.how) ? readStep(action, target.value) : readValue(action, target.value);
      refresh();
    },
  };
}
