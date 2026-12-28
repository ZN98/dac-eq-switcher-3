using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// Everything the user has set and made in one file: a zip with the settings and the EQ profiles, which can be looked into.
    /// The Local PEQ profiles of the DAC are in it too, if they are known. What only fits this PC or this DAC isn't.
    static class Backup
    {
        const int Format = 1;   // goes up when an older version couldn't read it any more
        const string SettingsEntry = "settings.json", Eqs = "EQ profiles/";

        /// ownEq: the EQ to go back to while a rule sets another, or null.
        /// peqs: the Local PEQ profiles, or null.
        public static void Save(string file, Settings settings, string ownEq, bool startWithWindows, string eqs, List<Obj> peqs)
        {
            var all = settings.ToJson();
            all["backup"] = Format;
            if (ownEq != null) all["defaultEq"] = ownEq;   // not the one a rule has set for now
            all["date"] = DateTime.Now.ToString("yyyy-MM-dd");
            all["start"] = startWithWindows;
            if (peqs != null) all["localPeqs"] = peqs;
            string fresh = file + ".new";
            try
            {
                using (var zip = new ZipArchive(File.Create(fresh), ZipArchiveMode.Create))
                {
                    Add(zip, SettingsEntry, new MemoryStream(Encoding.UTF8.GetBytes(Json.Write(all))));
                    if (Directory.Exists(eqs))
                        foreach (var path in Directory.GetFiles(eqs, "*", SearchOption.AllDirectories))
                            Add(zip, Eqs + path.Substring(eqs.Length + 1).Replace('\\', '/'), File.OpenRead(path));
                }
                File.Delete(file);
                File.Move(fresh, file);
            }
            catch { File.Delete(fresh); throw; }
        }

        /// The Local PEQ profiles in what was read, or null.
        public static List<Obj> PeqsOf(Obj backup)
        {
            var peqs = backup.Items("localPeqs").OfType<Obj>().Where(p => p.Sub("L") != null && p.Sub("R") != null).ToList();
            return peqs.Count == PeqProfile.Count ? peqs : null;
        }

        static void Add(ZipArchive zip, string name, Stream from)
        {
            using (from)
            using (var to = zip.CreateEntry(name).Open()) from.CopyTo(to);
        }

        /// The settings in a backup. Throws an IOException that says why if it can't be used.
        public static Obj Read(string file) => Open(file, zip =>
        {
            using (var text = new StreamReader(zip.GetEntry(SettingsEntry)?.Open() ?? throw NotOne(file)))
            {
                var all = (Obj)Json.Parse(text.ReadToEnd());
                if (all.Int("backup") < 1) throw NotOne(file);
                if (all.Int("backup") > Format) throw new IOException("This backup needs a newer version of " + AppInfo.Name);
                return all;
            }
        });

        /// Puts the EQ profiles in a backup into a folder.
        public static void ReadEqs(string file, string into) => Open(file, zip =>
        {
            Directory.CreateDirectory(into);
            string inside = Path.GetFullPath(into) + Path.DirectorySeparatorChar;
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(Eqs) && e.Name != ""))
            {
                string path = Path.GetFullPath(Path.Combine(into, entry.FullName.Substring(Eqs.Length)));
                if (!path.StartsWith(inside)) throw NotOne(file);   // a file made to write somewhere else
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var from = entry.Open())
                using (var to = File.Create(path)) from.CopyTo(to);
            }
            return true;
        });

        static T Open<T>(string file, Func<ZipArchive, T> read)
        {
            try
            {
                using (var from = File.OpenRead(file))   // by itself: a file that is no zip would stay open
                using (var zip = new ZipArchive(from, ZipArchiveMode.Read)) return read(zip);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is FormatException || ex is InvalidCastException || ex is ArgumentException || ex is NotSupportedException) { throw NotOne(file); }
        }

        static IOException NotOne(string file) => new IOException(Path.GetFileName(file) + " is not a working backup of " + AppInfo.Name);
    }
}
