using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Why the DAC can't be used. None: no DAC is plugged in.
    enum DacProblem { None, NotSupported, InUse, NotRecognized, NotAnswering, OldFirmware, NewFirmware }

    /// A DAC is plugged in, but can't be controlled now.
    sealed class DacUnavailableException : Exception
    {
        public readonly DacProblem Problem;
        public DacUnavailableException(DacProblem problem, string message) : base(message) => Problem = problem;
    }

    /// One of the connections a USB device offers for something other than sound.
    sealed class HidInterface
    {
        public string Path, Product;   // Product: null if Windows doesn't say, as it can be right after plugging in
        public int UsagePage, Usage, InputLength, OutputLength;

        public override string ToString() =>
            (Product ?? "no name") + " " + UsagePage.ToString("X4") + ":" + Usage.ToString("X4") + " " + InputLength + "/" + OutputLength;
    }

    /// Tells which of them controls the DAC.
    static class DacFinder
    {
        const int Usual = 1, OfTheMaker = 0xFF00;
        const int ReportLength = 17;   // 16 bytes after the report number

        /// The ones that can control a supported DAC, the best one first. It also has one for media keys. A DX1 II can have its
        /// control under another number, which TOPPING Home accepts for this model only, with exactly this size.
        /// silent: the path of one that was tried and never answered, so that another one gets its turn.
        public static List<HidInterface> Controls(IEnumerable<HidInterface> all, string silent = null)
        {
            var known = all.Where(i => DacModel.For(i.Product) != null).ToList();
            var usual = known.Where(i => i.UsagePage == Usual && i.InputLength > Frame.Length && i.OutputLength > Frame.Length);
            var other = known.Where(i => DacModel.For(i.Product) is Dx1 && i.UsagePage == OfTheMaker && i.Usage == 1 && i.InputLength == ReportLength && i.OutputLength == ReportLength);
            return usual.Concat(other).OrderBy(i => silent != null && i.Path == silent).ToList();
        }

        /// Why none of these can be used.
        public static DacProblem ProblemOf(IReadOnlyCollection<HidInterface> all) =>
            all.Count == 0 ? DacProblem.None
            : all.Any(i => i.Product == null || DacModel.For(i.Product) != null) ? DacProblem.NotRecognized
            : DacProblem.NotSupported;

        public static string Describe(IEnumerable<HidInterface> all) => string.Join(", ", all);
    }
}
