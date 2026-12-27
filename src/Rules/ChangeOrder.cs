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
        public static int Of(string type)
        {
            int early = Array.IndexOf(first, type);
            return early >= 0 ? early - first.Length : Array.IndexOf(last, type) + 1;
        }
    }
}
