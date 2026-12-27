using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// One of the EQs in the DX1 II: up to ten filters and a preamp for each side. Here it is both as the page shows it and as
    /// the DAC stores it: numbers of 32 bits, first the name (4), then the preamps (4), then three for each of the 11 filters of a side.
    sealed class PeqProfile
    {
        public const int Count = 3, Most = 10, NameLength = 14;
        const int StoredName = 15, Bands = 11, PerBand = 3, PreampAt = 4, FiltersAt = 8, Least = FiltersAt + 2 * Bands * PerBand;   // the DAC stores an 11th filter but doesn't play it
        const double Unity = 1 << 25, MostGain = 12, LeastQ = 0.1, MostQ = 15;
        const int LowestHz = 20, HighestHz = 20000, QSteps = 10000;

        // by the DAC's numbers, from 1
        static readonly string[] types = { null, "PK", "LP", "HP", "LS", "HS" };

        public sealed class Side
        {
            public double Preamp;
            public List<EqFilter> Filters = new List<EqFilter>();
            public Side Copy() => new Side { Preamp = Preamp, Filters = Filters.Select(f => new EqFilter { Type = f.Type, Fc = f.Fc, Gain = f.Gain, Q = f.Q, On = f.On }).ToList() };
        }

        public string Name = "";
        public bool Both = true;   // the page edits the two sides together. The DAC doesn't store that: it is so while they are the same
        public Side Left = new Side(), Right = new Side();

        // ---------------------------------------------------------- as the DAC has it --
        uint[] words = new uint[Least];

        /// Null if this isn't one.
        public static PeqProfile FromWords(uint[] words)
        {
            if (words.Length < Least) return null;
            var p = new PeqProfile { words = words, Left = ReadSide(words, 0), Right = ReadSide(words, 1) };
            if (p.Left == null || p.Right == null) return null;
            p.Name = Encoding.UTF8.GetString(words.Take(4).SelectMany(BitConverter.GetBytes).Take(StoredName).TakeWhile(b => b != 0).ToArray()).Trim();
            p.Both = Mark(p.Left) == Mark(p.Right);
            return p;
        }

        public IEnumerable<uint> Words => words;

        static int FilterAt(int side, int i) => FiltersAt + (side * Bands + i) * PerBand;

        static Side ReadSide(uint[] words, int right)
        {
            var side = new Side { Preamp = ReadPreamp(words, right) };
            for (int i = 0; i < Most; i++)
            {
                int at = FilterAt(right, i);
                if ((words[at] & 1) != 0 && TypeOf(words[at]) == null) return null;   // one this app doesn't know
                var f = ReadFilter(words, at);
                if (f != null) side.Filters.Add(f);
            }
            return side;
        }

        static double ReadPreamp(uint[] words, int right)
        {
            uint preamp = words[PreampAt + 2 * right + 1];
            return (words[PreampAt + 2 * right] & 1) == 0 || preamp == 0 ? 0 : Math.Round(20 * Math.Log10(preamp / Unity), 1);
        }

        static string TypeOf(uint word) => types.ElementAtOrDefault((int)(word >> 8 & 0xFF));

        /// Null for one that isn't used: it is off and wouldn't change anything.
        static EqFilter ReadFilter(uint[] words, int at)
        {
            var f = new EqFilter { Type = TypeOf(words[at]), On = (words[at] & 1) != 0, Fc = words[at + 1], Q = words[at + 2] / (double)QSteps };
            if (f.Type == null) return null;
            if (f.HasGain) f.Gain = GainOf(words[at]) / 10.0;
            return f.On || !f.HasGain || f.Gain != 0 ? f : null;
        }

        static int GainOf(uint word) => (sbyte)(word >> 16 & 0xFF);   // tenths of a dB

        /// The settings of the DAC to change, by their number, so that it has what the two sides are now: a list for each preamp and filter that
        /// is different. All of a filter is sent, and whether it is on last, as TOPPING's own app does.
        public List<List<KeyValuePair<int, uint>>> Store()
        {
            var old = words;
            words = (uint[])old.Clone();
            for (int right = 0; right < 2; right++)
            {
                var side = right == 1 ? Right : Left;
                if (ReadPreamp(old, right) != side.Preamp)
                {
                    words[PreampAt + 2 * right] = 1;
                    words[PreampAt + 2 * right + 1] = (uint)Math.Round(Math.Pow(10, side.Preamp / 20) * Unity);
                }
                if (Mark(side) == Mark(ReadSide(old, right))) continue;   // TOPPING's app may leave some in between unused
                for (int i = 0; i < Most; i++)
                {
                    var f = side.Filters.ElementAtOrDefault(i);
                    int at = FilterAt(right, i);
                    if (Mark(f) == Mark(ReadFilter(old, at))) continue;
                    f = f ?? unused;
                    words[at] = (f.On ? 1u : 0) | (uint)Array.IndexOf(types, f.Type) << 8 | (uint)((int)Math.Round(f.Gain * 10) & 0xFF) << 16;
                    words[at + 1] = (uint)f.Fc;
                    words[at + 2] = (uint)Math.Round(f.Q * QSteps);
                }
            }
            return Settings(words).Zip(Settings(old), (now, before) => now.SequenceEqual(before) ? null : now).Where(change => change != null).ToList();
        }

        /// Each preamp and whether it is on, and type, frequency, gain, Q and on of every filter.
        static IEnumerable<List<KeyValuePair<int, uint>>> Settings(uint[] words)
        {
            const int Preamps = 0x9C01, First = 0x9101;
            for (int right = 0; right < 2; right++)
            {
                yield return Numbered(Preamps + 2 * right, words[PreampAt + 2 * right + 1], words[PreampAt + 2 * right] & 1);
                for (int i = 0; i < Most; i++)
                {
                    int at = FilterAt(right, i);
                    yield return Numbered(First + (i << 8) + 5 * right, words[at] >> 8 & 0xFF, words[at + 1], unchecked((uint)GainOf(words[at])), words[at + 2], words[at] & 1);
                }
            }
        }

        static List<KeyValuePair<int, uint>> Numbered(int first, params uint[] values) => values.Select((v, i) => new KeyValuePair<int, uint>(first + i, v)).ToList();

        static readonly EqFilter unused = new EqFilter { Type = "PK", Fc = 632, Q = 0.707, On = false };   // as in a new DAC

        /// To compare two of them.
        public string Mark() => Name + "|" + Mark(Left) + "|" + Mark(Right);
        static string Mark(Side side) => side.Preamp + ":" + string.Join(",", side.Filters.Select(Mark));
        static string Mark(EqFilter f) => f == null ? "" : f.Type + " " + f.Fc + " " + f.Gain + " " + f.Q + " " + f.On;

        /// Gives it another name, with the characters and the length that the DAC takes. Returns what the DAC has to store.
        public uint[] Rename(string name)
        {
            name = string.Concat(name.Where(c => c >= ' ' && c <= '~').Take(NameLength)).Trim();
            var bytes = words.Take(4).SelectMany(BitConverter.GetBytes).ToArray();   // the last one isn't part of the name
            Array.Clear(bytes, 0, StoredName);
            Encoding.ASCII.GetBytes(name, 0, name.Length, bytes, 0);
            words = (uint[])words.Clone();
            for (int i = 0; i < 4; i++) words[i] = BitConverter.ToUInt32(bytes, 4 * i);
            Name = name;
            return words.Take(3).Concat(new[] { words[3] & 0xFFFFFF }).ToArray();
        }

        // ------------------------------------------------------- as the page and files have it --
        public Obj ToJson() => new Obj { ["name"] = Name, ["both"] = Both, ["L"] = ToJson(Left), ["R"] = ToJson(Right) };

        static Obj ToJson(Side side) => new Obj
        {
            ["pre"] = side.Preamp,
            ["f"] = side.Filters.Select(f => (object)new Obj { ["t"] = f.Type, ["fc"] = f.Fc, ["g"] = f.Gain, ["q"] = f.Q, ["on"] = f.On }).ToList(),
        };

        /// Takes over what was changed on the page.
        public void Take(Obj o)
        {
            Both = o.Flag("both");
            Left = SideFrom(o.Sub("L"));
            Right = Both ? Left.Copy() : SideFrom(o.Sub("R"));
        }

        /// No filters and no preamp.
        public void Clear()
        {
            Both = true;
            Left = new Side();
            Right = new Side();
        }

        static Side SideFrom(Obj o) => new Side
        {
            Preamp = Fit(o.Num("pre"), -MostGain, MostGain, 1),
            Filters = o.Items("f").OfType<Obj>().Where(f => Array.IndexOf(types, f.Str("t")) > 0).Take(Most).Select(f => Fitted(new EqFilter { Type = f.Str("t"), Fc = f.Num("fc"), Gain = f.Num("g"), Q = f.Num("q"), On = f.Flag("on", true) })).ToList(),
        };

        static double Fit(double v, double least, double most, int digits) => Math.Max(least, Math.Min(most, Math.Round(v, digits)));

        static EqFilter Fitted(EqFilter f)
        {
            f.Fc = Fit(f.Fc, LowestHz, HighestHz, 0);
            f.Gain = f.HasGain ? Fit(f.Gain, -MostGain, MostGain, 1) : 0;
            f.Q = Fit(f.Q, LeastQ, MostQ, 4);
            return f;
        }

        /// The same as an EQ of Equalizer APO, to store as a file.
        public Eq ToEq()
        {
            var eq = new Eq();
            if (Both)
            {
                eq.Preamp = Left.Preamp;
                eq.Tabs.Add(new EqTab { Filters = Left.Filters });
                return eq;
            }
            eq.PreampLeft = Left.Preamp;
            eq.PreampRight = Right.Preamp;
            eq.Tabs.Add(new EqTab { Channel = "L", Filters = Left.Filters });
            eq.Tabs.Add(new EqTab { Channel = "R", Filters = Right.Filters });
            return eq;
        }

        /// Takes over an EQ from a file. Returns why it can't be used, or null: nothing is left out or made to fit.
        public string Take(Eq eq)
        {
            if (eq.Locked || eq.Swap || eq.Tabs.Any(t => !t.Off && t.Parts.Any(p => p.On))) return "It has more than filters and a preamp";
            string problem = null;
            Side left = SideFrom(eq, "L", ref problem), right = SideFrom(eq, "R", ref problem);
            if (problem != null) return problem;
            Both = Mark(left) == Mark(right);
            Left = left;
            Right = right;
            return null;
        }

        static Side SideFrom(Eq eq, string channel, ref string problem)
        {
            var side = new Side { Preamp = Math.Round(eq.Preamp + eq.SidePreamp(channel), 1), Filters = eq.Tabs.Where(t => !t.Off && (t.Channel == "all" || t.Channel == channel)).SelectMany(t => t.Filters).ToList() };
            if (side.Filters.Count > Most) side.Filters = side.Filters.Where(f => f.Works).ToList();
            if (side.Filters.Count > Most) problem = $"It has more than {Most} filters";
            else if (side.Filters.Any(f => Array.IndexOf(types, f.Type) < 0)) problem = "It has filter types that Local PEQ does not have";
            else if (Math.Abs(side.Preamp) > MostGain) problem = $"Its preamp is not between −{MostGain}dB and +{MostGain}dB";
            else if (side.Filters.Any(f => Math.Abs(f.Gain) > MostGain)) problem = $"It has gains that are not between −{MostGain}dB and +{MostGain}dB";
            else if (side.Filters.Any(f => f.Fc < LowestHz || f.Fc > HighestHz || f.Q < LeastQ || f.Q > MostQ)) problem = "It has frequencies or Q values that are out of range";
            else side.Filters = side.Copy().Filters.Select(Fitted).ToList();
            return side;
        }
    }
}
