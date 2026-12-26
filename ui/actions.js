/* What rules and hotkeys can change. Each setting is listed once: its name, its kind and its choices. The kind decides
   how it is chosen and put in words. An action is { t: setting, v: value }; a hotkey's also has how, and among which values. */

import { esc, icon, iconButton } from './dom.js';
import { DX1_OPTIONS, NO_EQ, S, filters, inputs, isDx1, outputKey, outputs } from './state.js';
import { snap } from './volume.js';

export const numbered = (names) => names.map((name, i) => [i, name]);
const quiet = (key) => () => Math.min(-30, S.v[key] ?? -30);

/* kind: switch (1 or 0), list (one of options, as [value, name]) or db.
   start: the value it begins with, if it isn't how the DAC is set. short: its value in few words. */
const SHARED = {
  eq: {
    name: 'EQ profile',
    kind: 'list',
    options: () => [...S.eqs, NO_EQ].map((name) => [name, name]),
    start: () => (S.eq === NO_EQ && S.eqs[0]) || S.eq,
  },
  eqOn: { name: 'EQ', kind: 'switch' },
  scene: {
    name: 'Scene',
    kind: 'list',
    options: () => Array.from({ length: S.dac.scenes }, (_, i) => [i + 1, 'C' + (i + 1)]),
    start: () => 1,
  },
  outs: { name: 'Output', kind: 'list', options: () => outputs(), start: () => S.v[outputKey()] },
  input: { name: 'Input', kind: 'list', options: () => numbered(inputs()) },
  gain: { name: 'Headphone gain', kind: 'list', options: () => numbered(['Low', 'High']) },
  filter: { name: 'PCM filter', kind: 'list', options: () => numbered(filters()), short: (v) => 'F-' + (v + 1) },
  bright: { name: 'Brightness', kind: 'list', options: () => numbered(['1', '2', '3']) },
  vol: { name: 'Volume', kind: 'db', start: quiet('vol') },
  optVol: { name: 'Optical volume', kind: 'db', start: quiet('optVol') },
  cap: { name: 'Volume limit', kind: 'db', start: () => -20 },
  mute: { name: 'Mute', kind: 'switch' },
  micMute: { name: 'Microphone mute', kind: 'switch' },
  power: { name: 'DAC power', kind: 'switch' },
  remote: { name: 'Remote', kind: 'switch' },
};

const dx1List = (name, key) => ({ name, kind: 'list', options: () => numbered(DX1_OPTIONS[key]) });
const DX1 = {
  link: { name: 'Link volumes', kind: 'switch' },
  optMode: dx1List('Optical compatibility', 'optMode'),
  target: dx1List('Knob controls', 'target'),
  show: dx1List('Screen shows', 'show'),
  off: dx1List('Turn screen off after', 'off'),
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

export const RULE_ACTIONS = ['eq', 'outs', 'vol', 'gain', 'input', 'cap', 'optVol', 'mute', 'filter', 'bright', 'power', 'micMute'];

/** Everything a hotkey can change. Fixed 0 dB isn't here: pressed by mistake it would play at full volume. */
export function hotkeyActions() {
  const all = ['mute', 'vol', 'outs', 'eq', 'micMute', 'eqOn', 'input', 'scene', 'gain', 'filter', 'power', 'bright', 'remote'];
  if (isDx1()) return [...all, 'optVol', ...Object.keys(DX1)];
  return [...all, ...S.dac.settings.map((s) => s.key).filter((key) => key !== 'out' && !(key in SHARED))];
}

export function startValue(t) {
  const { kind, start } = setting(t);
  return start ? start() : kind === 'switch' ? 1 : (S.v[t] ?? 0);
}

/* ---- in words ---- */
function valueName(t, v) {
  const { kind, options, short } = setting(t);
  if (kind === 'db') return v + ' dB';
  if (kind === 'switch') return v ? 'on' : 'off';
  return short ? short(v) : (options().find(([value]) => value === v)?.[1] ?? '');
}

export function describe({ t, v, how = 'set', among }) {
  const { name, kind } = setting(t);
  const value = () => valueName(t, v);
  switch (how) {
    case 'toggle':
      return `${name}: toggle`;
    case 'next':
    case 'previous': {
      const some = among && among.length < setting(t).options().length;
      return (
        `${name}: ${how}` + (!some ? '' : among.length > 3 ? ` of ${among.length}` : ` of ${among.map((a) => valueName(t, a)).join(', ')}`)
      );
    }
    case 'up':
      return `${name}: increase by ${value()}`;
    case 'down':
      return `${name}: decrease by ${value()}`;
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
export const number = (label, v, min, max, step) =>
  `<input type="number" data-part="v" aria-label="${label}" min="${min}" max="${max}" step="${step}" value="${v}">`;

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
  if (kind === 'db') return `${number(name, v, -99, 0, 0.5)}dB`;
  if (kind === 'switch') return group(name, ['On', 'Off'], (i) => i !== v);
  return optionControl(name, options(), v);
}

/** The value that was chosen in it. raw: what the control says. */
export function readValue({ t }, raw) {
  const { kind, options } = setting(t);
  if (kind === 'db') return snap(+raw || 0);
  return kind === 'switch' ? 1 - raw : options()[raw][0];
}

/* How a key can change each kind of setting: [how, value if that is fixed, words]. */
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
  db: [
    ['up', 1, 'Increase by'],
    ['down', 1, 'Decrease by'],
    ['set', null, 'Set to'],
    ['hold', null, 'While held'],
  ],
};
// no scene to go back to when the key is let go
const hows = (t) => HOWS[setting(t).kind].filter(([how]) => !(t === 'scene' && how === 'hold'));

const isStep = (how) => how === 'up' || how === 'down';
const isMove = (how) => how === 'next' || how === 'previous';

/** What an action starts as when the user picks one of the ways a key can change its setting. */
export function withHow(action, index) {
  const { t } = action;
  const [how, fixed] = hows(t)[index];
  // a value that still makes sense stays
  const keeps = fixed === null && action.v != null && !isStep(action.how) && !isMove(action.how);
  const steps = isStep(how) && isStep(action.how);
  const next = { t, how, v: steps || keeps ? action.v : (fixed ?? startValue(t)) };
  // null goes through every EQ, also ones that are made later
  if (isMove(how))
    next.among = isMove(action.how)
      ? action.among
      : t === 'eq'
        ? null
        : setting(t)
            .options()
            .map(([value]) => value);
  return next;
}
export const newHotkeyAction = (t) => withHow({ t }, 0);

export function hotkeyControls(action) {
  const { t, how, v } = action;
  const { name, kind } = setting(t);
  const list = hows(t);
  const chosen = list.findIndex(([h, fixed]) => h === how && (kind !== 'switch' || how === 'toggle' || fixed === v));
  const way = select('how', `How ${name} changes`, numbered(list.map(([, , words]) => words)), chosen);
  if (kind === 'switch') return way;
  if (isStep(how)) return `${way}${number('Step', v, 0.5, 30, 0.5)}dB`;
  if (!isMove(how)) return way + valueControl(action);
  return `${way}<button type="button" class="btn among" aria-haspopup="menu">${amongLabel(action)}${icon('down')}</button>`;
}

export function amongLabel({ t, among }) {
  const all = setting(t).options().length;
  return !among || among.length === all ? 'All' : `${among.length} of ${all}`;
}

/** Menu entries for the values a key goes through. At least two stay ticked. */
export function amongItems(action, changed) {
  const options = setting(action.t).options();
  const values = options.map(([value]) => value);
  const every = action.t === 'eq' ? S.eqs : values;
  return options.map(([value, name]) => ({
    label: name,
    checked: (action.among ?? every).includes(value),
    act: () => {
      const now = action.among ?? every;
      const on = !now.includes(value);
      if (!on && now.length < 3) return true;
      const next = values.filter((other) => (other === value ? on : now.includes(other)));
      action.among = action.t === 'eq' && next.length === every.length && !next.includes(NO_EQ) ? null : next;
      changed();
      return on;
    },
  }));
}

export const readStep = (raw) => Math.max(0.5, Math.min(30, Math.round((+raw || 1) * 2) / 2));

/** Menu entries for adding a condition or an action: the usual ones, a line, the others. What is used already isn't offered again. */
export function addMenu(keys, usual, used, nameOf, add) {
  const entry = (key) => ({ key, label: nameOf(key), act: () => add(key) });
  const free = keys.filter((key) => !used.includes(key));
  const first = free.filter((key) => usual.includes(key)).map(entry);
  const rest = free.filter((key) => !usual.includes(key)).map(entry);
  return first.length && rest.length ? [...first, null, ...rest] : [...first, ...rest];
}
