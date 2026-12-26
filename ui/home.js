/* Home: the DAC's main controls, and the graph with the EQ in use and the sound that plays. */

import { $, $$, esc, fill, press } from './dom.js';
import { FREQUENCIES, plot } from './graph.js';
import { call, send } from './host.js';
import { NO_EQ, LINE, OPTICAL, PHONES, S, eqWorks, hasMic, idle, inputs, isDx1, outputKey, outputs, singleOutputs } from './state.js';
import { showSpectrum } from './spectrum.js';
import { setOutputs, setVolume, step } from './volume.js';

/* ---- graph ---- */
let drawn;

async function drawGraph() {
  const wanted = JSON.stringify([S.eq, S.eqOn, S.eqVersion, S.localPeq, eqWorks()]);
  if (wanted === drawn) return;
  drawn = wanted;
  const uses = !S.localPeq && S.eq !== NO_EQ;
  const curves = uses ? await call('eq.curves', { at: FREQUENCIES }) : null;
  if (wanted !== drawn) return; // it changed again meanwhile
  $('#cant').hidden = !uses || !!curves;
  plot($('#graph'), curves, { off: !S.eqOn || !eqWorks(), bare: S.localPeq || (uses && !curves) });
}

/* ---- volume dial: a tick for every dB ---- */
const SWEEP = 270;
const TICKS = 100;
const dial = $('#dial');
let turning = null; // the volume shown while the dial is dragged

/** Line out and headphones, or optical if that plays alone. */
const turns = () => (isDx1() && !(S.v.mask & (LINE | PHONES)) ? 'optVol' : 'vol');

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
  $('#vol').textContent = known ? Math.abs(db) : '–';
  $('#vol').classList.toggle('minus', known && db < 0);
  $('#unit').textContent = S.v.fixed ? 'dB fixed' : 'dB';
  const at = known ? Math.round(db) + TICKS - 1 : -1;
  $$('line:not(.at)', dial).forEach((tick, i) => tick.classList.toggle('lit', i < at));
  $$('.at', dial).forEach((tick, i) => tick.setAttribute('visibility', i === at ? 'visible' : 'hidden'));
  dial.setAttribute('aria-valuenow', db);
  dial.setAttribute('aria-valuetext', db + ' dB');
}

const nudge = (up) => !S.v.fixed && setVolume(turns(), step(S.v[turns()], up));

function pointed(e) {
  const box = dial.getBoundingClientRect();
  const angle = (Math.atan2(e.clientX - box.x - box.width / 2, box.y + box.height / 2 - e.clientY) * 180) / Math.PI;
  return -99 + 99 * Math.max(0, Math.min(1, (angle + SWEEP / 2) / SWEEP));
}

function setUpDial() {
  buildTicks();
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
    if (e.button || S.v.fixed) return;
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

/** How loud each side is, 0 (-80 dBFS) to 1 (0 dBFS), and whether it clips. The DAC says so many times a second. */
export function showLevels({ left, right, clips = [] }) {
  const sides = $$('#meter div');
  [left, right].forEach((level, i) => {
    $('i', sides[i]).style.setProperty('--level', level);
    if (!clips[i]) return;
    sides[i].classList.add('lit');
    clearTimeout(clipEnds[i]);
    clipEnds[i] = setTimeout(() => sides[i].classList.remove('lit'), CLIP_MS);
  });
  clearTimeout(silence);
  if (left || right) silence = setTimeout(showLevels, SILENT_MS, { left: 0, right: 0 });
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
  $('#eqPick').onchange = (e) => send('eq.pick', { name: e.target.value });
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

export function render() {
  const { v, dac } = S;
  const eqs = S.eqs.length ? S.eqs : [NO_EQ];
  const names = S.eq === NO_EQ && S.eqs.length ? [...eqs, NO_EQ] : eqs; // it is only listed while nothing else is chosen
  fill(
    $('#eqPick'),
    choices(
      names.map((name) => [name, name]),
      S.eq,
    ),
  );
  $('#eqPick').value = S.eq;
  $('#eqPick').disabled = S.localPeq;
  $('#eqNow').classList.toggle('off', !S.eqOn || !eqWorks());
  $('#meter').classList.toggle('dim', !v.meters);
  drawGraph();

  const controls = $('#controls');
  controls.inert = !dac.on;
  controls.classList.toggle('dim', !dac.on);
  press($('#power'), !!v.power);
  press($('#eqOn'), S.eqOn && eqWorks());
  $('#eqOn').disabled = !eqWorks();
  showMuted($('#mute'), !!v.mute, 'speaker', 'muted');
  showMuted($('#mic'), !!S.micMute, 'microphone', 'nomicrophone');
  $('#mic').disabled = !hasMic();
  press($('#gain'), !!v.gain && !idle.gain(v));
  $('#gain').disabled = idle.gain(v);
  if (turning === null) showVolume();

  fill($('#scene'), rounds(Array.from({ length: dac.scenes }, (_, i) => [i + 1, 'C' + (i + 1), 'Scene C' + (i + 1)])));
  pressOne($('#scene'), dac.scene);
  fill($('#input'), rounds(inputs().map((name, i) => [i, INPUTS[name] ?? name, name])));
  pressOne($('#input'), v.input);
  renderOutput(v);
}
