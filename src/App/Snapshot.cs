using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Everything at once under a name: the DAC's settings, the EQ and what Windows sends. EQs aren't copied, only which one it is.
    sealed class Snapshot
    {
        public string Name;
        public Dictionary<string, double> Dac = new Dictionary<string, double>();   // the volumes too
        public double? MicVolume;
        public bool LocalPeq, EqOn;
        public string Eq;          // the EAPO profile, or null with Local PEQ
        public int Peq;            // which of the DAC's own, from 1; 0 with Equalizer APO
        public int Rate, Bits;     // 0: not known

        static readonly string[] volumes = { "vol", "optVol" };

        /// What it doesn't save, as rules name it.
        static readonly HashSet<string> left = new HashSet<string> { "mute", "micMute", "power" };
        public static bool Saves(string type) => !left.Contains(type);

        /// How everything is now.
        public static Snapshot Of(App app, string name)
        {
            var dac = app.Dac;
            var s = new Snapshot { Name = name, LocalPeq = app.UsesPeq, EqOn = app.EqOn, Rate = app.SampleRate, Bits = app.BitDepth, MicVolume = app.MicVolume };
            foreach (var key in dac.Model.SnapshotKeys.Concat(volumes).Where(dac.State.Has)) s.Dac[key] = dac.State[key];
            s.Dac["vol"] = dac.Volume;
            if (s.LocalPeq) s.Peq = app.PeqAt + 1; else s.Eq = app.Eq;
            return s;
        }

        /// Whether everything is as it says. Volumes don't count: they are changed all the time.
        public bool IsNow(App app) => app.Dac.Known && LocalPeq == app.UsesPeq && EqOn == app.EqOn && (LocalPeq ? Peq == app.PeqAt + 1 : Eq == app.Eq)
            && (Rate == 0 || Rate == app.SampleRate && Bits == app.BitDepth) && Dac.All(v => volumes.Contains(v.Key) || app.Dac.State.Has(v.Key) && app.Dac.State[v.Key] == v.Value);

        public Obj ToJson()
        {
            var dac = new Obj();
            foreach (var v in Dac) dac[v.Key] = v.Value;
            return new Obj { ["name"] = Name, ["dac"] = dac, ["micVol"] = MicVolume, ["localPeq"] = LocalPeq, ["eqOn"] = EqOn, ["eq"] = Eq, ["peq"] = Peq, ["rate"] = Rate, ["bits"] = Bits };
        }

        /// Null if it isn't one.
        public static Snapshot FromJson(Obj o)
        {
            if (string.IsNullOrWhiteSpace(o.Str("name")) || o.Sub("dac") == null) return null;
            var s = new Snapshot { Name = o.Str("name"), LocalPeq = o.Flag("localPeq"), EqOn = o.Flag("eqOn"), Eq = o.Str("eq"), Peq = o.Int("peq"), Rate = o.Int("rate"), Bits = o.Int("bits") };
            foreach (var v in o.Sub("dac")) if (v.Value is double d) s.Dac[v.Key] = d;
            if (o.TryGetValue("micVol", out var volume) && volume is double percent) s.MicVolume = percent;
            return s;
        }
    }
}
