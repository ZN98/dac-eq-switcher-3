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
  'Knob controls',
  'Screen off',
  'Mute',
  'Play / pause',
  'Previous track',
  'Next track',
  'Nothing',
];

/* On the DX1 II an output is a sum of bits, so that several can be on. */
export const LINE = 1;
export const PHONES = 2;
export const OPTICAL = 4;
const OUTPUTS = [
  [LINE, 'Line out'],
  [PHONES, 'Headphones'],
  [OPTICAL, 'Optical'],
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

export const outputName = (value) => outputs().find(([v]) => v === value)?.[1] ?? '';
export const inputs = () => (isDx1() ? ['USB', 'Optical'] : options('input'));
export const filters = () => (isDx1() ? FILTERS : options('filter'));

/* Which settings do nothing at the moment. v: the DAC's settings or a scene's. */
const both = (v) => (v.mask & (LINE | PHONES)) !== 0 && (v.mask & OPTICAL) !== 0;
export const idle = {
  gain: (v) => isDx1() && !(v.mask & PHONES),
  vol: (v) => v.fixed || !(v.mask & (LINE | PHONES)),
  optVol: (v) => v.fixed,
  link: (v) => !both(v) || v.fixed,
  target: (v) => !both(v) || v.fixed || v.link,
};

export const hasMic = () => S.mic >= 0 && !(isDx1() && S.v.input === 1);

/* ---- volume ---- */
export const LOUD = -10;

/** The nearest volume the DAC has: whole dB up to -10, half dB above. */
export const snap = (db) => Math.max(-99, Math.min(0, db <= -10 ? Math.round(db) : Math.round(db * 2) / 2));

/** The next volume up or down. */
export const step = (db, up) => snap(up ? db + (db < -10 ? 1 : 0.5) : db - (db > -10 ? 0.5 : 1));

/** The most a volume can be set to now. */
export const highest = (key) => (key === 'vol' && S.cap != null ? S.cap : 0);
