/* DAC settings: everything the DAC stores, and its scenes. */

import { picker, row, segments, show, showNumber, slider, toggle, watch } from './controls.js';
import { $, $$, confirm, esc, icon, note } from './dom.js';
import { send } from './host.js';
import { INFO } from './info.js';
import { DX1_OPTIONS, FILTERS, KNOB_ACTIONS, PHONES, S, idle, inputs, isDx1, outputs } from './state.js';
import { setVolume } from './volume.js';

const page = $('#p-dac');

/* ---- the page ---- */
const card = (title, rows, extra = '') => `<section class="card"><div class="head"><h2>${title}</h2>${extra}</div>${rows}</section>`;

function buildDx1() {
  const scenes = [1, 2, 3].map((n) => `<button class="btn" data-scene="${n}">Save to C${n}</button>`).join('');
  const playThrough = outputs().map(([value, name]) => `<option value="${value}">${name}</option>`);
  // what a scene holds is framed together with the buttons that store it
  page.innerHTML =
    `<section class="col scene" aria-label="Scene settings"><div class="save"><h2>Scenes</h2><div class="scenes">${scenes}</div></div>` +
    card('Input', segments('input', 'Source', inputs()) + segments('optMode', 'Optical compatibility', DX1_OPTIONS.optMode)) +
    card(
      'Output',
      row('Play through', `<select aria-label="Play through" data-key="mask">${playThrough.join('')}</select>`) +
        segments('gain', 'Headphone gain', ['Low', 'High']) +
        picker('filter', 'PCM filter', FILTERS),
    ) +
    card(
      'Volume',
      toggle('fixed', 'Fixed 0 dB') +
        slider('vol', 'Line out / headphones', -99, 0, ' dB') +
        slider('optVol', 'Optical', -99, 0, ' dB') +
        toggle('link', 'Link volumes'),
    ) +
    '</section><div class="col">' +
    card(
      'Display',
      segments('bright', 'Brightness', ['1', '2', '3']) +
        segments('show', 'Screen shows', DX1_OPTIONS.show) +
        segments('off', 'Turn screen off after', DX1_OPTIONS.off),
    ) +
    card('Power', segments('standby', 'Auto standby', DX1_OPTIONS.standby)) +
    card(
      'Knob',
      segments('target', 'Knob controls', DX1_OPTIONS.target, 'uneven') +
        picker('k1', 'Single press', knobActions('k1')) +
        picker('k2', 'Double press', knobActions('k2')) +
        `<button class="opt" id="cycle"><span>Options to cycle through</span>${icon('chevron')}</button>`,
    ) +
    card(
      'Remote',
      segments('arrow', '◀ ▶ keys', DX1_OPTIONS.arrow) + picker('rmute', 'Mute key', DX1_OPTIONS.rmute),
      '<input type="checkbox" class="sw" aria-label="Remote" data-key="remote">',
    ) +
    '</div>';
  $$('[data-scene]', page).forEach((button) => (button.onclick = () => saveScene(+button.dataset.scene)));
  $('#cycle').onclick = chooseCycle;
  for (const key in INFO) nameOf(key).insertAdjacentHTML('beforeend', infoHtml(key));
}

/** The words that name a setting: beside its control, or the title of its card. */
function nameOf(key) {
  if (key === 'scenes') return $('.scene h2', page);
  if (key === 'cycle') return $('#cycle span');
  const control = $(`[data-key=${key}]`, page);
  return control.closest('.opt')?.firstElementChild ?? $('h2', control.closest('.head'));
}

const infoHtml = (key) =>
  `<span class="info" tabindex="${key === 'cycle' ? -1 : 0}" role="img" aria-label="${esc(INFO[key])}" data-info="${key}">${icon('info')}</span>`;

async function saveScene(scene) {
  if (!(await confirm(`Save current settings to C${scene}?`, '', 'Save'))) return;
  send('scene.save', { scene });
  note('Saved to C' + scene);
}

/* Two actions belong to the DAC's own EQ, which this app doesn't use. They are only shown if a press does one of them. */
const knobActions = (key) =>
  S.v[key] < KNOB_ACTIONS.length ? KNOB_ACTIONS : [...KNOB_ACTIONS, "The DAC's own EQ", "The DAC's own EQ output"];

function buildDx5() {
  const table = S.dac.settings;
  const rows = (name) =>
    table
      .filter((s) => s.card === name)
      .map((s) => (s.options.length < 4 && s.options.join('').length < 24 ? segments : picker)(s.key, s.label, s.options))
      .join('');
  const volume = slider('vol', 'Volume', -99, 0, ' dB');
  page.innerHTML =
    `<div class="col">${card('Input', rows('Input'))}${card('Output', rows('Output'))}${card('Volume', volume + rows('Volume'))}</div>` +
    `<div class="col">${card('Display', rows('Display'))}${card('Power', rows('Power'))}${card('Remote and knob', rows('Keys'))}</div>`;
}

export function setUp() {
  watch(page, change, (key, value, range) => showNumber(range, (range.value = setVolume(key, value))));
}

async function change(key, value) {
  if (key === 'vol' || key === 'optVol') {
    setVolume(key, value);
    return render();
  }
  if (key === 'fixed') {
    const sure = value
      ? await confirm(
          'Turn on fixed 0 dB?',
          'Line out and optical will play at full volume. Turn your amplifier or speakers down first.',
          'Turn on',
        )
      : await confirm('Turn off fixed 0 dB?', 'Headphones may turn back on.', 'Turn off');
    if (!sure) return render();
  }
  send('set', { key, value });
}

let built;

export function render() {
  const { v, dac } = S;
  const kind = dac.kind + (v.k1 >= KNOB_ACTIONS.length) + (v.k2 >= KNOB_ACTIONS.length);
  if (built !== kind) {
    built = kind;
    if (isDx1()) buildDx1();
    else buildDx5();
  }
  page.inert = !dac.on;
  page.classList.toggle('dim', !dac.on);
  if (!isDx1()) return show(page, v);
  const off = Object.keys(idle).filter((key) => idle[key](v));
  if (S.cap != null) off.push('fixed');
  if (!v.remote) off.push('arrow', 'rmute');
  // fixed 0 dB leaves out headphones
  $$('[data-key=mask] option', page).forEach((option) => (option.hidden = !!v.fixed && !!(option.value & PHONES)));
  show(page, v, off);
}

/* ---- what the knob and remote step through ---- */
const CYCLES = [
  ['cycOutput', 'Output selection', () => outputs().map(([, name]) => name)],
  ['cycFixed', 'Output selection (fixed 0 dB)', () => ['Line out', 'Optical', 'Line out + Optical']],
  ['cycRoute', 'PEQ output routing', () => ['Analog', 'Optical', 'Analog + Optical']],
  ['cycFilter', 'PCM filter', () => FILTERS],
  ['cycEq', 'Local PEQ', () => ['Off', 'EQ1', 'EQ2', 'EQ3']],
  ['cycScene', 'Recall scene', () => ['C1', 'C2', 'C3']],
];

function chooseCycle() {
  const dialog = $('#dialog');
  const group = ([key, title, names]) => {
    const ticks = names().map(
      (name, i) => `<label><input type="checkbox" value="${1 << i}"${S.v[key] & (1 << i) ? ' checked' : ''}>${esc(name)}</label>`,
    );
    return `<fieldset class="ticks" data-cycle="${key}"><legend>${title}</legend>${ticks.join('')}</fieldset>`;
  };
  dialog.innerHTML =
    `<form method="dialog" class="wide"><h2 class="title">Options to cycle through</h2><div class="body">${CYCLES.map(group).join('')}</div>` +
    '<div class="foot row end"><button class="btn main">Close</button></div></form>';
  for (const set of $$('fieldset', dialog)) {
    const ticks = $$('input', set);
    // the DAC needs at least one of each, so the last tick is locked
    const lock = () => {
      const on = ticks.filter((tick) => tick.checked);
      ticks.forEach((tick) => (tick.disabled = on.length === 1 && tick.checked));
    };
    set.onchange = () => {
      lock();
      send('set', { key: set.dataset.cycle, value: ticks.reduce((sum, tick) => sum + (tick.checked ? +tick.value : 0), 0) });
    };
    lock();
  }
  dialog.onclose = null;
  dialog.showModal();
}
