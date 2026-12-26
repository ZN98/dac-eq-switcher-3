/* The app's state as it was last sent, and the names of what the DAC can be set to.
   S.v has the DAC's settings as numbers; what each one means is listed in Dx1.cs and Dx5.cs. */

export const S = { v: {} };

export const NO_EQ = 'No EQ';

/** What a press of the knob can do, as [value, name]. The two for the DAC's own PEQ have the highest values. */
export const KNOB_ACTIONS = [
  'Switch input',
  'Screen brightness',
  'PCM filter',
  'Select output',
  'Headphone gain',
  'Recall scene',
  'What the screen shows',
  'Volume link',
  'What the knob adjusts',
  'Screen off',
  'Mute',
  'Play / pause',
  'Previous track',
  'Next track',
].map((name, i) => [i, name]);
KNOB_ACTIONS.push([15, 'Local PEQ'], [16, 'PEQ output routing'], [14, 'Nothing']);

/** The two for the DAC's own PEQ do nothing while Equalizer APO is used: the DAC's is then turned off again right away. */
export const idleKnob = (value) => value > 14 && !S.localPeq;

/** Whether an EQ changes what is heard. Equalizer APO only gets the sound that comes from the PC, which is the first input. */
export const eqWorks = () => S.localPeq || (S.eq !== NO_EQ && !S.v.input);

/** Names as [value, name], numbered unless they have their values already. */
export const numbered = (names) => names.map((name, i) => (Array.isArray(name) ? name : [i, name]));

/* The choices of the DX1 II's other settings. press: what a press of the knob can do. */
export const DX1_OPTIONS = {
  peqRoute: ['Analog', 'Optical', 'Both'],
  optMode: ['Mode 1', 'Mode 2'],
  target: ['Line out / headphones', 'Optical'],
  show: ['Volume', 'Sample rate'],
  off: ['5 s', '10 s', '30 s', '60 s', 'Never'],
  standby: ['1 min', '5 min', '10 min', 'Never'],
  press: KNOB_ACTIONS,
  arrow: ['Input', 'Track'],
  rmute: ['Mute', 'Play/pause on USB, mute on optical'],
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
  link: (v) => !both(v) || v.fixed,
  target: (v) => !both(v) || v.fixed || v.link,
};

/* Balance in dB: to the left below 0, to the right above. */
export const MOST_BALANCE = 9.5;
export const balanceName = (db) => (db ? `${db < 0 ? 'L' : 'R'} ${Math.abs(db).toFixed(1)} dB` : 'Center');

export const hasMic = () => S.micMute != null && !(isDx1() && S.v.input === 1);
