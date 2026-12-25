/* Settings rows. Each control has the name of a setting (data-key); show() sets all of them from the values,
   and watch() reports what the user changes. The rows themselves never change. */

import { $$, esc, press } from './dom.js';

export const row = (label, control) => `<div class="opt"><span>${esc(label)}</span>${control}</div>`;

const buttons = (names) => names.map((name, i) => `<button data-v="${i}">${esc(name)}</button>`).join('');
const choices = (names) => names.map((name, i) => `<option value="${i}">${esc(name)}</option>`).join('');

/** A few choices side by side. */
export const segments = (key, label, names, wide = '') =>
  row(label, `<div class="group ${wide}" role="group" aria-label="${esc(label)}" data-key="${key}">${buttons(names)}</div>`);

/** A longer list of choices. */
export const picker = (key, label, names) => row(label, `<select aria-label="${esc(label)}" data-key="${key}">${choices(names)}</select>`);

export const toggle = (key, label) => row(label, `<input type="checkbox" class="sw" aria-label="${esc(label)}" data-key="${key}">`);

export const slider = (key, label, min, max, unit) =>
  row(
    label,
    `<span class="slide"><input type="range" min="${min}" max="${max}" aria-label="${esc(label)}" data-key="${key}" data-unit="${unit}"><span class="db"></span></span>`,
  );

/** Shows values in the controls under root. off: the names of the ones that do nothing now, which are greyed out. */
export function show(root, values, off = []) {
  for (const control of $$('[data-key]', root)) {
    const key = control.dataset.key;
    const value = values[key];
    const idle = off.includes(key) || value == null;
    control.closest('.opt')?.classList.toggle('dim', idle);
    if (control.matches('.group')) {
      for (const button of control.children) {
        press(button, +button.dataset.v === value);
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

/** The number beside a slider. */
export const showNumber = (range, value) => (range.nextSibling.textContent = value == null ? '' : value + range.dataset.unit);

/** Calls change(name, value) for every change under root, and slide(name, value, range) while a slider is moved. */
export function watch(root, change, slide) {
  root.addEventListener('click', (e) => {
    const button = e.target.closest('.group[data-key] button');
    if (button) change(button.parentNode.dataset.key, +button.dataset.v);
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
