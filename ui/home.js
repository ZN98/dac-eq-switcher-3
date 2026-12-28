/* Home: the DAC's main controls, and the graph with the EQ in use and the sound that plays. */

import { $, $$, esc, fill, icon, menu, press } from './dom.js';
import { isTyped, readVolume, typeOver } from './fields.js';
import { FREQUENCIES, HOME, plot } from './graph.js';
import { call, send } from './host.js';
import {
  NO_EQ,
  LINE,
  MOST_RATE,
  OPTICAL,
  PHONES,
  S,
  eqWorks,
  hasMic,
  idle,
  namesOf,
  isDx1,
  kiloHertz,
  outputKey,
  outputs,
  eqName,
  peqTitle,
  singleOutputs,
} from './state.js';
import { renderSnapshots, setUpSnapshots } from './snapshots.js';
import { curvesOf } from './response.js';
import { showSpectrum } from './spectrum.js';
import { mayUse } from './rate.js';
import { setOutputs, setVolume, step } from './volume.js';

/* ---- graph ---- */
let drawn;

async function drawGraph() {
  const peq = S.localPeq && S.peqs?.[S.peqAt];
  const wanted = JSON.stringify([S.eq, S.eqOn, S.eqVersion, S.localPeq, eqWorks(), peq]);
  if (wanted === drawn) return;
  drawn = wanted;
  const uses = !S.localPeq && S.eq !== NO_EQ;
  const curves = peq ? curvesOf(peq, FREQUENCIES) : uses ? await call('eq.curves', { at: FREQUENCIES }) : null;
  if (wanted !== drawn) return; // it changed again meanwhile
  $('#cant').hidden = !uses || !!curves;
  plot($('#graph'), HOME, curves, { off: !S.eqOn || !eqWorks(), bare: !curves && (uses || S.localPeq) });
}

/* ---- volume dial: a tick for every dB ---- */
const SWEEP = 270;
const TICKS = 100;
const dial = $('#dial');
let turning = null; // the volume shown while the dial is dragged

/** Line out and headphones, or optical if that plays alone. */
/** Optical has a volume of its own. Whether it plays together with line out or headphones, so that there are two. */
const twoVolumes = () => isDx1() && !S.v.fixed && !!(S.v.mask & OPTICAL) && !!(S.v.mask & (LINE | PHONES));
/** The volume that the dial changes: with two, the one the DAC's knob changes too. */
const turns = () => (isDx1() && (twoVolumes() ? S.v.target : !(S.v.mask & (LINE | PHONES))) ? 'optVol' : 'vol');

/** Both volumes, below the dial. What the dial changes is highlighted, which is both of them while they are linked.
    With one volume it is greyed out. */
function showVolumes() {
  const both = twoVolumes();
  $('#volumes').hidden = !isDx1() || !!S.v.fixed; // then #fixed is in its place
  $('#volumes').classList.toggle('idle', !both);
  const linked = !!S.v.link;
  $('#volumes').classList.toggle('linked', linked);
  const analog = S.v.mask & (LINE | PHONES);
  const names = { vol: analog === LINE ? 'LO' : analog === PHONES ? 'HP' : 'LO/HP', optVol: 'OPT' };
  const html = Object.entries(names).map(([key, name], target) => {
    const on = linked || turns() === key;
    const db = String((turns() === key ? turning : null) ?? S.v[key]).replace('-', '−');
    return `<button data-target="${target}" aria-pressed="${on}"${on ? ' class="on"' : ''}${linked || !both ? ' disabled' : ''}>${name}<b>${db}</b></button>`;
  });
  fill(
    $('#volumes'),
    html.join(
      `<button class="link" aria-label="Link LO/HP and OPT volumes" aria-pressed="${linked}"${both ? '' : ' disabled'}>${icon('link')}</button>`,
    ),
  );
}

function buildTicks() {
  $('svg', dial).innerHTML = Array.from({ length: TICKS }, (_, i) => {
    const angle = ((-SWEEP / 2 + (SWEEP * i) / (TICKS - 1)) * Math.PI) / 180;
    const [sin, cos] = [Math.sin(angle), Math.cos(angle)];
    const line = (inner, extra) =>
      `<line x1="${130 + 126 * sin}" y1="${130 - 126 * cos}" x2="${130 + inner * sin}" y2="${130 - inner * cos}"${extra}/>`;
    return line(114, '') + line(105, ' class="at" visibility="hidden"');
  }).join('');
}

function showVolume() {
  const key = turns();
  const known = S.v[key] != null;
  const db = S.v.fixed ? 0 : (turning ?? S.v[key] ?? -99);
  if (!isTyped($('#vol'))) {
    $('#vol').textContent = known ? Math.abs(db) : '–';
    $('#vol').classList.toggle('minus', known && db < 0);
  }
  $('#vol').classList.toggle('fixed', !known || !!S.v.fixed);
  $('#unit').textContent = 'dB';
  showVolumes();
  $('#fixed').hidden = !S.v.fixed;
  dial.classList.toggle('locked', !!S.v.fixed);
  const at = known ? Math.round(db) + TICKS - 1 : -1;
  $$('line:not(.at)', dial).forEach((tick, i) => tick.classList.toggle('lit', i < at));
  $$('.at', dial).forEach((tick, i) => tick.setAttribute('visibility', i === at ? 'visible' : 'hidden'));
  dial.setAttribute('aria-valuenow', db);
  dial.setAttribute('aria-valuetext', db + 'dB');
}

const nudge = (up) => !S.v.fixed && setVolume(turns(), step(S.v[turns()], up));

function pointed(e) {
  const box = dial.getBoundingClientRect();
  const angle = (Math.atan2(e.clientX - box.x - box.width / 2, box.y + box.height / 2 - e.clientY) * 180) / Math.PI;
  return -99 + 99 * Math.max(0, Math.min(1, (angle + SWEEP / 2) / SWEEP));
}

/** The volume can be typed too. */
function typeVolume() {
  const number = $('#vol');
  if (isTyped(number) || number.matches('.fixed')) return;
  const key = turns();
  number.classList.add('minus');
  typeOver(number, Math.abs(S.v[key]), 'Volume in dB', (text) => {
    const db = text === null ? NaN : readVolume(text);
    if (!isNaN(db)) setVolume(key, db);
    showVolume();
  });
}

function setUpDial() {
  buildTicks();
  $('#vol').onclick = typeVolume;
  $('#volumes').onclick = (e) => {
    const button = e.target.closest('button');
    if (!button) return;
    if (button.matches('.link')) send('set', { key: 'link', value: S.v.link ? 0 : 1 });
    else send('set', { key: 'target', value: +button.dataset.target });
  };
  dial.onkeydown = (e) => {
    const up = { ArrowUp: true, ArrowRight: true, ArrowDown: false, ArrowLeft: false }[e.key];
    if (up === undefined) return;
    e.preventDefault();
    nudge(up);
  };
  dial.addEventListener('wheel', (e) => (e.preventDefault(), nudge(e.deltaY < 0)), { passive: false });

  let at = null;
  const turn = (e) => {
    const db = pointed(e);
    if (at !== null && Math.abs(db - at) > 50) return; // across the gap at the bottom
    at = db;
    turning = setVolume(turns(), db);
    showVolume();
  };
  dial.onpointerdown = (e) => {
    if (e.button || S.v.fixed || e.target.closest('#vol')) return;
    dial.setPointerCapture(e.pointerId);
    turn(e);
  };
  dial.onpointermove = (e) => at !== null && turn(e);
  dial.onpointerup = dial.onpointercancel = () => {
    at = turning = null;
    showVolume();
  };
}

/* ---- levels ---- */
const CLIP_MS = 1000; // how long clipping stays shown
const SILENT_MS = 400; // without news
const clipEnds = [];
let silence;

/** How loud each side is, 0 (-80 dBFS) to 1 (0 dBFS), and whether it clips, on Home and on the EQ pages. The DAC says so
    many times a second. */
export function showLevels({ left, right, clips = [] }) {
  [left, right].forEach((level, i) => {
    const bars = $$(`.meter div:nth-child(${i + 1})`);
    const light = (on) => bars.forEach((bar) => bar.classList.toggle('lit', on));
    for (const bar of bars) $('i', bar).style.setProperty('--level', level);
    if (!clips[i]) return;
    light(true);
    clearTimeout(clipEnds[i]);
    clipEnds[i] = setTimeout(light, CLIP_MS, false);
  });
  clearTimeout(silence);
  if (left || right) silence = setTimeout(showLevels, SILENT_MS, { left: 0, right: 0 });
}

/** Greyed if the DAC cannot tell how loud it is. */
export function renderMeters() {
  for (const meter of $$('.meter')) meter.classList.toggle('dim', !S.v.meters);
}

export const enter = () => showSpectrum(true);
export const leave = () => showSpectrum(false);

/* ---- everything else ---- */
export function setUp() {
  setUpDial();
  const flip = (id, key) => ($(id).onclick = () => send('set', { key, value: S.v[key] ? 0 : 1 }));
  flip('#power', 'power');
  flip('#mute', 'mute');
  flip('#gain', 'gain');
  $('#mic').onclick = () => send('micMute', { value: !S.micMute });
  $('#eqPick').onchange = ({ target }) => (S.localPeq ? send('peq.pick', { at: +target.value }) : send('eq.pick', { name: target.value }));
  $('#ratePick').onclick = chooseRate;
  setUpSnapshots();
  $('#eqOn').onclick = () => send('eq.on', { value: !S.eqOn });
  $('#output').onchange = (e) => send('set', { key: outputKey(), value: +e.target.value });
  const chosen = (id, act) => ($(id).onclick = ({ target }) => target.closest('button') && act(+target.closest('button').dataset.v));
  chosen('#scene', (scene) => send('scene', { scene }));
  chosen('#input', (value) => send('set', { key: 'input', value }));
  chosen('#route', (bit) => setOutputs(S.v.mask ^ bit));
}

const choices = (list, chosen) =>
  list.map(([value, name]) => `<option value="${esc(value)}"${value === chosen ? ' selected' : ''}>${esc(name)}</option>`).join('');

/** Round buttons side by side: [value, short name, name]. */
const rounds = (list) =>
  list.map(([value, short, name]) => `<button class="round" data-v="${value}" aria-label="${name}">${short}</button>`).join('');
const pressOne = (group, value) => $$('button', group).forEach((button) => press(button, +button.dataset.v === value));

const INPUTS = { USB: 'USB', Optical: 'OPT', Coaxial: 'COAX', Bluetooth: 'BT' };
const OUTPUTS = { [LINE]: 'LO', [PHONES]: 'HP', [OPTICAL]: 'OPT' };

/** The DX1 II can play through several outputs; the DX5 II has a list of ways to combine its own. */
function renderOutput(v) {
  $('#route').hidden = !isDx1();
  $('#output').hidden = isDx1();
  if (!isDx1()) {
    fill($('#output'), choices(outputs(), v[outputKey()]));
    $('#output').value = v[outputKey()];
    return;
  }
  fill($('#route'), rounds(singleOutputs().map(([bit, name]) => [bit, OUTPUTS[bit], name])));
  for (const button of $$('#route button')) {
    const bit = +button.dataset.v;
    press(button, !!(v.mask & bit));
    button.disabled = !!v.fixed && bit === PHONES;
  }
}

/** Lit while on, with another picture. */
function showMuted(button, muted, off, on) {
  press(button, muted);
  $('use', button).setAttribute('href', '#i-' + (muted ? on : off));
}

/** The EQs to choose from, of whichever is used. */
function renderPick() {
  const pick = $('#eqPick');
  const local = S.localPeq;
  $('#eqMode b').textContent = local ? 'Local PEQ' : 'Equalizer APO';
  const eqs = S.eqs.length ? S.eqs : [NO_EQ];
  const names = S.eq === NO_EQ && S.eqs.length ? [...eqs, NO_EQ] : eqs; // it is only listed while nothing else is chosen
  const list = !local ? names.map((name) => [name, eqName(name)]) : S.peqs ? S.peqs.map((_, i) => [i, peqTitle(i)]) : [[0, '–']];
  const chosen = local ? (S.peqAt ?? 0) : S.eq;
  fill(pick, choices(list, chosen));
  pick.value = chosen;
  pick.disabled = local && !S.peqs;
  $('#setBy').textContent = S.setBy ? `Set by rule: ${S.setBy}` : '';
}

/** What Windows sends to the DAC, the same as in Windows' sound settings. Only what the DAC takes can be chosen.
    With the optical input it is what the DAC gets from there, which can't be changed here. */
function renderRate() {
  const { formats, v, dac } = S;
  const optical = v.input !== 0;
  const rate = optical ? v.rate : S.rate;
  const pick = $('#ratePick');
  $('b', pick).textContent = rate ? kiloHertz(rate) : '–';
  pick.ariaLabel = optical ? `Sample rate: ${kiloHertz(rate || 0)}` : `Sample rate and bit depth: ${kiloHertz(rate)}, ${S.bits}bit`;
  pick.disabled = !dac.on || optical || !formats.length;
  pick.classList.toggle('locked', optical); // it has a rate, but not one to change
  $('use', pick).setAttribute('href', optical ? '#i-lock' : '#i-down');
}

async function setFormat(rate, bits) {
  const optical = isDx1() && !!(S.v.mask & OPTICAL);
  if (rate === S.rate || (await mayUse(rate, { peq: S.localPeq, optical }))) await call('rate', { rate, bits });
}

function chooseRate() {
  const { rate, bits, formats } = S;
  const takes = (hz, depth) => formats.some(([r, b]) => r === hz && b === depth);
  const each = (at) => [...new Set(formats.map((format) => format[at]))].sort((a, b) => a - b);
  // with nothing else playing there would be no sound at all
  const silent = (hz) => isDx1() && S.v.mask === OPTICAL && hz > MOST_RATE;
  const whyNot = (hz, depth, other) =>
    !takes(hz, depth) ? `Not supported at ${other}` : silent(hz) ? `Optical output not supported above ${kiloHertz(MOST_RATE)}` : '';
  const item = (label, hz, depth, other) => ({
    label,
    checked: hz === rate && depth === bits,
    closes: true,
    disabled: !!whyNot(hz, depth, other),
    why: whyNot(hz, depth, other),
    act: () => (hz !== rate || depth !== bits) && setFormat(hz, depth),
  });
  menu($('#ratePick'), [
    [{ heading: 'Sample rate', items: each(0).map((hz) => item(kiloHertz(hz), hz, bits, bits + 'bit')) }],
    [{ heading: 'Bit depth', items: each(1).map((depth) => item(depth + 'bit', rate, depth, kiloHertz(rate))) }],
  ]);
}

export function render() {
  const { v, dac } = S;
  renderPick();
  renderRate();
  renderSnapshots();
  $('#eqNow').classList.toggle('off', !S.eqOn || !eqWorks());
  drawGraph();

  const controls = $('#controls');
  controls.inert = !dac.on;
  controls.classList.toggle('dim', !dac.on);
  press($('#power'), !!v.power);
  press($('#eqOn'), S.eqOn && eqWorks());
  $('#eqOn').ariaLabel = S.localPeq ? 'Local PEQ' : 'EAPO EQ';
  $('#eqOn').disabled = !eqWorks();
  showMuted($('#mute'), !!v.mute, 'speaker', 'muted');
  showMuted($('#mic'), !!S.micMute, 'microphone', 'nomicrophone');
  $('#mic').disabled = !hasMic();
  press($('#gain'), !!v.gain && !idle.gain(v));
  $('#gain').disabled = idle.gain(v);
  if (turning === null) showVolume();

  fill($('#scene'), rounds(Array.from({ length: dac.scenes }, (_, i) => [i + 1, 'C' + (i + 1), 'Local scene C' + (i + 1)])));
  pressOne($('#scene'), dac.scene);
  fill($('#input'), rounds(namesOf('input').map((name, i) => [i, INPUTS[name] ?? name, name])));
  pressOne($('#input'), v.input);
  renderOutput(v);
}
