using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DacEqSwitcher
{
    /// Equalizer APO on this PC. The app writes one file in its config folder, which config.txt includes.
    sealed class EqualizerApo
    {
        public enum State { Ready, NotInstalled, NeedsSetup, NotOnDac, OtherEq, Failed }

        const string ActiveName = "daceqswitcher_active.txt";   // the same as versions 1 and 2 use, so only one app sets the EQ
        const string IncludeLine = "Include: " + ActiveName;
        const string FilesFolder = "DAC EQ Switcher 3", FilesText = "EQ.txt";
        const string DisabledMark = "# (disabled by DAC EQ Switcher) ";
        const string SetupArgument = "--eapo-setup", RepairArgument = "--eapo-repair";
        static readonly Encoding utf8 = new UTF8Encoding(false);

        readonly string configFolder, installFolder;
        string failure;            // why the last write didn't work
        string written, writtenName;
        readonly Dictionary<string, int> rates = new Dictionary<string, int>();   // of impulse responses that were read

        /// The DAC's playback device without Equalizer APO on it, if there is one.
        ApoDevices.Status devices = new ApoDevices.Status();

        public EqualizerApo(string testConfigFolder = null)
        {
            if (testConfigFolder != null) { configFolder = testConfigFolder; return; }
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = machine.OpenSubKey(@"SOFTWARE\EqualizerAPO"))
            {
                installFolder = key?.GetValue("InstallPath") as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO");
                configFolder = key?.GetValue("ConfigPath") as string ?? Path.Combine(installFolder, "config");
            }
        }

        string ConfigFile => Path.Combine(configFolder, "config.txt");
        string ActiveFile => Path.Combine(configFolder, ActiveName);

        // ---------------------------------------------------------------- state --
        /// Looks at the config folder and, for a known DAC, at its playback device.
        public State Check(string model)
        {
            if (!Directory.Exists(configFolder)) return State.NotInstalled;
            var lines = ConfigLines();
            if (!lines.Any(IsInclude) || !CanWrite(ActiveFile)) return State.NeedsSetup;
            if (failure != null) return State.Failed;
            if (model != null) devices = ApoDevices.Check(model);
            if (devices.Missing != null) return State.NotOnDac;
            return lines.Any(IsOtherEq) ? State.OtherEq : State.Ready;
        }

        List<string> ConfigLines()
        {
            try { return File.ReadAllLines(ConfigFile).ToList(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new List<string>(); }
        }

        static bool IsInclude(string line) => line.Trim().Equals(IncludeLine, StringComparison.OrdinalIgnoreCase);

        static bool IsOtherEq(string line)
        {
            string command = EqText.Command(line);
            return command != null && command != "Device" && command != "Channel" && command != "Stage" && !IsInclude(line);
        }

        static bool CanWrite(string file)
        {
            try { using (new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) return true; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        /// How Equalizer APO is set up on the DAC, to put it back the same way later. Null if it isn't on it.
        public string Remember()
        {
            var on = devices.Dac.FirstOrDefault(e => e.Active && e.Installed);
            return on == null ? null : ApoDevices.ReadState(on.Guid, out _)?.ToString();
        }

        // -------------------------------------------------------------- the EQ --
        /// Makes Equalizer APO use an EQ (null: none). It notices the change by itself. Does nothing if that EQ is already in use.
        public void Use(string name, Eq eq, string filesFolder, int sampleRate)
        {
            if (!Directory.Exists(configFolder)) return;
            try
            {
                string text = eq == null ? "# No EQ\r\n" : EqText.WriteActive(eq);
                if (eq != null && filesFolder != null && Directory.Exists(filesFolder)) text = Sync(name, text, eq.Locked, filesFolder, sampleRate);
                if (text != written || !File.Exists(ActiveFile)) Write(ActiveFile, text);
                if (writtenName != name) Log.Write("EQ: " + (name ?? "none"));
                written = text;
                writtenName = name;
                failure = null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (failure == null) Log.Write("Couldn't change the EQ: " + ex.Message);
                failure = ex.Message;
            }
        }

        /// Equalizer APO may be reading the file at this moment.
        static void Write(string file, string text)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.WriteAllText(file, text, utf8); return; }
                catch (IOException) when (attempt < 5) { System.Threading.Thread.Sleep(20); }
            }
        }

        string FolderOf(string name) => Path.Combine(configFolder, FilesFolder, name);

        /// Removes the files of an EQ that isn't there any more.
        public void Forget(string name)
        {
            try { if (configFolder != null && Directory.Exists(FolderOf(name))) Directory.Delete(FolderOf(name), true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("Files of " + name + ": " + ex.Message); }
        }

        /// Copies the files an EQ needs to where the Windows audio service can read them, and returns the text that uses them there.
        /// Equalizer APO ignores an impulse response at another rate than the DAC runs at, so those are converted. Each EQ has a
        /// folder of its own and everything stays there, so that switching to it again takes no time.
        string Sync(string eq, string text, bool locked, string from, int sampleRate)
        {
            string to = FolderOf(eq);
            Directory.CreateDirectory(to);
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FilesText };
            foreach (var file in Directory.GetFiles(from))
            {
                string name = Path.GetFileName(file), use = name;
                if (!locked && Convert(file, to, sampleRate, out string converted))
                {
                    use = converted;
                    text = text.Replace("Convolution: " + name + "\r\n", "Convolution: " + use + "\r\n");
                }
                else if (!SameFile(file, Path.Combine(to, name))) File.Copy(file, Path.Combine(to, name), true);
                wanted.Add(use);
            }
            foreach (var old in Directory.GetFiles(to)) if (!wanted.Contains(Path.GetFileName(old))) File.Delete(old);
            string body = Path.Combine(to, FilesText);
            if (!File.Exists(body) || File.ReadAllText(body) != text) Write(body, text);
            return "Include: " + FilesFolder + "\\" + eq + "\\" + FilesText + "\r\n";
        }

        bool Convert(string file, string to, int sampleRate, out string name)
        {
            name = null;
            if (!AudioFile.IsAudio(file) || sampleRate <= 0) return false;
            try
            {
                string key = file + "|" + File.GetLastWriteTimeUtc(file).Ticks;
                if (rates.TryGetValue(key, out int own) && own == sampleRate) return false;
                string target = Path.GetFileNameWithoutExtension(file) + " " + File.GetLastWriteTimeUtc(file).Ticks.ToString("x") + " " + sampleRate + " Hz.wav";
                if (!File.Exists(Path.Combine(to, target)))
                {
                    var audio = AudioFile.Read(file);
                    rates[key] = audio.SampleRate;
                    if (audio.SampleRate == sampleRate) return false;
                    audio.At(sampleRate).Save(Path.Combine(to, target));
                }
                name = target;
                return true;
            }
            catch (NotSupportedException) { return false; }   // a format only Equalizer APO reads
        }

        static bool SameFile(string a, string b)
        {
            FileInfo x = new FileInfo(a), y = new FileInfo(b);
            return y.Exists && x.Length == y.Length && x.LastWriteTimeUtc == y.LastWriteTimeUtc;
        }

        // --------------------------------------------------------------- fixing --
        /// Does what a state needs. setup: how Equalizer APO was set up on the DAC, from Remember. Returns what went wrong, or null.
        public string Fix(State state, string setup)
        {
            try
            {
                switch (state)
                {
                    case State.NeedsSetup: return Setup();
                    case State.NotOnDac: return Repair(setup);
                    case State.OtherEq: TurnOffOthers(); return null;
                    default: return null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return ex.Message; }
        }

        /// Lets this user write the config folder and adds the include line. Windows asks for permission once if needed.
        string Setup()
        {
            try { AddInclude(configFolder); return null; }
            catch (UnauthorizedAccessException) { }
            int code = RunElevated(SetupArgument, configFolder, WindowsIdentity.GetCurrent().User.Value);
            return code == 0 ? null : code == Cancelled ? "Administrator permission is needed once" : "Equalizer APO couldn't be set up";
        }

        static void AddInclude(string folder)
        {
            string active = Path.Combine(folder, ActiveName), config = Path.Combine(folder, "config.txt");
            if (!File.Exists(active)) File.WriteAllText(active, "# No EQ\r\n", utf8);
            else using (File.OpenWrite(active)) { }   // throws if it can't be written
            var lines = File.Exists(config) ? File.ReadAllLines(config).ToList() : new List<string>();
            if (lines.Any(IsInclude)) return;
            lines.Add("# DAC EQ Switcher: the next line loads the EQ it picks");
            if (lines.Any(l => EqText.Command(l) == "Device")) lines.Add("Device: all");   // not only the device chosen above
            lines.Add(IncludeLine);
            File.WriteAllLines(config, lines, utf8);
        }

        /// Comments out the other EQ commands in config.txt, keeping a copy of the file.
        void TurnOffOthers()
        {
            File.Copy(ConfigFile, ConfigFile + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
            File.WriteAllLines(ConfigFile, ConfigLines().Select(l => IsOtherEq(l) ? DisabledMark + l : l), utf8);
        }

        /// Puts Equalizer APO on the DAC's playback device: as on the device the DAC had before, as remembered,
        /// or the way its own Device Selector would.
        string Repair(string remembered)
        {
            if (devices.Missing == null) return null;
            if (!ApoDevices.ApoRegistered()) return "Equalizer APO needs to be installed again";
            int code = RunElevated(RepairArgument, devices.Missing.Guid, devices.Template?.Guid ?? "-", remembered ?? "-", App.DataFolder);
            switch (code)
            {
                case ApoDevices.Ok: return null;
                case Cancelled: return "Administrator permission is needed to put Equalizer APO back";
                case ApoDevices.RestartFailed: return "Restart Windows to finish";
                default: return "Use Device Selector to add Equalizer APO to the DAC";
            }
        }

        public void OpenDeviceSelector()
        {
            var exe = new[] { "DeviceSelector.exe", "Configurator.exe" }.Select(n => Path.Combine(installFolder ?? "", n)).FirstOrDefault(File.Exists);
            if (exe == null) return;
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
            catch (Win32Exception) { }   // the permission prompt was cancelled
        }

        const int Cancelled = -1;

        static int RunElevated(params string[] arguments)
        {
            var start = new ProcessStartInfo(App.ExePath, string.Join(" ", arguments.Select(a => "\"" + a.TrimEnd('\\') + "\"")))
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            try { using (var p = Process.Start(start)) { p.WaitForExit(); return p.ExitCode; } }
            catch (Win32Exception) { return Cancelled; }
        }

        /// What the copy of this program that Windows gave permission to does. Null: this isn't that copy.
        public static int? RunAsHelper(string[] a)
        {
            if (a.Length == 3 && a[0] == SetupArgument) return HelpSetup(a[1], a[2]);
            if (a.Length == 5 && a[0] == RepairArgument) return HelpRepair(a[1], a[2], a[3], a[4]);
            return null;
        }

        static int HelpSetup(string folder, string user)
        {
            try
            {
                var info = new DirectoryInfo(folder);
                var security = info.GetAccessControl();
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(user), FileSystemRights.Modify,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                info.SetAccessControl(security);
                AddInclude(folder);
                return 0;
            }
            catch (Exception ex) { Log.Write("Setup: " + ex.Message); return 1; }
        }

        static readonly Regex guid = new Regex(@"^\{[0-9A-Fa-f-]{36}\}$");

        static int HelpRepair(string missing, string template, string remembered, string dataFolder)
        {
            if (!guid.IsMatch(missing) || template != "-" && !guid.IsMatch(template)) return ApoDevices.Failed;
            var state = (template != "-" ? ApoDevices.ReadState(template, out _) : null) ?? ApoDevices.InstallState.Parse(remembered) ?? ApoDevices.DefaultState(missing);
            int code = ApoDevices.Install(missing, state, Path.Combine(dataFolder, "Equalizer APO backups"), out string message);
            if (message != null) Log.Write("Repair: " + message);
            return code;
        }
    }
}
