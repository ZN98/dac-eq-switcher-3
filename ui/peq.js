/* Local PEQ: the three EQs in the DAC. Every change is sent and heard right away.

   The app gives S.peqs, the EQs as the DAC has them: { name, both, L, R }, where a side is { pre, f: filters }. both: one EQ for both
   sides. S.peqAt is the one in use, or the next one while Local PEQ is off. S.peqVersion counts up when they changed other than by
   what is done here, so that the page takes them over. */

import { $, $$, askName, confirm, dateName, esc, fill, icon, iconButton, menu, note, press } from './dom.js';
import { STEPS, clamp, connectFields, fieldHtml, readNumber, signed, stepper } from './fields.js';
import { TYPES, filterInGap, hasGain, retype, shape, typeName } from './filters.js';
import { FREQUENCIES, frame, plot } from './graph.js';
import { call, saver, send } from './host.js';
import { curvesOf } from './response.js';
import { S, eqWorks, peqTitle } from './state.js';

const MOST = 10; // filters on a side
const LIMITS = { fc: [20, 20000], g: [-12, 12], q: [0.1, 15] };
const PREAMP_LIMITS = [-12, 12];
const KINDS = ['PK', 'LS', 'HS', 'LP', 'HP'];
const LOUD = 0.05; // dB above 0 that count

const page = $('#p-peq');
const svg = $('#peqGraph');
const area = frame({ x0: 128, x1: 1236, y0: 144, y1: 420 });

let E = null; // the EQ being edited: { at, version, eq, side, chosen: the filter that is lit }
let scale; // how the graph was drawn
let dragged = null;

const side = () => E.eq[E.eq.both ? 'L' : E.side];
const filters = () => side().f;
const copyOf = ({ pre, f }) => ({ pre, f: f.map((filter) => ({ ...filter })) });

const { store: put, stored } = saver(({ at, eq }) => call('peq.save', { at, eq }));

function store() {
  if (S.peqReadOnly) return draw();
  if (E.eq.both) E.eq.R = copyOf(E.eq.L);
  put(E);
  draw();
}

/* ---- the graph and its points ---- */
function draw() {
  const curves = curvesOf(E.eq, FREQUENCIES);
  scale = plot(svg, area, curves, { off: !S.eqOn || !eqWorks(), top: dragged && scale.top });
  $('#clips').hidden = Math.max(...curves[1], ...curves[2]) <= LOUD;
  $$('.point', page).forEach((point, i) => place(point, filters()[i]));
}

const levelOf = (f) => side().pre + (hasGain(f.t) ? f.g : 0);

function place(point, f) {
  if (!f) return;
  point.style.left = scale.x(f.fc) + 'px';
  point.style.top = scale.y(levelOf(f)) + 'px';
  point.setAttribute('aria-valuetext', `${f.fc}Hz${hasGain(f.t) ? `, ${signed(f.g)}dB` : ''}`);
}

function connectPoint(point, f, i, fields) {
  const move = (fc, g) => {
    fields.set('fc', Math.round(clamp(fc, LIMITS.fc)));
    if (hasGain(f.t)) fields.set('g', +clamp(g, LIMITS.g).toFixed(1));
  };
  point.onpointerdown = (e) => {
    if (e.button) return;
    point.setPointerCapture(e.pointerId);
    dragged = { x: e.clientX - scale.x(f.fc), y: e.clientY - scale.y(levelOf(f)) };
    light(i);
  };
  point.onpointermove = (e) => dragged && move(scale.hz(e.clientX - dragged.x), scale.db(e.clientY - dragged.y) - side().pre);
  point.onlostpointercapture = () => {
    dragged = null;
    draw();
  };
  point.onfocus = () => light(i);
  point.onkeydown = (e) => {
    const [key, up] = { ArrowRight: ['fc', 1], ArrowLeft: ['fc', -1], ArrowUp: ['g', 1], ArrowDown: ['g', -1] }[e.key] ?? [];
    if (!key || (key === 'g' && !hasGain(f.t))) return;
    e.preventDefault();
    fields.set(key, STEPS[key](f, up, e.shiftKey));
  };
}

/* ---- the filters below it ---- */
const pointHtml = (f, i) => `<button class="point" role="slider" aria-label="Filter ${i + 1}">${i + 1}</button>`;

const filterHtml = (f, i) => `<div class="filter">
  <span class="top">${i + 1}</span>${iconButton('x', `Remove filter ${i + 1}`)}
  ${fieldHtml(f, i, 'fc')}${fieldHtml(f, i, 'g')}${fieldHtml(f, i, 'q')}
  <button class="type" aria-haspopup="menu" aria-label="Filter ${i + 1} type: ${typeName(f.t)}">${shape(f.t)}${icon('down')}</button>
  <button class="key${f.on ? '' : ' on'}" data-m aria-pressed="${!f.on}" aria-label="Mute filter ${i + 1}">M</button></div>`;

function renderFilters() {
  const list = filters();
  $('#points').innerHTML = list.map(pointHtml).join('');
  $('#peqFilters').innerHTML =
    list.map(filterHtml).join('') + (list.length < MOST ? `<button class="ic add" aria-label="Add filter">${icon('plus')}</button>` : '');
  $$('.filter', page).forEach((element, i) => {
    const f = list[i];
    const fields = connectFields(element, f, LIMITS, (key) => {
      if (key === 'fc') f.fc = Math.round(f.fc); // the DAC has whole Hz and tenths of a dB
      if (key === 'g') f.g = +f.g.toFixed(1);
      store();
    });
    connectPoint($$('.point', page)[i], f, i, fields);
  });
  light(Math.min(E.chosen, list.length - 1));
  draw();
}

/** Shows which point belongs to which filter. */
function light(at) {
  E.chosen = Math.max(0, at);
  for (const all of [$$('.point', page), $$('.filter', page)])
    all.forEach((element, i) => {
      element.classList.toggle('current', i === E.chosen);
      element.classList.toggle('off', !filters()[i].on);
    });
}

function chooseType(button, i) {
  const f = filters()[i];
  const items = TYPES.filter(([type]) => KINDS.includes(type)).map(([type, label]) => ({
    key: type,
    label,
    picture: shape(type),
    act: () => {
      retype(f, type);
      f.q = clamp(f.q, LIMITS.q);
      renderFilters();
      $$('.filter .type', page)[i].focus();
      store();
    },
  }));
  menu(
    button,
    items,
    items.find(({ key }) => key === f.t),
  );
}

/* ---- the bars ---- */
function renderEditor() {
  const open = E.eq.both ? 'both' : E.side;
  $('#peqPre span').textContent = E.eq.both ? 'Preamp' : 'Channel preamp';
  $('#peqPre').classList.toggle('channel', !E.eq.both);
  for (const button of $$('[data-side]', page)) {
    press(button, button.dataset.side === open);
    button.classList.toggle('apart', (button.dataset.side === 'both') !== E.eq.both); // the sides are together or not
  }
  showPreamp();
  renderFilters();
}

const showPreamp = () => ($('#peqPreamp').value = signed(side().pre));

function setPreamp(db) {
  if (!isNaN(db)) {
    side().pre = +clamp(db, PREAMP_LIMITS).toFixed(1);
    store();
  }
  showPreamp();
}

/** Opens both sides, left or right. The sides can only be different once one of them is opened by itself. */
async function openSide(wanted) {
  const both = wanted === 'both';
  if (both && S.peqReadOnly && !S.peqs[E.at].both) return;
  if (
    both &&
    !E.eq.both &&
    !(await confirm('Switch to L+R?', 'The right filters and preamp will be replaced with the left ones.', 'Switch'))
  )
    return;
  if (both !== E.eq.both) {
    E.eq.both = both;
    store();
  }
  if (!both) E.side = wanted;
  E.chosen = 0;
  renderEditor();
}

async function rename() {
  const { at } = E;
  const name = await askName({
    title: 'Rename Local PEQ profile',
    value: S.peqs[at].name,
    ok: 'Rename',
    taken: [],
    max: 14,
    plain: true,
  });
  if (name) await call('peq.rename', { at, name });
}

async function exportEq() {
  await stored();
  const file = await call('peq.export', { at: E.at });
  if (file) note('Saved as ' + file);
}

async function importFile() {
  await stored();
  const said = await call('peq.import', { at: E.at });
  if (said) note(said);
}

async function restore() {
  const { at } = E;
  if (
    !(await confirm(`Reset the Local PEQ profile EQ${at + 1}?`, 'Its filters, preamp and name will be reset to factory defaults.', 'Reset'))
  )
    return;
  await stored();
  await call('peq.restore', { at });
}

async function restoreFirst() {
  const { at } = E;
  const text = `Its filters, preamp and name will be replaced with the copy of ${dateName(S.peqFirst)}, before the first change. The copy is from the first DX1 II used with DAC Control.`;
  if (!(await confirm(`Restore the original Local PEQ profile EQ${at + 1}?`, text, 'Restore'))) return;
  await stored();
  await call('peq.first', { at });
}

export function setUp() {
  $('#peqs').onchange = (e) => send('peq.pick', { at: +e.target.value });
  $('#peqOn').onchange = (e) => send('eq.on', { value: e.target.checked });
  $('#peqMenu').onclick = () =>
    menu($('#peqMenu'), [
      { label: 'Rename', disabled: S.peqReadOnly, act: rename },
      { label: 'Export', act: exportEq },
      { label: 'Restore original', disabled: S.peqReadOnly || !S.peqFirst, act: restoreFirst },
      { label: 'Reset', disabled: S.peqReadOnly, act: restore },
    ]);
  for (const button of $$('[data-side]', page)) button.onclick = () => openSide(button.dataset.side);
  $('#peqPreamp').onchange = (e) => setPreamp(readNumber(e.target.value));
  stepper($('#peqPreamp'), (move, fine) => setPreamp(side().pre + move * (fine ? 0.1 : 0.5)));
  $('#peqImport').onclick = importFile;

  const list = $('#peqFilters');
  const which = ({ target }) => $$('.filter', list).indexOf(target.closest('.filter'));
  for (const event of ['pointerdown', 'focusin']) list.addEventListener(event, (e) => which(e) >= 0 && light(which(e)));
  list.onclick = (e) => {
    const button = e.target.closest('button');
    if (!button) return;
    if (button.matches('[data-m]')) {
      const f = filters()[which(e)];
      f.on = !f.on;
      press(button, !f.on);
      light(which(e));
      return store();
    }
    if (button.matches('.add')) {
      filters().push(filterInGap(filters()));
      E.chosen = filters().length - 1;
    } else if (button.matches('.type')) return chooseType(button, which(e));
    else filters().splice(which(e), 1);
    renderFilters();
    store();
  };
}

export function render() {
  const known = !!S.peqs && S.dac.on;
  page.inert = !known;
  page.classList.toggle('dim', !known);
  page.classList.toggle('none', !S.peqs); // the DAC has not told them
  if (!S.peqs) return;
  for (const part of ['#points', '#peqPre', '#peqFilters', '#peqImport']) $(part).inert = S.peqReadOnly;
  $('#peqReadOnly').hidden = !S.peqReadOnly;
  fill($('#peqs'), S.peqs.map((_, i) => `<option value="${i}">${esc(peqTitle(i))}</option>`).join(''));
  $('#peqs').value = S.peqAt;
  $('#peqOn').checked = S.eqOn;
  if (E?.at === S.peqAt && E.version === S.peqVersion) return dragged || draw();
  const again = E?.at === S.peqAt;
  E = {
    at: S.peqAt,
    version: S.peqVersion,
    eq: structuredClone(S.peqs[S.peqAt]),
    side: again ? E.side : 'L',
    chosen: again ? E.chosen : 0,
  };
  renderEditor();
}
