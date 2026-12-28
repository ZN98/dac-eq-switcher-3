using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// Takes over EQs, rules and settings from version 2, once. Version 2's own files stay as they are.
    static class OldVersion
    {
        static readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DacEqSwitcher");

        public static void TakeOver(Settings settings, EqStore eqs) => TakeOver(folder, settings, eqs);

        public static void TakeOver(string from, Settings settings, EqStore eqs)
        {
            try
            {
                string file = Path.Combine(from, "settings.json"), profiles = Path.Combine(from, "EQ profiles");
                var old = File.Exists(file) ? (Obj)Json.Parse(File.ReadAllText(file)) : new Obj();
                if (Directory.Exists(from)) settings.LocalPeq = false;   // version 2 only had Equalizer APO
                if (Directory.Exists(profiles)) TakeEqs(profiles, new HashSet<string>(old.Items("SwapProfiles").OfType<string>()), eqs);

                settings.DefaultEq = Known(eqs, old.Str("DefaultProfile"));
                settings.EqOn = !old.Flag("EqOff");
                settings.CheckUpdates = !old.Flag("NoUpdateCheck");
                settings.RepairApo = !old.Flag("NoAutoApoRepair");
                settings.ApoSetup = old.Str("ApoInstall");
                settings.Rules = old.Items("Rules").OfType<Obj>().Select(r => TakeRule(r, eqs)).Where(r => r != null).ToList();
                Rule.GiveNames(settings.Rules);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is InvalidCastException)
            {
                Log.Write("Version 2 settings: " + ex.Message);
            }
        }

        static void TakeEqs(string profiles, HashSet<string> swapped, EqStore eqs)
        {
            foreach (var path in Directory.GetFiles(profiles, "*.txt"))
            {
                string name = Path.GetFileNameWithoutExtension(path), files = Path.Combine(profiles, name + " files");
                var notes = new List<string>();
                // the files an EQ needs are in its own folder; read from there, its lines point to the right places
                string text = Path.Combine(Directory.Exists(files) ? files : profiles, "~" + name + ".txt");
                File.Copy(path, text, true);
                try
                {
                    var eq = eqs.Import(text, name, notes);
                    eq.Swap |= swapped.Contains(name);
                    eqs.Save(name, eq);
                }
                finally { File.Delete(text); }
                foreach (var n in notes) Log.Write(name + ": " + n);
            }
        }

        static string Known(EqStore eqs, string name) => eqs.Exists(name) ? name : Settings.NoEq;

        /// Version 2's rules only set the EQ. Null if a rule waits for something that rules can't any more.
        static Rule TakeRule(Obj old, EqStore eqs)
        {
            var rule = new Rule { Do = { new RuleAction { Type = "eq", Value = Known(eqs, old.Str("Profile")) } } };
            double outputs = 0;
            foreach (var c in old.Items("Conditions").OfType<Obj>())
            {
                double value = c.Num("Value");
                string field = c.Str("Field", "");
                switch (field.Substring(field.IndexOf('.') + 1))
                {
                    case "output": if (field.StartsWith("dx1")) outputs += value; else rule.When.Add(new Condition { Type = "out", Value = value }); break;
                    case "opticalOut": outputs += 4 * value; break;
                    case "input": rule.When.Add(new Condition { Type = "input", Value = value }); break;
                    case "gain": rule.When.Add(new Condition { Type = "gain", Value = value }); break;
                    default: Log.Write("A version 2 rule for " + field + " was not taken over"); return null;
                }
            }
            if (outputs > 0) rule.When.Insert(0, new Condition { Type = "out", Value = outputs });
            return rule.When.Count > 0 ? rule : null;
        }
    }
}
