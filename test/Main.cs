using System;

namespace DacEqSwitcher.Tests
{
    static class Tests
    {
        static int Main(string[] args)
        {
            var loop = new Loop();
            if (args.Length > 0 && args[0] == "--ui") { PageHost.Run(loop); return 0; }
            EqTests.Run();
            ApoTests.Run();
            AppTests.Run(loop);
            return Check.Report();
        }
    }
}
