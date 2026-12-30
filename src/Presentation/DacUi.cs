using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// The DAC, its playback device and microphone in Windows, and snapshots of all of it.
    sealed class DacUi : UiPart
    {
        readonly DacControl dac;
        readonly AudioSession audio;
        readonly SettingControl actions;
        readonly UpdateSession updates;
        readonly Settings settings;

        public DacUi(DacControl dac, AudioSession audio, SettingControl actions, SnapshotLibrary snapshots, UpdateSession updates, Settings settings, Action resume)
        {
            this.dac = dac;
            this.audio = audio;
            this.actions = actions;
            this.updates = updates;
            this.settings = settings;

            On("set", c => actions.Write(c.Str("key"), c.Num("value")));
            On("micMute", c => audio.Mute(c.Flag("value")));
            On("micVol", c => audio.SetLevel(c.Num("value")));
            On("rate", c => { if (!audio.SetFormat((int)c.Num("rate"), (int)c.Num("bits"))) throw new IOException("Could not change the sample rate or bit depth"); });
            On("resume", c => resume());
            On("scene", c => dac.RecallScene(c.Int("scene")));
            On("scene.save", c => dac.SaveScene(c.Int("scene")));
            On("dac.reset", c => dac.FactoryReset(c.Flag("ownEq")));
            On("fixed.told", c => settings.StoreToldFixed());

            On("snapshot.save", c => snapshots.Save(c.Str("name")));
            On("snapshot.recall", c => snapshots.Recall(c.Str("name")));
            On("snapshot.rename", c => snapshots.Rename(c.Str("from"), c.Str("name")));
            On("snapshot.delete", c => snapshots.Delete(c.Str("name")));
        }

        public override void Describe(Obj state)
        {
            var model = dac.Model;
            var values = new Obj();
            foreach (var v in dac.State.All) values[v.Key] = v.Value;
            state["dac"] = new Obj
            {
                ["name"] = audio.Model, ["kind"] = model?.Kind ?? "dx1", ["scenes"] = model?.Scenes ?? 3, ["page"] = model?.Page?.ToList(),
                ["on"] = dac.Known, ["paused"] = dac.Paused, ["problem"] = dac.Problem.ToString(), ["scene"] = dac.Scene, ["firmware"] = settings.Firmware, ["newFirmware"] = updates.NewFirmware,
            };
            state["v"] = values;
            var settingsOf = new Obj();
            foreach (var info in actions.All) settingsOf[info.Key] = info.ToJson();
            state["settings"] = settingsOf;   // what they are called and can be
            state["micMute"] = audio.MicMuted;
            state["micVol"] = audio.MicVolume;
            state["rate"] = audio.Rate;
            state["bits"] = audio.Bits;
            state["formats"] = audio.Formats.Select(f => (object)new List<object> { f.Rate, f.Bits }).ToList();
            state["toldFixed"] = settings.ToldFixed;
            state["snapshots"] = settings.Snapshots.Select(s => s.Name).ToList();
            state["snapshotEqs"] = settings.Snapshots.Select(s => s.Eq).ToList();
            state["snapshot"] = actions.CurrentSnapshot;
        }
    }
}
