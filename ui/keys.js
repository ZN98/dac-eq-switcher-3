/* Choosing the keys of a hotkey by pressing them. */

import { esc } from './dom.js';
import { send } from './host.js';

export const caps = (names) => names.map((name) => `<kbd>${esc(name)}</kbd>`).join('');

const MODIFIERS = { Control: 2, Alt: 1, Shift: 4, Meta: 8, AltGraph: 3 };
const modifiersOf = (e) => (e.ctrlKey ? 2 : 0) | (e.altKey ? 1 : 0) | (e.shiftKey ? 4 : 0) | (e.metaKey ? 8 : 0);
const modifierNames = (mods) => [mods & 2 && 'Ctrl', mods & 1 && 'Alt', mods & 4 && 'Shift', mods & 8 && 'Win'].filter(Boolean);
const PRINT_SCREEN = 44; // the only key that is heard of just when it is let go

/** Waits for a key. show gets the names of what is held so far; done gets the key and its modifiers, or nothing. Returns how to stop. */
export function record(show, done) {
  const finish = (keys) => {
    for (const event of ['keydown', 'keyup']) removeEventListener(event, listen, true);
    removeEventListener('pointerdown', stop, true);
    removeEventListener('blur', stop);
    send('keys.record', { value: false });
    done(keys);
  };
  const stop = () => finish();
  const listen = (e) => {
    e.preventDefault();
    e.stopPropagation();
    const mods = modifiersOf(e);
    if (e.key === 'Escape' && !mods) return e.type === 'keydown' && stop();
    if (e.key in MODIFIERS) return show(modifierNames(mods));
    if (e.type === 'keydown' ? !e.repeat && e.keyCode : e.keyCode === PRINT_SCREEN) finish({ key: e.keyCode, mods });
  };
  for (const event of ['keydown', 'keyup']) addEventListener(event, listen, true);
  addEventListener('pointerdown', stop, true);
  addEventListener('blur', stop);
  send('keys.record', { value: true });
  show([]);
  return stop;
}
