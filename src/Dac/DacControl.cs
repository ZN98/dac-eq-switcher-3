using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher
{
    /// The DAC as the rest of the app sees it: its settings, and changing them.
    ///
    /// A change shows at once. The DAC repeats every change it accepts a moment later, so while a setting is being changed
    /// what it says about that one is only noted; when the changes stop, whatever the DAC says is what counts. After many
    /// changes of a volume in a row, as when it is dragged, that can take a while: what comes until then is old.
    sealed class DacControl : IDisposable
    {
        const int SettleMs = 500, BehindMs = 100, MostBehindMs = 4000;
        const int FadeMs = 800, FadeStepMs = 40;
        const int SceneBackMs = 5000;  // after connecting, for the DAC to say that its settings are still those of the last scene
        const int SceneMs = 700;       // for the DAC to report a scene it was told to recall
        const int SceneQuietMs = 150;  // once it has started to, the scene is in when nothing came for this long
        const int SnapshotMs = 1200;   // for the DAC to take over a snapshot
        const int PeqCheckMs = 1500;   // after the last change of a Local PEQ, before the DAC is asked what it has
        const int ResetStartMs = 1800, ResetLookMs = 300, ResetMostMs = 12000;   // for the DAC to begin with a reset, and to be done
        static readonly string[] volumes = { "vol", "optVol", "volHp", "volLo", "volBoth" };
        static readonly string[] outputs = { "mask", "fixed", "link", "target", "peqRoute", "word" };
        static readonly string[] sceneSettings = { "input", "optMode", "gain", "filter", "mask", "fixed", "link", "target", "peqRoute", "bal", "optBal", "out" };   // volumes aside

        readonly DacConnection connection;
        readonly DacState said = new DacState();
        readonly Later settle, fadeStep, resetStep, peqCheck;
        int sentAt;
        double? fadeTo;
        double fadeFrom;
        bool linkAfterFade, linkedByRule;
        int fadeStart;
        readonly HashSet<string> own = new HashSet<string>();   // settings this app is changing
        bool sceneComing, sceneSaid;
        string sceneMark;              // the settings right after a recall; null until they are in
        int connectedAt;

        /// The settings now. Empty while there is no DAC.
        public DacState State { get; } = new DacState();
        public DacModel Model { get; private set; }
        public bool Connected { get; private set; }

        /// The scene in use: the one last recalled or saved, until one of its settings other than a volume changes. 0: none.
        public int Scene { get; private set; }

        /// The scene last in use and its settings, to know it again after a restart: the DAC doesn't tell which one it is in.
        public string LastScene { get; set; }

        /// Something changed. True if it was the DAC (its knob, remote or menu) and not this app.
        public event Action<bool> Changed;

        /// A scene was recalled, here or on the DAC, and all of its settings are in.
        public event Action SceneRecalled;

        /// One was, and they aren't in yet.
        public bool SceneComing => sceneComing;
        public static bool SceneHas(string setting) => sceneSettings.Contains(setting) || volumes.Contains(setting);

        /// How loud the sound is, many times a second. Only while the window is open, and if the DAC tells (meters).
        public event Action<Levels> LevelsRead;

        public DacControl(DacConnection.Opener open, SynchronizationContext main)
        {
            connection = new DacConnection(open, main);
            connection.Connected += OnConnected;
            connection.Disconnected += OnDisconnected;
            connection.Received += OnReceived;
            connection.LevelsRead += levels => LevelsRead?.Invoke(levels);
            settle = new Later(Settle);
            fadeStep = new Later(FadeStep);
            resetStep = new Later(ResetStep);
            peqCheck = new Later(CheckPeqs);
        }

        public void Start() => connection.Start();
        public void Look() => connection.Look();
        public bool WindowOpen
        {
            set
            {
                connection.WindowOpen = value;
                if (value && Connected) connection.Send("peqs", Model.ReadPeqs());   // TOPPING's app may have changed them
                if (!value && Connected) connection.Send("watch", Model.Unwatch());
            }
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
            said.Clear();
            State.Clear();
            own.Clear();
            sceneComing = linkAfterFade = false;
            Scene = 0;
            sceneMark = null;
            connectedAt = Environment.TickCount;
            peqsRead = 0;   // the ones of before stay until it has told them again
            Changed?.Invoke(true);
        }

        void OnDisconnected()
        {
            StopFade();
            resetStep.Stop();
            peqCheck.Stop();
            peqsChanged = peqsSent = false;
            Connected = false;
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
            if (said["peqsRead"] != peqsRead) TakePeqs();
            if (recalled != 0) ShowScene(recalled, SceneQuietMs);
            else if (sceneComing && sceneSaid) settle.Start(SceneQuietMs);
            if (!sceneComing) Accept();
        }

        void Settle()
        {
            if (!sceneComing && Connected && Behind) { settle.Start(BehindMs); return; }
            if (linkAfterFade && Connected && fadeTo == null) { Set("link", 1, linkedByRule); return; }
            own.Clear();
            sentVolumes.Clear();
            bool recalled = sceneComing;
            sceneComing = false;
            if (!Connected) return;
            if (recalled) SceneRecalled?.Invoke();
            if (!Accept() && recalled) Changed?.Invoke(true);
        }

        /// The DAC hasn't come to the volume that was set last yet: it is still at one that was set before. One that was never set here is its own.
        bool Behind => Environment.TickCount - sentAt < MostBehindMs && (IsBehind("vol") || IsBehind("optVol"));
        bool IsBehind(string key) => own.Contains(key) && said[key] != State[key] && sentVolumes.Contains(key + said[key]);
        readonly HashSet<string> sentVolumes = new HashSet<string>();

        /// Before a volume is sent.
        void NoteVolumes(double vol, double optVol)
        {
            sentVolumes.Add("vol" + vol);
            sentVolumes.Add("optVol" + optVol);
        }

        /// Takes over what the DAC says.
        bool Accept()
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
            return any;
        }

        // -------------------------------------------------------------- changing --
        /// Changes a setting. Does nothing if it already has that value. byRule: it stays the same scene; otherwise a rule that
        /// waits for a scene would end itself by changing one of its settings.
        public void Set(string key, double value, bool byRule = false)
        {
            if (!Known) return;
            if (key == "link")
            {
                linkAfterFade = value == 1 && fadeTo != null;   // or the other volume would go along with the rest of it
                if (linkAfterFade) { linkedByRule = byRule; return; }
            }
            if (key == "mask" && fadeTo != null && State["mask"] != value) Set("vol", fadeTo.Value, byRule);   // the volume is for the output that played until now
            if (key == "vol" || key == "mask" || key == "fixed" || key == "power") StopFade();
            double vol = State["vol"], optVol = State["optVol"];
            if (!State.Set(key, value)) return;
            if (key == "vol") MoveLinked(value - vol);
            if (key == "vol" || key == "optVol") NoteVolumes(vol, optVol);
            if (Model.Kind == "dx1") KeepSense();
            Send(key);
            if (byRule && sceneMark != null) sceneMark = Mark;
            CheckScene();
            Changed?.Invoke(false);
        }

        /// The DAC does the same.
        void MoveLinked(double by) { if (State["link"] == 1) State["optVol"] = Step(State["optVol"] + by); }

        void Send(string key)
        {
            own.Add(key);
            sentAt = Environment.TickCount;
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
            double vol = State["vol"], optVol = State["optVol"];
            if (State.Set("vol", Step(fadeFrom + (to - fadeFrom) * part)))
            {
                MoveLinked(State["vol"] - vol);
                NoteVolumes(vol, optVol);
                Send("vol");
                Changed?.Invoke(false);
            }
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

        // ------------------------------------------------------------- snapshots --
        int recalls;

        /// Changes many settings at once. What this DAC doesn't have is left out.
        public void SetAll(IDictionary<string, double> wanted)
        {
            if (!Known) return;
            StopFade();
            var before = State["vol"];
            NoteVolumes(before, State["optVol"]);
            var changed = wanted.Where(w => State.Has(w.Key) && State[w.Key] != w.Value).Select(w => w.Key).ToList();
            foreach (var key in changed) State[key] = wanted[key];
            if (changed.Count == 0) return;
            if (Model.Kind == "dx1") KeepSense();
            own.UnionWith(changed);
            if (changed.Any(k => volumes.Contains(k) || outputs.Contains(k)))
            {
                own.UnionWith(volumes);
                own.UnionWith(outputs);
            }
            sentAt = Environment.TickCount;
            sceneComing = false;
            connection.Send("snapshot " + ++recalls, Model.WriteAll(changed, State, State["vol"] < before));   // none replaces another: each only has what is different
            settle.Start(SnapshotMs);
            CheckScene();
            Changed?.Invoke(false);
        }

        // ------------------------------------------------------------- Local PEQ --
        double peqsRead;
        bool peqsChanged;   // since they were last asked for

        /// The three EQs in the DAC, or null as long as they aren't known.
        public PeqProfile[] Peqs { get; private set; }

        /// They are what this DAC told since it was connected.
        public bool PeqsKnown => Known && peqsRead > 0;

        /// Counts up when they changed other than by this app.
        public int PeqVersion { get; private set; }

        /// The DAC told what it has. True if a change that was sent isn't in it.
        public event Action<bool> PeqsTold;
        bool peqsSent;

        void TakePeqs()
        {
            peqsRead = said["peqsRead"];
            if (peqsChanged) return;   // asked before the last change; it is asked again
            bool same = Peqs != null && Peqs.Select(p => p.Mark()).SequenceEqual(Model.Peqs.Select(p => p.Mark()));
            bool refused = peqsSent && !same;
            peqsSent = false;
            if (!same)
            {
                Peqs = Model.Peqs;
                PeqVersion++;
            }
            PeqsTold?.Invoke(refused);
        }

        /// Changes the EQ at a place, from 0. The DAC only takes changes of the one that is selected.
        public void ChangePeq(int at, Action<PeqProfile> change)
        {
            var eq = Peqs[at];
            change(eq);
            var changes = eq.Store();
            if (changes.Count == 0) return;
            int on = (int)State["peq"];
            bool visits = on != at + 1 && !(on == 0 && said["peqAt"] == at);
            if (visits) connection.Send("visit " + ++recalls, new[] { Model.SelectPeq(at), null });
            foreach (var c in changes) connection.Send("peq " + at + " " + c[0].Key, c.Select(s => Model.SetPeq(s.Key, s.Value)));
            if (visits)
            {
                own.Add("peq");
                settle.Start(SettleMs);
                connection.Send("peq", Model.Write("peq", State));   // back to how it was
            }
            CheckLater();
        }

        public void RenamePeq(int at, string name)
        {
            connection.Send("peqName " + at, Model.RenamePeq(at, Peqs[at].Rename(name)));
            CheckLater();
        }

        void CheckLater()
        {
            peqsChanged = peqsSent = true;
            peqCheck.Start(PeqCheckMs);
            Changed?.Invoke(false);
        }

        void CheckPeqs()
        {
            peqsChanged = false;
            if (Connected) connection.Send("peqs", Model.ReadPeqs());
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

        string Mark => string.Join(",", sceneSettings.Select(k => State[k]));

        void CheckScene()
        {
            string mark = Mark;
            if (Scene == 0)
            {
                if (LastScene == null || !Known || Environment.TickCount - connectedAt > SceneBackMs) return;
                int scene = LastScene[0] - '0';
                if (LastScene != scene + ":" + mark || scene > Model.Scenes) return;
                Scene = scene;
                sceneMark = mark;
            }
            else if (sceneMark == null) sceneMark = sceneComing ? null : mark;
            else if (mark != sceneMark) Scene = 0;
            if (Scene == 0) LastScene = null;
            else if (sceneMark != null) LastScene = Scene + ":" + sceneMark;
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
            resetStep.Dispose();
            peqCheck.Dispose();
            connection.Dispose();
        }
    }
}
