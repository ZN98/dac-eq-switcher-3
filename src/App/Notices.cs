using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What the app can notify about. The user picks which on Settings; at first none.
    static class Notices
    {
        public const string Rules = "rules", Hotkeys = "hotkeys", Dac = "dac", Apo = "apo", Update = "update";

        /// In the order they are shown.
        public static readonly KeyValuePair<string, string>[] All =
        {
            Named(Rules, "Rule starts or ends"), Named(Hotkeys, "Hotkey is used"), Named(Dac, "DAC connects or disconnects"),
            Named(Apo, "Equalizer APO is restored"), Named(Update, "Update is available"),
        };

        static KeyValuePair<string, string> Named(string kind, string name) => new KeyValuePair<string, string>(kind, name);

        /// What a hotkey did, in words.
        public static string Describe(App app, Hotkey hotkey)
        {
            var words = hotkey.Do.Select(a => Describe(app, a.Type)).Where(w => w != null).ToList();
            return words.Count > 0 ? string.Join("\n", words) : "A setting was changed";
        }

        static string Describe(App app, string type)
        {
            object now = app.Get(type);
            if (now == null) return null;
            switch (type)
            {
                case "vol": return "Volume: " + now + " dB";
                case "optVol": return "Optical volume: " + now + " dB";
                case "micVol": return "Microphone volume: " + now + "%";
                default: return QuickMenu.Describe(app, type);
            }
        }
    }
}
