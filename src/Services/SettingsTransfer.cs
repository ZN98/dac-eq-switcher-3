using System.Collections.Generic;
using System.IO;

namespace DacEqSwitcher
{
    /// Backing up everything, and going over to other settings: those of a backup, or how they were at first.
    sealed class SettingsTransfer
    {
        readonly Settings settings;
        readonly IUserEnvironment user;
        readonly EqStore eqs;
        readonly EqualizerApo apo;
        readonly EqPlayback playback;
        readonly LocalProfiles local;
        readonly SettingControl actions;
        readonly HotkeyList hotkeys;
        readonly RuleSession rules;
        readonly UpdateSession updates;

        public SettingsTransfer(Settings settings, IUserEnvironment user, EqStore eqs, EqualizerApo apo, EqPlayback playback, LocalProfiles local, SettingControl actions,
            HotkeyList hotkeys, RuleSession rules, UpdateSession updates)
        {
            this.settings = settings;
            this.user = user;
            this.eqs = eqs;
            this.apo = apo;
            this.playback = playback;
            this.local = local;
            this.actions = actions;
            this.hotkeys = hotkeys;
            this.rules = rules;
            this.updates = updates;
        }

        /// The EAPO profile to go back to while a rule sets another, or null.
        string OwnEq => actions.Engine.Before("eq") as string;

        public void Save(string file) => Backup.Save(file, settings, OwnEq, user.StartWithWindows, eqs.Folder, local.ToBackup());

        /// Replaces everything with what is in a backup. The EQs of now go to the Recycle Bin.
        /// withLocal: the Local PEQ profiles in the DAC too, if there are any in it.
        public void Restore(string file, bool withLocal = false)
        {
            var backup = Backup.Read(file);
            var peqs = withLocal ? Backup.PeqsOf(backup) : null;
            if (peqs != null && !local.Editable) throw new IOException("The Local PEQ profiles cannot be restored, because the DAC is not connected");
            string fresh = eqs.Folder + ".new";
            try
            {
                Backup.ReadEqs(file, fresh);   // all of it is read before anything is changed
                ReplaceEqs(fresh);
            }
            finally { if (Directory.Exists(fresh)) Directory.Delete(fresh, true); }
            Use(settings.From(backup), null, backup.Flag("start"), true);
            if (peqs != null) local.Restore(peqs);
        }

        /// Puts the app's settings back to how they were at first. all: the EQs, rules and hotkeys are deleted too.
        public void Reset(bool all)
        {
            string own = all ? null : OwnEq;
            if (all) ReplaceEqs(null);
            Use(settings.AtFirst(all), own, false, false);   // as when it is new, no EQ is turned on
        }

        /// with: a folder of EQs, or null for none.
        void ReplaceEqs(string with)
        {
            var old = eqs.Names();
            eqs.ReplaceAll(with);
            foreach (var name in old) apo.Forget(name);
            playback.Replaced();
        }

        /// The DAC keeps its own settings, apart from what a rule or a held key had changed for a while.
        void Use(Settings next, string eq, bool startWithWindows, bool peqOn)
        {
            playback.EndPreview();
            hotkeys.Replace(next.Hotkeys);
            rules.Replace(new List<Rule>());   // ends them; the ones there are then start anew
            playback.SelectLocal(next.LastPeq);
            actions.UseLocal(next.LocalPeq, peqOn);
            settings.Become(next);
            rules.Watch();   // choosing the EQ below can already start one
            user.StartWithWindows = startWithWindows;
            updates.Start();
            actions.Select(eq ?? next.DefaultEq);
            rules.Replace(next.Rules);
        }
    }
}
