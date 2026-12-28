using System;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// One atomic recall on the application thread. The engine sees only the completed configuration.
    sealed class SnapshotLibrary
    {
        readonly DacControl dac;
        readonly AudioSession audio;
        readonly EqPlayback playback;
        readonly SettingControl actions;
        readonly HotkeyRunner hotkeys;
        readonly RuleSession rules;
        readonly Settings settings;
        readonly Action<Action> batch;

        /// Whoever recalls a snapshot by its name follows. The new name is null if it was deleted.
        public event Action<string, string> Renamed;

        public SnapshotLibrary(DacControl dac, AudioSession audio, EqPlayback playback, SettingControl actions, HotkeyRunner hotkeys,
            RuleSession rules, Settings settings, Action<Action> batch)
        {
            this.dac = dac;
            this.audio = audio;
            this.playback = playback;
            this.actions = actions;
            this.hotkeys = hotkeys;
            this.rules = rules;
            this.settings = settings;
            this.batch = batch;
        }

        public void Save(string name)
        {
            if (!dac.Known) throw new IOException("The DAC is not connected");
            audio.ReadMic();
            var item = LiveSnapshot.Capture(name, dac, audio, playback);
            var all = settings.Snapshots.ToList();
            int at = all.FindIndex(s => s.Name == name);
            if (at < 0) all.Add(item); else all[at] = item;
            settings.StoreSnapshots(all, name);
        }

        public void Recall(string name)
        {
            var item = settings.Snapshots.FirstOrDefault(s => s.Name == name);
            if (item == null || !dac.Known) return;
            playback.EndPreview();
            hotkeys.Forget();
            batch(() =>
            {
                settings.StoreSnapshots(settings.Snapshots, name);
                if (item.Rate > 0 && (item.Rate != audio.Rate || item.Bits != audio.Bits)) audio.SetFormat(item.Rate, item.Bits);
                if (!item.LocalPeq) playback.Recall(item.Eq, item.EqOn);
                if (playback.SupportsLocal)
                {
                    playback.SelectLocal(item.Peq);
                    actions.UseLocal(item.LocalPeq, item.EqOn);
                    if (playback.Local) dac.Set("peq", item.EqOn ? playback.PeqToUse : 0);
                }
                dac.SetAll(item.ValuesFor(dac.Model));
                audio.RecallLevel(item.MicVolume);
                rules.Recall(true);
            });
        }

        public void Rename(string from, string to)
        {
            foreach (var s in settings.Snapshots.Where(s => s.Name == from)) s.Name = to;
            settings.StoreSnapshots(settings.Snapshots, settings.Snapshot == from ? to : settings.Snapshot);
            Renamed?.Invoke(from, to);
        }

        public void Delete(string name)
        {
            settings.StoreSnapshots(settings.Snapshots.Where(s => s.Name != name).ToList(), settings.Snapshot == name ? null : settings.Snapshot);
            Renamed?.Invoke(name, null);
        }

        /// An EAPO profile got another name, or null: it was deleted.
        public void RenameEq(string from, string to)
        {
            foreach (var s in settings.Snapshots.Where(s => s.Eq == from)) s.Eq = to ?? EqStore.None;
            settings.StoreSnapshots(settings.Snapshots, settings.Snapshot);
        }
    }
}
