/* EQ profiles: the list and the editor. Every change is stored and heard right away. */

import { $, $$, askName, confirm, esc, fill, icon, iconButton, menu, note, pointer, unused } from './dom.js';
import { TYPES, filterInGap, flatFilters, hasGain, retype, shape, typeName, works } from './filters.js';
import { call } from './host.js';
import { NO_EQ, S } from './state.js';

const CHANNELS = { all: 'All', L: 'Left', R: 'Right' };
const SAVE_PAUSE_MS = 40;
const LIMITS = { fc: [1, 100000], g: [-60, 60], q: [0.01, 100] };
const PREAMP_LIMITS = [-60, 30];

/* The EQ being edited: its name and contents, the tab that is open, the tab last open in each channel, and the filter
   that is listened to on its own. */
let E = null;
let loading = false;

const tab = () => E.eq.tabs[E.tab];
const tabsOf = (channel) => E.eq.tabs.filter((t) => t.ch === channel);
const tabName = (t) => t.name || 'Main';
const isIdle = (t) => !t.other.length && t.f.every((f) => f.t === 'PK' && !f.g);
const newTab = (ch, name = null) => ({ ch, name, off: false, f: flatFilters(), other: [] });

/** Every channel has at least one tab, and they are in the order of the channels. */
function complete(eq) {
  for (const ch in CHANNELS) if (!eq.tabs.some((t) => t.ch === ch)) eq.tabs.push(newTab(ch));
  eq.tabs = Object.keys(CHANNELS).flatMap((ch) => eq.tabs.filter((t) => t.ch === ch));
}

/* ---- loading and storing ---- */
async function load(name, channel = 'all') {
  loading = true;
  try {
    await stored();
    const eq = name && (await call('eq.load', { name }));
    E = eq ? { name, eq, tab: 0, last: {}, solo: null } : null;
    if (E && !eq.locked) {
      complete(eq);
      // after an import, the tab that was just added
      if (channel !== 'all') E.tab = eq.tabs.findIndex((t) => t.ch === channel);
    }
  } finally {
    loading = false;
  }
  renderList();
  renderEditor();
}

let pending = null;
let storing = null;

/** Stores the EQ. While that goes on, further changes wait and are stored together. */
function store() {
  pending = E;
  storing ??= storeAll();
}
const stored = () => storing;

async function storeAll() {
  try {
    while (pending) {
      const now = pending;
      pending = null;
      const at = now.solo && now.eq.tabs.findIndex((t) => t.f.includes(now.solo));
      const solo = now.solo && { tab: at, filter: now.eq.tabs[at].f.indexOf(now.solo) };
      const preamp = await call('eq.save', { name: now.name, eq: now.eq, solo });
      if (now.eq.auto && preamp != null) {
        now.eq.pre = preamp;
        if (now === E) showPreamps();
      }
      await new Promise((done) => setTimeout(done, SAVE_PAUSE_MS));
    }
  } finally {
    storing = null;
  }
}

/* ---- the list ---- */
const list = $('#eqs');

function renderList() {
  const html = S.eqs
    .map((name) => `<button data-name="${esc(name)}"${name === E?.name ? ' aria-current="true"' : ''}><span>${esc(name)}</span></button>`)
    .join('');
  const focused = list.contains(document.activeElement);
  if (fill(list, html) && focused) $('[aria-current]', list)?.focus();
  $('[aria-current]', list)?.scrollIntoView({ block: 'nearest' });
}

const askEqName = (title, value, ok, own) => askName({ title, value, ok, own, taken: [NO_EQ, ...S.eqs], file: true });

async function create() {
  const name = await askEqName('New EQ', unused('New EQ', S.eqs), 'Create');
  if (!name) return;
  await call('eq.new', { name });
  await load(name);
}

async function rename() {
  const from = E.name;
  const name = await askEqName('Rename EQ', from, 'Rename', from);
  if (!name || name === from) return;
  await stored();
  E.name = name;
  await call('eq.rename', { from, name });
}

async function duplicate() {
  const from = E.name;
  const name = await askEqName('Duplicate EQ', unused(from, S.eqs), 'Duplicate');
  if (!name) return;
  await stored();
  await call('eq.copy', { from, name });
  await load(name);
}

async function remove() {
  if (!(await confirm(`Delete ${E.name}?`, '', 'Delete'))) return;
  const { name } = E;
  const next = S.eqs[S.eqs.indexOf(name) + 1] ?? S.eqs[S.eqs.indexOf(name) - 1];
  await stored();
  await call('eq.delete', { name });
  await load(next);
}

async function exportEq() {
  await stored();
  const file = await call('eq.export', { name: E.name });
  if (file) note('Saved as ' + file);
}

async function importFiles() {
  await stored();
  const added = await call('eq.import', { name: E.name });
  if (!added) return;
  await load(added.name, added.channel);
  if (E && !E.eq.locked) openTab(tabsOf(added.channel).at(-1));
  if (added.notes.length) note(added.notes.join('\n'));
}

function setUpList() {
  $('#newEq').onclick = create;
  list.onclick = ({ target }) => target.closest('button') && load(target.closest('button').dataset.name);
  list.onkeydown = (e) => {
    const name = S.eqs[S.eqs.indexOf(E.name) + ({ ArrowDown: 1, ArrowUp: -1 }[e.key] ?? NaN)];
    if (name) load(name);
    else if (e.key === 'F2') rename();
    else if (e.key === 'Delete') remove();
    else return;
    e.preventDefault();
  };
  list.oncontextmenu = async (e) => {
    e.preventDefault();
    const button = e.target.closest('button');
    if (!button) return;
    const at = pointer(e);
    if (button.dataset.name !== E.name) await load(button.dataset.name);
    menu(at, [
      { label: 'Rename', act: rename },
      { label: 'Duplicate', act: duplicate },
      { label: 'Export', act: exportEq },
      { label: 'Delete', act: remove },
    ]);
  };
}

/* ---- the editor: preamp, channels and tabs ---- */

/* What an imported preset can hold besides filters. It plays, and is named at the top right. */
const PARTS = [
  [/^GraphicEQ\s*:/, 'graphic EQ'],
  [/^Convolution\s*:/, 'convolution'],
  [/^Delay\s*:/, 'delay'],
  [/^Filter.*:\s*ON\s+IIR/i, 'IIR filter'],
];

function describeParts() {
  const found = PARTS.flatMap(([pattern, name]) => {
    const channels = new Set(E.eq.tabs.filter((t) => !t.off && t.other.some((part) => part.on && pattern.test(part.l))).map((t) => t.ch));
    if (!channels.size) return [];
    return name + (channels.has('all') ? '' : [...channels].map((ch) => ` [${ch}]`).join(''));
  });
  return found.length ? 'Includes ' + found.join(', ').replace(/, ([^,]*)$/, ' and $1') : '';
}

/** What else is in the EQ, or what is wrong with it. */
function showParts(invalid) {
  $('#parts').textContent = invalid ?? (E.eq.locked ? '' : describeParts());
  $('#parts').classList.toggle('bad', !!invalid);
}

let checkedRate;

/** Impulse responses only work at the sample rate the DAC runs at. */
async function checkFiles() {
  checkedRate = S.rate;
  const now = E;
  await stored();
  const invalid = await call('eq.invalid', { name: now.name });
  if (now === E) showParts(invalid);
}

function renderEditor() {
  $('#editor').hidden = !E;
  if (!E) return;
  const { eq } = E;
  $('#swap').checked = eq.swap;
  $('#preamp').hidden = $('#import').hidden = $('#channels').hidden = $('#tabs').hidden = !!eq.locked;
  $('#locked').hidden = !eq.locked;
  showParts(null);
  checkFiles();
  if (eq.locked) $('#locked').textContent = `This EQ uses ${eq.locked}. It plays as imported, but can't be edited here.`;
  else {
    renderTabs();
    renderFilters();
    showPreamps();
  }
}

function openTab(t) {
  E.tab = E.eq.tabs.indexOf(t);
  renderEditor();
}

function renderTabs() {
  const open = tab();
  E.last[open.ch] = open;
  $('#channels').innerHTML = Object.keys(CHANNELS)
    .map(
      (ch) =>
        `<div class="tab${ch === open.ch ? ' current' : ''}"><button data-channel="${ch}" aria-pressed="${ch === open.ch}">${CHANNELS[ch]}<small></small></button></div>`,
    )
    .join('');
  const tabs = tabsOf(open.ch);
  const canClose = tabs.length > 1 || open.name;
  $('#tabList').innerHTML = tabs
    .map((t, i) => {
      const close = t === open && canClose ? `<button class="x" aria-label="Remove ${esc(tabName(t))}">${icon('x')}</button>` : '';
      return `<div class="tab${t === open ? ' current' : ''}${t.off ? ' off' : ''}"><button data-tab="${i}" aria-pressed="${t === open}">${esc(tabName(t))}</button>${close}</div>`;
    })
    .join('');
  $('#tabs').classList.toggle('off', open.off);
  $('#tabList .current').scrollIntoView({ block: 'nearest', inline: 'nearest' });
}

const preampOf = { '#preampValue': () => E.eq, '#sideValue': () => E.eq.side[tab().ch] };

function showPreamps() {
  const { eq } = E;
  $('#side').hidden = tab().ch === 'all';
  $('#sideValue').value = (eq.side[tab().ch]?.pre ?? 0).toFixed(1);
  $('#preampValue').value = eq.pre.toFixed(1);
  $('#preampValue').readOnly = eq.auto;
  $('#auto').setAttribute('aria-pressed', eq.auto);
}

const clamp = (value, [least, most]) => Math.max(least, Math.min(most, value));

function setPreamp(owner, db) {
  if (!isNaN(db) && !(owner === E.eq && owner.auto)) {
    owner.pre = clamp(+db.toFixed(2), PREAMP_LIMITS);
    store();
  }
  showPreamps();
}

const askTabName = (title, value, ok, own) => askName({ title, value, ok, own, taken: tabsOf(tab().ch).map(tabName), max: 30 });

async function addTab() {
  const { ch } = tab();
  const name = await askTabName('New tab', freeTabName(ch), 'Create');
  if (!name) return;
  const added = newTab(ch, name);
  E.eq.tabs.push(added);
  complete(E.eq);
  openTab(added);
  store();
}

function freeTabName(ch) {
  const names = tabsOf(ch).map(tabName);
  let n = names.length + 1;
  while (names.includes('Tab ' + n)) n++;
  return 'Tab ' + n;
}

async function renameTab(t) {
  const own = tabName(t);
  const name = await askTabName('Rename tab', own, 'Rename', own);
  if (!name || name === own) return;
  t.name = name;
  renderEditor();
  store();
}

async function removeTab(t) {
  if (!isIdle(t) && !(await confirm(`Remove ${tabName(t)}?`, '', 'Remove'))) return;
  if (t.f.includes(E.solo)) E.solo = null;
  const tabs = tabsOf(t.ch);
  const next = tabs[tabs.indexOf(t) - 1] ?? tabs[1];
  E.eq.tabs.splice(E.eq.tabs.indexOf(t), 1);
  complete(E.eq); // the last one is replaced by a new one
  openTab(next ?? tabsOf(t.ch)[0]);
  store();
}

function switchTab(t) {
  t.off = !t.off;
  if (t.off && t.f.includes(E.solo)) E.solo = null;
  renderEditor();
  store();
}

/** Arrow keys and the wheel change a number; with Shift in small steps. */
function stepper(input, step) {
  input.addEventListener('keydown', (e) => {
    const move = { ArrowUp: 1, ArrowDown: -1 }[e.key];
    if (move) {
      e.preventDefault();
      step(move, e.shiftKey);
    } else if (e.key === 'Enter') input.blur();
  });
  input.addEventListener('focus', () => input.select());
  input.addEventListener('wheel', (e) => (e.preventDefault(), step(wheelUp(e), e.shiftKey)), { passive: false });
}

const wheelUp = (e) => ((e.deltaY || e.deltaX) < 0 ? 1 : -1); // Shift turns the wheel sideways

function setUpEditor() {
  $('#import').onclick = importFiles;
  $('#addTab').onclick = addTab;
  $('#swap').onchange = (e) => {
    E.eq.swap = e.target.checked;
    store();
  };
  $('#auto').onclick = () => {
    E.eq.auto = !E.eq.auto;
    showPreamps();
    store();
  };
  for (const [id, owner] of Object.entries(preampOf)) {
    const input = $(id);
    input.onchange = () => setPreamp(owner(), parseFloat(input.value.replace(',', '.')));
    stepper(input, (move, fine) => setPreamp(owner(), owner().pre + move * (fine ? 0.1 : 0.5)));
  }
  $('#channels').onclick = ({ target }) => {
    const ch = target.closest('button')?.dataset.channel;
    if (ch) openTab(E.eq.tabs.includes(E.last[ch]) ? E.last[ch] : tabsOf(ch)[0]);
  };

  const tabs = $('#tabList');
  const which = (e) => tabsOf(tab().ch)[e.target.closest('.tab')?.querySelector('[data-tab]').dataset.tab];
  tabs.onclick = (e) => {
    const t = which(e);
    if (!t) return;
    if (e.target.closest('.x')) removeTab(t);
    else if (t !== tab()) openTab(t);
  };
  tabs.ondblclick = (e) => which(e) && !e.target.closest('.x') && renameTab(which(e));
  tabs.oncontextmenu = (e) => {
    e.preventDefault();
    const t = which(e);
    if (!t) return;
    openTab(t);
    menu(pointer(e), [
      { label: 'Rename', act: () => renameTab(t) },
      { label: t.off ? 'Enable' : 'Disable', act: () => switchTab(t) },
      ...(tabsOf(t.ch).length > 1 || t.name || !isIdle(t) ? [{ label: 'Remove', act: () => removeTab(t) }] : []),
    ]);
  };
}

/* ---- the filters ---- */
const bands = $('#bands');

const field = (f, i, key, unit, label) =>
  `<label${key === 'g' && !hasGain(f.t) ? ' class="none"' : ''}><input data-field="${key}" inputmode="decimal" aria-label="Filter ${i + 1} ${label}">${unit}</label>`;

const filterHtml = (f, i) => `<div class="band">
  <div class="top"><b>${i + 1}</b>${iconButton('x', `Remove filter ${i + 1}`)}</div>
  ${field(f, i, 'fc', 'Hz', 'frequency')}
  <input type="range" step="0.1"${hasGain(f.t) ? '' : ' disabled'} aria-label="Filter ${i + 1} gain">
  ${field(f, i, 'g', 'dB', 'gain')}${field(f, i, 'q', 'Q', 'Q')}
  <button class="type" aria-haspopup="menu" aria-label="Filter ${i + 1} type: ${typeName(f.t)}">${shape(f.t)}${icon('down')}</button>
  <div class="ms"><button data-m aria-label="Mute filter ${i + 1}">M</button><button data-s aria-label="Solo filter ${i + 1}">S</button></div></div>`;

const FORMAT = { fc: (f) => +f.fc.toFixed(2), g: (f) => f.g.toFixed(1), q: (f) => +f.q.toFixed(3) };

function renderFilters() {
  const scrolled = bands.scrollLeft;
  bands.innerHTML = tab().f.map(filterHtml).join('') + '<button class="add" aria-label="Add filter">+</button>';
  $$('.band', bands).forEach((band, i) => connect(band, tab().f[i]));
  bands.scrollLeft = scrolled;
  setRange();
  showMarks();
}

/** All sliders reach equally far: 12 dB, or more if a filter needs it. */
function setRange() {
  const most = Math.max(
    0,
    ...tab()
      .f.filter((f) => hasGain(f.t))
      .map((f) => Math.abs(f.g)),
  );
  const reach = clamp(Math.ceil((most + 0.01) / 6) * 6, [12, 60]);
  $$('[type=range]', bands).forEach((range, i) => Object.assign(range, { min: -reach, max: reach, value: tab().f[i].g }));
}

/** "1.2k" and "1200,5" work as well. */
function readNumber(text) {
  const m = /^\s*(-?)\s*([\d.,]+)\s*(k?)/i.exec(text);
  return m ? parseFloat(m[2].replace(',', '.')) * (m[1] ? -1 : 1) * (m[3] ? 1000 : 1) : NaN;
}

const STEPS = {
  fc: (f, move, fine) => +(f.fc * (fine ? 1.01 : 1.06) ** move).toFixed(f.fc >= 1000 ? 0 : 1),
  g: (f, move, fine) => +(f.g + move * (fine ? 0.1 : 0.5)).toFixed(1),
  q: (f, move, fine) => +(f.q * (fine ? 1.02 : 1.1) ** move).toFixed(3),
};

function connect(band, f) {
  const fields = Object.fromEntries($$('[data-field]', band).map((input) => [input.dataset.field, input]));
  const range = $('[type=range]', band);
  const showField = (key) => (fields[key].value = FORMAT[key](f));
  const set = (key, value) => {
    if (!isNaN(value) && value !== f[key]) {
      f[key] = clamp(value, LIMITS[key]);
      if (key === 'g') {
        setRange();
        showCounts();
      }
      store();
    }
    showField(key);
  };
  for (const [key, input] of Object.entries(fields)) {
    showField(key);
    input.onchange = () => set(key, readNumber(input.value));
    stepper(input, (move, fine) => set(key, STEPS[key](f, move, fine)));
  }
  range.oninput = () => {
    f.g = +range.value;
    showField('g');
    showCounts();
    store();
  };
  range.onchange = setRange;
  range.ondblclick = () => set('g', 0);
  range.addEventListener(
    'wheel',
    (e) => {
      if (range.disabled) return;
      e.preventDefault();
      set('g', STEPS.g(f, wheelUp(e), e.shiftKey));
    },
    { passive: false },
  );
}

function chooseType(button, i) {
  const f = tab().f[i];
  const items = TYPES.map(([type, name]) => ({
    key: type,
    label: name,
    picture: shape(type),
    act: () => {
      retype(f, type);
      renderFilters();
      $$('.type', bands)[i].focus();
      store();
    },
  }));
  menu(
    button,
    items,
    items.find((item) => item.key === f.t),
  );
}

function setUpFilters() {
  bands.onclick = ({ target }) => {
    const button = target.closest('button');
    if (!button) return;
    const { f: filters, off } = tab();
    if (button.matches('.add')) {
      filters.push(filterInGap(filters));
      renderFilters();
      bands.scrollLeft = bands.scrollWidth;
      return store();
    }
    const i = $$('.band', bands).indexOf(button.closest('.band'));
    const f = filters[i];
    if (button.matches('.type')) return chooseType(button, i);
    if (button.matches('.ic')) {
      if (E.solo === f) E.solo = null;
      filters.splice(i, 1);
      renderFilters();
    } else if (button.matches('[data-m]')) {
      if (E.solo) return;
      f.on = !f.on;
      showMarks();
    } else {
      if (off) return;
      E.solo = E.solo === f ? null : f;
      showMarks();
    }
    store();
  };
}

/** Mute is stored with the EQ. Solo is for listening: as in music software it lights M on everything else and locks it, and the
    mutes are back as they were when it ends. It lasts until it is pressed again, or the page or the EQ is left. */
function showMarks() {
  const { solo } = E;
  $$('.band', bands).forEach((band, i) => {
    const f = tab().f[i];
    const silent = solo ? solo !== f : !f.on;
    const [m, s] = $$('.ms button', band);
    band.classList.toggle('off', silent);
    m.setAttribute('aria-pressed', silent);
    m.setAttribute('aria-disabled', !!solo);
    s.setAttribute('aria-pressed', solo === f);
    s.setAttribute('aria-disabled', tab().off);
  });
  const tabs = tabsOf(tab().ch);
  $$('#tabList .tab').forEach((element, i) => element.classList.toggle('solo', tabs[i].f.includes(solo)));
  showCounts();
}

/** Beside each channel, how many filters change its sound. */
function showCounts() {
  for (const button of $$('#channels button')) {
    const tabs = tabsOf(button.dataset.channel);
    button.parentNode.classList.toggle(
      'solo',
      tabs.some((t) => t.f.includes(E.solo)),
    );
    button.lastChild.textContent = tabs.reduce((sum, t) => sum + (t.off ? 0 : t.f.filter(works).length), 0) || '';
  }
}

/** For the tooltips. */
export const filterOf = (element) => tab().f[$$('.band', bands).indexOf(element.closest('.band'))];
export const soloed = () => E.solo;

/* ---- the page ---- */
export function setUp() {
  setUpList();
  setUpEditor();
  setUpFilters();
}

export const enter = () => E || load(S.eq === NO_EQ ? S.eqs[0] : S.eq);

export function leave() {
  if (!E?.solo) return;
  E.solo = null;
  renderEditor();
  store();
}

export function render() {
  if (loading) return;
  if (E ? !S.eqs.includes(E.name) : S.eqs.length) load(S.eqs[0]);
  else renderList();
  if (E && S.rate !== checkedRate) checkFiles();
}
