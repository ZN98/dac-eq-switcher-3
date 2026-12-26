/* Tooltips, on EAPO profiles and for the (i) on DAC settings. They show after the mouse has rested for half a second, as in
   Windows, and sooner when moving on from one that was showing. An (i) is only there for its tooltip, so that shows at once,
   above it. */

import { $ } from './dom.js';
import { filterOf, soloed } from './eq.js';
import { TYPES, typeName } from './filters.js';
import { INFO } from './info.js';

const REST_MS = 500;
const NEXT_MS = 100;
const STILL_MS = 300; // how long after one tooltip the next one counts as moving on

function muteTip(button) {
  const f = filterOf(button);
  if (soloed()) return soloed() === f ? '' : 'Muted by solo';
  return f.on ? 'Mute this filter' : 'Unmute this filter';
}

/* selector: text, or a function of the element */
const TIPS = [
  ['.info', (mark) => INFO[mark.dataset.info]],
  ['#swap', 'Swap the left and right channels. The EQ is applied after the swap.'],
  ['#auto', 'Set the preamp automatically to prevent distortion'],
  ['#bands .type', (button) => typeName(filterOf(button).t)],
  ['#menu [role=menuitemradio]:has(.shape)', (item) => TYPES.find(([type]) => type === item.dataset.key)[2]],
  ['[data-m]', muteTip],
  ['[data-s]', (button) => (soloed() === filterOf(button) ? 'End solo' : 'Mute everything else')],
  [
    '#import',
    'Add files to this EQ:\n• EQ presets (.txt, .cfg, .peace)\n• Graphic EQ curves (.txt, .csv)\n• Impulse responses (.wav, .flac, .ogg, .aiff, .mp3 …)',
  ],
];

const tip = $('#tip');
let element = null; // what the mouse is on
let used = null; // it was clicked, so its tooltip stays away until the mouse leaves
let timer = 0;
let hiddenAt = -Infinity;
let mouse = { x: 0, y: 0 };

function hide() {
  clearTimeout(timer);
  if (tip.hidden) return;
  tip.hidden = true;
  hiddenAt = performance.now();
  element?.removeAttribute('aria-describedby');
}

function show(text, byKeyboard) {
  const words = typeof text === 'string' ? text : text(element);
  if (!words || !element.isConnected || $('dialog[open]')) return;
  tip.textContent = words;
  tip.hidden = false;
  element.setAttribute('aria-describedby', 'tip');
  const box = element.getBoundingClientRect();
  if (element.matches('.info')) return showAbove(box);
  const left = byKeyboard ? box.left : mouse.x + 12;
  const above = byKeyboard ? box.top : mouse.y;
  let top = byKeyboard ? box.bottom + 6 : mouse.y + 20;
  if (top + tip.offsetHeight > innerHeight - 6) top = above - tip.offsetHeight - 8;
  tip.style.left = Math.max(6, Math.min(left, innerWidth - 6 - tip.offsetWidth)) + 'px';
  tip.style.top = top + 'px';
}

/** In the middle above something, or below it if there is no room. */
function showAbove(box) {
  const { offsetWidth: width, offsetHeight: height } = tip;
  const left = box.left + box.width / 2 - width / 2;
  tip.style.left = Math.max(6, Math.min(left, innerWidth - 6 - width)) + 'px';
  tip.style.top = (box.top - height - 6 > 6 ? box.top - height - 6 : box.bottom + 6) + 'px';
}

function wait(text, byKeyboard) {
  clearTimeout(timer);
  if (element.matches('.info')) return void (timer = setTimeout(show, NEXT_MS, text));
  timer = setTimeout(show, performance.now() - hiddenAt < STILL_MS ? NEXT_MS : REST_MS, text, byKeyboard);
}

function find(target) {
  for (const [selector, text] of TIPS) {
    const found = target.closest?.(selector);
    if (found) return [found, text];
  }
  return [null];
}

const use = () => {
  hide();
  used = element;
};

document.addEventListener('pointermove', (e) => {
  const [found, text] = find(e.target);
  const moved = Math.hypot(e.clientX - mouse.x, e.clientY - mouse.y) > 3;
  if (found !== element) {
    hide();
    element = found;
    used = null;
  } else if (!found || !tip.hidden || used === found || !moved) return;
  mouse = { x: e.clientX, y: e.clientY };
  if (found && !e.buttons) wait(text);
});
for (const event of ['pointerdown', 'wheel', 'input', 'keydown']) document.addEventListener(event, use, { capture: true, passive: true });
document.documentElement.addEventListener('pointerleave', () => {
  hide();
  element = null;
});
document.addEventListener('focusin', ({ target }) => {
  const [found, text] = find(target);
  if (!found || target.closest('#menu') || !target.matches(':focus-visible')) return;
  hide();
  element = found;
  wait(text, true);
});
document.addEventListener('focusout', hide);
