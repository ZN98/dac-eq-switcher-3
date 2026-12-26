/* The graph on Home: its scales, and the frequency response of the EQ. The app works the response out; this draws it. */

const STEPS = 480;
const LOWEST = 20;
const HIGHEST = 20000;
const WHITE = '#fff';
const RIGHT = '#ff8a61'; // the right side, where it differs from the left
const SHARED = '#a89f9a'; // what both sides have in common, while they differ
const OFF = 'rgb(255 255 255 / 22%)';

/** Where the graph is on the page, and how far down the sound's own scale goes, in dBFS. */
export const FRAME = { x0: 128, x1: 1200, y0: 364, y1: 724 };
const RANGE = 80;

export const FREQUENCIES = Array.from({ length: STEPS + 1 }, (_, i) => LOWEST * (HIGHEST / LOWEST) ** (i / STEPS));

const near = (a, b) => Math.abs(a - b) < 0.05;
const { x0, x1, y0, y1 } = FRAME;
const x = (hz) => x0 + ((x1 - x0) * Math.log10(hz / LOWEST)) / Math.log10(HIGHEST / LOWEST);

const HERTZ = { 20: '20 Hz', 50: '50', 100: '100', 200: '200', 500: '500', 1000: '1k', 2000: '2k', 5000: '5k', 10000: '10k', 20000: '20k' };
const line = (path, strength) => `<path d="${path}" stroke="rgb(255 255 255 / ${strength}%)"/>`;
const text = (at, y, anchor, words) => `<text x="${at}" y="${y}" text-anchor="${anchor}">${words}</text>`;

/** What never changes: the frequencies, and the levels of the sound on the right. */
const SCALES =
  Object.entries(HERTZ)
    .map(([hz, name]) => {
      const at = Math.round(x(+hz)) + (+hz === HIGHEST ? -0.5 : 0.5);
      return line(`M${at} ${y0}V${y1}`, 3.5) + text(x(+hz), 752, +hz === LOWEST ? 'start' : +hz === HIGHEST ? 'end' : 'middle', name);
    })
    .join('') +
  [0, 20, 40, 60, 80].map((db) => text(x1 + 44, y0 + ((y1 - y0) * db) / RANGE + 4, 'start', db ? '−' + db : '0 dBFS')).join('');

/**
 * curves: [both sides, left, right] in dB; both is null if they can't be told apart. No curves: nothing is changed.
 * off: the EQ isn't used, so its curve is only hinted at. bare: without any curve.
 */
export function plot(svg, curves, { off = false, bare = false } = {}) {
  const flat = FREQUENCIES.map(() => 0);
  let [both, left, right] = curves ?? [flat, flat, flat];
  const same = left.every((db, i) => near(db, right[i]));
  if (!both && same) both = left;

  // 12 dB each way, or more if the EQ needs it; cuts below 36 dB run off the edge
  const all = [...(both ?? []), ...left, ...right];
  const reach = Math.max(12, Math.min(60, Math.max(...all)), Math.min(36, -Math.min(...all))) - 1e-6;
  const grid = reach > 12 ? 12 : 6;
  const top = Math.ceil(reach / grid) * grid;
  const y = (db) => y0 + ((y1 - y0) * (top - Math.max(-top, Math.min(top, db)))) / (2 * top);

  let picture = SCALES;
  for (let db = top; db >= -top; db -= grid) {
    const sign = db > 0 ? '+' : db < 0 ? '−' : '';
    picture += line(`M${x0} ${Math.round(y(db)) + 0.5}H${x1}`, db ? 5 : 16) + text(x0 - 12, y(db) + 4, 'end', sign + Math.abs(db) + (db === top ? ' dB' : ''));
  }

  /** A line through the points where wanted(i) is true. */
  const curve = (values, color, wanted = () => true, extra = '') => {
    const at = (i) => `${x(FREQUENCIES[i]).toFixed(1)} ${y(values[i]).toFixed(1)}`;
    let path = '';
    let drawing = false;
    for (let i = 1; i < values.length; i++) {
      if (wanted(i)) path += (drawing ? 'L' : `M${at(i - 1)}L`) + at(i);
      drawing = wanted(i);
    }
    return `<path d="${path}" fill="none" stroke="${off ? OFF : color}" stroke-width="1.6" stroke-linejoin="round"${extra}/>`;
  };

  if (bare) picture += '';
  else if (same) picture += curve(left, WHITE);
  else {
    // where left and right run together for a while, their colours take turns
    const together = joined(left, right);
    const apart = (i) => !together[i];
    const shared = (i) => together[i];
    if (both) picture += curve(both, SHARED);
    picture += curve(left, WHITE, apart) + curve(right, RIGHT, apart);
    picture += curve(left, WHITE, shared) + curve(left, RIGHT, shared, ' stroke-dasharray="12 12" stroke-dashoffset="-12"');
  }
  svg.innerHTML = picture;
}

/** Where two lines are the same for at least 30 pixels. */
function joined(a, b) {
  const result = a.map((_, i) => i > 0 && near(a[i], b[i]) && near(a[i - 1], b[i - 1]));
  for (let from = 1; from < result.length;) {
    let to = from;
    while (to < result.length && result[to] === result[from]) to++;
    if (x(FREQUENCIES[to - 1]) - x(FREQUENCIES[from - 1]) < 30) result.fill(false, from, to);
    from = to;
  }
  return result;
}
