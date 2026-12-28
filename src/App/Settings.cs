using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// What the app remembers, apart from the EQs. Anyone can read it; how it is changed is below.
    sealed class Settings
    {
        public const string NoEq = "No EQ";
        /// An EAPO profile's name in words: NoEq is only what it is stored as.
        public static string EqName(string name) => name == NoEq ? "None" : name;

        readonly string file;

        public IReadOnlyList<Rule> Rules { get; private set; } = new List<Rule>();
        public IReadOnlyList<Hotkey> Hotkeys { get; private set; } = new List<Hotkey>();
        public IReadOnlyList<Snapshot> Snapshots { get; private set; } = new List<Snapshot>();
        public string Snapshot { get; private set; }               // the one that was recalled or saved last
        public IReadOnlyList<object> Held { get; private set; } = new List<object>();   // see RuleEngine
        public bool ToldFixed { get; private set; }
        public string DefaultEq { get; private set; } = NoEq;      // the one in use, also to start with next time
        public bool EqOn { get; private set; } = true;
        public bool LocalPeq { get; private set; } = true;         // the DAC's own EQ is used instead of Equalizer APO,
        public int LastPeq { get; private set; } = 1;              // and the one that was on last
        public bool CheckUpdates { get; private set; } = true;
        public bool Notify { get; private set; }                   // whether it notifies at all,
        public IReadOnlyList<string> NotifyAbout { get; private set; } = new List<string>();   // and about what
        public bool RepairApo { get; private set; } = true;        // put Equalizer APO back when Windows removes it
        public IReadOnlyList<MenuEntry> TrayMenu { get; private set; } = QuickMenu.AtFirst;
        public string ApoSetup { get; private set; }               // how it was set up on the DAC
        public string Model { get; private set; }                  // the DAC seen last
        public string Firmware { get; private set; }
        public int? Left { get; private set; }                     // where the window was last
        public int? Top { get; private set; }
        public string LastScene { get; private set; }              // see DacControl
        public string ToldVersion { get; private set; }            // the update that was already announced

        /// Something was stored.
        public event Action Changed;

        // ------------------------------------------------------------ changing --
        // Each of these belongs to one part of the app, and the others ask that part. So there is never a second opinion about a value.

        // EqPlayback
        public void StoreEq(string name) { if (DefaultEq == name) return; DefaultEq = name; Save(); }
        public void StoreEqOn(bool on) { if (EqOn == on) return; EqOn = on; Save(); }
        public void StoreLocalPeq(bool local) { if (LocalPeq == local) return; LocalPeq = local; Save(); }
        public void StorePeq(int number) { if (LastPeq == number) return; LastPeq = number; Save(); }

        // RuleSession
        public void StoreRules(IReadOnlyList<Rule> rules) { Rules = rules; Save(); }
        public void StoreHeld(IReadOnlyList<object> held) { Held = held; Save(); }

        // HotkeyList, QuickMenu, SnapshotLibrary
        public void StoreHotkeys(IReadOnlyList<Hotkey> hotkeys) { Hotkeys = hotkeys; Save(); }
        public void StoreTrayMenu(IReadOnlyList<MenuEntry> entries) { TrayMenu = entries; Save(); }
        public void StoreSnapshots(IReadOnlyList<Snapshot> snapshots, string current) { Snapshots = snapshots; Snapshot = current; Save(); }

        // Notifications
        public void StoreNotices(bool on, IReadOnlyList<string> about) { Notify = on; NotifyAbout = about; Save(); }

        // UpdateSession
        public void StoreUpdates(bool check) { CheckUpdates = check; Save(); }
        public void StoreToldVersion(string version) { ToldVersion = version; Save(); }

        // ApoMonitor
        public void StoreRepair(bool repair) { RepairApo = repair; Save(); }
        public void StoreApoSetup(string setup) { if (ApoSetup == setup) return; ApoSetup = setup; Save(); }

        // App: the DAC it saw last
        public void StoreDac(string model, string firmware, string scene)
        {
            if (Model == model && Firmware == firmware && LastScene == scene) return;
            Model = model;
            Firmware = firmware;
            LastScene = scene;
            Save();
        }

        // Window, DacUi
        public void StorePlace(int left, int top) { if (Left == left && Top == top) return; Left = left; Top = top; Save(); }
        public void StoreToldFixed() { ToldFixed = true; Save(); }

        /// What version 2 had.
        public void TakeVersion2(Obj old, string eq, IReadOnlyList<Rule> rules)
        {
            DefaultEq = eq;
            EqOn = !old.Flag("EqOff");
            CheckUpdates = !old.Flag("NoUpdateCheck");
            RepairApo = !old.Flag("NoAutoApoRepair");
            ApoSetup = old.Str("ApoInstall");
            Rules = rules;
            Save();
        }

        /// Goes over to other settings, for a backup or a reset (see SettingsTransfer).
        public void Become(Settings other)
        {
            Rules = other.Rules; Hotkeys = other.Hotkeys; Snapshots = other.Snapshots; Snapshot = other.Snapshot; Held = other.Held; ToldFixed = other.ToldFixed;
            DefaultEq = other.DefaultEq; EqOn = other.EqOn; LocalPeq = other.LocalPeq; LastPeq = other.LastPeq;
            CheckUpdates = other.CheckUpdates; Notify = other.Notify; NotifyAbout = other.NotifyAbout; RepairApo = other.RepairApo; TrayMenu = other.TrayMenu;
            ApoSetup = other.ApoSetup; Model = other.Model; Firmware = other.Firmware; Left = other.Left; Top = other.Top; LastScene = other.LastScene; ToldVersion = other.ToldVersion;
            Save();
        }

        Settings(string file) => this.file = file;

        /// How it all is at first. What the user made is only gone with all; what was found out about the PC and the DAC stays.
        public Settings AtFirst(bool all)
        {
            var s = new Settings(file) { LastPeq = LastPeq, ApoSetup = ApoSetup, Model = Model, Firmware = Firmware, Left = Left, Top = Top, LastScene = LastScene, ToldVersion = ToldVersion, ToldFixed = ToldFixed };
            if (!all) { s.Rules = Rules; s.Hotkeys = Hotkeys; s.Snapshots = Snapshots; s.Snapshot = Snapshot; s.DefaultEq = DefaultEq; }
            return s;
        }

        /// The settings of a backup, on this PC.
        public Settings From(Obj backup)
        {
            var s = AtFirst(true);
            s.Take(backup);
            return s;
        }

        /// The file is there but another program kept it from being read. It must not be written over then.
        bool unread;

        /// These are from the copy, because the file itself could not be used.
        bool recovered;

        public static Settings Load(string file)
        {
            var otherwise = new Settings(file);
            if (!File.Exists(file)) return otherwise;
            foreach (string from in new[] { file, SafeFile.Copy(file) })
            {
                if (!File.Exists(from)) continue;
                try
                {
                    var s = new Settings(file) { unread = otherwise.unread, recovered = from != file };
                    s.TakeAll(Json.Parse(SafeFile.Read(from)) as Obj ?? throw new FormatException("There are no settings in it"));
                    if (s.recovered) Log.Write("Settings: the copy is used");
                    return s;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Log.Write("Settings could not be read: " + ex.Message);
                    otherwise.unread |= from == file;
                }
                catch (Exception ex) when (ex is FormatException || ex is InvalidCastException)
                {
                    Log.Write("Settings are damaged: " + ex.Message);
                    otherwise.recovered = true;   // so that they don't replace a copy that may be of use
                    if (from == file) PutAside(file, ".damaged");
                }
            }
            return otherwise;
        }

        static bool PutAside(string file, string ending)
        {
            try { File.Copy(file, file + ending, true); return true; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        void TakeAll(Obj o)
        {
            Take(o);
            ApoSetup = o.Str("apoSetup");
            Model = o.Str("model");
            Firmware = o.Str("firmware");
            LastScene = o.Str("lastScene");
            Snapshot = o.Str("snapshot");
            Held = o.Items("held");
            ToldFixed = o.Flag("toldFixed");
            ToldVersion = o.Str("toldVersion");
            if (o.ContainsKey("left") && o.ContainsKey("top")) { Left = o.Int("left"); Top = o.Int("top"); }
        }

        /// Everything the user can set or make, as it is stored and backed up.
        void Take(Obj o)
        {
            var rules = o.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList();
            Rule.GiveNames(rules);
            Rules = rules;
            Hotkeys = o.Items("hotkeys").OfType<Obj>().Select(Hotkey.FromJson).Where(h => h != null).ToList();
            Snapshots = o.Items("snapshots").OfType<Obj>().Select(DacEqSwitcher.Snapshot.FromJson).Where(s => s != null).ToList();
            DefaultEq = o.Str("defaultEq", NoEq);
            EqOn = o.Flag("eqOn", true);
            LocalPeq = o.Flag("localPeq");   // before there was a choice it was Equalizer APO
            LastPeq = Math.Max(1, Math.Min(3, o.Int("lastPeq")));
            CheckUpdates = o.Flag("checkUpdates", true);
            Notify = o.Flag("notifications");
            NotifyAbout = o.Items("notifyAbout").OfType<string>().ToList();
            RepairApo = o.Flag("repairApo", true);
            if (o.ContainsKey("trayMenu")) TrayMenu = o.Items("trayMenu").OfType<Obj>().Select(MenuEntry.FromJson).Where(e => e != null).ToList();
        }

        public Obj ToJson() => new Obj
        {
            ["rules"] = Rules.Select(r => (object)r.ToJson()).ToList(),
            ["hotkeys"] = Hotkeys.Select(h => (object)h.ToJson()).ToList(),
            ["snapshots"] = Snapshots.Select(s => (object)s.ToJson()).ToList(),
            ["defaultEq"] = DefaultEq, ["eqOn"] = EqOn, ["localPeq"] = LocalPeq, ["lastPeq"] = LastPeq, ["checkUpdates"] = CheckUpdates, ["notifications"] = Notify, ["notifyAbout"] = NotifyAbout.Cast<object>().ToList(), ["repairApo"] = RepairApo,
            ["trayMenu"] = TrayMenu.Select(e => (object)e.ToJson()).ToList(),
        };

        public void Save()
        {
            try
            {
                var all = ToJson();
                all["apoSetup"] = ApoSetup;
                all["model"] = Model;
                all["firmware"] = Firmware;
                all["lastScene"] = LastScene;
                all["snapshot"] = Snapshot;
                all["held"] = Held.ToList();
                all["toldFixed"] = ToldFixed;
                all["toldVersion"] = ToldVersion;
                if (Left != null) { all["left"] = Left; all["top"] = Top; }
                if (unread && !PutAside(file, ".unread")) throw new IOException("the file is still in use");
                unread = false;
                SafeFile.Write(file, Json.Write(all), !recovered);
                recovered = false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("Settings could not be saved: " + ex.Message); }
            Changed?.Invoke();
        }
    }

    static class SafeFile
    {
        const int Attempts = 20, WaitMs = 100;

        /// Where the copy of a file is.
        public static string Copy(string file) => file + ".bak";

        /// Replaces a file in one go, so that it is never left half written. copy: what was in it is kept as the copy.
        public static void Write(string file, string text, bool copy = false)
        {
            string fresh = file + ".new";
            byte[] data = new UTF8Encoding(false).GetBytes(text);
            using (var to = File.Create(fresh))
            {
                to.Write(data, 0, data.Length);
                to.Flush(true);   // on the disk itself, or it could be empty after a power cut
            }
            if (File.Exists(file)) File.Replace(fresh, file, copy ? Copy(file) : null); else File.Move(fresh, file);
        }

        /// Other programs, such as a virus scanner, may have a file for a moment.
        public static string Read(string file)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var text = new StreamReader(from)) return text.ReadToEnd();
                }
                catch (Exception ex) when (attempt < Attempts && (ex is IOException || ex is UnauthorizedAccessException)) { System.Threading.Thread.Sleep(WaitMs); }
            }
        }
    }

    /// A short log for finding out what went wrong.
    static class Log
    {
        const long MaxSize = 256 * 1024;
        static readonly object gate = new object();
        static string File => Path.Combine(App.DataFolder, "log.txt");

        /// Shows it in the program that is used for text files. False if there is none yet.
        public static bool Open()
        {
            if (!System.IO.File.Exists(File)) return false;
            Links.Open(File);
            return true;
        }

        public static void Write(string line)
        {
            lock (gate)
            {
                try
                {
                    var info = new FileInfo(File);
                    if (info.Exists && info.Length > MaxSize) info.Delete();
                    System.IO.File.AppendAllText(File, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ") + line + "\r\n");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }
    }
}
