using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher.Tests
{
    /// Nothing the user made gets lost.
    static class SafetyTests
    {
        public static void Run(Loop loop)
        {
            SettingsFile();
            RecycleBins(loop);
            LocalPeqBackup(loop);
            Finding(loop);
            OldFirmware(loop);
            LikeToppingHome(loop);
            LocalPeqOrder(loop);
            LinkedVolumes(loop);
            RulesOfABackup(loop);
            EverySetting();
        }

        static Rule Mine(string name) => new Rule { Name = name, When = { new Condition { Type = "lock", Value = 1.0 } }, Do = { new RuleAction { Type = "bright", Value = 1.0 } } };
        static string NamesIn(Settings s) => string.Join(" ", s.Rules.Select(r => r.Name));

        static void SettingsFile()
        {
            using (var folder = new TempFolder())
            {
                AppInfo.DataFolder = folder.Path;
                string file = folder["settings.json"], good = "";
                Func<Settings> load = () => Settings.Load(file);
                load().StoreRules(new List<Rule> { Mine("One") });
                load().StoreRules(new List<Rule> { Mine("Two") });
                good = File.ReadAllText(file);
                Check.Same("Two One", NamesIn(load()) + " " + NamesIn(Settings.Load(SafeFile.Copy(file))), "what was there before is kept as a copy");

                // damaged in any way: the copy is used, and is still there after the next change
                foreach (var damage in new[] { "", "null", "[1]", new string('\0', good.Length), good.Substring(0, good.Length / 2), good.Substring(0, good.Length - 1) })
                {
                    string what = damage.Length + " characters: ";
                    File.WriteAllText(file, damage);
                    File.WriteAllText(SafeFile.Copy(file), good);
                    var s = load();
                    Check.Same("Two", NamesIn(s), what + "the copy is used");
                    Check.Same(damage, File.ReadAllText(file + ".damaged"), what + "the damaged one is kept");
                    s.StorePeq(s.LastPeq == 1 ? 2 : 1);
                    Check.Same("Two Two", NamesIn(load()) + " " + NamesIn(Settings.Load(SafeFile.Copy(file))), what + "a damaged file never becomes the copy");
                }

                File.WriteAllText(file, "x");
                File.WriteAllText(SafeFile.Copy(file), "x");
                Check.Same("", NamesIn(load()), "both damaged: as new");
                File.Delete(file);
                File.WriteAllText(SafeFile.Copy(file), good);
                Check.Same("", NamesIn(load()), "the user deleted it: as new");

                // another program has it
                File.WriteAllText(file, good);
                File.Delete(SafeFile.Copy(file));
                var has = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                new System.Threading.Timer(_ => has.Dispose()).Change(500, System.Threading.Timeout.Infinite);
                Check.Same("Two", NamesIn(load()), "for a moment: it waits");
                Settings without;
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    without = load();
                    Check.Same("", NamesIn(without), "all the time");
                    without.StorePeq(3);
                }
                Check.Same(good, File.ReadAllText(file), "it is not written over");
                without.StorePeq(2);
                Check.Same(good, File.ReadAllText(file + ".unread"), "and what was in it is kept before it is");
            }
        }

        static void RecycleBins(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                t.AddEq("Room", 3);
                Directory.CreateDirectory(t.App.Eqs.FilesOf("Room"));
                File.WriteAllText(Path.Combine(t.App.Eqs.FilesOf("Room"), "a.wav"), "sound");
                var put = new List<string>();
                var before = RecycleBin.Put;
                RecycleBin.Put = path => { put.Add(Path.GetFileName(path)); before(path); };
                t.App.Profiles.Delete("Room");
                Check.Same("Room.txt, Room files", string.Join(", ", put), "a deleted profile goes to the Recycle Bin, with its files");
                t.AddEq("Kept", 3);
                RecycleBin.Put = path => throw new IOException("no");
                try { t.App.Profiles.Delete("Kept"); } catch (IOException) { }
                RecycleBin.Put = before;
                Check.That(t.App.Eqs.Exists("Kept"), "if it can't, nothing is deleted");
            }
        }

        static void LocalPeqBackup(Loop loop)
        {
            using (var away = new TempFolder())
            {
                string file = away["Backup.zip"], older = away["Older.zip"];
                Func<TestApp, string> stored = t => string.Join("\n", t.Sim.Peqs.Select(PeqText.Of));
                string wanted;
                using (var t = new TestApp(loop))
                {
                    SimDac.SetFilter(t.Sim.Peqs[0], 0, 0, 1, 700, 6, 1, true);
                    SimDac.SetFilter(t.Sim.Peqs[2], 1, 1, 4, 90, -3.5, 0.7, false);
                    t.App.Dac.WindowOpen = true;
                    loop.Until(() => t.App.Dac.Peq.Slots != null && t.App.Dac.Peq.Slots[0].Profile.Left.Filters.Count == 1);
                    t.App.Local.Rename(1, "Speakers");
                    t.Settle();
                    wanted = stored(t);
                    t.App.Transfer.Save(file);
                    Backup.Save(older, t.App.Settings, null, false, t.App.Eqs.Folder, null);
                }
                Check.That(Backup.PeqsOf(Backup.Read(file)) != null && Backup.PeqsOf(Backup.Read(older)) == null, "whether they are in a backup");

                using (var t = new TestApp(loop))
                {
                    string first = stored(t);
                    t.App.Transfer.Restore(file);
                    t.Settle();
                    Check.Same(first, stored(t), "the DAC is only changed if that is asked for");
                    int refused = 0;
                    t.App.Local.Refused += () => refused++;
                    t.App.Transfer.Restore(file, true);
                    loop.For(2500);
                    Check.Same(wanted + " 0", stored(t) + " " + refused, "restored in the DAC");
                    Check.Same(wanted, string.Join("\n", t.App.Dac.Peq.Slots.Select(s => PeqText.Of(s.Profile))), "and shown");
                    t.App.Transfer.Restore(older, true);
                    t.Settle();
                    Check.Same(wanted, stored(t), "a backup without them leaves them");

                    // as they were before the first change
                    Check.Same(DateTime.Now.ToString("yyyy-MM-dd"), t.App.Local.FirstDay, "the day of the first copy");
                    t.App.Local.RestoreFirst(0);
                    loop.For(2500);
                    Check.Same(string.Join("\n", first.Split('\n').Take(1).Concat(wanted.Split('\n').Skip(1))), stored(t), "one profile as it was at first");
                    t.App.Local.RestoreFirst(2);
                    t.App.Local.RestoreFirst(1);
                    loop.For(2500);
                    Check.Same(first + " 0", stored(t) + " " + refused, "and the others");

                    t.Sim.Unplugged = true;
                    t.App.Dac.Look();
                    loop.Until(() => !t.App.Dac.Connected);
                    var rules = new List<Rule> { t.Rule("Stays", "lock", 1.0, "bright", 0) };
                    t.App.Rules.Replace(rules);
                    bool said = false;
                    try { t.App.Transfer.Restore(file, true); } catch (IOException) { said = true; }
                    Check.That(said && t.App.Settings.Rules.Count == 1, "without the DAC nothing is restored halfway");
                }
            }
        }

        /// Which of the connections of a USB device is used, and what happens if there is none.
        static void Finding(Loop loop)
        {
            Func<string, int, int, int, HidInterface> of = (name, page, usage, length) => new HidInterface { Path = name + page, Product = name, UsagePage = page, Usage = usage, InputLength = length, OutputLength = length };
            var keys = of("DX1 II", 12, 1, 3);
            var usual = of("DX1 II", 1, 0, 17);
            var other = of("DX1 II", 0xFF00, 1, 17);
            Func<HidInterface[], string> found = all => string.Join(" ", DacFinder.Controls(all).Select(i => i.UsagePage.ToString("X")));
            Check.Same("1", found(new[] { keys, usual }), "the usual control of a DX1 II");
            Check.Same("FF00", found(new[] { keys, other }), "the other one");
            Check.Same("1 FF00", found(new[] { other, keys, usual }), "the usual one goes first");
            Check.Same("FF00 1", string.Join(" ", DacFinder.Controls(new[] { usual, other }, usual.Path).Select(i => i.UsagePage.ToString("X"))), "unless it never answered");
            Check.Same("", found(new[] { keys, of("DX1 II", 0xFF00, 2, 17), of("DX1 II", 0xFF00, 1, 65), of("DX5 II", 0xFF00, 1, 17), of("E50 II", 1, 0, 17), of(null, 1, 0, 17) }), "nothing that isn't certain");
            foreach (var name in new[] { "DX1 II", "DX1\u2161", "TOPPING DX1 II", "Topping DX1-II", "DX1_II", "DX1\u00B2", "\uFF24\uFF38\uFF11 \uFF29\uFF29" }) Check.That(DacModel.For(name) is Dx1, "the name " + name);
            Check.That(DacModel.For("DX1") == null && DacModel.For("DX3 Pro+") == null && DacModel.For("DX5 II 2000") == null && DacModel.For(null) == null, "other models are not taken for it");
            Check.Same("None NotRecognized NotRecognized NotSupported", string.Join(" ", DacFinder.ProblemOf(new HidInterface[0]), DacFinder.ProblemOf(new[] { keys }),
                DacFinder.ProblemOf(new[] { of("E50 II", 1, 0, 17), of(null, 0, 0, 0) }), DacFinder.ProblemOf(new[] { of("E50 II", 1, 0, 17) })), "why there is none");

            foreach (var problem in new[] { DacProblem.NotRecognized, DacProblem.InUse })
                using (var t = new TestApp(loop, false))
                {
                    t.Sim.Problem = problem;
                    t.App.Start();
                    Check.That(loop.Until(() => t.App.Dac.Problem == problem) && !t.App.Dac.Connected, "it says why: " + problem);
                    t.Sim.Problem = DacProblem.None;
                    Check.That(loop.Until(() => t.App.Dac.Known, 5000) && t.App.Dac.Problem == DacProblem.None, "and it is found later without plugging it in again: " + problem);
                    t.Settle();
                }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Problem = DacProblem.NotSupported;
                t.App.Start();
                loop.Until(() => t.App.Dac.Problem == DacProblem.NotSupported);
                loop.For(10000);
                Check.That(t.Sim.Looks >= 3 && t.Sim.Looks <= 6, "it is looked for less and less often: " + t.Sim.Looks);
                t.Sim.Problem = DacProblem.None;
                t.App.Dac.Look();
                Check.That(loop.Until(() => t.App.Dac.Known, 3000), "but a DAC that is plugged in is found");
                t.Settle();
            }
        }

        /// One that never tells its volume says why nothing works, until it is updated.
        static void OldFirmware(Loop loop)
        {
            using (var t = new TestApp(loop, false))
            {
                t.Sim.OldFirmware = true;
                t.App.Start();
                Check.That(loop.Until(() => t.App.Dac.Problem == DacProblem.OldFirmware, 14000) && t.App.Dac.Connected && !t.App.Dac.Known, "firmware that is too old is recognized");
                t.Sim.Unplugged = true;
                t.App.Dac.Look();
                Check.That(loop.Until(() => !t.App.Dac.Connected) && t.App.Dac.Problem == DacProblem.None, "nothing is said about it once it is unplugged");
                t.Sim.OldFirmware = false;
                t.Sim.Unplugged = false;
                t.App.Dac.Look();
                loop.Until(() => t.App.Dac.Known);
                loop.For(4500);
                Check.Same(DacProblem.None, t.App.Dac.Problem, "and it works after an update");
            }
        }

        /// What TOPPING Home takes care of too.
        static void LikeToppingHome(Loop loop)
        {
            Func<TestApp, string> outputs = a => FormattableString.Invariant($"{a.App.Dac.State["mask"]} {a.App.Dac.State["target"]} {a.App.Dac.State["link"]} {a.App.Dac.State["fixed"]}");
            using (var t = new TestApp(loop))
            {
                // the volume to control goes along with the outputs
                t.App.Actions.Change("outs", 4.0);
                t.Settle();
                Check.Same("4 1 0 0 36", outputs(t) + " " + (t.Sim.OutputFrame(2) & 63), "only optical: its volume is controlled");
                t.App.Actions.Change("outs", 5.0);
                t.Settle();
                Check.Same("5 1 0 0", outputs(t), "it stays when line out comes on too");
                t.App.Actions.Change("outs", 2.0);
                t.Settle();
                Check.Same("2 0 0 0", outputs(t), "and goes back without optical");
                t.App.Actions.Change("outs", 5.0);
                t.App.Rules.Replace(new List<Rule> { t.Rule("Optical", "run", "x", "outs", 4) });
                t.Settle();
                t.Around.True.Add("x");
                t.App.RunRules();
                t.Settle();
                Check.Same("4 1 0 0", outputs(t), "also with a rule");
                t.Around.True.Clear();
                t.App.RunRules();
                t.Settle();
                Check.Same("5 0 0 0", outputs(t), "which puts it back when it ends");
                t.App.Rules.Replace(new List<Rule>());

                // a snapshot from before, with an output that is off as the volume to control
                t.App.Actions.Change("outs", 4.0);
                t.Settle();
                t.App.Snapshots.Save("Optical");
                t.App.Settings.Snapshots.Single().Dac["target"] = 0;
                t.App.Actions.Change("outs", 1.0);
                t.Settle();
                t.App.Snapshots.Recall("Optical");
                loop.For(1500);
                Check.Same("4 1 0 0 Optical", outputs(t) + " " + t.App.Actions.CurrentSnapshot, "an older snapshot still works");

                // after the PC slept
                int greeted = t.Sim.Greeted;
                t.App.Resumed();
                t.Settle();
                Check.That(t.Sim.Greeted > greeted && t.App.Dac.Known, "after sleep the DAC is asked for everything again");
            }
            using (var t = new TestApp(loop, false))
            {
                // fixed 0 dB from before the app was started
                t.Sim.TurnedOutputTo(8, 1 | 7 << 1 | 1 << 4);
                t.Sim.TurnedOutputTo(2, 5 | 8);
                t.App.Start();
                loop.Until(() => t.App.Dac.Known);
                t.Settle();
                t.App.Actions.Change("fixed", 0.0);
                t.Settle();
                Check.Same("7 0 1 0", outputs(t), "fixed 0 dB off: the outputs from before it, which the DAC remembers");
            }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Lost = 0x7C00;
                t.App.Start();
                loop.Until(() => t.App.Dac.Known);
                Check.That(!t.App.Dac.State.Has("optMode") && !t.App.Actions.Of("optMode").Works(), "a setting that is missing can't be used");
                Check.That(loop.Until(() => t.App.Dac.State.Has("optMode"), 6000), "and is asked for again");
                loop.For(9000);
                Check.Same(2, t.Sim.Greeted, "but not once everything is there");
            }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Format = 0x3F01;
                t.App.Start();
                Check.That(loop.Until(() => t.App.Dac.Known, 4000), "an earlier format is still used");
                t.Settle();
            }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Deaf = true;
                t.App.Start();
                Check.That(loop.Until(() => t.App.Dac.Problem == DacProblem.NotAnswering, 8000), "one that never answers");
                t.Sim.Deaf = false;
                Check.That(loop.Until(() => t.App.Dac.Known, 8000) && t.App.Dac.Problem == DacProblem.None, "and works as soon as it does");
                t.Settle();
            }
            using (var t = new TestApp(loop, false))
            {
                // plugged in, but Windows said so too early and says nothing more
                t.Sim.Unplugged = true;
                t.App.Start();
                loop.For(500);
                t.Sim.Unplugged = false;
                Check.That(loop.Until(() => t.App.Dac.Known, 8000), "a DAC is found although Windows didn't report it");
                t.Settle();
            }
            using (var t = new TestApp(loop, false))
            {
                t.Sim.Format = 3;
                t.App.Start();
                Check.That(loop.Until(() => t.App.Dac.Problem == DacProblem.NewFirmware, 8000) && !t.App.Dac.Known, "firmware that tells its outputs in another way is left alone");
                Check.Same(t.Sim.Written, 2, "and nothing is changed");
            }
        }

        /// Several profiles changed in a row each reach their own slot, whichever one is in use.
        static void LocalPeqOrder(Loop loop)
        {
            Func<int, double, PeqProfile> made = (at, gain) =>
            {
                Func<PeqProfile.Side> side = () => new PeqProfile.Side { Preamp = -gain, Filters = { new EqFilter { Type = "PK", Fc = 100 * (at + 1), Gain = gain, Q = 1, On = true } } };
                return new PeqProfile { Name = "P" + (at + 1), Left = side(), Right = side() };
            };
            Func<PeqProfile, Obj> json = p => (Obj)Json.Parse(Json.Write(p.ToJson()));
            foreach (int last in new[] { 1, 2, 3 })
                foreach (bool on in new[] { true, false })
                    using (var t = new TestApp(loop))
                    {
                        t.App.Settings.StoreLocalPeq(true);
                        t.App.Dac.WindowOpen = true;
                        loop.Until(() => t.App.Dac.Peq.Slots != null);
                        t.App.Dac.Set("peq", last);
                        t.Settle();
                        if (!on) t.App.Dac.Set("peq", 0);
                        t.Settle();
                        string with = $", with EQ{last} {(on ? "on" : "off")}", playing = (on ? last : 0).ToString();
                        Func<string> stored = () => string.Join("\n", t.Sim.Peqs.Select(PeqText.Of)) + " " + t.Sim.Peq;
                        int refused = 0;
                        t.App.Local.Refused += () => refused++;

                        var wanted = Enumerable.Range(0, 3).Select(at => made(at, 3)).ToList();
                        t.App.Local.Restore(wanted.Select(json).ToList());
                        loop.For(2500);
                        Check.Same(string.Join("\n", wanted.Select(PeqText.Of)) + " " + playing, stored(), "every profile is restored in its own slot" + with);

                        var order = new Random(last * 2 + (on ? 1 : 0));
                        for (int i = 0; i < 40; i++)
                        {
                            int at = order.Next(3);
                            wanted[at] = made(at, order.Next(1, 12));
                            t.App.Local.Save(at, json(wanted[at]));
                            loop.For(order.Next(3) * 15);
                        }
                        // another one chosen in the middle of it
                        if (on) { t.App.Dac.Set("peq", last % 3 + 1); playing = (last % 3 + 1).ToString(); }
                        wanted[last - 1] = made(last - 1, 11.5);
                        t.App.Local.Save(last - 1, json(wanted[last - 1]));
                        loop.For(3500);
                        Check.Same(string.Join("\n", wanted.Select(PeqText.Of)) + " " + playing, stored(), "and every change goes to its own" + with);
                        Check.Same(0, refused, "nothing is refused" + with);
                    }
        }

        /// The optical volume follows when a rule raises a linked volume, and both go back.
        static void LinkedVolumes(Loop loop)
        {
            using (var t = new TestApp(loop))
            {
                var dac = t.App.Dac;
                Func<string> now = () => FormattableString.Invariant($"{dac.State["vol"]} {dac.State["optVol"]} {t.Sim.Decibels(6)}");
                dac.Set("mask", 5);
                t.Settle();
                dac.Set("vol", -14);
                dac.Set("optVol", -24);
                t.Settle();
                dac.Set("link", 1);
                t.Settle();
                foreach (var wanted in new[] { new[] { "optVol", "-15", "-5 -15 -15" }, new[] { "vol", "-5", "-5 -15 -15" } })
                {
                    t.App.Rules.Replace(new List<Rule> { t.Rule("Louder", "run", "x", wanted[0], double.Parse(wanted[1])) });
                    t.Around.True.Add("x");
                    t.App.RunRules();
                    loop.For(300);
                    Check.Same(-15.0, dac.OpticalVolume, "where the optical volume goes is known at once");
                    loop.For(1700);
                    Check.Same(wanted[2], now(), "a rule raises linked volumes: " + wanted[0]);
                    t.Around.True.Clear();
                    t.App.RunRules();
                    loop.For(1500);
                    Check.Same("-14 -24 -24", now(), "and both go back when it ends: " + wanted[0]);
                }
            }
        }

        /// A rule for when a program is not open doesn't start before it is known what is open.
        static void RulesOfABackup(Loop loop)
        {
            using (var away = new TempFolder())
            using (var t = new TestApp(loop))
            {
                t.AddEq("A", 3);
                t.App.Actions.Select("A");
                var closed = t.Rule("Closed", "run", "game.exe", "bright", 2);
                closed.When[0].Not = true;
                t.Around.True.Add("game.exe");
                t.App.Rules.Replace(new List<Rule> { closed, t.Rule("Profile", "eq", "A", "filter", 1) });
                t.App.Transfer.Save(away["Backup.zip"]);
                t.App.Rules.Replace(new List<Rule>());
                t.Settle();
                bool started = false;
                t.App.Rules.Transition += (before, after) => started |= after.Any(r => r.Name == "Closed");
                t.App.Transfer.Restore(away["Backup.zip"]);
                t.Settle();
                Check.That(!started && t.App.Rules.Live.Count == 1, "restoring a backup starts only the rules that apply");
            }
        }

        /// None is forgotten when the app goes over to other settings.
        static void EverySetting()
        {
            using (var folder = new TempFolder())
            {
                var all = typeof(Settings).GetProperties().Where(p => p.CanWrite).ToList();
                Settings from = Settings.Load(folder["a.json"]), to = Settings.Load(folder["b.json"]);
                foreach (var p in all)
                {
                    object value = p.GetValue(from);
                    if (p.PropertyType == typeof(bool)) value = !(bool)value;
                    else if (p.PropertyType == typeof(string)) value = p.Name;
                    else if (p.PropertyType == typeof(int) || p.PropertyType == typeof(int?)) value = 3;
                    else value = Activator.CreateInstance(typeof(List<>).MakeGenericType(p.PropertyType.GetGenericArguments()));
                    p.SetValue(from, value);
                }
                to.Become(from);
                Check.Same("", string.Join(", ", all.Where(p => !Equals(p.GetValue(from), p.GetValue(to))).Select(p => p.Name)), "every setting is taken over");
                Check.That(all.Count >= 22, "all of them are looked at");
            }
        }
    }
}
