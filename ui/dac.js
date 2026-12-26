/* DAC settings: everything the DAC stores, and its scenes. */

import { balance, picker, segments, several, show, showNumber, slider, toggle, watch } from './controls.js';
import { $, $$, confirm, esc, icon, note } from './dom.js';
import { send } from './host.js';
import { INFO } from './info.js';
import {
  DX1_OPTIONS,
  filters,
  KNOB_ACTIONS,
  PHONES,
  S,
  hasMic,
  idle,
  idleKnob,
  inputs,
  isDx1,
  outputs,
  peqs,
  singleOutputs,
} from './state.js';
import { setOutputs, setVolume } from './volume.js';

const page = $('#p-dac');

/* ---- the page ----
   In the order of the sound: input, output, volume. Then what it is controlled with, and last the device itself. */
const card = (title, rows) => `<section><h2>${title}</h2>${rows}</section>`;

/** A little apart from what is above it. */
const apart = (html) => html.replace('class="opt"', 'class="opt apart"');

function buildDx1() {
  const scenes = [1, 2, 3].map((n) => `<button class="btn" data-scene="${n}">Save to C${n}</button>`).join('');
  page.innerHTML =
    `<header>${scenes}</header><div class="col">` +
    card('Input', segments('input', 'Source', inputs()) + segments('optMode', 'Optical input mode', DX1_OPTIONS.optMode)) +
    card(
      'Output',
      several('mask', 'Play through', singleOutputs()) +
        segments('gain', 'Headphone gain', ['Low', 'High']) +
        picker('filter', 'PCM filter', filters()) +
        segments('peq', 'Local PEQ', peqs()) +
        segments('peqRoute', 'PEQ output routing', DX1_OPTIONS.peqRoute),
    ) +
    card(
      'Volume',
      toggle('fixed', 'Fixed 0 dB') +
        toggle('link', 'Link volumes') +
        apart(slider('vol', 'Line out / headphones', -99, 0, ' dB')) +
        slider('optVol', 'Optical output', -99, 0, ' dB') +
        balance('bal', 'Analog balance') +
        balance('optBal', 'Optical balance'),
    ) +
    '</div><div class="col">' +
    card(
      'Display and power',
      segments('bright', 'Brightness', ['1', '2', '3']) +
        segments('show', 'Screen shows', DX1_OPTIONS.show) +
        segments('off', 'Turn screen off after', DX1_OPTIONS.off) +
        segments('standby', 'Auto standby', DX1_OPTIONS.standby),
    ) +
    card(
      'Remote',
      toggle('remote', 'Remote control') +
        segments('arrow', '◀ ▶ keys', DX1_OPTIONS.arrow) +
        picker('rmute', 'Mute key', DX1_OPTIONS.rmute),
    ) +
    card('Microphone', slider('micVol', 'Microphone volume', 0, 100, '%')) +
    card(
      'Knob',
      segments('target', 'Knob adjusts', DX1_OPTIONS.target) +
        picker('k1', 'Single press', KNOB_ACTIONS) +
        picker('k2', 'Double press', KNOB_ACTIONS) +
        `<button class="opt" id="cycle"><span>Options to cycle through</span>${icon('chevron')}</button>`,
    ) +
    '</div>';
  $$('[data-scene]', page).forEach((button) => (button.onclick = () => saveScene(+button.dataset.scene)));
  $('#cycle').onclick = chooseCycle;
  $('header', page).insertAdjacentHTML('beforeend', infoHtml('scenes'));
  for (const key in INFO) if (key !== 'scenes') nameOf(key).insertAdjacentHTML('beforeend', infoHtml(key));
}

/** The words that name a setting. */
function nameOf(key) {
  if (key === 'cycle') return $('#cycle span');
  return $(`[data-key=${key}]`, page).closest('.opt').firstElementChild;
}

const infoHtml = (key) =>
  `<span class="info" tabindex="${key === 'cycle' ? -1 : 0}" role="img" aria-label="${esc(INFO[key])}" data-info="${key}">${icon('info')}</span>`;

async function saveScene(scene) {
  if (!(await confirm(`Save current settings to C${scene}?`, '', 'Save'))) return;
  send('scene.save', { scene });
  note('Saved to C' + scene);
}

function buildDx5() {
  const table = S.dac.settings;
  const rows = (name) =>
    table
      .filter((s) => s.card === name)
      .map((s) => (s.options.length < 4 && s.options.join('').length < 24 ? segments : picker)(s.key, s.label, s.options))
      .join('');
  const volume = slider('vol', 'Volume', -99, 0, ' dB');
  page.innerHTML =
    `<header></header><div class="col">${card('Input', rows('Input'))}${card('Output', rows('Output'))}${card('Volume', volume + rows('Volume'))}</div>` +
    `<div class="col">${card('Display', rows('Display'))}${card('Power', rows('Power'))}${card('Remote and knob', rows('Keys'))}</div>`;
}

export function setUp() {
  watch(page, change, (key, value, range) => {
    if (isVolume(key)) range.value = value = setVolume(key, value);
    else change(key, value);
    showNumber(range, value);
  });
}

const isVolume = (key) => key === 'vol' || key === 'optVol';

async function change(key, value) {
  if (key === 'micVol') return send('micVol', { value });
  if (isVolume(key)) {
    setVolume(key, value);
    return render();
  }
  if (key === 'mask') return setOutputs(value);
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
  if (built !== dac.kind) {
    built = dac.kind;
    page.classList.toggle('dense', !isDx1());
    if (isDx1()) buildDx1();
    else buildDx5();
  }
  page.inert = !dac.on;
  page.classList.toggle('dim', !dac.on);
  if (!isDx1()) return show(page, v);
  const off = Object.keys(idle).filter((key) => idle[key](v));
  if (!v.remote) off.push('arrow', 'rmute');
  if (!hasMic()) off.push('micVol');
  show(page, { ...v, micVol: S.micVol }, off);
  for (const option of $$('[data-key=k1] option, [data-key=k2] option', page)) option.disabled = idleKnob(+option.value);
  // fixed 0 dB leaves out headphones
  $(`[data-key=mask] [data-v="${PHONES}"]`, page).disabled = !!v.fixed;
}

/* ---- what the knob and remote step through ---- */
const CYCLES = [
  ['cycOutput', 'Output selection', () => outputs().map(([, name]) => name)],
  ['cycFixed', 'Output selection (fixed 0 dB)', () => ['Line out', 'Optical', 'Line out + Optical']],
  ['cycRoute', 'PEQ output routing', () => ['Analog', 'Optical', 'Analog + Optical']],
  ['cycFilter', 'PCM filter', filters],
  ['cycEq', 'Local PEQ', peqs],
  ['cycScene', 'Recall scene', () => ['C1', 'C2', 'C3']],
];

function chooseCycle() {
  const dialog = $('#dialog');
  const group = ([key, title, names]) => {
    const ticks = names().map(
      (name, i) => `<label><input type="checkbox" value="${1 << i}"${S.v[key] & (1 << i) ? ' checked' : ''}>${esc(name)}</label>`,
    );
    const idles = !S.localPeq && ['cycEq', 'cycRoute'].includes(key);
    return `<fieldset class="ticks" data-cycle="${key}" aria-label="${title}"${idles ? ' disabled' : ''}><b>${title}</b><div>${ticks.join('')}</div></fieldset>`;
  };
  dialog.innerHTML =
    `<form method="dialog" class="wide"><h2>Options to cycle through</h2>${CYCLES.map(group).join('')}` +
    '<div class="row end"><button class="btn main">Close</button></div></form>';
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
