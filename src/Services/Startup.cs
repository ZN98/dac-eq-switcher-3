using System;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace DacEqSwitcher
{
    interface IUserEnvironment
    {
        bool StartWithWindows { get; set; }
        void Migrate(Settings settings, EqStore eqs);
    }

    sealed class WindowsUser : IUserEnvironment
    {
        public bool StartWithWindows { get => Startup.On; set => Startup.On = value; }
        public void Migrate(Settings settings, EqStore eqs) => OldVersion.TakeOver(settings, eqs);
    }

    /// Whether Windows starts the app. Until 3.0.1 the entry had another name, which versions 1 and 2 use as well; it is
    /// replaced, so that only one of them is started.
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = AppInfo.Name, OldName = "DAC EQ Switcher";

        static string Command => "\"" + AppInfo.ExePath + "\" " + AppInfo.InTray;

        /// Moves an entry of 3.0.1 to the new name.
        public static void Update() { if (On) On = true; }

        public static bool On
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return new[] { Name, OldName }.Any(name => Command.Equals(key?.GetValue(name) as string, StringComparison.OrdinalIgnoreCase));
            }
            set
            {
                try
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        key.DeleteValue(OldName, false);
                        if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException) { Log.Write("Start with Windows: " + ex.Message); }
            }
        }
    }
}
