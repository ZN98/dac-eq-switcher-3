using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DacEqSwitcher.Tests
{
    /// The real tray icon and window on Windows, with a simulated DAC (see window.ps1).
    static class RealWindow
    {
        public static void Run(string folder)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Resources.PrepareWebView();
            string config = Path.Combine(folder, "config");
            Directory.CreateDirectory(config);
            File.WriteAllText(Path.Combine(config, "config.txt"), "Include: daceqswitcher_active.txt\r\n");
            File.WriteAllText(Path.Combine(config, "daceqswitcher_active.txt"), "");
            AppInfo.DataFolder = Path.Combine(folder, "data");
            var sim = new SimDac { Chatty = true };
            var around = new Surroundings();
            using (var app = new App((out DacModel model) => SimDac.Open(sim, out model), new EqualizerApo(config), around, new AudioDevices(), new Keyboard()))
            using (var tray = new Tray(app, around, false))
            {
                var eq = new Eq { Auto = true };
                eq.Tabs.Add(new EqTab { Filters = { new EqFilter { Type = "LS", Fc = 105, Gain = 5, Q = 0.7 }, new EqFilter { Fc = 2900, Gain = -3.2, Q = 1.6 }, new EqFilter { Type = "HS", Fc = 9000, Gain = 2, Q = 0.7 } } });
                app.Profiles.Save("Headphones", eq);
                app.Actions.Select("Headphones");
                app.Start();
                // the script opens and closes the window in turn
                var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DacEqSwitcherTest.Show");
                var main = SynchronizationContext.Current;
                ThreadPool.RegisterWaitForSingleObject(show, (s, timedOut) => main.Post(_ => tray.ShowWindow(), null), null, Timeout.Infinite, false);
                Application.Run(tray);
            }
        }
    }
}
