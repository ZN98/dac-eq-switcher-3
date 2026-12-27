/* The kinds of filter: their names, pictures, and what changes when one becomes another. */

/** [type, name, what it does]. Shelves can be set by the centre of their slope or by the corner where it starts. */
export const TYPES = [
  ['PK', 'Peak', 'Boosts or attenuates frequencies around the center frequency.'],
  ['LS', 'Low shelf', 'Boosts or attenuates frequencies below the center frequency of the slope.'],
  ['HS', 'High shelf', 'Boosts or attenuates frequencies above the center frequency of the slope.'],
  ['LSc', 'Low shelf (corner)', 'Boosts or attenuates frequencies below the corner frequency of the slope.'],
  ['HSc', 'High shelf (corner)', 'Boosts or attenuates frequencies above the corner frequency of the slope.'],
  ['LP', 'Low-pass', 'Attenuates frequencies above the cutoff frequency.'],
  ['HP', 'High-pass', 'Attenuates frequencies below the cutoff frequency.'],
  ['BP', 'Band-pass', 'Attenuates frequencies outside a band around the center frequency.'],
  ['NO', 'Notch', 'Attenuates a narrow band around the center frequency.'],
  ['AP', 'All-pass', 'Changes the phase without affecting the level.'],
];

const isShelf = (type) => type[1] === 'S';
export const hasGain = (type) => type === 'PK' || isShelf(type);
export const typeName = (type) => TYPES.find(([t]) => t === type)[1];

const SHAPES = {
  PK: 'M2 13H7C11 13 11 4 14 4S17 13 21 13H26',
  LS: 'M2 4H7C14 4 14 13 21 13H26',
  HS: 'M2 13H7C14 13 14 4 21 4H26',
  LP: 'M2 5H13C19 5 21 9 23 15',
  HP: 'M26 5H15C9 5 7 9 5 15',
  BP: 'M4 15L10 4H18L24 15',
  NO: 'M2 4H9C13 4 13 15 14 15S15 4 19 4H26',
  AP: 'M2 9.5H9M19 9.5H26M11 15L17 4',
};
const EXTRA = {
  LSc: '<circle class="dot" cx="19.5" cy="12.7" r="2.6"/>',
  HSc: '<circle class="dot" cx="8.5" cy="12.7" r="2.6"/>',
  AP: '<circle cx="14" cy="9.5" r="5"/>',
};
export const shape = (type) =>
  `<svg class="shape" viewBox="0 0 28 19" aria-hidden="true"><path d="${SHAPES[type.slice(0, 2)]}"/>${EXTRA[type] ?? ''}</svg>`;

/** How far the corner of a shelf is from its centre, as a factor. */
function cornerFactor({ g, q }) {
  const a = 10 ** (g / 40);
  const slope = 1 / ((1 / (q * q) - 2) / (a + 1 / a) + 1);
  return 10 ** (Math.abs(g) / 80 / slope);
}

/** Changes the type. Between shelves set by centre and by corner the sound stays the same; otherwise Q starts at what is usual. */
export function retype(filter, type) {
  const old = filter.t;
  if (isShelf(old) && isShelf(type)) {
    if (old.length !== type.length) {
      const up = (type.length === 2) === (type[0] === 'L');
      const factor = cornerFactor(filter);
      filter.fc = +(up ? filter.fc * factor : filter.fc / factor).toFixed(2);
    }
  } else if (isShelf(type)) filter.q = 0.71;
  else if (type === 'LP' || type === 'HP') filter.q = 0.7071;
  else if (type === 'NO') filter.q = 30;
  else if (['LP', 'HP', 'NO'].includes(old) || isShelf(old)) filter.q = type === 'PK' ? 1.41 : 0.71;
  filter.t = type;
}

const flat = (fc) => ({ t: 'PK', fc, g: 0, q: 1.41, on: true });

/** What a new tab starts with. */
export const flatFilters = () => [63, 160, 400, 1000, 2500, 6300].map(flat);

/** A flat filter in the widest gap between the others. */
export function filterInGap(filters) {
  const used = filters.map((f) => f.fc).filter((fc) => fc >= 20 && fc <= 20000);
  if (!used.length) return flat(1000);
  const edges = [20, ...used.sort((a, b) => a - b), 20000];
  let at = 0;
  let widest = 0;
  for (let i = 1; i < edges.length; i++) {
    const width = edges[i] / edges[i - 1];
    if (width > widest) {
      widest = width;
      at = Math.sqrt(edges[i] * edges[i - 1]);
    }
  }
  const round = at >= 1000 ? 100 : at >= 100 ? 10 : 1;
  return flat(Math.round(at / round) * round);
}
