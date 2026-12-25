using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace DacEqSwitcher
{
    /// Whether Windows starts the app. Shared with versions 1 and 2, so that only one of them is started.
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "DAC EQ Switcher";

        static string Command => "\"" + App.ExePath + "\" " + Program.InTray;

        public static bool On
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return Command.Equals(key?.GetValue(Name) as string, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                try
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                        if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException) { Log.Write("Start with Windows: " + ex.Message); }
            }
        }
    }
}
