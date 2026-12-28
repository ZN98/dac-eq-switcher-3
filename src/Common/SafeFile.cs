using System;
using System.IO;
using System.Text;

namespace DacEqSwitcher
{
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
}
