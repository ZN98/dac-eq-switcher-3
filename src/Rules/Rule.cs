using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Something a rule waits for.
    ///   out       the output in use (mask, or out on the DX5 II);  input, gain  their number
    ///   run       a program is open;  front  it is in front;  full  a program is full screen
    ///   time      ["22:00", "07:00"];  day  one bit each from Monday;  idle  minutes;  lock  the PC is locked
    sealed class Condition
    {
        public string Type;
        public bool Not;      // the second of the two verbs: is not, less than ...
        public object Value;

        public string Text => (Value as string ?? "").ToLowerInvariant();
        public int Number => Value is double d ? (int)d : 0;
    }

    /// Something a rule sets. The types and the order they are applied in are in RuleEngine.Order.
    sealed class RuleAction
    {
        public string Type;
        public object Value;   // double, or a string for eq
    }

    sealed class Rule
    {
        public string Name;
        public bool On = true;
        public bool Keep;      // leave the settings as they are when the rule ends
        public List<Condition> When = new List<Condition>();
        public List<RuleAction> Do = new List<RuleAction>();

        public bool Uses(string condition) => On && When.Any(c => c.Type == condition);

        public Obj ToJson() => new Obj
        {
            ["name"] = Name, ["on"] = On, ["keep"] = Keep,
            ["when"] = When.Select(c => (object)new Obj { ["t"] = c.Type, ["op"] = c.Not ? 1 : 0, ["v"] = c.Value }).ToList(),
            ["do"] = Do.Select(a => (object)new Obj { ["t"] = a.Type, ["v"] = a.Value }).ToList(),
        };

        /// Null if it isn't a rule this version knows.
        public static Rule FromJson(Obj o)
        {
            var rule = new Rule { Name = o.Str("name"), On = o.Flag("on", true), Keep = o.Flag("keep") };
            foreach (var c in o.Items("when").OfType<Obj>()) rule.When.Add(new Condition { Type = c.Str("t"), Not = c.Int("op") == 1, Value = Plain(c, "v") });
            foreach (var a in o.Items("do").OfType<Obj>()) rule.Do.Add(new RuleAction { Type = a.Str("t"), Value = Plain(a, "v") });
            bool known = rule.When.Count > 0 && rule.When.All(c => Array.IndexOf(Conditions, c.Type) >= 0)
                && rule.Do.Count > 0 && rule.Do.All(a => Array.IndexOf(RuleEngine.Order, a.Type) >= 0 && a.Value is string == (a.Type == "eq"));
            return known ? rule : null;
        }

        static readonly string[] Conditions = { "out", "input", "gain", "run", "front", "full", "time", "day", "idle", "lock" };

        static object Plain(Obj o, string key) => o.TryGetValue(key, out var v) && v is bool b ? (b ? 1.0 : 0.0) : v;
    }
}
