using System.Linq;

namespace DacEqSwitcher
{
    /// Compares snapshots with what is in use now.
    static class LiveSnapshot
    {
        public static Snapshot Capture(string name, DacControl dac, AudioSession audio, EqPlayback playback)
        {
            var result = new Snapshot
            {
                Name = name, Rate = audio.Rate, Bits = audio.Bits, MicVolume = audio.MicVolume,
                LocalPeq = playback.Local, EqOn = playback.On, Peq = playback.Local ? playback.PeqAt + 1 : 0,
                Eq = playback.Local ? null : playback.Selected
            };
            foreach (var key in dac.Model.SnapshotKeys.Concat(Snapshot.Volumes).Where(dac.State.Has))
                result.Dac.Add(key, dac.State[key]);
            result.Dac["vol"] = dac.Volume;   // where they go, if they still move
            if (dac.State.Has("optVol")) result.Dac["optVol"] = dac.OpticalVolume;
            return result;
        }

        /// Whether everything is as in the snapshot. The volume doesn't count.
        public static bool Matches(Snapshot snapshot, DacControl dac, AudioSession audio, EqPlayback playback) =>
            dac.Known && snapshot.LocalPeq == playback.Local && snapshot.EqOn == playback.On &&
            (snapshot.LocalPeq ? snapshot.Peq == playback.PeqAt + 1 : snapshot.Eq == playback.Selected) &&
            (snapshot.Rate == 0 || snapshot.Rate == audio.Rate && snapshot.Bits == audio.Bits) &&
            snapshot.Dac.All(pair => Snapshot.Volumes.Contains(pair.Key) || pair.Key == "target" && !Choice(dac.State) || dac.State.Has(pair.Key) && pair.Value == dac.State[pair.Key]);

        /// Whether there is a choice of the volume to control. Otherwise it is that of the only output, whatever was stored.
        static bool Choice(DacState state) => state["fixed"] == 0 && ((int)state["mask"] & Dx1.Optical) != 0 && ((int)state["mask"] & (Dx1.LineOut | Dx1.Headphones)) != 0;
    }
}
