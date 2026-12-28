using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// Brings everything together: the DAC, the EQs, Equalizer APO and the rules. Everything here runs on the main thread.
    sealed class App : IRuleTarget, IActionTarget, IDisposable
    {
        public static string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DAC EQ Switcher 3");
        public static string ExePath => Assembly.GetEntryAssembly().Location;

        const int DayMs = 24 * 60 * 60 * 1000, FirstUpdateCheckMs = 60000, LookMs = 1000,
                  MicMs = 3000;   // Windows doesn't tell when its microphone is changed
        static readonly int[] apoCheckMs = { 2000, 8000 };   // after a device change Windows takes a moment to set up a playback device

        readonly RuleEngine engine;
        readonly Surroundings around;
        readonly AudioDevices audio;
        readonly Later look, updateCheck, apoCheck;
        string applied;            // what Equalizer APO was last told: the EQ's name, or null for none
        bool appliedOnce, eqChanged;
        int apoChecks;
        bool repairTried;          // Windows asks for permission, so it's only tried once each time Equalizer APO is gone
        bool fixing;
        Eq solo;                   // what plays instead of the EQ in use while one filter is listened to
        double dacRate;
        int looked;
        Func<string, bool> recalled;   // the user recalled something that has these settings, and the rules don't know yet
        bool wasFixed, linkWaits;      // volumes were linked until a rule chose outputs that can't be
        int knownAt;
        bool restarted;                // rules that were active when the app was closed are still to be gone on with
        bool dacChanging;          // the rules are checked because of the DAC, not the PC
        double? fixedMask;         // to go back to after fixed 0 dB, if it was turned on here
        double fixedLink;

        public Settings Settings { get; private set; }
        public EqStore Eqs { get; }
        public EqualizerApo Apo { get; }
        public DacControl Dac { get; }
        public HotkeyRunner Hotkeys { get; }

        /// Null if there is no microphone. The DAC mutes it and has its volume (in percent), or with older firmware Windows does.
        public bool? MicMuted => !DacHasMic ? windowsMic : Dac.State["micReady"] == 1 ? Dac.State["micMute"] == 1 : (bool?)null;
        public int? MicVolume => !DacHasMic ? windowsMicVolume : Dac.State["micReady"] == 1 ? (int)Dac.State["micVol"] : (int?)null;
        bool DacHasMic => Dac.State.Has("micMute");
        bool? windowsMic;
        int? windowsMicVolume;
        public Updater Updater { get; } = new Updater();
        readonly FirmwareUpdate firmwareUpdate;

        /// Newer firmware for the DAC, or null.
        public string NewFirmware => firmwareUpdate.For(ModelName, Settings.Firmware);
        public EqualizerApo.State ApoState { get; private set; }

        /// The EQ in use, or Settings.NoEq.
        public string Eq { get; private set; }

        /// Which of the DAC's own EQs is in use, from 0, or the next one while Local PEQ is off.
        public int PeqAt => (Dac.State["peq"] > 0 ? (int)Dac.State["peq"] : Settings.LastPeq) - 1;

        /// The name of the rule that chose the EQ in use, or null: it was chosen by hand.
        public string EqSetBy => Dac.Known && !Paused ? engine.SetBy(UsesPeq ? "peq" : "eq")?.Name : null;

        /// Counts up whenever an EQ or the rate it plays at changes, so that the window knows when to draw it again.
        public int EqVersion { get; private set; }
        public int SampleRate { get; private set; }   // 0: not known yet
        public int BitDepth { get; private set; }
        public List<SoundFormat> Formats { get; private set; } = new List<SoundFormat>();   // the ones that can be chosen
        string formatsOf;
        double DrawnRate => SampleRate > 0 ? SampleRate : 48000;

        public IList<Rule> LiveRules => engine.Live;
        public bool Overridden(Rule rule, string type) => engine.Overridden(rule, type);

        /// What plays on the DAC, for the graph.
        public Listener Listener { get; }

        /// The DAC seen last, also while it isn't connected.
        public string ModelName => Dac.Model?.Name ?? Settings.Model;

        /// Anything that the window or the tray icon shows.
        public event Action Changed;

        /// Something to tell the user with a notification: title and text.
        public event Action<string, string> Notice;

        /// An update has taken over.
        public event Action Exit;

        public App(DacConnection.Opener open, EqualizerApo apo, Surroundings around, AudioDevices audio, IKeyboard keyboard, Func<string, Task<string>> web = null)
        {
            Directory.CreateDirectory(DataFolder);
            string settings = Path.Combine(DataFolder, "settings.json");
            bool first = !File.Exists(settings);
            Settings = Settings.Load(settings);
            Eqs = new EqStore(Path.Combine(DataFolder, "EQ profiles"));
            if (first)
            {
                OldVersion.TakeOver(Settings, Eqs);
                Settings.Save();
            }
            Apo = apo;
            firmwareUpdate = new FirmwareUpdate(web ?? Updater.Read);
            this.around = around;
            this.audio = audio;
            around.Playing = () => audio.Plays(ModelName);
            Listener = audio.Listen();
            engine = new RuleEngine(this);
            Eq = Settings.DefaultEq;
            look = new Later(RunRules);
            updateCheck = new Later(CheckForUpdate);
            apoCheck = new Later(OnApoCheck);
            Dac = new DacControl(open, SynchronizationContext.Current);
            Dac.LastScene = Settings.LastScene;
            Dac.Changed += OnDacChanged;
            Dac.PeqsTold += OnPeqsTold;
            Dac.SceneRecalled += () => { recalled = type => DacControl.SceneHas(type == "outs" ? "mask" : type); linkWaits = false; };
            restarted = Settings.Held.Count > 0;
            engine.FromJson(Settings.Held, Settings.Rules);
            around.Changed += RunRules;
            around.Watch(Settings.Rules);
            Hotkeys = new HotkeyRunner(this, keyboard);
            Hotkeys.Used += NotifyHotkey;
        }

        public void Start()
        {
            Dac.Start();
            Hotkeys.Use(Settings.Hotkeys);
            DevicesChanged();
            if (Settings.CheckUpdates) updateCheck.Start(FirstUpdateCheckMs);
        }

        /// Whether the user wants to hear about this. forced: the rule or hotkey notifies whatever Settings say.
        bool Wants(string kind, bool forced = false) => forced || Settings.Notify && Settings.NotifyAbout.Contains(kind);

        /// True if there was something to tell.
        bool NotifyRules(string what, List<Rule> rules)
        {
            var names = rules.Where(r => Wants(Notices.Rules, r.Notify)).Select(r => r.Name).ToList();
            if (names.Count > 0) Notice?.Invoke("Rule " + what + ": " + string.Join(", ", names), !EqOn ? QuickMenu.EqSwitch(this) + ": off" : UsesPeq ? "Local PEQ profile: EQ" + Dac.State["peq"] : "EAPO profile: " + Settings.EqName(Eq));
            return names.Count > 0;
        }

        void NotifyHotkey(Hotkey h)
        {
            if (Wants(Notices.Hotkeys, h.Notify)) Notice?.Invoke("Hotkey: " + string.Join(" + ", Keys.Names(h.Modifiers, h.Key)), Notices.Describe(this, h));
        }

        /// Tells once that Equalizer APO doesn't work, until it did again or something else is wrong.
        void NotifyApo()
        {
            if (UsesPeq || apoTold == ApoState) return;
            apoTold = ApoState;
            if (ApoState != EqualizerApo.State.Ready && Wants(Notices.Apo)) Notice?.Invoke("Equalizer APO problem", Notices.Describe(ApoState));
        }
        EqualizerApo.State apoTold;
        bool repairing;

        void OnDacChanged(bool byDac)
        {
            if (byDac && Dac.Known)
            {
                string firmware = Firmware((uint)Dac.State["firmware"]);
                if (Settings.Model != Dac.Model.Name || firmware != null && Settings.Firmware != firmware)
                {
                    Settings.Model = Dac.Model.Name;
                    Settings.Firmware = firmware ?? Settings.Firmware;
                    Settings.Save();
                }
            }
            if (Dac.Known && Settings.LastScene != Dac.LastScene) { Settings.LastScene = Dac.LastScene; Settings.Save(); }
            if (byDac && Dac.State["fixed"] == 0) fixedMask = null;
            if (wasFixed && Dac.State["fixed"] == 0) engine.Again("outs", "vol", "optVol");   // they had to wait
            wasFixed = Dac.State["fixed"] == 1;
            if (busy) return;
            FollowPeq();
            FollowMic();
            dacChanging = true;
            RunRules();
            dacChanging = false;
            if (!byDac || !Dac.Known || dacRate == Dac.State["rate"]) return;
            dacRate = Dac.State["rate"];
            if (CheckRate()) Changed?.Invoke();   // after the rules: Windows can take a while to answer
        }

        /// The version is four numbers written in hexadecimal, second half first: 0x23071607 is 16.07.23.07.
        static string Firmware(uint v) => v == 0 ? null : string.Join(".", new[] { 8, 0, 24, 16 }.Select(shift => (v >> shift & 0xFF).ToString("x2")));

        // ----------------------------------------------------------------- rules --
        /// Checks the rules and does what follows. Rules rest while the DAC is away: the last EQ stays.
        public void RunRules()
        {
            if (busy) return;
            if (Dac.Known && restarted && knownAt == 0) knownAt = Environment.TickCount;
            if (Dac.Known && restarted && Environment.TickCount - knownAt < LookMs) look.Start(LookMs);   // until the DAC has told everything
            else if (Dac.Known && !Dac.SceneComing)
            {
                // turning the knob gets here many times a second; the PC doesn't have to be looked at each time
                if (Environment.TickCount - looked > LookMs || !dacChanging)
                {
                    around.Look();
                    if (Waits("micMute", "micVol")) LookAtMic();
                    looked = Environment.TickCount;
                }
                var before = engine.Live;
                var has = recalled;
                recalled = null;   // first: what the rules do gets here again
                restarted = false;
                var started = has == null ? engine.Run(Settings.Rules) : engine.Recalled(Settings.Rules, has, afterSnapshot);
                afterSnapshot = false;
                LinkAgain();
                KeepHeld();
                if (started.Count > 0) Log.Write("Rule: " + string.Join(", ", started));
                // when one takes over from another, only the new one is worth a notification
                if (!NotifyRules("started", engine.Live.Where(r => !before.Contains(r)).ToList()))
                    NotifyRules("ended", before.Where(r => !engine.Live.Contains(r) && Settings.Rules.Contains(r)).ToList());
                int next = around.NextLook();
                if (!DacHasMic && Waits("micMute", "micVol")) next = next > 0 ? Math.Min(next, MicMs) : MicMs;
                if (next > 0) look.Start(next); else look.Stop();
                ApplyEq();
            }
            else if (!Dac.Known) look.Stop();
            Changed?.Invoke();
        }

        /// What goes back when the rules end is stored, so that a restart doesn't make it permanent.
        void KeepHeld()
        {
            var held = engine.ToJson(Settings.Rules);
            if (held.Count == 0 && Settings.Held.Count == 0 || Json.Write(held) == Json.Write(Settings.Held)) return;
            Settings.Held = held;
            Settings.Save();
        }

        /// The volumes are linked again when the outputs of before are back.
        void LinkAgain()
        {
            if (!linkWaits || engine.Holds("outs") || engine.Holds("fixed")) return;
            linkWaits = false;
            Dac.Set("link", 1, true);   // stays off if they can't be
        }

        bool Waits(params string[] types) => Settings.Rules.Any(r => types.Any(r.Uses));

        /// Something was changed by hand that the DAC doesn't report. Rules may wait for it.
        void ChangedByHand(params string[] types)
        {
            if (Waits(types)) RunRules(); else Changed?.Invoke();
        }

        /// Replaces the list. Rules that stayed the same keep running as they are.
        public void SetRules(List<Rule> rules)
        {
            var before = Settings.Rules;
            var old = Settings.Rules.GroupBy(r => Json.Write(r.ToJson())).ToDictionary(g => g.Key, g => g.First());
            Settings.Rules = rules.Select(r => old.TryGetValue(Json.Write(r.ToJson()), out var same) ? same : r).ToList();
            var gone = before.Except(Settings.Rules).ToList();
            var added = Settings.Rules.Except(before).ToList();
            if (gone.Count == 1 && added.Count == 1) engine.Replace(gone[0], added[0]);   // it was edited
            Settings.Save();
            around.Watch(Settings.Rules);
            RunRules();
        }

        public bool Holds(Condition c, IList<Condition> with)
        {
            if (Surroundings.Knows(c.Type)) return around.Holds(c, with);
            object now = c.Type == "rate" ? (Dac.State.Has("rate") ? (object)Dac.State["rate"] : null) : c.Type == "micMute" ? (MicMuted == null ? null : (object)(MicMuted == true ? 1.0 : 0.0)) : c.Type == "micVol" ? (double?)MicVolume : Get(c.Type == "out" ? "outs" : c.Type);
            if (now == null) return false;
            if (c.Includes) return Dac.Model.Kind == "dx1" && ((int)(double)now & c.Number) == c.Number != c.Not;
            if (c.Type == "vol" || c.Type == "optVol" || c.Type == "micVol") return c.Not ? (double)now < (double)c.Value : (double)now > (double)c.Value;
            return now.Equals(c.Value) != c.Not;
        }

        public string VolumeInUse => Dac.Model.VolumeInUse(Dac.State);

        string OutputKey => Dac.Model.Kind == "dx5" ? "out" : "mask";

        public object Get(string type)
        {
            switch (type)
            {
                case "eq": return Eq;
                case "outs": return Dac.Known ? (object)Dac.State[OutputKey] : null;
                case "vol": return Dac.Volume;
                case "micMute": LookAtMic(); return MicMuted == true ? 1.0 : 0.0;
                case "micVol": LookAtMic(); return (double?)MicVolume;
                case "eqOn": return EqOn && (UsesPeq || Eq != Settings.NoEq) ? 1.0 : 0.0;
                case "scene": return (double)Dac.Scene;
                case "snapshot": return Dac.Known ? CurrentSnapshot ?? "" : null;
                case "rate": return SampleRate > 0 ? (object)(double)SampleRate : null;   // Windows' setting, not what a player that has the DAC to itself sends
                default: return Dac.State.Has(type) ? (object)Dac.State[type] : null;
            }
        }

        public void Set(string type, object value)
        {
            if (value == null) return;   // going back to what a setting was that this DAC doesn't have
            switch (type)
            {
                case "eq":
                    solo = null;
                    Eq = Eqs.Exists((string)value) ? (string)value : Settings.NoEq;
                    if (Settings.DefaultEq == Eq) break;
                    Settings.DefaultEq = Eq;   // to start with next time
                    Settings.Save();
                    break;
                case "outs": if (CanPlay((double)value)) SetOutputs(OutputKey, (double)value); break;
                case "fixed": if (MayFix((double)value)) SetOutputs("fixed", (double)value); break;
                case "peq": if (UsesPeq) Dac.Set("peq", (double)value, true); break;
                case "optVol": if (Dac.State.Has(type) && Dac.State["fixed"] == 0) Dac.Set(Linked(ref value), (double)value, true); break;
                case "vol": if (Dac.State["fixed"] == 0) Dac.FadeVolume(DacControl.Step((double)value)); break;   // otherwise once that is off
                case "micMute": MuteMic((double)value == 1); break;
                case "micVol": SetMicVolume((double)value); break;
                case "rate": SetFormat((int)(double)value, BitDepth); break;
                default: if (Dac.State.Has(type)) Dac.Set(type, (double)value, true); break;   // not every model has everything
            }
        }

        void SetOutputs(string key, double value)
        {
            bool linked = Dac.State["link"] == 1;
            Dac.Set(key, value, true);
            linkWaits |= linked && Dac.State["link"] == 0;
        }

        /// Fixed 0 dB is only turned on for outputs that play already: others would start at full volume.
        bool MayFix(double on) => on == 0 || ((int)Dac.State["mask"] & 5) != 0;

        /// Fixed 0 dB leaves out headphones. The DAC would turn line out on instead, at full volume.
        bool CanPlay(double outputs) => Dac.State["fixed"] == 0 || ((int)outputs & 2) == 0;

        /// Linked volumes move together, and the DAC takes the one of line out and headphones. Returns which one to set, and to what.
        string Linked(ref object optical)
        {
            if (Dac.State["link"] == 0) return "optVol";
            optical = DacControl.Step((double)optical + Dac.State["vol"] - Dac.State["optVol"]);
            return "vol";
        }

        // ----------------------------------------------------------- microphone --
        public void MuteMic(bool muted)
        {
            if (DacHasMic) Dac.Set("micMute", muted ? 1 : 0);
            if (!DacHasMic || !muted)   // Windows may still have it muted from before
            {
                audio.SetMicMuted(ModelName, muted);
                windowsMic = muted;
            }
            ChangedByHand("micMute");
        }

        public void SetMicVolume(double percent)
        {
            micVolumeWaits = null;
            int volume = (int)DacControl.Nearest("micVol", percent);
            if (DacHasMic) Dac.Set("micVol", volume);
            else
            {
                audio.SetMicVolume(ModelName, volume);
                windowsMicVolume = volume;
            }
            ChangedByHand("micVol", "micMute");
        }

        void LookAtMic()
        {
            if (DacHasMic) return;
            windowsMic = audio.MicMuted(ModelName);
            windowsMicVolume = audio.MicVolume(ModelName);
        }

        /// Looks at what Windows doesn't report. Only while the window is open.
        public void Refresh()
        {
            var before = Tuple.Create(MicMuted, MicVolume);
            LookAtMic();
            bool changed = !before.Equals(Tuple.Create(MicMuted, MicVolume));
            changed |= CheckRate();
            CheckApo();
            if (changed) Changed?.Invoke();
        }

        // --------------------------------------------------------- changed by hand --
        /// Changes anything a hotkey can. It names things as rules do.
        public void Change(string type, object value)
        {
            switch (type)
            {
                case "eq": if (!UsesPeq) PickEq((string)value); break;
                case "eqOn": SetEqOn((double)value == 1); break;
                case "micMute": MuteMic((double)value == 1); break;
                case "micVol": SetMicVolume((double)value); break;
                case "rate": SetFormat((int)(double)value, BitDepth); break;
                case "scene": Dac.RecallScene((int)(double)value); break;
                case "snapshot": RecallSnapshot((string)value); break;
                case "outs": if (Dac.Known && CanPlay((double)value)) SetDac(OutputKey, (double)value); break;
                case "peq": if (UsesPeq) SetDac("peq", (double)value); break;
                case "fixed": if (MayFix((double)value)) SetDac(type, (double)value); break;
                case "vol":
                case "optVol": if (Dac.State["fixed"] == 0) SetDac(type, (double)value); break;
                default: SetDac(type, (double)value); break;
            }
        }

        /// Every EQ, or what the DAC's own knob steps through.
        public List<object> Among(string type) =>
            type == "eq" ? Eqs.Names().ToList<object>() :
            type == "snapshot" ? Settings.Snapshots.Select(s => (object)s.Name).ToList() :
            type == "rate" ? Formats.Where(f => f.Bits == BitDepth).Select(f => (object)(double)f.Rate).ToList() : (Dac.Model?.StepsThrough(type, Dac.State) ?? new double[0]).Cast<object>().ToList();

        /// Turns notifying about something on or off.
        public void NotifyAbout(string kind, bool on)
        {
            Settings.NotifyAbout.Remove(kind);
            if (on) Settings.NotifyAbout.Add(kind);
            Settings.Save();
            Changed?.Invoke();
        }

        public void SetTrayMenu(List<MenuEntry> entries)
        {
            Settings.TrayMenu = entries;
            Settings.Save();
            Changed?.Invoke();
        }

        public void SetHotkeys(List<Hotkey> hotkeys)
        {
            Settings.Hotkeys = hotkeys;
            Settings.Save();
            Hotkeys.Use(hotkeys);
            Changed?.Invoke();
        }

        /// Changes a DAC setting from the window.
        public void SetDac(string key, double value)
        {
            if (key == "optVol")
            {
                object optical = value;
                key = Linked(ref optical);
                value = (double)optical;
            }
            if (key == "vol") value = DacControl.Step(value);
            if (key == "link") linkWaits = false;
            if (key == "fixed" && value == 1) { fixedMask = Dac.State["mask"]; fixedLink = Dac.State["link"]; }
            if (key != "fixed" || value == 1 || fixedMask == null) { Dac.Set(key, value); return; }
            busy = true;
            try
            {
                Dac.Set(key, value);
                Dac.Set("mask", fixedMask.Value);
                Dac.Set("link", fixedLink);
            }
            finally { busy = false; }
            fixedMask = null;
            OnDacChanged(false);
        }

        /// Rests: no rules, no hotkeys and no connection to the DAC. The sound stays as it is.
        public bool Paused
        {
            get => Dac.Paused;
            set
            {
                Hotkeys.Paused = value;   // first: it puts back what a held key had changed
                Dac.Paused = value;
                Changed?.Invoke();
            }
        }

        /// Picks an EQ. It stays until another is picked or a rule that sets one starts.
        public void PickEq(string name)
        {
            Set("eq", name);
            ApplyEq();
            ChangedByHand("eq");
        }

        public void SetEqOn(bool on)
        {
            if (UsesPeq) SetDac("peq", on ? Settings.LastPeq : 0);
            else
            {
                Settings.EqOn = on;
                Settings.Save();
                appliedOnce = true;
                ApplyEq();
            }
            ChangedByHand("eqOn");
        }

        // ------------------------------------------------- Equalizer APO or Local PEQ --
        /// Only one of the two is ever on, so that no sound goes through both. The DX5 II has no PEQ this app knows.
        public bool HasPeq => Dac.Model == null || Dac.Model.Kind == "dx1";
        public bool UsesPeq => Settings.LocalPeq && HasPeq;

        /// Whether an EQ is on, whichever it is.
        public bool EqOn => UsesPeq ? Dac.State["peq"] > 0 : Settings.EqOn;

        /// Goes over to the DAC's own EQ or to Equalizer APO. on: the DAC's plays right away, the one that was on last.
        public void UsePeq(bool local, bool on = true)
        {
            if (Settings.LocalPeq == local) return;
            Settings.LocalPeq = local;
            Settings.Save();
            if (UsesPeq) { solo = null; ApplyEq(); }   // first the one off, then the other on
            peqWaits = UsesPeq && on && !Dac.Known;
            if (HasPeq) Dac.Set("peq", local && on ? Settings.LastPeq : 0);
            appliedOnce = true;
            ApplyEq();
            engine.Again("peq");
            RunRules();
            CheckApo();
        }

        bool peqWaits;             // it was chosen while the DAC wasn't there

        /// Its own knob and scenes can turn it on too.
        void FollowPeq()
        {
            if (peqWaits && Dac.Known && Dac.State.Has("peq"))
            {
                peqWaits = false;
                if (UsesPeq) Dac.Set("peq", Settings.LastPeq);
            }
            int peq = (int)Dac.State["peq"];
            if (!Dac.Known || peq == 0) return;
            if (!UsesPeq) Dac.Set("peq", 0);
            else if (Settings.LastPeq != peq) { Settings.LastPeq = peq; Settings.Save(); }
        }

        // --------------------------------------------------- the DAC's own EQs --
        /// Whether they can be edited: they were read, and how they were at first is stored.
        public bool MayEditPeqs => Dac.PeqsKnown && File.Exists(PeqsAtFirst);

        static string PeqsAtFirst => Path.Combine(DataFolder, "Local PEQ at first.json");

        void OnPeqsTold(bool refused)
        {
            if (Dac.Peqs != null && !File.Exists(PeqsAtFirst))
                try
                {
                    SafeFile.Write(PeqsAtFirst, Json.Write(new Obj
                    {
                        ["model"] = ModelName, ["firmware"] = Settings.Firmware, ["date"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                        ["profiles"] = Dac.Peqs.Select(p => { var o = p.ToJson(); o["stored"] = p.Words.Select(w => (object)(double)w).ToList(); return (object)o; }).ToList(),
                    }));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("Local PEQ could not be stored: " + ex.Message); }
            if (refused)
            {
                Log.Write("Local PEQ: the DAC has something else than what was sent");
                PeqRefused?.Invoke();
            }
            Changed?.Invoke();
        }

        /// The DAC didn't take over a change of one of its EQs.
        public event Action PeqRefused;

        /// Picks one of the DAC's own EQs, from 0. While Local PEQ is off, it is the one that is turned on next.
        public void PickPeq(int at)
        {
            if (at < 0 || at >= PeqProfile.Count || !UsesPeq) return;
            if (EqOn) { SetDac("peq", at + 1); return; }
            Settings.LastPeq = at + 1;
            Settings.Save();
            Changed?.Invoke();
        }

        void CheckPeq(int at)
        {
            if (!MayEditPeqs || at < 0 || at >= PeqProfile.Count) throw new IOException("Could not change the Local PEQ profile");
        }

        public void SavePeq(int at, Obj eq) { CheckPeq(at); Dac.ChangePeq(at, p => p.Take(eq)); }
        public void RenamePeq(int at, string name) { CheckPeq(at); Dac.RenamePeq(at, name); }

        /// As in a new DAC.
        public void ResetPeq(int at)
        {
            CheckPeq(at);
            Dac.ChangePeq(at, p => p.Clear());
            Dac.RenamePeq(at, "EQ" + (at + 1));
            PeqVersion++;
        }

        public void ExportPeq(int at, string file) => File.WriteAllText(file, EqText.Write(Dac.Peqs[at].ToEq()));

        /// Replaces one of them with a file. Returns why that isn't possible, or null.
        public string ImportPeq(int at, string file)
        {
            CheckPeq(at);
            string problem = null;
            var eq = EqStore.Read(file);
            if (eq.Empty) return "It has nothing to import";
            Dac.ChangePeq(at, p => problem = p.Take(eq));
            if (problem == null) { PeqVersion++; Changed?.Invoke(); }
            return problem;
        }

        int peqVersion;
        public int PeqVersion { get => peqVersion + Dac.PeqVersion; private set => peqVersion = value - Dac.PeqVersion; }

        // ------------------------------------------------------------- snapshots --
        bool busy;                 // several things are being set together; the rules are checked when all are
        bool afterSnapshot;
        double? micVolumeWaits;    // the DAC unmutes its microphone when its volume changes, so a muted one gets it later

        /// The snapshot in use: the last one that was recalled or saved, as long as everything is as it says.
        public string CurrentSnapshot => Settings.Snapshots.FirstOrDefault(s => s.Name == Settings.Snapshot && s.IsNow(this))?.Name;

        /// Saves how everything is now, in place of one with the same name.
        public void SaveSnapshot(string name)
        {
            if (!Dac.Known) throw new IOException("The DAC is not connected");
            LookAtMic();
            var fresh = Snapshot.Of(this, name);
            int at = Settings.Snapshots.FindIndex(s => s.Name == name);
            if (at < 0) Settings.Snapshots.Add(fresh); else Settings.Snapshots[at] = fresh;
            Settings.Snapshot = name;
            Settings.Save();
            Changed?.Invoke();
        }

        /// Only the user does this. The rules are checked once, when everything is set, and leave alone what the snapshot saves.
        public void RecallSnapshot(string name)
        {
            var s = Settings.Snapshots.FirstOrDefault(x => x.Name == name);
            if (s == null || !Dac.Known) return;
            StopListening();
            Hotkeys.Forget();
            busy = true;
            try
            {
                Settings.Snapshot = name;
                fixedMask = null;
                if (s.Rate > 0 && (s.Rate != SampleRate || s.Bits != BitDepth)) SetFormat(s.Rate, s.Bits);
                if (!s.LocalPeq)
                {
                    Settings.EqOn = s.EqOn;
                    Set("eq", s.Eq);
                }
                if (HasPeq)
                {
                    if (s.Peq > 0) Settings.LastPeq = s.Peq;
                    UsePeq(s.LocalPeq, s.EqOn);
                    if (UsesPeq) Dac.Set("peq", s.EqOn ? s.Peq : 0);
                }
                Settings.Save();
                bool full = s.Dac.TryGetValue("fixed", out double fixedLevel) && fixedLevel == 1;   // then there is no volume
                Dac.SetAll(s.Dac.Where(v => !full || v.Key != "vol" && v.Key != "optVol").ToDictionary(v => v.Key, v => v.Value));
                LookAtMic();
                if (s.MicVolume != null && s.MicVolume != MicVolume) SetMicVolumeOnce(s.MicVolume.Value);
            }
            finally { busy = false; }
            recalled = Snapshot.Saves;
            afterSnapshot = true;
            linkWaits = false;
            OnDacChanged(false);
        }

        void SetMicVolumeOnce(double percent)
        {
            if (DacHasMic && MicMuted == true) micVolumeWaits = percent; else SetMicVolume(percent);
        }

        void FollowMic()
        {
            if (micVolumeWaits != null && MicMuted == false) SetMicVolume(micVolumeWaits.Value);
        }

        public void RenameSnapshot(string from, string to)
        {
            foreach (var s in Settings.Snapshots.Where(s => s.Name == from)) s.Name = to;
            foreach (var action in Settings.Hotkeys.SelectMany(h => h.Do)) action.RenameSnapshot(from, to);
            foreach (var entry in Settings.TrayMenu) entry.RenameSnapshot(from, to);
            if (Settings.Snapshot == from) Settings.Snapshot = to;
            Settings.Save();
            Changed?.Invoke();
        }

        /// Hotkeys and items of the tray menu that recall it have nothing left to do, so they go too.
        public void DeleteSnapshot(string name)
        {
            Settings.Snapshots.RemoveAll(s => s.Name == name);
            if (Settings.Snapshot == name) Settings.Snapshot = null;
            Predicate<List<QuickAction>> recalls = actions => actions.Any(a => a.Type == "snapshot" && name.Equals(a.Value) && a.How == How.Set);
            Settings.TrayMenu.RemoveAll(e => recalls(e.Do));
            SetHotkeys(Settings.Hotkeys.Where(h => !recalls(h.Do)).ToList());
        }

        // ------------------------------------------------------------------- EQs --
        /// Gives Equalizer APO the EQ in use, if that or its contents changed. Until the DAC is seen for the first time
        /// the EQ from last time stays.
        void ApplyEq()
        {
            appliedOnce |= Dac.Known;
            if (!appliedOnce) return;
            string name = !UsesPeq && Settings.EqOn && Eq != Settings.NoEq ? Eq : null;
            if (name == applied && !eqChanged) return;
            applied = name;
            eqChanged = false;
            var eq = name == null ? null : solo ?? LoadEq(name);
            Apo.Use(name, eq, eq != null && Eqs.HasFiles(name) ? Eqs.FilesOf(name) : null);
        }

        /// Null if it can't be read.
        public Eq LoadEq(string name)
        {
            try { return Eqs.Load(name); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write(name + ": " + ex.Message); return null; }
        }

        /// Changes what Windows sends to the DAC. False if it didn't work.
        public bool SetFormat(int rate, int bits)
        {
            if (!audio.SetFormat(ModelName, new SoundFormat { Rate = rate, Bits = bits })) return false;
            CheckRate();
            ChangedByHand("rate");
            Changed?.Invoke();
            return true;
        }

        /// The rate Windows sends to the DAC. Equalizer APO works at it too. True if it is another one than before.
        bool CheckRate()
        {
            var now = audio.Format(ModelName);
            if (now.Rate <= 0) return false;
            if (Formats.Count == 0 || formatsOf != ModelName) { Formats = audio.Formats(ModelName); formatsOf = ModelName; }
            BitDepth = now.Bits;
            if (now.Rate == SampleRate) return false;
            SampleRate = now.Rate;
            EqVersion++;
            return true;
        }

        void EqChanged(string name)
        {
            EqVersion++;
            if (name == Eq) eqChanged = true;
            ApplyEq();
            Changed?.Invoke();
        }

        /// Stores an EQ, working out its preamp if that is automatic. listen: a filter to hear on its own, as its tab and
        /// place there; null: all of them.
        public void SaveEq(string name, Eq eq, Tuple<int, int> listen = null)
        {
            if (eq.Auto && !eq.Locked) eq.Preamp = Response.SafePreamp(eq, Eqs.FilesOf(name), DrawnRate);
            Eqs.Save(name, eq);
            solo = listen == null || name != Eq ? null : eq.Solo(listen.Item1, listen.Item2);
            EqChanged(name);
        }

        /// Plays the whole EQ again.
        public void StopListening()
        {
            if (solo == null) return;
            solo = null;
            eqChanged = true;
            ApplyEq();
        }

        /// EQs were added or got another name.
        public void EqsChanged()
        {
            EqVersion++;
            ApplyEq();
            Changed?.Invoke();
        }

        /// The EQ in use for the graph: both sides together (null if they can't be told apart), left and right.
        /// Null if there is none or it can't be worked out.
        public double[][] Curves(double[] frequencies)
        {
            var eq = Eq == Settings.NoEq ? null : LoadEq(Eq);
            var sides = eq == null ? null : Response.Of(eq, Eqs.FilesOf(Eq), DrawnRate, frequencies);
            if (sides == null) return null;
            var both = eq.Locked ? null : eq.Sided ? Response.Of(eq.Shared(), Eqs.FilesOf(Eq), DrawnRate, frequencies)?[0] : sides[0];
            return new[] { both, sides[0], sides[1] };
        }

        /// Equalizer APO works at the rate Windows sends to the DAC and ignores impulse responses at any other.
        /// The files of an EQ that this happens to.
        public List<string> InvalidFiles(string name)
        {
            var eq = SampleRate == 0 || !Eqs.HasFiles(name) ? null : LoadEq(name);
            if (eq == null) return new List<string>();
            return EqText.Lines(EqText.WriteActive(eq)).Where(l => EqText.Command(l) == "Convolution").Select(EqText.Argument).Distinct()
                .Select(file => new { file, path = Path.Combine(Eqs.FilesOf(name), file) }).Where(f => File.Exists(f.path))
                .Where(f => !Fits(f.path)).Select(f => f.file).ToList();
        }

        bool Fits(string impulse) { int rate = AudioFile.RateOf(impulse); return SampleRate == 0 || rate <= 0 || rate == SampleRate; }

        /// A file that wasn't imported, because it or a file it needs is made for another sample rate.
        public sealed class Refused { public string File, Needs; public int Rate; }

        public void RenameEq(string from, string to)
        {
            Eqs.Rename(from, to);
            Replace(from, to);
            if (applied == from)
            {
                eqChanged = true;
                ApplyEq();
            }
            if (!from.Equals(to, StringComparison.OrdinalIgnoreCase)) Apo.Forget(from);
        }

        public void DeleteEq(string name)
        {
            Eqs.Delete(name);
            foreach (var rule in Settings.Rules.Where(r => r.UsesEq(name)))   // without it they would do something else
            {
                rule.RenameEq(name, "");
                rule.On = false;
            }
            Replace(name, Settings.NoEq);
            around.Watch(Settings.Rules);
            RunRules();
            Apo.Forget(name);
        }

        /// Rules and settings that use an EQ use another one from now on.
        void Replace(string from, string to)
        {
            foreach (var rule in Settings.Rules) rule.RenameEq(from, to);
            engine.RenameEq(from, to);
            string now = Eqs.Exists(to) ? to : null;
            foreach (var action in Settings.Hotkeys.SelectMany(h => h.Do)) action.RenameEq(from, now);
            foreach (var entry in Settings.TrayMenu) entry.RenameEq(from, now);
            foreach (var snapshot in Settings.Snapshots.Where(s => s.Eq == from)) snapshot.Eq = to;
            if (Settings.DefaultEq == from) Settings.DefaultEq = to;
            if (Eq == from) Eq = to;
            Settings.Save();
        }

        /// Adds files to an EQ. An EQ that was only just made and still has its standard name takes the first file's.
        /// Returns the EQ's name and the channel to show (null if nothing was added); notes says what the user should know.
        public string Import(string name, IEnumerable<string> files, List<string> notes, List<Refused> refused, out string channel)
        {
            channel = null;
            foreach (var file in files)
            {
                string title = EqStore.Clean(Path.GetFileNameWithoutExtension(file));
                try
                {
                    var eq = Eqs.Load(name);
                    if (eq.Locked) { notes.Add("This EAPO profile cannot be combined with others"); break; }
                    string wrong = EqStore.Impulses(file).FirstOrDefault(f => !Fits(f));
                    if (wrong != null)
                    {
                        refused.Add(new Refused { File = Path.GetFileName(file), Needs = wrong == file ? null : Path.GetFileName(wrong), Rate = AudioFile.RateOf(wrong) });
                        continue;
                    }
                    bool fresh = eq.Idle;
                    var added = Eqs.Import(file, name, notes);
                    if (added.Empty) { notes.Add(Path.GetFileName(file) + " has nothing to import"); continue; }
                    if (fresh && name.StartsWith("New profile"))
                    {
                        string better = Eqs.Unused(title);
                        RenameEq(name, better);
                        name = better;
                    }
                    if (added.Locked && !fresh)
                    {
                        string own = Eqs.Unused(title);
                        Eqs.Save(own, Eqs.Import(file, own, new List<string>()));
                        notes.Add(title + " cannot be combined, so it was added as its own EAPO profile");
                        continue;
                    }
                    if (added.Locked) { eq = added; channel = "all"; } else channel = eq.Add(added, title);
                    SaveEq(name, eq);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is ArgumentException)
                {
                    Log.Write("Import of " + file + ": " + ex.Message);
                    notes.Add("Could not read " + Path.GetFileName(file) + ": " + ex.Message);
                }
            }
            return name;
        }

        // --------------------------------------------------------- Equalizer APO --
        /// Windows reported a device change.
        public void DevicesChanged()
        {
            Dac.Look();
            apoChecks = 0;
            apoCheck.Start(apoCheckMs[0]);
        }

        void OnApoCheck()
        {
            CheckRate();
            CheckApo();
            if (++apoChecks < apoCheckMs.Length) apoCheck.Start(apoCheckMs[apoChecks]);
        }

        public void CheckApo()
        {
            if (fixing) return;
            var before = ApoState;
            ApoState = Apo.Check(ModelName);
            if (ApoState != EqualizerApo.State.NotOnDac) repairTried = false;
            if (ApoState == EqualizerApo.State.Ready || ApoState == EqualizerApo.State.OtherEq)
            {
                string setup = Apo.Remember();
                if (setup != null && setup != Settings.ApoSetup) { Settings.ApoSetup = setup; Settings.Save(); }
            }
            // only a DAC that had Equalizer APO before gets it back by itself
            if (ApoState == EqualizerApo.State.NotOnDac && !UsesPeq && Settings.RepairApo && Settings.ApoSetup != null && !repairTried)
            {
                repairTried = true;
                RepairApo();
            }
            if (!repairing) NotifyApo();
            if (ApoState != before) Changed?.Invoke();
        }

        async void RepairApo()
        {
            repairing = true;
            try { await FixApo(); }
            finally { repairing = false; }
            NotifyApo();
        }

        /// Does what the current state of Equalizer APO needs. Returns what went wrong, or null.
        public async Task<string> FixApo()
        {
            if (ApoState == EqualizerApo.State.NotInstalled) { Links.Open(Links.EqualizerApo); return null; }
            if (fixing) return null;
            fixing = true;
            var state = ApoState;
            string setup = Settings.ApoSetup, problem = null;
            try { problem = await Task.Run(() => Apo.Fix(state, setup)); }
            finally { fixing = false; }
            eqChanged = true;
            ApplyEq();
            CheckApo();
            Changed?.Invoke();
            return problem;
        }

        // --------------------------------------------------------------- updates --
        /// The update takes this version's place and starts by itself. Returns what went wrong, or null.
        public async Task<string> InstallUpdate(bool showWindow)
        {
            string problem = await Updater.Install(showWindow);
            if (problem == null) Exit?.Invoke();
            return problem;
        }

        /// Looks for a new version and for new firmware. Returns what to tell the user, or null if the window shows it.
        public async Task<string> LookForUpdates()
        {
            string problem = await Updater.Check(), other = await CheckFirmware();
            Changed?.Invoke();
            return problem ?? other ?? (Updater.Available == null && NewFirmware == null ? "Everything is up to date" : null);
        }

        Task<string> CheckFirmware() => firmwareUpdate.Check(ModelName, Settings.Firmware);

        async void CheckForUpdate()
        {
            await Updater.Check();
            await CheckFirmware();
            updateCheck.Start(DayMs);
            Changed?.Invoke();
            if (Updater.Available == null) return;
            string version = Updater.Name(Updater.Available);
            if (Settings.ToldVersion != version && Wants(Notices.Update))
            {
                Settings.ToldVersion = version;
                Settings.Save();
                Notice?.Invoke(Program.Name + " " + version, "An update is available in App settings");
            }
        }

        public bool CheckUpdates
        {
            set
            {
                Settings.CheckUpdates = value;
                Settings.Save();
                if (value) updateCheck.Start(FirstUpdateCheckMs); else updateCheck.Stop();
            }
        }

        // ------------------------------------------------------ backup and reset --
        public void SaveBackup(string file) => Backup.Save(file, Settings, engine.Before("eq") as string, Startup.On, Eqs.Folder);

        /// Replaces everything with what is in a backup. The EQs of now go to the Recycle Bin.
        public void Restore(string file)
        {
            var backup = Backup.Read(file);
            string fresh = Eqs.Folder + ".new";
            try
            {
                Backup.ReadEqs(file, fresh);   // all of it is read before anything is changed
                ReplaceEqs(fresh);
            }
            finally { if (Directory.Exists(fresh)) Directory.Delete(fresh, true); }
            Use(Settings.From(backup), backup.Flag("start"), true);
        }

        /// Puts the app's settings back to how they were at first. all: the EQs, rules and hotkeys are deleted too.
        public void Reset(bool all)
        {
            string own = engine.Before("eq") as string;   // while a rule sets another
            if (all) ReplaceEqs(null);
            var next = Settings.AtFirst(all);
            if (!all && own != null) next.DefaultEq = own;
            Use(next, false, false);   // as when it is new, no EQ is turned on
        }

        /// with: a folder of EQs, or null for none.
        void ReplaceEqs(string with)
        {
            var old = Eqs.Names();
            Eqs.ReplaceAll(with);
            foreach (var name in old) Apo.Forget(name);
            if (!Eqs.Exists(Eq)) Eq = Settings.NoEq;
            solo = null;
            eqChanged = true;
            EqVersion++;
        }

        /// Goes over to other settings. The DAC keeps its own, apart from what a rule or a held key had changed for a while.
        void Use(Settings next, bool startWithWindows, bool peqOn)
        {
            StopListening();
            Hotkeys.Use(next.Hotkeys);
            SetRules(new List<Rule>());   // ends them; the ones there are then start anew
            Settings.LastPeq = next.LastPeq;
            UsePeq(next.LocalPeq, peqOn);
            Settings = next;
            Startup.On = startWithWindows;
            CheckUpdates = next.CheckUpdates;
            around.Watch(next.Rules);
            PickEq(Eqs.Exists(next.DefaultEq) ? next.DefaultEq : Settings.NoEq);
            RunRules();
        }

        public void Dispose()
        {
            look.Dispose();
            updateCheck.Dispose();
            apoCheck.Dispose();
            around.Dispose();
            Listener.Dispose();
            Hotkeys.Dispose();
            Dac.Dispose();
        }
    }

    static class Links
    {
        public const string EqualizerApo = "https://sourceforge.net/projects/equalizerapo/", WebView = "https://developer.microsoft.com/microsoft-edge/webview2/",
            Project = "https://github.com/ZN98/dac-eq-switcher-3";

        public static void Open(string address)
        {
            try { System.Diagnostics.Process.Start(address); }
            catch (System.ComponentModel.Win32Exception ex) { Log.Write("Opening " + address + ": " + ex.Message); }
        }
    }
}
