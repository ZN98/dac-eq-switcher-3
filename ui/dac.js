/* DAC settings: everything the DAC stores, and its scenes. */

import { balance, infoHtml, picker, segments, several, show, showNumber, slider, toggle, watch } from './controls.js';
import { $, $$, confirm, esc, icon, note } from './dom.js';
import { send } from './host.js';
import { EXPLAINED } from './info.js';
import {
  DX1_OPTIONS,
  FIXED,
  FIXED_SHORT,
  FIXED_WITHIN,
  filters,
  KNOB_ACTIONS,
  PHONES,
  S,
  hasMic,
  idle,
  idleKnob,
  inputs,
  isDx1,
  numbered,
  outputs,
  peqs,
  singleOutputs,
} from './state.js';
import { setOutputs, setVolume } from './volume.js';

const page = $('#p-dac');

/* ---- the page ----
   In the order of the sound: input, output, volume. Then what it is controlled with, and last the device itself. */
const card = (title, rows) => `<section><h2>${title}</h2>${rows}</section>`;

function buildDx1() {
  const scenes = [1, 2, 3].map((n) => `<button class="btn" data-scene="${n}">Save to C${n}</button>`).join('');
  page.innerHTML =
    `<header><div><b>Local scenes</b>${scenes}</div></header><div class="col">` +
    card('Input', segments('input', 'Input', inputs()) + segments('optMode', 'Optical input mode', DX1_OPTIONS.optMode)) +
    card(
      'Output',
      several('mask', 'Output', singleOutputs()) +
        segments('gain', 'Headphone gain', ['Low', 'High']) +
        picker('filter', 'PCM filter', filters()) +
        segments('peq', 'Local PEQ profile', peqs()) +
        several(
          'peqRoute',
          'Local PEQ output routing',
          numbered(DX1_OPTIONS.peqRoute.slice(0, 2)).map(([at, name]) => [at + 1, name]),
        ),
    ) +
    card(
      'Volume',
      toggle('fixed', FIXED) +
        toggle('link', 'Link LO/HP and OPT volumes') +
        segments('target', 'Volume to control', DX1_OPTIONS.target) +
        slider('vol', 'Line out / headphones volume', -99, 0, 'dB') +
        slider('optVol', 'Optical volume', -99, 0, 'dB') +
        balance('bal', 'Line out / headphones balance') +
        balance('optBal', 'Optical balance'),
    ) +
    '</div><div class="col">' +
    card(
      'Screen and power',
      segments('bright', 'Screen brightness', ['1', '2', '3']) +
        segments('show', 'Screen shows', DX1_OPTIONS.show) +
        segments('off', 'Screen off after', DX1_OPTIONS.off) +
        segments('standby', 'Auto standby', DX1_OPTIONS.standby),
    ) +
    card(
      'Remote',
      toggle('remote', 'Remote control') +
        segments('arrow', 'Remote ◀ ▶ keys', DX1_OPTIONS.arrow) +
        picker('rmute', 'Remote mute key', DX1_OPTIONS.rmute),
    ) +
    card('Microphone', slider('micVol', 'Microphone volume', 0, 100, '%')) +
    card(
      'Knob',
      picker('k1', 'Knob single press', KNOB_ACTIONS) +
        picker('k2', 'Knob double press', KNOB_ACTIONS) +
        `<button class="opt" id="cycle"><span>Options to cycle through</span>${icon('chevron')}</button>`,
    ) +
    '</div>';
  $$('[data-scene]', page).forEach((button) => (button.onclick = () => saveScene(+button.dataset.scene)));
  $('#cycle').onclick = chooseCycle;
  $('header b', page).insertAdjacentHTML('beforeend', infoHtml('scenes'));
  for (const key of EXPLAINED) if (key !== 'scenes') nameOf(key).insertAdjacentHTML('beforeend', infoHtml(key, key === 'cycle'));
}

/** The words that name a setting. */
function nameOf(key) {
  if (key === 'cycle') return $('#cycle span');
  return $(`[data-key=${key}]`, page).closest('.opt').firstElementChild;
}

async function saveScene(scene) {
  if (
    !(await confirm(
      `Save to local scene C${scene}?`,
      `The Input, Output and Volume settings saved in C${scene} will be overwritten.`,
      'Save',
    ))
  )
    return;
  send('scene.save', { scene });
  note('Saved to local scene C' + scene);
}

function buildDx5() {
  const table = S.dac.settings;
  const rows = (name) =>
    table
      .filter((s) => s.card === name)
      .map(({ key, label, options }) => {
        if (options.join() === 'Off,On') return toggle(key, label);
        return (options.length < 4 && options.join('').length < 24 ? segments : picker)(key, label, options);
      })
      .join('');
  const volume = slider('vol', 'Line out / headphones volume', -99, 0, 'dB');
  page.innerHTML =
    `<header></header><div class="col">${card('Input', rows('Input'))}${card('Output', rows('Output'))}${card('Volume', volume + rows('Volume'))}</div>` +
    `<div class="col">${card('Screen', rows('Display'))}${card('Power', rows('Power'))}${card('Remote and knob', rows('Keys'))}</div>`;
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
  if (key === 'mask') {
    await setOutputs(value);
    return render(); // as it was, if the user thought better of it
  }
  if (key === 'peqRoute') {
    if (!value) return note('At least one output must be selected');
    value -= 1; // the DAC counts line out / headphones, optical and both from 0; as bits they are one more
  }
  if (key === 'fixed') {
    const sure = value
      ? await confirm(
          `Enable ${FIXED_WITHIN}?`,
          'Line out and optical will play at full volume, and the headphone output will be disabled. Turn your amplifier or speakers down first.',
          'Enable',
        )
      : await confirm(`Disable ${FIXED_WITHIN}?`, 'The headphone output will be enabled again if it was on before.', 'Disable');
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
  show(page, { ...v, micVol: S.micVol, peqRoute: v.peqRoute + 1 }, off);
  for (const option of $$('[data-key=k1] option, [data-key=k2] option', page)) option.disabled = idleKnob(+option.value);
  // fixed 0 dB leaves out headphones
  const phones = $(`[data-key=mask] [data-v="${PHONES}"]`, page);
  phones.disabled = !!v.fixed;
}

/* ---- what the knob and remote step through ---- */
const CYCLES = [
  ['cycOutput', 'Output', () => outputs().map(([, name]) => name)],
  ['cycFixed', `Output at ${FIXED_SHORT}`, () => ['Line out', 'Optical', 'Line out + optical']],
  ['cycRoute', 'Local PEQ output routing', () => DX1_OPTIONS.peqRoute],
  ['cycFilter', 'PCM filter', filters],
  ['cycEq', 'Local PEQ profile', peqs],
  ['cycScene', 'Recall local scene', () => ['C1', 'C2', 'C3']],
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
