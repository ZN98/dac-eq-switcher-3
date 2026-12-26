using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What hotkeys look at and change. A change counts as made by hand.
    interface IHotkeyTarget
    {
        object Get(string type);              // null if there is no such setting now
        void Change(string type, object value);
        IEnumerable<object> AllEqs { get; }
    }

    /// Runs the hotkeys. Everything a key does happens once when it is pressed; volume steps go on while it is held,
    /// and what only lasts while it is held is undone when it is let go.
    sealed class HotkeyRunner : IDisposable
    {
        /// The order things are done in, whatever order they were added in: a scene and the output change the volume, and the
        /// EQ comes last, as in rules. What isn't listed comes in between.
        static readonly string[] first = { "power", "scene", "input", "outs", "link" }, last = { "eqOn", "eq" };

        const int ReleaseMs = 25;   // how often to look whether a key is still down; Windows only tells when it is pressed

        sealed class Held
        {
            public string Type;
            public object Was, Became, Output;
        }

        readonly IHotkeyTarget target;
        readonly IKeyboard keyboard;
        readonly Later release;
        readonly Stack<Held> held = new Stack<Held>();
        List<Hotkey> hotkeys = new List<Hotkey>();
        readonly HashSet<Hotkey> refused = new HashSet<Hotkey>();
        Hotkey down;                // only known for keys that repeat or hold something
        bool recording;

        public HotkeyRunner(IHotkeyTarget target, IKeyboard keyboard)
        {
            this.target = target;
            this.keyboard = keyboard;
            release = new Later(LookForRelease);
            keyboard.Pressed += OnPressed;
        }

        /// Windows didn't let the app have this key, usually because another program has it.
        public bool Refused(Hotkey hotkey) => refused.Contains(hotkey);

        public void Use(List<Hotkey> list)
        {
            Unregister();
            hotkeys = list;
            Register();
        }

        /// While keys are being chosen none of them does anything.
        public bool Recording
        {
            set
            {
                if (recording == value) return;
                recording = value;
                if (value) Unregister(); else Register();
            }
        }

        /// Why these keys can't be used, or null. other: the rest of the hotkeys.
        public string Problem(Hotkey keys, IEnumerable<Hotkey> others)
        {
            if (Keys.NeedsModifier(keys.Key, keys.Modifiers)) return "Add Ctrl, Alt or Win";
            if (others.Any(keys.SameKeys)) return "Already used by another hotkey";
            if (hotkeys.Any(h => h.On && !recording && !refused.Contains(h) && h.SameKeys(keys))) return null;   // it is this one's own
            const int Trial = 0xBFFF;
            if (!keyboard.Register(Trial, keys.Modifiers, keys.Key, false)) return "Used by Windows or another program";
            keyboard.Unregister(Trial);
            return null;
        }

        void Register()
        {
            refused.Clear();
            if (recording) return;
            for (int i = 0; i < hotkeys.Count; i++)
                if (hotkeys[i].On && !keyboard.Register(i + 1, hotkeys[i].Modifiers, hotkeys[i].Key, hotkeys[i].Repeats)) refused.Add(hotkeys[i]);
        }

        void Unregister()
        {
            Release();
            for (int i = 0; i < hotkeys.Count; i++) if (hotkeys[i].On && !refused.Contains(hotkeys[i])) keyboard.Unregister(i + 1);
        }

        void OnPressed(int id)
        {
            if (id < 1 || id > hotkeys.Count) return;
            var hotkey = hotkeys[id - 1];
            bool again = hotkey == down;
            if (!again) Release();
            foreach (var a in hotkey.Do.OrderBy(a => Place(a.Type))) if (!again || a.Repeats) Run(a);
            if (again || !hotkey.Repeats && !hotkey.Holds) return;
            down = hotkey;
            release.Start(ReleaseMs);
        }

        static int Place(string type)
        {
            int early = Array.IndexOf(first, type), late = Array.IndexOf(last, type);
            return early >= 0 ? early - first.Length : late >= 0 ? late + 1 : 0;
        }

        void Run(HotkeyAction a)
        {
            object now = target.Get(a.Type);
            if (now == null) return;
            switch (a.How)
            {
                case How.Set: target.Change(a.Type, a.Value); break;
                case How.Toggle: target.Change(a.Type, now.Equals(0.0) ? 1.0 : 0.0); break;
                case How.Next: Move(a, now, 1); break;
                case How.Previous: Move(a, now, -1); break;
                case How.Up: target.Change(a.Type, Moved((double)now, (double)a.Value)); break;
                case How.Down: target.Change(a.Type, Moved((double)now, -(double)a.Value)); break;
                case How.Hold:
                    target.Change(a.Type, a.Value);
                    held.Push(new Held { Type = a.Type, Was = now, Became = target.Get(a.Type), Output = target.Get("outs") });
                    break;
            }
        }

        /// The DAC doesn't have every half dB, but a step always goes somewhere.
        static double Moved(double from, double by)
        {
            double to = DacControl.Step(from + by);
            return to == from ? DacControl.Step(from + Math.Sign(by)) : to;
        }

        /// The next one in the list, and after the last the first again.
        void Move(HotkeyAction a, object now, int by)
        {
            var all = target.AllEqs.ToList();
            var list = a.Among == null ? all : a.Type == "eq" ? a.Among.Where(v => all.Contains(v) || Settings.NoEq.Equals(v)).ToList() : a.Among;
            if (list.Count == 0) return;
            int at = list.IndexOf(now);
            target.Change(a.Type, list[at < 0 ? (by > 0 ? 0 : list.Count - 1) : (at + by + list.Count) % list.Count]);
        }

        void LookForRelease()
        {
            if (down != null && keyboard.IsDown(down.Key)) release.Start(ReleaseMs); else Release();
        }

        /// Puts back what was only for as long as the key was held, unless it was changed meanwhile. Each output has a volume of its own.
        void Release()
        {
            release.Stop();
            down = null;
            while (held.Count > 0)
            {
                var h = held.Pop();
                if (Equals(target.Get(h.Type), h.Became) && (h.Type != "vol" || Equals(target.Get("outs"), h.Output))) target.Change(h.Type, h.Was);
            }
        }

        public void Dispose()
        {
            Unregister();
            release.Dispose();
            keyboard.Dispose();
        }
    }
}
