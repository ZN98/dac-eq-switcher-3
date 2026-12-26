/* Starts the page and shows the state in it whenever the app sends it. */

import { $, $$, note } from './dom.js';
import { listen, send } from './host.js';
import { S, kiloHertz } from './state.js';
import * as home from './home.js';
import * as dac from './dac.js';
import * as eq from './eq.js';
import * as rules from './rules.js';
import * as hotkeys from './hotkeys.js';
import * as settings from './settings.js';
import { hear } from './spectrum.js';
import { keepVolumes, onCaughtUp } from './volume.js';
import './tips.js';

const pages = { home, dac, eq, rules, hotkeys, set: settings };
let current = 'home';

function renderFoot() {
  const { dac: device, v } = S;
  $('#dacName').textContent = device.name ?? 'DAC';
  const rate = v.rate ? kiloHertz(v.rate) : '';
  $('#dacState').textContent = device.paused ? 'Paused' : !device.on ? 'Not connected' : v.power ? rate : 'Standby';
  $('#dacStat').classList.toggle('off', !device.on || !v.power);
  $('#dacRate').textContent = device.on && v.power ? rate : '';
  settings.renderStatus();
  $('[data-page=eq]').disabled = S.localPeq;
  if (S.localPeq && current === 'eq') open('set');
}

function open(name) {
  pages[current].leave?.();
  current = name;
  for (const button of $$('[data-page]')) {
    const chosen = button.dataset.page === name;
    if (chosen) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
    $('#p-' + button.dataset.page).hidden = !chosen;
  }
  pages[name].enter?.();
  pages[name].render();
}

for (const page of Object.values(pages)) page.setUp();
for (const button of $$('[data-page]')) button.onclick = () => open(button.dataset.page);
$('#apo').onclick = () => open('set');
addEventListener('unhandledrejection', (e) => note(e.reason.message));

listen(
  (state) => {
    Object.assign(S, state);
    keepVolumes();
    renderFoot();
    pages[current].render();
    document.body.hidden = false;
  },
  { levels: home.showLevels, spectrum: ({ v }) => hear(v) },
);
onCaughtUp(() => pages[current].render());
send('ready');
pages[current].enter?.();
