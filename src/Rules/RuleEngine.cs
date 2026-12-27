using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What rules look at and change.
    interface IRuleTarget
    {
        /// with: every condition of the same rule.
        bool Holds(Condition condition, IList<Condition> with);
        object Get(string type);
        void Set(string type, object value);
    }

    /// Runs the rules. Every matching rule counts; where two set the same thing, the higher one in the list wins.
    /// When no matching rule sets something any more it goes back to what it was, unless it was changed by hand
    /// meanwhile or the rule is told to leave it.
    sealed class RuleEngine
    {
        const int MaxRounds = 8;   // rules can set off other rules; two that keep undoing each other must not go on forever

        sealed class Held
        {
            public string Type;
            public object Was;     // to go back to
            public object Asked;   // what the rule says
            public object Became;  // what it was after setting it
            public Rule By;
            public object Output;  // for the volume: the output it belongs to
        }

        readonly IRuleTarget target;
        readonly List<Held> held = new List<Held>();
        readonly Dictionary<Rule, HashSet<string>> quiet = new Dictionary<Rule, HashSet<string>>();   // what rules leave alone until they end, because a snapshot was recalled
        Func<string, bool> recalled;
        bool running;

        public RuleEngine(IRuleTarget target) => this.target = target;

        /// The rules that match now, highest first.
        public List<Rule> Live { get; private set; } = new List<Rule>();

        /// True while a rule sets the EQ.
        public bool HoldsEq => held.Any(h => h.Type == "eq");

        /// True if a higher rule sets the same thing.
        public bool Overridden(Rule rule, string type) => Live.Contains(rule) && (IsQuiet(rule, type) || held.Any(h => h.Type == type && h.By != rule));

        bool IsQuiet(Rule rule, string type) => quiet.TryGetValue(rule, out var types) && types.Contains(type);

        /// The EQ to go back to when the rule that sets it ends.
        public string EqAfter { set { foreach (var h in held.Where(h => h.Type == "eq")) h.Was = value; } }

        /// An EQ got another name.
        public void RenameEq(string from, string to)
        {
            foreach (var h in held.Where(h => h.Type == "eq"))
            {
                if (from.Equals(h.Was)) h.Was = to;
                if (from.Equals(h.Asked)) h.Asked = to;
                if (from.Equals(h.Became)) h.Became = to;
            }
        }

        /// What a rule sets is set anew with the next check, because it could not be done before.
        public void Again(string type) { foreach (var h in held.Where(h => h.Type == type)) h.Asked = null; }

        /// The user recalled a snapshot. What it saves stays as it is now: nothing goes back, and the rules that match now, or start because
        /// of it, leave that alone until they end.
        public List<string> Recalled(IList<Rule> rules, Func<string, bool> saves)
        {
            held.RemoveAll(h => saves(h.Type));
            recalled = saves;
            try { return Run(rules); }
            finally { recalled = null; }
        }

        /// Checks all rules. Returns the names of the ones that started.
        public List<string> Run(IList<Rule> rules)
        {
            var started = new List<string>();
            if (running) return started;
            running = true;
            try
            {
                for (int round = 0; round < MaxRounds; round++)
                {
                    var now = rules.Where(r => r.On && r.When.Count > 0 && r.When.All(c => target.Holds(c, r.When))).ToList();
                    bool changed = !now.SequenceEqual(Live);
                    started.AddRange(now.Except(Live).Select(r => r.Name));
                    Live = now;
                    foreach (var ended in quiet.Keys.Except(now).ToList()) quiet.Remove(ended);
                    if (recalled != null) foreach (var rule in now) quiet[rule] = new HashSet<string>(rule.Do.Select(a => a.Type).Where(recalled));
                    changed |= Apply(now);
                    if (!changed) break;
                }
            }
            finally { running = false; }
            return started;
        }

        bool Apply(List<Rule> now)
        {
            var wanted = new Dictionary<string, KeyValuePair<Rule, object>>();
            foreach (var rule in now)
                foreach (var a in rule.Do)
                    if (!wanted.ContainsKey(a.Type) && !IsQuiet(rule, a.Type)) wanted[a.Type] = new KeyValuePair<Rule, object>(rule, a.Value);

            bool changed = false;
            foreach (var h in held.Where(h => !wanted.ContainsKey(h.Type)).OrderByDescending(h => ChangeOrder.Of(h.Type)).ToList())   // back in the opposite order
            {
                held.Remove(h);
                Release(h);
                changed = true;
            }
            foreach (var type in wanted.Keys.OrderBy(ChangeOrder.Of).ToList())
            {
                var want = wanted[type];
                var h = held.FirstOrDefault(x => x.Type == type);
                if (h != null && h.By == want.Key && Equals(h.Asked, want.Value)) continue;
                changed = true;
                object before = target.Get(type);
                bool byHand = h == null || type != "eq" && !Unchanged(h) || h.By.Keep && !now.Contains(h.By);
                if (h == null) held.Add(h = new Held { Type = type });
                if (byHand) h.Was = before;
                target.Set(type, want.Value);
                h.By = want.Key;
                h.Asked = want.Value;
                h.Became = target.Get(type);
                h.Output = target.Get("outs");
            }
            return changed;
        }

        /// Still as the rule left it. Each output has a volume of its own, so on another output it isn't.
        bool Unchanged(Held h) => Equals(target.Get(h.Type), h.Became) && (h.Type != "vol" || Equals(target.Get("outs"), h.Output));

        void Release(Held h)
        {
            if (h.By.Keep) { if (h.Type == "eq") target.Set("eqDefault", target.Get("eq")); }
            else if (h.Type == "eq" || Unchanged(h)) target.Set(h.Type, h.Was);
        }
    }
}
