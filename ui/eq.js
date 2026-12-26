/* EAPO profiles: the picker and the editor. Every change is stored and heard right away. */

import { $, $$, askName, confirm, emptyHtml, esc, fill, icon, iconButton, menu, note, pointer, tell, unused } from './dom.js';
import { TYPES, filterInGap, flatFilters, hasGain, retype, shape, typeName } from './filters.js';
import { call } from './host.js';
import { NO_EQ, S, kiloHertz } from './state.js';

const CHANNELS = { all: 'All', L: 'Left', R: 'Right' };
const SAVE_PAUSE_MS = 40;
const LIMITS = { fc: [1, 100000], g: [-30, 30], q: [0.01, 100] };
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
  fill(list, S.eqs.map((name) => `<option>${esc(name)}</option>`).join('') || '<option>None</option>');
  list.disabled = !S.eqs.length;
  $('#noEq').hidden = S.eqs.length > 0;
  if (E) list.value = E.name;
}

const askEqName = (title, value, ok, own) => askName({ title, value, ok, own, taken: [NO_EQ, ...S.eqs], file: true });

async function create() {
  const name = await askEqName('New profile', unused('New profile', S.eqs), 'Create');
  if (!name) return;
  await call('eq.new', { name });
  await load(name);
}

async function rename() {
  const from = E.name;
  const name = await askEqName('Rename profile', from, 'Rename', from);
  if (!name || name === from) return;
  await stored();
  E.name = name;
  await call('eq.rename', { from, name });
}

async function duplicate() {
  const from = E.name;
  const name = await askEqName('Duplicate profile', unused(from, S.eqs), 'Duplicate');
  if (!name) return;
  await stored();
  await call('eq.copy', { from, name });
  await load(name);
}

/** What happens to the rules, hotkeys and menu items with a profile that is deleted. */
function usedBy(name) {
  const uses = (items) => items.some(({ t, v }) => t === 'eq' && v === name);
  const rules = S.rules.filter((rule) => uses([...rule.when, ...rule.do])).map((rule) => rule.name);
  const keys = [...S.hotkeys, ...S.tray].some((item) => uses(item.do));
  return [
    rules.length > 1
      ? `The rules ${rules.join(', ')} use it and will be switched off.`
      : rules.length
        ? `The rule ${rules[0]} uses it and will be switched off.`
        : '',
    keys ? 'Hotkeys and menu items that set it will set No EQ.' : '',
  ]
    .filter(Boolean)
    .join(' ');
}

async function remove() {
  const { name } = E;
  if (!(await confirm(`Delete ${name}?`, usedBy(name), 'Delete'))) return;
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
  const { name, channel, notes, refused } = added;
  if (channel) {
    await load(name, channel);
    if (E && !E.eq.locked) openTab(tabsOf(channel).at(-1));
  }
  if (refused.length) await tellRefused(refused, !!channel);
  if (notes.length) note(notes.join('\n'));
}

/** Impulse responses have to be at the DAC's sample rate. needs: the one a preset uses. */
function tellRefused(files, others) {
  const at = `but the DAC is at ${kiloHertz(S.rate)}.`;
  const end = others ? 'The other files were imported.' : 'Nothing was imported.';
  if (files.length > 1)
    return tell(
      'Some files are invalid',
      ...files.map(({ file, needs, rate }) => `${file}${needs ? ` (${needs})` : ''}: ${kiloHertz(rate)}`),
      `They aren't at ${kiloHertz(S.rate)} like the DAC. ${end}`,
    );
  const [{ file, needs, rate }] = files;
  return tell(
    `${file} is invalid`,
    needs ? `It uses ${needs}, which is ${kiloHertz(rate)}, ${at}` : `File is ${kiloHertz(rate)}, ${at}`,
    end,
  );
}

function setUpList() {
  list.onchange = () => load(list.value);
  $('#newEq').onclick = create;
  $('#noEq').innerHTML = emptyHtml('No EAPO profiles', 'Create one, then change it with sliders or import files into it.', 'New profile');
  $('#noEq [data-new]').onclick = create;
  $('#eqMenu').onclick = () =>
    menu($('#eqMenu'), [
      { label: 'Rename', act: rename },
      { label: 'Duplicate', act: duplicate },
      { label: 'Export', act: exportEq },
      { label: 'Delete', act: remove },
    ]);
}

/* ---- the editor: preamp, channels and tabs ---- */

/* What an imported preset can hold besides filters: [what it looks like, its picture, its name]. It plays, and is named on the
   bottom line. */
const PARTS = [
  [/^GraphicEQ\s*:/, 'graphic', 'Graphic EQ', () => null],
  [/^Convolution\s*:/, 'convolution', 'Convolution', (line) => line.split(/[\\/]/).at(-1)],
  [/^Delay\s*:/, 'delay', 'Delay', (line) => line],
  [/^Filter.*:\s*ON\s+IIR/i, 'iir', 'IIR filter', () => null],
];

/** invalid: the files that don't work at the DAC's sample rate. */
function partHtml({ name: title, ch }, { l }, invalid) {
  const known = PARTS.find(([pattern]) => pattern.test(l));
  if (!known) return '';
  const [, picture, kind, read] = known;
  const own = read(l.slice(l.indexOf(':') + 1).trim());
  const name = (own ?? (title || kind)) + (ch === 'all' ? '' : ` [${ch}]`);
  const wrong = kind === 'Convolution' && invalid.includes(own);
  return `<span${wrong ? ' class="wrong"' : ''} aria-label="${kind}: ${esc(name)}">${icon(picture)}<i>:</i>${esc(name)}</span>`;
}

function showParts(invalid = []) {
  const parts = E.eq.locked
    ? []
    : E.eq.tabs.filter((t) => !t.off).flatMap((t) => t.other.filter(({ on }) => on).map((part) => partHtml(t, part, invalid)));
  fill($('#parts'), [...new Set(parts)].join(''));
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
  for (const part of ['#parts', '#editor', '#import']) $(part).hidden = !E;
  $('#eqMenu').disabled = !E;
  if (!E) return;
  const { eq } = E;
  $('#swap').setAttribute('aria-pressed', !!eq.swap);
  const locked = !!eq.locked;
  $('#editor').classList.toggle('locked', locked);
  for (const part of ['#channels', '#tabList', '#addTab', '#auto', '#preamp', '#side']) $(part).inert = locked;
  for (const part of ['#bands', '#scale']) $(part).hidden = locked;
  $('#import').disabled = locked;
  $('#locked').hidden = !locked;
  showParts();
  checkFiles();
  if (locked) {
    $('#locked b').textContent = `This EQ uses ${eq.locked}.`;
    $('#channels').innerHTML = Object.keys(CHANNELS).map(channelHtml('all')).join('');
    $('#tabList').innerHTML = '';
    $('#preamp').hidden = false;
    $('#side').hidden = true;
    $('#preampValue').value = '–';
  } else {
    renderTabs();
    renderFilters();
    showPreamps();
  }
}

/** Channels are shown by the letters of the sides they play on. */
const channelHtml = (open) => (ch) =>
  `<button data-channel="${ch}" aria-pressed="${ch === open}"${ch === open ? ' class="current"' : ''}><span aria-hidden="true"><i>L</i><i>R</i></span>${CHANNELS[ch]}</button>`;

function openTab(t) {
  E.tab = E.eq.tabs.indexOf(t);
  renderEditor();
}

function renderTabs() {
  const open = tab();
  E.last[open.ch] = open;
  $('#channels').innerHTML = Object.keys(CHANNELS).map(channelHtml(open.ch)).join('');
  const tabs = tabsOf(open.ch);
  const canClose = tabs.length > 1 || open.name;
  $('#tabList').innerHTML = tabs
    .map((t, i) => {
      const close = t === open && canClose ? iconButton('x', `Remove ${tabName(t)}`) : '';
      return `<div class="tab${t === open ? ' current' : ''}${t.off ? ' off' : ''}"><button class="choice" data-tab="${i}" aria-pressed="${t === open}">${esc(tabName(t))}</button>${close}</div>`;
    })
    .join('');
  bands.classList.toggle('off', open.off);
  $('#tabList .current').scrollIntoView({ block: 'nearest', inline: 'nearest' });
}

const preampOf = { '#preampValue': () => E.eq, '#sideValue': () => E.eq.side[tab().ch] };

function showPreamps() {
  const { eq } = E;
  const all = tab().ch === 'all';
  $('#preamp').hidden = !all;
  $('#side').hidden = all;
  $('#sideValue').value = signed(eq.side[tab().ch]?.pre ?? 0);
  $('#preampValue').value = signed(eq.pre);
  $('#preampValue').readOnly = eq.auto;
  $('#auto').setAttribute('aria-pressed', eq.auto);
  $('#auto').disabled = !all;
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
  $('#swap').onclick = () => {
    E.eq.swap = !E.eq.swap;
    $('#swap').setAttribute('aria-pressed', E.eq.swap);
    store();
  };
  $('#auto').onclick = () => {
    E.eq.auto = !E.eq.auto;
    showPreamps();
    store();
  };
  for (const [id, owner] of Object.entries(preampOf)) {
    const input = $(id);
    input.onchange = () => setPreamp(owner(), readNumber(input.value));
    stepper(input, (move, fine) => setPreamp(owner(), owner().pre + move * (fine ? 0.1 : 0.5)));
  }
  $('#channels').onclick = ({ target }) => {
    const ch = target.closest('button')?.dataset.channel;
    if (ch) openTab(E.eq.tabs.includes(E.last[ch]) ? E.last[ch] : tabsOf(ch)[0]);
  };

  const tabs = $('#tabList');
  tabs.addEventListener('wheel', (e) => (e.preventDefault(), (tabs.scrollLeft += e.deltaY || e.deltaX)), { passive: false });
  const which = (e) => tabsOf(tab().ch)[e.target.closest('.tab')?.querySelector('[data-tab]').dataset.tab];
  tabs.onclick = (e) => {
    const t = which(e);
    if (!t) return;
    if (e.target.closest('.ic')) removeTab(t);
    else if (t !== tab()) openTab(t);
  };
  tabs.ondblclick = (e) => which(e) && !e.target.closest('.ic') && renameTab(which(e));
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
  `<label class="number${key === 'g' && !hasGain(f.t) ? ' none' : ''}"><input data-field="${key}" inputmode="decimal" aria-label="Filter ${i + 1} ${label}">${unit}</label>`;

const filterHtml = (f, i) => `<div class="band">
  <span class="top">${i + 1}</span>${iconButton('x', `Remove filter ${i + 1}`)}
  ${field(f, i, 'fc', 'Hz', 'frequency')}
  <input type="range" min="${LIMITS.g[0]}" max="${LIMITS.g[1]}" step="0.1" value="${f.g}"${hasGain(f.t) ? '' : ' disabled'} aria-label="Filter ${i + 1} gain"><i class="fader${hasGain(f.t) ? '' : ' none'}"></i>
  ${field(f, i, 'g', 'dB', 'gain')}${field(f, i, 'q', 'Q', 'Q')}
  <button class="type" aria-haspopup="menu" aria-label="Filter ${i + 1} type: ${typeName(f.t)}">${shape(f.t)}${icon('down')}</button>
  <div class="ms"><button class="key" data-m aria-label="Mute filter ${i + 1}">M</button><button class="key" data-s aria-label="Solo filter ${i + 1}">S</button></div></div>`;

/** With its sign, as −2.5. */
const signed = (db) => (db > 0 ? '+' : '') + db.toFixed(1).replace('-', '−').replace('−0.0', '0.0');
const FORMAT = { fc: (f) => +f.fc.toFixed(2), g: (f) => signed(f.g), q: (f) => +f.q.toFixed(3) };

function renderFilters() {
  const scrolled = bands.scrollLeft;
  bands.innerHTML = tab().f.map(filterHtml).join('') + `<button class="ic add" aria-label="Add filter">${icon('plus')}</button>`;
  $$('.band', bands).forEach((band, i) => connect(band, tab().f[i]));
  bands.scrollLeft = scrolled;
  showMarks();
}

/** "1.2k" and "1200,5" work as well. */
function readNumber(text) {
  const m = /^\s*([-−+]?)\s*([\d.,]+)\s*(k?)/i.exec(text);
  return m ? parseFloat(m[2].replace(',', '.')) * (/[-−]/.test(m[1]) ? -1 : 1) * (m[3] ? 1000 : 1) : NaN;
}

const STEPS = {
  fc: (f, move, fine) => +(f.fc * (fine ? 1.01 : 1.06) ** move).toFixed(f.fc >= 1000 ? 0 : 1),
  g: (f, move, fine) => +(f.g + move * (fine ? 0.1 : 0.5)).toFixed(1),
  q: (f, move, fine) => +(f.q * (fine ? 1.02 : 1.1) ** move).toFixed(3),
};

function connect(band, f) {
  const fields = Object.fromEntries($$('[data-field]', band).map((input) => [input.dataset.field, input]));
  const range = $('[type=range]', band);
  const showField = (key) => {
    fields[key].value = FORMAT[key](f);
    if (key === 'g') $('.fader', band).style.setProperty('--g', hasGain(f.t) ? f.g : 0);
  };
  const set = (key, value) => {
    if (!isNaN(value) && value !== f[key]) {
      f[key] = clamp(value, LIMITS[key]);
      if (key === 'g') range.value = f.g;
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
    store();
  };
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
  for (const button of $$('#channels button'))
    button.classList.toggle(
      'solo',
      tabsOf(button.dataset.channel).some((t) => t.f.includes(solo)),
    );
}

/** For the tooltips. */
export const filterOf = (element) => tab().f[$$('.band', bands).indexOf(element.closest('.band'))];
export const soloed = () => E.solo;

/* ---- the page ---- */
export function setUp() {
  $('#scale').innerHTML = [30, 20, 10, 0, -10, -20, -30]
    .map((db) => {
      const top = `style="top: ${(30 - db) * 5.8}px"`;
      return `<i${db ? '' : ' class="zero"'} ${top}></i><span ${top}>${db > 0 ? '+' : ''}${String(db).replace('-', '−')}${db === 30 ? ' dB' : ''}</span>`;
    })
    .join('');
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
