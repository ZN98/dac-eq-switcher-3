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

        readonly string file;

        public List<Rule> Rules = new List<Rule>();
        public List<Hotkey> Hotkeys = new List<Hotkey>();
        public string DefaultEq = NoEq;       // when no rule sets one
        public bool EqOn = true;
        public bool LocalPeq;                 // the DAC's own EQ is used instead of Equalizer APO,
        public int LastPeq = 1;               // and the one that was on last
        public bool CheckUpdates = true;
        public bool Notify;                   // whether it notifies at all,
        public List<string> NotifyAbout = new List<string>();   // and about what
        public bool RepairApo = true;         // put Equalizer APO back when Windows removes it
        public List<MenuEntry> TrayMenu = QuickMenu.AtFirst;
        public string ApoSetup;               // how it was set up on the DAC
        public string Model;                  // the DAC seen last
        public string Firmware;
        public int? Left, Top;                // where the window was last
        public string LastScene;              // see DacControl
        public string ToldVersion;            // the update that was already announced

        Settings(string file) => this.file = file;

        public static Settings Load(string file)
        {
            var s = new Settings(file);
            if (!File.Exists(file)) return s;
            try
            {
                var o = (Obj)Json.Parse(File.ReadAllText(file));
                s.Rules = o.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList();
                Rule.GiveNames(s.Rules);
                s.Hotkeys = o.Items("hotkeys").OfType<Obj>().Select(Hotkey.FromJson).Where(h => h != null).ToList();
                s.DefaultEq = o.Str("defaultEq", NoEq);
                s.EqOn = o.Flag("eqOn", true);
                s.LocalPeq = o.Flag("localPeq");
                s.LastPeq = Math.Max(1, Math.Min(3, o.Int("lastPeq")));
                s.CheckUpdates = o.Flag("checkUpdates", true);
                s.Notify = o.Flag("notifications");
                s.NotifyAbout = o.Items("notifyAbout").OfType<string>().ToList();
                s.RepairApo = o.Flag("repairApo", true);
                if (o.ContainsKey("trayMenu")) s.TrayMenu = o.Items("trayMenu").OfType<Obj>().Select(MenuEntry.FromJson).Where(e => e != null).ToList();
                s.ApoSetup = o.Str("apoSetup");
                s.Model = o.Str("model");
                s.Firmware = o.Str("firmware");
                s.LastScene = o.Str("lastScene");
                s.ToldVersion = o.Str("toldVersion");
                if (o.ContainsKey("left") && o.ContainsKey("top")) { s.Left = o.Int("left"); s.Top = o.Int("top"); }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is InvalidCastException)
            {
                Log.Write("Settings couldn't be read: " + ex.Message);
                try { File.Copy(file, file + ".damaged", true); } catch (IOException) { }
            }
            return s;
        }

        public void Save()
        {
            try
            {
                var all = new Obj
                {
                    ["rules"] = Rules.Select(r => (object)r.ToJson()).ToList(),
                    ["hotkeys"] = Hotkeys.Select(h => (object)h.ToJson()).ToList(),
                    ["defaultEq"] = DefaultEq, ["eqOn"] = EqOn, ["localPeq"] = LocalPeq, ["lastPeq"] = LastPeq, ["checkUpdates"] = CheckUpdates, ["notifications"] = Notify, ["notifyAbout"] = NotifyAbout.Cast<object>().ToList(), ["repairApo"] = RepairApo,
                    ["trayMenu"] = TrayMenu.Select(e => (object)e.ToJson()).ToList(), ["apoSetup"] = ApoSetup, ["model"] = Model, ["firmware"] = Firmware, ["lastScene"] = LastScene, ["toldVersion"] = ToldVersion,
                };
                if (Left != null) { all["left"] = Left; all["top"] = Top; }
                SafeFile.Write(file, Json.Write(all));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("Settings couldn't be saved: " + ex.Message); }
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
