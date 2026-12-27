using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// Asks TOPPING whether there is newer firmware for the DAC. It is installed from their page, never from here.
    sealed class FirmwareUpdate
    {
        public const string Page = "https://home.toppingaudio.com/firmware";
        const string Ask = "https://home.toppingaudio.com/api/public/device-firmwares/check?deviceCode={0}&currentVersion={1}";

        readonly Func<string, Task<string>> read;
        string model, latest;

        /// read: gets the text at an address.
        public FirmwareUpdate(Func<string, Task<string>> read) => this.read = read;

        /// The newer version for this DAC, or null if none is known.
        public string For(string name, string installed) =>
            name == model && Version.TryParse(latest, out var there) && Version.TryParse(installed, out var here) && there > here ? latest : null;

        /// Returns what went wrong, or null. Without a DAC that tells its version there is nothing to ask.
        public async Task<string> Check(string name, string installed)
        {
            if (name == null || installed == null) return null;
            try
            {
                var answer = (Obj)Json.Parse(await read(string.Format(Ask, name.Replace(" ", ""), installed)));
                model = name;
                latest = answer.Sub("data")?.Str("versionName");   // no data: it is up to date
                return null;
            }
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is FormatException || ex is InvalidCastException)
            {
                Log.Write("Firmware check: " + ex.Message);
                return "Could not check for new firmware";
            }
        }
    }
}
