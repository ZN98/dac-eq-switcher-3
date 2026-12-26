/* Hotkeys: when a key is pressed, do these things. The app runs them; this is the list and the editor. */

import {
  actionMenu,
  addMenu,
  amongLabel,
  amongMenu,
  describe,
  hotkeyControls,
  menuName,
  newHotkeyAction,
  part,
  readStep,
  readValue,
  setting,
  withHow,
} from './actions.js';
import { $, $$, confirm, esc, fill, menu, pointer } from './dom.js';
import { call, send } from './host.js';
import { S } from './state.js';

const NONE = { key: 0, mods: 0, names: [] };
const change = (hotkeys) => send('hotkeys', { hotkeys });
const caps = (names) => names.map((name) => `<kbd>${esc(name)}</kbd>`).join('');

/* ---- the list ---- */
const list = $('#hotkeys');

const rowHtml = (hotkey, i) => `<div class="rule hotkey${hotkey.on ? '' : ' no'}" data-i="${i}">
  <button class="open" aria-label="Edit hotkey: ${esc(hotkey.names.join(' '))}"></button>
  <div class="who"><div>${caps(hotkey.names)}</div>${hotkey.refused ? '<span class="problem">Used by Windows or another program</span>' : ''}</div>
  <svg class="i arrow"><use href="#i-to"/></svg><div class="say">${hotkey.do.map((a) => `<span>${esc(describe(a))}</span>`).join('')}</div>
  <input type="checkbox" class="sw" aria-label="Hotkey on"${hotkey.on ? ' checked' : ''}></div>`;

export function render() {
  fill(list, S.hotkeys.map(rowHtml).join(''));
}

async function remove(i) {
  const sure = await confirm('Delete this hotkey?', '', 'Delete');
  if (sure) change(S.hotkeys.toSpliced(i, 1));
  return sure;
}

export function setUp() {
  const which = (e) => +e.target.closest('.hotkey')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('.open')) edit(which(e));
    else if (e.target.closest('.sw')) change(S.hotkeys.with(which(e), { ...S.hotkeys[which(e)], on: e.target.checked }));
  };
  list.oncontextmenu = (e) => {
    e.preventDefault();
    const i = which(e);
    if (!S.hotkeys[i]) return;
    menu(pointer(e), [
      { label: 'Edit', act: () => edit(i) },
      { label: 'Delete', act: () => remove(i) },
    ]);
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
  const dialog = $('#hotkeyDialog');
  let keysProblem = null;
  let stop = null; // while keys are being chosen

  const save = (hotkeys) => {
    change(hotkeys);
    dialog.close();
  };

  const showKeys = (html, below) => {
    $('#keys', dialog).innerHTML =
      `<b>${html}</b><span class="${keysProblem ? 'problem' : ''}" role="status">${keysProblem ?? below}</span>`;
  };
  const showHeld = (names) => showKeys(names.length ? caps(names) + '…' : 'Press your keys now', 'Esc to cancel');

  function showState() {
    const missing = !hotkey.key || !hotkey.do.length;
    $('.main', dialog).disabled = missing || !!keysProblem || !!stop;
    $('.sides', dialog).classList.toggle('waiting', !!stop);
    if (!stop) showKeys(caps(hotkey.names) || 'No keys yet', hotkey.key ? 'Click to change' : 'Click to choose');
  }

  function choose() {
    const before = keysProblem;
    keysProblem = null;
    stop = record(showHeld, async (keys) => {
      stop = null;
      if (keys) {
        const { names, problem } = await call('keys.check', { ...keys, at: i });
        Object.assign(hotkey, keys, { names });
        keysProblem = problem;
      } else keysProblem = before;
      showState();
    });
    showState();
  }

  function addAction(button) {
    const { usual, advanced } = actionMenu('hotkeys');
    const used = hotkey.do.map((a) => a.t);
    const add = (t) => {
      hotkey.do.push(newHotkeyAction(t));
      refresh();
    };
    menu(button, addMenu(usual, used, menuName, add), undefined, addMenu(advanced, used, menuName, add));
  }

  // the ticks change only the button's own words
  function chooseAmong(button, action) {
    const showLabel = () => (button.firstChild.textContent = amongLabel(action));
    menu(
      button,
      amongMenu(action, showLabel, () => chooseAmong(button, action)),
    );
  }

  function refresh() {
    const scrolled = $('[data-list=do]', dialog)?.scrollTop ?? 0;
    dialog.innerHTML =
      `<h2 class="title">${isNew ? 'New hotkey' : 'Hotkey'}</h2><div class="sides"><section><h2>When pressed</h2><button id="keys"></button></section>` +
      `<section data-list="do"><h2>Do this</h2>${hotkey.do.map((a) => part(setting(a.t).name, hotkeyControls(a))).join('')}` +
      '<button class="btn" data-add aria-haspopup="menu">Add action</button>' +
      `</section></div><div class="foot row">${isNew ? '' : '<button class="btn" data-delete>Delete</button>'}<span class="push"></span>` +
      '<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>';
    $('[data-list=do]', dialog).scrollTop = scrolled;
    showState();
  }

  const placeOf = (element) => $$('.part', dialog).indexOf(element.closest('.part'));

  dialog.onclick = async ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('#keys')) return choose();
    if (button.matches('[data-cancel]')) return dialog.close();
    if (button.matches('.main')) return save(isNew ? [...S.hotkeys, hotkey] : S.hotkeys.with(i, hotkey));
    if (button.matches('[data-delete]')) return (await remove(i)) && dialog.close();
    if (button.matches('[data-add]')) return addAction(button);
    const at = placeOf(button);
    const action = hotkey.do[at];
    if (button.matches('.among')) return chooseAmong(button, action);
    if (button.matches('.ic')) hotkey.do.splice(at, 1);
    else action.v = readValue(action, button.dataset.v);
    refresh();
  };

  dialog.onchange = ({ target }) => {
    const at = placeOf(target);
    const action = hotkey.do[at];
    if (target.dataset.part === 'how') hotkey.do[at] = withHow(action, +target.value);
    else if (action.how === 'up' || action.how === 'down') action.v = readStep(action, target.value);
    else action.v = readValue(action, target.value);
    refresh();
  };

  dialog.onclose = () => stop?.();
  refresh();
  dialog.autofocus = true;
  dialog.showModal();
  if (isNew) choose();
}
