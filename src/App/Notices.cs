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
            Named(Rules, "Rules"), Named(Hotkeys, "Hotkeys"), Named(Apo, "Equalizer APO not working"), Named(Update, "Updates"),
        };

        static KeyValuePair<string, string> Named(string kind, string name) => new KeyValuePair<string, string>(kind, name);

        /// What a rule or hotkey itself says about notifying.
        public static bool? Own(Obj o) => o.TryGetValue("notify", out var v) && v is bool b ? b : (bool?)null;

        /// Why the EQ doesn't work.
        public static string Describe(EqualizerApo.State state)
        {
            switch (state)
            {
                case EqualizerApo.State.NotInstalled: return "It isn't installed";
                case EqualizerApo.State.NeedsSetup: return "It needs a one-time setup";
                case EqualizerApo.State.NotOnDac: return "It isn't on the DAC";
                case EqualizerApo.State.OtherEq: return "It is also applying another EQ";
                default: return "The EQ couldn't be updated";
            }
        }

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
