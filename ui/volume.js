/* Setting volumes. Anything loud is asked about once, when it is set by hand. */

import { $, confirm } from './dom.js';
import { send } from './host.js';
import { S, LOUD, highest, snap } from './state.js';

/** Both volumes as they would be, louder one first. Linked volumes move together. */
function loudest(key, db) {
  const other = key === 'vol' ? 'optVol' : 'vol';
  return S.v.link ? Math.max(db, Math.min(0, S.v[other] + db - S.v[key])) : db;
}

const becomesLoud = (key, db) => loudest(key, db) > LOUD && loudest(key, S.v[key]) <= LOUD;

export async function setVolume(key, db) {
  if ($('#dialog').open) return;
  db = Math.min(snap(db), highest(key));
  if (becomesLoud(key, db) && !(await confirm(`Set volume to ${db} dB?`, '', 'Set volume'))) return;
  send('set', { key, value: db });
}

/** While a slider or the dial is being moved: it stops before loud, and setVolume asks when it is let go. Returns the volume set. */
export function slideVolume(key, db) {
  db = Math.min(snap(db), highest(key));
  if (!becomesLoud(key, db)) send('set', { key, value: db });
  return db;
}
