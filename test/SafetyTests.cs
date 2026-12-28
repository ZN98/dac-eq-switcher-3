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
    }
}
