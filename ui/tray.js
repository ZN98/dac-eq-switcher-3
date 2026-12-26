/* The menu of the tray icon, on Settings: what the user put in it, and the editor of an item. */

import { actionEditor, describe } from './actions.js';
import { $, confirm, esc, icon, menu, pointer, sortable } from './dom.js';
import { send } from './host.js';
import { S } from './state.js';

const MAX_NAME = 40;
const change = (items) => send('tray', { items });

/** What an item is called unless the user gives it a name. A switch shows whether it is on by a tick. */
const nameFor = (actions) =>
  actions
    .map((a) => (a.how === 'choose' || a.how === 'toggle' ? describe(a).split(':')[0] : describe(a)))
    .join(', ')
    .slice(0, MAX_NAME);

/** What an item does, without repeating its name. */
function does(item) {
  const words = item.do.map(describe).join(', ');
  if (words === item.name) return '';
  return words.startsWith(item.name + ': ') && item.do.length === 1
    ? words[item.name.length + 2].toUpperCase() + words.slice(item.name.length + 3)
    : words;
}

const rowHtml = (item, i) => `<div class="rule entry" data-i="${i}">
  <button class="open" aria-label="Edit item: ${esc(item.name)}"></button>
  <button class="grip" aria-label="Move item, position ${i + 1}">${icon('grip')}</button>
  <b>${esc(item.name)}</b><span class="muted">${esc(does(item))}</span></div>`;

export const trayHtml = () =>
  `<section class="card" id="tray"><div class="head"><h2>Right-click menu</h2><button class="btn" id="newItem">Add item</button></div>
  <div class="list">${S.tray.map(rowHtml).join('')}</div></section>`;

async function remove(i) {
  const sure = await confirm('Delete this item?', '', 'Delete');
  if (sure) change(S.tray.toSpliced(i, 1));
  return sure;
}

/** page: what trayHtml is in, which is made anew when something changes. */
export function setUpTray(page) {
  const which = (e) => +e.target.closest('.entry')?.dataset.i;
  page.addEventListener('click', (e) => {
    if (e.target.closest('.entry .open')) edit(which(e));
    else if (e.target.closest('#newItem')) edit(S.tray.length);
  });
  page.addEventListener('contextmenu', (e) => {
    const i = which(e);
    if (!S.tray[i]) return;
    e.preventDefault();
    menu(pointer(e), [
      { label: 'Edit', act: () => edit(i) },
      { label: 'Delete', act: () => remove(i) },
    ]);
  });
  sortable(page, '.entry', (order) => change(order.map((k) => S.tray[k])));
}

/** Opens an item, or a new one if there is none at that place. */
function edit(i) {
  const isNew = !S.tray[i];
  const item = isNew ? { name: '', do: [] } : structuredClone(S.tray[i]);
  let named = item.name !== nameFor(item.do); // by the user
  const dialog = $('#trayDialog');
  const editor = actionEditor('tray', item.do, dialog, () => refresh());
  const save = (items) => {
    change(items);
    dialog.close();
  };

  const check = () => ($('.main', dialog).disabled = !item.do.length || !item.name.trim());

  function refresh() {
    const scrolled = $('[data-list=do]', dialog)?.scrollTop ?? 0;
    if (!named) item.name = nameFor(item.do);
    dialog.innerHTML =
      `<div class="title"><input type="text" maxlength="${MAX_NAME}" aria-label="Name" placeholder="Name" autocomplete="off" spellcheck="false" value="${esc(item.name)}"></div>` +
      `<div class="sides"><section data-list="do"><h2>Do this</h2>${editor.html()}</section></div>` +
      `<div class="foot row">${isNew ? '' : '<button class="btn" data-delete>Delete</button>'}<span class="push"></span>` +
      '<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>';
    $('[data-list=do]', dialog).scrollTop = scrolled;
    check();
  }

  dialog.oninput = ({ target }) => {
    if (!target.matches('.title input')) return;
    item.name = target.value;
    named = !!item.name.trim();
    check();
  };
  dialog.onclick = async ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('[data-cancel]')) return dialog.close();
    if (button.matches('.main')) {
      item.name = item.name.trim();
      return save(isNew ? [...S.tray, item] : S.tray.with(i, item));
    }
    if (button.matches('[data-delete]')) return (await remove(i)) && dialog.close();
    editor.click(button);
  };
  dialog.onchange = ({ target }) => {
    if (!target.matches('.title input')) return editor.change(target);
    if (!named) refresh(); // without a name it gets its own again
  };
  refresh();
  dialog.autofocus = true;
  dialog.showModal();
}
