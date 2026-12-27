using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Finds rules that would keep undoing each other: one sets something that starts the other, which sets something that ends or starts the
    /// first. Two rules are tried together with everything they wait for being in every way that makes a difference to them.
    static class RuleLoops
    {
        const int MostTries = 20000, MinutesOfDay = 24 * 60;

        /// The name of the rule that the one at a place goes round in circles with, or null.
        public static string Find(IList<Rule> rules, int at)
        {
            var rule = rules[at];
            if (!rule.On) return null;
            return rules.FirstOrDefault(other => other != rule && other.On && !Loops(new[] { other }) && Loops(rules.Where(r => r == rule || r == other).ToList()))?.Name;
        }

        static bool Loops(IList<Rule> rules)
        {
            var set = new HashSet<string>(rules.SelectMany(r => r.Do).Select(a => a.Type));
            if (!rules.Any(r => r.When.Any(c => set.Contains(Name(c))))) return false;
            var choices = rules.SelectMany(r => r.When).GroupBy(Name).ToDictionary(g => g.Key, g => g.SelectMany(Around).Concat(rules.SelectMany(r => r.Do).Where(a => a.Type == g.Key).Select(a => a.Value)).Distinct().ToList());
            long tries = choices.Values.Aggregate(1L, (all, c) => Math.Min(MostTries, all * c.Count));
            for (long n = 0; n < tries; n++)
            {
                var world = new World();
                long rest = n;
                foreach (var c in choices) { world.Now[c.Key] = c.Value[(int)(rest % c.Value.Count)]; rest /= c.Value.Count; }
                var engine = new RuleEngine(world);
                engine.Run(rules);
                if (!engine.Settled) return true;
            }
            return false;
        }

        /// What a condition looks at. Each program is something of its own.
        static string Name(Condition c) => c.Type == "out" ? "outs" : c.Type == "run" || c.Type == "front" ? c.Type + " " + c.Text : c.Type;

        /// Values that make it true and that don't.
        static IEnumerable<object> Around(Condition c)
        {
            switch (c.Type)
            {
                case "run": case "front": case "full": case "lock": return new object[] { 0.0, 1.0 };
                case "time": return Times(c).SelectMany(t => new object[] { (double)t, (double)((t + MinutesOfDay - 1) % MinutesOfDay) });
                case "day": return Enumerable.Range(0, 7).Select(d => (object)(double)(1 << d));
                case "eq": return new[] { c.Value, "\n" };   // no EQ is called that
                case "out": return new object[] { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0 };
                default: return IsLevel(c) || c.Type == "idle" ? new object[] { (double)c.Value - 1, (double)c.Value + 1 } : new object[] { c.Value, (double)c.Value == 0 ? 1.0 : (double)c.Value - 1 };
            }
        }

        static bool IsLevel(Condition c) => c.Type == "vol" || c.Type == "optVol" || c.Type == "micVol";

        static int[] Times(Condition c) => ((List<object>)c.Value).Select(v => (int)TimeSpan.Parse((string)v).TotalMinutes).ToArray();

        /// A PC and a DAC in which only what the rules look at exists.
        sealed class World : IRuleTarget
        {
            public readonly Dictionary<string, object> Now = new Dictionary<string, object>();
            public string VolumeInUse => "vol";
            public object Get(string type) => Now.TryGetValue(type, out var v) ? v : null;
            public void Set(string type, object value) { if (value != null) Now[type] = value; }

            public bool Holds(Condition c, IList<Condition> with)
            {
                object now = Now[Name(c)];
                if (c.Type == "time")
                {
                    int t = (int)(double)now, from = Times(c)[0], to = Times(c)[1];
                    return from <= to ? t >= from && t < to : t >= from || t < to;
                }
                if (c.Type == "day") return ((int)(double)now & c.Number) != 0;
                if (c.Type == "run" || c.Type == "front" || c.Type == "full" || c.Type == "lock") return 1.0.Equals(now) != c.Not;
                if (c.Includes) return ((int)(double)now & c.Number) == c.Number != c.Not;
                if (IsLevel(c) || c.Type == "idle") return c.Not ? (double)now < (double)c.Value : (double)now > (double)c.Value;
                return now.Equals(c.Value) != c.Not;
            }
        }
    }
}
