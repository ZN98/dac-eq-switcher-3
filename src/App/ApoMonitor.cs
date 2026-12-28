using System;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// Windows playback endpoints may appear several seconds after a USB notification.
    sealed class ApoMonitor : IDisposable
    {
        readonly Settings settings;
        readonly AudioSession audio;
        readonly EqPlayback playback;
        readonly Later check;
        readonly EqualizerApo apo;
        static readonly int[] delays = { 2000, 8000 };
        int attempts;
        bool repairTried, fixing, repairing, disposed;
        EqualizerApo.State lastReported;
        public EqualizerApo.State State { get; private set; }
        public event Action Changed;
        public event Action<EqualizerApo.State> Problem;

        public ApoMonitor(EqualizerApo apo, AudioSession audio, EqPlayback playback, Settings settings)
        {
            this.apo = apo;
            this.audio = audio;
            this.playback = playback;
            this.settings = settings;
            check = new Later(AfterDeviceChange);
        }

        /// Whether it is put back on the DAC by itself.
        public void RepairByItself(bool repair) => settings.StoreRepair(repair);

        public void Schedule()
        {
            attempts = 0;
            check.Start(delays[0]);
        }

        void AfterDeviceChange()
        {
            if (audio.ReadFormat()) Changed?.Invoke();
            Check();
            if (++attempts < delays.Length) check.Start(delays[attempts]);
        }

        void Report()
        {
            if (disposed || playback.Local || lastReported == State) return;
            lastReported = State;
            if (State != EqualizerApo.State.Ready) Problem?.Invoke(State);
        }

        public void Check()
        {
            if (fixing || disposed) return;
            var before = State;
            State = apo.Check(audio.Model);
            if (State != EqualizerApo.State.NotOnDac) repairTried = false;
            if (State == EqualizerApo.State.Ready || State == EqualizerApo.State.OtherEq)
            {
                string setup = apo.Remember();
                if (setup != null) settings.StoreApoSetup(setup);
            }
            // only a DAC that had Equalizer APO before gets it back by itself
            if (State == EqualizerApo.State.NotOnDac && !playback.Local && settings.RepairApo && settings.ApoSetup != null && !repairTried)
            {
                repairTried = true;
                RepairApo();
            }
            if (!repairing) Report();
            if (State != before) Changed?.Invoke();
        }

        async void RepairApo()
        {
            repairing = true;
            try { await Fix(); }
            catch (Exception ex) { Log.Write("Automatic Equalizer APO repair: " + ex.Message); }
            finally { repairing = false; }
            Report();
        }

        /// Does what the current state of Equalizer APO needs. Returns what went wrong, or null.
        public async Task<string> Fix()
        {
            if (State == EqualizerApo.State.NotInstalled) { Links.Open(Links.EqualizerApo); return null; }
            if (fixing) return null;
            fixing = true;
            var state = State;
            string setup = settings.ApoSetup, problem = null;
            try { problem = await Task.Run(() => apo.Fix(state, setup)); }
            finally { fixing = false; }
            if (disposed) return problem;
            playback.Apply(true);
            Check();
            Changed?.Invoke();
            return problem;
        }

        public void Dispose() { disposed = true; check.Dispose(); }
    }
}
