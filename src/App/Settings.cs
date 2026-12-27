using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// What the app remembers, apart from the EQs.
    sealed class Settings
    {
        public const string NoEq = "No EQ";
        /// An EAPO profile's name in words: NoEq is only what it is stored as.
        public static string EqName(string name) => name == NoEq ? "None" : name;

        readonly string file;

        public List<Rule> Rules = new List<Rule>();
        public List<Hotkey> Hotkeys = new List<Hotkey>();
        public List<Snapshot> Snapshots = new List<Snapshot>();
        public string Snapshot;               // the one that was recalled or saved last
        public string DefaultEq = NoEq;       // the one the user picked, which a rule only takes the place of while it is active
        public bool EqOn = true;
        public bool LocalPeq = true;          // the DAC's own EQ is used instead of Equalizer APO,
        public int LastPeq = 1;               // and the one that was on last
        public bool ToldFixed;                // that fixed 0 dB plays at full volume
        public bool CheckUpdates = true;
        public bool Notify;                   // whether it notifies at all,
        public List<string> NotifyAbout = new List<string>();   // and about what
        public bool RepairApo = true;         // put Equalizer APO back when Windows removes it
        public List<MenuEntry> TrayMenu = QuickMenu.AtFirst;
        public string ApoSetup;               // how it was set up on the DAC
        public string Model;                  // the DAC seen last
        public string Firmware;
        public int? Left, Top;                // where the window was last
        public List<object> Held = new List<object>();   // what goes back when the rules end that were active when the app was closed
        public string LastScene;              // see DacControl
        public string ToldVersion;            // the update that was already announced

        Settings(string file) => this.file = file;

        /// How it all is at first. What the user made is only gone with all; what was found out about the PC and the DAC stays.
        public Settings AtFirst(bool all)
        {
            var s = new Settings(file) { LastPeq = LastPeq, ApoSetup = ApoSetup, Model = Model, Firmware = Firmware, Left = Left, Top = Top, LastScene = LastScene, ToldFixed = ToldFixed, ToldVersion = ToldVersion };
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

        public static Settings Load(string file)
        {
            var s = new Settings(file);
            if (!File.Exists(file)) return s;
            try
            {
                var o = (Obj)Json.Parse(File.ReadAllText(file));
                s.Take(o);
                s.ApoSetup = o.Str("apoSetup");
                s.Model = o.Str("model");
                s.Firmware = o.Str("firmware");
                s.LastScene = o.Str("lastScene");
                s.Snapshot = o.Str("snapshot");
                s.Held = o.Items("held");
                s.ToldVersion = o.Str("toldVersion");
                s.ToldFixed = o.Flag("toldFixed");
                if (o.ContainsKey("left") && o.ContainsKey("top")) { s.Left = o.Int("left"); s.Top = o.Int("top"); }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is InvalidCastException)
            {
                Log.Write("Settings could not be read: " + ex.Message);
                try { File.Copy(file, file + ".damaged", true); } catch (IOException) { }
            }
            return s;
        }

        /// Everything the user can set or make, as it is stored and backed up.
        void Take(Obj o)
        {
            Rules = o.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList();
            Rule.GiveNames(Rules);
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
                all["held"] = Held;
                all["toldVersion"] = ToldVersion;
                all["toldFixed"] = ToldFixed;
                if (Left != null) { all["left"] = Left; all["top"] = Top; }
                SafeFile.Write(file, Json.Write(all));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("Settings could not be saved: " + ex.Message); }
        }
    }

    static class SafeFile
    {
        /// Replaces a file in one go, so that it is never left half written.
        public static void Write(string file, string text)
        {
            string fresh = file + ".new";
            File.WriteAllText(fresh, text, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(fresh, file, null); else File.Move(fresh, file);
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
