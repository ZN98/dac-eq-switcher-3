using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    interface IRuleTarget
    {
        bool Holds(Condition condition, IList<Condition> conditions);
        object Get(string type);
        void Set(string type, object value);
        string VolumeInUse { get; }
    }

    /// Resolves one winner per setting. The same engine runs on a real device and in the loop preview.
    /// The last change wins: a rule sets a value once, when it starts, and a later change stays. When no rule sets
    /// it any more, the value from before returns, unless it was changed meanwhile or the rule is told to leave it.
    sealed class RuleEngine
    {
        const int MaxRounds = 8;
        readonly IRuleTarget target;
        readonly Dictionary<string, Lease> active = new Dictionary<string, Lease>();
        readonly List<Lease> otherOutputs = new List<Lease>();
        readonly Dictionary<Rule, HashSet<string>> suppressed = new Dictionary<Rule, HashSet<string>>();
        bool running;

        // A rule temporarily owns a setting. Keep the value before the first owner, including
        // across a priority change. Volume has a different prior value for each output.
        sealed class Lease
        {
            public Rule Owner;
            public string Key, Output;
            public object Before, Requested, Observed, Chosen;

            public Obj Save(bool other) => new Obj
            {
                ["t"] = Key, ["was"] = Before, ["asked"] = Requested, ["became"] = Observed,
                ["output"] = Output, ["chosen"] = Chosen, ["rule"] = Owner.Name, ["other"] = other
            };
        }

        public RuleEngine(IRuleTarget target) => this.target = target;
        public List<Rule> Live { get; private set; } = new List<Rule>();
        public bool Settled { get; private set; } = true;
        public bool Holds(string key) => active.ContainsKey(key);

        /// The rule whose value is still in use, or null.
        public Rule SetBy(string key) => active.TryGetValue(key, out var lease) && Live.Contains(lease.Owner) && Unchanged(lease) ? lease.Owner : null;

        /// The value to return to while a rule's own is in use, or null.
        public object Before(string key) => active.TryGetValue(key, out var lease) && Unchanged(lease) ? lease.Before : null;

        bool Quiet(Rule rule, string key) => suppressed.TryGetValue(rule, out var keys) && keys.Contains(key);
        public bool Overridden(Rule rule, string key) => Live.Contains(rule) &&
            (Quiet(rule, key) || active.TryGetValue(key, out var lease) && (lease.Owner != rule || !Unchanged(lease)));

        public void Again(params string[] keys)
        {
            foreach (var key in keys) if (active.TryGetValue(key, out var lease)) lease.Requested = null;
        }

        public void RenameEq(string from, string to)
        {
            if (!active.TryGetValue("eq", out var eq)) return;
            if (from.Equals(eq.Before)) eq.Before = to;
            if (from.Equals(eq.Observed)) eq.Observed = to;
            if (from.Equals(eq.Requested)) eq.Requested = to;
        }

        public void Replace(Rule old, Rule next)
        {
            Live = Live.Select(r => r == old ? next : r).ToList();
            foreach (var lease in active.Values.Concat(otherOutputs).Where(l => l.Owner == old)) lease.Owner = next;
            if (suppressed.TryGetValue(old, out var quiet))
            {
                suppressed.Remove(old);
                suppressed[next] = quiet;
            }
        }

        void Suppress(IEnumerable<Rule> rules, Func<string, bool> recalled)
        {
            foreach (var rule in rules)
            {
                if (!suppressed.TryGetValue(rule, out var keys)) suppressed.Add(rule, keys = new HashSet<string>());
                keys.UnionWith(rule.Do.Select(a => a.Type).Where(recalled));
            }
        }

        public List<string> Recalled(IReadOnlyList<Rule> rules, Func<string, bool> recalled, bool snapshot)
        {
            foreach (var key in active.Keys.Where(recalled).ToArray()) active.Remove(key);
            if (recalled("vol")) otherOutputs.Clear();
            if (!snapshot) Suppress(Live, recalled);
            return Run(rules, snapshot ? recalled : null);
        }

        public List<string> Run(IReadOnlyList<Rule> rules, Func<string, bool> recall = null)
        {
            var started = new List<string>();
            if (running) return started;
            running = true;
            try
            {
                Settled = false;
                for (int round = 0; round < MaxRounds && !Settled; round++)
                {
                    var next = rules.Where(r => r.On && r.When.Count != 0 && r.When.All(c => target.Holds(c, r.When))).ToList();
                    var fresh = next.Except(Live).ToList();
                    started.AddRange(fresh.Select(r => r.Name));
                    bool changed = !next.SequenceEqual(Live);
                    Live = next;
                    foreach (var rule in suppressed.Keys.Except(next).ToList()) suppressed.Remove(rule);
                    if (recall != null) Suppress(next, recall);
                    bool applied = Apply(Plan(), fresh);
                    Settled = !changed && !applied;
                }
                return started;
            }
            finally { running = false; }
        }

        Dictionary<string, (Rule Owner, object Value)> Plan()
        {
            var plan = new Dictionary<string, (Rule Owner, object Value)>();
            Rule routing = null;
            foreach (var rule in Live)
                foreach (var action in rule.Do)
                {
                    string key = action.Type;
                    if (Quiet(rule, key) || plan.ContainsKey(key)) continue;
                    if (key == "outs" || key == "fixed")
                    {
                        if (routing != null && routing != rule) continue;
                        routing = rule;
                    }
                    plan.Add(key, (rule, action.Value));
                }
            if (plan.TryGetValue("vol", out var volume) && plan.ContainsKey("optVol") && !plan.ContainsKey("link") &&
                (1.0.Equals(target.Get("link")) || active.TryGetValue("link", out var link) && link.Owner == volume.Owner))
                plan.Add("link", (volume.Owner, 0.0));
            return plan;
        }

        bool Apply(Dictionary<string, (Rule Owner, object Value)> plan, List<Rule> fresh)
        {
            bool changed = End(plan.Keys);
            foreach (var pair in plan.OrderBy(p => ChangeOrder.Of(p.Key, p.Value.Value)))
                changed |= Take(pair.Key, pair.Value.Owner, pair.Value.Value, fresh);
            return changed;
        }

        /// Gives back what no rule sets any more.
        bool End(ICollection<string> wanted)
        {
            var ended = active.Values.Where(l => !wanted.Contains(l.Key)).OrderBy(l => ChangeOrder.Restore(l.Key, l.Before)).ToArray();
            foreach (var lease in ended)
            {
                active.Remove(lease.Key);
                Restore(lease);
                if (lease.Key != "vol") continue;
                foreach (var other in otherOutputs) Restore(other);
                otherOutputs.Clear();
            }
            return ended.Length > 0;
        }

        /// Sets one thing for a rule, unless it already did. Returns whether anything changed.
        bool Take(string key, Rule owner, object value, List<Rule> fresh)
        {
            var chosen = owner.Do.FirstOrDefault(a => a.Type == "outs")?.Value;
            var lease = LeaseOf(key, owner, chosen);
            if (lease != null && lease.Owner == owner && Equals(lease.Requested, value)) return false;
            if (lease != null && lease.Owner != owner && lease.Requested != null && !fresh.Contains(owner) && !Unchanged(lease))
            {
                // This rule started before the change by hand, so it leaves it too.
                lease.Owner = owner;
                lease.Requested = value;
                return true;
            }
            bool capture = lease == null || !Unchanged(lease) || lease.Owner.Keep && !Live.Contains(lease.Owner);
            if (lease == null) active.Add(key, lease = new Lease { Key = key });
            if (capture) lease.Before = target.Get(key);
            target.Set(key, value);
            lease.Owner = owner;
            lease.Requested = value;
            lease.Observed = target.Get(key);
            lease.Output = target.VolumeInUse;
            lease.Chosen = chosen;
            return true;
        }

        /// The lease for a setting, or null. Each output has a volume of its own, so after a change of output it is that one's.
        Lease LeaseOf(string key, Rule owner, object chosen)
        {
            active.TryGetValue(key, out var lease);
            if (lease == null || key != "vol" || lease.Output == target.VolumeInUse) return lease;
            if (lease.Owner == owner && chosen != null && chosen.Equals(lease.Chosen)) return lease;
            otherOutputs.Add(lease);
            active.Remove(key);
            lease = otherOutputs.FirstOrDefault(l => l.Output == target.VolumeInUse);
            if (lease != null) { otherOutputs.Remove(lease); active.Add(key, lease); }
            return lease;
        }

        string Address(Lease lease) => lease.Key == "vol" && lease.Output != target.VolumeInUse ? lease.Output : lease.Key;
        bool Unchanged(Lease lease) => Equals(target.Get(Address(lease)), lease.Observed);

        void Restore(Lease lease)
        {
            if (!lease.Owner.Keep && Unchanged(lease)) target.Set(Address(lease), lease.Before);
        }

        public List<object> ToJson(IReadOnlyList<Rule> rules) => active.Values.Concat(otherOutputs)
            .Where(l => rules.Contains(l.Owner)).Select(l => (object)l.Save(otherOutputs.Contains(l))).ToList();

        public void FromJson(IEnumerable<object> saved, IReadOnlyList<Rule> rules)
        {
            foreach (var data in saved.OfType<Obj>())
            {
                string key = data.Str("t");
                if (key == null) continue;
                data.TryGetValue("was", out var before);
                data.TryGetValue("asked", out var requested);
                data.TryGetValue("became", out var result);
                data.TryGetValue("chosen", out var chosen);
                var lease = new Lease
                {
                    Key = key, Output = data.Str("output") ?? "vol", Before = before, Requested = requested, Observed = result,
                    Chosen = chosen, Owner = rules.FirstOrDefault(r => r.Name == data.Str("rule")) ?? new Rule()
                };
                if (data.Flag("other")) otherOutputs.Add(lease); else active[key] = lease;
            }
        }
    }
}
