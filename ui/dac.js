/* DAC settings: everything the DAC stores, and its scenes. */

import { balance, infoHtml, picker, segments, several, show, showNumber, slider, toggle, watch } from './controls.js';
import { $, $$, confirm, esc, icon, note } from './dom.js';
import { send } from './host.js';
import { EXPLAINED } from './info.js';
import {
  FIXED_SHORT,
  FIXED_WITHIN,
  PHONES,
  S,
  hasMic,
  idle,
  idleKnob,
  isDx1,
  about,
  namesOf,
  optionsOf,
  outputs,
  singleOutputs,
} from './state.js';
import { setOutputs, setVolume } from './volume.js';

const page = $('#p-dac');

/* ---- the page ----
   In the order of the sound: input, output, volume. Then what it is controlled with, and last the device itself. */
const card = (title, rows) => `<section><h2>${title}</h2>${rows}</section>`;

/* A row for a setting, by its name. */
const named = (control) => (key) => control(key, about(key).name, about(key).options);
const buttons = named(segments);
const list = named(picker);
const onOff = named(toggle);
const sides = named(balance);
const level = (key, min, max, unit) => slider(key, about(key).name, min, max, unit);

function buildDx1() {
  const scenes = [1, 2, 3].map((n) => `<button class="btn" data-scene="${n}">Save to C${n}</button>`).join('');
  // the DAC counts line out / headphones, optical and both from 0; as bits they are one more
  const routes = optionsOf('peqRoute')
    .slice(0, 2)
    .map(([at, name]) => [at + 1, name]);
  page.innerHTML =
    `<header><div><b>Local scenes</b>${scenes}</div></header><div class="col">` +
    card('Input', buttons('input') + buttons('optMode')) +
    card(
      'Output',
      several('mask', about('outs').name, singleOutputs()) +
        buttons('gain') +
        list('filter') +
        buttons('peq') +
        several('peqRoute', about('peqRoute').name, routes),
    ) +
    card(
      'Volume',
      onOff('fixed') +
        onOff('link') +
        buttons('target') +
        level('vol', -99, 0, 'dB') +
        level('optVol', -99, 0, 'dB') +
        sides('bal') +
        sides('optBal'),
    ) +
    '</div><div class="col">' +
    card('Screen and power', buttons('bright') + buttons('show') + buttons('off') + buttons('standby')) +
    card('Remote', onOff('remote') + buttons('arrow') + list('rmute')) +
    card('Microphone', level('micVol', 0, 100, '%')) +
    card(
      'Knob',
      list('k1') + list('k2') + `<button class="opt" id="cycle"><span>Options to cycle through</span>${icon('chevron')}</button>`,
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
  const rows = (name) =>
    S.dac.page
      .filter(({ card }) => card === name)
      .map(({ key }) => {
        const { kind, options } = about(key);
        if (kind === 'switch') return onOff(key);
        return (options.length < 4 && namesOf(key).join('').length < 24 ? buttons : list)(key);
      })
      .join('');
  const volume = level('vol', -99, 0, 'dB');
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
    value -= 1; // see buildDx1
  }
  if (key === 'fixed' && value && !S.toldFixed) {
    const text =
      'Line out and optical will play at full volume, and the headphone output will be disabled. Turn your amplifier or speakers down first.';
    if (!(await confirm(`Enable ${FIXED_WITHIN}?`, text, 'Enable'))) return render();
    send('fixed.told'); // once is enough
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
/* The DAC's list, the setting it is for, and its title if that is another one. */
const CYCLES = [
  ['cycOutput', 'outs'],
  ['cycFixed', 'outs', `Output at ${FIXED_SHORT}`],
  ['cycRoute', 'peqRoute'],
  ['cycFilter', 'filter'],
  ['cycEq', 'peq'],
  ['cycScene', 'scene'],
];

function chooseCycle() {
  const dialog = $('#dialog');
  const group = ([key, t, title = about(t).name]) => {
    const options = t === 'outs' ? outputs(key === 'cycFixed') : optionsOf(t);
    const ticks = options.map(
      ([, name], i) => `<label><input type="checkbox" value="${1 << i}"${S.v[key] & (1 << i) ? ' checked' : ''}>${esc(name)}</label>`,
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
