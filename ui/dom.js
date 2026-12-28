/* Small helpers for the page: finding and escaping, messages, menus and windows. */

export const $ = (selector, root = document) => root.querySelector(selector);
export const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];

export const esc = (text) => String(text).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

export const icon = (id) => `<svg class="i"><use href="#i-${id}"/></svg>`;
export const iconButton = (id, label) => `<button class="ic" aria-label="${esc(label)}">${icon(id)}</button>`;

/** Changes an element only if there is something to change. True if there was. */
export function fill(element, html) {
  if (element.filled === html) return false;
  element.filled = html;
  element.innerHTML = html;
  return true;
}

/** Gives something that is greyed out a tooltip with the reason, or takes it away. */
export function explain(element, why) {
  if (why) element.dataset.why = why;
  else delete element.dataset.why;
}

/** Marks a button as pressed or not. */
export function press(button, on) {
  button.classList.toggle('on', on);
  button.setAttribute('aria-pressed', on);
}

let noteTimer;
export function note(text) {
  $('#note').textContent = text;
  clearTimeout(noteTimer);
  noteTimer = setTimeout(() => ($('#note').textContent = ''), 2600 + 40 * text.length);
}

/** Opens a window to edit something in. Enter saves it, if it can be saved already. */
export function openEditor(dialog) {
  dialog.tabIndex = -1;
  dialog.showModal();
  const save = $('.main', dialog);
  (save.disabled ? dialog : save).focus();
}

const EDGE = 10; // what is left free at the edge of the window

/** Puts a menu below its button, or above it if there is no room. What is on the right goes along with the button's right edge. */
function place(element, opener) {
  const { left, right, top, bottom } = opener.getBoundingClientRect();
  const { offsetWidth: width, offsetHeight: height } = element;
  const wide = element.matches('.wide');
  const section = wide && opener.closest('section');
  const lowest = innerHeight - EDGE - height;
  let x = left;
  let y = bottom + 2;
  if (section) {
    // in line with the column it adds to
    const column = section.getBoundingClientRect();
    const [from, to] = [
      column.left + parseFloat(getComputedStyle(section).paddingLeft),
      column.right - parseFloat(getComputedStyle(section).paddingRight),
    ];
    x = section.matches('[data-list=do]') ? to - width : from;
    y = Math.min(y, lowest);
  } else {
    if (opener.matches?.('select:not([data-left]), .among, .ic')) x = right + 4 - width;
    if (y > lowest) y = top - 2 - height;
  }
  element.style.left = Math.max(EDGE, Math.min(x, innerWidth - EDGE - width)) + 'px';
  element.style.top = Math.max(EDGE, y) + 'px';
}

/** Closes something as soon as the mouse is pressed elsewhere or Escape is. */
function closeOutside(element, opener, onClose) {
  const close = () => {
    element.hidden = true;
    removeEventListener('pointerdown', outside, true);
    removeEventListener('keydown', escape, true);
    onClose?.();
  };
  const outside = (e) => {
    if (element.contains(e.target)) return;
    close();
    // the click that closes it must not open it again
    if (opener.contains?.(e.target)) opener.addEventListener('click', (c) => c.stopImmediatePropagation(), { once: true, capture: true });
  };
  const escape = (e) => {
    if (e.key !== 'Escape') return;
    e.preventDefault();
    e.stopPropagation();
    close();
    opener.focus?.();
  };
  addEventListener('pointerdown', outside, true);
  addEventListener('keydown', escape, true);
  return close;
}

/** Where a right-click was, as something to open a menu at. */
export const pointer = (e) => ({ getBoundingClientRect: () => ({ left: e.clientX, top: e.clientY, bottom: e.clientY }) });

const entry = (item, current) => {
  const role =
    'checked' in item
      ? `role="menuitemcheckbox" aria-checked="${item.checked}"`
      : current
        ? `role="menuitemradio" aria-checked="${item === current}"`
        : 'role="menuitem"';
  return `<button ${role} data-key="${item.key ?? ''}"${item.disabled ? ' disabled' : ''}${item.why ? ` data-why="${esc(item.why)}"` : ''}>${item.picture ?? ''}<span>${esc(item.label)}</span></button>${item.more ? `<button class="ic more" role="menuitem" aria-label="More for ${esc(item.label)}">${icon('more')}</button>` : ''}`;
};

/**
 * A menu at a button or pointer. list: items { label, act, key?, picture?, disabled?, more? (what its ⋯ does) }, or columns of { heading, items }.
 * current: the one that is chosen, for a menu that is a choice. Items with checked are ticks: the menu stays open
 * unless closes is set, and act returns whether it is ticked now. advanced: more columns, which open below when they are asked for.
 */
export function menu(opener, list, current, advanced = []) {
  const element = $('#menu');
  // a window that is open covers everything outside it
  (opener.closest?.('dialog') ?? document.body).append(element);
  const columns = Array.isArray(list[0]) ? list : [[{ items: list }]];
  const groupHtml = ({ heading, items }) =>
    (heading ? `<div role="group" aria-label="${heading}"><h3>${heading}</h3>` : '<div>') +
    items.map((item) => (item.more ? `<div class="row-more">${entry(item, current)}</div>` : entry(item, current))).join('') +
    '</div>';
  const columnsHtml = (all) => `<div class="columns">${all.map((column) => `<div>${column.map(groupHtml).join('')}</div>`).join('')}</div>`;
  element.innerHTML =
    columnsHtml(columns) + (advanced.length ? `<details><summary>Advanced${icon('down')}</summary>${columnsHtml(advanced)}</details>` : '');
  element.classList.toggle('wide', advanced.length > 0);
  element.style.setProperty('--columns', Math.max(columns.length, advanced.length));
  element.hidden = false;
  place(element, opener);
  const close = closeOutside(element, opener, () => document.body.append(element)); // out of the window again

  const items = [...columns, ...advanced].flatMap((column) => column.flatMap((group) => group.items)).filter((item) => !item.disabled);
  const buttons = $$('button:enabled:not(.more)', element);
  const more = items.filter((item) => item.more);
  $$('button.more', element).forEach((button, i) => {
    const open = (e) => {
      e.preventDefault();
      e.stopPropagation();
      close();
      more[i].more();
    };
    button.onclick = open;
    button.parentNode.oncontextmenu = open;
  });
  buttons.forEach(
    (button, i) =>
      (button.onclick = (e) => {
        e.stopPropagation(); // it isn't a click on the window
        if ('checked' in items[i] && !items[i].closes) return button.setAttribute('aria-checked', items[i].act());
        close();
        items[i].act();
      }),
  );
  if (advanced.length) {
    // it opens downwards, and only moves up as far as it has to
    $('details', element).ontoggle = () => {
      const { top, bottom } = element.getBoundingClientRect();
      if (bottom > innerHeight - EDGE) element.style.top = Math.max(EDGE, top - (bottom - innerHeight + EDGE)) + 'px';
    };
  }
  element.onkeydown = (e) => {
    const shown = $$('button:enabled, summary', element).filter((control) => control.checkVisibility());
    const at = shown.indexOf(document.activeElement);
    // as in every menu of Windows: arrows, Home and End, or the first letter
    const starts = (control) =>
      e.key.length === 1 && e.key !== ' ' && control.textContent.trim().toLowerCase().startsWith(e.key.toLowerCase());
    const next =
      {
        ArrowDown: () => shown[(at + 1) % shown.length],
        ArrowUp: () => shown[(at - 1 + shown.length) % shown.length],
        Home: () => shown[0],
        End: () => shown.at(-1),
      }[e.key] ?? (() => [...shown.slice(at + 1), ...shown.slice(0, at + 1)].find(starts));
    const chosen = next();
    if (!chosen) return;
    e.preventDefault();
    chosen.focus();
  };
  buttons[Math.max(0, items.indexOf(current))]?.focus();
}

/** For a page with nothing on it yet. The button does the same as New at the top. */
export const emptyHtml = (title, text, button) =>
  `<div class="empty"><h2>${title}</h2><p>${text}</p><button class="btn main" data-new>${button}</button></div>`;

/** In an editor: what still has to be done before it can be saved, if anything. wrong: something isn't right, instead of missing. */
export function tellMissing(dialog, what, wrong = false) {
  $('.problem', dialog).textContent = what || '';
  $('.problem', dialog).classList.toggle('todo', !wrong);
  $('.main', dialog).disabled = !!what;
}

/** The top line of an editor. title: what is on the left, as HTML. */
export const editorTitle = (title) =>
  `<div class="title">${title}<span class="problem" role="status"></span>` +
  '<button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>';

/** On the bottom line of an editor. */
export const deleteButton = `<button class="quiet" data-delete>${icon('bin')}Delete</button>`;

/** What the buttons of an editor do. remove: true if it is gone, and the editor closes. other: for every other button. */
export function editorButtons(dialog, { save, remove, other }) {
  dialog.onclick = async ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    if (button.matches('[data-cancel]')) dialog.close();
    else if (button.matches('.main')) save();
    else if (!button.matches('[data-delete]')) other(button);
    else if (await remove()) dialog.close();
  };
}

/* A list (select) opens the app's own menu, so that every menu looks the same. */
function openList(list) {
  const options = [...list.options].filter((option) => !option.hidden);
  const items = options.map((option) => ({
    key: option.value,
    label: option.label,
    disabled: option.disabled,
    act: () => {
      if (list.value === option.value) return;
      list.value = option.value;
      list.dispatchEvent(new Event('change', { bubbles: true }));
    },
  }));
  menu(list, items, items[options.indexOf(list.selectedOptions[0])] ?? {});
}

const listOf = (e) => {
  const list = e.target.closest?.('select') ?? e.target.closest?.('label.pick')?.querySelector('select');
  return list?.disabled ? null : list;
};
document.addEventListener('mousedown', (e) => e.target.closest?.('select') && e.preventDefault());
document.addEventListener('click', (e) => {
  const list = listOf(e);
  if (!list) return;
  e.preventDefault();
  openList(list);
});
document.addEventListener('keydown', (e) => {
  const list = e.target.closest?.('select');
  if (!list || !['Enter', ' ', 'F4', 'ArrowDown', 'ArrowUp'].includes(e.key)) return;
  e.preventDefault();
  openList(list);
});

/* The buttons that confirm, numbered, and Cancel. */
const buttonsRow = (...names) =>
  `<div class="row end">${names.map((name, i) => `<button class="btn${i ? '' : ' main'}" value="${i}">${esc(name)}</button>`).join('')}<button class="btn" type="button" data-cancel>Cancel</button></div>`;

/** Shows a window and waits for it. read gives the result if it was confirmed; otherwise the result is undefined. */
function ask(html, read, start) {
  const dialog = $('#dialog');
  return new Promise((resolve) => {
    dialog.innerHTML = html;
    dialog.returnValue = '';
    $('[data-cancel]', dialog).onclick = () => dialog.close('');
    dialog.onclose = () => resolve(dialog.returnValue ? read(dialog) : undefined);
    dialog.showModal();
    start(dialog);
  });
}

/** Asks which of a few ways to do something that can't be taken back. The number of the button, or undefined if cancelled. */
export function choose(title, text, ...names) {
  const html = `<form method="dialog"><h2>${esc(title)}</h2><p>${esc(text)}</p>${buttonsRow(...names)}</form>`;
  return ask(
    html,
    (dialog) => +dialog.returnValue,
    (dialog) => $('[data-cancel]', dialog).focus(),
  );
}

/** Asks before something that can't be taken back. True if confirmed. */
export const confirm = async (title, text, ok) => (await choose(title, text, ok)) === 0;

/** A day as in 27 December 2026. day: 2026-12-27 */
export const dateName = (day) =>
  new Date(day).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

/** Says something that has to be read. lines: one below the other. */
export function tell(title, ...lines) {
  const html = `<form method="dialog"><h2>${esc(title)}</h2><p>${lines.map((line) => `<span>${esc(line)}</span>`).join('')}</p><div class="row end"><button class="btn main" data-cancel>OK</button></div></form>`;
  return ask(html, null, (dialog) => $('.main', dialog).focus());
}

/** Explains something. heading: over the parts it consists of, each a name and what belongs to it; rest: the text below them. */
export function about(title, intro, heading, parts, rest) {
  const list = parts.map(([name, text]) => `<div><dt>${esc(name)}</dt><dd>${esc(text)}</dd></div>`).join('');
  const html =
    `<form method="dialog" class="about"><h2>${esc(title)}</h2><p>${esc(intro)}</p><h3>${esc(heading)}</h3><dl>${list}</dl>` +
    rest.map((text) => `<p>${esc(text)}</p>`).join('') +
    '<div class="row end"><button class="btn main" data-cancel>Close</button></div></form>';
  return ask(html, null, (dialog) => $('.main', dialog).focus());
}

/** Shows a long text to read. */
export function read(title, text) {
  const html = `<form method="dialog" class="read"><h2>${esc(title)}</h2><pre tabindex="0">${esc(text)}</pre><div class="row end"><button class="btn main" data-cancel>Close</button></div></form>`;
  return ask(html, null, (dialog) => $('pre', dialog).focus());
}

const same = (a, b) => a.toLowerCase() === b.toLowerCase();

/**
 * Asks for a name. taken: names that can't be used; own: the name it has now, when renaming.
 * file: the name also becomes a file's; plain: the DAC stores it. Undefined if cancelled.
 */
export function askName({ title, text = '', value, ok, taken, own = '', max = 60, file = false, plain = false }) {
  const html =
    `<form method="dialog"><h2>${esc(title)}</h2>${text ? `<p>${esc(text)}</p>` : ''}` +
    `<input type="text" maxlength="${max}" aria-label="Name" aria-describedby="problem" autocomplete="off" spellcheck="false">` +
    `<p id="problem" role="status"></p>${buttonsRow(ok)}</form>`;
  const name = (dialog) => $('input', dialog).value.trim();
  return ask(html, name, (dialog) => {
    const input = $('input', dialog);
    const check = () => {
      const now = name(dialog);
      let problem = '';
      if (file && /[\\/:*?"<>|]/.test(now)) problem = 'Not allowed: \\ / : * ? " < > |';
      else if (plain && /[^ -~]/.test(now)) problem = 'Not supported by the DAC: ' + now.match(/[^ -~]/u)[0];
      else if (now && !same(now, own) && taken.some((other) => same(other, now))) problem = 'Name already used';
      $('#problem', dialog).textContent = problem;
      $('.main', dialog).disabled = !now || !!problem;
    };
    input.value = value;
    input.oninput = check;
    check();
    input.select();
  });
}

/** A name with a number behind it if it is used already. */
export function unused(name, taken) {
  let free = name;
  for (let i = 2; taken.some((other) => same(other, free)); i++) free = `${name} (${i})`;
  return free;
}

/** Lets rows be moved by their grip, with the mouse or the arrow keys. reorder gets the old places (data-i) in the new order. */
export function sortable(area, selector, reorder) {
  const orderOf = (rows) => rows.map((row) => +row.dataset.i);

  function drag(row) {
    const list = row.parentNode;
    const rows = () => $$(selector, list);
    row.classList.add('drag');
    const over = ({ clientY }) => {
      const box = (other) => other.getBoundingClientRect();
      const other = rows().find((r) => r !== row && clientY > box(r).top && clientY < box(r).bottom);
      if (!other) return;
      const middle = box(other).top + box(other).height / 2;
      const down = row.compareDocumentPosition(other) & Node.DOCUMENT_POSITION_FOLLOWING;
      if (down && clientY > middle) other.after(row);
      if (!down && clientY < middle) other.before(row);
    };
    const stop = () => {
      removeEventListener('pointermove', over);
      row.classList.remove('drag');
      area.filled = null; // the page moved it itself
      reorder(orderOf(rows()));
    };
    addEventListener('pointermove', over);
    addEventListener('pointerup', stop, { once: true });
  }

  area.addEventListener('pointerdown', (e) => {
    if (!e.target.closest('.grip') || e.button) return;
    e.preventDefault();
    drag(e.target.closest(selector));
  });
  area.addEventListener('keydown', (e) => {
    const row = e.target.closest('.grip')?.closest(selector);
    const by = { ArrowUp: -1, ArrowDown: 1 }[e.key];
    if (!row || !by) return;
    const rows = $$(selector, row.parentNode);
    const from = rows.indexOf(row);
    if (!rows[from + by]) return;
    e.preventDefault();
    const order = orderOf(rows);
    order.splice(from + by, 0, ...order.splice(from, 1));
    reorder(order);
    rows[from + by].querySelector('.grip').focus();
  });
}
