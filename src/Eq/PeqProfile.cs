using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// One on-device profile. A linked edit copies both channels, never aliases their filters.
    sealed class PeqProfile
    {
        public const int Count = 3, Capacity = 10;
        public static readonly string[] Types = { null, "PK", "LP", "HP", "LS", "HS" };

        public sealed class Side
        {
            public double Preamp;
            public List<EqFilter> Filters = new List<EqFilter>();

            public Obj ToJson() => new Obj
            {
                ["pre"] = Preamp,
                ["f"] = Filters.Select(f => new Obj
                {
                    ["t"] = f.Type, ["fc"] = f.Fc, ["g"] = f.Gain, ["q"] = f.Q, ["on"] = f.On
                }).ToList()
            };

            public bool SameAs(Side other) => Preamp == other.Preamp && Filters.Count == other.Filters.Count
                && Filters.Zip(other.Filters, SameFilter).All(same => same);
        }

        public string Name = "";
        public bool Both = true;
        public Side Left = new Side(), Right = new Side();

        public bool SameAs(PeqProfile other) => Name == other.Name && Left.SameAs(other.Left) && Right.SameAs(other.Right);
        public static bool SameFilter(EqFilter a, EqFilter b) => a == b || a != null && b != null &&
            a.Type == b.Type && a.Fc == b.Fc && a.Q == b.Q && a.Gain == b.Gain && a.On == b.On;
        public Obj ToJson() => new Obj { ["name"] = Name, ["both"] = Both, ["L"] = Left.ToJson(), ["R"] = Right.ToJson() };

        static double Fit(double value, double min, double max, int precision) =>
            Math.Max(min, Math.Min(max, Math.Round(value, precision)));

        static EqFilter Fit(EqFilter f) => new EqFilter
        {
            Type = f.Type, On = f.On, Fc = Fit(f.Fc, 20, 20000, 0), Q = Fit(f.Q, .1, 15, 4),
            Gain = f.HasGain ? Fit(f.Gain, -12, 12, 1) : 0
        };

        static Side Read(Obj side) => new Side
        {
            Preamp = Fit(side.Num("pre"), -12, 12, 1),
            Filters = side.Items("f").OfType<Obj>().Where(f => Array.IndexOf(Types, f.Str("t")) > 0).Take(Capacity)
                .Select(f => Fit(new EqFilter
                {
                    Type = f.Str("t"), Fc = f.Num("fc"), Gain = f.Num("g"), Q = f.Num("q"), On = f.Flag("on", true)
                })).ToList()
        };

        public static PeqProfile Edit(string name, Obj data) => new PeqProfile
        {
            Name = name, Both = data.Flag("both"), Left = Read(data.Sub("L")),
            Right = Read(data.Sub(data.Flag("both") ? "L" : "R"))
        };

        public Eq Export()
        {
            var eq = new Eq();
            if (Both)
            {
                eq.Preamp = Left.Preamp;
                eq.Tabs.Add(new EqTab { Filters = Left.Filters });
            }
            else
            {
                eq.PreampLeft = Left.Preamp;
                eq.PreampRight = Right.Preamp;
                eq.Tabs.Add(new EqTab { Channel = "L", Filters = Left.Filters });
                eq.Tabs.Add(new EqTab { Channel = "R", Filters = Right.Filters });
            }
            return eq;
        }

        /// Validate both channels before sending a single write to the DAC.
        public static string Import(string name, Eq eq, out PeqProfile profile)
        {
            profile = null;
            if (eq.Empty) return "It has nothing to import";
            if (eq.Locked || eq.Swap || eq.Tabs.Any(t => !t.Off && t.Parts.Any(p => p.On)))
                return "It has more than filters and a preamp";
            var problem = Channel(eq, "L", out var left);
            if (problem != null) return problem;
            problem = Channel(eq, "R", out var right);
            if (problem != null) return problem;
            profile = new PeqProfile { Name = name, Left = left, Right = right, Both = left.SameAs(right) };
            return null;
        }

        static string Channel(Eq eq, string channel, out Side result)
        {
            result = null;
            var filters = eq.Tabs.Where(t => !t.Off && (t.Channel == "all" || t.Channel == channel)).SelectMany(t => t.Filters).ToList();
            if (filters.Count > Capacity) filters = filters.Where(f => f.Works).ToList();
            double preamp = Math.Round(eq.Preamp + eq.SidePreamp(channel), 1);
            if (filters.Count > Capacity) return "It has more than 10 filters";
            if (filters.Any(f => Array.IndexOf(Types, f.Type) <= 0)) return "It has filter types that Local PEQ does not have";
            if (Math.Abs(preamp) > 12) return "Its preamp is not between −12dB and +12dB";
            if (filters.Any(f => Math.Abs(f.Gain) > 12)) return "It has gains that are not between −12dB and +12dB";
            if (filters.Any(f => f.Fc < 20 || f.Fc > 20000 || f.Q < .1 || f.Q > 15)) return "It has frequencies or Q values that are out of range";
            result = new Side { Preamp = preamp, Filters = filters.Select(Fit).ToList() };
            return null;
        }
    }
}
