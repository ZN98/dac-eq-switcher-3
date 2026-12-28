using System;
using System.Linq;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    sealed class UpdateSession : IDisposable
    {
        const int DayMs = 24 * 60 * 60 * 1000, FirstUpdateCheckMs = 60000;
        readonly Settings settings;
        readonly AudioSession audio;
        readonly FirmwareUpdate firmwareUpdate;
        readonly Later updateCheck;
        bool disposed;
        public Updater Updater { get; } = new Updater();
        public string NewFirmware => firmwareUpdate.For(audio.Model, settings.Firmware);
        public event Action Changed;
        public event Action<string> Available;
        public event Action Exit;

        public UpdateSession(AudioSession audio, Settings settings, Func<string, Task<string>> web)
        {
            this.audio = audio;
            this.settings = settings;
            firmwareUpdate = new FirmwareUpdate(web ?? Updater.Read);
            updateCheck = new Later(CheckForUpdate);
        }

        public void CheckRegularly(bool check)
        {
            settings.StoreUpdates(check);
            Start();
        }

        public void Start()
        {
            if (settings.CheckUpdates) updateCheck.Start(FirstUpdateCheckMs);
            else updateCheck.Stop();
        }

        /// The update takes this version's place and starts by itself. Returns what went wrong, or null.
        public async Task<string> InstallUpdate(bool showWindow)
        {
            string problem = await Updater.Install(showWindow);
            if (problem == null) Exit?.Invoke();
            return problem;
        }

        /// Looks for a new version and for new firmware. Returns what to tell the user, or null if the window shows it.
        public async Task<string> LookForUpdates()
        {
            string problem = await Updater.Check(), other = await CheckFirmware();
            Changed?.Invoke();
            return problem ?? other ?? (Updater.Available == null && NewFirmware == null ? "Everything is up to date" : null);
        }

        Task<string> CheckFirmware() => firmwareUpdate.Check(audio.Model, settings.Firmware);

        async void CheckForUpdate()
        {
            await Updater.Check();
            await CheckFirmware();
            if (disposed || !settings.CheckUpdates) return;
            updateCheck.Start(DayMs);
            Changed?.Invoke();
            if (Updater.Available == null) return;
            string version = Updater.Name(Updater.Available);
            if (settings.ToldVersion != version && settings.Notify && settings.NotifyAbout.Contains(Notices.Update))
            {
                settings.StoreToldVersion(version);
                Available?.Invoke(version);
            }
        }

        public void Dispose() { disposed = true; updateCheck.Dispose(); }
    }
}
