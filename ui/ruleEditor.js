/* The editor of a rule: when, and what then. Nothing changes until it is saved. */

import {
  addButton,
  addMenu,
  complete,
  mayFix,
  menuName,
  part,
  readValue,
  setting,
  splitNotify,
  startValue,
  valueControl,
  withNotify,
} from './actions.js';
import { CONDITIONS, condition, conditionControls, conditionName, readCondition, titleOf, turnDay } from './conditions.js';
import { $, $$, deleteButton, editorButtons, editorTitle, esc, openEditor, tellMissing } from './dom.js';
import { call } from './host.js';
import { conflicts, missing, problem, ruleNames, undoing } from './ruleChecks.js';
import { S } from './state.js';

const dialog = $('#ruleDialog');

let rule = null; // being edited
let place = 0; // in the list
let isNew = false;
let host = null; // what the list does: change(rules) and remove(place)

function freeName() {
  let n = 1;
  while (ruleNames().includes('Rule ' + n)) n++;
  return 'Rule ' + n;
}

/** Opens a rule, or a new one if there is none at that place. */
export function editRule(at, list) {
  place = at;
  host = list;
  isNew = !S.rules[at];
  rule = isNew ? { name: freeName(), on: true, keep: false, when: [], do: [] } : structuredClone(S.rules[at]);
  rule.do = withNotify(rule);
  refresh();
  openEditor(dialog);
  if (isNew) $('.title input', dialog).select();
}

/* ---- what it shows ---- */
const nameHtml = () =>
  `<input type="text" maxlength="40" aria-label="Name" autocomplete="off" spellcheck="false" value="${esc(rule.name)}">`;

const whenHtml = (wrong) =>
  rule.when.map((c, k) => part(titleOf(c), conditionControls(c, rule.when), { bad: wrong.has(k), and: k })).join('') +
  addButton('Add condition');

const doHtml = (wrong) =>
  rule.do.map((a, k) => part(setting(a.t).name, valueControl(a, rule.do), { bad: wrong.has(k), needed: a.needed })).join('') +
  addButton('Add action');

const stripHtml = () =>
  `${isNew ? '' : deleteButton}<label class="push">Restore previous settings when the rule ends` +
  `<input type="checkbox" class="sw" data-restore${rule.keep ? '' : ' checked'}></label>`;

function refresh() {
  const scrolled = $$('section', dialog).map((section) => section.scrollTop);
  complete(rule.do);
  const wrong = conflicts(rule);
  dialog.innerHTML =
    editorTitle(nameHtml()) +
    `<div class="sides"><section data-list="when"><h2>When</h2>${whenHtml(wrong.w)}</section>` +
    `<section data-list="do"><h2>Do this</h2>${doHtml(wrong.d)}</section></div>` +
    `<div class="strip">${stripHtml()}</div>`;
  $$('section', dialog).forEach((section, k) => (section.scrollTop = scrolled[k] ?? 0));
  check();
}

function check() {
  const wrong = problem(rule, ruleNames().toSpliced(place, 1));
  tellMissing(dialog, wrong || missing(rule), !!wrong);
}

/* ---- what the user does ---- */
function addCondition(button) {
  const used = rule.when.map((c) => c.t).filter((t) => t !== 'run'); // several programs are fine
  const add = (t) => {
    rule.when.push({ t, op: 0, v: condition(t).start() });
    refresh();
  };
  addMenu(button, 'conditions', used, conditionName, add, CONDITIONS);
}

function addAction(button) {
  const used = rule.do.map((a) => a.t);
  addMenu(button, 'rules', used, menuName, async (t) => {
    if (t === 'fixed' && !(await mayFix('rules'))) return;
    rule.do.push({ t, v: startValue(t) });
    refresh();
  });
}

/** The condition or action that something in the window belongs to: its list, and its place there. */
function partOf(element) {
  const section = element.closest('[data-list]');
  return { side: section.dataset.list, at: $$('.part', section).indexOf(element.closest('.part')) };
}

async function click(button) {
  if (button.matches('[data-add]')) return button.closest('[data-list=when]') ? addCondition(button) : addAction(button);
  const { side, at } = partOf(button);
  const chosen = rule[side][at];
  if (button.matches('.ic')) rule[side].splice(at, 1);
  else if (button.matches('[data-browse]')) chosen.v = (await call('program')) ?? chosen.v;
  else turnDay(chosen, button.dataset.v);
  refresh();
}

async function readAction(action, raw) {
  const v = readValue(action, raw);
  if (action.t !== 'fixed' || !v || (await mayFix('rules'))) action.v = v;
}

async function changed({ target }) {
  if (target.matches('.title input')) return void (rule.name = rule.name.trim());
  if (target.matches('[data-restore]')) return void (rule.keep = !target.checked);
  const { side, at } = partOf(target);
  if (side === 'when') readCondition(rule.when[at], target.dataset.part, target.value);
  else await readAction(rule.do[at], target.value);
  refresh();
}

async function save() {
  const ready = { ...rule, ...splitNotify(rule.do) };
  const rules = isNew ? [...S.rules, ready] : S.rules.with(place, ready);
  const wrong = await undoing(rules, place);
  if (wrong) return tellMissing(dialog, wrong, true);
  host.change(rules);
  dialog.close();
}

export function setUpRuleEditor() {
  editorButtons(dialog, { save, remove: () => host.remove(place), other: click });
  dialog.onchange = changed;
  dialog.oninput = ({ target }) => {
    if (!target.matches('.title input')) return;
    rule.name = target.value;
    check();
  };
}
