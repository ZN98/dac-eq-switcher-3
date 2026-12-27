/* The spectrum of what plays, behind the graph on Home. The app hears the sound after the EQ and sends heights; this makes
   them a line that moves smoothly: up at once, down slowly, as analyzers in studio software do. */

import { $ } from './dom.js';
import { HOME } from './graph.js';
import { send } from './host.js';

const NEWS_MS = 200; // without any, it falls to nothing
const RISE_MS = 28; // to about two thirds of the way
const FALL_MS = 320;
const ROUND = 4; // over how many points it is rounded, 24 to an octave
const canvas = $('#spectrum');
let wanted = [];
let shown = [];
let told = 0;
let last = 0;
let running = false;

/* The app's orange, let through this much */
const ACCENT = getComputedStyle(document.documentElement).getPropertyValue('--accent');
const accent = (percent) => `rgb(from ${ACCENT} r g b / ${percent}%)`;

const clear = () => (shown = wanted.map(() => 0));

/** Whether Home is open. The app only listens then. */
export function showSpectrum(value) {
  send('spectrum', { value });
  if (!value) clear();
}

/** heights: 0 (-80 dBFS) to 100 (0 dBFS), evenly spread from the left of the graph to the right. */
export function hear(heights) {
  wanted = heights;
  if (shown.length !== heights.length) clear();
  told = performance.now();
  if (running) return;
  running = true;
  last = told;
  requestAnimationFrame(move);
}

function move(now) {
  const passed = Math.max(0, Math.min(100, now - last)); // a frame's time can be from before the sound came
  last = Math.max(now, last);
  const silent = now - told > NEWS_MS;
  const rise = 1 - Math.exp(-passed / RISE_MS);
  const fall = 1 - Math.exp(-passed / FALL_MS);
  shown = shown.map((height, i) => {
    const to = silent ? 0 : wanted[i];
    return height + (to - height) * (to > height ? rise : fall);
  });
  draw();
  running = !silent || shown.some((height) => height > 0.3);
  if (running) requestAnimationFrame(move);
  else canvas.getContext('2d').clearRect(0, 0, canvas.width, canvas.height);
}

/* How much each of its neighbours counts for a height, so that it is a soft hill and not a saw */
const PARTS = Array.from({ length: ROUND * 4 + 1 }, (_, k) => [k - ROUND * 2, Math.exp(-(((k - ROUND * 2) / ROUND) ** 2))]);

function rounded(_, i) {
  let sum = 0;
  let whole = 0;
  for (const [away, part] of PARTS) {
    if (!(i + away in shown)) continue;
    sum += part * shown[i + away];
    whole += part;
  }
  return sum / whole / 100;
}

function draw() {
  const sharp = devicePixelRatio;
  const { clientWidth: width, clientHeight: height } = canvas;
  if (canvas.width !== Math.round(width * sharp) || canvas.height !== Math.round(height * sharp)) {
    canvas.width = Math.round(width * sharp);
    canvas.height = Math.round(height * sharp);
  }
  const g = canvas.getContext('2d');
  g.setTransform(sharp, 0, 0, sharp, 0, 0);
  g.clearRect(0, 0, width, height);
  const { x0, x1, y0, y1 } = HOME;
  const x = (i) => x0 + ((x1 - x0) * i) / (shown.length - 1);
  const y = shown.map(rounded).map((height) => y1 - (y1 - y0) * height);
  const line = new Path2D(`M${x0} ${y[0]}`);
  for (let i = 1; i < y.length; i++) line.quadraticCurveTo(x(i - 1), y[i - 1], (x(i - 1) + x(i)) / 2, (y[i - 1] + y[i]) / 2);
  line.lineTo(x1, y.at(-1));
  const area = new Path2D(line);
  area.lineTo(x1, y1);
  area.lineTo(x0, y1);
  const shade = g.createLinearGradient(0, y0, 0, y1);
  shade.addColorStop(0, accent(12));
  shade.addColorStop(0.5, accent(7));
  shade.addColorStop(1, accent(1));
  g.fillStyle = shade;
  g.fill(area);
  g.strokeStyle = accent(85);
  g.lineWidth = 1.5;
  g.stroke(line);
}
