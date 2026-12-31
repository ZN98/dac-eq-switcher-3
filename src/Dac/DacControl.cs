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
        const int ResetStartMs = 1800, ResetLookMs = 300, ResetMostMs = 12000;   // for the DAC to begin with a reset, and to be done
        static readonly string[] volumes = { "vol", "optVol", "volHp", "volLo", "volBoth" };
        static readonly string[] outputs = { "mask", "fixed", "link", "target", "peqRoute", "word" };
        static readonly string[] sceneSettings = { "input", "optMode", "gain", "filter", "mask", "fixed", "link", "target", "peqRoute", "bal", "optBal", "out" };   // volumes aside

        readonly DacConnection connection;
        readonly DacState said = new DacState();
        const int AnswerAllMs = 3000;  // after connecting, for the DAC to tell its settings
        readonly Later settle, fadeStep, resetStep, answerCheck;
        readonly HashSet<(string Key, double Value)> previousVolumes = new HashSet<(string, double)>();
        bool linkAfterFade, linkedByRule;
        int recalls;
        public bool SceneComing => sceneComing;
        public event Action SceneRecalled;
        public static bool SceneHas(string key) => sceneSettings.Contains(key) || volumes.Contains(key);
        public LocalPeqDevice Peq { get; }
        int sentAt;
        double? fadeTo;
        double fadeFrom, fadeFromOptical;
        int fadeStart;
        readonly HashSet<string> own = new HashSet<string>();   // settings this app is changing
        bool sceneComing, sceneSaid;
        string sceneMark;              // the settings right after a recall; null until they are in
        int connectedAt;

        /// The settings now. Empty while there is no DAC.
        public DacState State { get; } = new DacState();
        public DacModel Model { get; private set; }
        public bool Connected { get; private set; }

        /// Why it isn't connected.
        public DacProblem Problem { get; private set; }

        /// The scene in use: the one last recalled or saved, until one of its settings other than a volume changes. 0: none.
        public int Scene { get; private set; }

        /// The scene last in use and its settings, to know it again after a restart: the DAC doesn't tell which one it is in.
        public string LastScene { get; set; }

        /// Something changed. True if it was the DAC (its knob, remote or menu) and not this app.
        public event Action<bool> Changed;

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
            answerCheck = new Later(CheckAnswers);
            Peq = new LocalPeqDevice(connection, State, said, () => { own.Add("peq"); settle.Start(SettleMs); });
        }

        /// Everything that was changed has been sent.
        public bool Idle => connection.Idle;
        public void Start() => connection.Start();
        public void Look() => connection.Look();
        public bool WindowOpen
        {
            set
            {
                connection.WindowOpen = value;
                if (value && Connected) Peq.Request();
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
            if (Problem != DacProblem.NotAnswering) Problem = DacProblem.None;   // until it does
            said.Clear();
            State.Clear();
            own.Clear();
            sceneComing = false;
            asked = 0;
            linkAfterFade = false;
            previousVolumes.Clear();
            Peq.Connect(model as Dx1);
            Scene = 0;
            sceneMark = null;
            connectedAt = Environment.TickCount;
            askedAgain = 0;
            answerCheck.Start(AnswerAllMs);
            Changed?.Invoke(true);
        }

        void OnDisconnected(DacProblem problem)
        {
            Problem = problem;
            StopFade();
            resetStep.Stop();
            answerCheck.Stop();
            Peq.Connect(null);
            Connected = false;
            Changed?.Invoke(true);
        }

        /// Whether it has told everything by now. What is missing is asked for again, a few times.
        void CheckAnswers()
        {
            if (!(Model is Dx1 dx1) || !said.Has("power")) return;
            if (said.Has("vol"))
            {
                var missing = Model.SnapshotKeys.Where(k => !said.Has(k)).ToList();
                if (missing.Count == 0 || ++askedAgain > MostAskedAgain) return;
                Log.Write("DAC: nothing about " + string.Join(", ", missing));
                AskEverything();
                return;
            }
            if (!dx1.OtherFormat && ++askedAgain <= MostAskedAgain)
            {
                AskEverything();
                connection.Send("firmware", new[] { Dx1.AskFirmware });
                return;
            }
            // Before firmware 16.01 there were other commands for the outputs and volumes. It answers, but never says anything about these.
            Problem = dx1.OtherFormat ? DacProblem.NewFirmware : DacProblem.OldFirmware;
            Log.Write("DAC: the firmware is not supported: " + ((uint)said["firmware"]).ToString("X8"));
            Changed?.Invoke(true);
        }

        const int MostAskedAgain = 2;
        int askedAgain;

        /// Greets the DAC again and asks for all its settings, as when it is connected. After the PC slept it may not tell changes any more.
        public void AskEverything()
        {
            if (!Connected) return;
            connection.Send("hello", Model.Hello());
            answerCheck.Start(AnswerAllMs);
        }

        void OnReceived(List<Frame> frames)
        {
            if (Problem == DacProblem.NotAnswering || Problem == DacProblem.OldFirmware && said.Has("vol")) Problem = DacProblem.None;
            if (!Connected) return;
            answered = true;
            bool any = false;
            int recalled = 0;
            foreach (var f in frames)
            {
                if (f.Cmd == PeqBank.ReadCommand) { any |= Peq.Receive(f); continue; }
                if (Model.Read(f, said)) any = true;
                if (said["scene"] != 0) { recalled = (int)said["scene"]; said["scene"] = 0; }   // it says so each time
            }
            if (!any) return;
            if (recalled != 0) ShowScene(recalled, SceneQuietMs);
            else if (sceneComing && sceneSaid) settle.Start(SceneQuietMs);
            if (!sceneComing) Accept();
        }

        const int AnswerMs = 50, MostAnswers = 20;
        int asked;             // how often it was looked whether the DAC has answered; 0: it wasn't asked
        bool answered;

        /// What a DAC that doesn't repeat changes said last is from before them. True until it has been asked again and has answered.
        bool Outdated()
        {
            if (!Connected || Model.TellsChanges) return false;
            if (asked == 0)
            {
                answered = false;
                connection.Send("poll", Model.Poll());
            }
            if (!answered && asked++ < MostAnswers) return true;
            asked = 0;
            return false;
        }

        void Settle()
        {
            if (Outdated()) { settle.Start(AnswerMs); return; }
            if (!sceneComing && Connected && Behind) { settle.Start(BehindMs); return; }
            if (linkAfterFade && Connected && fadeTo == null)
            {
                bool changing = State["link"] != 1;
                Set("link", 1, linkedByRule);
                if (changing) return; // wait for the link acknowledgement before accepting device values
            }
            own.Clear();
            previousVolumes.Clear();
            bool recalled = sceneComing;
            sceneComing = false;
            if (!Connected) return;
            if (recalled) SceneRecalled?.Invoke();
            Accept(recalled);
        }

        /// The DAC hasn't come to the volume that was set last yet.
        bool Behind => Environment.TickCount - sentAt < MostBehindMs
            && (IsDelayed("vol") || IsDelayed("optVol"));

        bool IsDelayed(string key) => own.Contains(key) && said[key] != State[key] && previousVolumes.Contains((key, said[key]));

        void RememberVolumes()
        {
            previousVolumes.Add(("vol", State["vol"]));
            previousVolumes.Add(("optVol", State["optVol"]));
        }

        /// Takes over what the DAC says.
        void Accept(bool force = false)
        {
            if (!own.Contains("mask") && said.Has("mask") && said["mask"] != State["mask"])
            {
                StopFade();   // it was for the volume of the other output
                own.ExceptWith(volumes);
            }
            bool any = false;
            foreach (var s in said.All.ToList()) if (!own.Contains(s.Key)) any |= State.Set(s.Key, s.Value);
            CheckScene();
            if (any || force) Changed?.Invoke(true);
        }

        // -------------------------------------------------------------- changing --
        /// Changes a setting. Does nothing if it already has that value. byRule: it stays the same scene; otherwise a rule that
        /// waits for a scene would end itself by changing one of its settings.
        public void Set(string key, double value, bool byRule = false)
        {
            if (!Known) return;
            if (key == "link")
            {
                linkAfterFade = value == 1 && fadeTo.HasValue;
                if (linkAfterFade) { linkedByRule = byRule; return; }
            }
            if (key == "mask" && fadeTo.HasValue && State["mask"] != value) Set("vol", fadeTo.Value, byRule);
            if (key == "vol" || key == "mask" || key == "fixed" || key == "power") StopFade();
            if (State.Has(key) && State[key] == value) return;
            if (key == "vol" || key == "optVol") RememberVolumes();
            double move = value - State[key];
            if (!State.Set(key, value)) return;
            if (key == "vol") MoveOptical(State["optVol"], move);
            if (Model.Kind == "dx1") KeepSense(outputs.Contains(key));
            if (key == "peq" && value > 0) Peq.Selected((int)value - 1);
            Send(key);
            if (byRule && sceneMark != null) sceneMark = Mark;
            CheckScene();
            Changed?.Invoke(false);
        }

        void Send(string key)
        {
            own.Add(key);
            sentAt = Environment.TickCount;
            if (volumes.Contains(key) || outputs.Contains(key)) own.UnionWith(volumes);
            if (outputs.Contains(key)) own.UnionWith(outputs);
            if (!sceneComing) settle.Start(SettleMs);
            connection.Send(key, Model.Write(key, State));
        }

        /// Fixed 0 dB is for line out and optical, and leaves nothing to link. Linking takes both kinds of output. The volume to
        /// control is of an output that is on. sent: these settings go to the DAC now.
        void KeepSense(bool sent)
        {
            int mask = (int)State["mask"];
            if (State["fixed"] == 1) mask = (mask & 5) == 0 ? 5 : mask & 5;
            bool both = (mask & 3) != 0 && (mask & 4) != 0;
            State["mask"] = mask;
            if (!both || State["fixed"] == 1) State["link"] = 0;
            if (sent && !both && State["fixed"] == 0 && State.Has("target")) State["target"] = (mask & 4) != 0 ? 1 : 0;
        }

        /// The volume that is set or being faded to.
        public double Volume => fadeTo ?? State["vol"];

        /// The same for optical, which moves along while it is linked.
        public double OpticalVolume => fadeTo.HasValue && State["link"] == 1 ? Step(fadeFromOptical + fadeTo.Value - fadeFrom) : State["optVol"];

        /// Linked volumes keep their distance. The DAC does the same.
        void MoveOptical(double from, double by) { if (State["link"] == 1) State["optVol"] = Step(from + by); }

        /// Goes up gradually, so that a rule doesn't startle anyone. Going down is done at once.
        public void FadeVolume(double to)
        {
            if (!Known) return;
            StopFade();
            if (to <= State["vol"] || State["mute"] == 1 || State["power"] == 0) { Set("vol", to); return; }
            fadeTo = to;
            fadeFrom = State["vol"];
            fadeFromOptical = State["optVol"];
            fadeStart = Environment.TickCount;
            fadeStep.Start(FadeStepMs);
        }

        void FadeStep()
        {
            if (fadeTo == null || !Known) { StopFade(); return; }
            double to = fadeTo.Value, part = (Environment.TickCount - fadeStart) / (double)FadeMs;
            bool last = part >= 1;
            double value = last ? to : Step(fadeFrom + (to - fadeFrom) * part);
            if (State["vol"] != value)
            {
                RememberVolumes();
                MoveOptical(fadeFromOptical, value - fadeFrom);
                State["vol"] = value;
                Send("vol");
                if (last) StopFade(); else fadeStep.Start(FadeStepMs);
                Changed?.Invoke(false);
            }
            else if (last) StopFade();
            else fadeStep.Start(FadeStepMs);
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
        public void SetAll(IDictionary<string, double> values)
        {
            if (!Known) return;
            StopFade();
            linkAfterFade = false;
            var keys = values.Keys.Where(k => State.Has(k) && values[k] != State[k]).ToList();
            if (keys.Count == 0) return;
            RememberVolumes();
            double before = State["vol"];
            foreach (var key in keys) State[key] = values[key];
            if (Model is Dx1) KeepSense(keys.Any(outputs.Contains));
            if (keys.Contains("peq") && State["peq"] > 0) Peq.Selected((int)State["peq"] - 1);
            own.UnionWith(keys);
            if (keys.Any(k => volumes.Contains(k) || outputs.Contains(k)))
            {
                own.UnionWith(volumes);
                own.UnionWith(outputs);
            }
            sentAt = Environment.TickCount;
            sceneComing = false;
            connection.Send("snapshot " + ++recalls, Model.WriteAll(keys, State, State["vol"] < before));
            settle.Start(1200);
            CheckScene();
            Changed?.Invoke(false);
        }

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
            answerCheck.Dispose();
            resetStep.Dispose();
            Peq.Dispose();
            connection.Dispose();
        }
    }
}
