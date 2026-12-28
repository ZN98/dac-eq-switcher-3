using System;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// App settings: options, backup and reset, Equalizer APO, updates.
    sealed class AppUi : UiPart
    {
        const string Backups = "Backups|*.zip";

        readonly IUserEnvironment user;
        readonly UpdateSession updates;
        readonly ApoMonitor monitor;
        readonly Settings settings;
        readonly IUiHost host;
        string chosen;   // the backup the user is asked about

        public AppUi(IUserEnvironment user, SettingsTransfer transfer, UpdateSession updates, ApoMonitor monitor, EqualizerApo apo, SettingControl actions,
            Notifications notifications, Settings settings, IUiHost host)
        {
            this.user = user;
            this.updates = updates;
            this.monitor = monitor;
            this.settings = settings;
            this.host = host;

            On("option", c =>
            {
                bool on = c.Flag("value");
                switch (c.Str("key"))
                {
                    case "start": user.StartWithWindows = on; break;
                    case "localPeq": actions.UseLocal(on); break;
                    case "updates": updates.CheckRegularly(on); break;
                    case "notify": notifications.TurnOn(on); break;
                    case "repair": monitor.RepairByItself(on); break;
                }
            });
            Ask("backup.save", c => SaveAs(host, Program.Name + " backup " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip", Backups, transfer.Save));
            Ask("backup.choose", c => ChooseBackup());
            On("backup.restore", c => transfer.Restore(chosen, c.Flag("local")));
            On("app.reset", c => transfer.Reset(c.Flag("all")));
            Ask("apo.fix", c => monitor.Fix());
            On("apo.selector", c => apo.OpenDeviceSelector());
            Ask("update.check", c => updates.LookForUpdates());
            Ask("update.install", c => updates.InstallUpdate(true));
            On("firmware.page", c => Links.Open(FirmwareUpdate.Page));
            On("about.project", c => Links.Open(Links.Project));
            Ask("about.log", c => Log.Open() ? null : "The log is empty");
            Ask("licenses", c => { using (var text = new StreamReader(Resources.Open("NOTICE"))) return text.ReadToEnd(); });
        }

        public override void Describe(Obj state)
        {
            state["apo"] = monitor.State.ToString();
            state["set"] = new Obj { ["start"] = user.StartWithWindows, ["notify"] = settings.Notify, ["updates"] = settings.CheckUpdates, ["repair"] = settings.RepairApo };
            state["version"] = Updater.Name(Updater.Current);
            state["update"] = updates.Updater.Available == null ? null : Updater.Name(updates.Updater.Available);
        }

        /// The day it was made and whether the Local PEQ profiles are in it, or null if none was chosen.
        Obj ChooseBackup()
        {
            string file = host.OpenFiles(Backups, false).FirstOrDefault();
            if (file == null) return null;
            var backup = Backup.Read(file);
            chosen = file;
            return new Obj { ["day"] = backup.Str("date"), ["local"] = Backup.PeqsOf(backup) != null };
        }
    }
}
