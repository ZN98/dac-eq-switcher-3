using System;

namespace DacEqSwitcher
{
    /// The order in which rules and hotkeys set things, however they are listed. A scene and the output come before the volume,
    /// because they change it: the DAC remembers a volume for each output. The microphone's volume comes before muting it, because
    /// the DAC unmutes it when its volume changes. The EQ comes last.
    static class ChangeOrder
    {
        static readonly string[] first = { "rate", "power", "scene", "input", "outs", "link", "gain", "filter", "vol", "optVol", "mute", "micVol" }, last = { "eqOn", "eq", "peq" };

        /// What isn't listed comes in between. Fixed 0 dB leaves out headphones, so it is turned off before the output is chosen, and on after it.
        public static double Of(string type, object value = null)
        {
            if (type == "fixed") return Of("outs") + (1.0.Equals(value) ? 0.5 : -0.5);
            int early = Array.IndexOf(first, type);
            return early >= 0 ? early - first.Length : Array.IndexOf(last, type) + 1;
        }
    }
}
