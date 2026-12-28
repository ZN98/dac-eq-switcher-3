/* The editor of a hotkey: its keys, and what they do. Nothing changes until it is saved. */

import { actionEditor, splitNotify, unchosen, withNotify } from './actions.js';
import { $, deleteButton, editorButtons, editorTitle, openEditor, tellMissing } from './dom.js';
import { call } from './host.js';
import { caps, record } from './keys.js';
import { S } from './state.js';

export const REFUSED = 'Used by Windows or another program';
const NONE = { key: 0, mods: 0, names: [] };
const dialog = $('#hotkeyDialog');

let hotkey = null; // being edited
let place = 0; // in the list
let isNew = false;
let host = null; // what the list does: change(hotkeys) and remove(place)
let actions = null; // the editor of what it does
let keysProblem = null; // why its keys can't be used
let stop = null; // stops waiting for keys, while it does

/** Opens a hotkey, or a new one if there is none at that place. */
export function editHotkey(at, list) {
  place = at;
  host = list;
  isNew = !S.hotkeys[at];
  hotkey = isNew ? { ...NONE, on: true, do: [] } : structuredClone(S.hotkeys[at]);
  hotkey.do = withNotify(hotkey);
  keysProblem = hotkey.refused ? REFUSED : null;
  actions = actionEditor('hotkeys', hotkey.do, dialog, refresh);
  refresh();
  openEditor(dialog);
  if (isNew) chooseKeys();
}

/* ---- what it shows ---- */
function refresh() {
  const scrolled = $('[data-list=do]', dialog)?.scrollTop ?? 0;
  dialog.innerHTML =
    editorTitle(`<h2>${isNew ? 'New hotkey' : 'Edit hotkey'}</h2>`) +
    '<div class="sides"><section><h2>When pressed</h2><div class="part"><span>Keys</span><div><button id="keys"></button></div></div></section>' +
    `<section data-list="do"><h2>Do this</h2>${actions.html()}</section></div><div class="strip">${isNew ? '' : deleteButton}</div>`;
  $('[data-list=do]', dialog).scrollTop = scrolled;
  check();
}

const showKeys = (html) => ($('#keys', dialog).innerHTML = html);

/** Its keys, whether they can be used, and whether it can be saved. */
function check() {
  const does = hotkey.do.some(({ t }) => t !== 'notify');
  const { key, mods } = S.hotkeys[place] ?? NONE;
  const sameKeys = hotkey.key === key && hotkey.mods === mods;
  if (keysProblem && !stop) tellMissing(dialog, keysProblem, true);
  else tellMissing(dialog, !hotkey.key ? 'Press the keys' : does ? unchosen(hotkey.do) : 'Add an action');
  if (stop) $('.main', dialog).disabled = true;
  else if (keysProblem && sameKeys && does) $('.main', dialog).disabled = false; // the rest of it can still be changed
  $('.part', dialog).classList.toggle('bad', !stop && !!keysProblem);
  $('#keys', dialog).classList.toggle('waiting', !!stop);
  if (!stop) showKeys(caps(hotkey.names) || 'Choose');
}

/* ---- what the user does ---- */
function chooseKeys() {
  const before = keysProblem;
  const showHeld = (names) => showKeys(names.length ? caps(names) + '…' : 'Press the keys');
  keysProblem = null;
  stop = record(showHeld, async (keys) => {
    stop = null;
    dialog.focus(); // or what had it gets a ring, as keys were pressed
    if (keys) await takeKeys(keys);
    else keysProblem = before;
    check();
  });
  check();
}

async function takeKeys(keys) {
  const edited = hotkey;
  const { names, problem } = await call('keys.check', { ...keys, at: place });
  Object.assign(edited, keys, { names });
  if (edited === hotkey) keysProblem = problem;
}

function save() {
  const ready = { ...hotkey, ...splitNotify(hotkey.do) };
  host.change(isNew ? [...S.hotkeys, ready] : S.hotkeys.with(place, ready));
  dialog.close();
}

export function setUpHotkeyEditor() {
  editorButtons(dialog, {
    save,
    remove: () => host.remove(place),
    other: (button) => (button.matches('#keys') ? chooseKeys() : actions.click(button)),
  });
  dialog.onchange = ({ target }) => actions.change(target);
  dialog.onclose = () => stop?.();
}
