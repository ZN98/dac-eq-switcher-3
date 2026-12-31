/* The app's state as it was last sent, and the names of what the DAC can be set to.
   S.v has the DAC's settings as numbers; what each one means is listed in Dx1.cs and Dx5.cs. */

export const S = { v: {} };

export const NO_EQ = 'No EQ';
/** An EAPO profile's name in words: NO_EQ is only what it is stored as. */
export const eqName = (name) => (name === NO_EQ ? 'None' : name);

/** Where there is no room for the whole name of fixed 0 dB. */
export const FIXED_SHORT = 'LO/OPT fixed 0dB';
/** In the middle of a sentence. */
export const FIXED_WITHIN = 'line out / optical fixed 0dB';

/** The two for the DAC's own PEQ do nothing while Equalizer APO is used: the DAC's is then turned off again right away. */
export const idleKnob = (value) => value > 14 && !S.localPeq;
/** The same for any setting: whether one of its options does nothing now. */
export const idleOption = (t, value) => (t === 'k1' || t === 'k2') && idleKnob(value);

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

/** What a setting is called (name), its kind (switch, list, db, percent or balance) and what a list can be, as [value, name].
    The app says it for every setting this DAC has; undefined for the others. */
export const about = (t) => S.settings[t];
export const optionsOf = (t) => about(t).options;
export const namesOf = (t) => optionsOf(t).map(([, name]) => name);

/* On the DX1 II an output is a sum of bits, so that several can be on. */
export const LINE = 1;
export const PHONES = 2;
export const OPTICAL = 4;
export const isDx1 = () => S.dac.kind === 'dx1';

export const outputKey = () => (isDx1() ? 'mask' : 'out');

/** Every output that can be chosen, as [value, name]. Fixed 0 dB leaves headphones out. */
export const outputs = (fixed) => optionsOf('outs').filter(([bits]) => !fixed || !(bits & PHONES));

/** The DX1 II's outputs one by one. */
export const singleOutputs = () => outputs().filter(([bits]) => [LINE, PHONES, OPTICAL].includes(bits));

/** As everywhere in the app: 44.1kHz. */
export const kiloHertz = (hz) => hz / 1000 + 'kHz';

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

/* What keeps the DAC away, by the name the app gives it. Anything else is not connected: unplugged, off, or not answering. */
const PROBLEMS = {
  NotSupported: ['DAC not supported', 'Not supported'],
  InUse: ['DAC in use by another program', 'In use'],
  NotAnswering: ['DAC not answering. Unplug it and plug it in again.', 'Not answering'],
  NewFirmware: ['DAC firmware not supported. Update DAC Control.', 'Not supported'],
  OldFirmware: ['DAC firmware not supported. Update it with TOPPING Home.', 'Not supported'],
};
const problem = () => PROBLEMS[S.dac.problem] ?? ['DAC not connected', 'Not connected'];

/** Why nothing that needs the DAC works. */
export const whyAway = () => (S.dac.paused ? 'DAC Control is paused' : problem()[0]);
export const awayShort = () => problem()[1];

/* Balance in dB: to the left below 0, to the right above. */
export const MOST_BALANCE = 9.5;
export const balanceName = (db) => (db ? `${db < 0 ? 'L' : 'R'} ${Math.abs(db).toFixed(1)}dB` : 'Center');

export const hasMic = () => S.micMute != null && !(isDx1() && S.v.input === 1);
