/* What the filters of the DAC's own EQ do to the sound, with the usual formulas (Audio EQ Cookbook). It is worked out here, so that
   the curve follows a point while it is dragged. */

const RATE = 48000;

/** The two sides of a filter: [b0, b1, b2, a0, a1, a2]. */
function sides({ t, fc, g, q }) {
  const a = 10 ** (g / 40);
  const w = (2 * Math.PI * Math.min(fc, RATE / 2 - 1)) / RATE;
  const cos = Math.cos(w);
  const alpha = Math.sin(w) / (2 * q);
  if (t === 'PK') return [1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a];
  if (t === 'LP' || t === 'HP') {
    const up = t === 'HP' ? -1 : 1;
    const outer = (1 - up * cos) / 2;
    return [outer, up * 2 * outer, outer, 1 + alpha, -2 * cos, 1 - alpha];
  }
  // a shelf; a high one is a low one mirrored
  const d = t === 'HS' ? -1 : 1;
  const root = 2 * Math.sqrt(a) * alpha;
  const plus = a + 1;
  const minus = d * (a - 1) * cos;
  return [
    a * (plus - minus + root),
    d * 2 * a * (a - 1 - d * plus * cos),
    a * (plus - minus - root),
    plus + minus + root,
    -d * 2 * (a - 1 + d * plus * cos),
    plus + minus - root,
  ];
}

const power = (x, y, z, w) => (x + y * Math.cos(w) + z * Math.cos(2 * w)) ** 2 + (y * Math.sin(w) + z * Math.sin(2 * w)) ** 2;

/** The curve of one side in dB at these frequencies. side: { pre, f: filters }. */
export function response({ pre, f }, frequencies) {
  const filters = f.filter(({ on }) => on).map(sides);
  return frequencies.map((hz) => {
    const w = (2 * Math.PI * hz) / RATE;
    return filters.reduce((db, [b0, b1, b2, a0, a1, a2]) => {
      return db + 10 * Math.log10(Math.max(1e-12, power(b0, b1, b2, w) / power(a0, a1, a2, w)));
    }, pre);
  });
}

/** What the graph draws for one of the DAC's EQs: both sides together, left and right. */
export function curvesOf(eq, frequencies) {
  const left = response(eq.L, frequencies);
  return eq.both ? [left, left, left] : [null, left, response(eq.R, frequencies)];
}
