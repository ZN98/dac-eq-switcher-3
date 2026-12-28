using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace DacEqSwitcher.Tests
{
    /// Contracts observed in DAC Control test.exe that were absent from the earlier source release.
    static class RebuildTests
    {
        public static void Run(Loop loop)
        {
            InterfaceAssets();
            Codec();
            LocalEdits(loop);
            Snapshots(loop);
            MutedMic(loop);
            Automation(loop);
            Catalog(loop);
            Check.That(AudioDevices.IsDac("Speakers (DX-1 Ⅱ)", "", "DX1 II"), "roman numerals in device names");
            Check.That(AudioDevices.IsDac("Speakers", @"USB\VID_152a&PID_8750", "DX1 II"), "renamed Windows endpoint");
            Check.That(!AudioDevices.IsDac("Speakers", null, "DX1 II"), "unrelated endpoint");
        }

        // The interface files as they were last reviewed. After a deliberate change, update test/ui.sha256.
        static void InterfaceAssets()
        {
            var actual = new HashSet<string>(Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(name => name.StartsWith("ui.", StringComparison.Ordinal) && name != "ui.sha256.baseline"));
            using (var manifest = new StreamReader(Resources.Open("ui.sha256.baseline")))
            using (var digest = SHA256.Create())
            {
                string line;
                while ((line = manifest.ReadLine()) != null)
                {
                    string name = line.Substring(66);
                    using (var resource = Resources.Open(name))
                    {
                        string hash = resource == null ? "" : BitConverter.ToString(digest.ComputeHash(resource)).Replace("-", "").ToLowerInvariant();
                        Check.Same(line.Substring(0, 64), hash, "embedded interface file " + name);
                    }
                    actual.Remove(name);
                }
            }
            Check.Same(0, actual.Count, "no extra interface files");
        }

        static void Codec()
        {
            var words = new uint[75];
            words[3] = 0xAB000000;
            words[4] = 1;
            words[5] = 1u << 24;
            words[8] = 0x00DD0101; // enabled PK, signed gain -3.5 dB
            words[9] = 1000;
            words[10] = 14100;
            words[38] = 42; // undocumented band
            words[74] = 99;
            var slot = PeqSlot.Decode(words);
            Check.Same(-6.0, slot.Profile.Left.Preamp, "fixed point preamp");
            Check.Same(-3.5, slot.Profile.Left.Filters.Single().Gain, "negative gain");
            Check.Same(1.41, slot.Profile.Left.Filters.Single().Q, "filter Q");
            Check.That(!slot.Profile.Both && slot.Profile.Right.Filters.Count == 0, "separate channels");
            slot.Rename("A\nB\tC123456789012345");
            Check.Same("ABC12345678901", slot.Profile.Name, "device name limit");
            Check.Same(0xAB000000u, slot.Words[3] & 0xFF000000, "reserved name byte");
            var changed = PeqSlot.Decode(words).Profile;
            changed.Left.Filters[0].Gain = -4;
            var update = slot.Edit(changed);
            Check.That(update.Keys.SequenceEqual(new[] { 0x9101 }), "only one filter written");
            Check.Same(unchecked((uint)-40), update[0x9101][2], "signed register gain");
            Check.That(slot.Words[38] == 42 && slot.Words[74] == 99, "reserved fields preserved");
            Check.Same(0, slot.Edit(changed).Count, "no traffic for identical edit");
            Check.That(PeqSlot.Decode(new uint[73]) == null, "short bank rejected");
            words[8] = 0xff01;
            Check.That(PeqSlot.Decode(words) == null, "unsupported active filter fails closed");

            var receiver = new PeqBank();
            var partial = new SimPeq();
            int results = 0;
            void Deliver(int cmd, uint value, int index, int count)
            {
                var result = receiver.Receive(new Frame { Cmd = cmd, Value = value, Index = index, Count = count });
                if (result == null) return;
                results++;
                Check.Same("EQ1,EQ2,EQ3", string.Join(",", result.Select(p => p.Profile.Name)), "bank order");
            }
            partial.Read((cmd, value, index, count) => { if (index != 30) Deliver(cmd, value, index, count); });
            Check.Same(0, results, "no partial bank is published");
            partial.Read(Deliver);
            Check.Same(1, results, "resume on the next complete report");

            var eq = new Eq();
            var tab = new EqTab { Channel = "R" };
            eq.Tabs.Add(tab);
            for (int i = 0; i < 11; i++) tab.Filters.Add(new EqFilter { Gain = 1 });
            Check.That(PeqProfile.Import("Test", eq, out var rejected) != null && rejected == null, "no partial import on capacity error");
            tab.Filters.RemoveAt(10);
            Check.That(PeqProfile.Import("Test", eq, out var ok) == null && ok.Right.Filters.Count == 10 && ok.Left.Filters.Count == 0, "ten filters on one channel");
            eq.Preamp = -13;
            Check.That(PeqProfile.Import("Test", eq, out _) != null, "invalid preamp rejected");
        }

        static void LocalEdits(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var app = t.App;
                app.Actions.UseLocal(true);
                app.Actions.SelectLocal(1);
                t.Settle();
                Check.That(loop.Until(() => app.Local.Editable), "complete local bank available");
                string archive = Path.Combine(AppInfo.DataFolder, "Local PEQ at first.json");
                string original = File.ReadAllText(archive);
                var saved = ((Obj)Json.Parse(original)).Items("profiles").Cast<Obj>().ToList();
                Check.That(saved.Count == 3 && saved.All(p => p.Items("stored").Count() == 78), "original device words archived");
                var filter = new Obj { ["t"] = "PK", ["q"] = 1.41, ["g"] = -2.5, ["fc"] = 1000.0, ["on"] = true };
                var side = new Obj { ["pre"] = -3.5, ["f"] = new List<object> { filter } };
                var edit = new Obj { ["both"] = true, ["L"] = side };
                var profiles = t.Sim.Peqs;
                int refusals = 0;
                app.Local.Refused += () => refusals++;
                app.Local.Save(1, edit);
                app.Local.Rename(1, "Nearfield");
                loop.For(1900);
                Check.Same(0, refusals, "matching readback");
                Check.That(app.Dac.State["peqsRead"] >= 2, "complete bank reads exposed to the interface");
                Check.Same(0x00E70101u, profiles[1][8], "edited the intended slot");
                Check.Same(profiles[1][8], profiles[1][41], "linked filter written on both channels");
                Check.That(profiles[1][5] == profiles[1][7] && profiles[1][5] > 0, "linked preamp registers");
                Check.That((profiles[0][8] & 1) == 0 && (profiles[2][8] & 1) == 0, "other slots unchanged");
                app.Local.Save(2, edit);
                loop.For(1900);
                Check.Same(2u, t.Sim.Peq, "inactive edit restores playback");
                Check.Same(0x00E70101u, profiles[2][8], "inactive edit goes to the right slot");
                Check.Same(0, refusals, "inactive edit confirmed");
                t.Sim.KeepsPeqs = true;
                app.Local.Rename(1, "Rejected");
                Check.That(loop.Until(() => refusals == 1), "failed write reported");
                Check.Same("Nearfield", app.Dac.Peq.Slots[1].Profile.Name, "readback replaces the refused edit");
                Check.Same(original, File.ReadAllText(archive), "first-read copy was not overwritten");
                File.Delete(archive);
                bool blocked = false;
                try { app.Local.Save(0, edit); } catch (IOException) { blocked = true; }
                Check.That(blocked && !app.Local.Editable, "editing disabled without an archive");
            }
        }

        static void Snapshots(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var app = t.App;
                t.AddEq("Room", 2);
                app.Actions.Select("Room");
                app.Audio.SetFormat(44100, 16);
                app.Actions.Write("vol", -40);
                t.Settle();
                app.Snapshots.Save("Desk");
                var desk = app.Settings.Snapshots.Single();
                Check.That(!desk.Dac.ContainsKey("power") && !desk.Dac.ContainsKey("mute") && !desk.Dac.ContainsKey("micMute"), "snapshot omits transient settings");
                app.Actions.Write("vol", -45);
                Check.Same("Desk", app.Actions.CurrentSnapshot, "volume alone leaves snapshot active");
                app.Profiles.Rename("Room", "Studio");
                Check.Same("Studio", desk.Eq, "renaming a preset maintains its snapshot");
                app.Audio.SetFormat(96000, 24);
                app.Actions.UseLocal(true);
                app.Actions.SelectLocal(2);
                t.Settle();
                Check.Same(null, app.Actions.CurrentSnapshot, "changing EQ source clears active indicator");
                app.Snapshots.Save("Mobile");
                app.Snapshots.Recall("Desk");
                t.Settle();
                Check.That(!app.Playback.Local && app.Playback.Selected == "Studio" && app.Playback.On, "restores EAPO profile");
                Check.That(t.Audio.Rate == 44100 && t.Audio.Bits == 16, "restores Windows format");
                Check.Same(-40.0, app.Dac.Volume, "recalls volume");
                app.Snapshots.Recall("Mobile");
                t.Settle();
                Check.That(app.Playback.Local && t.Sim.Peq == 3 && app.Actions.CurrentSnapshot == "Mobile", "recalls local profile and source");
                app.Snapshots.Save("Mobile");
                Check.Same(2, app.Settings.Snapshots.Count, "saving again replaces in place");
                var action = new QuickAction { Type = "snapshot", Value = "Mobile" };
                app.HotkeyList.Replace(new List<Hotkey> { new Hotkey { Key = 120, Do = { action } } });
                app.Menu.Replace(app.Settings.TrayMenu.Concat(new[] { new MenuEntry { Do = { new QuickAction { Type = "snapshot", Value = "Mobile" } } } }).ToList());
                app.Snapshots.Rename("Mobile", "Travel");
                Check.That("Travel".Equals(action.Value) && "Travel".Equals(app.Settings.TrayMenu.Last().Do[0].Value), "renamed references");
                string file = t.Folder["backup.zip"];
                app.User.StartWithWindows = true;
                app.Transfer.Save(file);
                app.Snapshots.Delete("Travel");
                Check.That(!app.Settings.Hotkeys.Any() && !app.Settings.TrayMenu.SelectMany(e => e.Do).Any(a => "Travel".Equals(a.Value)), "removed references");
                app.User.StartWithWindows = false;
                app.Transfer.Restore(file);
                Check.That(app.User.StartWithWindows && app.Settings.Snapshots.Count == 2, "backup restores snapshots and simulated startup");
                Check.Same("Travel", app.Settings.Hotkeys.Single().Do.Single().Value, "backup restores hotkey reference");
                var fixedLevel = new Snapshot { Dac = { ["fixed"] = 1, ["vol"] = -20, ["optVol"] = -22, ["unused"] = 42 } };
                Check.That(fixedLevel.ValuesFor(new Dx1()).Keys.SequenceEqual(new[] { "fixed" }), "fixed playback ignores volume and unknown keys");
            }
        }

        static void MutedMic(Loop loop)
        {
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Modern = true;
                t.App.Start();
                Check.That(loop.Until(() => t.App.Audio.MicVolume == 70), "hardware microphone ready");
                t.App.Snapshots.Save("Voice");
                t.App.Audio.SetLevel(35);
                t.Settle();
                t.App.Audio.Mute(true);
                t.Settle();
                t.App.Snapshots.Recall("Voice");
                t.Settle();
                Check.That(t.Sim.MicMuted == 1 && t.Sim.MicVolume == 35, "recall cannot unmute the microphone");
                t.App.Audio.Mute(false);
                t.Settle();
                Check.That(t.Sim.MicMuted == 0 && t.Sim.MicVolume == 70, "restore mic volume after deliberate unmute");
            }
        }

        /// Every setting is described once, for both DACs.
        static void Catalog(Loop loop)
        {
            foreach (var model in new DacModel[] { new Dx1(), new Dx5() })
            {
                Check.Same("", string.Join(" ", model.Settings.GroupBy(s => s.Key).Where(g => g.Count() > 1).Select(g => g.Key)), model.Name + ": described once");
                Check.Same("", string.Join(" ", model.Settings.Where(s => s.Kind == SettingKind.List && s.Options.Count < 2).Select(s => s.Key)), model.Name + ": lists have choices");
                Check.Same("", string.Join(" ", model.SnapshotKeys.Where(k => k != "mask" && !k.StartsWith("cyc") && model.Settings.All(s => s.Key != k))), model.Name + ": all that a snapshot saves");
            }
            using (var t = new TestApp(loop))
            {
                var actions = t.App.Actions;
                Check.Same("", string.Join(" ", actions.All.Where(i => actions.Of(i.Key).Info.Name != i.Name).Select(i => i.Key)), "found by their key");
                actions.Write("standby", 1);
                actions.Write("bal", -1.5);
                actions.Write("vol", -45);
                t.Settle();
                Check.Same("Auto standby: 5min|Line out / headphones balance: L 1.5dB|Line out / headphones volume: −45dB|DAC power: On",
                    string.Join("|", new[] { "standby", "bal", "vol", "power" }.Select(k => actions.Of(k).Now())), "in words");
                Check.Same(null, actions.Of("nothing").Now(), "one that does not exist");
                actions.Write("mask", 1);
                actions.Write("fixed", 1);
                t.Settle();
                Check.Same("Line out, Optical, Line out + optical", string.Join(", ", actions.Of("outs").OptionsNow.Select(o => o.Value)), "outputs at fixed 0 dB");
                Check.That(!actions.Of("gain").Works() && !actions.Of("peq").Works(), "what does nothing now");
            }
        }

        static void Automation(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var first = t.Rule("Input", "input", 0.0, "gain", 1);
                var other = t.Rule("Gain", "gain", 1.0, "input", 1);
                Check.Same("Gain", RuleLoops.Find(new[] { first, other }, 0), "editor identifies conflicting rule");
                other.On = false;
                Check.Same(null, RuleLoops.Find(new[] { first, other }, 0), "disabled rules do not conflict");
                t.App.Actions.Write("bright", 2);
                t.App.Snapshots.Save("Bright");
                t.Around.True.Add("lock");
                var rule = t.Rule("Dim", "lock", 1.0, "bright", 0);
                t.App.Rules.Replace(new List<Rule> { rule });
                Check.Same(0.0, t.App.Dac.State["bright"], "active rule controls the display");
                t.App.Snapshots.Recall("Bright");
                t.App.RunRules();
                Check.That(t.App.Rules.Overridden(rule, "bright") && t.App.Dac.State["bright"] == 2, "recall takes priority over active rule");
                t.Around.True.Clear();
                t.App.RunRules();
                t.Around.True.Add("lock");
                t.App.RunRules();
                Check.Same(0.0, t.App.Dac.State["bright"], "rule acts again when its condition returns");
                t.App.Actions.Write("mask", 2);
                t.App.Actions.Set("fixed", 1.0);
                Check.Same(0.0, t.App.Dac.State["fixed"], "fixed 0 dB is refused for headphones alone");
                Check.That(ChangeOrder.Of("fixed", 0.0) < ChangeOrder.Of("outs") && ChangeOrder.Of("outs") < ChangeOrder.Of("fixed", 1.0), "safe output order");
            }
        }
    }
}
