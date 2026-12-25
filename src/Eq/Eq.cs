using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// One slider. Types: PK peak, LS and HS shelves by centre frequency, LSc and HSc shelves by corner
    /// frequency, LP low-pass, HP high-pass, BP band-pass, NO notch, AP all-pass.
    sealed class EqFilter
    {
        public string Type = "PK";
        public double Fc = 1000, Gain, Q = 1.41;
        public bool On = true;

        public bool HasGain => HasGainType(Type);
        public static bool HasGainType(string type) => type == "PK" || type[1] == 'S';

        /// False if it leaves the sound as it is.
        public bool Works => On && (!HasGain || Gain != 0);
    }

    /// An Equalizer APO line that isn't a slider: GraphicEQ, Convolution, Delay or an IIR filter.
    sealed class EqPart
    {
        public string Line;
        public bool On = true;
    }

    /// A group of filters on one channel ("all", "L" or "R"). Tabs only keep an EQ organised: they all play together.
    sealed class EqTab
    {
        public string Channel = "all", Name;   // no name: shown as Main
        public bool Off;
        public List<EqFilter> Filters = new List<EqFilter>();
        public List<EqPart> Parts = new List<EqPart>();

        /// Nothing in it changes the sound yet.
        public bool Idle => Parts.Count == 0 && Filters.All(f => f.Type == "PK" && f.Gain == 0);
        public bool Empty => Parts.Count == 0 && Filters.Count == 0;
    }

    sealed class Eq
    {
        public static readonly string[] Channels = { "all", "L", "R" };

        public double Preamp, PreampLeft, PreampRight;
        public bool Auto, Swap;
        public List<EqTab> Tabs = new List<EqTab>();

        /// The command that keeps this EQ from being edited (it mixes channels or depends on order), and its text.
        public string LockedBy, LockedText;
        public bool Locked => LockedBy != null;

        public bool Idle => !Locked && (Auto || Preamp == 0) && PreampLeft == 0 && PreampRight == 0 && Tabs.All(t => t.Idle);
        public bool Empty => !Locked && Preamp == 0 && PreampLeft == 0 && PreampRight == 0 && Tabs.All(t => t.Empty);

        public double SidePreamp(string channel) => channel == "L" ? PreampLeft : channel == "R" ? PreampRight : 0;

        Eq With(double preamp, List<EqTab> tabs) => new Eq
        {
            Preamp = preamp, PreampLeft = PreampLeft, PreampRight = PreampRight, Swap = Swap, Tabs = tabs, LockedBy = LockedBy, LockedText = LockedText,
        };

        public Eq WithPreamp(double db) => With(db, Tabs);

        /// Only the filters that apply to both sides.
        public Eq Shared()
        {
            var eq = With(Preamp, Tabs.Where(t => t.Channel == "all").ToList());
            eq.PreampLeft = eq.PreampRight = 0;
            return eq;
        }

        /// Just one filter, at the same volume.
        public Eq Solo(int tab, int filter) => With(Preamp, new List<EqTab> { new EqTab { Channel = Tabs[tab].Channel, Filters = { Tabs[tab].Filters[filter] } } });

        /// Left and right don't get the same.
        public bool Sided => PreampLeft != PreampRight || Tabs.Any(t => t.Channel != "all" && !t.Off && !t.Idle);

        public static double ClampPreamp(double db) => Math.Max(-60, Math.Min(30, Math.Round(db, 2)));

        /// Adds an imported file. Its channels are kept as Equalizer APO reads them. On each channel it uses, the file
        /// gets a tab with its name, or fills the channel's only tab if nothing has been done there yet.
        /// Returns the channel to show.
        public string Add(Eq file, string name)
        {
            bool idle = Idle;
            string show = null;
            foreach (var channel in Channels)
            {
                var from = file.Tabs.Where(t => t.Channel == channel && !t.Empty).ToList();
                double side = file.SidePreamp(channel);
                if (channel == "L") PreampLeft = ClampPreamp(PreampLeft + side);
                if (channel == "R") PreampRight = ClampPreamp(PreampRight + side);
                if (from.Count == 0 && side == 0) continue;
                show = show ?? channel;
                if (from.Count == 0) continue;

                var here = Tabs.Where(t => t.Channel == channel).ToList();
                if (here.Count == 1 && here[0].Name == null && !here[0].Off && here[0].Idle) { Tabs.Remove(here[0]); here.Clear(); }
                foreach (var tab in from)
                {
                    tab.Name = Unused(tab.Name ?? name, here);
                    here.Add(tab);
                    Tabs.Add(tab);
                }
            }
            if (file.Preamp != 0 && idle) { Auto = false; Preamp = ClampPreamp(file.Preamp); }
            else if (!Auto) Preamp = ClampPreamp(Preamp + file.Preamp);
            Sort();
            return show ?? "all";
        }

        static string Unused(string name, List<EqTab> tabs)
        {
            if (name.Length > 30) name = name.Substring(0, 30).Trim();
            string free = name;
            for (int i = 2; tabs.Any(t => string.Equals(t.Name ?? "Main", free, StringComparison.OrdinalIgnoreCase)); i++) free = name + " (" + i + ")";
            return free;
        }

        public void Sort() => Tabs = Tabs.OrderBy(t => Array.IndexOf(Channels, t.Channel)).ToList();

        // ------------------------------------------------- to and from the interface --
        public Obj ToJson()
        {
            if (Locked) return new Obj { ["locked"] = LockedBy, ["swap"] = Swap };
            return new Obj
            {
                ["pre"] = Preamp, ["auto"] = Auto, ["swap"] = Swap,
                ["side"] = new Obj { ["L"] = new Obj { ["pre"] = PreampLeft }, ["R"] = new Obj { ["pre"] = PreampRight } },
                ["tabs"] = Tabs.Select(t => (object)new Obj
                {
                    ["ch"] = t.Channel, ["name"] = t.Name, ["off"] = t.Off,
                    ["f"] = t.Filters.Select(f => (object)new Obj { ["t"] = f.Type, ["fc"] = f.Fc, ["g"] = f.Gain, ["q"] = f.Q, ["on"] = f.On }).ToList(),
                    ["other"] = t.Parts.Select(p => (object)new Obj { ["l"] = p.Line, ["on"] = p.On }).ToList(),
                }).ToList(),
            };
        }

        public static Eq FromJson(Obj o)
        {
            var side = o.Sub("side") ?? new Obj();
            return new Eq
            {
                Preamp = ClampPreamp(o.Num("pre")), Auto = o.Flag("auto"), Swap = o.Flag("swap"),
                PreampLeft = ClampPreamp((side.Sub("L") ?? new Obj()).Num("pre")), PreampRight = ClampPreamp((side.Sub("R") ?? new Obj()).Num("pre")),
                Tabs = o.Items("tabs").OfType<Obj>().Where(t => Array.IndexOf(Channels, t.Str("ch")) >= 0).Select(t => new EqTab
                {
                    Channel = t.Str("ch"), Name = t.Str("name"), Off = t.Flag("off"),
                    Filters = t.Items("f").OfType<Obj>().Select(f => new EqFilter { Type = f.Str("t", "PK"), Fc = f.Num("fc", 1000), Gain = f.Num("g"), Q = f.Num("q", 1.41), On = f.Flag("on", true) }).ToList(),
                    Parts = t.Items("other").OfType<Obj>().Select(p => new EqPart { Line = p.Str("l", ""), On = p.Flag("on", true) }).ToList(),
                }).ToList(),
            };
        }
    }
}
