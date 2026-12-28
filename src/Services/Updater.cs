using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// Looks on GitHub for a newer version and puts it in place of this one. One small request a day.
    sealed class Updater
    {
        const string Latest = "https://api.github.com/repos/ZN98/dac-eq-switcher-3/releases/latest";
        const string FileName = "DacEqSwitcher.exe";

        public static Version Current { get; } = Assembly.GetExecutingAssembly().GetName().Version;

        /// "3.0" or "3.0.1"
        public static string Name(Version v) => v.Build > 0 ? v.ToString(3) : v.ToString(2);

        /// The newer version, once one was found.
        public Version Available { get; private set; }
        string url, sha256;

        /// Returns what went wrong, or null.
        public async Task<string> Check()
        {
            try
            {
                var release = (Obj)Json.Parse(await Read(Latest));
                var file = release.Items("assets").OfType<Obj>().FirstOrDefault(a => a.Str("name") == FileName);
                string digest = file?.Str("digest") ?? "";
                if (!Version.TryParse(release.Str("tag_name", "").TrimStart('v'), out var version) || !digest.StartsWith("sha256:")) return null;
                version = new Version(version.Major, version.Minor, Math.Max(0, version.Build), 0);
                if (version <= Current) return null;
                url = file.Str("browser_download_url");
                sha256 = digest.Substring(7);
                Available = version;
                return null;
            }
            catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }   // nothing released yet
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is FormatException || ex is InvalidCastException)
            {
                Log.Write("Update check: " + ex.Message);
                return "Could not check for updates";
            }
        }

        /// The text at an address.
        public static Task<string> Read(string from) => Download(from, s => new StreamReader(s).ReadToEnd());

        static async Task<T> Download<T>(string from, Func<Stream, T> read)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(from);
            request.UserAgent = "DacEqSwitcher/" + Name(Current);
            using (var response = await request.GetResponseAsync())
            using (var stream = response.GetResponseStream()) return await Task.Run(() => read(stream));
        }

        /// Downloads the new version, checks it and starts it; this one should then exit. Returns what went wrong, or null.
        public async Task<string> Install(bool showWindow)
        {
            string exe = AppInfo.ExePath, fresh = exe + ".new", old = exe + ".old";
            try
            {
                await Download(url, s => { using (var f = File.Create(fresh)) s.CopyTo(f); return 0; });
                using (var f = File.OpenRead(fresh))
                using (var sha = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(sha.ComputeHash(f)).Replace("-", ""), sha256, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("the download is damaged");
                File.Delete(old);
                File.Move(exe, old);
                try { File.Move(fresh, exe); }
                catch { File.Move(old, exe); throw; }
                Process.Start(exe, AppInfo.AfterUpdate + (showWindow ? "" : " " + AppInfo.InTray));
                return null;
            }
            catch (Exception ex) when (ex is WebException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Write("Update: " + ex.Message);
                try { File.Delete(fresh); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                return "Could not update";
            }
        }

        /// Removes what an update left behind.
        public static void CleanUp()
        {
            try { File.Delete(AppInfo.ExePath + ".old"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
