using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Runs the hotkeys. Everything a key does happens once when it is pressed; volume steps go on while it is held,
    /// and what only lasts while it is held is undone when it is let go.
    sealed class HotkeyRunner : IDisposable
    {
        const int ReleaseMs = 25;   // how often to look whether a key is still down; Windows only tells when it is pressed

        sealed class Held
        {
            public string Type;
            public object Was, Became, Output;
        }

        readonly IActionTarget target;
        readonly IKeyboard keyboard;
        readonly Later release;
        readonly Stack<Held> held = new Stack<Held>();
        List<Hotkey> hotkeys = new List<Hotkey>();
        readonly HashSet<Hotkey> refused = new HashSet<Hotkey>();
        Hotkey down;                // only known for keys that repeat or hold something
        bool recording, paused;

        public HotkeyRunner(IActionTarget target, IKeyboard keyboard)
        {
            this.target = target;
            this.keyboard = keyboard;
            release = new Later(LookForRelease);
            keyboard.Pressed += OnPressed;
        }

        /// A key was pressed and did what it does. Not for every repeat while it is held.
        public event Action<Hotkey> Used;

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
                Unregister();
                recording = value;
                Register();
            }
        }

        /// The user paused the app.
        public bool Paused
        {
            set
            {
                if (paused == value) return;
                Unregister();
                paused = value;
                Register();
            }
        }

        /// Why these keys can't be used, or null. other: the rest of the hotkeys.
        public string Problem(Hotkey keys, IEnumerable<Hotkey> others)
        {
            if (Keys.NeedsModifier(keys.Key, keys.Modifiers)) return "Add Ctrl, Alt or Win";
            if (others.Any(keys.SameKeys)) return "Already used by another hotkey";
            if (hotkeys.Any(h => h.On && !recording && !paused && !refused.Contains(h) && h.SameKeys(keys))) return null;   // it is this one's own
            const int Trial = 0xBFFF;
            if (!keyboard.Register(Trial, keys.Modifiers, keys.Key, false)) return "Used by Windows or another program";
            keyboard.Unregister(Trial);
            return null;
        }

        void Register()
        {
            refused.Clear();
            if (recording || paused) return;
            for (int i = 0; i < hotkeys.Count; i++)
                if (hotkeys[i].On && !keyboard.Register(i + 1, hotkeys[i].Modifiers, hotkeys[i].Key, hotkeys[i].Repeats)) refused.Add(hotkeys[i]);
        }

        void Unregister()
        {
            Release();
            if (recording || paused) return;
            for (int i = 0; i < hotkeys.Count; i++) if (hotkeys[i].On && !refused.Contains(hotkeys[i])) keyboard.Unregister(i + 1);
        }

        void OnPressed(int id)
        {
            if (id < 1 || id > hotkeys.Count) return;
            var hotkey = hotkeys[id - 1];
            bool again = hotkey == down;
            if (!again) Release();
            foreach (var a in hotkey.Do.OrderBy(a => ChangeOrder.Of(a.Type, a.Value))) if (!again || a.Repeats) Run(a);
            if (!again) Used?.Invoke(hotkey);
            if (again || !hotkey.Repeats && !hotkey.Holds) return;
            down = hotkey;
            release.Start(ReleaseMs);
        }

        void Run(QuickAction a)
        {
            object before = target.Get(a.Type);
            a.Run(target);
            if (a.How == How.Hold && before != null) held.Push(new Held { Type = a.Type, Was = before, Became = target.Get(a.Type), Output = target.Get("outs") });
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

        /// What is only for as long as a key is held stays as it is now, because a snapshot was recalled meanwhile.
        public void Forget()
        {
            release.Stop();
            down = null;
            held.Clear();
        }

        public void Dispose()
        {
            Unregister();
            release.Dispose();
            keyboard.Dispose();
        }
    }
}
