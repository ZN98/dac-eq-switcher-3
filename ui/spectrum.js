/* The spectrum of what plays, behind the graph on Home. The app hears the sound after the EQ and sends heights; this makes
   them move smoothly: up at once, down slowly, as analyzers in studio software do. */

import { $ } from './dom.js';
import { FRAME } from './graph.js';
import { send } from './host.js';

const FALL_MS = 260; // to about a third
const RISE_MS = 45;
const NEWS_MS = 200; // without any, it falls to nothing
const canvas = $('#spectrum');
let wanted = [];
let shown = [];
let told = 0;
let last = 0;
let running = false;

/** Whether Home is open. The app only listens then. */
export function showSpectrum(value) {
  send('spectrum', { value });
  if (!value) shown = shown.map(() => 0);
}

/** heights: 0 (-80 dBFS) to 100 (0 dBFS), evenly spread from the left of the graph to the right. */
export function hear(heights) {
  wanted = heights;
  if (shown.length !== heights.length) shown = heights.map(() => 0);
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

/** A little of its neighbours, so that it is a soft hill and not a saw. */
const SOFT = [1, 2, 3, 2, 1];
const softened = (i) => SOFT.reduce((sum, part, k) => sum + part * shown[Math.max(0, Math.min(shown.length - 1, i + k - 2))], 0) / 900;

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
  const { x0, x1, y0, y1 } = FRAME;
  const x = (i) => x0 + ((x1 - x0) * i) / (shown.length - 1);
  const y = shown.map((_, i) => y1 - (y1 - y0) * softened(i));
  const line = new Path2D(`M${x0} ${y[0]}`);
  for (let i = 1; i < shown.length; i++) line.quadraticCurveTo(x(i - 1), y[i - 1], (x(i - 1) + x(i)) / 2, (y[i - 1] + y[i]) / 2);
  line.lineTo(x1, y.at(-1));
  const area = new Path2D(line);
  area.lineTo(x1, y1);
  area.lineTo(x0, y1);
  const shade = g.createLinearGradient(0, 251.5, 0, 770);
  shade.addColorStop(0, 'rgb(255 92 44 / 55%)');
  shade.addColorStop(0.5, 'rgb(190 46 18 / 30%)');
  shade.addColorStop(1, 'rgb(90 20 8 / 10%)');
  g.fillStyle = shade;
  g.fill(area);
  g.strokeStyle = 'rgb(255 122 78 / 55%)';
  g.lineWidth = 1;
  g.stroke(line);
}
