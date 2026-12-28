/* What can be wrong with a rule, by itself or together with the others. */

import { unchosen } from './actions.js';
import { condition, holdsWith } from './conditions.js';
import { call } from './host.js';
import { S } from './state.js';

export const ruleNames = () => S.rules.map(({ name }) => name);

/** What is wrong with a rule that would go round in circles with another one, or nothing. The app tries that out. */
export async function undoing(rules, at) {
  const other = rules[at].on && (await call('rules.check', { rules, at }));
  return other ? `Rule conflict with ${other}: they would keep undoing each other` : '';
}

/** Conditions and actions that contradict each other, by position. */
export function conflicts({ when, do: does }) {
  const w = new Set();
  const d = new Set();
  when.forEach((a, i) =>
    when.forEach((b, k) => {
      // a program that has to be open and closed, or in front and closed
      const programs = condition(a.t).kind === 'program' && condition(b.t).kind === 'program';
      if (programs && a.v && a.v === b.v && !a.op && b.op && (b.t === 'run' || a.t === b.t)) w.add(i).add(k);
    }),
  );
  when.forEach((c, i) => {
    // an action that ends its own rule
    const k = does.findIndex((a) => (a.t === 'outs' ? 'out' : a.t) === c.t);
    if (k < 0 || holdsWith(c, does[k].v)) return;
    w.add(i);
    d.add(k);
  });
  return { w, d };
}

/** What still has to be chosen. A profile that was deleted leaves an empty place. */
export function incomplete({ when, do: does }) {
  if ([...when, ...does].some(({ t, v }) => t === 'eq' && !v)) return 'Choose an EAPO profile';
  if (unchosen(does)) return unchosen(does);
  if (when.some(({ v }) => v === '')) return 'Choose a program';
  if (when.some(({ t, v }) => t === 'day' && !v)) return 'Choose a day';
  return when.some(({ t, v }) => t === 'time' && v[0] === v[1]) ? 'Choose two different times' : '';
}

/** What a rule still needs before it can be saved. */
export function missing(rule) {
  if (!rule.name.trim()) return 'Enter a name';
  if (!rule.when.length) return 'Add a condition';
  return rule.do.length ? incomplete(rule) : 'Add an action';
}

/** What is wrong with it. others: the other rules' names. */
export function problem(rule, others) {
  if (others.some((name) => name.toLowerCase() === rule.name.trim().toLowerCase())) return 'Name already used';
  const { w, d } = conflicts(rule);
  if (d.size) return 'Rule conflict: this action would end its own rule';
  return w.size ? 'Rule conflict: these conditions cannot be true together' : '';
}
