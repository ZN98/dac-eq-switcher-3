/* Settings of the app itself. */

import { infoHtml, row, segments, show, toggle, watch } from './controls.js';
import { $, choose, confirm, dateName, fill, icon, note, read } from './dom.js';
import { call, send } from './host.js';
import { APP_EXPLAINED } from './info.js';
import { peqLimit } from './rate.js';
import { S, eqWorks } from './state.js';
import { editTray, setUpTray } from './tray.js';

/* What is wrong with Equalizer APO: beside the pages, in Settings, and the button that solves it. */
const APO = {
  NotInstalled: ['Not installed', 'Not installed', 'Download'],
  NeedsSetup: ['Setup required', 'Setup required', 'Set up'],
  NotOnDac: ['Not installed', 'Not installed on the DAC', 'Install'],
  OtherEq: ['Another EAPO EQ is on', 'Another EAPO EQ is on', 'Disable'],
  Failed: ['Not working', 'Could not change the EAPO profile', 'Try again'],
};

const page = $('#p-set');
const button = (act, label) => `<button class="btn" data-act="${act}">${label}</button>`;
/** A row that opens something. */
const opens = (act, label, off) =>
  `<button class="opt${off ? ' dim' : ''}" data-act="${act}"${off ? ' disabled' : ''}><span>${label}</span>${icon('chevron')}</button>`;
const card = (title, rows) => `<section><h2>${title}</h2>${rows}</section>`;

export function setUp() {
  setUpTray();
  watch(page, async (key, value) => {
    if (key === 'localPeq' && !(await mayApplyWith(value))) return;
    const [, kind] = key.split('notice.');
    send(kind ? 'notice' : 'option', { key: kind ?? key, value: !!value });
  });
  page.addEventListener('click', async ({ target }) => {
    const pressed = target.closest('[data-act]');
    if (!pressed) return;
    const { act } = pressed.dataset;
    if (act === 'dac.reset') return resetDac();
    if (act === 'app.reset') return resetApp();
    if (act === 'apo.fix' && S.apo === 'OtherEq' && !(await mayTurnOff())) return;
    if (act === 'backup.save') return backUp();
    if (act === 'backup.restore') return restore();
    if (act === 'tray') return editTray();
    if (act === 'licenses') return read('Licenses', await call(act));
    pressed.disabled = true;
    try {
      const message = await call(act);
      if (message) note(message);
    } finally {
      pressed.disabled = false;
    }
  });
}

/** Only one of the two is ever on. */
function mayApplyWith(local) {
  if (!!local === S.localPeq) return false;
  return local
    ? confirm('Switch to Local PEQ?', 'Equalizer APO will be disabled.' + peqLimit(), 'Switch')
    : confirm('Switch to Equalizer APO?', 'Local PEQ will be disabled.', 'Switch');
}

const mayTurnOff = () =>
  confirm(
    'Disable the other EAPO EQ?',
    'Equalizer APO has another EAPO EQ that is not from DAC Control, and both play together. It will only be disabled, not deleted.',
    'Disable',
  );

async function resetDac() {
  const text = 'Its settings and local scenes will be reset to factory defaults.';
  const choice = await choose('Reset DAC?', text, 'Reset settings', 'Reset settings and Local PEQ profiles');
  if (choice == null) return;
  send('dac.reset', { ownEq: choice === 1 });
  note('Resetting the DAC');
}

async function backUp() {
  const file = await call('backup.save');
  if (!file) return;
  const without = S.hasPeq && !S.peqKnown;
  note(`Saved as ${file}${without ? '. The Local PEQ profiles are not in it, because the DAC is not connected' : ''}`);
}

async function restore() {
  const backup = await call('backup.choose');
  if (!backup) return;
  const text = 'Your settings, snapshots, rules, hotkeys and EAPO profiles will be replaced with the ones in the backup.';
  const away = backup.local && S.peqReadOnly; // or a DAC without them
  const choice = await choose(
    `Restore the backup of ${dateName(backup.day)}?`,
    away && S.hasPeq ? `${text} The Local PEQ profiles cannot be restored, because the DAC is not connected.` : text,
    'Restore',
    ...(backup.local && !away ? ['Restore with Local PEQ profiles'] : []),
  );
  if (choice == null) return;
  await call('backup.restore', { local: choice === 1 });
  note('Backup restored');
}

async function resetApp() {
  const text = 'Your EAPO profiles, snapshots, rules and hotkeys are kept unless you delete everything.';
  const choice = await choose('Reset DAC Control?', text, 'Reset settings', 'Delete everything');
  if (choice == null) return;
  await call('app.reset', { all: choice === 1 });
  note(choice === 1 ? 'Everything deleted. The EAPO profiles are in the Recycle Bin' : 'Settings reset');
}

/** What the EQ is applied with, and whether it works, beside the pages. */
export function renderStatus() {
  const status = $('#apo');
  const wrong = !S.localPeq && APO[S.apo];
  status.disabled = !wrong;
  const on = S.eqOn && eqWorks();
  status.className = 'stat' + (wrong ? ' bad' : on ? '' : ' off');
  $('#eqWith').textContent = S.localPeq ? 'Local PEQ' : 'Equalizer APO';
  $('i', status).textContent = S.localPeq ? 'PEQ' : 'EAPO';
  $('.v', status).textContent = wrong ? wrong[0] : on ? 'On' : 'Off';
}

export function render() {
  const local = S.localPeq;
  const wrong = !local && APO[S.apo];
  const apo = `<div class="opt${local ? ' dim' : ''}${wrong ? ' bad' : ''}"><span>Equalizer APO</span><span class="push${local ? '' : ' ok'}">${local ? 'Off' : wrong ? wrong[1] : 'Configured'}</span>${wrong ? button('apo.fix', wrong[2]) : ''}</div>`;
  const { firmware, newFirmware } = S.dac;
  const update = newFirmware
    ? row('Firmware update', `<span class="push">${newFirmware} is available</span>${button('firmware.page', 'Update')}`)
    : '';
  const anew = fill(
    page,
    `<header><div><span class="version">DAC Control <b>${S.version}</b></span>` +
      (S.update
        ? `<span>${S.update} is available</span><button class="btn main" data-act="update.install">Update</button>`
        : '<button class="btn" data-act="update.check">Check for updates</button>') +
      '</div></header><div class="col">' +
      card(
        'General',
        toggle('start', 'Start with Windows') + toggle('updates', 'Check for updates automatically') + opens('tray', 'Tray icon menu'),
      ) +
      card(
        'EQ',
        (S.hasPeq
          ? segments('localPeq', 'EQ mode', [
              [1, 'Local PEQ'],
              [0, 'Equalizer APO'],
            ])
          : '') +
          apo +
          opens('apo.selector', 'Equalizer APO Device Selector', local) +
          toggle('repair', 'Automatically restore Equalizer APO on the DAC'),
      ) +
      card(
        S.dac.name ?? 'DAC',
        row('Firmware', `<span>${firmware ?? 'Unknown'}</span>`) + update + opens('dac.reset', 'Reset DAC', !S.dac.on),
      ) +
      '</div><div class="col">' +
      card(
        'Backup and reset',
        opens('backup.save', 'Back up DAC Control') + opens('backup.restore', 'Restore backup') + opens('app.reset', 'Reset DAC Control'),
      ) +
      card('About', opens('about.project', 'Project page on GitHub') + opens('about.log', 'Open log') + opens('licenses', 'Licenses')) +
      // last, so that nothing moves when there are more of them
      card(
        'Notifications',
        toggle('notify', 'Allow notifications') +
          (S.set.notify ? S.notices.map(({ key, name }) => toggle('notice.' + key, name)).join('') : ''),
      ) +
      '</div>',
  );
  if (anew)
    for (const key of APP_EXPLAINED) {
      const row = $(`button[data-act="${key}"]`, page) ?? $(`[data-key="${key}"]`, page)?.closest('.opt');
      row?.firstElementChild.insertAdjacentHTML('beforeend', infoHtml(key, row.matches('button')));
    }
  const notices = Object.fromEntries(S.notices.map(({ key, on }) => ['notice.' + key, on]));
  show(page, { ...S.set, ...notices, localPeq: +local }, local ? ['repair', 'notice.apo'] : []);
}
