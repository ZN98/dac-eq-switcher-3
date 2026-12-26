/* Home: the graph, the EQ in use, the rules running now and the DAC's main controls. */

import { $, $$, esc, fill, press } from './dom.js';
import { FREQUENCIES, plot } from './graph.js';
import { call, send } from './host.js';
import { NO_EQ, OPTICAL, LINE, PHONES, S, hasMic, idle, inputs, isDx1, outputKey, outputs, singleOutputs } from './state.js';
import { ruleName } from './rules.js';
import { setOutputs, setVolume, step } from './volume.js';

/* ---- graph ---- */
let drawn;
let curves;

async function drawGraph() {
  const wanted = JSON.stringify([S.eq, S.eqOn, S.eqVersion]);
  if (wanted === drawn) return;
  drawn = wanted;
  const uses = S.eqOn && S.eq !== NO_EQ;
  const answer = uses ? await call('eq.curves', { at: FREQUENCIES }) : null;
  if (wanted !== drawn) return; // it changed again meanwhile
  curves = answer?.curves;
  $('#invalid').textContent = answer?.invalid ?? '';
  $('#invalid').hidden = !answer?.invalid;
  $('#key').hidden = !curves;
  $('#cant').hidden = !uses || !!curves;
  plot($('#graph'), curves);
}

/* ---- volume dial ---- */
const SWEEP = 270;
const dial = $('#dial');
let turning = null; // the volume shown while the dial is dragged

/** What the dial turns: optical if it is the only output, or chosen as the target. */
const turns = () => {
  if (!isDx1()) return 'vol';
  const optical = S.v.mask & OPTICAL;
  return !(S.v.mask & (LINE | PHONES)) || (S.v.target && optical && !S.v.link) ? 'optVol' : 'vol';
};

function arc(part) {
  const point = (p) => {
    const angle = ((SWEEP * p - SWEEP / 2) * Math.PI) / 180;
    return `${80 + 70 * Math.sin(angle)} ${80 - 70 * Math.cos(angle)}`;
  };
  return `M${point(0)}A70 70 0 ${SWEEP * part > 180 ? 1 : 0} 1 ${point(part)}`;
}

function showVolume() {
  const key = turns();
  const db = S.v.fixed ? 0 : (turning ?? S.v[key] ?? -99);
  $('#vol').textContent = S.v[key] == null ? '–' : db;
  $('#unit').textContent = S.v.fixed ? 'dB fixed' : key === 'optVol' ? 'dB optical' : 'dB';
  $('#level').setAttribute('d', arc(Math.max(0.001, (db + 99) / 99)));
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
  $('#track').setAttribute('d', arc(1));
  $('#down').onclick = () => nudge(false);
  $('#up').onclick = () => nudge(true);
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

/* ---- level meter ---- */
const CLIP_MS = 1000; // how long clipping stays shown
const SILENT_MS = 400; // without news
let clipEnd;
let silence;

/** How loud it is, 0 to 1. The DAC says so many times a second. */
export function showLevels({ left, right, clips }) {
  const meter = $('#meter');
  [left, right].forEach((level, i) => $$('i', meter)[i].style.setProperty('--level', level));
  clearTimeout(silence);
  if (left || right) silence = setTimeout(showLevels, SILENT_MS, { left: 0, right: 0 });
  if (!clips) return;
  meter.classList.add('lit');
  clearTimeout(clipEnd);
  clipEnd = setTimeout(() => meter.classList.remove('lit'), CLIP_MS);
}

/* ---- everything else ---- */
export function setUp() {
  setUpDial();
  $('#mic').onclick = () => send('micMute', { value: !S.micMute });
  $('#eqPick').onchange = (e) => send('eq.pick', { name: e.target.value });
  $('#eqOn').onchange = (e) => send('eq.on', { value: e.target.checked });
  $('#dacEq button').onclick = () => send('set', { key: 'dacEq', value: 0 });
  $('#power').onclick = () => send('set', { key: 'power', value: S.v.power ? 0 : 1 });
  $('#mute').onclick = () => send('set', { key: 'mute', value: S.v.mute ? 0 : 1 });
  $('#output').onchange = (e) => send('set', { key: outputKey(), value: +e.target.value });
  const chosen = (id, act) => ($(id).onclick = ({ target }) => target.closest('button') && act(+target.closest('button').dataset.v));
  chosen('#scene', (scene) => send('scene', { scene }));
  chosen('#input', (value) => send('set', { key: 'input', value }));
  chosen('#route', (bit) => setOutputs(S.v.mask ^ bit));
  chosen('#gain', (value) => send('set', { key: 'gain', value }));
  $('#active').onclick = (e) => e.target.closest('button') && $('[data-page=rules]').click();
  new ResizeObserver(() => plot($('#graph'), curves)).observe($('#graph'));
}

const choices = (list, chosen) =>
  list.map(([value, name]) => `<option value="${esc(value)}"${value === chosen ? ' selected' : ''}>${esc(name)}</option>`).join('');
const segments = (names, from = 0) => names.map((name, i) => `<button data-v="${i + from}">${name}</button>`).join('');
const pressOne = (group, value) => $$('button', group).forEach((button) => press(button, +button.dataset.v === value));

/** The DX1 II can play through several outputs; the DX5 II has a list of ways to combine its own. */
function renderOutput(v) {
  $('#route').hidden = !isDx1();
  $('#output').hidden = isDx1();
  if (!isDx1()) {
    fill($('#output'), choices(outputs(), v[outputKey()]));
    $('#output').value = v[outputKey()];
    return;
  }
  fill(
    $('#route'),
    singleOutputs()
      .map(([bit, name]) => `<button data-v="${bit}">${name}</button>`)
      .join(''),
  );
  for (const button of $$('#route button')) {
    const bit = +button.dataset.v;
    press(button, !!(v.mask & bit));
    button.disabled = !!v.fixed && bit === PHONES;
  }
}

export function render() {
  const { v, dac } = S;
  fill(
    $('#eqPick'),
    choices(
      [NO_EQ, ...S.eqs].map((name) => [name, name]),
      S.eq,
    ),
  );
  $('#eqOn').checked = S.eqOn;
  $('#dacEq').hidden = !dac.on || !v.dacEq;
  $('#meter').classList.toggle('dim', !v.meters);
  drawGraph();
  fill($('#active'), S.live.map((i) => `<button>${esc(ruleName(S.rules[i]))}</button>`).join('') || '<span class="muted">None</span>');

  const controls = $('#controls');
  controls.inert = !dac.on;
  controls.classList.toggle('dim', !dac.on);
  press($('#power'), !!v.power);
  const mute = $('#mute');
  mute.classList.toggle('off', !!v.mute);
  mute.setAttribute('aria-pressed', !!v.mute);
  $('use', mute).setAttribute('href', v.mute ? '#i-muted' : '#i-speaker');
  $('#mic').classList.toggle('off', !!S.micMute);
  $('#mic').setAttribute('aria-pressed', !!S.micMute);
  $('#mic').disabled = !hasMic();
  $('#down').disabled = $('#up').disabled = !!v.fixed;
  if (turning === null) showVolume();

  fill(
    $('#scene'),
    segments(
      Array.from({ length: dac.scenes }, (_, i) => 'C' + (i + 1)),
      1,
    ),
  );
  pressOne($('#scene'), dac.scene);
  if (fill($('#input'), isDx1() ? segments(inputs()) : segments(['USB', 'Opt', 'Coax', 'BT'])))
    $$('#input button').forEach((b, i) => b.setAttribute('aria-label', inputs()[i]));
  pressOne($('#input'), v.input);
  renderOutput(v);
  pressOne($('#gain'), v.gain);
  $$('#gain button').forEach((button) => (button.disabled = idle.gain(v)));
}
