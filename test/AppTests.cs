using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace DacEqSwitcher.Tests
{
    /// The whole app without its window, connected to a simulated DAC and an Equalizer APO folder.
    sealed class TestApp : IDisposable
    {
        public readonly TempFolder Folder = new TempFolder();
        public readonly SimDac Sim = new SimDac();
        public readonly SimDx5 Dx5;   // instead of it
        public readonly FakeSurroundings Around = new FakeSurroundings();
        public readonly FakeAudio Audio = new FakeAudio();
        public readonly FakeKeyboard Keyboard = new FakeKeyboard();
        public readonly Loop Loop;
        public readonly App App;

        public TestApp(Loop loop, bool start = true, bool dx5 = false)
        {
            Loop = loop;
            string config = Folder["config"];
            Directory.CreateDirectory(config);
            File.WriteAllText(Path.Combine(config, "config.txt"), "Include: daceqswitcher_active.txt\r\n");
            File.WriteAllText(ActiveFile, "");
            AppInfo.DataFolder = Folder["data"];
            if (dx5) Dx5 = new SimDx5();
            App = new App((out DacModel model) => dx5 ? SimDx5.Open(Dx5, out model) : SimDac.Open(Sim, out model), new EqualizerApo(config), Around, Audio, Keyboard, user: new TestUser());
            loop.Busy = () => !App.Dac.Idle;
            App.Settings.StoreLocalPeq(false);   // most of what is checked is about Equalizer APO
            if (!start) return;
            App.Start();
            loop.Until(() => App.Dac.Known && (dx5 || App.Dac.State.Has("k2")));
            Settle();
        }

        public string ActiveFile => Path.Combine(Folder["config"], "daceqswitcher_active.txt");
        public string SyncedFolder(string eq) => Path.Combine(Folder["config"], "DAC EQ Switcher 3", eq);
        public string Active => File.ReadAllText(ActiveFile);
        public void Settle() => Loop.For(700);

        public Rule Rule(string name, string when, object value, params object[] actions)
        {
            var rule = new Rule { Name = name, When = { new Condition { Type = when, Value = value } } };
            for (int i = 0; i < actions.Length; i += 2) rule.Do.Add(new RuleAction { Type = (string)actions[i], Value = actions[i + 1] is int n ? (double)n : actions[i + 1] });
            return rule;
        }

        public void AddEq(string name, double gain)
        {
            var eq = new Eq { Preamp = -gain };
            eq.Tabs.Add(new EqTab { Filters = { new EqFilter { Gain = gain } } });
            App.Profiles.Save(name, eq);
        }

        public void Dispose()
        {
            App.Dispose();
            Loop.Busy = null;
            Check.Same("", string.Join(", ", Sim.Mistakes.Concat(Dx5?.Mistakes ?? new List<string>())), "nothing wrong was sent to the DAC");
            Folder.Dispose();
        }
    }

    static class AppTests
    {
        public static void Run(Loop loop)
        {
            Settings(loop);
            VolumeAndOutputs(loop);
            Dragging(loop);
            Leftovers(loop);
            Scenes(loop);
            Rules(loop);
            Hotkeys(loop);
            NewFirmware(loop);
            FirmwareUpdates(loop);
            Resets(loop);
            Backups(loop);
            MinimumSteps(loop);
            Balance(loop);
            FactoryReset(loop);
            LocalPeqs(loop);
            LocalPeqProfiles(loop);
            Snapshots(loop);
            SnapshotsAndRules(loop);
            RuleChanges(loop);
            LastChange(loop);
            RuleVolumes(loop);
            FixedLevel(loop);
            Loops();
            TrayMenu(loop);
            Notifications(loop);
            Closing(loop);
            Waiting(loop);
            Spectra(loop);
            AtOnce(loop);
            BigFiles(loop);
            Eqs(loop);
            Reconnecting(loop);
            FromVersion2(loop);
        }

        /// One of them by itself, while working on it.
        public static void Only(Loop loop, string name) => typeof(AppTests).GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { loop });

        static void Settings(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var s = t.App.Dac.State;
                Check.That(t.App.Dac.Known, "connects");
                Check.Same("DX1 II", t.App.Audio.Model, "model");
                Check.Same("16.07.23.07", t.App.Settings.Firmware, "firmware version");
                Check.Same(-34.0, s["vol"], "volume of the output in use");
                Check.Same(1.0, s["standby"], "standby after 5 minutes");
                Check.Same(1.0, s["remote"], "remote on");
                Check.Same(3.0, s["k2"], "double press");
                Check.Same(127.0, s["cycOutput"], "outputs to cycle through");

                var every = new[] { "filter:0", "gain:1", "bright:2", "optMode:1", "off:4", "show:1", "arrow:1", "rmute:1", "input:1", "remote:0", "standby:3", "k1:6", "k2:14",
                    "cycOutput:5", "cycFixed:1", "cycRoute:6", "cycFilter:128", "cycEq:3", "cycScene:3", "optVol:-20", "mute:1", "mask:6", "target:1", "link:1" };
                foreach (var one in every)
                {
                    var kv = one.Split(':');
                    t.App.Actions.Write(kv[0], double.Parse(kv[1]));
                }
                t.Settle();
                foreach (var one in every) Check.Same(double.Parse(one.Split(':')[1]), s[one.Split(':')[0]], one + " stays after the DAC confirmed it");
                Check.Same(4u, t.Sim[0x7900], "standby never");
                Check.Same(14u << 16, t.Sim[0x8200], "single press");
                Check.Same(1u, t.Sim[0x8102], "remote locked");
                Check.Same(2u, t.Sim[0x810F], "the remote's mute key: play/pause on USB, mute on optical");
                Check.Same(128u, t.Sim.CycleFrame(5), "filters to cycle through");
                Check.Same(3u, t.Sim.OutputFrame(7), "mutes both outputs");

                t.Sim.TurnedTo(0x7500, 0);
                t.Settle();
                Check.Same(0.0, s["gain"], "a change on the DAC arrives");
                t.App.Actions.Write("power", 0);
                t.Settle();
                Check.Same(2u, t.Sim[0x7100], "standby");
            }
        }

        static void VolumeAndOutputs(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var s = t.App.Dac.State;
                for (int db = -34; db >= -60; db--) t.App.Actions.Write("vol", db);
                t.Settle();
                Check.Same(-60.0, s["vol"], "the last of many quick changes counts");
                Check.Near(-60, t.Sim.Decibels(4), 0.01, "line out volume on the DAC");
                Check.Near(-40, t.Sim.Decibels(3), 0.01, "headphone volume is left alone");
                t.App.Actions.Write("mask", 2);
                t.Settle();
                Check.Same(-40.0, s["vol"], "headphones have a volume of their own");
                t.App.Actions.Write("vol", -5.3);
                Check.Same(-5.5, s["vol"], "half dB steps above -10");

                t.App.Actions.Write("mask", 7);
                t.App.Actions.Write("link", 1);
                double difference = s["vol"] - s["optVol"];
                t.App.Actions.Write("optVol", -50);
                Check.Near(difference, s["vol"] - s["optVol"], 1.01, "linked volumes move together");
                t.Settle();
                Check.Near(-50, t.Sim.Decibels(6), 1.01, "linked optical volume on the DAC");

                t.App.Actions.Write("fixed", 1);
                Check.Same("5 0", s["mask"] + " " + s["link"], "fixed 0 dB leaves headphones out");
                t.App.Actions.Write("fixed", 0);
                Check.Same("7 1", s["mask"] + " " + s["link"], "and brings them back");
                t.App.Actions.Write("mask", 2);
                Check.Same(0.0, s["link"], "nothing to link with one output");
            }
        }

        /// Things that used to go wrong or say something else than what was so.
        static void Leftovers(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.Sim.TurnedOutputTo(2, 1 | 4 | 8);
                t.Settle();
                t.App.Actions.Write("fixed", 0);
                Check.Same(5.0, t.App.Dac.State["mask"], "fixed 0 dB from before the start: off leaves the outputs as they are");
                t.App.Actions.Write("mask", 7);
                t.App.Actions.Write("fixed", 1);
                t.App.Actions.Write("fixed", 0);
                Check.Same(7.0, t.App.Dac.State["mask"], "turned on here: headphones come back");

                var part = t.Rule("Any", "out", 2.0, "bright", 0);
                part.When[0].Includes = true;
                Func<bool> live = () => t.App.Rules.Live.Count == 1;
                t.App.Rules.Replace(new List<Rule> { Rule.FromJson(part.ToJson()) });
                Check.That(live(), "headphones are among the outputs");
                t.App.Actions.Write("mask", 5);
                Check.That(!live(), "and now they aren't");
                t.App.Rules.Replace(new List<Rule> { t.Rule("Only", "out", 1.0, "bright", 0) });
                Check.That(!live(), "is: nothing else plays");

                t.AddEq("Rock", 3);
                t.AddEq("Pop", 2);
                t.App.Actions.Select("Pop");
                Check.Same(1.0, t.App.Actions.Get("eqOn"), "an EQ is on");
                t.App.Menu.Replace(new List<MenuEntry> { new MenuEntry { Name = "EAPO profile Rock", Do = { new QuickAction { Type = "eq", How = How.Set, Value = "Rock" } } }, new MenuEntry { Name = "Hard Rock", Do = { new QuickAction { Type = "eq", How = How.Set, Value = "Rock" } } } });
                t.App.Rules.Replace(new List<Rule> { t.Rule("Waits", "eq", "Rock", "bright", 0), t.Rule("Sets", "lock", 1.0, "eq", "Rock"), t.Rule("Other", "lock", 1.0, "eq", "Pop") });
                t.App.Profiles.Rename("Rock", "Metal");
                Check.Same("EAPO profile Metal, Hard Rock", string.Join(", ", t.App.Settings.TrayMenu.Select(e => e.Name)), "only a name the app gave follows");
                Check.Same("Metal Metal", t.App.Settings.Rules[0].When[0].Value + " " + t.App.Settings.Rules[1].Do[0].Value, "rules follow");
                t.App.Profiles.Delete("Metal");
                t.App.Actions.Select("No EQ");
                Check.Same("False False True 0", string.Join(" ", t.App.Settings.Rules.Select(r => r.On)) + " " + t.App.Rules.Live.Count, "deleted: rules with it are off");
                Check.Same(0.0, t.App.Actions.Get("eqOn"), "no EQ isn't one that is on");

                var told = new List<string>();
                t.App.Notifications.Notice += (title, text) => told.Add(title);
                var unnamed = new List<Rule> { t.Rule(null, "lock", 1.0, "eq", "Pop"), t.Rule(null, "lock", 1.0, "eq", "Pop"), t.Rule(null, "lock", 1.0, "bright", 1) };
                Rule.GiveNames(unnamed);
                Check.Same("Pop, Pop (2), Rule 1", string.Join(", ", unnamed.Select(r => r.Name)), "rules from version 2 get names");

                t.App.Dac.RecallScene(2);
                t.Settle();
                foreach (int expected in new[] { 2, 0 })
                {
                    t.Sim.Unplugged = true;
                    t.App.Dac.Look();
                    loop.Until(() => !t.App.Dac.Connected);
                    t.Sim.Unplugged = false;
                    if (expected == 0) t.Sim.TurnedTo(0x7300, 6);   // changed meanwhile
                    t.App.Dac.Look();
                    loop.Until(() => t.App.Dac.Known);
                    t.Settle();
                    Check.Same(expected, t.App.Dac.Scene, "the scene is known again if nothing changed");
                }
            }
            using (var t = new TestApp(loop))
            {
                t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "peq", 2) });
                t.Around.True.Add("lock");
                t.App.RunRules();
                t.App.Actions.UseLocal(true);
                t.Settle();
                Check.Same(2u, t.Sim.Peq, "a rule that runs already sets its PEQ as soon as that is used");
            }
            using (var t = new TestApp(loop))
            {
                t.App.Rules.Replace(new List<Rule> { t.Rule("Loud", "scene", 2.0, "gain", 1, "filter", 6) });
                t.App.Dac.RecallScene(2);
                t.Settle();
                Check.Same("1 2 1 6", t.App.Rules.Live.Count + " " + t.App.Dac.Scene + " " + t.App.Dac.State["gain"] + " " + t.App.Dac.State["filter"], "a rule that waits for a scene does not end itself");
                t.App.Actions.Write("filter", 3);
                Check.Same("0 0", t.App.Rules.Live.Count + " " + t.App.Dac.Scene, "a change by hand still ends the scene");
                t.App.Rules.Replace(new List<Rule>());

                t.App.Actions.Write("mask", 4);
                t.App.Actions.Write("fixed", 1);
                t.App.Actions.Change("outs", 2.0);
                t.App.Actions.Set("outs", 6.0);
                Check.Same(4.0, t.App.Dac.State["mask"], "with fixed 0 dB nothing turns on line out in place of headphones");
                new QuickAction { Type = "outs", How = How.Next, Among = new List<object> { 4.0, 2.0, 5.0 } }.Run(t.App.Actions);
                Check.Same(5.0, t.App.Dac.State["mask"], "stepping goes on to the next one that can be set");
                t.App.Actions.Write("fixed", 0);
                t.App.Actions.Write("mask", 5);
                t.App.Actions.Write("link", 1);
                double apart = t.App.Dac.State["vol"] - t.App.Dac.State["optVol"];
                t.App.Actions.Set("optVol", -50.0);
                t.Settle();
                Check.Same("-50 " + apart, t.App.Dac.State["optVol"] + " " + (t.App.Dac.State["vol"] - t.App.Dac.State["optVol"]), "a rule moves linked volumes together");
                Check.Near(-50, t.Sim.Decibels(6), 0.01, "on the DAC too");

                t.App.Actions.Select("No EQ");
                t.AddEq("Rock", 3);
                t.Sim.Unplugged = true;
                t.App.Dac.Look();
                loop.Until(() => !t.App.Dac.Connected);
                t.App.Actions.UseLocal(true);
                t.App.Actions.Change("eq", "Rock");
                Check.Same("No EQ", t.App.Settings.DefaultEq, "a hotkey does not change the profile while it is not used");
                t.Sim.Unplugged = false;
                t.App.Dac.Look();
                loop.Until(() => t.App.Dac.Known);
                t.Settle();
                Check.Same(1u, t.Sim.Peq, "Local PEQ chosen without the DAC turns on when it is there");
            }
            if (System.Environment.OSVersion.Platform == System.PlatformID.Win32NT)
                using (var real = new Surroundings())
                {
                    var idle = new Condition { Type = "idle", Value = 1.0 };
                    real.Playing = () => true;
                    real.Watch(new List<Rule> { new Rule { Name = "Away", When = { idle } } });
                    real.Look();
                    Check.That(real.NextLook() > 0 && !real.Holds(idle, new[] { idle }), "being away can be asked for, and playing counts as using the PC");
                }
            var night = new List<object> { "22:00", "07:00" };
            var saturday = new DateTime(2026, 12, 26);
            const int Friday = 1 << 4;
            Check.Same("True False True", string.Join(" ", Surroundings.OnDay(Friday, night, saturday.AddHours(3)), Surroundings.OnDay(Friday, night, saturday.AddHours(8)), Surroundings.OnDay(Friday, night, saturday.AddHours(-1))), "a night belongs to the day it began on");
            Check.That(!Surroundings.OnDay(Friday, null, saturday.AddHours(3)), "without a time it is the day itself");
        }

        /// A volume that is dragged goes to where it is let go, also if the DAC is still busy with where it was before.
        static void Dragging(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.Sim.SlowMs = 50;
                for (int db = -60; db <= -21; db++) { t.App.Actions.Write("vol", db); loop.For(16); }
                var shown = new List<double>();
                t.App.Changed += () => { if (shown.LastOrDefault() != t.App.Dac.State["vol"]) shown.Add(t.App.Dac.State["vol"]); };
                loop.For(3000);
                Check.Same("", string.Join(" ", shown.Where(v => v != -21)), "the volume stays where it was let go");
                Check.Near(-21, t.Sim.Decibels(4), 0.01, "and the DAC gets there");
                t.Sim.SlowMs = 0;
                t.Sim.TurnedOutputTo(4, 500);
                t.Settle();
                Check.Near(-49, t.App.Dac.State["vol"], 0.01, "its knob still counts afterwards");
            }
        }

        static void Scenes(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.App.Dac.RecallScene(2);
                t.Settle();
                t.Settle();
                Check.Same("2 2", t.App.Dac.State["mask"] + " " + t.App.Dac.Scene, "recalls C2");
                t.App.Actions.Write("vol", -50);
                Check.Same(2, t.App.Dac.Scene, "a volume doesn't end a scene");
                t.App.Actions.Write("gain", 1);
                Check.Same(0, t.App.Dac.Scene, "another setting does");
                t.Settle();

                t.App.Actions.Write("filter", 7);
                t.App.Dac.SaveScene(3);   // right after a change, which has to be in it
                Check.Same("3 -50 0", t.App.Dac.Scene + " " + t.App.Dac.State["vol"] + " " + t.App.Dac.State["mute"], "saving changes nothing that is heard");
                t.Settle();
                Check.Same(0u, t.Sim.OutputFrame(7), "and doesn't mute");
                t.App.Actions.Write("filter", 1);
                t.App.Actions.Write("mask", 1);
                t.Settle();
                t.App.Dac.RecallScene(3);
                t.Settle();
                t.Settle();
                Check.Same("2 1 7 -50", string.Join(" ", new[] { "mask", "gain", "filter", "vol" }.Select(k => t.App.Dac.State[k])), "C3 has the settings it was saved with");
            }
        }

        static void Rules(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.AddEq("Speakers", 3);
                t.AddEq("Headphones", 6);
                t.App.Actions.Select("Speakers");
                Check.That(t.Active.Contains("Gain 3 dB"), "the EQ to use when no rule sets one");

                t.App.Rules.Replace(new List<Rule>
                {
                    t.Rule("Game", "run", "cs2.exe", "outs", 2, "vol", -30, "gain", 1, "eq", "Headphones"),
                    t.Rule("On headphones", "out", 2.0, "eq", "Speakers", "bright", 0),
                });
                Check.Same(0, t.App.Rules.Live.Count, "nothing matches yet");
                t.Around.True.Add("cs2.exe");
                t.App.RunRules();
                Check.Same("Game, On headphones", string.Join(", ", t.App.Rules.Live.Select(r => r.Name)), "a rule sets off another");
                Check.Same("Headphones", t.App.Playback.Selected, "the higher rule wins");
                Check.That(t.App.Rules.Overridden(t.App.Settings.Rules[1], "eq") && !t.App.Rules.Overridden(t.App.Settings.Rules[1], "bright"), "what the higher rule overrides");
                loop.Until(() => t.App.Dac.State["vol"] == -30);
                t.Settle();
                Check.Same("2 -30 1 0", string.Join(" ", new[] { "mask", "vol", "gain", "bright" }.Select(k => t.App.Dac.State[k])), "sets the DAC");
                Check.Near(-30, t.Sim.Decibels(3), 0.01, "volume on the DAC after fading");

                t.App.Actions.Select("Speakers");
                Check.Same("Speakers", t.App.Playback.Selected, "an EQ chosen by hand counts while the rule goes on");
                t.App.Actions.Write("gain", 0);
                t.Settle();
                t.Around.True.Clear();
                t.App.RunRules();
                t.Settle();
                Check.Same("1 -34 0 1", string.Join(" ", new[] { "mask", "vol", "gain", "bright" }.Select(k => t.App.Dac.State[k])), "goes back when the rules end");
                Check.Near(-40, t.Sim.Decibels(3), 0.01, "the headphone volume went back too");
                Check.Same("Speakers", t.App.Playback.Selected, "and so does the EQ");

                var keep = t.Rule("Stay", "run", "a.exe", "eq", "Headphones", "bright", 2);
                keep.Keep = true;
                t.App.Rules.Replace(new List<Rule> { keep });
                t.Around.True.Add("a.exe");
                t.App.RunRules();
                t.Around.True.Clear();
                t.App.RunRules();
                Check.Same("Headphones 2 Headphones", t.App.Playback.Selected + " " + t.App.Dac.State["bright"] + " " + t.App.Settings.DefaultEq, "a rule that leaves its settings");

                t.App.Profiles.Rename("Headphones", "HD 600");
                Check.Same("HD 600 HD 600", t.App.Settings.Rules[0].Do[0].Value + " " + t.App.Playback.Selected, "rules follow a renamed EQ");
                t.App.Profiles.Delete("HD 600");
                Check.Same(" No EQ False", t.App.Settings.Rules[0].Do[0].Value + " " + t.App.Playback.Selected + " " + t.App.Settings.Rules[0].On, "and are off without it");

                t.App.Rules.Replace(new List<Rule> { t.Rule("All sorts", "lock", 1.0, "k1", 3, "off", 0, "standby", 2, "target", 1, "link", 1, "outs", 5) });
                string before = string.Join(" ", new[] { "k1", "off", "standby", "target", "link", "mask" }.Select(k => t.App.Dac.State[k]));
                t.Around.True.Add("lock");
                t.App.RunRules();
                Check.That(Rule.FromJson(t.Rule("No", "lock", 1.0, "scene", 1).ToJson()) == null && Rule.FromJson(t.Rule("No", "lock", 1.0, "snapshot", "A").ToJson()) == null, "scenes and snapshots are only for the user");
                t.Settle();
                Check.Same("3 0 2 1 1 5", string.Join(" ", new[] { "k1", "off", "standby", "target", "link", "mask" }.Select(k => t.App.Dac.State[k])), "any setting of the DAC");
                t.Around.True.Clear();
                t.App.RunRules();
                t.Settle();
                Check.Same(before, string.Join(" ", new[] { "k1", "off", "standby", "target", "link", "mask" }.Select(k => t.App.Dac.State[k])), "and back");

                t.App.Rules.Replace(new List<Rule> { t.Rule("Mute", "lock", 1.0, "micMute", 1, "mute", 1) });
                t.Around.True.Add("lock");
                t.App.RunRules();
                Check.That(t.Audio.Muted && t.App.Dac.State["mute"] == 1, "mutes the microphone and the DAC");
                t.App.Rules.Replace(new List<Rule>());
                Check.That(!t.Audio.Muted && t.App.Dac.State["mute"] == 0, "a deleted rule ends");
            }
        }

        static QuickAction Act(string type, How how, object value = null, params object[] among) => new QuickAction
        {
            Type = type, How = how, Value = value is int n ? (double)n : value, Among = among.Length == 0 ? null : among.Select(v => v is int i ? (object)(double)i : v).ToList(),
        };

        static void Hotkeys(Loop loop)
        {
            const int A = 'A', F13 = 0x7C, CtrlAlt = Keys.Ctrl | Keys.Alt;
            using (var t = new TestApp(loop))
            {
                foreach (var name in new[] { "One", "Two", "Three" }) t.AddEq(name, 3);
                Action<int, int, QuickAction[]> assign = (modifiers, key, actions) => t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Modifiers = modifiers, Key = key, Do = actions.ToList() } });
                var dac = t.App.Dac;

                assign(CtrlAlt, A, new[] { Act("mute", How.Toggle) });
                t.Keyboard.Press(Keys.Ctrl, A);
                Check.Same(0.0, dac.State["mute"], "other modifiers are another key");
                t.Keyboard.Press(CtrlAlt, A);
                Check.Same(1.0, dac.State["mute"], "toggle");
                t.Keyboard.Press(CtrlAlt, A);
                Check.Same(0.0, dac.State["mute"], "and back");

                t.App.Actions.Write("mask", 1);
                assign(0, F13, new[] { Act("eq", How.Next), Act("vol", How.Set, -50), Act("outs", How.Set, 2) });
                t.Keyboard.Press(0, F13);
                Check.Same("One 2 -50", t.App.Playback.Selected + " " + dac.State["mask"] + " " + dac.State["volHp"], "several at once: the output first, then its volume");
                t.Keyboard.Press(0, F13);
                Check.Same("Three", t.App.Playback.Selected, "the next EQ");
                t.Keyboard.Press(0, F13);
                t.Keyboard.Press(0, F13);
                Check.Same("One", t.App.Playback.Selected, "and after the last the first");

                assign(0, F13, new[] { Act("filter", How.Previous, null, 1, 4, 6), Act("eq", How.Next, null, "One", "No EQ") });
                t.App.Actions.Write("filter", 4);
                t.Keyboard.Press(0, F13);
                t.Keyboard.Press(0, F13);
                Check.Same("6 One", dac.State["filter"] + " " + t.App.Playback.Selected, "only the chosen ones, backwards");
                t.App.Profiles.Rename("One", "Uno");
                Check.Same("Uno", t.App.Settings.Hotkeys[0].Do[1].Among[0], "a renamed EQ");
                t.App.Profiles.Delete("Uno");
                Check.Same(1, t.App.Settings.Hotkeys[0].Do[1].Among.Count, "a deleted EQ");

                assign(0, F13, new[] { Act("scene", How.Next), Act("filter", How.Next), Act("outs", How.Next) });
                t.App.Actions.Write("cycScene", 5);
                t.App.Actions.Write("cycFilter", 0x81);
                t.App.Actions.Write("cycOutput", 0x14);
                Check.Same("1 3|0 7|4 5", string.Join("|", new[] { "scene", "filter", "outs" }.Select(k => string.Join(" ", t.App.Actions.Among(k)))), "the same as the DAC's own knob goes through");
                assign(0, F13, new[] { Act("outs", How.Next) });
                t.App.Actions.Write("mask", 4);
                t.Keyboard.Press(0, F13);
                Check.Same(5.0, dac.State["mask"], "follows it");
                t.App.Actions.Write("cycOutput", 3);
                t.Keyboard.Press(0, F13);
                Check.Same(1.0, dac.State["mask"], "also when it changes");
                t.App.Actions.Write("mask", 2);

                t.App.Actions.Write("vol", -13);
                assign(CtrlAlt, A, new[] { Act("vol", How.Up, 2), Act("mute", How.Toggle) });
                t.Keyboard.Press(CtrlAlt, A, true);
                t.Keyboard.Press(CtrlAlt, A);
                t.Keyboard.Press(CtrlAlt, A);
                Check.Same("-7 1", dac.State["vol"] + " " + dac.State["mute"], "held: the volume goes on, the rest happens once");
                t.Keyboard.ReleaseAndWait(loop);
                t.Keyboard.Press(CtrlAlt, A);
                Check.Same(0.0, dac.State["mute"], "pressed again");
                t.App.Actions.Write("vol", -30);
                assign(CtrlAlt, A, new[] { Act("vol", How.Down, 0.5) });
                t.Keyboard.Press(CtrlAlt, A);
                Check.Same(-31.0, dac.State["vol"], "a step that the DAC doesn't have becomes the next it has");

                assign(0, F13, new[] { Act("mute", How.Hold, 1), Act("vol", How.Hold, -60), Act("eq", How.Hold, "Two") });
                string before = dac.State["mute"] + " " + dac.State["vol"] + " " + t.App.Playback.Selected;
                t.Keyboard.Press(0, F13, true);
                loop.For(100);
                Check.Same("1 -60 Two", dac.State["mute"] + " " + dac.State["vol"] + " " + t.App.Playback.Selected, "while held");
                t.App.Actions.Write("vol", -45);
                t.Keyboard.ReleaseAndWait(loop);
                Check.Same(before.Replace("-31", "-45"), dac.State["mute"] + " " + dac.State["vol"] + " " + t.App.Playback.Selected, "let go: back, except what was changed meanwhile");

                t.App.Paused = true;
                Check.Same(0, t.Keyboard.Count, "paused: no hotkeys");
                t.App.Hotkeys.Recording = true;
                t.App.Hotkeys.Recording = false;
                Check.Same(0, t.Keyboard.Count, "also not after choosing keys");
                t.App.Paused = false;
                Check.That(t.Keyboard.Count > 0 && loop.Until(() => dac.Known), "and back");
                t.Settle();

                Check.Same(null, t.App.Hotkeys.Problem(new Hotkey { Key = F13 }, new Hotkey[0]), "its own key");
                Check.Same("Add Ctrl, Alt or Win", t.App.Hotkeys.Problem(new Hotkey { Key = A, Modifiers = Keys.Shift }, new Hotkey[0]), "a letter is for typing");
                Check.Same("Already used by another hotkey", t.App.Hotkeys.Problem(new Hotkey { Key = F13 }, t.App.Settings.Hotkeys), "used here");
                t.Keyboard.Taken.Add('B');
                Check.Same("Used by Windows or another program", t.App.Hotkeys.Problem(new Hotkey { Key = 'B', Modifiers = CtrlAlt }, new Hotkey[0]), "used elsewhere");
                assign(CtrlAlt, 'B', new[] { Act("mute", How.Toggle) });
                Check.That(t.App.Hotkeys.Refused(t.App.Settings.Hotkeys[0]), "which also shows later");

                assign(0, F13, new[] { Act("mute", How.Toggle) });
                t.App.Hotkeys.Recording = true;
                Check.Same(0, t.Keyboard.Count, "nothing works while keys are chosen");
                t.App.Hotkeys.Recording = false;
                Check.Same(1, t.Keyboard.Count, "and then again");
                t.App.Settings.Hotkeys[0].Do.Add(Act("filter", How.Next, null, 1, 2));
                string stored = Json.Write(t.App.Settings.Hotkeys[0].ToJson());
                Check.Same(stored, Json.Write(Hotkey.FromJson((Obj)Json.Parse(stored)).ToJson()), "stored and read");
                Check.Same("Ctrl Shift Page Up", string.Join(" ", Keys.Names(Keys.Ctrl | Keys.Shift, 0x21)), "names");
                t.App.HotkeyList.Replace(new List<Hotkey>());
            }
        }

        static void Resets(Loop loop)
        {
            foreach (bool all in new[] { false, true })
                using (var t = new TestApp(loop))
                {
                    string kind = all ? "everything" : "settings only";
                    t.AddEq("Rock", 3);
                    t.AddEq("Pop", 2);
                    t.App.Actions.Select("Pop");
                    t.App.Actions.Write("bright", 1);
                    t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "eq", "Rock", "mute", 1, "bright", 0) });
                    t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 112, On = true, Do = { new QuickAction { Type = "mute", How = How.Toggle } } } });
                    t.App.Menu.Replace(new List<MenuEntry>());
                    t.App.Notifications.TurnOn(true);
                    t.App.Notifications.About(Notices.Rules, true);
                    t.App.Updates.CheckRegularly(false);
                    t.Around.True.Add("lock");
                    t.App.RunRules();
                    t.Settle();
                    Check.Same(1.0, t.App.Dac.State["mute"], "the rule runs");

                    t.App.Transfer.Reset(all);
                    t.Settle();
                    var s = t.App.Settings;
                    Check.That(!s.Notify && s.NotifyAbout.Count == 0 && s.CheckUpdates && s.LocalPeq && s.EqOn && s.TrayMenu.Count == MenuEntry.AtFirst.Count, kind + ": settings are as at first");
                    Check.Same(0u, t.Sim.Peq, kind + ": Local PEQ is chosen, but not turned on");
                    Check.Same("DX1 II", s.Model, kind + ": the DAC is still known");
                    Check.Same(all ? 0 : 1, s.Rules.Count, kind + ": rules");
                    Check.Same(all ? 0 : 1, s.Hotkeys.Count, kind + ": hotkeys");
                    Check.Same(all ? 0 : 1, t.Keyboard.Count, kind + ": keys in use");
                    Check.Same(all ? 0 : 2, t.App.Eqs.Names().Count, kind + ": EQs");
                    Check.Same(all ? DacEqSwitcher.EqStore.None : "Rock", t.App.Playback.Selected, kind + ": EQ in use");
                    Check.Same(all ? 0.0 : 1.0, t.App.Dac.State["mute"], kind + ": what the rule changed on the DAC");
                    Check.Same(all ? 1.0 : 0.0, t.App.Dac.State["bright"], kind + ": and its brightness");
                    Check.That(!t.Active.Contains("Filter"), kind + ": Equalizer APO is off");

                    var stored = DacEqSwitcher.Settings.Load(Path.Combine(AppInfo.DataFolder, "settings.json"));
                    Check.That(stored.Rules.Count == s.Rules.Count && stored.CheckUpdates && !stored.Notify, kind + ": it is stored");
                    t.AddEq("New", 1);
                    Check.That(t.App.Eqs.Exists("New"), kind + ": a new EQ can be made");
                    t.Around.True.Clear();
                    t.App.RunRules();
                    Check.Same(all ? DacEqSwitcher.EqStore.None : "Pop", t.App.Playback.Selected, kind + ": EQ when no rule sets one");
                }

            using (var t = new TestApp(loop))
            {
                t.AddEq("Rock", 3);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "eq", "Rock") });
                var before = RecycleBin.Put;
                RecycleBin.Put = folder => throw new IOException("in use");
                bool failed = false;
                try { t.App.Transfer.Reset(true); }
                catch (IOException) { failed = true; }
                RecycleBin.Put = before;
                Check.That(failed && t.App.Settings.Rules.Count == 1 && t.App.Eqs.Exists("Rock"), "nothing is deleted if the EQs can't be");
            }
        }

        static void Backups(Loop loop)
        {
            using (var away = new TempFolder())
            {
                string file = away["Backup.zip"], rules;
                using (var t = new TestApp(loop))
                {
                    t.AddEq("Rock", 3);
                    t.AddEq("Ünïcode & co", 2);
                    string files = Path.Combine(AppInfo.DataFolder, "EQ profiles", "Room files");
                    t.AddEq("Room", 1);
                    Directory.CreateDirectory(files);
                    File.WriteAllText(Path.Combine(files, "a.wav"), "sound");
                    t.App.Actions.Select("Rock");
                    t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "eq", "Room", "mute", 1) });
                    t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 112, On = true, Do = { new QuickAction { Type = "mute", How = How.Toggle } } } });
                    t.App.Menu.Replace(new List<MenuEntry>());
                    t.App.Notifications.About(Notices.Hotkeys, true);
                    t.App.Updates.CheckRegularly(false);
                    rules = string.Join("", t.App.Settings.Rules.Select(r => Json.Write(r.ToJson())));
                    t.App.Transfer.Save(file);
                    t.App.Transfer.Save(file);
                    Check.Same(1, Directory.GetFiles(away.Path).Length, "a backup can replace an older one");
                }

                // on another PC, with other things
                using (var t = new TestApp(loop))
                {
                    t.AddEq("Rock", -5);
                    t.AddEq("Other", 4);
                    t.App.Actions.Select("Rock");
                    t.App.Rules.Replace(new List<Rule> { t.Rule("Dark", "full", 1.0, "bright", 0) });
                    double bright = t.App.Dac.State["bright"];
                    t.Around.True.Add("full");
                    t.App.RunRules();
                    t.App.Settings.StoreApoSetup("this PC");
                    t.App.Actions.UseLocal(true);
                    t.Settle();
                    t.App.Transfer.Restore(file);
                    t.Settle();
                    var s = t.App.Settings;
                    Check.Same("Rock, Room, Ünïcode & co", string.Join(", ", t.App.Eqs.Names()), "restored EQs");
                    Check.Same("sound", File.ReadAllText(Path.Combine(AppInfo.DataFolder, "EQ profiles", "Room files", "a.wav")), "with their files");
                    Check.Same(3.0, t.App.Playback.Load("Rock").Tabs[0].Filters[0].Gain, "an EQ with the same name is the one of the backup");
                    Check.That(t.Active.Contains("Gain 3 dB"), "and plays at once");
                    Check.Same(rules, string.Join("", s.Rules.Select(r => Json.Write(r.ToJson()))), "restored rules");
                    Check.That(s.Hotkeys.Count == 1 && t.Keyboard.Count == 1, "restored hotkeys work");
                    Check.That(s.TrayMenu.Count == 0 && !s.CheckUpdates && s.NotifyAbout.Contains(Notices.Hotkeys) && !s.LocalPeq, "restored settings");
                    Check.Same("this PC", s.ApoSetup, "what belongs to this PC stays");
                    Check.Same(bright, t.App.Dac.State["bright"], "what a rule had changed before goes back");
                    t.Around.True.Add("lock");
                    t.App.RunRules();
                    t.Settle();
                    Check.That(t.App.Playback.Selected == "Room" && t.App.Dac.State["mute"] == 1, "a restored rule runs");

                    // files that can't be used change nothing
                    string before = File.ReadAllText(Path.Combine(AppInfo.DataFolder, "settings.json"));
                    File.WriteAllBytes(away["Broken.zip"], File.ReadAllBytes(file).Take(300).ToArray());
                    away.Write("Text.zip", "hello");
                    Zip(away["Other.zip"], "readme.txt", "hello");
                    Zip(away["Newer.zip"], "settings.json", "{\"backup\":99}");
                    Zip(away["Bad.zip"], "settings.json", "{\"backup\":1}", "EQ profiles/../../evil.txt", "x");
                    foreach (var name in new[] { "Broken", "Text", "Other", "Newer", "Bad", "Missing" })
                    {
                        string problem = null;
                        try { t.App.Transfer.Restore(away[name + ".zip"], true); }
                        catch (IOException ex) { problem = ex.Message; }
                        Check.Same(name == "Missing" ? problem : name == "Newer" ? "This backup needs a newer version of DAC Control" : name + ".zip is not a working backup of DAC Control", problem, name + " is refused");
                        Check.That(problem != null && t.App.Eqs.Names().Count == 3 && File.ReadAllText(Path.Combine(AppInfo.DataFolder, "settings.json")) == before, name + ": nothing changes");
                    }
                    Check.That(!File.Exists(Path.Combine(AppInfo.DataFolder, "evil.txt")) && !Directory.Exists(Path.Combine(AppInfo.DataFolder, "EQ profiles.new")), "and nothing is left behind");
                }
            }
        }

        static void Zip(string file, params string[] namesAndTexts)
        {
            using (var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create))
                for (int i = 0; i < namesAndTexts.Length; i += 2)
                    using (var w = new StreamWriter(zip.CreateEntry(namesAndTexts[i]).Open())) w.Write(namesAndTexts[i + 1]);
        }

        /// Half a dB where the DAC has halves, and a whole one below -10.
        static void MinimumSteps(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.App.Actions.Write("vol", -12);
                string Go(How how, int times) => string.Join(" ", Enumerable.Range(0, times).Select(_ => { new QuickAction { Type = "vol", How = how, Value = 0.5 }.Run(t.App.Actions); return t.App.Dac.Volume; }));
                Check.Same("-11 -10 -9.5 -9", Go(How.Up, 4), "minimum steps up");
                Check.Same("-9.5 -10 -11 -12 -13", Go(How.Down, 5), "and down");
                t.App.Actions.Write("vol", -30);
                Check.Same("-29 -28 -27", Go(How.Up, 3), "each press goes somewhere");
            }
        }

        /// Only Windows has one.
        public static void RealRecycleBin(Action<string> put)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            string folder = Path.Combine(Path.GetTempPath(), "dac-eq-bin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Rock.txt"), "Preamp: 0 dB");
            put(folder);
            Check.That(!Directory.Exists(folder), "a folder goes to the Recycle Bin");
        }

        /// TOPPING says whether there is newer firmware; it is only offered to the DAC that was asked for, until it is installed.
        static void FirmwareUpdates(Loop loop)
        {
            string asked = null, answer = "{\"success\":true,\"data\":{\"versionName\":\"16.24.23.24\"}}";
            var update = new FirmwareUpdate(address => { asked = address; if (answer == null) throw new WebException("offline"); return Task.FromResult(answer); });
            string Ask() => update.Check("DX1 II", "16.07.23.07").Result;

            Check.Same(null, update.For("DX1 II", "16.07.23.07"), "no firmware is known before asking");
            Check.Same(null, Ask(), "asking for firmware");
            Check.That(asked.EndsWith("?deviceCode=DX1II&currentVersion=16.07.23.07"), "asks for this DAC and version");
            Check.Same("16.24.23.24", update.For("DX1 II", "16.07.23.07"), "newer firmware");
            Check.Same(null, update.For("DX1 II", "16.24.23.24"), "not once it is installed");
            Check.Same(null, update.For("DX5 II", "16.07.23.07"), "not for another DAC");
            answer = null;
            Check.Same("Could not check for new firmware", Ask(), "says so when offline");
            Check.Same("16.24.23.24", update.For("DX1 II", "16.07.23.07"), "and still knows the last answer");
            answer = "<html>";
            Check.Same("Could not check for new firmware", Ask(), "an answer that is not one");
            answer = "{\"success\":false,\"status\":200,\"code\":\"NO_UPDATE_AVAILABLE\",\"data\":null}";
            Check.Same(null, Ask(), "no newer firmware isn't a problem");
            Check.Same(null, update.For("DX1 II", "16.07.23.07"), "nothing is offered then");
            asked = null;
            Check.Same(null, update.Check("DX5 II", null).Result, "a DAC that doesn't tell its version");
            Check.Same(null, asked, "isn't asked about");
        }

        /// From firmware 16.19 on the DAC mutes its microphone itself, and reports how loud the sound is.
        static void NewFirmware(Loop loop)
        {
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Modern = true;
                t.App.Start();
                loop.Until(() => t.App.Audio.MicMuted != null);
                Check.Same(false, t.App.Audio.MicMuted, "the DAC tells whether its microphone is muted");
                t.App.Audio.Mute(true);
                t.Settle();
                Check.That(t.Sim.MicMuted == 1 && t.App.Audio.MicMuted == true && !t.Audio.Muted, "the DAC mutes it, not Windows");
                t.Audio.Muted = true;
                t.App.Audio.Mute(false);
                t.Settle();
                Check.That(t.Sim.MicMuted == 0 && t.App.Audio.MicMuted == false && !t.Audio.Muted, "unmuted in both");
                t.App.Audio.SetLevel(40);
                t.Settle();
                Check.That(t.Sim.MicVolume == 40 && t.App.Audio.MicVolume == 40 && t.Audio.Volume == 80, "its volume is the DAC's too");
                t.App.Rules.Replace(new List<Rule> { t.Rule("Mute", "lock", 1.0, "micMute", 1, "micVol", 55) });
                t.Around.True.Add("lock");
                t.App.RunRules();
                Check.That(loop.Until(() => t.Sim.MicMuted == 1 && t.Sim.MicVolume == 55), "a rule sets its volume and mutes it");
                t.Around.True.Clear();
                t.App.RunRules();
                Check.That(loop.Until(() => t.Sim.MicMuted == 0 && t.Sim.MicVolume == 40), "until it ends");

                Levels levels = null;
                t.App.Dac.LevelsRead += l => levels = l;
                Check.Same(0u, t.Sim.MetersOn, "but not asked for in the background");
                t.App.Dac.WindowOpen = true;
                Check.That(loop.Until(() => t.Sim.MetersOn == 1), "only while the window is open");
                t.Sim.Play(false);
                Check.That(loop.Until(() => levels != null) && !levels.LeftClips && levels.Left == 1 && Math.Abs(levels.Right - 0.85) < 0.01, "how loud each side is");
                t.Sim.Play(true);
                Check.That(loop.Until(() => levels.LeftClips && !levels.RightClips), "and which one clips");
                t.Sim.MicMuted = 1;
                Check.That(loop.Until(() => t.App.Audio.MicMuted == true, 2500), "muting it on the DAC shows");
                t.App.Dac.WindowOpen = false;
                Check.That(loop.Until(() => t.Sim.MetersOn == 0), "the window closed");
            }
            using (var t = new TestApp(loop))
            {
                t.App.Refresh();
                t.App.Dac.WindowOpen = true;
                loop.For(300);
                Check.That(!t.App.Dac.State.Has("meters") && t.App.Audio.MicMuted == false, "older firmware has neither");
                t.App.Audio.Mute(true);
                Check.That(t.Audio.Muted && t.App.Audio.MicMuted == true, "there Windows mutes the microphone");
                t.App.Audio.SetLevel(35);
                Check.That(t.Audio.Volume == 35 && t.App.Audio.MicVolume == 35, "and has its volume");
            }
        }

        static void Balance(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                Check.Same(0.0, t.App.Dac.State["bal"], "in the middle");
                foreach (var (db, raw) in new[] { (-0.5, 1u), (-9.5, 19u), (0.5, 20u), (9.5, 38u), (0.0, 0u), (2.0, 23u) })
                {
                    t.App.Actions.Write("bal", db);
                    loop.Until(() => t.Sim[0x810B] == raw);
                    Check.Same(raw, t.Sim[0x810B], db + " dB as the DAC counts it");
                }
                t.Settle();
                Check.Same(2.0, t.App.Dac.State["bal"], "and back");
                t.Sim.TurnedTo(0x810C, 3);
                Check.That(loop.Until(() => t.App.Dac.State["optBal"] == -1.5), "optical has its own");
                t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 0x7C, Do = { Act("bal", How.Down, 9.0), Act("micVol", How.Up, 30.0) } } });
                t.Keyboard.Press(0, 0x7C);
                Check.That(t.App.Dac.State["bal"] == -7 && t.Audio.Volume == 100, "a key moves both, as far as they go");
                t.App.HotkeyList.Replace(new List<Hotkey>());
            }
        }

        static void Spectra(Loop loop)
        {
            foreach (int rate in new[] { 44100, 48000, 192000, 768000 })
                foreach (double hz in new[] { 50.0, 1000, 12000 })
                {
                    var spectrum = new Spectrum();
                    spectrum.Start(rate);
                    for (int i = 0; i < rate / 2; i++) spectrum.Add((float)(0.05 * Math.Sin(2 * Math.PI * hz * i / rate)));
                    var heights = spectrum.Read();
                    int top = Array.IndexOf(heights, heights.Max()), wanted = (int)Math.Round((Spectrum.Points - 1) * Math.Log(hz / 20) / Math.Log(1000));
                    double height = 100 * (1 + 20 * Math.Log10(0.05) / 80);
                    Check.That(Math.Abs(top - wanted) <= 3 && Math.Abs(heights.Max() - Math.Min(100, height)) < 6 && heights[wanted > 120 ? 45 : 195] == 0, $"{hz} Hz at {rate}: {top} {heights.Max()}, not {wanted} {height:0}");
                }
            using (var t = new TestApp(loop))
            {
                int[] heard = null;
                int times = 0;
                t.App.Audio.Listener.Heard += h => { heard = h; times++; };
                t.App.Audio.Listener.Model = "DX1 II";
                loop.For(400);
                Check.That(heard == null && t.Audio.Music.Opened == 0, "nothing plays: the DAC isn't opened");
                t.Audio.Music.Playing = true;
                Check.That(loop.Until(() => times > 5) && heard.Max() > 50, "music is heard");
                t.App.Audio.Listener.Model = null;
                loop.For(100);
                times = 0;
                loop.For(300);
                Check.Same(0, times, "only while someone looks");
            }
        }

        /// Rules can wait for any setting.
        static void Waiting(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                bool live() => t.App.Rules.Live.Any();
                void wait(string type, object value, bool not = false)
                {
                    var rule = t.Rule("A", type, value, "bright", 0);
                    rule.When[0].Not = not;
                    Check.That(Rule.FromJson((Obj)Json.Parse(Json.Write(rule.ToJson()))) != null, "a rule can wait for " + type);
                    t.App.Rules.Replace(new List<Rule> { rule });
                }
                t.AddEq("Rock", 3);
                wait("filter", 6.0);
                Check.That(!live(), "another filter");
                t.App.Actions.Write("filter", 6);
                Check.That(live(), "the filter it waits for");
                wait("vol", -30.0);
                t.App.Actions.Write("vol", -30);
                Check.That(!live(), "not above");
                t.App.Actions.Write("vol", -29);
                Check.That(live(), "above");
                wait("vol", -30.0, true);
                Check.That(!live(), "at most");
                wait("fixed", 1.0, true);
                Check.That(live(), "fixed 0 dB is off");
                wait("rate", 96000.0);
                t.Sim.TurnedTo(0x1107, 96000);
                Check.That(loop.Until(live), "a sample rate");
                wait("eq", "Rock");
                Check.That(!live(), "another EQ");
                t.App.Actions.Select("Rock");
                Check.That(live(), "an EQ");
                t.App.Profiles.Rename("Rock", "Metal");
                Check.That(live() && "Metal".Equals(t.App.Settings.Rules[0].When[0].Value), "under its new name");
                wait("eqOn", 1.0, true);
                t.App.Actions.TurnEq(false);
                Check.That(live(), "the EQ is off");
                wait("micMute", 1.0);
                t.App.Audio.Mute(true);
                Check.That(live(), "the microphone is muted");
                wait("micVol", 50.0);
                t.App.Audio.SetLevel(20);
                Check.That(!live(), "its volume");
                wait("scene", 2.0);
                t.App.Dac.RecallScene(2);
                Check.That(loop.Until(live), "a scene");
                Check.That(Rule.FromJson((Obj)Json.Parse(Json.Write(t.Rule("A", "cap", -20.0, "bright", 0).ToJson()))) == null, "but not for the volume limit there was until 3.0.4");
            }
        }

        /// What the DAC still says while the app closes comes after everything is taken down.
        static void Closing(Loop loop)
        {
            var later = new Later(() => Check.That(false, "nothing happens after closing"));
            later.Dispose();
            later.Start(1);
            later.Stop();
            later.Start(1);
            loop.For(50);
            Check.That(true, "closing");
        }

        static void Notifications(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var told = new List<string>();
                t.App.Notifications.Notice += (title, text) => told.Add(title + " / " + text.Replace("\n", ", "));
                string news() { string all = string.Join("; ", told); told.Clear(); return all; }
                void lockPc(bool locked) { t.Around.True.Clear(); if (locked) t.Around.True.Add("lock"); t.App.RunRules(); }
                void everything() { lockPc(true); lockPc(false); t.Keyboard.Press(0, 0x7C); t.Settle(); }

                t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "bright", 0) });
                t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 0x7C, Do = { Act("outs", How.Set, 2.0), Act("mute", How.Toggle), Act("vol", How.Set, -40.0) } } });
                everything();
                Check.Same("", news(), "says nothing at first");
                t.App.Notifications.TurnOn(true);
                everything();
                Check.Same("", news(), "nor before something is picked");
                foreach (var a in Notices.All) t.App.Notifications.About(a.Key, true);
                lockPc(true);
                Check.Same("Rule started: Away / EAPO profile: None", news(), "a rule starts");
                t.App.Rules.Replace(new List<Rule> { t.App.Settings.Rules[0], new Rule { Name = "Back", When = { new Condition { Type = "lock", Not = true, Value = 1.0 } }, Do = { new RuleAction { Type = "bright", Value = 2.0 } } } });
                lockPc(false);
                Check.Same("Rule started: Back / EAPO profile: None", news(), "one takes over from the other: one notification");
                t.App.Rules.Replace(new List<Rule> { t.App.Settings.Rules[0] });
                lockPc(true);
                news();
                lockPc(false);
                Check.Same("Rule ended: Away / EAPO profile: None", news(), "and ends");
                t.App.Actions.Write("mute", 0);
                t.Keyboard.Press(0, 0x7C);
                Check.Same("Hotkey: F13 / Output: Headphones, DAC mute: On, Line out / headphones volume: −40dB", news(), "a hotkey");
                t.Settle();
                string config = System.IO.Path.Combine(t.Folder["config"], "config.txt"), was = System.IO.File.ReadAllText(config);
                System.IO.File.WriteAllText(config, "");
                t.App.Monitor.Check();
                t.App.Monitor.Check();
                Check.Same("Equalizer APO problem / Setup required", news(), "Equalizer APO does not work, said once");
                System.IO.File.WriteAllText(config, was);
                t.App.Monitor.Check();
                Check.Same("", news(), "nothing when it does again");
                t.App.Notifications.About(Notices.Rules, false);
                lockPc(true);
                Check.Same("", news(), "only what is picked");
                t.App.Notifications.TurnOn(false);
                everything();
                Check.Same("", news(), "all off");

                t.App.Settings.Rules[0].Notify = true;
                lockPc(true);
                Check.Same("Rule started: Away / EAPO profile: None", news(), "but a rule that forces it does");
                lockPc(false);
                news();
                foreach (bool own in new[] { true, false })
                    Check.That(Rule.FromJson((Obj)Json.Parse(Json.Write(new Rule { Name = "A", Notify = own, When = t.App.Settings.Rules[0].When, Do = t.App.Settings.Rules[0].Do }.ToJson()))).Notify == own, "stored: " + own);
            }
        }

        /// Either Equalizer APO or the DAC's own EQ, never both.
        static void LocalPeqs(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                Func<string> now = () => t.Sim.Peq + " " + (t.Active.Contains("Gain 3 dB") ? "Rock" : "-") + " " + (t.App.Playback.On ? "on" : "off");
                t.AddEq("Rock", 3);
                t.App.Actions.Select("Rock");
                Check.Same("0 Rock on", now(), "Equalizer APO at first");
                t.App.Actions.Change("peq", 2.0);
                t.Settle();
                Check.Same("0 Rock on", now(), "and nothing turns on the other one,");
                t.Sim.TurnedTo(0x1206, 1);
                t.Sim.TurnedTo(0x1204, 6);
                Check.That(loop.Until(() => t.Sim.Peq == 0), "not even the DAC's own knob");
                t.App.Actions.UseLocal(true);
                t.Settle();
                Check.Same("1 - on", now(), "Local PEQ: EQ1 at first, and Equalizer APO is off");
                t.App.Actions.Change("peq", 3.0);
                t.App.Actions.Change("peqRoute", 1.0);
                t.Settle();
                Check.Same("3 - on 1", now() + " " + (t.Sim.OutputFrame(2) >> 6), "another one, and for which outputs");
                t.App.Actions.TurnEq(false);
                t.Settle();
                Check.Same("0 - off", now(), "the EQ button turns it off");
                t.App.Actions.TurnEq(true);
                t.Settle();
                Check.Same("3 - on", now(), "and on again");
                t.Keyboard.Press(0, 0x7C);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Away", "lock", 1.0, "peq", 2, "eq", "Rock") });
                t.Around.True.Add("lock");
                t.App.RunRules();
                t.Settle();
                Check.Same("2 - on", now(), "a rule sets it");
                t.Around.True.Clear();
                t.App.RunRules();
                t.Settle();
                Check.Same("3 - on", now(), "until it ends");
                t.App.Actions.UseLocal(false);
                t.Settle();
                Check.Same("0 Rock on", now(), "back to Equalizer APO: the DAC's is off");
                t.App.Actions.UseLocal(true);
                t.Settle();
                Check.Same("3 - on", now(), "and to the one that was on last");
                Check.Same("", string.Join(", ", t.Sim.Mistakes), "nothing wrong was sent");
            }
        }

        /// The EQs stored in the DAC: reading, changing, naming and files.
        static void LocalPeqProfiles(Loop loop)
        {
            using (var t = new TestApp(loop, false))
            {
                var stored = t.Sim.Peqs[1];
                SimDac.SetFilter(stored, 0, 0, 4, 105, 5.5, 0.71, true);
                SimDac.SetFilter(stored, 0, 1, 1, 2900, -3.2, 1.6, false);
                SimDac.SetFilter(stored, 0, 4, 2, 18000, 0, 0.7071, true);
                SimDac.SetFilter(stored, 1, 0, 5, 9000, -12, 0.5, true);
                SimDac.SetFilter(stored, 1, 10, 1, 50, 3, 1, true);   // the 11th isn't played
                stored[5] = (uint)Math.Round(Math.Pow(10, -5.5 / 20) * 0x2000000);
                stored[6] = 0;
                stored[7] = 0x1000000;   // off, so it doesn't count
                var before = stored.ToArray();
                Func<int, string> now = at => t.App.Dac.Peq.Slots == null ? null : PeqText.Of(t.App.Dac.Peq.Slots[at].Profile);
                string atFirst = System.IO.Path.Combine(t.Folder["data"], "Local PEQ at first.json");

                t.App.Settings.StoreLocalPeq(true);
                t.App.Playback.SelectLocal(2);
                Directory.CreateDirectory(atFirst);   // in the way
                t.App.Start();
                Check.That(loop.Until(() => t.App.Dac.Peq.Slots != null), "they are read after connecting");
                t.Settle();
                Check.Same("EQ1|0:|0:", now(0), "one that is as in a new DAC");
                Check.Same("EQ2|-5.5:LS 105 5.5 0.71 True,PK 2900 -3.2 1.6 False,LP 18000 0 0.7071 True|0:HS 9000 -12 0.5 True", now(1), "one with filters, some of them off");
                Check.That(t.App.Dac.Peq.Slots[0].Profile.Both && !t.App.Dac.Peq.Slots[1].Profile.Both, "whether the sides are the same");
                Check.That(!t.App.Local.Editable, "how they were can't be stored, so nothing can be changed");
                try { t.App.Local.Save(1, new Obj()); Check.That(false, "a change is refused"); } catch (IOException) { }
                Check.Same(0, t.Sim.PeqWrites, "nothing was written");
                Directory.Delete(atFirst);
                t.App.Dac.WindowOpen = true;
                Check.That(loop.Until(() => t.App.Local.Editable) && File.Exists(atFirst), "stored the next time, and then they can");
                string kept = File.ReadAllText(atFirst);
                Check.That(kept.Contains("\"stored\":[" + before[0]), "with every number of the DAC");

                // a slow PC takes a while to send all of it
                Action sent = () =>
                {
                    for (int last = -1; last != t.Sim.PeqWrites;) { last = t.Sim.PeqWrites; loop.For(600); }
                };
                Func<string, Obj> json = text => (Obj)Json.Parse(text.Replace('\'', '"'));
                var same = t.App.Dac.Peq.Slots[1].Profile.ToJson();
                t.App.Local.Save(1, (Obj)Json.Parse(Json.Write(same)));
                sent();
                Check.Same(0, t.Sim.PeqWrites, "the same again writes nothing");
                int version = t.App.Local.Version;
                t.App.Local.Save(1, json("{'both':false,'L':{'pre':-5.5,'f':[{'t':'LS','fc':105,'g':-6.1,'q':0.71,'on':true},{'t':'PK','fc':2900,'g':-3.2,'q':1.6,'on':false},{'t':'LP','fc':18000,'g':0,'q':0.7071,'on':true}]},'R':{'pre':0,'f':[{'t':'HS','fc':9000,'g':-12,'q':0.5,'on':true}]}}"));
                sent();
                Check.Same("EQ2|-5.5:LS 105 -6.1 0.71 True,PK 2900 -3.2 1.6 False,LP 18000 0 0.7071 True|0:HS 9000 -12 0.5 True", PeqText.Of(t.Sim.Peqs[1]), "a change is in the DAC");
                Check.Same(3 * 5, t.Sim.PeqWrites, "and only the filters that differ were sent: the first, and the third in the place it has now");
                loop.For(2500);
                Check.Same(version, t.App.Local.Version, "it has what was sent, so the page keeps what it shows");

                t.App.Local.Save(1, json("{'both':true,'L':{'pre':-3,'f':[{'t':'HP','fc':19.6,'g':4,'q':99,'on':true},{'t':'BP','fc':50,'g':1,'q':1,'on':true}]}}"));
                sent();
                Check.Same("EQ2|-3:HP 20 0 15 True|-3:HP 20 0 15 True", PeqText.Of(t.Sim.Peqs[1]), "both sides, within what the DAC can do");
                Check.Same(1u, stored[6] & 1, "a preamp that is set is on");
                Check.Same(string.Join(" ", before.Skip(8 + 30).Take(3).Concat(before.Skip(8 + 33 + 30))), string.Join(" ", stored.Skip(8 + 30).Take(3).Concat(stored.Skip(8 + 33 + 30))), "what isn't the app's stays as it was");

                t.App.Actions.TurnEq(false);
                t.Settle();
                t.App.Actions.SelectLocal(2);
                Check.Same("2 0", t.App.Playback.PeqAt + " " + t.Sim.Peq, "another one while Local PEQ is off");
                t.App.Local.Save(2, json("{'both':true,'L':{'pre':1.5,'f':[{'t':'PK','fc':1000,'g':2,'q':1,'on':true}]}}"));
                t.Settle();
                Check.Same("EQ3|1.5:PK 1000 2 1 True|1.5:PK 1000 2 1 True 0", PeqText.Of(t.Sim.Peqs[2]) + " " + t.Sim.Peq, "it is changed, and it stays off");
                Check.Same("EQ1|0:|0:", PeqText.Of(t.Sim.Peqs[0]), "the others aren't touched");
                Check.That(!t.App.Playback.On && t.App.Playback.PeqAt == 2, "nor what is chosen");
                t.App.Actions.TurnEq(true);
                t.Settle();
                t.App.Local.Save(0, json("{'both':true,'L':{'pre':0,'f':[{'t':'PK','fc':500,'g':1,'q':1,'on':true}]}}"));
                t.Settle();
                Check.Same("PK 500 1 1 True 3", PeqText.Of(t.Sim.Peqs[0]).Split(':').Last() + " " + t.Sim.Peq, "a change that comes after another one was chosen goes to the right one");

                t.App.Local.Rename(2, "Zoë's long names");
                sent();
                Check.Same("Zo's long name", PeqSlot.Decode(t.Sim.Peqs[2]).Profile.Name, "a name, cut to what the DAC has room for");
                Check.Same(11u, t.Sim.Peqs[2][3] >> 24, "what is behind it stays");
                loop.For(2500);
                Check.Same(version, t.App.Local.Version, "all of it was stored");

                string file = t.Folder["Out.txt"];
                t.App.Local.Export(1, file);
                Check.Same("Preamp: -3 dB|Filter: ON HPQ Fc 20 Hz Q 15|", File.ReadAllText(file).Replace("\r\n", "|").Replace("# Tab:|", ""), "as a file");
                Check.Same(null, t.App.Local.Import(0, t.Folder.Write("In.txt", "Preamp: -4.5 dB\r\nFilter 1: ON LSC Fc 105 Hz Gain 5 dB Q 0.70\r\nChannel: R\r\nFilter 2: ON PK Fc 3000 Hz Gain -2 dB Q 2\r\n")), "from a file");
                sent();
                Check.Same("EQ1|-4.5:LS 105 5 0.7 True|-4.5:LS 105 5 0.7 True,PK 3000 -2 2 True", PeqText.Of(t.Sim.Peqs[0]), "with what is only for one side");
                Check.Same(version + 1, t.App.Local.Version, "the page takes it over");
                string many = string.Join("\r\n", Enumerable.Range(1, 11).Select(i => "Filter: ON PK Fc " + i * 100 + " Hz Gain 1 dB Q 1"));
                foreach (var bad in new[] { many, "Preamp: -20 dB\r\nFilter: ON PK Fc 100 Hz Gain 1 dB Q 1", "Filter: ON NO Fc 100 Hz", "Filter: ON PK Fc 100 Hz Gain 15 dB Q 1", "Filter: ON PK Fc 100 Hz Gain 1 dB Q 40", "GraphicEQ: 20 1; 200 2", "Copy: L=R", "nothing" })
                    Check.That(t.App.Local.Import(0, t.Folder.Write("Bad.txt", bad)) != null, "refused: " + bad);
                Check.Same("EQ1|-4.5:LS 105 5 0.7 True|-4.5:LS 105 5 0.7 True,PK 3000 -2 2 True", now(0), "and then nothing is changed");
                t.App.Local.Reset(2);
                sent();
                Check.Same("EQ3|0:|0:", PeqText.Of(t.Sim.Peqs[2]), "reset");

                // TOPPING's app changes one meanwhile
                loop.For(2500);
                version = t.App.Local.Version;
                SimDac.SetFilter(t.Sim.Peqs[2], 0, 0, 1, 700, 3, 1, true);
                t.App.Dac.WindowOpen = false;
                t.App.Dac.WindowOpen = true;
                Check.That(loop.Until(() => t.App.Local.Version == version + 1) && now(2).Contains("PK 700 3"), "they are read again when the window opens");

                bool refused = false;
                t.App.Local.Refused += () => refused = true;
                t.Sim.KeepsPeqs = true;
                t.App.Local.Save(2, json("{'both':true,'L':{'pre':0,'f':[]}}"));
                Check.That(loop.Until(() => refused) && now(2).Contains("PK 700 3"), "a change that the DAC doesn't take is noticed, and the page shows what it has");
                Check.Same(kept, File.ReadAllText(atFirst), "how they were at first is never overwritten");
            }
        }

        static string Lit(TestApp t) => t.App.Actions.CurrentSnapshot ?? "-";

        static void Snapshots(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                Func<string> now = () => $"{t.Sim.OutputFrame(2) & 31} {dac.State["vol"]} {dac.State["optVol"]} {t.Sim[0x7500]} {t.Sim[0x7A00]} {t.App.Playback.Selected} {(t.Active.Contains("Gain") ? "plays" : "-")} {t.Audio.Rate}/{t.Audio.Bits} {t.Sim.Peq}";
                t.AddEq("Rock", 3);
                t.AddEq("Jazz", 5);
                t.App.Actions.Select("Rock");
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Write("vol", -40);
                t.App.Actions.Write("gain", 1);
                t.App.Audio.SetLevel(30);
                t.Settle();
                t.App.Snapshots.Save("Phones");
                string phones = now();
                Check.Same("Phones", Lit(t), "saved, it is the one in use");
                t.App.Actions.Write("vol", -45);
                Check.Same("Phones", Lit(t), "a volume doesn't change that");
                t.App.Actions.Write("bright", 0);
                Check.Same("-", Lit(t), "anything else does");
                t.App.Actions.Write("bright", 1);
                Check.Same("Phones", Lit(t), "until it is as it was");

                t.App.Actions.Write("mask", 5);
                t.App.Actions.Write("vol", -20);
                t.App.Actions.Write("optVol", -10);
                t.App.Actions.Write("link", 1);
                t.App.Actions.Write("gain", 0);
                t.App.Actions.Select("Jazz");
                t.App.Audio.SetFormat(96000, 32);
                t.App.Audio.SetLevel(80);
                t.Settle();
                t.App.Snapshots.Save("Speakers");
                string speakers = now();
                t.App.Actions.UseLocal(true);
                t.App.Actions.Write("peq", 3);
                t.App.Actions.Write("mute", 1);
                t.Settle();
                t.App.Snapshots.Save("Local");

                t.App.Snapshots.Recall("Phones");
                Check.Same("Phones", Lit(t), "recalled, it is in use at once");
                Check.Same(Settings2(t), "Rock", "and its EQ is the one that stays");
                loop.For(1500);
                Check.Same(phones, now(), "everything is back, volumes too");
                Check.Same("Phones 1 30", Lit(t) + " " + dac.State["mute"] + " " + t.App.Audio.MicVolume, "also after the DAC has answered. Muting isn't part of it");
                Check.That(!t.App.Playback.Local && t.Active.Contains("Gain 3 dB"), "Local PEQ is off and Equalizer APO on");
                t.App.Snapshots.Recall("Speakers");
                t.App.Snapshots.Recall("Phones");
                t.App.Snapshots.Recall("Speakers");
                loop.For(1500);
                Check.Same(speakers + " Speakers", now() + " " + Lit(t), "several in a row: the last one, with linked volumes as they were");
                t.App.Snapshots.Recall("Local");
                loop.For(1500);
                Check.Same("3 True Local -", t.Sim.Peq + " " + t.App.Playback.Local + " " + Lit(t) + " " + (t.Active.Contains("Gain") ? "plays" : "-"), "one with Local PEQ");
                t.App.Actions.SelectLocal(0);
                Check.Same("-", Lit(t), "another of them");

                // the volume is never higher for a moment: before the outputs change, theirs is set
                t.App.Snapshots.Recall("Phones");
                loop.For(1500);
                t.Sim.TurnedOutputTo(4, 990);
                loop.For(300);
                t.Sim.Loudest = 0;
                t.App.Snapshots.Recall("Speakers");
                loop.For(1500);
                Check.Near(-20, t.Sim.Loudest / 10.0 - 99, 0.01, "line out was at 0 dB, and doesn't play at it");

                // the DAC refuses something, and what isn't there any more
                t.App.Profiles.Delete("Rock");
                t.App.Snapshots.Recall("Phones");
                loop.For(1500);
                Check.Same("No EQ Phones", t.App.Playback.Selected + " " + Lit(t), "its EQ was deleted");
                t.App.Profiles.Rename("Jazz", "Blues");
                t.Audio.Refuses = true;
                t.App.Snapshots.Recall("Speakers");
                loop.For(1500);
                Check.Same("Blues - 5", t.App.Playback.Selected + " " + Lit(t) + " " + dac.State["mask"], "a sample rate that can't be set: the rest is, but it isn't in use");
                t.Audio.Refuses = false;

                // names, hotkeys and the menu
                QuickAction recall(string name) => new QuickAction { Type = "snapshot", How = How.Set, Value = name };
                t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 112, Do = { recall("Phones") } }, new Hotkey { Key = 113, Do = { recall("Speakers") } }, new Hotkey { Key = 114, Do = { Act("bright", How.Hold, 2) } } });
                t.App.Menu.Replace(new List<MenuEntry> { new MenuEntry { Name = "Recall snapshot Phones", Do = { recall("Phones") } }, new MenuEntry { Name = "Snapshots", Do = { Act("snapshot", How.Choose) } } });
                t.App.Snapshots.Rename("Phones", "Headphones");
                t.Keyboard.Press(0, 112);
                Check.Same("Headphones", Lit(t), "a hotkey, after it got another name");
                var menu = t.App.Menu.Now();
                Check.Same("Recall snapshot Headphones True|Headphones True,Speakers False,Local False", menu[0].Name + " " + menu[0].On + "|" + string.Join(",", menu[1].Choices.Select(c => c.Name + " " + c.On)), "the menu");
                t.Keyboard.Press(0, 114, true);
                Check.Same(2.0, dac.State["bright"], "while a key is held");
                menu[1].Choices[1].Act();
                t.Keyboard.Down.Clear();
                loop.For(1500);
                Check.Same("1 Speakers", dac.State["bright"] + " " + Lit(t), "a snapshot takes over from it");
                Check.Same("Snapshot: Speakers", t.App.Actions.Of("snapshot").Now(), "for a notification");

                var again = DacEqSwitcher.Settings.Load(System.IO.Path.Combine(t.Folder["data"], "settings.json"));
                Check.Same(Json.Write(t.App.Settings.ToJson()), Json.Write(again.ToJson()), "stored and read");
                Check.Same("Speakers", again.Snapshot, "with the one in use");
                t.App.Snapshots.Delete("Headphones");
                Check.Same("113 114|Snapshots|Speakers Local", string.Join(" ", t.App.Settings.Hotkeys.Select(h => h.Key)) + "|" + string.Join(" ", t.App.Settings.TrayMenu.Select(e => e.Name)) + "|" + string.Join(" ", t.App.Settings.Snapshots.Select(s => s.Name)), "deleted, with the hotkey and menu item that recall it");
                t.App.Actions.Write("fixed", 1);
                t.App.Snapshots.Save("Full");
                t.App.Actions.Write("fixed", 0);
                t.App.Actions.Write("mask", 2);
                t.Settle();
                t.App.Snapshots.Recall("Full");
                loop.For(1500);
                Check.Same("1 Full", dac.State["fixed"] + " " + Lit(t), "with fixed 0 dB");
                t.App.Snapshots.Recall("Speakers");
                loop.For(1500);
                Check.Same("0 -20 Speakers", dac.State["fixed"] + " " + dac.State["vol"] + " " + Lit(t), "and back to a volume");

                t.Sim.Unplugged = true;
                t.App.Dac.Look();
                loop.Until(() => !dac.Connected);
                Check.Same("-", Lit(t), "none without the DAC");
                t.App.Snapshots.Recall("Local");
                t.Sim.Unplugged = false;
                t.App.Dac.Look();
                loop.Until(() => dac.Known);
                t.Settle();
                Check.Same("Speakers", Lit(t), "and again once it is back");
            }
        }

        static string Settings2(TestApp t) => t.App.Settings.DefaultEq;

        static void SnapshotsAndRules(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                Action<string, bool> run = (what, on) => { if (on) t.Around.True.Add(what); else t.Around.True.Remove(what); t.App.RunRules(); };
                Func<string> now = () => $"{dac.State["mask"]} {dac.Volume} {dac.State["bright"]} {dac.State["mute"]} {t.App.Playback.Selected} {Lit(t)}";
                t.AddEq("Rock", 3);
                t.AddEq("Jazz", 5);
                t.App.Actions.Write("mask", 1);
                t.App.Actions.Write("vol", -30);
                t.App.Actions.Select("Rock");
                t.App.Snapshots.Save("Day");
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Write("vol", -50);
                t.App.Actions.Select("Jazz");
                t.App.Snapshots.Save("Night");
                t.App.Rules.Replace(new List<Rule>
                {
                    t.Rule("Game", "run", "game", "bright", 2, "eq", "Rock", "mute", 1),
                    t.Rule("Line out", "outs", 1.0, "bright", 0),
                });
                Check.Same("2 -50 1 0 Jazz Night", now(), "no rule runs");
                run("game", true);
                Check.Same("2 -50 2 1 Rock -", now(), "a rule takes over, and the snapshot isn't in use");
                run("game", false);
                Check.Same("2 -50 1 0 Jazz Night", now(), "then everything goes back to it");

                run("game", true);
                t.App.Snapshots.Recall("Night");
                Check.Same("2 -50 1 1 Jazz Night", now(), "recalled during a rule: it wins, but muting isn't part of it");
                loop.For(1500);
                Check.Same("2 -50 1 1 Jazz Night", now(), "and that stays");
                Check.That(t.App.Rules.Live.Count == 1 && t.App.Rules.Overridden(t.App.Rules.Live[0], "eq") && !t.App.Rules.Overridden(t.App.Rules.Live[0], "mute"), "the rule is active, and shown without what it can't do");
                run("game", false);
                Check.Same("2 -50 1 0 Jazz Night", now(), "when the rule ends only that goes back");
                run("game", true);
                Check.Same("2 -50 2 1 Rock -", now(), "the next time it works as usual");
                run("game", false);

                t.App.Settings.Rules[1].When[0].Type = "out";
                t.App.Snapshots.Recall("Day");
                loop.For(1500);
                Check.Same("1 -30 1 0 Rock Day", now(), "a rule that starts because of it leaves it alone");
                Check.Same(1, t.App.Rules.Live.Count, "though it is active");
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Write("mask", 1);
                Check.Same("1 -30 0 0 Rock -", now(), "until the next time");

                run("game", true);
                t.App.Snapshots.Save("Playing");
                Check.Same("1 -30 2 1 Rock Playing", now(), "saved during a rule: what it is now");
                run("game", false);
                Check.Same("1 -30 0 0 Rock -", now(), "the rule still ends");
                t.App.Snapshots.Recall("Playing");
                Check.Same("1 -30 2 0 Rock Playing", now(), "and it can be had without the rule");

                // the microphone: the DAC unmutes it when its volume changes
                t.Sim.Modern = true;
            }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Modern = true;
                t.App.Start();
                loop.Until(() => t.App.Dac.Known && t.App.Audio.MicVolume != null);
                t.Settle();
                t.App.Snapshots.Save("Loud");
                t.App.Audio.SetLevel(20);
                t.App.Audio.Mute(true);
                t.Settle();
                t.App.Snapshots.Recall("Loud");
                loop.For(1500);
                Check.Same("1 20", t.Sim.MicMuted + " " + t.Sim.MicVolume, "a muted microphone stays muted");
                t.App.Audio.Mute(false);
                loop.For(800);
                Check.Same("0 70", t.Sim.MicMuted + " " + t.Sim.MicVolume, "and gets its volume when it is unmuted");
            }
        }

        static Action<string, bool> Runs(TestApp t) => (what, on) => { if (on) t.Around.True.Add(what); else t.Around.True.Remove(what); t.App.RunRules(); };

        /// What happens to a rule's settings when something else changes them, and when it is edited or the app is closed.
        static void RuleChanges(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                var run = Runs(t);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Game", "run", "game", "bright", 2, "filter", 1, "vol", -50) });
                double vol = dac.State["vol"];
                run("game", true);
                t.App.Actions.Write("bright", 0);
                t.App.Actions.Write("vol", -45);
                var edited = t.App.Settings.Rules[0].ToJson();
                edited["name"] = "Playing";
                t.App.Rules.Replace(new List<Rule> { Rule.FromJson(edited) });
                Check.Same("0 1 -45", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.Volume, "a rule that gets another name doesn't set everything again");
                edited["do"] = t.Rule("x", "run", "game", "bright", 2, "filter", 5, "vol", -50).ToJson()["do"];
                t.App.Rules.Replace(new List<Rule> { Rule.FromJson(edited) });
                Check.Same("0 5 -45", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.Volume, "only what was changed in it");
                run("game", false);
                Check.Same("0 4 -45", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.Volume, "at the end everything goes back, but what was changed since stays");
                t.App.Actions.Write("bright", 1);

                // a local scene
                t.App.Actions.Write("vol", vol);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Game", "run", "game", "bright", 2, "filter", 1, "gain", 1) });
                run("game", true);
                dac.RecallScene(1);
                t.Settle();
                Check.Same("2 4 0 1", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.State["gain"] + " " + dac.Scene, "a scene wins over a rule");
                run("game", false);
                t.Settle();
                Check.Same("1 4 0 1", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.State["gain"] + " " + dac.Scene, "and stays when it ends");
                run("game", true);
                Check.Same("2 1 1", dac.State["bright"] + " " + dac.State["filter"] + " " + dac.State["gain"], "the next time the rule sets all of it");

                // linked volumes and a key that is held, while pausing
                run("game", false);
                t.App.Actions.Write("mask", 5);
                t.App.Actions.Write("link", 1);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Phones", "run", "game", "outs", 2) });
                run("game", true);
                Check.Same("2 0", dac.State["mask"] + " " + dac.State["link"], "headphones have nothing to link");
                run("game", false);
                Check.Same("5 1", dac.State["mask"] + " " + dac.State["link"], "afterwards the volumes are linked again");
                t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 112, Do = { Act("bright", How.Hold, 0) } } });
                t.Settle();
                t.Keyboard.Press(0, 112, true);
                t.App.Paused = true;
                loop.For(500);
                Check.Same(1u, t.Sim[0x7A00], "pausing puts back what a held key had changed");
            }

            // closed during a rule
            foreach (bool still in new[] { true, false })
                using (var t = new TestApp(loop))
                {
                    var rule = t.Rule("Game", "run", "game", "bright", 2, "vol", -50, "outs", 2);
                    t.App.Actions.Write("mask", 1);
                    t.App.Rules.Replace(new List<Rule> { rule });
                    double line = t.Sim.Decibels(4), phones = t.Sim.Decibels(3);
                    Runs(t)("game", true);
                    t.Settle();
                    t.App.Dispose();
                    Check.Same("2 2 -50", t.Sim[0x7A00] + " " + (t.Sim.OutputFrame(2) & 7) + " " + t.Sim.Decibels(3), "closing leaves everything as it is");
                    if (!still) t.Around.True.Clear();
                    using (var again = new App((out DacModel model) => SimDac.Open(t.Sim, out model), new EqualizerApo(t.Folder["config"]), t.Around, t.Audio, new FakeKeyboard()))
                    {
                        again.Start();
                        loop.Until(() => again.Dac.Known);
                        loop.For(2500);
                        if (still)
                        {
                            Check.Same("2 1", t.Sim[0x7A00] + " " + again.Rules.Live.Count, "started again, the rule goes on");
                            t.Around.True.Clear();
                            again.RunRules();
                            loop.For(1500);
                        }
                        Check.Same($"1 1 {line} {phones}", t.Sim[0x7A00] + " " + (t.Sim.OutputFrame(2) & 7) + " " + t.Sim.Decibels(4) + " " + t.Sim.Decibels(3), still ? "and its end is the end" : "over meanwhile: everything goes back");
                    }
                }
        }

        /// The last change wins, whoever made it.
        static void LastChange(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var app = t.App;
                var run = Runs(t);
                foreach (var name in new[] { "Own", "Phones", "Line", "Other" }) t.AddEq(name, 3);
                app.Actions.Select("Own");
                app.Actions.Write("mask", 7);
                app.Rules.Replace(new List<Rule> { t.Rule("P", "out", 2.0, "eq", "Phones"), t.Rule("L", "out", 1.0, "eq", "Line") });
                Func<string> now = () => app.Playback.Selected + " " + (app.Actions.EqSetBy ?? "-");
                Check.Same("Own -", now(), "no rule");
                app.Actions.Write("mask", 2);
                Check.Same("Phones P", now(), "a rule sets it, and says so");
                app.Actions.Select("Other");
                Check.Same("Other -", now(), "chosen by hand");
                app.RunRules();
                app.Actions.Write("bright", 0);
                Check.Same("Other - True", now() + " " + app.Rules.Overridden(app.Rules.Live[0], "eq"), "it stays, though the rule is active");
                app.Actions.Write("mask", 1);
                Check.Same("Line L", now(), "until another starts");
                app.Actions.Write("mask", 2);
                Check.Same("Phones P", now(), "or the same one again");
                app.Actions.Write("mask", 7);
                Check.Same("Other -", now(), "what was last chosen by hand comes back when rules end");
                app.Actions.Write("mask", 2);
                app.Actions.Select("Own");
                app.Actions.Write("mask", 7);
                Check.Same("Own -", now(), "and what was chosen since stays");

                // two at once: the higher one, and when it ends the other doesn't undo a choice
                app.Rules.Replace(new List<Rule> { t.Rule("High", "run", "a", "eq", "Phones"), t.Rule("Low", "run", "b", "eq", "Line") });
                run("b", true);
                run("a", true);
                Check.Same("Phones High", now(), "the higher one");
                run("a", false);
                Check.Same("Line Low", now(), "then the other");
                run("a", true);
                app.Actions.Select("Other");
                run("a", false);
                Check.Same("Other -", now(), "a choice since both started stays");
                run("b", false);
                Check.Same("Other -", now(), "to the end");
                app.Actions.UseLocal(true);
                t.Settle();
                app.Rules.Replace(new List<Rule> { t.Rule("Eq", "run", "a", "peq", 3) });
                run("a", true);
                t.Settle();
                Check.Same("2 Eq", app.Playback.PeqAt + " " + app.Actions.EqSetBy, "the same with Local PEQ");
                app.Actions.SelectLocal(1);
                t.Settle();
                run("a", false);
                t.Settle();
                Check.Same("1 -", app.Playback.PeqAt + " " + (app.Actions.EqSetBy ?? "-"), "one chosen since stays");
            }
        }

        /// Each output has its own volume.
        static void RuleVolumes(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                var run = Runs(t);
                Func<string> all = () => { loop.For(1500); return t.Sim.Decibels(4) + " " + t.Sim.Decibels(3) + " " + t.Sim.Decibels(6); };
                t.App.Actions.Write("mask", 1);
                t.App.Actions.Write("vol", -30);
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Write("vol", -40);
                t.App.Actions.Write("mask", 1);
                t.App.Actions.Write("optVol", -20);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Quiet", "run", "game", "vol", -60) });
                run("game", true);
                Check.Same("-60 -40 -20", all(), "the volume of a rule");
                t.App.Actions.Write("mask", 2);
                Check.Same("-60 -60 -20", all(), "is for another output too, once that plays");
                t.App.Actions.Write("vol", -55);
                t.App.Actions.Write("mask", 1);
                t.App.Actions.Write("mask", 2);
                Check.Same("-60 -55 -20", all(), "what is changed by hand stays");
                run("game", false);
                Check.Same("-30 -55 -20", all(), "also at the end, and the others go back");

                t.App.Actions.Write("vol", -40);
                t.App.Actions.Write("mask", 1);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Phones", "run", "game", "outs", 2, "vol", -60) });
                run("game", true);
                Check.Same("-30 -60 -20", all(), "one that chooses the output too");
                t.App.Actions.Write("mask", 1);
                Check.Same("-30 -60 -20", all(), "is only for that");
                run("game", false);
                Check.Same("-30 -40 -20 1", all() + " " + dac.State["mask"], "and it goes back");
                run("game", true);
                run("game", false);
                Check.Same("-30 -40 -20 1", all() + " " + dac.State["mask"], "however short it was");

                t.App.Actions.Write("mask", 5);
                t.App.Actions.Write("link", 1);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Both", "run", "game", "vol", -50, "optVol", -35) });
                run("game", true);
                Check.Same("-50 -40 -35 0", all() + " " + dac.State["link"], "two volumes at once can't be linked");
                run("game", false);
                Check.Same("-30 -40 -20 1", all() + " " + dac.State["link"], "afterwards they are again");

                // fading up while linked shows both, and the DAC's own knob counts at once
                t.App.Rules.Replace(new List<Rule> { t.Rule("Loud", "run", "game", "vol", -25) });
                run("game", true);
                loop.For(1100);
                Check.Same("-25 -15", dac.State["vol"] + " " + dac.State["optVol"], "the optical volume goes along with it");
                t.App.Actions.Write("link", 0);
                t.Settle();
                t.App.Actions.Write("vol", -28);
                loop.For(100);
                t.Sim.TurnedOutputTo(4, 600);
                loop.For(800);
                Check.Same(-39.0, dac.State["vol"], "the knob, right after the volume was set here");
            }
        }

        static void FixedLevel(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                var run = Runs(t);
                Func<string> now = () => dac.State["mask"] + " " + dac.State["fixed"];
                t.App.Actions.Write("mask", 2);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Amp", "run", "amp", "fixed", 1, "outs", 1), t.Rule("Phones", "run", "game", "outs", 2, "fixed", 0, "vol", -50) });
                run("amp", true);
                Check.Same("1 1", now(), "fixed 0 dB with its output");
                run("game", true);
                Check.Same("1 1", now(), "the higher rule decides about both");
                run("amp", false);
                Check.Same("2 0", now(), "then the other one");
                run("game", false);
                Check.Same("2 0", now(), "and as before");
                t.App.Actions.Write("mask", 1);
                t.App.Actions.Write("fixed", 1);
                run("game", true);
                t.Settle();
                Check.Same("2 0 -50", now() + " " + dac.Volume, "headphones: fixed 0 dB is off meanwhile");
                run("game", false);
                t.Settle();
                Check.Same("1 1", now(), "and on again");

                t.App.Rules.Replace(new List<Rule> { t.Rule("Old", "run", "game", "outs", 2), t.Rule("Quiet", "run", "game", "vol", -50) });
                run("game", true);
                Check.Same("1 1", now(), "a rule from before that says nothing about it waits");
                t.App.Actions.Write("fixed", 0);
                loop.For(1500);
                Check.Same("2 0 -50", now() + " " + dac.Volume, "until it is off, and so does a volume");
                run("game", false);

                t.App.Rules.Replace(new List<Rule>());
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Change("fixed", 1.0);
                Check.Same("2 0", now(), "a hotkey doesn't turn on other outputs");
                t.App.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 112, Do = { Act("fixed", How.Set, 1), Act("outs", How.Set, 4) } }, new Hotkey { Key = 113, Do = { Act("outs", How.Set, 2), Act("fixed", How.Set, 0) } } });
                t.Keyboard.Press(0, 112);
                Check.Same("4 1", now(), "one that chooses them does");
                t.Keyboard.Press(0, 113);
                Check.Same("2 0", now(), "and back, in whatever order they are listed");
                t.Settle();
                Check.Same("2 0", now(), "in the DAC too");
            }
        }

        static void Loops() => FindLoops(null);

        static void FindLoops(Loop _)
        {
            Rule rule(string name, object[] waits, params object[] does)
            {
                var r = new Rule { Name = name };
                for (int i = 0; i < waits.Length; i += 2) r.When.Add(new Condition { Type = ((string)waits[i]).TrimStart('!'), Not = ((string)waits[i])[0] == '!', Value = waits[i + 1] is int n ? (double)n : waits[i + 1] });
                for (int i = 0; i < does.Length; i += 2) r.Do.Add(new RuleAction { Type = (string)does[i], Value = does[i + 1] is int n ? (double)n : does[i + 1] });
                return r;
            }
            object[] when(params object[] c) => c;
            object times(string from, string to) => new List<object> { from, to };
            Func<Rule, Rule, string> loop = (a, b) => RuleLoops.Find(new List<Rule> { a, b }, 1);
            Check.Same("A", loop(rule("A", when("bright", 1), "gain", 1), rule("B", when("gain", 1), "bright", 0)), "two that undo each other");
            Check.Same(null, loop(rule("A", when("bright", 1), "gain", 1), rule("B", when("gain", 1), "filter", 0)), "one that follows from another");
            Check.Same(null, loop(rule("A", when("out", 2), "eq", "X"), rule("B", when("run", "cs2.exe"), "outs", 2, "vol", -30)), "the usual ones");
            Check.Same("A", loop(rule("A", when("run", "a.exe", "out", 1), "outs", 2), rule("B", when("run", "b.exe", "out", 2), "outs", 1)) ?? "A", "outputs back and forth");
            Check.Same(null, loop(rule("A", when("bright", 1, "time", times("08:00", "12:00")), "gain", 1), rule("B", when("gain", 1, "time", times("12:00", "20:00")), "bright", 0)), "not at the same time");
            Check.Same(null, loop(rule("A", when("bright", 1, "run", "x.exe"), "gain", 1), rule("B", when("gain", 1, "!run", "x.exe"), "bright", 0)), "a program that is open for one and closed for the other");
            Check.Same("A", loop(rule("A", when("vol", -30), "gain", 1), rule("B", when("gain", 1), "vol", -40)), "a volume");
            var off = rule("A", when("bright", 1), "gain", 1);
            off.On = false;
            Check.Same(null, loop(off, rule("B", when("gain", 1), "bright", 0)), "one that is off doesn't count");
        }

        static void TrayMenu(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                QuickMenu.Item item(string name) => t.App.Menu.Now().First(i => i.Name == name);
                QuickMenu.Item choice(string name, string value) => item(name).Choices.First(c => c.Name == value);
                MenuEntry entry(string name, params QuickAction[] actions) => new MenuEntry { Name = name, Do = actions.ToList() };
                t.AddEq("Rock", 3);
                Check.Same("Recall local scene", MenuEntry.FromJson((Obj)Json.Parse("{\"name\":\"Scene\",\"do\":[{\"t\":\"scene\",\"how\":\"choose\",\"v\":1}]}")).Name, "a menu from an older version");
                Check.Same("EAPO profile, EAPO EQ, Recall local scene, Output", string.Join(", ", t.App.Menu.Now().Select(i => i.Name)), "what the menu has at first");
                choice("EAPO profile", "Rock").Act();
                Check.That(t.App.Playback.Selected == "Rock" && item("EAPO profile").Choices.Single(c => c.On).Name == "Rock", "picks an EQ");
                item("EAPO EQ").Act();
                Check.That(!t.App.Settings.EqOn && !item("EAPO EQ").On, "turns it off");
                choice("Recall local scene", "C3").Act();
                Check.That(loop.Until(() => (t.Sim.OutputFrame(2) & 7) == 4), "recalls a scene");
                t.Settle();

                t.App.Menu.Replace(new List<MenuEntry>
                {
                    entry("Game", Act("outs", How.Set, 2.0), Act("gain", How.Set, 1.0), Act("eq", How.Set, "Rock")),
                    entry("Quiet", Act("vol", How.Down, 5.0)),
                    entry("Two outputs", Act("outs", How.Choose, null, 1.0, 2.0), Act("mute", How.Set, 0.0)),
                    entry("Gain", Act("gain", How.Choose)),
                    entry("EQ profile: Rock", Act("eq", How.Set, "Rock")),
                });
                Check.That(!item("Gain").Enabled && !item("Game").On, "no gain without headphones");
                item("Game").Act();
                t.Settle();
                Check.That((t.Sim.OutputFrame(2) & 7) == 2 && t.Sim[0x7500] == 1 && item("Game").On && item("Gain").Enabled, "one click does several things");
                double volume = t.App.Dac.Volume;
                item("Quiet").Act();
                Check.That(t.App.Dac.Volume == volume - 5 && !item("Quiet").On, "a step");
                t.App.Actions.Write("mute", 1);
                Check.Same("Line out, Headphones", string.Join(", ", item("Two outputs").Choices.Select(c => c.Name)), "only what was picked");
                choice("Two outputs", "Line out").Act();
                Check.That(t.App.Dac.State["mask"] == 1 && t.App.Dac.State["mute"] == 0, "and the rest along with it");
                t.App.Profiles.Rename("Rock", "Metal");
                Check.That("Metal".Equals(t.App.Settings.TrayMenu[0].Do[2].Value) && item("EQ profile: Metal").On, "follows an EQ's name");
                string stored = Json.Write(t.App.Settings.TrayMenu.Select(e => (object)e.ToJson()).ToList());
                Check.Same(stored, Json.Write(DacEqSwitcher.Settings.Load(System.IO.Path.Combine(t.Folder["data"], "settings.json")).TrayMenu.Select(e => (object)e.ToJson()).ToList()), "stored and read");
                t.Settle();
                t.Sim.Unplugged = true;
                t.App.Dac.Look();
                loop.Until(() => !t.App.Dac.Connected);
                Check.That(!item("Quiet").Enabled && !item("Two outputs").Enabled && item("EQ profile: Metal").Enabled, "without a DAC only the EQ");
                t.App.Menu.Replace(new List<MenuEntry>());
                Check.Same(0, DacEqSwitcher.Settings.Load(System.IO.Path.Combine(t.Folder["data"], "settings.json")).TrayMenu.Count, "it can be empty");
            }
        }

        static void FactoryReset(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.App.Actions.Write("gain", 1);
                t.App.Actions.Write("bal", 3);
                t.Settle();
                t.App.Dac.FactoryReset(false);
                Check.That(loop.Until(() => t.App.Dac.State["gain"] == 0 && t.App.Dac.State["bal"] == 0, 6000), "the settings are as they came");
                Check.Same("settings ", t.Sim.Resets, "and only those");
                loop.Until(() => t.App.Dac.State["busy"] == 0);
                t.App.Dac.FactoryReset(true);
                Check.That(loop.Until(() => t.Sim.Resets == "settings eq settings ", 6000), "with its own EQs: those first");
                loop.For(3000);
            }
        }

        static void AtOnce(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.AddEq("USB", 1);
                t.AddEq("Optical", 2);
                t.App.Rules.Replace(new List<Rule> { t.Rule("USB", "input", 0.0, "eq", "USB", "vol", -30), t.Rule("Optical", "input", 1.0, "eq", "Optical") });
                t.Settle();
                t.Sim.Chatty = true;
                loop.For(2500);
                Func<string, int> until = eq =>
                {
                    int start = Environment.TickCount;
                    return loop.Until(() => t.App.Playback.Selected == eq && t.Active.Contains(eq == "USB" ? "Gain 1 dB" : "Gain 2 dB"), 3000) ? Environment.TickCount - start : 9999;
                };
                int slowest = 0;
                for (int i = 0; i < 6; i++)
                {
                    t.Sim.TurnedTo(0x7B00, (uint)(1 - i % 2));
                    slowest = Math.Max(slowest, until(i % 2 == 0 ? "Optical" : "USB"));
                    loop.For(i < 3 ? 2300 : 100);   // the last ones while the volume still goes up
                }
                Check.That(slowest < 150, "an input chosen on the DAC sets off its rule at once: " + slowest + " ms");
                // a new input can come with a new sample rate, and Windows may take its time to say so
                t.Audio.SlowMs = 500;
                t.Sim.TurnedTo(0x1107, 44100);
                t.Sim.TurnedTo(0x7B00, 1);
                loop.Until(() => t.App.Playback.Selected == "Optical");
                Check.That((DateTime.UtcNow - File.GetLastWriteTimeUtc(t.ActiveFile)).TotalMilliseconds > 400, "the EQ comes before the sample rate");
                t.Audio.SlowMs = 0;
                t.Settle();
                t.Settle();
                t.App.Actions.Write("vol", -50);
                t.App.Dac.FadeVolume(-20);
                loop.For(200);
                t.Sim.TurnedOutputTo(2, 2);
                loop.Until(() => t.App.Dac.State["mask"] == 2, 100);
                Check.Same("2 -40", t.App.Dac.State["mask"] + " " + t.App.Dac.State["vol"], "an output chosen on the DAC ends a volume change for the other one");
                t.Settle();
                Check.Near(-40, t.Sim.Decibels(3), 0.01, "which doesn't reach it");
                int began = Environment.TickCount;
                t.App.Dac.RecallScene(1);
                loop.Until(() => t.App.Dac.State["mask"] == 1);
                Check.That(Environment.TickCount - began < 450, "a scene counts as soon as it is in: " + (Environment.TickCount - began) + " ms");
                loop.For(1000);
                Check.Same(1, t.App.Dac.Scene, "and stays lit");
            }
        }

        /// Impulse responses are used as they are. One that doesn't fit the DAC's rate is reported.
        static void BigFiles(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var samples = Enumerable.Range(0, 65536).Select(i => (float)Math.Exp(-i / 4000.0)).ToArray();
                foreach (var name in new[] { "A", "B" })
                {
                    new AudioFile { SampleRate = 48000, Samples = new[] { samples, samples } }.Save(t.Folder[name + ".wav"]);
                    t.App.Profiles.Save(name, new Eq());
                    t.App.Profiles.Import(name, new[] { t.Folder[name + ".wav"] }, new List<string>(), new List<EapoProfiles.Refused>(), out _);
                    t.App.Actions.Select(name);
                }
                int start = Environment.TickCount;
                for (int i = 0; i < 4; i++) t.App.Actions.Select(i % 2 == 0 ? "A" : "B");
                Check.That(Environment.TickCount - start < 400, "switching back and forth is quick: " + (Environment.TickCount - start) / 4 + " ms each");
                Check.That(t.Active.Contains("\\B\\"), "each EQ has its own files");
                t.App.Profiles.Rename("B", "C");
                Check.That(t.Active.Contains("\\C\\") && !Directory.Exists(t.SyncedFolder("B")) && Directory.GetFiles(t.SyncedFolder("C")).Length == 2, "also with a new name");
                Check.Same(0, t.App.Profiles.InvalidFiles("C").Count, "it fits the DAC");
                t.Audio.Rate = 44100;
                t.App.Refresh();
                Check.Same("B.wav", string.Join(", ", t.App.Profiles.InvalidFiles("C")), "and does not at another rate");
                var notes = new List<string>();
                t.App.Profiles.Save("D", new Eq { Auto = true });
                var refused = new List<EapoProfiles.Refused>();
                string preset = t.Folder.Write("Room.txt", "Preamp: -3 dB\nConvolution: B.wav"), fine = t.Folder.Write("Fine.txt", "Filter 1: ON PK Fc 100 Hz Gain 5 dB Q 1");
                t.App.Profiles.Import("D", new[] { t.Folder["B.wav"], preset, fine }, notes, refused, out string channel);
                Check.Same("B.wav  48000, Room.txt B.wav 48000", string.Join(", ", refused.Select(r => r.File + " " + r.Needs + " " + r.Rate)), "a new one at another rate is refused, and what needs it");
                Check.That(notes.Count == 0 && channel == "all" && !t.App.Eqs.HasFiles("D") && t.App.Playback.Load("D").Tabs.Count == 1, "only the one that fits is added");
                t.App.Profiles.Import("D", new[] { t.Folder["B.wav"] }, notes, refused, out channel);
                Check.Same(null, channel, "and nothing if none does");
                t.App.Profiles.Delete("A");
                Check.That(!Directory.Exists(t.SyncedFolder("A")), "and they go with it");
            }
        }

        static void Eqs(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var eq = new Eq { Auto = true };
                eq.Tabs.Add(new EqTab { Filters = { new EqFilter { Gain = 6 }, new EqFilter { Fc = 50, Gain = 2 } } });
                t.App.Profiles.Save("A", eq);
                Check.Near(-6, eq.Preamp, 0.11, "automatic preamp");
                t.App.Actions.Select("A");
                Check.That(t.Active.StartsWith("Preamp: ") && t.Active.Contains("Gain 6 dB"), "Equalizer APO gets it");
                t.App.Profiles.Save("A", eq, Tuple.Create(0, 1));
                Check.That(!t.Active.Contains("Gain 6 dB") && t.Active.Contains("Gain 2 dB") && t.Active.StartsWith("Preamp: "), "one filter on its own");
                t.App.Playback.EndPreview();
                Check.That(t.Active.Contains("Gain 6 dB"), "all of it again");
                t.App.Actions.TurnEq(false);
                Check.Same("# No EQ\r\n", t.Active, "EQ off");
                t.App.Actions.TurnEq(true);

                var curves = t.App.Profiles.Curves(new[] { 1000.0 });
                Check.Near(0, curves[1][0], 0.2, "graph at the peak with the preamp");

                t.App.Profiles.Save("New profile", new Eq { Auto = true });
                var notes = new List<string>();
                string name = t.App.Profiles.Import("New profile", new[] { t.Folder.Write("HD 600.txt", "Preamp: -5 dB\nFilter 1: ON PK Fc 100 Hz Gain 5 dB Q 1\nChannel: L\nFilter 2: ON PK Fc 200 Hz Gain -3 dB Q 1") }, notes, new List<EapoProfiles.Refused>(), out string channel);
                Check.Same("HD 600 all 0", name + " " + channel + " " + notes.Count, "an untouched new EQ takes the file's name");
                var imported = t.App.Playback.Load(name);
                Check.Same("all:HD 600 L:HD 600", string.Join(" ", imported.Tabs.Select(x => x.Channel + ":" + x.Name)), "a tab in each channel the file uses");
                Check.Same("-5 False", imported.Preamp + " " + imported.Auto, "with the file's preamp");
                t.App.Profiles.Import(name, new[] { t.Folder.Write("mix.txt", "Copy: L=R") }, notes, new List<EapoProfiles.Refused>(), out channel);
                Check.That(t.App.Playback.Load("mix").Locked && notes.Count == 1, "what can't be combined becomes its own EQ");
            }
        }

        static void Reconnecting(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.AddEq("A", 3);
                t.App.Actions.Select("A");
                t.Sim.Unplugged = true;
                t.App.Dac.Look();
                loop.Until(() => !t.App.Dac.Connected);
                Check.That(!t.App.Dac.Connected && t.Active.Contains("Gain 3 dB"), "the EQ stays while the DAC is away");
                t.App.Actions.Write("vol", -10);
                t.Sim.Unplugged = false;
                t.App.Dac.Look();
                loop.Until(() => t.App.Dac.Known);
                t.Settle();
                Check.Same(-34.0, t.App.Dac.State["vol"], "back again");
                t.App.Dac.Paused = true;
                loop.Until(() => !t.App.Dac.Connected);
                Check.That(!t.App.Dac.Connected, "paused: another program can use the DAC");
                t.App.Dac.Paused = false;
                Check.That(loop.Until(() => t.App.Dac.Known), "and connected again");
            }
        }

        static void FromVersion2(Loop loop)
        {
            using (var old = new TempFolder())
            using (var t = new TestApp(loop, false))
            {
                Directory.CreateDirectory(old["EQ profiles"]);
                Directory.CreateDirectory(Path.Combine(old["EQ profiles"], "Room files"));
                File.WriteAllText(Path.Combine(old["EQ profiles"], "Room files", "room.txt"), "Preamp: -1 dB");
                File.WriteAllText(Path.Combine(old["EQ profiles"], "Room.txt"), "Include: room.txt\r\n");
                File.WriteAllText(Path.Combine(old["EQ profiles"], "HD 600.txt"), "Preamp: -5 dB\r\nFilter: ON PK Fc 100 Hz Gain 5 dB Q 1\r\n");
                old.Write("settings.json", "{\"Rules\":[{\"Conditions\":[{\"Field\":\"dx1.output\",\"Value\":2}],\"Profile\":\"HD 600\"},{\"Conditions\":[{\"Field\":\"dx1.mute\",\"Value\":1}],\"Profile\":\"\"}],\"DefaultProfile\":\"Room\",\"SwapProfiles\":[\"HD 600\"],\"EqOff\":false}");
                OldVersion.TakeOver(old.Path, t.App.Settings, t.App.Eqs);
                Check.Same("HD 600, Room", string.Join(", ", t.App.Eqs.Names()), "version 2's EQs");
                Check.That(t.App.Playback.Load("HD 600").Swap, "with their Swap L/R");
                Check.That(t.App.Playback.Load("Room").Locked && File.Exists(Path.Combine(t.App.Eqs.FilesOf("Room"), "room.txt")), "and the files they need");
                Check.Same("Room 1 2 HD 600", t.App.Settings.DefaultEq + " " + t.App.Settings.Rules.Count + " " + t.App.Settings.Rules[0].When[0].Value + " " + t.App.Settings.Rules[0].Do[0].Value, "and its rules");
                Check.That(!Directory.GetFiles(old["EQ profiles"], "~*", SearchOption.AllDirectories).Any(), "nothing is left in its folder");
            }
        }
    }
}
