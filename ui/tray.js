/* The menu of the tray icon: its editor, which App settings opens. The items are on the left, and what the chosen one does is on
   the right. Nothing changes until it is saved. */

import { actionEditor, describe, say, unchosen } from './actions.js';
import { $, deleteButton, esc, icon, openEditor, sortable, tellMissing } from './dom.js';
import { send } from './host.js';
import { S } from './state.js';

const MAX_NAME = 40;
const dialog = $('#trayDialog');

let items = []; // being edited
let chosen = null; // one of them
let own = new Set(); // the ones with a name from the user
let editor = null; // of what the chosen one does

/** What an item is called unless the user gives it a name. A switch shows whether it is on by a tick. */
const nameFor = (actions) =>
  actions
    .map((a) => (a.how === 'choose' || a.how === 'toggle' ? say(a)[0] : describe(a)))
    .join(', ')
    .slice(0, MAX_NAME);

const nameOf = (item) => item.name.trim() || 'New item';

/** Opens the editor. */
export function editTray() {
  items = structuredClone(S.tray);
  own = new Set(items.filter((item) => item.name !== nameFor(item.do)));
  choose(items[0]);
  openEditor(dialog);
}

function choose(item) {
  chosen = item ?? null;
  editor = item && actionEditor('tray', item.do, dialog, refresh);
  refresh();
}

function add() {
  const item = { name: '', do: [] };
  items.push(item);
  choose(item);
  $('.items', dialog).lastElementChild.scrollIntoView({ block: 'nearest' });
}

function remove() {
  const at = items.indexOf(chosen);
  items.splice(at, 1);
  choose(items[at] ?? items.at(-1));
}

const itemHtml = (item, i) => `<div class="item${item === chosen ? ' on' : ''}" data-i="${i}">
  <button class="grip" aria-label="Move item, position ${i + 1}"><span>${i + 1}</span>${icon('grip')}</button>
  <button class="pick-item" aria-pressed="${item === chosen}">${esc(nameOf(item))}</button></div>`;

const chosenHtml = () =>
  `<h2>Item</h2><label class="named">Name<input type="text" maxlength="${MAX_NAME}" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(chosen.name)}"></label>` +
  `<h2>Do this</h2>${editor.html()}`;

function check() {
  const without = items.find((item) => !item.do.length);
  const open = items.find((item) => unchosen(item.do));
  if (!without && open) return tellMissing(dialog, unchosen(open.do) + (open === chosen ? '' : ` for ${nameOf(open)}`));
  tellMissing(dialog, without && (without === chosen ? 'Add an action' : `Add an action to ${nameOf(without)}`));
}

function refresh() {
  for (const item of items) if (!own.has(item)) item.name = nameFor(item.do);
  const lists = ['.items', '[data-list=do]'];
  const scrolled = lists.map((list) => $(list, dialog)?.scrollTop ?? 0);
  dialog.innerHTML =
    '<div class="title"><h2>Tray icon menu</h2><span class="problem" role="status"></span>' +
    '<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>' +
    `<div class="sides"><section><h2>Items</h2><div class="items">${items.map(itemHtml).join('')}</div>` +
    `<button class="adds" id="newItem">${icon('plus')}Add item</button></section>` +
    `<section data-list="do">${chosen ? chosenHtml() : ''}</section></div><div class="strip">${chosen ? deleteButton : ''}</div>`;
  lists.forEach((list, i) => ($(list, dialog).scrollTop = scrolled[i]));
  check();
}

export function setUpTray() {
  dialog.onclick = ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('[data-cancel]')) return dialog.close();
    if (button.matches('.main')) {
      send('tray', { items: items.map((item) => ({ ...item, name: item.name.trim() })) });
      return dialog.close();
    }
    if (button.matches('#newItem')) return add();
    if (button.matches('.pick-item')) return choose(items[button.parentNode.dataset.i]);
    if (button.matches('[data-delete]')) return remove();
    if (!button.matches('.grip')) editor.click(button);
  };
  dialog.oninput = ({ target }) => {
    if (!target.matches('.named input')) return;
    chosen.name = target.value;
    if (target.value.trim() && target.value !== nameFor(chosen.do)) own.add(chosen);
    else own.delete(chosen);
    $('.item.on .pick-item', dialog).textContent = nameOf(chosen);
  };
  dialog.onchange = ({ target }) => {
    if (!target.matches('.named input')) return editor.change(target);
    if (!own.has(chosen)) refresh(); // without a name it gets its own again
  };
  sortable(dialog, '.item', (order) => {
    items = order.map((i) => items[i]);
    refresh();
  });
}
