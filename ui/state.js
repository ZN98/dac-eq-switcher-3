/* The app's state as it was last sent, and the names of what the DAC can be set to.
   S.v has the DAC's settings as numbers; what each one means is listed in Dx1.cs and Dx5.cs. */

export const S = { v: {} };

export const NO_EQ = 'No EQ';

export const FILTERS = [
  'Minimum phase',
  'Linear phase fast (apodizing)',
  'Linear phase fast',
  'Linear phase fast (low ripple)',
  'Linear phase slow',
  'Minimum phase fast',
  'Minimum phase slow',
  'Minimum phase slow (low dispersion)',
].map((name, i) => `F-${i + 1} ${name}`);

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
  'Nothing',
];

/* The choices of the DX1 II's other settings. press: what a press of the knob can do. */
export const DX1_OPTIONS = {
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
export const SINGLE_OUTPUTS = [
  [LINE, 'Line out'],
  [PHONES, 'Headphones'],
  [OPTICAL, 'Optical'],
];
const OUTPUTS = [
  ...SINGLE_OUTPUTS,
  [LINE + PHONES, 'Line out + Headphones'],
  [LINE + OPTICAL, 'Line out + Optical'],
  [PHONES + OPTICAL, 'Headphones + Optical'],
  [LINE + PHONES + OPTICAL, 'Line out + Headphones + Optical'],
];

export const isDx1 = () => S.dac.kind === 'dx1';

/* The DX5 II's settings come from the app as a table. */
const options = (key) => S.dac.settings.find((s) => s.key === key).options;

export const outputKey = () => (isDx1() ? 'mask' : 'out');

/** Every output that can be chosen, as [value, name]. Fixed 0 dB leaves headphones out. */
export const outputs = (fixed) =>
  isDx1() ? OUTPUTS.filter(([bits]) => !fixed || !(bits & PHONES)) : options('out').map((name, i) => [i, name]);

export const inputs = () => (isDx1() ? ['USB', 'Optical'] : options('input'));
export const filters = () => (isDx1() ? FILTERS : options('filter'));

/* Which settings do nothing at the moment. v: the DAC's settings. */
const both = (v) => (v.mask & (LINE | PHONES)) !== 0 && (v.mask & OPTICAL) !== 0;
export const idle = {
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
