using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// How something is changed. Which ones make sense depends on the setting: on/off, one of a list, or a number.
    /// Hold is only for hotkeys, Choose (a list to pick from) only for the menu of the tray icon.
    enum How { Set, Toggle, Next, Previous, Up, Down, Hold, Choose }

    /// What hotkeys and the menu look at and change. A change counts as made by hand.
    interface IActionTarget
    {
        object Get(string type);              // null if there is no such setting now
        void Change(string type, object value);
        List<object> Among(string type);      // what there is to go through, for an action without a list of its own
        double Nearest(string type, double value);   // that the setting has
    }

    /// One thing a hotkey or an item of the menu does.
    sealed class QuickAction
    {
        public string Type;          // the setting, named as in rules or as the DAC's settings are
        public How How;
        public object Value;         // Set and Hold: what to; Up and Down: by how much
        public List<object> Among;   // Next, Previous and Choose: the values to go through; null: every one there is, or for Next and
                                     // Previous of anything but the EQ what the DAC's own knob steps through

        public bool Repeats => How == How.Up || How == How.Down;

        public Obj ToJson() => new Obj { ["t"] = Type, ["how"] = How.ToString().ToLowerInvariant(), ["v"] = Value, ["among"] = Among };

        /// Null if it isn't one this version knows.
        public static QuickAction FromJson(Obj o)
        {
            if (o.Str("t") == null || !Enum.TryParse(o.Str("how"), true, out How how)) return null;
            o.TryGetValue("v", out var value);
            o.TryGetValue("among", out var among);
            bool listed = how == How.Next || how == How.Previous || how == How.Choose;
            if (!listed && how != How.Toggle && !(o.Str("t") == "eq" || o.Str("t") == "snapshot" ? value is string : value is double)) return null;
            if (listed && among != null && (!(among is List<object> l) || l.Count == 0)) return null;
            return new QuickAction { Type = o.Str("t"), How = how, Value = value, Among = among as List<object> };
        }

        /// All of a list, or null if there are none or one isn't known.
        public static List<QuickAction> FromJson(IEnumerable<object> list)
        {
            var all = list.OfType<Obj>().Select(FromJson).ToList();
            return all.Count > 0 && !all.Contains(null) ? all : null;
        }

        /// An EQ got another name, or null: it was deleted.
        public void RenameEq(string from, string to)
        {
            if (Type != "eq") return;
            if (from.Equals(Value)) Value = to ?? Settings.NoEq;
            if (Among == null) return;
            Among = Among.Where(v => to != null || !from.Equals(v)).Select(v => from.Equals(v) ? to : v).ToList();
            if (Among.Count == 0) Among = null;
        }

        public void RenameSnapshot(string from, string to)
        {
            if (Type != "snapshot") return;
            if (from.Equals(Value)) Value = to;
            if (Among != null) Among = Among.Select(v => from.Equals(v) ? to : v).ToList();
        }

        public bool Recalls(string snapshot) => Type == "snapshot" && How == How.Set && snapshot.Equals(Value);

        /// Does it once. What a key only holds is up to HotkeyRunner.
        public void Run(IActionTarget target)
        {
            object now = target.Get(Type);
            if (now == null) return;
            switch (How)
            {
                case How.Set:
                case How.Hold: target.Change(Type, Value); break;
                case How.Toggle: target.Change(Type, now.Equals(0.0) ? 1.0 : 0.0); break;
                case How.Next: Move(target, now, 1); break;
                case How.Previous: Move(target, now, -1); break;
                case How.Up: target.Change(Type, Moved(target, (double)now, (double)Value)); break;
                case How.Down: target.Change(Type, Moved(target, (double)now, -(double)Value)); break;
            }
        }

        /// The DAC doesn't have every half dB, but a step always goes somewhere.
        double Moved(IActionTarget target, double from, double by)
        {
            double to = target.Nearest(Type, from + by);
            return to == from ? target.Nearest(Type, from + Math.Sign(by)) : to;
        }

        /// The next one in the list, and after the last the first again.
        void Move(IActionTarget target, object now, int by)
        {
            var list = Among ?? target.Among(Type);
            if (list.Count == 0) return;
            int at = list.IndexOf(now);
            if (at < 0) at = by > 0 ? -1 : list.Count;
            // some can't be set now, such as headphones with fixed 0 dB
            for (int i = 1; i <= list.Count && now.Equals(target.Get(Type)); i++) target.Change(Type, list[(at + i * by % list.Count + 2 * list.Count) % list.Count]);
        }
    }
}
