using System;
using System.IO;

namespace DacEqSwitcher
{
    /// A short log for finding out what went wrong.
    static class Log
    {
        const long MaxSize = 256 * 1024;
        static readonly object gate = new object();
        static string File => Path.Combine(AppInfo.DataFolder, "log.txt");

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
