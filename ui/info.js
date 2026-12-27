/* What each setting does, for the (i) beside it, and while it is greyed out also when it is available. By the setting's name. */

const DOES = {
  scenes: 'Stores the Input, Output and Volume settings in the DAC. TOPPING only supports these settings in a local scene.',
  input: 'Selects the audio source.',
  optMode: 'Receiver mode of the optical input. Change the mode if the source is not received correctly.',
  mask: 'Selects the active outputs. Multiple outputs can be active at the same time.',
  gain: 'Gain of the headphone amplifier.',
  filter: 'Reconstruction filter applied to PCM audio during digital-to-analog conversion.',
  peq: 'Selects the Local PEQ profile applied by the DAC.',
  peqRoute: 'Selects the outputs that Local PEQ is applied to.',
  fixed: 'Fixes the line out and optical level at 0dB, for use with an external volume control. Disables the headphone output.',
  vol: 'Volume level of line out and headphone output.',
  optVol: 'Volume level of optical output.',
  bal: 'Left/right channel balance of line out and headphone output.',
  optBal: 'Left/right channel balance of optical output.',
  micVol: 'Input level of the microphone.',
  link: 'Adjusts both volumes together and maintains the offset between them.',
  bright: "Brightness of the DAC's screen.",
  show: "Selects the information shown on the DAC's screen.",
  off: 'Period of inactivity before the screen turns off.',
  standby: 'Period without an input signal before the DAC enters standby.',
  target: 'Selects the volume adjusted by the knob, the remote control and Home.',
  k1: 'Function assigned to a single press of the knob.',
  k2: 'Function assigned to a double press of the knob.',
  cycle: 'Selects the options included when cycling with the knob or remote control.',
  remote: 'Enables or disables the remote control.',
  arrow: 'Function assigned to the ◀ ▶ keys: input selection or track navigation.',
  rmute: 'Function assigned to the mute key.',
};

const TWO_VOLUMES = 'optical is selected together with line out or headphones';
const NEEDS = {
  mask: 'The headphone output is not available while line out / optical fixed 0dB is on.',
  gain: 'Available when headphones are selected as an output.',
  peq: 'Available when EQ mode in App settings is Local PEQ.',
  peqRoute: 'Available when EQ mode in App settings is Local PEQ and a Local PEQ profile is selected.',
  vol: 'Available when line out or headphones are selected as an output and fixed 0dB is off.',
  optVol: 'Available when fixed 0dB is off.',
  fixed: 'Available when line out or optical is selected as an output.',
  link: `Available when ${TWO_VOLUMES}, and fixed 0dB is off.`,
  target: `Available when ${TWO_VOLUMES}, the volumes are not linked and fixed 0dB is off.`,
  arrow: 'Available when remote control is on.',
  rmute: 'Available when remote control is on.',
  micVol: 'Available with the USB input.',
};

/* On App settings, only where the name doesn't say enough. */
const APP_DOES = {
  localPeq:
    'Selects where the EQ is processed: in Windows by Equalizer APO, or in the DAC by Local PEQ. Only one can be active.\nEqualizer APO requires the USB input. Local PEQ supports sample rates up to 192kHz.',
  'apo.selector': 'Opens the Equalizer APO utility for selecting the devices it is installed on.',
  repair: 'Reinstalls Equalizer APO on the DAC if Windows removes it.',
  'dac.reset': 'Resets the DAC to factory defaults.',
  notify: 'Enables the notification types selected below.',
  'notice.apo': 'Notifies you when Equalizer APO is not working.',
};
const APP_NEEDS = {
  'apo.selector': 'Available when EQ mode is Equalizer APO.',
  repair: 'Available when EQ mode is Equalizer APO.',
  'dac.reset': 'Available when the DAC is connected.',
  'notice.apo': 'Available when EQ mode is Equalizer APO.',
};

/** The settings with an (i) on DAC settings, and on App settings. */
export const EXPLAINED = Object.keys(DOES);
export const APP_EXPLAINED = Object.keys(APP_DOES);
/** idle: it is greyed out. */
export const infoOf = (key, idle) => {
  const does = DOES[key] ?? APP_DOES[key];
  const needs = NEEDS[key] ?? APP_NEEDS[key];
  return idle && needs ? `${does}\n${needs}` : does;
};
