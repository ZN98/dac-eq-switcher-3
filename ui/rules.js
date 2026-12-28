/* Rules: when every condition holds, do these things. The app runs them; this is the list. */

import { sayHtml, unusable, withNotify } from './actions.js';
import { condition, describeCondition } from './conditions.js';
import { $, askName, confirm, emptyHtml, esc, fill, icon, menu, note, pointer, sortable, unused } from './dom.js';
import { send } from './host.js';
import { incomplete, ruleNames, undoing } from './ruleChecks.js';
import { editRule, setUpRuleEditor } from './ruleEditor.js';
import { S } from './state.js';

const askRuleName = (title, value, ok, own) => askName({ title, value, ok, own, taken: ruleNames(), max: 40 });

const list = $('#rules');
const change = (rules) => send('rules', { rules });

function move(from, to) {
  const rules = [...S.rules];
  rules.splice(to, 0, ...rules.splice(from, 1));
  change(rules);
}

async function rename(i) {
  const own = S.rules[i].name;
  const name = await askRuleName('Rename rule', own, 'Rename', own);
  if (name) change(S.rules.map((rule, k) => (k === i ? { ...rule, name } : rule)));
}

async function duplicate(i) {
  const name = await askRuleName('Duplicate rule', unused(S.rules[i].name, ruleNames()), 'Duplicate');
  if (name) change(S.rules.toSpliced(i + 1, 0, { ...S.rules[i], name }));
}

async function remove(i) {
  const sure = await confirm(`Delete the rule ${S.rules[i].name}?`, '', 'Delete');
  if (sure) change(S.rules.toSpliced(i, 1));
  return sure;
}

const lowerFirst = (text) => (/^[A-Z][a-z -]/.test(text) ? text[0].toLowerCase() + text.slice(1) : text);

/** The rule that sets something now: the highest one that is active. */
const decides = (t) => S.rules[S.live.find((i) => S.rules[i].do.some((a) => a.t === t) && !S.lost[i].includes(t))]?.name;

function ruleHtml(rule, i) {
  // a rule that only sets the EQ that isn't used does nothing
  const live = S.live.includes(i) && withNotify(rule).some(({ t }) => !unusable(t));
  const when = rule.when
    .map((c) =>
      condition(c.t).kind === 'program' || c.t === 'lock' ? describeCondition(c, rule.when) : lowerFirst(describeCondition(c, rule.when)),
    )
    .join(' and ');
  return `<div class="rule${rule.on ? '' : ' no'}" data-i="${i}">
    <button class="open" aria-label="Edit rule: ${esc(rule.name)}"></button>
    <button class="grip" aria-label="Move rule, position ${i + 1}"><span>${i + 1}</span>${icon('grip')}</button>
    <div class="who"><b>${esc(rule.name)}</b><span>When ${esc(when)}</span></div>
    <div class="say">${sayHtml(withNotify(rule), S.lost[i], decides)}</div>
    <b class="live">${live ? 'Active' : ''}</b><button class="ic more" aria-label="More for ${esc(rule.name)}" aria-haspopup="menu">${icon('more')}</button><input type="checkbox" class="sw" aria-label="Rule on"${rule.on ? ' checked' : ''}></div>`;
}

export function render() {
  if (list.querySelector('.drag')) return;
  const focused = list.contains(document.activeElement) && document.activeElement;
  const at = focused && [focused.closest('.rule').dataset.i, focused.className];
  if (
    fill(
      list,
      S.rules.map(ruleHtml).join('') ||
        emptyHtml(
          'No rules',
          'Create one to change the DAC, the EAPO profile or the Local PEQ profile automatically, for example when a program is open.',
          'New rule',
        ),
    ) &&
    at
  )
    list.children[at[0]]?.getElementsByClassName(at[1])[0]?.focus();
}

async function turn(at, box) {
  const rules = S.rules.with(at, { ...S.rules[at], on: box.checked });
  const wrong = await undoing(rules, at);
  if (!wrong) return change(rules);
  box.checked = false;
  note(wrong);
}

const more = (opener, i) =>
  menu(opener, [
    { label: 'Edit', act: () => edit(i) },
    { label: 'Rename', act: () => rename(i) },
    { label: 'Duplicate', act: () => duplicate(i) },
    { label: 'Move up', disabled: !i, act: () => move(i, i - 1) },
    { label: 'Move down', disabled: i === S.rules.length - 1, act: () => move(i, i + 1) },
    { label: 'Delete', act: () => remove(i) },
  ]);

const edit = (i) => editRule(i, { change, remove });

export function setUp() {
  setUpRuleEditor();
  const which = (e) => +e.target.closest('.rule')?.dataset.i;
  list.onclick = (e) => {
    if (e.target.closest('[data-new]')) return edit(0);
    if (e.target.closest('.open, .lost')) edit(which(e));
    else if (e.target.closest('.more')) more(e.target.closest('.more'), which(e));
    else if (e.target.closest('.sw') && e.target.checked && incomplete(S.rules[which(e)])) {
      e.target.checked = false;
      edit(which(e));
    } else if (e.target.closest('.sw')) turn(which(e), e.target);
  };
  sortable(list, '.rule', (order) => change(order.map((k) => S.rules[k])));
  list.oncontextmenu = (e) => {
    e.preventDefault();
    if (S.rules[which(e)]) more(pointer(e), which(e));
  };
  $('#newRule').onclick = () => edit(S.rules.length);
}
