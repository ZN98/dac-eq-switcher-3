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

    /// Something a rule sets: outs, eq, cap (a volume limit), micMute, micVol, or one of the DAC's settings.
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
        public bool? Notify;   // notifies whatever Settings say, or never; null: as they say
        public List<Condition> When = new List<Condition>();
        public List<RuleAction> Do = new List<RuleAction>();

        public bool Uses(string condition) => On && When.Any(c => c.Type == condition);

        public Obj ToJson() => new Obj
        {
            ["name"] = Name, ["on"] = On, ["keep"] = Keep, ["notify"] = Notify,
            ["when"] = When.Select(c => (object)new Obj { ["t"] = c.Type, ["op"] = c.Not ? 1 : 0, ["v"] = c.Value }).ToList(),
            ["do"] = Do.Select(a => (object)new Obj { ["t"] = a.Type, ["v"] = a.Value }).ToList(),
        };

        /// An EQ it waits for got another name, or was deleted.
        public void RenameEq(string from, string to)
        {
            foreach (var c in When.Where(c => c.Type == "eq" && from.Equals(c.Value))) c.Value = to;
        }

        /// Null if it isn't a rule this version knows.
        public static Rule FromJson(Obj o)
        {
            var rule = new Rule { Name = o.Str("name"), On = o.Flag("on", true), Keep = o.Flag("keep"), Notify = Notices.Own(o) };
            foreach (var c in o.Items("when").OfType<Obj>()) rule.When.Add(new Condition { Type = c.Str("t"), Not = c.Int("op") == 1, Value = Plain(c, "v") });
            foreach (var a in o.Items("do").OfType<Obj>()) rule.Do.Add(new RuleAction { Type = a.Str("t"), Value = Plain(a, "v") });
            bool known = rule.When.Count > 0 && rule.When.All(c => CanWaitFor(c.Type) && c.Type == "eq" == (c.Value is string && !Surroundings.Knows(c.Type)))
                && rule.Do.Count > 0 && rule.Do.All(a => CanSet(a.Type) && (a.Type == "eq" ? a.Value is string : a.Value is double));
            return known ? rule : null;
        }

        /// Fixed 0 dB would ignore a volume limit. A scene is several settings at once, which couldn't be put back one by one.
        static bool CanSet(string type) => type != null && type != "fixed" && type != "scene" && !type.StartsWith("cyc");

        /// A volume limit is only ever set by rules.
        static bool CanWaitFor(string type) => type != null && type != "cap" && !type.StartsWith("cyc");

        static object Plain(Obj o, string key) => o.TryGetValue(key, out var v) && v is bool b ? (b ? 1.0 : 0.0) : v;
    }
}
