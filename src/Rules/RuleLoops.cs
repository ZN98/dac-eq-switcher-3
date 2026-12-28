using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Bounded preview for the editor. Evaluate predicate boundaries in memory, without touching the DAC.
    static class RuleLoops
    {
        const int Limit = 20000;

        public static string Find(IReadOnlyList<Rule> rules, int at)
        {
            if (at < 0 || at >= rules.Count || !rules[at].On) return null;
            var edited = rules[at];
            foreach (var other in rules.Where(r => r != edited && r.On))
                if (!Loops(new[] { other }) && Loops(rules.Where(r => r == edited || r == other).ToList())) return other.Name;
            return null;
        }

        static bool Loops(IReadOnlyList<Rule> rules)
        {
            var actions = rules.SelectMany(r => r.Do).ToList();
            var inputs = rules.SelectMany(r => r.When).GroupBy(Key).ToList();
            if (!inputs.Any(g => actions.Any(a => a.Type == g.Key))) return false;
            var choices = inputs.ToDictionary(g => g.Key, g => g.SelectMany(Samples)
                .Concat(actions.Where(a => a.Type == g.Key).Select(a => a.Value)).Distinct().ToList());
            long count = choices.Values.Aggregate(1L, (n, list) => Math.Min(Limit, n * list.Count));
            for (int i = 0; i < count; i++)
            {
                var world = new Preview();
                int index = i;
                foreach (var entry in choices)
                {
                    world.Set(entry.Key, entry.Value[index % entry.Value.Count]);
                    index /= entry.Value.Count;
                }
                var engine = new RuleEngine(world);
                engine.Run(rules);
                if (!engine.Settled) return true;
            }
            return false;
        }

        static string Key(Condition c) => c.Type == "out" ? "outs" :
            c.Type == "run" || c.Type == "front" ? c.Type + " " + c.Text : c.Type;
        static bool Level(Condition c) => c.Type == "vol" || c.Type == "optVol" || c.Type == "micVol" || c.Type == "idle";
        static int[] Times(Condition c) => ((List<object>)c.Value).Select(v => (int)TimeSpan.Parse((string)v).TotalMinutes).ToArray();

        static IEnumerable<object> Samples(Condition c)
        {
            switch (c.Type)
            {
                case "run": case "full": case "lock": case "front": return new object[] { 0.0, 1.0 };
                case "time": return Times(c).SelectMany(t => new object[] { (double)t, (double)((t + 1439) % 1440) });
                case "day": return Enumerable.Range(0, 7).Select(day => (object)(double)(1 << day));
                case "out": return Enumerable.Range(1, 7).Select(n => (object)(double)n);
                case "eq": return new object[] { c.Value, "\n" };
                default:
                    double v = (double)c.Value;
                    return Level(c) ? new object[] { v - 1, v + 1 } : new object[] { v, v == 0 ? 1.0 : v - 1 };
            }
        }

        sealed class Preview : IRuleTarget
        {
            readonly Dictionary<string, object> values = new Dictionary<string, object>();
            public string VolumeInUse => "vol";
            public object Get(string key) => values.TryGetValue(key, out var v) ? v : null;
            public void Set(string key, object value) { if (value != null) values[key] = value; }

            public bool Holds(Condition c, IList<Condition> conditions)
            {
                var now = Get(Key(c));
                switch (c.Type)
                {
                    case "time":
                        var time = Times(c);
                        double minute = (double)now;
                        return time[0] > time[1] ? minute >= time[0] || minute < time[1] : minute >= time[0] && minute < time[1];
                    case "day": return ((int)(double)now & c.Number) != 0;
                    case "run": case "front": case "lock": case "full": return 1.0.Equals(now) != c.Not;
                    default: return c.Matches(now, true, Level(c));
                }
            }
        }
    }
}
