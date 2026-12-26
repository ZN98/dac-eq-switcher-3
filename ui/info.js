/* What the settings on DAC settings do, for the (i) beside each one. By the setting's name; facts are from the DX1 II's manual. */

export const INFO = {
  scenes: 'Stores the input, output, volume, gain and filter as C1, C2 or C3. Recall one on Home, with the remote or with a hotkey.',
  input: 'Where the DAC gets its sound from.',
  optMode: "Try the other mode if a device on the optical input doesn't play properly. DSD over optical needs Mode 2.",
  mask: 'Which outputs play. More than one can be on.',
  gain: 'How loud headphones can get. Use High if they are too quiet on Low.',
  filter: 'How the DAC smooths digital sound into analog. The differences are subtle.',
  fixed: 'Line out and optical play at full volume, and headphones are off. For an amplifier or speakers with their own volume control.',
  vol: 'The volume of line out and headphones. The DAC remembers one for each.',
  optVol: 'The volume of the optical output.',
  link: 'Both volumes move together and stay the same distance apart. Only when optical and another output are on.',
  bright: "How bright the DAC's screen is.",
  show: "What the DAC's screen always shows. The other one appears for a moment when it changes.",
  off: "Turns the DAC's screen off after this long. The knob, the remote or changing a setting turns it on again.",
  standby:
    'The DAC goes to sleep after this long without a signal and wakes when there is one. A PC usually keeps sending a signal while paused.',
  target: 'Which volume the knob and the remote change.',
  k1: 'What pressing the knob once does.',
  k2: 'What pressing the knob twice does.',
  cycle: 'What the knob and the remote go through when they switch output, filter or scene.',
  remote: 'Whether the DAC responds to its remote.',
  arrow: 'What the ◀ ▶ keys on the remote do. Changing track only works on USB.',
  rmute: "What the remote's mute key does.",
};
