using System;
using System.IO;
using System.Reflection;

namespace DacEqSwitcher
{
    /// What the app is called, where it is and where it keeps its files.
    static class AppInfo
    {
        public const string Name = "DAC Control";
        public const string InTray = "--tray", AfterUpdate = "--updated";   // what it can be started with
        public static string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DAC EQ Switcher 3");
        public static string ExePath => Assembly.GetEntryAssembly().Location;
    }
}
