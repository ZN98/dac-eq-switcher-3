using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DacEqSwitcher
{
    /// The EQ profiles: one Equalizer APO text file each. Files an EQ needs (impulse responses, included
    /// files) are in a folder beside it called "name files".
    sealed class EqStore
    {
        /// Stands for no profile where the name of one is stored.
        public const string None = "No EQ";
        /// A profile's name in words.
        public static string Title(string name) => name == None ? "None" : name;

        const int MaxIncludeDepth = 10;
        readonly string folder;

        public EqStore(string folder) => this.folder = folder;

        public string Folder => folder;

        string PathOf(string name) => Path.Combine(folder, name + ".txt");
        public string FilesOf(string name) => Path.Combine(folder, name + " files");
        public bool Exists(string name) => !string.IsNullOrEmpty(name) && File.Exists(PathOf(name));
        public bool HasFiles(string name) => Directory.Exists(FilesOf(name));
        public Eq Load(string name) => EqText.Read(Decode(File.ReadAllBytes(PathOf(name))));

        public List<string> Names() => !Directory.Exists(folder) ? new List<string>()
            : Directory.GetFiles(folder, "*.txt").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

        public void Save(string name, Eq eq)
        {
            Directory.CreateDirectory(folder);
            SafeFile.Write(PathOf(name), EqText.Write(eq));
            RemoveUnusedFiles(name, eq);
        }

        /// Removes impulse responses the EQ no longer uses. A locked EQ's files may be needed in ways that can't be told from its text.
        void RemoveUnusedFiles(string name, Eq eq)
        {
            if (eq.Locked || !HasFiles(name)) return;
            var used = new HashSet<string>(eq.Tabs.SelectMany(t => t.Parts).Where(p => EqText.Command(p.Line) == "Convolution").Select(p => EqText.Argument(p.Line)), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(FilesOf(name))) if (!used.Contains(Path.GetFileName(f))) File.Delete(f);
            if (!Directory.EnumerateFileSystemEntries(FilesOf(name)).Any()) Directory.Delete(FilesOf(name));
        }

        /// It goes to the Recycle Bin.
        public void Delete(string name)
        {
            RecycleBin.Put(PathOf(name));
            if (HasFiles(name)) RecycleBin.Put(FilesOf(name));
        }

        /// with: a folder on the same drive that takes the place of this one, or null. The old EQs go to the Recycle Bin.
        public void ReplaceAll(string with)
        {
            if (Directory.Exists(folder)) RecycleBin.Put(folder);
            if (with != null) Directory.Move(with, folder);
        }

        public void Rename(string from, string to)
        {
            File.Move(PathOf(from), PathOf(to));
            if (HasFiles(from)) Directory.Move(FilesOf(from), FilesOf(to));
        }

        public void Copy(string from, string to)
        {
            File.Copy(PathOf(from), PathOf(to));
            if (HasFiles(from)) CopyFolder(FilesOf(from), FilesOf(to));
        }

        static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }

        /// Writes an EQ where the user chose, with the files it needs next to it. A file there with the same name but
        /// other contents is left alone, and the exported EQ uses a new name for its own.
        public void Export(string name, string target)
        {
            string text = EqText.Write(Load(name)), beside = Path.GetDirectoryName(target);
            if (HasFiles(name))
                foreach (var f in Directory.GetFiles(FilesOf(name)))
                {
                    string old = Path.GetFileName(f), now = AddFile(beside, f, old);
                    if (now != old) text = text.Replace(": " + old + "\r\n", ": " + now + "\r\n");
                }
            File.WriteAllText(target, text, new UTF8Encoding(false));
        }

        public string Unused(string wanted)
        {
            string name = Clean(wanted), free = name;
            for (int i = 2; Exists(free); i++) free = name + " (" + i + ")";
            return free;
        }

        public static string Clean(string name)
        {
            name = string.Concat((name ?? "").Select(c => "\\/:*?\"<>|".IndexOf(c) >= 0 || c < ' ' ? '-' : c)).Trim(' ', '.');
            return name == "" ? "EQ" : name.Length > 60 ? name.Substring(0, 60).Trim() : name;
        }

        // ------------------------------------------------------------- importing --
        /// Reads a file to add to an EQ, and copies the files it needs into that EQ's folder. notes: what the user should know.
        public Eq Import(string file, string into, List<string> notes)
        {
            string needed = FilesOf(into);
            if (AudioFile.IsAudio(file))
            {
                var eq = new Eq();
                var tab = new EqTab();
                tab.Parts.Add(new EqPart { Line = "Convolution: " + AddFile(needed, file, Path.GetFileName(file)) });
                eq.Tabs.Add(tab);
                return eq;
            }
            string text = Decode(File.ReadAllBytes(file));
            string kind = Path.GetExtension(file).ToLowerInvariant();
            if (kind == ".peace" || text.TrimStart().StartsWith("[Frequencies]")) text = Peace.Convert(text);
            else if (kind == ".csv") text = Curve(text);
            else text = BringFiles(text, Path.GetDirectoryName(Path.GetFullPath(file)), needed, notes, 0);
            return EqText.Read(text);
        }

        public static Eq Read(string file)
        {
            string text = Decode(File.ReadAllBytes(file));
            bool peace = Path.GetExtension(file).Equals(".peace", StringComparison.OrdinalIgnoreCase) || text.TrimStart().StartsWith("[Frequencies]");
            return EqText.Read(peace ? Peace.Convert(text) : text);
        }

        /// The impulse responses a file would bring along: itself, or what its Convolution lines point to.
        public static List<string> Impulses(string file)
        {
            if (AudioFile.IsAudio(file)) return new List<string> { file };
            string kind = Path.GetExtension(file).ToLowerInvariant();
            return kind == ".peace" || kind == ".csv" ? new List<string>() : ImpulsesIn(file, 0);
        }

        static List<string> ImpulsesIn(string file, int depth)
        {
            var found = new List<string>();
            foreach (var line in EqText.Lines(Decode(File.ReadAllBytes(file))))
            {
                string command = EqText.Command(line);
                if (command != "Convolution" && command != "Include" || EqText.Argument(line).IndexOf('`') >= 0) continue;
                string needs = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)), EqText.Argument(line).Replace('\\', Path.DirectorySeparatorChar));
                if (!File.Exists(needs)) continue;
                if (command == "Convolution") found.Add(needs);
                else if (depth < MaxIncludeDepth) found.AddRange(ImpulsesIn(needs, depth + 1));
            }
            return found;
        }

        /// A table of frequency and gain becomes a graphic EQ.
        static string Curve(string text)
        {
            var points = new List<string>();
            foreach (var line in EqText.Lines(text))
            {
                var cells = line.Split(line.IndexOf(';') >= 0 || line.IndexOf('\t') >= 0 ? new[] { ';', '\t' } : new[] { ',' });
                if (cells.Length >= 2 && Number(cells[0], out double hz) && Number(cells[1], out double db) && hz > 0)
                    points.Add(hz.ToString("0.##", CultureInfo.InvariantCulture) + " " + db.ToString("0.##", CultureInfo.InvariantCulture));
            }
            return points.Count == 0 ? "" : "GraphicEQ: " + string.Join("; ", points);
        }

        static bool Number(string cell, out double v) =>
            double.TryParse(cell.Trim().Trim('"').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        static string Decode(byte[] data)
        {
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(data); }
        }

        /// Copies in the files that Convolution and Include lines point to, and points the lines to the copies.
        static string BringFiles(string text, string from, string to, List<string> notes, int depth)
        {
            var o = new StringBuilder();
            foreach (var line in EqText.Lines(text))
            {
                string command = EqText.Command(line), result = line;
                if ((command == "Convolution" || command == "Include") && depth < MaxIncludeDepth)
                {
                    string value = EqText.Argument(line);
                    if (value.IndexOf('`') >= 0) BringMatching(value, from, to, notes);   // the name depends on an expression
                    else
                    {
                        string source = Path.Combine(from, value.Replace('\\', Path.DirectorySeparatorChar)), copy = null;
                        if (!File.Exists(source)) notes.Add(Path.GetFileName(source) + " was not found");
                        else if (command == "Convolution") copy = AddFile(to, source, Path.GetFileName(source));
                        else
                        {
                            string inner = BringFiles(Decode(File.ReadAllBytes(source)), Path.GetDirectoryName(Path.GetFullPath(source)), to, notes, depth + 1);
                            string temp = Path.GetTempFileName();
                            File.WriteAllText(temp, inner, new UTF8Encoding(false));
                            copy = AddFile(to, temp, Path.GetFileName(source));
                            File.Delete(temp);
                        }
                        if (copy != null) result = command + ": " + copy;
                    }
                }
                o.Append(result).Append("\r\n");
            }
            return o.ToString();
        }

        static void BringMatching(string value, string from, string to, List<string> notes)
        {
            string pattern = Regex.Replace(value, "`[^`]*`", "*");
            bool any = false;
            if (pattern.IndexOfAny(new[] { '\\', '/' }) < 0)
                foreach (var f in Directory.GetFiles(from, pattern)) { AddFile(to, f, Path.GetFileName(f)); any = true; }
            if (!any) notes.Add("Files for " + value + " were not found");
        }

        /// Copies a file into a folder and returns its name there. A different file with the same name keeps that name.
        static string AddFile(string folder, string source, string name)
        {
            Directory.CreateDirectory(folder);
            string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name), free = name;
            for (int i = 2; File.Exists(Path.Combine(folder, free)); i++)
            {
                if (SameContents(source, Path.Combine(folder, free))) return free;
                free = stem + " (" + i + ")" + extension;
            }
            File.Copy(source, Path.Combine(folder, free));
            return free;
        }

        static bool SameContents(string a, string b) =>
            new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
    }
}
