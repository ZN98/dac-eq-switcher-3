using System;
using System.IO;

namespace DacEqSwitcher.Tests
{
    static class Tests
    {
        /// No argument: the checks. --ui: for ui.py. --window folder: for window.ps1.
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--window") { RealWindow.Run(args[1]); return 0; }
            var bin = RecycleBin.Put;
            RecycleBin.Put = folder => Directory.Delete(folder, true);
            var loop = new Loop();
            if (args.Length > 0 && args[0] == "--ui") { PageHost.Run(loop); return 0; }
            if (args.Length > 1 && args[0] == "--only") { AppTests.Only(loop, args[1]); return Check.Report(); }
            EqTests.Run();
            ApoTests.Run();
            AppTests.Run(loop);
            AppTests.RealRecycleBin(bin);
            return Check.Report();
        }
    }
}
