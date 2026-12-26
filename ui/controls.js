/* Settings rows. Each control has the name of a setting (data-key); show() sets all of them from the values,
   and watch() reports what the user changes. The rows themselves never change. */

import { $$, esc, press } from './dom.js';
import { MOST_BALANCE, balanceName, numbered } from './state.js';

export const row = (label, control) => `<div class="opt"><span>${esc(label)}</span>${control}</div>`;

const buttons = (names) => names.map((name, i) => `<button data-v="${i}">${esc(name)}</button>`).join('');
const choices = (names) =>
  numbered(names)
    .map(([value, name]) => `<option value="${value}">${esc(name)}</option>`)
    .join('');

/** A few choices side by side. */
export const segments = (key, label, names) =>
  row(label, `<div class="group" role="group" aria-label="${esc(label)}" data-key="${key}">${buttons(names)}</div>`);

/** Side by side too, but several can be on. The value is the sum of their bits. */
export const several = (key, label, bits) =>
  row(
    label,
    `<div class="group several" role="group" aria-label="${esc(label)}" data-key="${key}">${bits.map(([bit, name]) => `<button data-v="${bit}">${esc(name)}</button>`).join('')}</div>`,
  );

/** A longer list of choices. */
export const picker = (key, label, names) => row(label, `<select aria-label="${esc(label)}" data-key="${key}">${choices(names)}</select>`);

export const toggle = (key, label) => row(label, `<input type="checkbox" class="sw" aria-label="${esc(label)}" data-key="${key}">`);

export const slider = (key, label, min, max, unit) =>
  row(
    label,
    `<span class="slide"><input type="range" min="${min}" max="${max}" aria-label="${esc(label)}" data-key="${key}" data-unit="${unit}"><span class="db"></span></span>`,
  );

/** A slider with its middle at 0. */
export const balance = (key, label) =>
  row(
    label,
    `<span class="slide"><input type="range" class="balance" min="${-MOST_BALANCE}" max="${MOST_BALANCE}" step="0.5" aria-label="${esc(label)}" data-key="${key}"><span class="db"></span></span>`,
  );

/** Shows values in the controls under root. off: the names of the ones that do nothing now, which are greyed out. */
export function show(root, values, off = []) {
  for (const control of $$('[data-key]', root)) {
    const key = control.dataset.key;
    const value = values[key];
    const idle = off.includes(key) || value == null;
    control.closest('.opt')?.classList.toggle('dim', idle);
    if (control.matches('.group')) {
      const isOn = control.matches('.several') ? (v) => !!(v & value) : (v) => v === value;
      for (const button of control.children) {
        press(button, isOn(+button.dataset.v));
        button.disabled = idle;
      }
      continue;
    }
    control.disabled = idle;
    if (control.type === 'checkbox') control.checked = !!value;
    else if (control.type === 'range') {
      if (control.dragged) continue;
      control.value = value ?? control.min;
      showNumber(control, value);
    } else control.value = value;
  }
}

/** The number beside a slider, and the coloured part of its line: from the left, or from the middle for a balance. */
export function showNumber(range, value) {
  const fromMiddle = range.matches('.balance');
  const words = fromMiddle ? balanceName : (v) => String(v).replace('-', '−') + range.dataset.unit;
  range.nextSibling.textContent = value == null ? '' : words(value);
  const at = ((value ?? range.min) - range.min) / (range.max - range.min);
  range.style.setProperty('--from', fromMiddle ? Math.min(0.5, at) : 0);
  range.style.setProperty('--to', fromMiddle ? Math.max(0.5, at) : at);
}

/** Calls change(name, value) for every change under root, and slide(name, value, range) while a slider is moved. */
export function watch(root, change, slide) {
  root.addEventListener('click', (e) => {
    const button = e.target.closest('.group[data-key] button');
    if (!button) return;
    const group = button.parentNode;
    const lit = $$('.on', group).reduce((sum, other) => sum + +other.dataset.v, 0);
    change(group.dataset.key, group.matches('.several') ? lit ^ +button.dataset.v : +button.dataset.v);
  });
  root.addEventListener('input', ({ target }) => {
    if (target.type !== 'range' || !target.dataset.key) return;
    target.dragged = true;
    slide(target.dataset.key, +target.value, target);
  });
  root.addEventListener('change', ({ target }) => {
    if (!target.dataset.key) return;
    target.dragged = false;
    change(target.dataset.key, target.type === 'checkbox' ? +target.checked : +target.value);
  });
}
