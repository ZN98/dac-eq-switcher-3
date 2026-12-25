using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What rules look at and change.
    interface IRuleTarget
    {
        bool Holds(Condition condition);
        object Get(string type);
        void Set(string type, object value);
    }

    /// Runs the rules. Every matching rule counts; where two set the same thing, the higher one in the list wins.
    /// When no matching rule sets something any more it goes back to what it was, unless it was changed by hand
    /// meanwhile or the rule is told to leave it.
    sealed class RuleEngine
    {
        /// Everything a rule can set, in the order it is done. The output comes before the volume because the DAC
        /// remembers a volume for each output. Things go back in the opposite order.
        public static readonly string[] Order = { "power", "input", "outs", "gain", "filter", "cap", "vol", "optVol", "mute", "bright", "micMute", "eq" };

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
        double? limit;             // volume limit now
        double? limitedFrom;       // the volume before the limit brought it down
        double limitedTo;          // what it became, on which output
        object limitedOn;
        bool running;

        public RuleEngine(IRuleTarget target) => this.target = target;

        /// The rules that match now, highest first.
        public List<Rule> Live { get; private set; } = new List<Rule>();

        /// The most line out and headphones may be set to.
        public double? VolumeLimit => limit;

        /// True while a rule sets the EQ.
        public bool HoldsEq => held.Any(h => h.Type == "eq");

        /// True if a higher rule sets the same thing.
        public bool Overridden(Rule rule, string type) => Live.Contains(rule) && held.Any(h => h.Type == type && h.By != rule);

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

        /// The volume was changed by hand, so it stays where it is when the limit ends.
        public void VolumeChanged() => limitedFrom = null;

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
                    var now = rules.Where(r => r.On && r.When.Count > 0 && r.When.All(target.Holds)).ToList();
                    bool changed = !now.SequenceEqual(Live);
                    started.AddRange(now.Except(Live).Select(r => r.Name));
                    Live = now;
                    changed |= Apply(now);
                    if (!changed) break;
                }
                KeepWithinLimit();
            }
            finally { running = false; }
            return started;
        }

        bool Apply(List<Rule> now)
        {
            var wanted = new Dictionary<string, KeyValuePair<Rule, object>>();
            foreach (var rule in now)
                foreach (var a in rule.Do)
                    if (!wanted.ContainsKey(a.Type)) wanted[a.Type] = new KeyValuePair<Rule, object>(rule, a.Value);

            bool changed = false;
            foreach (var type in Order.Reverse())
            {
                var h = held.FirstOrDefault(x => x.Type == type);
                if (h == null || wanted.ContainsKey(type)) continue;
                held.Remove(h);
                Release(h);
                changed = true;
            }
            foreach (var type in Order)
            {
                if (!wanted.TryGetValue(type, out var want)) continue;
                var h = held.FirstOrDefault(x => x.Type == type);
                if (h != null && h.By == want.Key && Equals(h.Asked, want.Value)) continue;
                changed = true;
                object before = Get(type);
                bool byHand = h == null || type != "eq" && !Unchanged(h) || h.By.Keep && !now.Contains(h.By);
                if (h == null) held.Add(h = new Held { Type = type });
                if (byHand) h.Was = before;
                Set(type, want.Value);
                h.By = want.Key;
                h.Asked = want.Value;
                h.Became = Get(type);
                h.Output = target.Get("outs");
            }
            return changed;
        }

        /// Still as the rule left it. Each output has a volume of its own, so on another output it isn't.
        bool Unchanged(Held h) => Equals(Get(h.Type), h.Became) && (h.Type != "vol" || Equals(target.Get("outs"), h.Output));

        object Get(string type) => type == "cap" ? limit : target.Get(type);

        void Set(string type, object value)
        {
            if (type == "cap") limit = (double)value;
            else target.Set(type, value);
        }

        void Release(Held h)
        {
            if (h.Type == "cap")   // a limit always ends with its rule
            {
                limit = null;
                if (h.By.Keep) limitedFrom = null;
            }
            else if (h.By.Keep) { if (h.Type == "eq") target.Set("eqDefault", target.Get("eq")); }
            else if (h.Type == "eq" || Unchanged(h)) target.Set(h.Type, h.Was);
        }

        void KeepWithinLimit()
        {
            if (limitedFrom != null && (limit == null || limit > limitedTo))
            {
                double from = limitedFrom.Value;
                limitedFrom = null;
                if (Equals(target.Get("vol"), limitedTo) && Equals(target.Get("outs"), limitedOn)) SetVolume(from);
            }
            if (limit == null) return;
            target.Set("fixed", 0.0);   // fixed 0 dB would ignore the limit
            double now = (double)target.Get("vol");
            if (now <= limit) return;
            SetVolume(limit.Value);
            limitedFrom = limitedFrom ?? now;
            limitedTo = limit.Value;
            limitedOn = target.Get("outs");
        }

        /// A volume a rule set stays that rule's when the limit moves it.
        void SetVolume(double to)
        {
            var h = held.FirstOrDefault(x => x.Type == "vol");
            bool ours = h != null && Unchanged(h);
            target.Set("vol", to);
            if (ours) h.Became = target.Get("vol");
        }
    }
}
