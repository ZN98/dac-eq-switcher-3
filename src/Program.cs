using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DacEqSwitcher
{
    static class Program
    {
        public const string Name = "DAC Control", InTray = "--tray", AfterUpdate = "--updated";
        const int UpdateWaitMs = 15000;

        [STAThread]
        static int Main(string[] args)
        {
            if (EqualizerApo.RunAsHelper(args) is int result) return result;

            // Version 2 uses the first two names as well, so only one of them runs, and starting either one again shows the window
            using (var running = new Mutex(false, @"Local\DacEqSwitcher.Instance"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DacEqSwitcher.Show"))
            using (var version3 = new Mutex(false, @"Local\DacEqSwitcher3"))
            {
                bool only;
                try { only = running.WaitOne(args.Contains(AfterUpdate) ? UpdateWaitMs : 0); }
                catch (AbandonedMutexException) { only = true; }
                if (!only)
                {
                    if (IsFree(version3)) MessageBox.Show("Version 2, called DAC EQ Switcher, is running. Right-click its icon next to the clock, choose Exit, and start this one again.", Name);
                    else if (!args.Contains(InTray)) show.Set();
                    return 0;
                }
                version3.WaitOne();
                Run(!args.Contains(InTray), show);
                version3.ReleaseMutex();
                running.ReleaseMutex();
                return 0;
            }
        }

        static bool IsFree(Mutex mutex)
        {
            try
            {
                if (!mutex.WaitOne(0)) return false;
                mutex.ReleaseMutex();
            }
            catch (AbandonedMutexException) { mutex.ReleaseMutex(); }
            return true;
        }

        static void Run(bool showWindow, WaitHandle show)
        {
            Updater.CleanUp();
            Startup.Update();
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Log.Write("Error: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Error: " + e.ExceptionObject);
            var main = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(main);
            Resources.PrepareWebView();

            var around = new Surroundings();
            using (var app = new App(HidLink.Open, new EqualizerApo(), around, new AudioDevices(), new Keyboard()))
            using (var tray = new Tray(app, around, showWindow))
            {
                ThreadPool.RegisterWaitForSingleObject(show, (s, timedOut) => main.Post(_ => tray.ShowWindow(), null), null, Timeout.Infinite, false);
                app.Start();
                Application.Run(tray);
            }
        }
    }
}
