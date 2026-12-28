/* Hotkeys: when a key is pressed, do these things. The app runs them; this is the list. */

import { sayHtml, withNotify } from './actions.js';
import { $, confirm, emptyHtml, esc, fill, icon, menu, pointer } from './dom.js';
import { REFUSED, editHotkey, setUpHotkeyEditor } from './hotkeyEditor.js';
import { send } from './host.js';
import { caps } from './keys.js';
import { S } from './state.js';

const change = (hotkeys) => send('hotkeys', { hotkeys });

const list = $('#hotkeys');

const rowHtml = (hotkey, i) => `<div class="rule hotkey${hotkey.on ? '' : ' no'}" data-i="${i}">
  <button class="open" aria-label="Edit hotkey: ${esc(hotkey.names.join(' '))}"></button>
  <div class="who"><div>${caps(hotkey.names)}</div>${hotkey.refused ? `<span class="problem">${REFUSED}</span>` : ''}</div>
  <div class="say">${sayHtml(withNotify(hotkey))}</div>
  <button class="ic more" aria-label="More for ${esc(hotkey.names.join(' '))}" aria-haspopup="menu">${icon('more')}</button>
  <input type="checkbox" class="sw" aria-label="Hotkey on"${hotkey.on ? ' checked' : ''}></div>`;

export function render() {
  fill(
    list,
    S.hotkeys.map(rowHtml).join('') ||
      emptyHtml('No hotkeys', 'Create one to control the DAC, the EAPO profile or the Local PEQ profile from the keyboard.', 'New hotkey'),
  );
}

async function remove(i) {
  const sure = await confirm(`Delete the hotkey ${S.hotkeys[i].names.join(' + ')}?`, '', 'Delete');
  if (sure) change(S.hotkeys.toSpliced(i, 1));
  return sure;
}

const more = (opener, i) =>
  menu(opener, [
    { label: 'Edit', act: () => edit(i) },
    { label: 'Delete', act: () => remove(i) },
  ]);

const edit = (i) => editHotkey(i, { change, remove });

export function setUp() {
  setUpHotkeyEditor();
  const which = (e) => +e.target.closest('.hotkey')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('[data-new]')) return edit(0);
    if (e.target.closest('.open, .lost')) edit(which(e));
    else if (e.target.closest('.more')) more(e.target.closest('.more'), which(e));
    else if (e.target.closest('.sw')) change(S.hotkeys.with(which(e), { ...S.hotkeys[which(e)], on: e.target.checked }));
  };
  list.oncontextmenu = (e) => {
    e.preventDefault();
    if (S.hotkeys[which(e)]) more(pointer(e), which(e));
  };
  $('#newHotkey').onclick = () => edit(S.hotkeys.length);
}
