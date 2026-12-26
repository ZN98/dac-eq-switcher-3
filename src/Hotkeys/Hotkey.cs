using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// A key, with or without Ctrl, Alt, Shift and Win, and what it does. No other hotkey has the same one.
    sealed class Hotkey
    {
        public int Key, Modifiers;   // as Windows numbers them
        public bool On = true;
        public bool Notify;          // as in Rule
        public List<QuickAction> Do = new List<QuickAction>();

        public bool SameKeys(Hotkey other) => Key == other.Key && Modifiers == other.Modifiers;
        public bool Repeats => Do.Any(a => a.Repeats);
        public bool Holds => Do.Any(a => a.How == How.Hold);

        public Obj ToJson() => new Obj
        {
            ["key"] = Key, ["mods"] = Modifiers, ["on"] = On, ["notify"] = Notify,
            ["do"] = Do.Select(a => (object)a.ToJson()).ToList(),
        };

        /// Null if it isn't a hotkey this version knows.
        public static Hotkey FromJson(Obj o)
        {
            var actions = QuickAction.FromJson(o.Items("do"));
            return actions == null || o.Int("key") <= 0 ? null : new Hotkey { Key = o.Int("key"), Modifiers = o.Int("mods"), On = o.Flag("on", true), Notify = o.Flag("notify"), Do = actions };
        }
    }
}
