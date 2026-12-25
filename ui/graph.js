/* The frequency response on Home. The app works it out; this draws it. */

const STEPS = 480;
const LOWEST = 20;
const HIGHEST = 20000;
const BOTH = '#5b9cf5'; // left and right are white and red, as on audio plugs
const LEFT = '#e8eaed';
const RIGHT = '#ee5f5b';
const NONE = '#6b7078';

export const FREQUENCIES = Array.from({ length: STEPS + 1 }, (_, i) => LOWEST * (HIGHEST / LOWEST) ** (i / STEPS));

const near = (a, b) => Math.abs(a - b) < 0.05;

/** curves: [both sides, left, right] in dB; both is null if they can't be told apart. No curves: nothing is changed. */
export function plot(svg, curves) {
  const width = svg.clientWidth;
  const height = svg.clientHeight;
  if (!width) return;
  const flat = FREQUENCIES.map(() => 0);
  let [both, left, right] = curves ?? [flat, flat, flat];
  if (!both && left.every((db, i) => near(db, right[i]))) both = left;

  // 12 dB each way, or more if the EQ needs it; cuts below 36 dB run off the edge
  const all = [...(both ?? []), ...left, ...right];
  const reach = Math.max(12, Math.min(60, Math.max(...all)), Math.min(36, -Math.min(...all))) - 1e-6;
  const grid = reach > 24 ? 12 : reach > 12 ? 6 : 3;
  const top = Math.ceil(reach / grid) * grid;

  const x0 = 50;
  const x1 = width - 22;
  const y0 = 12;
  const y1 = height - 28;
  const x = (hz) => x0 + ((x1 - x0) * Math.log10(hz / LOWEST)) / Math.log10(HIGHEST / LOWEST);
  const y = (db) => y0 + ((y1 - y0) * (top - Math.max(-top, Math.min(top, db)))) / (2 * top);

  let picture = '';
  for (let db = top; db >= -top; db -= grid) {
    const sign = db > 0 ? '+' : db < 0 ? '−' : '';
    picture += `<path d="M${x0} ${y(db)}H${x1}" stroke="${db ? '#23262a' : '#4a4f57'}"/><text x="${x0 - 8}" y="${y(db) + 4}" text-anchor="end">${sign}${Math.abs(db)} dB</text>`;
  }
  for (const hz of [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000]) {
    const label = hz < 1000 ? hz + ' Hz' : hz / 1000 + ' kHz';
    picture += `<path d="M${x(hz)} ${y0}V${y1}" stroke="#23262a"/><text x="${x(hz)}" y="${height - 7}" text-anchor="middle">${label}</text>`;
  }

  /** A line through the points where wanted(i) is true. */
  const line = (values, color, wanted = () => true, extra = '') => {
    const at = (i) => `${x(FREQUENCIES[i]).toFixed(1)} ${y(values[i]).toFixed(1)}`;
    let path = '';
    let drawing = false;
    for (let i = 1; i < values.length; i++) {
      if (wanted(i)) path += (drawing ? 'L' : `M${at(i - 1)}L`) + at(i);
      drawing = wanted(i);
    }
    return `<path d="${path}" fill="none" stroke="${color}" stroke-width="2.2" stroke-linejoin="round"${extra}/>`;
  };

  if (!curves) picture += line(flat, NONE);
  else {
    // where left and right run together for a while, white and red take turns; what both share is drawn on top
    const together = joined(left, right, x);
    const apart = (i) => !together[i];
    const shared = (i) => together[i];
    picture += line(left, LEFT, apart) + line(right, RIGHT, apart);
    picture += line(left, LEFT, shared) + line(left, RIGHT, shared, ' stroke-dasharray="12 12" stroke-dashoffset="-12"');
    if (both) picture += line(both, BOTH);
  }
  svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
  svg.innerHTML = picture;
}

/** Where two lines are the same for at least 30 pixels. */
function joined(a, b, x) {
  const result = a.map((_, i) => i > 0 && near(a[i], b[i]) && near(a[i - 1], b[i - 1]));
  for (let from = 1; from < result.length;) {
    let to = from;
    while (to < result.length && result[to] === result[from]) to++;
    if (x(FREQUENCIES[to - 1]) - x(FREQUENCIES[from - 1]) < 30) result.fill(false, from, to);
    from = to;
  }
  return result;
}
