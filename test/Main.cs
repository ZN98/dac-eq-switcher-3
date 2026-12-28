using System;
using System.IO;
using System.Linq;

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
            RecycleBin.Put = path => { if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); };
            var loop = new Loop();
            if (args.Length > 0 && args[0] == "--ui") { PageHost.Run(loop, args.Contains("dx5")); return 0; }
            RebuildTests.Run(loop);
            EqTests.Run();
            ApoTests.Run();
            AppTests.Run(loop);
            Dx5Tests.Run(loop);
            SafetyTests.Run(loop);
            AppTests.RealRecycleBin(bin);
            return Check.Report();
        }
    }
}
