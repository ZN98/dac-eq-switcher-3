using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// A snapshot stores settings and a reference to an EQ. Filter data stays in the profile.
    sealed class Snapshot
    {
        public string Name, Eq;
        public int Peq, Rate, Bits;
        public bool LocalPeq, EqOn;
        public double? MicVolume;
        public readonly Dictionary<string, double> Dac = new Dictionary<string, double>();
        static readonly string[] volumes = { "vol", "optVol" };

        public static bool Saves(string key) => key != "mute" && key != "micMute" && key != "power";

        public static Snapshot Capture(string name, DacControl dac, AudioSession audio, EqPlayback playback)
        {
            var result = new Snapshot
            {
                Name = name, Rate = audio.Rate, Bits = audio.Bits, MicVolume = audio.MicVolume,
                LocalPeq = playback.Local, EqOn = playback.On, Peq = playback.Local ? playback.PeqAt + 1 : 0,
                Eq = playback.Local ? null : playback.Selected
            };
            foreach (var key in dac.Model.SnapshotKeys.Concat(volumes).Where(dac.State.Has))
                result.Dac.Add(key, dac.State[key]);
            result.Dac["vol"] = dac.Volume;
            return result;
        }

        public bool Matches(DacControl dac, AudioSession audio, EqPlayback playback) =>
            dac.Known && LocalPeq == playback.Local && EqOn == playback.On &&
            (LocalPeq ? Peq == playback.PeqAt + 1 : Eq == playback.Selected) &&
            (Rate == 0 || Rate == audio.Rate && Bits == audio.Bits) &&
            Dac.All(pair => volumes.Contains(pair.Key) || dac.State.Has(pair.Key) && pair.Value == dac.State[pair.Key]);

        public Dictionary<string, double> ValuesFor(DacModel model)
        {
            bool fixedLevel = Dac.TryGetValue("fixed", out var value) && value == 1;
            var allowed = new HashSet<string>(model.SnapshotKeys);
            if (!fixedLevel) allowed.UnionWith(volumes);
            return Dac.Where(pair => allowed.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        public Obj ToJson()
        {
            var values = new Obj();
            foreach (var item in Dac) values.Add(item.Key, item.Value);
            return new Obj
            {
                ["name"] = Name, ["dac"] = values, ["micVol"] = MicVolume, ["localPeq"] = LocalPeq,
                ["eqOn"] = EqOn, ["eq"] = Eq, ["peq"] = Peq, ["rate"] = Rate, ["bits"] = Bits
            };
        }

        public static Snapshot FromJson(Obj data)
        {
            if (string.IsNullOrWhiteSpace(data.Str("name")) || data.Sub("dac") == null) return null;
            var snapshot = new Snapshot
            {
                Name = data.Str("name"), LocalPeq = data.Flag("localPeq"), EqOn = data.Flag("eqOn"),
                Eq = data.Str("eq"), Peq = data.Int("peq"), Rate = data.Int("rate"), Bits = data.Int("bits")
            };
            if (data.TryGetValue("micVol", out var mic) && mic is double level) snapshot.MicVolume = level;
            foreach (var item in data.Sub("dac")) if (item.Value is double number) snapshot.Dac[item.Key] = number;
            return snapshot;
        }
    }
}
