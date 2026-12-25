/* Settings of the app itself. */

import { row, show, toggle, watch } from './controls.js';
import { $, fill, note } from './dom.js';
import { call, send } from './host.js';
import { S } from './state.js';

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
const card = (title, rows) => `<div class="col"><section class="card"><div class="head"><h2>${title}</h2></div>${rows}</section></div>`;

export function setUp() {
  watch(page, (key, value) => send('option', { key, value: !!value }));
  page.addEventListener('click', async ({ target }) => {
    const act = target.dataset.act;
    if (!act) return;
    if (act.startsWith('apo.')) return send(act);
    target.disabled = true;
    try {
      const message = await call(act);
      if (message) note(message);
    } finally {
      target.disabled = false;
    }
  });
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
  const wrong = APO[S.apo];
  const version = S.update
    ? row(`Version ${S.update} is available`, button('update.install', 'Install'))
    : row('Version ' + S.version, button('update.check', 'Check now'));
  fill(
    page,
    card(
      'General',
      toggle('start', 'Start with Windows') +
        toggle('tell', 'Notify me when a rule changes something') +
        toggle('updates', 'Check for updates') +
        version +
        row(`${S.dac.name ?? 'DAC'} firmware`, `<span class="muted">${S.dac.firmware ?? 'Unknown'}</span>`),
    ) +
      card(
        'Equalizer APO',
        (wrong ? row(wrong[1], button('apo.fix', wrong[2])) : '') +
          row('Device Selector', button('apo.selector', 'Open')) +
          toggle('repair', 'Restore if Windows removes it'),
      ),
  );
  show(page, S.set);
}
