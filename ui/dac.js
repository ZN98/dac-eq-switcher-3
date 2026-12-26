/* DAC settings: everything the DAC stores, and its scenes. */

import { picker, segments, show, showNumber, slider, toggle, watch } from './controls.js';
import { $, $$, confirm, esc, icon, note } from './dom.js';
import { call, send } from './host.js';
import { FILTERS, KNOB_ACTIONS, LINE, LOUD, OPTICAL, PHONES, S, hasMic, idle, inputs, isDx1, outputName, outputs, snap } from './state.js';
import { setVolume, slideVolume } from './volume.js';

const page = $('#p-dac');

/* ---- rows that the page and a scene both have ---- */
const inputRows = () => segments('input', 'Source', inputs()) + segments('optMode', 'Optical compatibility', ['Mode 1', 'Mode 2']);
const outputRows = () =>
  `<div class="opt"><span>Play through</span><select aria-label="Play through" data-key="mask">${outputs()
    .map(([value, name]) => `<option value="${value}">${name}</option>`)
    .join('')}</select></div>` +
  segments('gain', 'Headphone gain', ['Low', 'High']) +
  picker('filter', 'PCM filter', FILTERS);
const volumeRows = () =>
  toggle('fixed', 'Fixed 0 dB') +
  slider('vol', 'Line out / headphones', -99, 0, ' dB') +
  slider('optVol', 'Optical', -99, 0, ' dB') +
  toggle('link', 'Link volumes');
const targetRow = () => segments('target', 'Knob controls', ['Line out / headphones', 'Optical'], 'uneven');

/** Fixed 0 dB leaves out headphones. */
const offerOutputs = (root, v) =>
  $$('[data-key=mask] option', root).forEach((option) => (option.hidden = !!v.fixed && !!(option.value & PHONES)));

/* ---- the page ---- */
const card = (title, rows, extra = '') => `<section class="card"><div class="head"><h2>${title}</h2>${extra}</div>${rows}</section>`;

function buildDx1() {
  const scenes = [1, 2, 3]
    .map((n) => `<button class="btn" data-scene="${n}" aria-label="Edit scene C${n}" aria-haspopup="dialog">Edit C${n}</button>`)
    .join('');
  page.innerHTML =
    `<section class="card strip"><h2>Scenes</h2><div class="scenes">${scenes}</div></section><div class="col">` +
    card('Input', inputRows() + slider('mic', 'Microphone volume', 0, 100, '%')) +
    card('Output', outputRows()) +
    card('Volume', volumeRows()) +
    '</div><div class="col">' +
    card(
      'Display and standby',
      segments('bright', 'Brightness', ['1', '2', '3']) +
        segments('show', 'Screen shows', ['Volume', 'Sample rate']) +
        segments('off', 'Turn screen off after', ['5 s', '10 s', '30 s', '60 s', 'Never']) +
        segments('standby', 'Auto standby', ['1 min', '5 min', '10 min', 'Never']),
    ) +
    card(
      'Knob',
      targetRow() +
        picker('k1', 'Single press', knobActions('k1')) +
        picker('k2', 'Double press', knobActions('k2')) +
        `<button class="opt" id="cycle">Options to cycle through${icon('chevron')}</button>`,
    ) +
    card(
      'Remote',
      segments('arrow', '◀ ▶ keys', ['Input', 'Track']) + picker('rmute', 'Mute key', ['Mute', 'Play/pause on USB, mute on optical']),
      '<input type="checkbox" class="sw" aria-label="Remote" data-key="remote">',
    ) +
    '</div>';
  $$('[data-scene]', page).forEach((button) => (button.onclick = () => editScene(+button.dataset.scene)));
  $('#cycle').onclick = chooseCycle;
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
  watch(page, change, (key, value, range) => {
    if (key === 'mic') {
      showNumber(range, value);
      send('mic', { value });
    } else showNumber(range, (range.value = slideVolume(key, value)));
  });
}

async function change(key, value) {
  if (key === 'mic') return send('mic', { value });
  if (key === 'vol' || key === 'optVol') {
    await setVolume(key, value);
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
  page.inert = !dac.on || dac.busy;
  page.classList.toggle('dim', !dac.on);
  if (!isDx1()) return show(page, v);
  const off = Object.keys(idle).filter((key) => idle[key](v));
  if (S.cap != null) off.push('fixed');
  if (!hasMic()) off.push('mic');
  if (!v.remote) off.push('arrow', 'rmute');
  offerOutputs(page, v);
  show(page, { ...v, mic: hasMic() ? S.mic : null }, off);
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

/* ---- scenes ---- */

/** The outputs that would play loud, as [output, dB]. */
const loudOutputs = (v) => {
  if (v.fixed) return [[v.mask, 0]];
  return [
    [v.mask & (LINE | PHONES), v.vol],
    [v.mask & OPTICAL, v.optVol],
  ].filter(([output, db]) => output && db > LOUD);
};

/* A scene is edited on a copy that is only stored by Save. What is already in it counts as accepted. */
async function editScene(n) {
  const stored = await call('scene.read', { scene: n });
  if (!stored) return note(`C${n} couldn't be read`);
  const v = { ...stored };
  let before = { mask: LINE, link: 0 };
  const dialog = $('#sceneDialog');
  dialog.innerHTML =
    `<h2 class="title">Scene C${n}</h2><div class="body"><h3>Input</h3><div>${inputRows()}</div><h3>Output</h3><div>${outputRows()}</div>` +
    `<h3>Volume</h3><div>${volumeRows()}${targetRow()}</div></div>` +
    '<div class="foot row end"><button class="btn main">Save</button><button class="btn" data-cancel>Cancel</button></div>';
  dialog.setAttribute('aria-label', 'Scene C' + n);
  const body = $('.body', dialog);
  const refresh = () => {
    if (!(v.mask & (LINE | PHONES) && v.mask & OPTICAL)) v.link = 0;
    offerOutputs(body, v);
    show(
      body,
      v,
      Object.keys(idle).filter((key) => idle[key](v)),
    );
  };
  const setVol = (key, value) => {
    const other = key === 'vol' ? 'optVol' : 'vol';
    if (v.link) v[other] = snap(v[other] + snap(value) - v[key]);
    v[key] = snap(value);
  };
  watch(
    body,
    (key, value) => {
      if (key === 'vol' || key === 'optVol') setVol(key, value);
      else if (key === 'fixed') {
        if (value) {
          before = { mask: v.mask, link: v.link };
          Object.assign(v, { fixed: 1, link: 0, mask: LINE | OPTICAL });
        } else Object.assign(v, { fixed: 0, ...before });
      } else v[key] = value;
      refresh();
    },
    (key, value) => {
      setVol(key, value);
      for (const range of $$('[type=range]', body)) showNumber(range, v[range.dataset.key]);
    },
  );
  $('[data-cancel]', dialog).onclick = () => dialog.close();
  $('.main', dialog).onclick = async () => {
    const loud = loudOutputs(v);
    if (loud.length && JSON.stringify(loud) !== JSON.stringify(loudOutputs(stored))) {
      const where = outputName(loud.reduce((sum, [output]) => sum | output, 0));
      const level = Math.max(...loud.map(([, db]) => db));
      if (!(await confirm(`Save C${n} with ${where} at ${level} dB?`, 'That may be loud.', 'Save'))) return;
    }
    dialog.close();
    note((await call('scene.save', { scene: n, values: v })) ? 'Saved to C' + n : `C${n} couldn't be saved`);
  };
  refresh();
  dialog.showModal();
}
