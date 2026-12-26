/* Settings of the app itself. */

import { row, show, toggle, watch } from './controls.js';
import { $, choose, fill, note } from './dom.js';
import { call, send } from './host.js';
import { S } from './state.js';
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
const button = (act, label, off) => `<button class="btn" data-act="${act}"${off ? ' disabled' : ''}>${label}</button>`;
const card = (title, rows) => `<section class="card"><div class="head"><h2>${title}</h2></div>${rows}</section>`;

export function setUp() {
  setUpTray(page);
  watch(page, (key, value) => {
    const [, kind] = key.split('notice.');
    send(kind ? 'notice' : 'option', { key: kind ?? key, value: !!value });
  });
  page.addEventListener('click', async ({ target }) => {
    const act = target.dataset.act;
    if (!act) return;
    if (act === 'dac.reset') return resetDac();
    target.disabled = true;
    try {
      const message = await call(act);
      if (message) note(message);
    } finally {
      target.disabled = false;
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

/** Equalizer APO's state beside the pages. */
export function renderStatus() {
  const status = $('#apo');
  const wrong = APO[S.apo];
  status.disabled = !wrong;
  status.className = 'stat' + (wrong ? ' bad' : S.eqOn ? '' : ' off');
  fill($('.v', status), wrong ? wrong[0] : S.eqOn ? 'Active' : 'EQ off');
}

export function render() {
  if (page.querySelector('.drag')) return;
  const wrong = APO[S.apo];
  const version = S.update
    ? row(`Version ${S.update} is available`, button('update.install', 'Install'))
    : row('Version ' + S.version, button('update.check', 'Check now'));
  fill(
    page,
    '<div class="col">' +
      card(
        'General',
        toggle('start', 'Start with Windows') +
          toggle('updates', 'Check for updates') +
          version +
          row(`${S.dac.name ?? 'DAC'} firmware`, `<span class="muted">${S.dac.firmware ?? 'Unknown'}</span>`) +
          row('Factory reset DAC', button('dac.reset', 'Reset', !S.dac.on)),
      ) +
      card(
        'Equalizer APO',
        (wrong ? row(wrong[1], button('apo.fix', wrong[2])) : '') +
          row('Device Selector', button('apo.selector', 'Open')) +
          toggle('repair', 'Restore if Windows removes it'),
      ) +
      card(
        'Notifications',
        toggle('notify', 'Allow notifications') + S.notices.map(({ key, name }) => toggle('notice.' + key, name)).join(''),
      ) +
      '</div><div class="col">' +
      trayHtml() +
      '</div>',
  );
  const notices = Object.fromEntries(S.notices.map(({ key, on }) => ['notice.' + key, on]));
  show(page, { ...S.set, ...notices }, S.set.notify ? [] : Object.keys(notices));
}
