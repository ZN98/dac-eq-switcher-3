using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace DacEqSwitcher.Tests
{
    /// Equalizer APO: its config folder, and putting it back on a DAC, against a stand-in for Windows' settings.
    static class ApoTests
    {
        const string Root = @"Software\DacEqSwitcherTest", Render = Root + @"\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render",
                     Child = Root + @"\SOFTWARE\EqualizerAPO\Child APOs", Effect = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},", Disabled = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
        const string Lfx = Effect + "1", Gfx = Effect + "2", Sfx = Effect + "5", Mfx = Effect + "6", Efx = Effect + "7";
        const string Old = "{11111111-1111-1111-1111-111111111111}", New = "{22222222-2222-2222-2222-222222222222}", Other = "{33333333-3333-3333-3333-333333333333}";
        const string DriverSfx = "{AAAAAAAA-0000-0000-0000-000000000001}", DriverMfx = "{AAAAAAAA-0000-0000-0000-000000000002}";

        public static void Run()
        {
            Config();
            ApoDevices.Root = () => Registry.CurrentUser.CreateSubKey(Root);
            ApoDevices.Testing = true;
            try
            {
                Copied(1, Sfx, Mfx);
                Copied(0, Lfx, Gfx);
                Copied(2, Sfx, Efx);
                Remembered();
                Defaults();
                LeftAlone();
                OnlyOnTheDac();
            }
            finally { Clear(); }
        }

        static void Config()
        {
            using (var folder = new TempFolder())
            {
                var apo = new EqualizerApo(folder.Path);
                folder.Write("config.txt", "Preamp: -6 dB\r\n# a note\r\nDevice: Speakers\r\n");
                Check.Same(EqualizerApo.State.NeedsSetup, apo.Check(null), "not set up yet");
                Check.Same(null, apo.Fix(EqualizerApo.State.NeedsSetup, null), "setting up");
                Check.That(File.ReadAllText(folder["config.txt"]).EndsWith("Device: all\r\nInclude: daceqswitcher_active.txt\r\n") || File.ReadAllLines(folder["config.txt"]).Last() == "Include: daceqswitcher_active.txt", "adds one line to config.txt");
                Check.Same(EqualizerApo.State.OtherEq, apo.Check(null), "another EQ in config.txt");
                apo.Fix(EqualizerApo.State.OtherEq, null);
                Check.Same(EqualizerApo.State.Ready, apo.Check(null), "is switched off");
                Check.That(Directory.GetFiles(folder.Path, "config.txt.backup-*").Length == 1, "after making a copy");
                Check.Same(EqualizerApo.State.NotInstalled, new EqualizerApo(folder["none"]).Check(null), "not installed");
            }
        }

        static void Device(string guid, int state, string device, params string[] effects)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Render + "\\" + guid))
            {
                key.SetValue("DeviceState", state, RegistryValueKind.DWord);
                using (var p = key.CreateSubKey("Properties"))
                {
                    p.SetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6", device);
                    p.SetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2", "Speakers");
                }
                if (effects.Length > 0)
                    using (var fx = key.CreateSubKey("FxProperties")) for (int i = 0; i < effects.Length; i += 2) fx.SetValue(effects[i], effects[i + 1]);
            }
        }

        static void Registered(string guid, string pre, string post, bool options)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Child + "\\" + guid))
            {
                key.SetValue("Version", "2");
                key.SetValue("PreMixChild", pre);
                key.SetValue("PostMixChild", post);
                key.SetValue("AllowSilentBufferModification", options ? "true" : "false");
                if (options) key.SetValue("DisableAutomaticAdjustment", "true");
            }
        }

        static string Value(string path, string guid, string name) { using (var key = Registry.CurrentUser.OpenSubKey(path + "\\" + guid + (path == Render ? "\\FxProperties" : ""))) return key?.GetValue(name) as string; }
        static string In(string guid, string slot) => Value(Render, guid, slot);
        static string Inside(string guid, string name) => Value(Child, guid, name);

        static void Clear() => Registry.CurrentUser.DeleteSubKeyTree(Root, false);

        static void Fresh()
        {
            Clear();
            foreach (var g in new[] { ApoDevices.PreMixGuid, ApoDevices.PostMixGuid })
            {
                Registry.CurrentUser.CreateSubKey(Root + @"\SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\" + g).Dispose();
                Registry.CurrentUser.CreateSubKey(Root + @"\SOFTWARE\Classes\CLSID\" + g).Dispose();
            }
        }

        static int Repair(string template, string setup = "-") => EqualizerApo.RunAsHelper(new[] { "--eapo-repair", New, template, setup, Path.GetTempPath() }) ?? -1;

        /// The DAC comes back as a new device in Windows; Equalizer APO is put on it as it was on the earlier one.
        static void Copied(int mode, string first, string second)
        {
            Fresh();
            Device(Old, 4, "DX1 II", first, ApoDevices.PreMixGuid, second, ApoDevices.PostMixGuid);
            Registered(Old, DriverSfx, mode == 0 ? "" : DriverMfx, mode == 2);
            Device(New, 1, "DX1 II", Sfx, DriverSfx, Mfx, DriverMfx, Disabled, "1");
            Device(Other, 1, "Realtek(R) Audio", Sfx, ApoDevices.PreMixGuid);
            var found = ApoDevices.Check("DX1 II");
            Check.Same(New + " " + Old + " 2", found.Missing?.Guid + " " + found.Template?.Guid + " " + found.Dac.Count, "finds the new device and the one before");
            Check.Same(ApoDevices.Ok, Repair(Old), "repairs mode " + mode);
            Check.Same(ApoDevices.PreMixGuid + ApoDevices.PostMixGuid, In(New, first) + In(New, second), "in the same places");
            Check.Same(DriverSfx, Inside(New, "PreMixChild"), "the driver's own effect goes on working");
            Check.Same(mode == 2 ? "true" : "false", Inside(New, "AllowSilentBufferModification"), "with the same options");
            Check.That(ApoDevices.Check("DX1 II").Missing == null, "and it is found on the DAC");
            Check.Same(ApoDevices.PreMixGuid, In(Other, Sfx), "other devices aren't touched");
        }

        static void Remembered()
        {
            Fresh();
            Device(New, 1, "TOPPING DX1 II", Sfx, DriverSfx, Mfx, DriverMfx);
            var setup = new ApoDevices.InstallState { Mode = 1, PreMix = true, PostMix = true, UseOriginalPre = true, UseOriginalPost = false, AllowSilent = true, AutoAdjust = false };
            Check.Same(setup.ToString(), ApoDevices.InstallState.Parse(setup.ToString()).ToString(), "a remembered setup reads back");
            Check.Same(ApoDevices.Ok, Repair("-", setup.ToString()), "repairs from memory");
            Check.Same(setup.ToString(), ApoDevices.ReadState(New, out _).ToString(), "as it was");
        }

        static void Defaults()
        {
            Fresh();
            Device(New, 1, "TOPPING DX1 II");
            Check.Same(ApoDevices.Ok, Repair("-"), "repairs with nothing to go by");
            Check.Same(ApoDevices.PreMixGuid + ApoDevices.PostMixGuid, In(New, Sfx) + In(New, Efx), "the way Device Selector does");
        }

        /// Equalizer APO may be on other devices, which the EQ isn't for.
        static void OnlyOnTheDac()
        {
            using (var folder = new TempFolder())
            {
                Fresh();
                string file = folder.Write("daceqswitcher_active.txt", "");
                folder.Write("config.txt", "Include: daceqswitcher_active.txt\r\n");
                var eq = new Eq { Preamp = -3 };
                System.Func<string> now = () => File.ReadAllText(file).Replace("\r\n", "|");
                Device(Other, 1, "Realtek(R) Audio", Sfx, ApoDevices.PreMixGuid);
                Device(New, 1, "DX1 II", Sfx, DriverSfx);
                var apo = new EqualizerApo(folder.Path);
                apo.Use("A", eq, null, "DX1 II");
                Check.Same("Preamp: -3 dB|", now(), "not limited while Equalizer APO is not on the DAC");
                using (var fx = Registry.CurrentUser.CreateSubKey(Render + "\\" + New + "\\FxProperties")) fx.SetValue(Sfx, ApoDevices.PreMixGuid);
                apo.Check("DX1 II");
                Check.Same("Device: " + New + "|Preamp: -3 dB|Device: all|", now(), "once it is, only the DAC gets it");
                var time = File.GetLastWriteTimeUtc(file);
                System.Threading.Thread.Sleep(30);
                apo.Check("DX1 II");
                apo.Use("A", eq, null, "DX1 II");
                Check.Same(time, File.GetLastWriteTimeUtc(file), "and it is not written again");
                Device(Old, 4, "DX1 II", Sfx, ApoDevices.PreMixGuid);
                apo.Check("DX1 II");
                Check.That(now().Contains(New) && now().Contains(Old) && !now().Contains(Other), "with every device that it was before");
                apo.Use(null, null, null, "DX1 II");
                Check.Same("# No EQ|", now(), "no EQ");
                apo.Check("DX1 II");
                Check.Same("# No EQ|", now(), "stays none");
                apo = new EqualizerApo(folder.Path);
                apo.Use("A", eq, null, "DX1 II");
                Check.That(now().StartsWith("Device: "), "from the first time on after a start");
            }
        }

        static void LeftAlone()
        {
            Fresh();
            Device(Old, 4, "DX1 II", Sfx, ApoDevices.PreMixGuid);
            Check.That(ApoDevices.Check("DX1 II").Missing == null, "nothing to repair while the DAC is unplugged");
            Device(New, 1, "DX1 II", Sfx, DriverSfx);
            Check.Same(ApoDevices.Failed, EqualizerApo.RunAsHelper(new[] { "--eapo-repair", New + "\\..\\x", "-", "-", "" }), "only accepts a device");
            Check.Same(null, EqualizerApo.RunAsHelper(new[] { "--tray" }), "an ordinary start");
            Clear();
            Device(New, 1, "DX1 II", Sfx, DriverSfx);
            Check.That(!ApoDevices.ApoRegistered() && Repair("-") != ApoDevices.Ok && In(New, Sfx) == DriverSfx, "without Equalizer APO on the PC the device is left alone");
        }
    }
}
