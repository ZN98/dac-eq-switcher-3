using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// How a key changes a setting. Which ones make sense depends on the setting: on/off, one of a list, or a volume.
    enum How { Set, Toggle, Next, Previous, Up, Down, Hold }

    /// One thing a hotkey does.
    sealed class HotkeyAction
    {
        public string Type;          // the setting, named as in rules or as the DAC's settings are
        public How How;
        public object Value;         // Set and Hold: what to; Up and Down: by how many dB
        public List<object> Among;   // Next and Previous: the values to go through; null: every EQ there is, or for others what the DAC's own knob steps through

        public bool Repeats => How == How.Up || How == How.Down;
    }

    /// A key, with or without Ctrl, Alt, Shift and Win, and what it does. No other hotkey has the same one.
    sealed class Hotkey
    {
        public int Key, Modifiers;   // as Windows numbers them
        public bool On = true;
        public List<HotkeyAction> Do = new List<HotkeyAction>();

        public bool SameKeys(Hotkey other) => Key == other.Key && Modifiers == other.Modifiers;
        public bool Repeats => Do.Any(a => a.Repeats);
        public bool Holds => Do.Any(a => a.How == How.Hold);

        public Obj ToJson() => new Obj
        {
            ["key"] = Key, ["mods"] = Modifiers, ["on"] = On,
            ["do"] = Do.Select(a => (object)new Obj { ["t"] = a.Type, ["how"] = a.How.ToString().ToLowerInvariant(), ["v"] = a.Value, ["among"] = a.Among }).ToList(),
        };

        /// Null if it isn't a hotkey this version knows.
        public static Hotkey FromJson(Obj o)
        {
            var hotkey = new Hotkey { Key = o.Int("key"), Modifiers = o.Int("mods"), On = o.Flag("on", true) };
            foreach (var a in o.Items("do").OfType<Obj>())
            {
                if (a.Str("t") == null || !Enum.TryParse(a.Str("how"), true, out How how)) return null;
                a.TryGetValue("v", out var value);
                a.TryGetValue("among", out var among);
                bool eq = a.Str("t") == "eq", needsValue = how != How.Toggle && how != How.Next && how != How.Previous;
                if (needsValue && !(eq ? value is string : value is double)) return null;
                if (how == How.Next || how == How.Previous) if (among != null && (!(among is List<object> l) || l.Count == 0)) return null;
                hotkey.Do.Add(new HotkeyAction { Type = a.Str("t"), How = how, Value = value, Among = among as List<object> });
            }
            return hotkey.Key > 0 && hotkey.Do.Count > 0 ? hotkey : null;
        }

        /// An EQ got another name, or null: it was deleted.
        public void RenameEq(string from, string to)
        {
            foreach (var a in Do.Where(a => a.Type == "eq"))
            {
                if (from.Equals(a.Value)) a.Value = to ?? Settings.NoEq;
                if (a.Among == null) continue;
                a.Among = a.Among.Where(v => to != null || !from.Equals(v)).Select(v => from.Equals(v) ? to : v).ToList();
                if (a.Among.Count == 0) a.Among = null;
            }
        }
    }
}
