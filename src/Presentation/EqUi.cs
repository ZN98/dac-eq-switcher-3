using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// Both kinds of EQ: which is in use, and the profiles of each.
    sealed class EqUi : UiPart
    {
        const string EqFiles = "EQ files|*.txt;*.cfg;*.csv;*.peace;*.wav;*.flac;*.ogg;*.oga;*.opus;*.aif;*.aiff;*.aifc;*.w64;*.rf64;*.caf;*.mp3;*.au;*.snd|All files|*.*";
        const string LocalFiles = "EQ files|*.txt;*.cfg;*.peace|All files|*.*", Presets = "Equalizer APO preset|*.txt";

        readonly DacControl dac;
        readonly EqPlayback playback;
        readonly EapoProfiles profiles;
        readonly LocalProfiles local;
        readonly EqStore eqs;
        readonly SettingControl actions;
        readonly IUiHost host;

        public EqUi(DacControl dac, EqPlayback playback, EapoProfiles profiles, LocalProfiles local, EqStore eqs, SettingControl actions, IUiHost host)
        {
            this.dac = dac;
            this.playback = playback;
            this.profiles = profiles;
            this.local = local;
            this.eqs = eqs;
            this.actions = actions;
            this.host = host;

            On("eq.pick", c => actions.Select(c.Str("name")));
            On("eq.on", c => actions.TurnEq(c.Flag("value")));
            Ask("eq.load", c => playback.Load(c.Str("name"))?.ToJson());
            Ask("eq.save", Save);
            On("eq.new", c => profiles.Save(c.Str("name"), new Eq { Auto = true }));
            On("eq.copy", c => profiles.Copy(c.Str("from"), c.Str("name")));
            On("eq.rename", c => profiles.Rename(c.Str("from"), c.Str("name")));
            On("eq.delete", c => profiles.Delete(c.Str("name")));
            Ask("eq.import", c => Import(c.Str("name")));
            Ask("eq.export", c => SaveAs(host, c.Str("name") + ".txt", Presets, file => eqs.Export(c.Str("name"), file)));
            Ask("eq.curves", c => profiles.Curves(c.Items("at").OfType<double>().ToArray()));
            Ask("eq.invalid", c => profiles.InvalidFiles(c.Str("name")));

            On("peq.pick", c => actions.SelectLocal(c.Int("at")));
            On("peq.save", c => local.Save(c.Int("at"), c.Sub("eq")));
            On("peq.rename", c => local.Rename(c.Int("at"), c.Str("name")));
            On("peq.restore", c => local.Reset(c.Int("at")));
            On("peq.first", c => local.RestoreFirst(c.Int("at")));
            Ask("peq.export", c => SaveAs(host, EqStore.Clean(dac.Peq.Slots[c.Int("at")].Profile.Name) + ".txt", Presets, file => local.Export(c.Int("at"), file)));
            Ask("peq.import", c => ImportLocal(c.Int("at")));
        }

        public override void Describe(Obj state)
        {
            state["eq"] = playback.Selected;
            state["setBy"] = actions.EqSetBy;
            state["eqOn"] = playback.On;
            state["localPeq"] = playback.Local;
            state["hasPeq"] = playback.SupportsLocal;
            state["eqVersion"] = playback.Revision;
            state["eqs"] = eqs.Names();
            state["peqs"] = playback.Local ? dac.Peq.Slots?.Select(s => s.Profile.ToJson()).ToList() : null;
            state["peqAt"] = playback.PeqAt;
            state["peqVersion"] = local.Version;
            state["peqReadOnly"] = !local.Editable;
            state["peqKnown"] = dac.Peq.Slots != null;
            state["peqFirst"] = local.FirstDay;
        }

        /// Returns the preamp, which the app works out if it is automatic.
        object Save(Obj c)
        {
            string name = c.Str("name");
            var eq = Eq.FromJson(c.Sub("eq"));
            if (!eqs.Exists(name)) return null;   // deleted meanwhile
            var stored = playback.Load(name);
            if (stored != null && stored.Locked) { stored.Swap = eq.Swap; eq = stored; }
            var solo = c.Sub("solo");
            profiles.Save(name, eq, solo == null ? null : Tuple.Create(solo.Int("tab"), solo.Int("filter")));
            return eq.Preamp;
        }

        /// Null if nothing was chosen.
        object Import(string name)
        {
            var files = host.OpenFiles(EqFiles, true);
            if (files.Length == 0) return null;
            var notes = new List<string>();
            var refused = new List<EapoProfiles.Refused>();
            name = profiles.Import(name, files, notes, refused, out string channel);
            return new Obj
            {
                ["name"] = name, ["channel"] = channel, ["notes"] = notes,
                ["refused"] = refused.Select(r => new Obj { ["file"] = r.File, ["needs"] = r.Needs, ["rate"] = r.Rate }).ToList(),
            };
        }

        /// What went wrong, or null.
        string ImportLocal(int at)
        {
            string file = host.OpenFiles(LocalFiles, false).FirstOrDefault();
            string problem = file == null ? null : local.Import(at, file);
            return problem == null ? null : "Could not import " + Path.GetFileName(file) + ". " + problem;
        }
    }
}
