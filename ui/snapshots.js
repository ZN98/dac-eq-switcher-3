/* Snapshots, on Home: everything at once, unlike the DAC's own scenes, which only have its input, output and volume.
   The app tells their names (snapshots) and the one in use (snapshot), which is the last one recalled as
   long as everything it set is as it says. A snapshot keeps values, never another one or a scene. */

import { $, about, askName, confirm, esc, fill, icon, menu, unused } from './dom.js';
import { call } from './host.js';
import { FIXED_WITHIN, S } from './state.js';

const button = $('#snapshot');
const MAX_NAME = 30;

const explainSnapshots = () =>
  about(
    'Snapshots',
    'A snapshot saves your complete setup under a name, so you can switch back to it at any time. For example, you can keep one for headphones and one for speakers, each with its own output, volume and EQ.',
    'Each snapshot includes',
    [
      ['DAC', 'All settings on the DAC settings page'],
      ['EQ', 'EQ mode, EAPO or Local PEQ profile, and whether the EQ is on'],
      ['Windows', 'Sample rate and bit depth'],
    ],
    [
      'Recalling a snapshot applies all of these settings at once. Its name appears on the button until you change a setting other than the volume. The snapshot itself only changes when you choose Overwrite in its ⋯ menu.',
      'A snapshot loads the EQ profile but does not save or change its filters or preamp. Rules and hotkeys are not affected.',
      S.dac.scenes
        ? 'Snapshots are stored in the app, not in the DAC. Local scenes (C1, C2 and C3) are stored in the DAC and save only the Input, Output and Volume settings.'
        : 'Snapshots are stored in the app, not in the DAC.',
    ],
  );

export function setUpSnapshots() {
  button.onclick = choose;
  $('#aboutSnapshots').innerHTML = icon('info');
  $('#aboutSnapshots').onclick = explainSnapshots;
}

export function renderSnapshots() {
  fill(button, `<span>${esc(S.snapshot ?? 'Snapshots')}</span>${icon('down')}`);
  button.classList.toggle('on', !!S.snapshot);
  button.ariaLabel = S.snapshot ? `Snapshot: ${S.snapshot}` : 'Snapshots';
  button.disabled = !S.snapshots; // until the app has them
}

function choose() {
  const items = S.snapshots.map((name) => ({ label: name, name, act: () => call('snapshot.recall', { name }), more: () => more(name) }));
  menu(
    button,
    [[{ items }, { items: [{ label: 'Save as new snapshot', picture: icon('plus'), act: create }] }].filter((group) => group.items.length)],
    items.find(({ name }) => name === S.snapshot),
  );
}

const more = (name) =>
  menu(button, [
    { label: 'Overwrite', act: () => overwrite(name) },
    { label: 'Rename', act: () => rename(name) },
    { label: 'Delete', act: () => remove(name) },
  ]);

const ask = (title, value, ok, own) => askName({ title, value, ok, own, taken: S.snapshots, max: MAX_NAME });

/** Recalled, it plays at full volume. */
const mayKeepFixed = () =>
  !S.v.fixed ||
  confirm(`Save with ${FIXED_WITHIN}?`, 'Line out and optical will play at full volume when this snapshot is recalled.', 'Continue');

async function create() {
  if (!(await mayKeepFixed())) return;
  const name = await askName({
    title: 'New snapshot',
    text: 'Saves all DAC settings, the EQ mode, the EAPO or Local PEQ profile, the sample rate and the bit depth.',
    value: unused('Snapshot', S.snapshots),
    ok: 'Save',
    taken: S.snapshots,
    max: MAX_NAME,
  });
  if (name) await call('snapshot.save', { name });
}

async function overwrite(name) {
  if (!(await confirm(`Overwrite the snapshot ${name}?`, 'It will be replaced with the current settings.', 'Overwrite'))) return;
  if (await mayKeepFixed()) await call('snapshot.save', { name });
}

async function rename(from) {
  const name = await ask('Rename snapshot', from, 'Rename', from);
  if (name && name !== from) await call('snapshot.rename', { from, name });
}

async function remove(name) {
  const used = [...S.hotkeys, ...S.tray].some((item) => item.do.some(({ t, v, how }) => t === 'snapshot' && how === 'set' && v === name));
  const also = used ? 'Hotkeys and menu items that recall it will also be deleted.' : '';
  if (await confirm(`Delete the snapshot ${name}?`, also, 'Delete')) await call('snapshot.delete', { name });
}
