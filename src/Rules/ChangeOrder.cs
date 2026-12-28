using System;

namespace DacEqSwitcher
{
    /// The order in which rules and hotkeys set things, however they are listed. A scene and the output come before the volume,
    /// because they change it: the DAC remembers a volume for each output. The microphone's volume comes before muting it, because
    /// the DAC unmutes it when its volume changes. The EQ comes last.
    static class ChangeOrder
    {
        static readonly string[] first = { "rate", "power", "scene", "input", "outs", "link", "gain", "filter", "vol", "optVol", "mute", "micVol" }, last = { "eqOn", "eq", "peq" };

        /// What isn't listed comes in between.
        public static double Of(string type, object value = null)
        {
            // Disable fixed level before routing to headphones. Enable it only after routing away.
            if (type == "fixed") return Of("outs") + (1.0.Equals(value) ? .5 : -.5);
            int early = Array.IndexOf(first, type);
            return early >= 0 ? early - first.Length : Array.IndexOf(last, type) + 1;
        }

        public static double Restore(string key, object before)
        {
            if (key == "link") return 1000;
            if (key == "vol" || key == "optVol") return 999;
            if (key == "fixed") return -Of("outs") + (1.0.Equals(before) ? .5 : -.5);
            return -Of(key);
        }
    }
}
