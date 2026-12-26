using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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
        const int SceneMs = 700;       // for the DAC to report a scene it was told to recall
        const int SceneQuietMs = 150;  // once it has started to, the scene is in when nothing came for this long
        static readonly string[] volumes = { "vol", "optVol", "volHp", "volLo", "volBoth" };
        static readonly string[] outputs = { "mask", "fixed", "link", "target", "word" };

        readonly DacConnection connection;
        readonly DacState said = new DacState();
        readonly Later settle, fadeStep;
        double? fadeTo;
        double fadeFrom;
        int fadeStart;
        readonly HashSet<string> own = new HashSet<string>();   // settings this app is changing
        bool sceneComing, sceneSaid, sceneBusy, unmuteNext;
        string sceneMark;              // the settings right after a recall; null until they are in

        /// The settings now. Empty while there is no DAC.
        public DacState State { get; } = new DacState();
        public DacModel Model { get; private set; }
        public bool Connected { get; private set; }

        /// Why there is no connection, if it isn't simply that no DAC is plugged in.
        public string Problem { get; private set; }

        /// The scene in use: the one last recalled, until one of its settings other than a volume changes. 0: none.
        public int Scene { get; private set; }

        /// The most line out and headphones may be set to. The DAC has no such limit itself, so when its knob or remote
        /// goes past it, it is set back right away.
        public double? Ceiling { get; set; }

        /// Something changed. True if it was the DAC (its knob, remote or menu) and not this app.
        public event Action<bool> Changed;

        public DacControl(DacConnection.Opener open, SynchronizationContext main)
        {
            connection = new DacConnection(open, main);
            connection.Connected += OnConnected;
            connection.Disconnected += OnDisconnected;
            connection.Received += OnReceived;
            settle = new Later(Settle);
            fadeStep = new Later(FadeStep);
        }

        public void Start() => connection.Start();
        public void Look() => connection.Look();
        public bool WindowOpen { set => connection.WindowOpen = value; }

        public bool Paused
        {
            get => connection.Paused;
            set => connection.Paused = value;
        }

        /// The DAC has told its settings.
        public bool Known => Connected && State.Has("vol") && State.Has("power");

        /// A scene is being read or stored: settings can't be changed for a moment.
        public bool Busy => sceneBusy;
        bool Ready => Known && !sceneBusy;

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
            if (!any || sceneBusy) return;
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
            if (Connected && !sceneBusy) Accept();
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
            if (unmuteNext && Ready) { unmuteNext = false; Set("mute", 0); }
            CheckScene();
            if (any) Changed?.Invoke(true);
        }

        // -------------------------------------------------------------- changing --
        /// Changes a setting. Does nothing if it already has that value.
        public void Set(string key, double value)
        {
            if (!Ready) return;
            if (key == "vol" || key == "mask" || key == "fixed" || key == "power") StopFade();
            double move = value - State[key];
            if (!State.Set(key, value)) return;
            if (key == "vol" && State["link"] == 1) State["optVol"] = Step(State["optVol"] + move);   // the DAC does the same
            if (Model.Kind == "dx1") KeepSense(key);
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
        void KeepSense(string key)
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
            if (!Ready) return;
            StopFade();
            if (to <= State["vol"] || State["mute"] == 1 || State["power"] == 0) { Set("vol", to); return; }
            fadeTo = to;
            fadeFrom = State["vol"];
            fadeStart = Environment.TickCount;
            fadeStep.Start(FadeStepMs);
        }

        void FadeStep()
        {
            if (fadeTo == null || !Ready) { StopFade(); return; }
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

        // ---------------------------------------------------------------- scenes --
        public void RecallScene(int scene)
        {
            if (!Ready || scene < 1 || scene > Model.Scenes) return;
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
            string mark = string.Join(",", new[] { "input", "optMode", "gain", "filter", "mask", "fixed", "link", "target", "out" }.Select(k => State[k]));
            if (sceneMark == null) sceneMark = sceneComing ? null : mark;
            else if (mark != sceneMark) Scene = 0;
        }

        /// Finds out what a scene holds. The DAC can't tell, so the scene is recalled for a moment with the sound muted.
        public Task<DacState> ReadScene(int scene) => WithScene(async () =>
        {
            connection.Send("scene", Model.RecallScene(scene));
            await Task.Delay(SceneMs);
            return said.Copy(said.All.Select(s => s.Key).ToList());
        });

        /// Stores a scene. The DAC can only store the settings it has, so they are set for a moment with the sound muted.
        public Task<DacState> SaveScene(int scene, DacState content) => WithScene(async () =>
        {
            Model.Compose(content);
            connection.Send("scene", Model.WriteScene(content).Concat(Model.SaveScene(scene)));
            await Task.Delay(SceneMs);
            return content;
        });

        async Task<DacState> WithScene(Func<Task<DacState>> work)
        {
            if (!Ready) return null;
            StopFade();
            var before = State.Copy(Model.SceneKeys);
            bool muted = State["mute"] == 1;
            State["mute"] = 1;
            connection.Send("mute", Model.Write("mute", State));
            sceneBusy = unmuteNext = true;   // unmuteNext: if the DAC goes away now, it is unmuted when it's back
            try
            {
                var result = await work();
                if (!Connected) return null;
                connection.Send("scene", Model.WriteScene(before));
                await Task.Delay(SceneMs);
                return Connected ? result : null;
            }
            finally
            {
                sceneBusy = false;
                if (Connected)
                {
                    unmuteNext = false;
                    State["mute"] = muted ? 1 : 0;
                    Send("mute");
                }
                if (muted) unmuteNext = false;
            }
        }

        public void Dispose()
        {
            settle.Dispose();
            fadeStep.Dispose();
            connection.Dispose();
        }
    }
}
