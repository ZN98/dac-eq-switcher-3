/* Volumes: the steps the DAC has, and setting them. And which outputs play. */

import { note } from './dom.js';
import { send } from './host.js';
import { S } from './state.js';

/** The nearest volume the DAC has: whole dB up to -10, half dB above. */
export const snap = (db) => Math.max(-99, Math.min(0, db <= -10 ? Math.round(db) : Math.round(db * 2) / 2));

/** The next volume up or down. */
export const step = (db, up) => snap(up ? db + (db < -10 ? 1 : 0.5) : db - (db > -10 ? 0.5 : 1));

/** Sets the DX1 II's outputs, a sum of bits. */
export function setOutputs(mask) {
  if (mask) send('set', { key: 'mask', value: mask });
  else note('One output has to stay on');
}

/* What the app says while a volume is being changed can be from a moment before, so until it has caught up the volume that
   was set is shown. */
const CATCH_UP_MS = 300;
const set = {}; // by setting: { value, said: what the app said meanwhile, timer }

/** Sets a volume, or as much as a rule's limit allows. Returns what it is now. */
export function setVolume(key, db) {
  const value = Math.min(snap(db), key === 'vol' ? (S.cap ?? 0) : 0);
  send('set', { key, value });
  const said = set[key]?.said ?? S.v[key];
  clearTimeout(set[key]?.timer);
  set[key] = { value, said, timer: setTimeout(caughtUp, CATCH_UP_MS, key) };
  S.v[key] = value;
  return value;
}

/** Keeps the volumes that were just set in a new state. */
export function keepVolumes() {
  for (const key in set) {
    set[key].said = S.v[key];
    S.v[key] = set[key].value;
  }
}

let again = () => {};
/** show: shows the state again. */
export const onCaughtUp = (show) => (again = show);

function caughtUp(key) {
  const { value, said } = set[key];
  delete set[key];
  S.v[key] = said;
  if (said !== value) again();
}
