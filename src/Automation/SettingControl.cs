using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Translates logical settings shared by rules, hotkeys and tray actions. The source matters:
    /// a rule waits its turn, a change by hand is applied at once and may start other rules.
    /// To add a setting, describe it in the DAC's model, and here only if it isn't an ordinary one of the DAC.
    sealed class SettingControl : IRuleTarget, IActionTarget
    {
        readonly DacControl dac;
        readonly AudioSession audio;
        readonly EqPlayback playback;
        readonly Surroundings surroundings;
        readonly Settings settings;
        readonly Action<Action> batch;
        double? previousMask;
        double previousLink;
        bool restoreLink, wasFixed;
        double? restoreTarget;   // the volume to control before a rule turned its output off
        string OutputKey => dac.Model is Dx5 ? "out" : "mask";
        public string VolumeInUse => dac.Model?.VolumeInUse(dac.State) ?? "vol";
        public RuleEngine Engine { get; }
        public event Action<string> Manual;
        public event Action<string> Recall;
        public event Action ModeChanged;
        public string CurrentSnapshot => settings.Snapshots.FirstOrDefault(s =>
            s.Name == settings.Snapshot && LiveSnapshot.Matches(s, dac, audio, playback))?.Name;

        public SettingControl(DacControl dac, AudioSession audio, EqPlayback playback,
            Surroundings surroundings, Settings settings, Action<Action> batch)
        {
            this.dac = dac;
            this.audio = audio;
            this.playback = playback;
            this.surroundings = surroundings;
            this.settings = settings;
            this.batch = batch;
            Engine = new RuleEngine(this);
            special = Special();
        }

        // ------------------------------------------------------------- settings --
        static readonly int[] usualRates = { 44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000 };
        readonly Dictionary<string, Setting> special;

        /// Until a DAC was connected, the page shows the DX1 II.
        static readonly DacModel shown = new Dx1();
        DacModel Model => dac.Model ?? shown;

        /// What the DAC's model says about a setting, or null.
        SettingInfo OfModel(string key) => Model.Settings.FirstOrDefault(s => s.Key == key);

        /// Everything about a setting, by its name in rules and hotkeys.
        public Setting Of(string key) => special.TryGetValue(key, out var known) ? known : Ordinary(key);

        /// Every setting there is with this DAC.
        public IEnumerable<SettingInfo> All => special.Values.Select(s => s.Info).Where(i => i != null)
            .Concat(Model.Settings.Where(s => !special.ContainsKey(s.Key)));

        /// One that is stored in the DAC under the same name. only: a condition for setting it.
        Setting Ordinary(string key, Func<double, bool> only = null)
        {
            Func<object> get = () => dac.State.Has(key) ? (object)dac.State[key] : null;
            return new Setting
            {
                Describe = () => OfModel(key),
                Get = get,
                Known = get,
                Set = (value, rule) => { if (only == null || only((double)value)) Write(key, (double)value, rule); },
                Works = () => dac.Known && get() != null,
                Steps = () => (dac.Model?.StepsThrough(key, dac.State) ?? new double[0]).Cast<object>(),
            };
        }

        /// The ones that are something else than a number in the DAC, or that depend on another setting.
        Dictionary<string, Setting> Special()
        {
            var all = new Dictionary<string, Setting>();
            AddEq(all);
            AddRecalls(all);
            AddSound(all);
            AddOutputs(all);
            foreach (var setting in all.Values)
            {
                setting.Known = setting.Known ?? setting.Get;
                if (setting.Steps == null) setting.Steps = () => setting.OptionsNow.Select(o => o.Key);
            }
            return all;
        }

        void AddEq(Dictionary<string, Setting> all)
        {
            all["eq"] = new Setting
            {
                Describe = () => SettingInfo.List("eq", "EAPO profile", playback.Names().Concat(new[] { EqStore.None }).Select(n => SettingInfo.Option(n, EqStore.Title(n)))),
                Get = () => playback.Selected,
                Set = (value, rule) => { if (rule) playback.Select((string)value); else if (!playback.Local) Select((string)value); },
                Works = () => !playback.Local,
                Steps = () => playback.Names(),
            };
            all["eqOn"] = new Setting
            {
                Describe = () => SettingInfo.Switch("eqOn", playback.Local ? "Local PEQ" : "EAPO EQ"),
                Get = () => playback.On && (playback.Local || playback.Selected != EqStore.None) ? 1.0 : 0.0,
                Set = (value, rule) => { playback.SetOn((double)value == 1); Manual?.Invoke("eqOn"); },
                Works = () => playback.Local ? dac.Known : playback.Selected != EqStore.None,
            };
            all["peq"] = Ordinary("peq", v => playback.Local);
            all["peq"].Works = () => dac.Known && playback.Local && dac.State.Has("peq");
            all["peqRoute"] = Ordinary("peqRoute");
            all["peqRoute"].Works = () => dac.Known && playback.Local && dac.State.Has("peqRoute");
        }

        /// What recalls several settings at once.
        void AddRecalls(Dictionary<string, Setting> all)
        {
            all["snapshot"] = new Setting
            {
                Describe = () => new SettingInfo("snapshot", "Snapshot", settings.Snapshots.Select(s => SettingInfo.Option(s.Name, s.Name))) { Action = "Recall snapshot" },
                Get = () => dac.Known ? CurrentSnapshot ?? "" : null,
                Set = (value, rule) => { if (!rule) Recall?.Invoke((string)value); },
                Works = () => dac.Known && settings.Snapshots.Count > 0,
                Steps = () => settings.Snapshots.Select(s => s.Name),
            };
            all["scene"] = new Setting
            {
                Describe = () => new SettingInfo("scene", "Local scene", Enumerable.Range(1, Model.Scenes).Select(n => SettingInfo.Option((double)n, "C" + n))) { Action = "Recall local scene" },
                Get = () => (double)dac.Scene,
                Set = (value, rule) => { if (!rule) dac.RecallScene((int)(double)value); },
                Works = () => dac.Known,
                Steps = Ordinary("scene").Steps,
            };
        }

        /// What belongs to Windows, or to Windows and the DAC.
        void AddSound(Dictionary<string, Setting> all)
        {
            all["rate"] = new Setting
            {
                Describe = () => SettingInfo.List("rate", "Sample rate", (audio.Formats.Count > 0 ? audio.Formats.Select(f => f.Rate).Distinct() : usualRates)
                    .Select(r => SettingInfo.Option((double)r, (r / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture) + "kHz"))),
                Get = () => audio.Rate > 0 ? (object)(double)audio.Rate : null,
                Known = () => dac.State.Has("rate") ? (object)dac.State["rate"] : null,   // what plays, which isn't always what Windows is set to
                Set = (value, rule) => audio.SetFormat((int)(double)value, audio.Bits),
                Works = () => dac.Known && audio.Rate > 0,
                Allows = rate => audio.Formats.Any(f => f.Bits == audio.Bits && f.Rate == (double)rate),
            };
            all["micMute"] = new Setting
            {
                Describe = () => SettingInfo.Switch("micMute", "Microphone mute"),
                Get = () => { audio.ReadMic(); return audio.MicMuted == true ? 1.0 : 0.0; },
                Known = () => audio.MicMuted.HasValue ? (object)(audio.MicMuted.Value ? 1.0 : 0.0) : null,
                Set = (value, rule) => audio.Mute((double)value == 1),
                Works = () => { audio.ReadMic(); return dac.Known && audio.MicMuted != null; },
            };
            all["micVol"] = new Setting
            {
                Describe = () => SettingInfo.Of("micVol", "Microphone volume", SettingKind.Percent),
                Get = () => { audio.ReadMic(); return (double?)audio.MicVolume; },
                Known = () => (double?)audio.MicVolume,
                Set = (value, rule) => audio.SetLevel((double)value),
                Works = () => { audio.ReadMic(); return dac.Known && audio.MicVolume != null; },
            };
        }

        void AddOutputs(Dictionary<string, Setting> all)
        {
            Func<object, bool> plays = value => dac.State["fixed"] == 0 || ((int)(double)value & Dx1.Headphones) == 0;   // fixed 0 dB leaves headphones out
            all["outs"] = new Setting
            {
                Describe = () => OfModel("outs"),
                Get = () => dac.Known ? (object)dac.State[OutputKey] : null,
                Set = (value, rule) => { if (dac.Known && plays(value)) Write(OutputKey, (double)value, rule); },
                Works = () => dac.Known,
                Allows = plays,
                Steps = Ordinary("outs").Steps,
            };
            all["gain"] = Ordinary("gain");
            all["gain"].Works = () => dac.Known && dac.State.Has("gain") && (!(dac.Model is Dx1) || ((int)dac.State["mask"] & Dx1.Headphones) != 0);
            all["vol"] = Ordinary("vol", v => dac.State["fixed"] == 0);
            all["vol"].Get = all["vol"].Known = () => dac.Volume;   // also while it still fades there
            all["optVol"] = Ordinary("optVol", v => dac.State["fixed"] == 0);
            all["optVol"].Get = all["optVol"].Known = () => dac.State.Has("optVol") ? (object)dac.OpticalVolume : null;
            all["fixed"] = Ordinary("fixed", v => v == 0 || ((int)dac.State["mask"] & (Dx1.LineOut | Dx1.Optical)) != 0);
        }

        public bool Holds(Condition condition, IList<Condition> conditions)
        {
            if (Surroundings.Knows(condition.Type)) return surroundings.Holds(condition, conditions);
            var setting = Of(condition.Type == "out" ? "outs" : condition.Type);
            return condition.Matches(setting.Known(), dac.Model is Dx1, setting.Info?.IsLevel == true);
        }

        public object Get(string key) => Of(key).Get();
        public List<object> Among(string key) => Of(key).Steps().ToList();
        public double Nearest(string key, double value) => Of(key).Info?.Nearest(value) ?? value;
        public void Set(string key, object value) { if (value != null) Of(key).Set(value, true); }
        public void Change(string key, object value) { if (value != null) Of(key).Set(value, false); }

        // ---------------------------------------------------------------- the EQ --
        /// Uses an EAPO profile, chosen by hand.
        public void Select(string name)
        {
            playback.Select(name);
            playback.Apply();
            Manual?.Invoke("eq");
        }

        /// Uses a Local PEQ profile, from 0, chosen by hand.
        public void SelectLocal(int at)
        {
            if (!playback.Local || at < 0 || at >= PeqProfile.Count) return;
            if (playback.On) Write("peq", at + 1); else playback.SelectLocal(at + 1);
        }

        public void TurnEq(bool on) => Change("eqOn", on ? 1.0 : 0.0);

        /// Goes over to the other EQ mode.
        public void UseLocal(bool local, bool on = true)
        {
            if (!playback.Switch(local, on)) return;
            Engine.Again("peq");
            ModeChanged?.Invoke();
        }

        /// The name of the rule that chose the EQ in use, or null: it was chosen by hand.
        public string EqSetBy => dac.Known && !dac.Paused ? Engine.SetBy(playback.Local ? "peq" : "eq")?.Name : null;

        // -------------------------------------------------- settings of the DAC --
        public void Write(string key, double value, bool rule = false)
        {
            if (!dac.Known) return;
            if (key == "optVol" && dac.State["link"] != 0)
            {
                value += dac.State["vol"] - dac.State["optVol"];
                key = "vol";
            }
            if (key == "vol") value = DacControl.Step(value);
            if (rule)
            {
                if (key == "vol") { dac.FadeVolume(value); return; }
                if (key != OutputKey && key != "fixed" && key != "peq" && !dac.State.Has(key)) return;
                bool linked = dac.State["link"] == 1;
                double target = dac.State["target"];
                dac.Set(key, value, true);
                if (key != OutputKey && key != "fixed") return;
                restoreLink |= linked && dac.State["link"] == 0;
                if (dac.State["target"] != target) restoreTarget = restoreTarget ?? target;
                return;
            }
            if (key == "link") restoreLink = false;
            if (key == "target" || key == OutputKey) restoreTarget = null;
            if (key == "fixed" && value == 1)
            {
                previousMask = dac.State["mask"];
                previousLink = dac.State["link"];
            }
            if (key == "fixed" && value == 0 && previousMask == null && dac.State["maskBefore"] > 0)
            {
                // It was turned on before this app was started, or on the DAC, which remembers it too.
                previousMask = dac.State["maskBefore"];
                previousLink = dac.State["linkBefore"];
            }
            if (key == "fixed" && value == 0 && previousMask.HasValue)
            {
                double mask = previousMask.Value;
                previousMask = null;
                batch(() => { dac.Set("fixed", 0); dac.Set("mask", mask); dac.Set("link", previousLink); });
            }
            else dac.Set(key, value);
        }

        public void Observe(bool hardware)
        {
            bool now = dac.State["fixed"] == 1;
            if (hardware && !now) previousMask = null;
            if (wasFixed && !now) Engine.Again("outs", "vol", "optVol");
            wasFixed = now;
        }

        public void Recalled(bool snapshot)
        {
            restoreLink = false;
            restoreTarget = null;
            if (snapshot) previousMask = null;
        }

        public void RestoreOutputs()
        {
            if (Engine.Holds("outs") || Engine.Holds("fixed")) return;
            if (restoreTarget.HasValue)
            {
                double target = restoreTarget.Value;
                restoreTarget = null;
                if (!Engine.Holds("target")) dac.Set("target", target, true);
            }
            if (!restoreLink) return;
            restoreLink = false;
            dac.Set("link", 1, true);
        }
    }
}
