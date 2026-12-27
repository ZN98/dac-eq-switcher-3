/* Numbers to type, or to change with the arrow keys and the wheel: those of a filter, and any that is shown beside a control. */

import { $$ } from './dom.js';
import { hasGain } from './filters.js';

export const clamp = (value, [least, most]) => Math.max(least, Math.min(most, value));

/** With a real minus sign, as −2. */
export const minus = (number) => String(number).replace('-', '−');

/** With its sign, as −2.5. */
export const signed = (db) => (db > 0 ? '+' : '') + minus(db.toFixed(1)).replace('−0.0', '0.0');

/** "1.2k" and "1200,5" work as well. */
export function readNumber(text) {
  const m = /^\s*([-−+]?)\s*([\d.,]+)\s*(k?)/i.exec(text);
  return m ? parseFloat(m[2].replace(',', '.')) * (/[-−]/.test(m[1]) ? -1 : 1) * (m[3] ? 1000 : 1) : NaN;
}

/** A time of day as 22:00, or null. "7", "730", "7.30" and "10 pm" work as well. */
export function readTime(text) {
  const m = /^\s*(\d{1,2})\s*[:.]?\s*(\d{2})?\s*([ap])?m?\s*$/i.exec(text);
  if (!m) return null;
  let hour = +m[1];
  if (m[3] && hour <= 12) hour = (hour % 12) + (m[3].toLowerCase() === 'p' ? 12 : 0);
  const minute = +(m[2] ?? 0);
  return hour < 24 && minute < 60 ? timeAt(hour * 60 + minute) : null;
}

const timeAt = (minutes) => [Math.floor(minutes / 60), minutes % 60].map((part) => String(part).padStart(2, '0')).join(':');

/** Volumes are all below 0, so 30 means -30 and never full volume. */
export const readVolume = (text) => -Math.abs(readNumber(text));

/** "L 3", "3 left" and "-3" are to the left, "R 3" and "3" to the right. */
export function readBalance(text) {
  if (/^\s*c/i.test(text)) return 0;
  const db = readNumber(text.replace(/[a-z\s]/gi, ''));
  return /l/i.test(text) ? -Math.abs(db) : db;
}

/** Lets the user type over the number in an element. done gets the text, or null if it was cancelled. */
export function typeOver(element, text, label, done) {
  const input = document.createElement('input');
  input.inputMode = 'decimal';
  input.value = text = String(text);
  input.setAttribute('aria-label', label);
  let over = false;
  const finish = (typed) => {
    if (over) return;
    over = true;
    input.remove();
    done(typed);
  };
  input.onkeydown = (e) => {
    e.stopPropagation(); // the control around it has keys of its own
    if (e.key === 'Enter') finish(input.value);
    else if (e.key === 'Escape') finish(null);
  };
  input.onblur = () => finish(input.value);
  element.replaceChildren(input);
  input.focus();
  input.setSelectionRange(text.length, text.length); // as a number that is clicked: a cursor, nothing marked
}

/** Whether something is being typed there, so that its text has to stay. */
export const isTyped = (element) => element.firstElementChild?.localName === 'input';

export const wheelUp = (e) => ((e.deltaY || e.deltaX) < 0 ? 1 : -1); // Shift turns the wheel sideways

/** Arrow keys and the wheel change a number; with Shift in small steps. */
export function stepper(input, step) {
  input.addEventListener('keydown', (e) => {
    const move = { ArrowUp: 1, ArrowDown: -1 }[e.key];
    if (move) {
      e.preventDefault();
      step(move, e.shiftKey);
      remember(input);
    } else if (e.key === 'Enter') input.blur();
  });
  input.addEventListener('wheel', (e) => (e.preventDefault(), step(wheelUp(e), e.shiftKey), remember(input)), { passive: false });
}

/** The same for the numbers in a window, whose fields come and go: data-step has the size of a step. They count when they are left. */
export function stepsIn(root) {
  const step = (e, move) => {
    const input = e.target;
    e.preventDefault();
    if ('time' in input.dataset) {
      const [hour, minute] = (readTime(input.value) ?? '00:00').split(':');
      input.value = timeAt((hour * 60 + +minute + move * (e.shiftKey ? 1 : 15) + 1440) % 1440);
    } else {
      const now = readNumber(input.value) || 0;
      input.value = minus(clamp(now + move * input.dataset.step, [+input.dataset.min, +input.dataset.max]));
    }
    input.stepped = true;
  };
  const isNumber = (e) => e.target.matches('[data-step], [data-time]');
  root.addEventListener('keydown', (e) => {
    if (!isNumber(e)) return;
    const move = { ArrowUp: 1, ArrowDown: -1 }[e.key];
    if (move) step(e, move);
    else if (e.key === 'Enter') e.target.blur();
  });
  root.addEventListener('wheel', (e) => isNumber(e) && e.target === document.activeElement && step(e, wheelUp(e)), { passive: false });
  // What was typed counts before what is clicked. It shows the window anew, so the click then goes to what took the old one's place.
  const CLICKED = 'button, select, .sw, .strip label';
  const typing = () => document.activeElement.matches(EDITED);
  root.addEventListener('mousedown', (e) => typing() && e.target.closest(CLICKED) && e.preventDefault());
  root.addEventListener(
    'click',
    (e) => {
      const clicked = e.target.closest(CLICKED);
      if (!clicked || !typing()) return;
      const at = $$(CLICKED, root).indexOf(clicked);
      document.activeElement.blur();
      if (clicked.isConnected) return;
      e.preventDefault();
      e.stopImmediatePropagation();
      $$(CLICKED, root)[at]?.click();
    },
    true,
  );
  root.addEventListener('change', (e) => (e.target.stepped = false), true);
  root.addEventListener('focusout', (e) => e.target.stepped && e.target.dispatchEvent(new Event('change', { bubbles: true })));
}

/* Escape undoes what was typed in any field, and only then closes the window the field is in. */
const EDITED = "input:is([inputmode='decimal'], [type='text'])";
const remember = (input) => (input.before = input.value);
document.addEventListener('focusin', ({ target }) => target.matches(EDITED) && remember(target));
document.addEventListener('keydown', (e) => {
  const { target } = e;
  if (e.key !== 'Escape' || !target.matches(EDITED) || target.closest('#dialog')) return;
  if (target.value !== target.before) {
    e.preventDefault();
    target.value = target.before;
    target.dispatchEvent(new Event('input', { bubbles: true }));
  } else if (target.closest('dialog')) return;
  target.blur();
});

const FORMAT = { fc: (f) => +f.fc.toFixed(2), g: (f) => signed(f.g), q: (f) => +f.q.toFixed(3) };

export const STEPS = {
  fc: (f, move, fine) => +(f.fc * (fine ? 1.01 : 1.06) ** move).toFixed(f.fc >= 1000 ? 0 : 1),
  g: (f, move, fine) => +(f.g + move * (fine ? 0.1 : 0.5)).toFixed(1),
  q: (f, move, fine) => +(f.q * (fine ? 1.02 : 1.1) ** move).toFixed(3),
};

const UNITS = { fc: ['Hz', 'frequency'], g: ['dB', 'gain'], q: ['Q', 'Q'] };

/** key: fc, g or q of the filter at place i. */
export const fieldHtml = (f, i, key) =>
  `<label class="number${key === 'g' && !hasGain(f.t) ? ' none' : ''}"><input data-field="${key}" inputmode="decimal" aria-label="Filter ${i + 1} ${UNITS[key][1]}">${UNITS[key][0]}</label>`;

/**
 * Makes the numbers in an element change a filter. limits: the least and most of each. changed: after a change. shown: whenever one
 * is shown. Returns how to set one, and how to show it after it was changed elsewhere.
 */
export function connectFields(root, f, limits, changed, shown = () => {}) {
  const fields = Object.fromEntries($$('[data-field]', root).map((input) => [input.dataset.field, input]));
  const show = (key) => {
    fields[key].value = FORMAT[key](f);
    shown(key);
  };
  const set = (key, value) => {
    if (!isNaN(value) && value !== f[key]) {
      f[key] = clamp(value, limits[key]);
      changed(key);
    }
    show(key);
  };
  for (const [key, input] of Object.entries(fields)) {
    show(key);
    input.onchange = () => set(key, readNumber(input.value));
    stepper(input, (move, fine) => set(key, STEPS[key](f, move, fine)));
  }
  return { set, show };
}
