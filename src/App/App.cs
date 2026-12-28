using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// Makes the parts of the app, connects them, and says in which order they follow the DAC. What they do is up to them.
    sealed class App : IDisposable
    {
        public static string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DAC EQ Switcher 3");
        public static string ExePath => Assembly.GetEntryAssembly().Location;
        int batching;
        bool evaluating, disposed;
        double lastSignalRate;

        public IUserEnvironment User { get; }
        public Settings Settings { get; }
        public DacControl Dac { get; }
        public AudioSession Audio { get; }
        public EqualizerApo Apo { get; }
        public EqStore Eqs { get; }
        public EqPlayback Playback { get; }
        public EapoProfiles Profiles { get; }
        public LocalProfiles Local { get; }
        public SettingControl Actions { get; }
        public RuleSession Rules { get; }
        public HotkeyRunner Hotkeys { get; }
        public HotkeyList HotkeyList { get; }
        public QuickMenu Menu { get; }
        public SnapshotLibrary Snapshots { get; }
        public ApoMonitor Monitor { get; }
        public UpdateSession Updates { get; }
        public Notifications Notifications { get; }
        public SettingsTransfer Transfer { get; }

        /// Something that is shown may be different.
        public event Action Changed;

        public App(DacConnection.Opener open, EqualizerApo apo, Surroundings around, AudioDevices audio, IKeyboard keyboard, Func<string, Task<string>> web = null,
            IUserEnvironment user = null)
        {
            User = user ?? new WindowsUser();
            Apo = apo;
            Directory.CreateDirectory(DataFolder);
            string file = Path.Combine(DataFolder, "settings.json");
            bool first = !File.Exists(file);
            Settings = Settings.Load(file);
            Eqs = new EqStore(Path.Combine(DataFolder, "EQ profiles"));
            if (first)
            {
                User.Migrate(Settings, Eqs);
                Settings.Save();
            }

            Dac = new DacControl(open, SynchronizationContext.Current) { LastScene = Settings.LastScene };
            Audio = new AudioSession(Dac, audio, Settings);
            Playback = new EqPlayback(Dac, Eqs, apo, Settings);
            Profiles = new EapoProfiles(Eqs, Playback, Audio, apo);
            Local = new LocalProfiles(Dac, Settings, DataFolder);
            Actions = new SettingControl(Dac, Audio, Playback, around, Settings, Batch);
            Rules = new RuleSession(Dac, Audio, Actions, around, Settings);
            Hotkeys = new HotkeyRunner(Actions, keyboard);
            HotkeyList = new HotkeyList(Hotkeys, Settings);
            Menu = new QuickMenu(Actions, Settings);
            Snapshots = new SnapshotLibrary(Dac, Audio, Playback, Actions, Hotkeys, Rules, Settings, Batch);
            Monitor = new ApoMonitor(apo, Audio, Playback, Settings);
            Updates = new UpdateSession(Audio, Settings, web);
            Notifications = new Notifications(Settings, Menu, Actions, Playback);
            Transfer = new SettingsTransfer(Settings, User, Eqs, apo, Playback, Local, Actions, HotkeyList, Rules, Updates);

            around.Playing = () => audio.Plays(Audio.Model);
            Settings.Changed += Publish;
            Dac.Changed += DeviceChanged;
            Dac.SceneRecalled += SceneRecalled;
            Audio.RateChanged += Playback.Redraw;
            Audio.Changed += ChangedByHand;
            Actions.Manual += ChangedByHand;
            Actions.Recall += Snapshots.Recall;
            Actions.ModeChanged += () => { RunRules(); Monitor.Check(); };
            Rules.Requested += RunRules;
            Rules.Transition += Notifications.RulesChanged;
            Hotkeys.Used += Notifications.HotkeyUsed;
            Local.Changed += Publish;
            Monitor.Changed += Publish;
            Monitor.Problem += Notifications.ApoProblem;
            Updates.Changed += Publish;
            Updates.Available += Notifications.UpdateAvailable;

            Profiles.Changed += Publish;
            Profiles.Removed += () => { Rules.Watch(); RunRules(); };
            Profiles.Renamed += Rules.RenameEq;
            Profiles.Renamed += HotkeyList.RenameEq;
            Profiles.Renamed += Menu.RenameEq;
            Profiles.Renamed += Snapshots.RenameEq;
            Snapshots.Renamed += SnapshotRenamed;
        }

        public void Start()
        {
            Dac.Start();
            Hotkeys.Use(Settings.Hotkeys);
            DevicesChanged();
            Updates.Start();
        }

        // ------------------------------------------------------ what follows what --
        void Publish() { if (!disposed && batching == 0) Changed?.Invoke(); }

        /// Several changes at once: the rules only see the end of it.
        void Batch(Action apply)
        {
            batching++;
            try { apply(); }
            finally { batching--; }
            if (batching == 0) DeviceChanged(false);
        }

        void SceneRecalled() => Rules.Recall(false);

        void SnapshotRenamed(string from, string to)
        {
            if (to == null)
            {
                HotkeyList.RemoveSnapshot(from);
                Menu.RemoveSnapshot(from);
                return;
            }
            HotkeyList.RenameSnapshot(from, to);
            Menu.RenameSnapshot(from, to);
        }

        void DeviceChanged(bool hardware)
        {
            if (disposed) return;
            if (Dac.Known)
            {
                uint raw = (uint)Dac.State["firmware"];
                Settings.StoreDac(Audio.Model, raw == 0 ? Settings.Firmware : string.Join(".", new[] { 8, 0, 24, 16 }.Select(shift => (raw >> shift & 255).ToString("x2"))), Dac.LastScene);
            }
            Actions.Observe(hardware);
            if (batching != 0) return;
            Playback.Follow();
            Audio.Follow();
            Evaluate(true);
            // Input rules must finish before a potentially slow Windows format query.
            if (hardware && Dac.Known && lastSignalRate != Dac.State["rate"])
            {
                lastSignalRate = Dac.State["rate"];
                if (Audio.ReadFormat()) Publish();
            }
        }

        void ChangedByHand(string key)
        {
            if (Rules.Watches(key)) RunRules(); else Publish();
        }

        void Evaluate(bool device)
        {
            if (disposed || batching != 0 || evaluating) return;
            evaluating = true;
            try { if (Rules.Evaluate(device)) Playback.Apply(); }
            finally { evaluating = false; }
            Publish();
        }

        public void RunRules() => Evaluate(false);
        public void DevicesChanged() { Dac.Look(); Monitor.Schedule(); }

        /// Looks at what Windows does not tell by itself.
        public void Refresh()
        {
            bool changed = Audio.ReadMic() | Audio.ReadFormat();
            Monitor.Check();
            if (changed) Publish();
        }

        public bool Paused
        {
            get => Dac.Paused;
            set { Hotkeys.Paused = value; Dac.Paused = value; Publish(); }
        }

        // ---------------------------------------------------------------- window --
        public Window CreateWindow() => new Window(Settings, Dac, Refresh, Connect);

        /// Joins a page to the app, until the bridge is disposed.
        public UiBridge Connect(IUiHost host)
        {
            var parts = new UiPart[]
            {
                new DacUi(Dac, Audio, Actions, Snapshots, Updates, Settings, () => Paused = false),
                new EqUi(Dac, Playback, Profiles, Local, Eqs, Actions, host),
                new AutomationUi(Rules, Hotkeys, HotkeyList, Menu, Notifications, Settings, host),
                new AppUi(User, Transfer, Updates, Monitor, Apo, Actions, Notifications, Settings, host),
            };
            var bridge = new UiBridge(parts, host, Dac, Audio, Playback, Local, Hotkeys);
            Changed += bridge.Update;
            bridge.Closed += () => Changed -= bridge.Update;
            return bridge;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Dac.Changed -= DeviceChanged;
            Dac.SceneRecalled -= SceneRecalled;
            Hotkeys.Dispose();
            Rules.Dispose();
            Monitor.Dispose();
            Updates.Dispose();
            Local.Dispose();
            Audio.Dispose();
            Dac.Dispose();
        }
    }
}
