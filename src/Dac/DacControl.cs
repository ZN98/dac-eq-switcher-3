using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher
{
    /// The DAC as the rest of the app sees it: its settings, and changing them.
    ///
    /// A change shows at once. The DAC repeats every change it accepts a moment later, so while a setting is being changed
    /// what it says about that one is only noted; when the changes stop, whatever the DAC says is what counts.
    sealed class DacControl : IDisposable
    {
        const int SettleMs = 500;
        const int FadeMs = 800, FadeStepMs = 40;
        const int ClipShownMs = 1000;
        const int SceneMs = 700;       // for the DAC to report a scene it was told to recall
        const int SceneQuietMs = 150;  // once it has started to, the scene is in when nothing came for this long
        const int ResetStartMs = 1800, ResetLookMs = 300, ResetMostMs = 12000;   // for the DAC to begin with a reset, and to be done
        static readonly string[] volumes = { "vol", "optVol", "volHp", "volLo", "volBoth" };
        static readonly string[] outputs = { "mask", "fixed", "link", "target", "word" };
        static readonly string[] sceneSettings = { "input", "optMode", "gain", "filter", "mask", "fixed", "link", "target", "bal", "optBal", "out" };   // volumes aside

        readonly DacConnection connection;
        readonly DacState said = new DacState();
        readonly Later settle, fadeStep, clipEnd, resetStep;
        double? fadeTo;
        double fadeFrom;
        int fadeStart;
        readonly HashSet<string> own = new HashSet<string>();   // settings this app is changing
        bool sceneComing, sceneSaid;
        string sceneMark;              // the settings right after a recall; null until they are in

        /// The settings now. Empty while there is no DAC.
        public DacState State { get; } = new DacState();
        public DacModel Model { get; private set; }
        public bool Connected { get; private set; }

        /// Why there is no connection, if it isn't simply that no DAC is plugged in.
        public string Problem { get; private set; }

        /// The scene in use: the one last recalled or saved, until one of its settings other than a volume changes. 0: none.
        public int Scene { get; private set; }

        /// The most line out and headphones may be set to. The DAC has no such limit itself, so when its knob or remote
        /// goes past it, it is set back right away.
        public double? Ceiling { get; set; }

        /// Something changed. True if it was the DAC (its knob, remote or menu) and not this app.
        public event Action<bool> Changed;

        /// The sound is clipping, or was within the last second. Null if the DAC doesn't tell. Only known while the window is open.
        public bool? Clipping => State["meters"] == 1 ? clipping : (bool?)null;
        public event Action ClippingChanged;
        bool clipping;

        public DacControl(DacConnection.Opener open, SynchronizationContext main)
        {
            connection = new DacConnection(open, main);
            connection.Connected += OnConnected;
            connection.Disconnected += OnDisconnected;
            connection.Received += OnReceived;
            connection.Clipped += () => ShowClipping(true);
            settle = new Later(Settle);
            fadeStep = new Later(FadeStep);
            clipEnd = new Later(() => ShowClipping(false));
            resetStep = new Later(ResetStep);
        }

        public void Start() => connection.Start();
        public void Look() => connection.Look();
        public bool WindowOpen
        {
            set
            {
                connection.WindowOpen = value;
                if (!value && Connected) connection.Send("watch", Model.Unwatch());
            }
        }

        void ShowClipping(bool on)
        {
            if (on) clipEnd.Start(ClipShownMs);
            if (clipping == on) return;
            clipping = on;
            ClippingChanged?.Invoke();
        }

        public bool Paused
        {
            get => connection.Paused;
            set => connection.Paused = value;
        }

        /// The DAC has told its settings.
        public bool Known => Connected && State.Has("vol") && State.Has("power");

        void OnConnected(DacModel model)
        {
            Model = model;
            Connected = true;
            Problem = null;
            said.Clear();
            State.Clear();
            own.Clear();
            sceneComing = false;
            Scene = 0;
            Changed?.Invoke(true);
        }

        void OnDisconnected(string reason)
        {
            StopFade();
            resetStep.Stop();
            Connected = false;
            Problem = reason;
            Changed?.Invoke(true);
        }

        void OnReceived(List<Frame> frames)
        {
            if (!Connected) return;
            bool any = false;
            int recalled = 0;
            foreach (var f in frames)
            {
                if (Model.Read(f, said)) any = true;
                if (said["scene"] != 0) { recalled = (int)said["scene"]; said["scene"] = 0; }   // it says so each time
            }
            if (!any) return;
            if (recalled != 0) ShowScene(recalled, SceneQuietMs);
            else if (sceneComing && sceneSaid) settle.Start(SceneQuietMs);
            if (Ceiling != null && said["vol"] > Ceiling && Known)
            {
                State["vol"] = Ceiling.Value;
                Send("vol");
            }
            if (!sceneComing) Accept();
        }

        void Settle()
        {
            own.Clear();
            sceneComing = false;
            if (Connected) Accept();
        }

        /// Takes over what the DAC says.
        void Accept()
        {
            if (!own.Contains("mask") && said.Has("mask") && said["mask"] != State["mask"])
            {
                StopFade();   // it was for the volume of the other output
                own.ExceptWith(volumes);
            }
            bool any = false;
            foreach (var s in said.All.ToList()) if (!own.Contains(s.Key)) any |= State.Set(s.Key, s.Value);
            CheckScene();
            if (any) Changed?.Invoke(true);
        }

        // -------------------------------------------------------------- changing --
        /// Changes a setting. Does nothing if it already has that value.
        public void Set(string key, double value)
        {
            if (!Known) return;
            if (key == "vol" || key == "mask" || key == "fixed" || key == "power") StopFade();
            double move = value - State[key];
            if (!State.Set(key, value)) return;
            if (key == "vol" && State["link"] == 1) State["optVol"] = Step(State["optVol"] + move);   // the DAC does the same
            if (Model.Kind == "dx1") KeepSense();
            Send(key);
            CheckScene();
            Changed?.Invoke(false);
        }

        void Send(string key)
        {
            own.Add(key);
            if (volumes.Contains(key) || outputs.Contains(key)) own.UnionWith(volumes);
            if (outputs.Contains(key)) own.UnionWith(outputs);
            if (!sceneComing) settle.Start(SettleMs);
            connection.Send(key, Model.Write(key, State));
        }

        /// Fixed 0 dB is for line out and optical, and leaves nothing to link. Linking takes both kinds of output.
        void KeepSense()
        {
            int mask = (int)State["mask"];
            if (State["fixed"] == 1) mask = (mask & 5) == 0 ? 5 : mask & 5;
            bool both = (mask & 3) != 0 && (mask & 4) != 0;
            State["mask"] = mask;
            if (!both || State["fixed"] == 1) State["link"] = 0;
        }

        /// The volume that is set or being faded to.
        public double Volume => fadeTo ?? State["vol"];

        /// Goes up gradually, so that a rule doesn't startle anyone. Going down is done at once.
        public void FadeVolume(double to)
        {
            if (!Known) return;
            StopFade();
            if (to <= State["vol"] || State["mute"] == 1 || State["power"] == 0) { Set("vol", to); return; }
            fadeTo = to;
            fadeFrom = State["vol"];
            fadeStart = Environment.TickCount;
            fadeStep.Start(FadeStepMs);
        }

        void FadeStep()
        {
            if (fadeTo == null || !Known) { StopFade(); return; }
            double to = fadeTo.Value, part = (Environment.TickCount - fadeStart) / (double)FadeMs;
            if (part >= 1) { Set("vol", to); return; }
            if (State.Set("vol", Step(fadeFrom + (to - fadeFrom) * part))) { Send("vol"); Changed?.Invoke(false); }
            fadeStep.Start(FadeStepMs);
        }

        void StopFade()
        {
            fadeTo = null;
            fadeStep.Stop();
        }

        /// The nearest volume the DAC has: whole dB up to -10, half dB above.
        public static double Step(double db)
        {
            db = db <= -10 ? Math.Round(db) : Math.Round(db * 2) / 2;
            return Math.Max(-99, Math.Min(0, db));
        }

        /// The nearest value a setting that isn't a list has.
        public static double Nearest(string type, double value)
        {
            switch (type)
            {
                case "micVol": return Math.Max(0, Math.Min(100, Math.Round(value)));
                case "bal":
                case "optBal": return Math.Max(-9.5, Math.Min(9.5, Math.Round(value * 2) / 2));
                default: return Step(value);
            }
        }

        // ---------------------------------------------------------------- scenes --
        public void RecallScene(int scene)
        {
            if (!Known || scene < 1 || scene > Model.Scenes) return;
            StopFade();
            connection.Send("scene", Model.RecallScene(scene));
            ShowScene(scene, SceneMs);
        }

        void ShowScene(int scene, int wait)
        {
            Scene = scene;
            sceneMark = null;
            sceneComing = true;   // its settings count together, so that no rule sees half of them
            sceneSaid = wait == SceneQuietMs;
            settle.Start(wait);
            Changed?.Invoke(false);
        }

        void CheckScene()
        {
            if (Scene == 0) return;
            string mark = string.Join(",", sceneSettings.Select(k => State[k]));
            if (sceneMark == null) sceneMark = sceneComing ? null : mark;
            else if (mark != sceneMark) Scene = 0;
        }

        /// Stores the settings as they are now. The sound isn't touched.
        public void SaveScene(int scene)
        {
            if (!Known || scene < 1 || scene > Model.Scenes) return;
            connection.Send("scene.save", Model.SaveScene(scene));   // after every change that is still to be sent
            Scene = scene;
            sceneMark = null;
            CheckScene();
            Changed?.Invoke(false);
        }

        // --------------------------------------------------------- factory reset --
        bool eqResetting;
        int resetSince;

        /// Puts the DAC's settings back to how it came. ownEq: the EQs stored in it too.
        public void FactoryReset(bool ownEq)
        {
            if (!Known) return;
            StopFade();
            eqResetting = ownEq && Model.ResetFirst != null;
            SendReset(eqResetting ? Model.ResetFirst : Model.FactoryReset(ownEq));
        }

        void SendReset(byte[] message)
        {
            connection.Send("reset", new[] { message });
            resetSince = Environment.TickCount;
            resetStep.Start(ResetStartMs);
        }

        /// Waits until the DAC is done. Then come the other settings, if these were its EQs; at the end it is asked for everything again.
        void ResetStep()
        {
            if (said["busy"] == 1 && Environment.TickCount - resetSince < ResetMostMs) resetStep.Start(ResetLookMs);
            else if (eqResetting)
            {
                eqResetting = false;
                SendReset(Model.FactoryReset(true));
            }
            else connection.Send("reset", Model.Hello());
        }

        public void Dispose()
        {
            settle.Dispose();
            fadeStep.Dispose();
            clipEnd.Dispose();
            resetStep.Dispose();
            connection.Dispose();
        }
    }
}
