/* The app's state as it was last sent, and the names of what the DAC can be set to.
   S.v has the DAC's settings as numbers; what each one means is listed in Dx1.cs and Dx5.cs. */

export const S = { v: {} };

export const NO_EQ = 'No EQ';
/** An EAPO profile's name in words: NO_EQ is only what it is stored as. */
export const eqName = (name) => (name === NO_EQ ? 'None' : name);

export const FIXED = 'Line out / optical fixed 0dB';
/** Where there is no room for it. */
export const FIXED_SHORT = 'LO/OPT fixed 0dB';
/** In the middle of a sentence. */
export const FIXED_WITHIN = 'line out / optical fixed 0dB';

/** What a press of the knob can do, as [value, name]. The two for the DAC's own PEQ have the highest values. */
export const KNOB_ACTIONS = [
  'Input',
  'Screen brightness',
  'PCM filter',
  'Output',
  'Headphone gain',
  'Recall local scene',
  'Screen shows',
  'Link LO/HP and OPT volumes',
  'Volume to control',
  'Screen off',
  'DAC mute',
  'Play / pause',
  'Previous track',
  'Next track',
].map((name, i) => [i, name]);
KNOB_ACTIONS.push([15, 'Local PEQ profile'], [16, 'Local PEQ output routing'], [14, 'Nothing']);

/** The two for the DAC's own PEQ do nothing while Equalizer APO is used: the DAC's is then turned off again right away. */
export const idleKnob = (value) => value > 14 && !S.localPeq;

/** The highest rate for Local PEQ and the optical output, by TOPPING's manual. */
export const MOST_RATE = 192000;

/** Whether an EQ changes what is heard. Equalizer APO only gets the sound that comes from the PC, which is the first input. */
export const eqWorks = () => (S.localPeq ? !(S.v.rate > MOST_RATE) : S.eq !== NO_EQ && !S.v.input);

/** One of the DAC's own EQs, with the name it was given. */
export const peqTitle = (at) => {
  const own = 'EQ' + (at + 1);
  const name = S.peqs[at].name;
  return name && name !== own ? `${own}: ${name}` : own;
};

/** Names as [value, name], numbered unless they have their values already. */
export const numbered = (names) => names.map((name, i) => (Array.isArray(name) ? name : [i, name]));

/* The choices of the DX1 II's other settings. press: what a press of the knob can do. */
export const DX1_OPTIONS = {
  peqRoute: ['Line out / headphones', 'Optical', 'Line out / headphones + optical'],
  optMode: ['Mode 1', 'Mode 2'],
  target: ['Line out / headphones', 'Optical'],
  show: ['Volume', 'Sample rate'],
  off: ['5s', '10s', '30s', '60s', 'Never'],
  standby: ['1min', '5min', '10min', 'Never'],
  press: KNOB_ACTIONS,
  arrow: ['Input', 'Track'],
  rmute: ['DAC mute', 'Play / pause on USB, DAC mute on optical'],
};

/* On the DX1 II an output is a sum of bits, so that several can be on. */
export const LINE = 1;
export const PHONES = 2;
export const OPTICAL = 4;
export const isDx1 = () => S.dac.kind === 'dx1';

export const outputKey = () => (isDx1() ? 'mask' : 'out');

/** Every output that can be chosen, as [value, name]. Fixed 0 dB leaves headphones out. */
export const outputs = (fixed) => S.dac.choices.outs.filter(([bits]) => !fixed || !(bits & PHONES));

/** The DX1 II's outputs one by one. */
export const singleOutputs = () => outputs().filter(([bits]) => [LINE, PHONES, OPTICAL].includes(bits));

/** As everywhere in the app: 44.1kHz. */
export const kiloHertz = (hz) => hz / 1000 + 'kHz';

const names = (key) => S.dac.choices[key].map(([, name]) => name);
export const inputs = () => names('input');
export const filters = () => names('filter');
export const peqs = () => names('peq');

/* Which settings do nothing at the moment. v: the DAC's settings. */
const both = (v) => (v.mask & (LINE | PHONES)) !== 0 && (v.mask & OPTICAL) !== 0;
export const idle = {
  peq: () => !S.localPeq,
  peqRoute: (v) => !S.localPeq || !v.peq,
  gain: (v) => isDx1() && !(v.mask & PHONES),
  vol: (v) => v.fixed || !(v.mask & (LINE | PHONES)),
  optVol: (v) => v.fixed,
  fixed: (v) => !v.fixed && !(v.mask & (LINE | OPTICAL)),
  link: (v) => !both(v) || v.fixed,
  target: (v) => !both(v) || v.fixed || v.link,
};

/** Why nothing that needs the DAC works. It holds for all of it: unplugged, off, or plugged in but not answering. */
export const whyAway = () => (S.dac.paused ? 'DAC Control is paused' : 'DAC not connected');

/* Balance in dB: to the left below 0, to the right above. */
export const MOST_BALANCE = 9.5;
export const balanceName = (db) => (db ? `${db < 0 ? 'L' : 'R'} ${Math.abs(db).toFixed(1)}dB` : 'Center');

export const hasMic = () => S.micMute != null && !(isDx1() && S.v.input === 1);
