using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What the app can notify about. The user picks which on Settings; at first none.
    static class Notices
    {
        public const string Rules = "rules", Hotkeys = "hotkeys", Apo = "apo", Update = "update";

        /// In the order they are shown.
        public static readonly KeyValuePair<string, string>[] All =
        {
            Named(Rules, "Rules"), Named(Hotkeys, "Hotkeys"), Named(Apo, "Equalizer APO problems"), Named(Update, "Updates"),
        };

        static KeyValuePair<string, string> Named(string kind, string name) => new KeyValuePair<string, string>(kind, name);

        /// Why the EQ doesn't work.
        public static string Describe(EqualizerApo.State state)
        {
            switch (state)
            {
                case EqualizerApo.State.NotInstalled: return "Not installed";
                case EqualizerApo.State.NeedsSetup: return "Setup required";
                case EqualizerApo.State.NotOnDac: return "Not installed on the DAC";
                case EqualizerApo.State.OtherEq: return "Another EAPO EQ is on. You can disable it in App settings";
                default: return "Could not change the EAPO profile";
            }
        }

        /// What a hotkey did, in words.
        public static string Describe(App app, Hotkey hotkey)
        {
            if (hotkey.Do.All(a => !QuickMenu.Works(app, a.Type))) return "Nothing was changed";
            var words = hotkey.Do.Select(a => Describe(app, a.Type)).Where(w => w != null).ToList();
            return words.Count > 0 ? string.Join("\n", words) : "A setting was changed";
        }

        /// With a real minus sign, as in the window.
        static string Minus(object number) => number.ToString().Replace('-', '−');

        static string Describe(App app, string type)
        {
            object now = app.Get(type);
            if (now == null) return null;
            switch (type)
            {
                case "vol": return "Line out / headphones volume: " + Minus(now) + "dB";
                case "optVol": return "Optical volume: " + Minus(now) + "dB";
                case "micVol": return "Microphone volume: " + now + "%";
                default: return QuickMenu.Describe(app, type);
            }
        }
    }
}
