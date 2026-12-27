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

        /// The volume that "vol" is now: the DAC remembers one for each output, and each can be read and set by this name too.
        string VolumeInUse { get; }
    }

    /// Runs the rules. Every matching rule counts; where two set the same thing, the higher one in the list wins.
    /// The last change wins: a rule sets something once, when it starts, and what is changed after that stays. When no matching
    /// rule sets something any more it goes back to what it was before, unless it was changed meanwhile or the rule is told to leave it.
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
            public string Output;  // for the volume: which one it is, as each output has its own,
            public object Chosen;  // and the outputs that the rule chose for it, if it did
        }

        readonly IRuleTarget target;
        readonly List<Held> held = new List<Held>();
        readonly List<Held> others = new List<Held>();   // the volume of outputs that were in use before during the same rule
        readonly Dictionary<Rule, HashSet<string>> quiet = new Dictionary<Rule, HashSet<string>>();   // what rules leave alone until they end, because the user recalled something meanwhile
        bool running;

        public RuleEngine(IRuleTarget target) => this.target = target;

        /// The rules that match now, highest first.
        public List<Rule> Live { get; private set; } = new List<Rule>();

        /// Whether the last check came to an end. Otherwise rules keep undoing each other.
        public bool Settled { get; private set; } = true;

        public bool Holds(string type) => held.Any(h => h.Type == type);

        /// True if a higher rule sets the same thing, or it was changed since.
        public bool Overridden(Rule rule, string type) => Live.Contains(rule) && (IsQuiet(rule, type) || held.Any(h => h.Type == type && (h.By != rule || !Unchanged(h))));

        /// The rule that something is as it is because of, or null.
        public Rule SetBy(string type) => held.FirstOrDefault(h => h.Type == type && Live.Contains(h.By) && Unchanged(h))?.By;

        /// What something was before a rule set it, or null.
        public object Before(string type) => held.FirstOrDefault(h => h.Type == type && Unchanged(h))?.Was;

        bool IsQuiet(Rule rule, string type) => quiet.TryGetValue(rule, out var types) && types.Contains(type);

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

        /// A rule was edited. What it still says the same isn't set again.
        public void Replace(Rule old, Rule now)
        {
            Live = Live.Select(r => r == old ? now : r).ToList();
            foreach (var h in held.Concat(others).Where(h => h.By == old)) h.By = now;
            if (!quiet.TryGetValue(old, out var types)) return;
            quiet.Remove(old);
            quiet[now] = types;
        }

        /// What a rule sets is set anew with the next check, because it could not be done before.
        public void Again(params string[] types) { foreach (var h in held.Where(h => types.Contains(h.Type))) h.Asked = null; }

        /// The user recalled something. What it has stays as it is now: nothing goes back, and the rules that match now leave it alone until
        /// they end. starting: so do those that start because of it.
        public List<string> Recalled(IList<Rule> rules, Func<string, bool> has, bool starting)
        {
            held.RemoveAll(h => has(h.Type));
            if (has("vol")) others.Clear();
            if (starting) return Run(rules, has);
            foreach (var rule in Live) Silence(rule, has);
            return Run(rules);
        }

        void Silence(Rule rule, Func<string, bool> has)
        {
            if (!quiet.TryGetValue(rule, out var types)) quiet[rule] = types = new HashSet<string>();
            types.UnionWith(rule.Do.Select(a => a.Type).Where(has));
        }

        /// Checks all rules. Returns the names of the ones that started. silence: what the ones that match now must leave alone.
        public List<string> Run(IList<Rule> rules, Func<string, bool> silence = null)
        {
            var started = new List<string>();
            if (running) return started;
            running = true;
            try
            {
                Settled = false;
                for (int round = 0; round < MaxRounds && !Settled; round++)
                {
                    var now = rules.Where(r => r.On && r.When.Count > 0 && r.When.All(c => target.Holds(c, r.When))).ToList();
                    bool changed = !now.SequenceEqual(Live);
                    var fresh = now.Except(Live).ToList();
                    started.AddRange(fresh.Select(r => r.Name));
                    Live = now;
                    foreach (var ended in quiet.Keys.Except(now).ToList()) quiet.Remove(ended);
                    if (silence != null) foreach (var rule in now) Silence(rule, silence);
                    changed |= Apply(now, fresh);
                    Settled = !changed;
                }
            }
            finally { running = false; }
            return started;
        }

        /// What the matching rules want. The outputs and fixed 0 dB belong together, so both come from the highest rule that sets one of them.
        Dictionary<string, KeyValuePair<Rule, object>> Wanted(List<Rule> now)
        {
            var wanted = new Dictionary<string, KeyValuePair<Rule, object>>();
            var plays = now.FirstOrDefault(r => r.Do.Any(a => IsOutput(a.Type) && !IsQuiet(r, a.Type)));
            foreach (var rule in now)
                foreach (var a in rule.Do)
                    if (!wanted.ContainsKey(a.Type) && !IsQuiet(rule, a.Type) && (!IsOutput(a.Type) || rule == plays)) wanted[a.Type] = new KeyValuePair<Rule, object>(rule, a.Value);
            // linked volumes move together, so there can't be two different ones. New rules say so themselves
            if (wanted.TryGetValue("vol", out var vol) && wanted.ContainsKey("optVol") && !wanted.ContainsKey("link") && (1.0.Equals(target.Get("link")) || held.Any(h => h.Type == "link" && h.By == vol.Key)))
                wanted["link"] = new KeyValuePair<Rule, object>(vol.Key, 0.0);
            return wanted;
        }

        static bool IsOutput(string type) => type == "outs" || type == "fixed";

        /// Back in the opposite order, but the volumes come after the outputs, and linking them last.
        static double BackOrder(Held h) => h.Type == "link" ? 1000 : h.Type == "vol" || h.Type == "optVol" ? 999 : h.Type == "fixed" ? -ChangeOrder.Of("outs") + (1.0.Equals(h.Was) ? 0.5 : -0.5) : -ChangeOrder.Of(h.Type);

        bool Apply(List<Rule> now, List<Rule> fresh)
        {
            var wanted = Wanted(now);
            bool changed = false;
            foreach (var h in held.Where(h => !wanted.ContainsKey(h.Type)).OrderBy(BackOrder).ToList())
            {
                held.Remove(h);
                Release(h);
                if (h.Type == "vol")
                {
                    foreach (var other in others) Release(other);
                    others.Clear();
                }
                changed = true;
            }
            foreach (var type in wanted.Keys.OrderBy(t => ChangeOrder.Of(t, wanted[t].Value)).ToList())
            {
                var want = wanted[type];
                var h = held.FirstOrDefault(x => x.Type == type);
                if (h != null && type == "vol" && h.Output != target.VolumeInUse) h = OnOutput(h, want.Key);
                if (h != null && h.By == want.Key && Equals(h.Asked, want.Value)) continue;
                changed = true;
                if (h != null && h.By != want.Key && h.Asked != null && !fresh.Contains(want.Key) && !Unchanged(h))
                {
                    h.By = want.Key;   // this one started before it was changed, so it leaves it too
                    h.Asked = want.Value;
                    continue;
                }
                object before = target.Get(type);
                bool anew = h == null || !Unchanged(h) || h.By.Keep && !now.Contains(h.By);
                if (h == null) held.Add(h = new Held { Type = type });
                if (anew) h.Was = before;
                target.Set(type, want.Value);
                h.By = want.Key;
                h.Asked = want.Value;
                h.Became = target.Get(type);
                h.Output = target.VolumeInUse;
                h.Chosen = ChosenBy(h.By);
            }
            return changed;
        }

        /// Another output plays, which has a volume of its own. The rule's volume is for that too, unless the rule chose the output it is for.
        /// Returns what is held for it: null if nothing yet.
        Held OnOutput(Held h, Rule by)
        {
            if (h.By == by && h.Chosen != null && h.Chosen.Equals(ChosenBy(by))) return h;
            held.Remove(h);
            others.Add(h);
            var here = others.FirstOrDefault(o => o.Output == target.VolumeInUse);
            if (here == null) return null;
            others.Remove(here);
            held.Add(here);
            return here;
        }

        static object ChosenBy(Rule rule) => rule.Do.FirstOrDefault(a => a.Type == "outs")?.Value;

        /// Still as the rule left it. Each output has a volume of its own.
        bool Unchanged(Held h) => Equals(target.Get(NameOf(h)), h.Became);

        string NameOf(Held h) => h.Type == "vol" && h.Output != target.VolumeInUse ? h.Output : h.Type;

        void Release(Held h)
        {
            if (!h.By.Keep && Unchanged(h)) target.Set(NameOf(h), h.Was);
        }

        // --------------------------------------------------------------- restarts --
        /// What is to go back when the rules end, to go on with after a restart.
        public List<object> ToJson(IList<Rule> rules) => held.Concat(others).Where(h => rules.Contains(h.By)).Select(h => (object)new Obj
        {
            ["t"] = h.Type, ["was"] = h.Was, ["asked"] = h.Asked, ["became"] = h.Became, ["output"] = h.Output, ["chosen"] = h.Chosen, ["rule"] = h.By.Name, ["other"] = others.Contains(h),
        }).ToList();

        public void FromJson(IEnumerable<object> list, IList<Rule> rules)
        {
            foreach (var o in list.OfType<Obj>())
            {
                o.TryGetValue("was", out var was);
                o.TryGetValue("asked", out var asked);
                o.TryGetValue("became", out var became);
                o.TryGetValue("chosen", out var chosen);
                var h = new Held { Chosen = chosen, Type = o.Str("t"), Was = was, Asked = asked, Became = became, Output = o.Str("output"), By = rules.FirstOrDefault(r => r.Name == o.Str("rule")) ?? new Rule() };
                if (h.Type != null) (o.Flag("other") ? others : held).Add(h);
            }
        }
    }
}
