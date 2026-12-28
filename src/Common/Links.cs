using System;

namespace DacEqSwitcher
{
    static class Links
    {
        public const string EqualizerApo = "https://sourceforge.net/projects/equalizerapo/", WebView = "https://developer.microsoft.com/microsoft-edge/webview2/",
            Project = "https://github.com/ZN98/dac-eq-switcher-3";

        public static void Open(string address)
        {
            try { System.Diagnostics.Process.Start(address); }
            catch (System.ComponentModel.Win32Exception ex) { Log.Write("Opening " + address + ": " + ex.Message); }
        }
    }
}
