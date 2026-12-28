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
        public bool Includes; // for the DX1 II's outputs: these play, and maybe others too
        public object Value;

        public bool Matches(object now, bool supportsMask, bool threshold)
        {
            if (now == null) return false;
            if (Includes) return supportsMask && (((int)(double)now & Number) == Number) != Not;
            if (threshold) return Not ? (double)now < (double)Value : (double)now > (double)Value;
            return now.Equals(Value) != Not;
        }

        public string Text => (Value as string ?? "").ToLowerInvariant();
        public int Number => Value is double d ? (int)d : 0;
    }

    /// Something a rule sets: outs, eq, micMute, micVol, or one of the DAC's settings.
    sealed class RuleAction
    {
        public string Type;
        public object Value;   // a double, or the name of an EQ
    }

    sealed class Rule
    {
        public string Name;
        public bool On = true;
        public bool Keep;      // leave the settings as they are when the rule ends
        public bool Notify;    // notifies whatever Settings say
        public List<Condition> When = new List<Condition>();
        public List<RuleAction> Do = new List<RuleAction>();

        public bool Uses(string condition) => On && When.Any(c => c.Type == condition);

        public Obj ToJson() => new Obj
        {
            ["name"] = Name, ["on"] = On, ["keep"] = Keep, ["notify"] = Notify,
            ["when"] = When.Select(c => (object)new Obj { ["t"] = c.Type, ["op"] = (c.Not ? 1 : 0) + (c.Includes ? 2 : 0), ["v"] = c.Value }).ToList(),
            ["do"] = Do.Select(a => (object)new Obj { ["t"] = a.Type, ["v"] = a.Value }).ToList(),
        };

        /// An EQ got another name.
        public void RenameEq(string from, string to)
        {
            foreach (var c in When.Where(c => c.Type == "eq" && from.Equals(c.Value))) c.Value = to;
            foreach (var a in Do.Where(a => a.Type == "eq" && from.Equals(a.Value))) a.Value = to;
        }

        public bool UsesEq(string name) => When.Any(c => c.Type == "eq" && name.Equals(c.Value)) || Do.Any(a => a.Type == "eq" && name.Equals(a.Value));

        /// Rules from version 2 have no name. They get the one of the EQ they set, or a number.
        public static void GiveNames(IList<Rule> rules)
        {
            bool Taken(string name) => rules.Any(r => name.Equals(r.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var rule in rules.Where(r => string.IsNullOrWhiteSpace(r.Name)))
            {
                string first = rule.Do.FirstOrDefault(a => a.Type == "eq")?.Value as string, name = string.IsNullOrEmpty(first) ? null : first;
                for (int i = name == null ? 1 : 2; name == null || Taken(name); i++) name = string.IsNullOrEmpty(first) ? "Rule " + i : first + " (" + i + ")";
                rule.Name = name;
            }
        }

        /// Null if it isn't a rule this version knows.
        public static Rule FromJson(Obj o)
        {
            var rule = new Rule { Name = o.Str("name"), On = o.Flag("on", true), Keep = o.Flag("keep"), Notify = o.Flag("notify") };
            foreach (var c in o.Items("when").OfType<Obj>()) rule.When.Add(new Condition { Type = c.Str("t"), Not = (c.Int("op") & 1) != 0, Includes = c.Str("t") == "out" && c.Int("op") > 1, Value = Plain(c, "v") });
            foreach (var a in o.Items("do").OfType<Obj>().Where(a => a.Str("t") != "cap")) rule   // until 3.0.4 there was a volume limit
                .Do.Add(new RuleAction { Type = a.Str("t"), Value = Plain(a, "v") });
            bool known = rule.When.Count > 0 && rule.When.All(c => CanWaitFor(c.Type) && c.Type == "eq" == (c.Value is string && !Surroundings.Knows(c.Type)))
                && (rule.Do.Count > 0 || rule.Notify) && rule.Do.All(a => CanSet(a.Type) && (a.Type == "eq" ? a.Value is string : a.Value is double));
            return known ? rule : null;
        }

        /// A scene or snapshot cannot be undone one setting at a time.
        static bool CanSet(string type) => type != null && type != "snapshot" && type != "scene" && !type.StartsWith("cyc");

        static bool CanWaitFor(string type) => type != null && type != "cap" && type != "snapshot" && !type.StartsWith("cyc");

        static object Plain(Obj o, string key) => o.TryGetValue(key, out var v) && v is bool b ? (b ? 1.0 : 0.0) : v;
    }
}
