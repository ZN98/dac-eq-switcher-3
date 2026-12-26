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

/** Sets a volume, or as much as a rule's limit allows. Returns what it is now. */
export function setVolume(key, db) {
  const value = Math.min(snap(db), key === 'vol' ? (S.cap ?? 0) : 0);
  send('set', { key, value });
  return value;
}
