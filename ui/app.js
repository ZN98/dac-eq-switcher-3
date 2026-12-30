/* Starts the page and shows the state in it whenever the app sends it. */

import { $, $$, explain, note } from './dom.js';
import { listen, send } from './host.js';
import { S, awayShort, kiloHertz, namesOf, whyAway } from './state.js';
import * as home from './home.js';
import * as dac from './dac.js';
import * as eq from './eq.js';
import * as peq from './peq.js';
import * as rules from './rules.js';
import * as hotkeys from './hotkeys.js';
import * as settings from './settings.js';
import { hear } from './spectrum.js';
import { stepsIn } from './fields.js';
import { keepVolumes, onCaughtUp } from './volume.js';
import './tips.js';

const pages = { home, dac, eq, peq, rules, hotkeys, set: settings };
let current = 'home';

function renderFoot() {
  const { dac: device, v } = S;
  $('#dacName').textContent = device.name ?? 'DAC';
  const rate = v.rate ? kiloHertz(v.rate) : '';
  $('#dacState').textContent = device.paused ? 'Paused' : !device.on ? awayShort() : v.power ? rate : 'Standby';
  $('#dacStat').classList.toggle('off', !device.on || !v.power);
  $('#dacRate').textContent = device.paused ? 'Paused' : !device.on ? 'No DAC' : v.power ? rate : 'Standby';
  settings.renderStatus();
  showEqPage();
  renderAway();
}

const NEED_DAC = ['home', 'dac', 'rules', 'hotkeys', 'peq'];

/** Without the DAC, the pages that are only for it can't be opened. Home, or one that is open already, says why. */
function renderAway() {
  const { on } = S.dac;
  for (const button of $$('[data-page]')) {
    button.disabled = !on && button.dataset.page !== 'home' && NEED_DAC.includes(button.dataset.page);
    explain(button, button.disabled && whyAway());
  }
  for (const page of [$('#p-rules'), $('#p-hotkeys')]) {
    page.inert = !on;
    page.classList.toggle('dim', !on);
  }
  $('#away').hidden = on || !NEED_DAC.includes(current);
  $('#away').classList.toggle('high', current === 'home');
  $('#away b').textContent = whyAway();
  $('#away button').hidden = !S.dac.paused;
}

/** Only one of the two EQ pages is there: the one for the EQ that is used. */
function showEqPage() {
  const wanted = S.localPeq ? 'peq' : 'eq';
  const button = $('#eqPage');
  if (button.dataset.page === wanted) return;
  const wasOpen = button.dataset.page === current;
  button.dataset.page = wanted;
  $('use', button).setAttribute('href', S.localPeq ? '#i-local' : '#i-wave');
  $('span', button).textContent = S.localPeq ? 'Local PEQ profiles' : 'EAPO profiles';
  if (wasOpen) open(wanted);
}

function open(name) {
  note(''); // it was about the page before
  pages[current].leave?.();
  current = name;
  for (const button of $$('[data-page]')) {
    const chosen = button.dataset.page === name;
    if (chosen) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
  }
  for (const page in pages) $('#p-' + page).hidden = page !== name;
  pages[name].enter?.();
  pages[name].render();
  renderAway();
}

for (const page of Object.values(pages)) page.setUp();
for (const editor of $$('dialog.editor')) stepsIn(editor);
for (const button of $$('[data-page]')) button.onclick = () => open(button.dataset.page);
$('#apo').onclick = () => open('set');
$('#away button').onclick = () => send('resume');
addEventListener('unhandledrejection', (e) => note(e.reason.message));

listen(
  (state) => {
    Object.assign(S, state);
    S.eqs = namesOf('eq').slice(0, -1); // without the last, which is none
    keepVolumes();
    renderFoot();
    home.renderMeters();
    pages[current].render();
    document.body.hidden = false;
  },
  { levels: home.showLevels, spectrum: ({ v }) => hear(v), problem: ({ text }) => note(text) },
);
onCaughtUp(() => pages[current].render());
send('ready');
pages[current].enter?.();
