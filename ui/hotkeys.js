/* Hotkeys: when a key is pressed, do these things. The app runs them; this is the list and the editor. */

import { actionEditor, sayHtml, splitNotify, unchosen, withNotify } from './actions.js';
import { $, confirm, deleteButton, emptyHtml, esc, fill, icon, menu, openEditor, pointer, tellMissing } from './dom.js';
import { call, send } from './host.js';
import { S } from './state.js';

const REFUSED = 'Used by Windows or another program';
const NONE = { key: 0, mods: 0, names: [] };
const change = (hotkeys) => send('hotkeys', { hotkeys });
const caps = (names) => names.map((name) => `<kbd>${esc(name)}</kbd>`).join('');

/* ---- the list ---- */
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

export function setUp() {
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

/* ---- choosing the keys ---- */
const MODIFIERS = { Control: 2, Alt: 1, Shift: 4, Meta: 8, AltGraph: 3 };
const modifiersOf = (e) => (e.ctrlKey ? 2 : 0) | (e.altKey ? 1 : 0) | (e.shiftKey ? 4 : 0) | (e.metaKey ? 8 : 0);
const modifierNames = (mods) => [mods & 2 && 'Ctrl', mods & 1 && 'Alt', mods & 4 && 'Shift', mods & 8 && 'Win'].filter(Boolean);
const PRINT_SCREEN = 44; // the only key that is heard of just when it is let go

/** Waits for a key. show gets the names of what is held so far; done gets the key and its modifiers, or nothing. Returns how to stop. */
function record(show, done) {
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

/* ---- the editor ---- */
function edit(i) {
  const isNew = !S.hotkeys[i];
  const hotkey = isNew ? { ...NONE, on: true, do: [] } : structuredClone(S.hotkeys[i]);
  hotkey.do = withNotify(hotkey);
  const dialog = $('#hotkeyDialog');
  let keysProblem = hotkey.refused ? REFUSED : null;
  const asBefore = () => hotkey.key === S.hotkeys[i]?.key && hotkey.mods === S.hotkeys[i].mods;
  let stop = null; // while keys are being chosen

  const editor = actionEditor('hotkeys', hotkey.do, dialog, () => refresh());
  const save = (hotkeys) => {
    change(hotkeys);
    dialog.close();
  };

  const showKeys = (html) => ($('#keys', dialog).innerHTML = html);
  const showHeld = (names) => showKeys(names.length ? caps(names) + '…' : 'Press the keys');

  function showState() {
    const works = hotkey.do.some(({ t }) => t !== 'notify');
    if (keysProblem && !stop) tellMissing(dialog, keysProblem, true);
    else tellMissing(dialog, !hotkey.key ? 'Press the keys' : works ? unchosen(hotkey.do) : 'Add an action');
    if (stop) $('.main', dialog).disabled = true;
    else if (keysProblem && asBefore() && works) $('.main', dialog).disabled = false;
    $('.part', dialog).classList.toggle('bad', !stop && !!keysProblem);
    $('#keys', dialog).classList.toggle('waiting', !!stop);
    if (!stop) showKeys(caps(hotkey.names) || 'Choose');
  }

  function choose() {
    const before = keysProblem;
    keysProblem = null;
    stop = record(showHeld, async (keys) => {
      stop = null;
      dialog.focus(); // or what had it gets a ring, as keys were pressed
      if (keys) {
        const { names, problem } = await call('keys.check', { ...keys, at: i });
        Object.assign(hotkey, keys, { names });
        keysProblem = problem;
      } else keysProblem = before;
      showState();
    });
    showState();
  }

  function refresh() {
    const scrolled = $('[data-list=do]', dialog)?.scrollTop ?? 0;
    dialog.innerHTML =
      `<div class="title"><h2>${isNew ? 'New hotkey' : 'Edit hotkey'}</h2><span class="problem" role="status"></span>` +
      '<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>' +
      '<div class="sides"><section><h2>When pressed</h2><div class="part"><span>Keys</span><div><button id="keys"></button></div></div></section>' +
      `<section data-list="do"><h2>Do this</h2>${editor.html()}</section></div><div class="strip">${isNew ? '' : deleteButton}</div>`;
    $('[data-list=do]', dialog).scrollTop = scrolled;
    showState();
  }

  dialog.onclick = async ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('#keys')) return choose();
    if (button.matches('[data-cancel]')) return dialog.close();
    if (button.matches('.main')) {
      const ready = { ...hotkey, ...splitNotify(hotkey.do) };
      return save(isNew ? [...S.hotkeys, ready] : S.hotkeys.with(i, ready));
    }
    if (button.matches('[data-delete]')) return (await remove(i)) && dialog.close();
    editor.click(button);
  };

  dialog.onchange = ({ target }) => editor.change(target);
  dialog.onclose = () => stop?.();
  refresh();
  openEditor(dialog);
  if (isNew) choose();
}
