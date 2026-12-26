/* Settings of the app itself. */

import { row, segments, show, toggle, watch } from './controls.js';
import { $, choose, fill, icon, note } from './dom.js';
import { call, send } from './host.js';
import { S, eqWorks } from './state.js';
import { setUpTray, trayHtml } from './tray.js';

/* What is wrong with Equalizer APO: beside the pages, in Settings, and the button that solves it. */
const APO = {
  NotInstalled: ['Not installed', 'Not installed', 'Download'],
  NeedsSetup: ['Needs setup', 'Needs a one-time setup', 'Set up'],
  NotOnDac: ['Not on the DAC', 'Not on the DAC', 'Fix'],
  OtherEq: ['Another EQ is on', 'Also applying another EQ', 'Turn it off'],
  Failed: ['Not working', "Couldn't be updated", 'Try again'],
};

const page = $('#p-set');
const button = (act, label) => `<button class="btn" data-act="${act}">${label}</button>`;
/** A row that opens something. */
const opens = (act, label, off) =>
  `<button class="opt${off ? ' dim' : ''}" data-act="${act}"${off ? ' disabled' : ''}><span>${label}</span>${icon('chevron')}</button>`;
const card = (title, rows) => `<section><h2>${title}</h2>${rows}</section>`;

export function setUp() {
  setUpTray(page);
  watch(page, (key, value) => {
    const [, kind] = key.split('notice.');
    send(kind ? 'notice' : 'option', { key: kind ?? key, value: !!value });
  });
  page.addEventListener('click', async ({ target }) => {
    const pressed = target.closest('[data-act]');
    if (!pressed) return;
    const { act } = pressed.dataset;
    if (act === 'dac.reset') return resetDac();
    pressed.disabled = true;
    try {
      const message = await call(act);
      if (message) note(message);
    } finally {
      pressed.disabled = false;
    }
  });
}

async function resetDac() {
  const text = 'Its settings and scenes go back to how it came. Include the PEQs stored in the DAC?';
  const choice = await choose('Factory reset the DAC?', text, 'Include PEQs', 'Settings only');
  if (choice == null) return;
  send('dac.reset', { ownEq: choice === 0 });
  note('Resetting the DAC');
}

/** What the EQ is applied with, and whether it works, beside the pages. */
export function renderStatus() {
  const status = $('#apo');
  const wrong = !S.localPeq && APO[S.apo];
  status.disabled = !wrong;
  const on = S.eqOn && eqWorks();
  status.className = 'stat' + (wrong ? ' bad' : on ? '' : ' off');
  $('#eqWith').textContent = S.localPeq ? 'Local PEQ' : 'Equalizer APO';
  $('.v', status).textContent = wrong ? wrong[0] : on ? 'On' : 'Off';
}

export function render() {
  if (page.querySelector('.drag')) return;
  const local = S.localPeq;
  const wrong = !local && APO[S.apo];
  const apo = `<div class="opt${local ? ' dim' : ''}${wrong ? ' bad' : ''}"><span>Equalizer APO</span><span class="push${local ? '' : ' ok'}">${local ? 'Off' : wrong ? wrong[1] : 'On'}</span>${wrong ? button('apo.fix', wrong[2]) : ''}</div>`;
  const firmware = `<span>${S.dac.firmware ?? 'Unknown'}</span>`;
  fill(
    page,
    `<header><span class="version">DAC Control <b>${S.version}</b></span>` +
      (S.update
        ? `<span class="push">${S.update} is available</span><button class="btn main" data-act="update.install">Install</button>`
        : '<button class="btn push" data-act="update.check">Check for updates</button>') +
      '</header><div class="col">' +
      card('General', toggle('start', 'Start with Windows') + toggle('updates', 'Check for updates automatically')) +
      card(
        'EQ',
        (S.hasPeq ? segments('localPeq', 'Apply EQ with', ['Equalizer APO', 'Local PEQ']) : '') +
          apo +
          opens('apo.selector', 'Device Selector', local) +
          toggle('repair', 'Restore if Windows removes it'),
      ) +
      card(S.dac.name ?? 'DAC', row('Firmware', firmware) + opens('dac.reset', 'Factory reset', !S.dac.on)) +
      '</div><div class="col">' +
      card(
        'Notifications',
        toggle('notify', 'Allow notifications') + S.notices.map(({ key, name }) => toggle('notice.' + key, name)).join(''),
      ) +
      trayHtml() +
      '</div>',
  );
  const notices = Object.fromEntries(S.notices.map(({ key, on }) => ['notice.' + key, on]));
  const idle = [...(S.set.notify ? [] : Object.keys(notices)), ...(local ? ['repair', 'notice.apo'] : [])];
  show(page, { ...S.set, ...notices, localPeq: +local }, idle);
}
