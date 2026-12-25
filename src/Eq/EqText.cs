using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DacEqSwitcher
{
    /// EQs as Equalizer APO text. What Equalizer APO has no command for (tab names, switched-off tabs, Auto)
    /// is kept in comments, so a stored or exported EQ also works in Equalizer APO as it is.
    static class EqText
    {
        const string TabMark = "# Tab:", OffTabMark = "# Tab (off):", OffMark = "# Off: ", MutedMark = "# Muted: ",
                     AutoMark = "# Auto preamp", SwapMark = "# Swap L/R", SwapCopy = "Copy: L=R R=L";
        static readonly CultureInfo inv = CultureInfo.InvariantCulture;

        /// Every command Equalizer APO knows. It is case-sensitive; Filter may be followed by a number.
        static readonly string[] commands =
        {
            "Preamp", "Filter", "Channel", "GraphicEQ", "Copy", "Delay", "Convolution", "Stage", "Include", "Device",
            "Eval", "If", "ElseIf", "Else", "EndIf", "VSTPlugin", "LoudnessCorrection",
        };

        static readonly HashSet<string> sliders = new HashSet<string> { "Preamp", "Filter", "Channel", "GraphicEQ", "Delay", "Convolution" };

        /// Equalizer APO's filter names and the slider type each one is.
        static readonly Dictionary<string, string> types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "PK", "PK" }, { "PEQ", "PK" }, { "Modal", "PK" }, { "LS", "LS" }, { "HS", "HS" }, { "LSC", "LS" }, { "HSC", "HS" }, { "LP", "LP" }, { "LPQ", "LP" },
            { "HP", "HP" }, { "HPQ", "HP" }, { "BP", "BP" }, { "NO", "NO" }, { "AP", "AP" },
        };

        /// The other way round. LSC and HSC take the centre frequency, LS and HS with a Q the corner frequency.
        static readonly Dictionary<string, string> names = new Dictionary<string, string>
        {
            { "PK", "PK" }, { "LS", "LSC" }, { "HS", "HSC" }, { "LSc", "LS" }, { "HSc", "HS" }, { "LP", "LPQ" }, { "HP", "HPQ" }, { "BP", "BP" }, { "NO", "NO" }, { "AP", "AP" },
        };

        public static IEnumerable<string> Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        /// The command on a line, or null if Equalizer APO would ignore the line.
        public static string Command(string line)
        {
            int colon = line.IndexOf(':');
            if (colon < 0 || line.TrimStart().StartsWith("#")) return null;
            string name = line.Substring(0, colon).Trim();
            return name.StartsWith("Filter", StringComparison.Ordinal) ? "Filter" : commands.Contains(name) ? name : null;
        }

        public static string Argument(string line) => line.Substring(line.IndexOf(':') + 1).Trim();

        // -------------------------------------------------------------- writing --
        static string Number(double v, string format) => v.ToString(format, inv);

        /// Two decimals at most: Equalizer APO reads a frequency with exactly three as thousands (1.250 is 1250 Hz).
        static string Line(EqFilter f) => "Filter: " + (f.On ? "ON " : "OFF ") + names[f.Type] + " Fc " + Number(f.Fc, "0.##") + " Hz"
            + (f.HasGain ? " Gain " + Number(f.Gain, "0.##") + " dB" : "") + " Q " + Number(f.Q, "0.####");

        static string PreampLine(double db) => "Preamp: " + Number(db, "0.##") + " dB";

        /// The whole EQ, for storing and exporting.
        public static string Write(Eq eq)
        {
            var o = new StringBuilder();
            Action<string> add = l => o.Append(l).Append("\r\n");
            if (eq.Auto) add(AutoMark);
            if (eq.Swap) { add(SwapMark); add("Channel: all"); add(SwapCopy); }
            if (eq.Locked) return o + eq.LockedText.Trim() + "\r\n";
            if (eq.Preamp != 0) add(PreampLine(eq.Preamp));
            foreach (var channel in Eq.Channels)
            {
                // tabs that were never touched are made again when the EQ is opened
                var tabs = eq.Tabs.Where(t => t.Channel == channel && (t.Name != null || t.Off || !t.Idle)).ToList();
                double pre = eq.SidePreamp(channel);
                if (tabs.Count == 0 && pre == 0) continue;
                if (channel != "all") add("Channel: " + channel);
                if (pre != 0) add(PreampLine(pre));
                foreach (var t in tabs)
                {
                    string off = t.Off ? OffMark : "";
                    add(((t.Off ? OffTabMark : TabMark) + " " + t.Name).TrimEnd());
                    foreach (var f in t.Filters) add(off + Line(f));
                    foreach (var p in t.Parts) add(off + (p.On ? "" : MutedMark) + p.Line);
                }
            }
            if (o.ToString().Contains("\r\nChannel: ") || o.ToString().StartsWith("Channel: ")) add("Channel: all");
            return o.ToString();
        }

        /// Only what changes the sound, for Equalizer APO to run.
        public static string WriteActive(Eq eq)
        {
            var o = new StringBuilder();
            Action<string> add = l => o.Append(l).Append("\r\n");
            if (eq.Swap) add(SwapCopy);
            if (eq.Locked) return o + eq.LockedText.Trim() + "\r\nChannel: all\r\n";
            if (eq.Preamp != 0) add(PreampLine(eq.Preamp));
            bool side = false;
            foreach (var channel in Eq.Channels)
            {
                var lines = new List<string>();
                if (eq.SidePreamp(channel) != 0) lines.Add(PreampLine(eq.SidePreamp(channel)));
                foreach (var t in eq.Tabs.Where(t => t.Channel == channel && !t.Off))
                {
                    lines.AddRange(t.Filters.Where(f => f.Works).Select(Line));
                    lines.AddRange(t.Parts.Where(p => p.On).Select(p => p.Line));
                }
                if (lines.Count == 0) continue;
                if (channel != "all") { add("Channel: " + channel); side = true; }
                lines.ForEach(add);
            }
            if (side) add("Channel: all");
            return o.ToString();
        }

        // -------------------------------------------------------------- reading --
        /// Reads any Equalizer APO text the way Equalizer APO does: it starts on all channels, and Channel lines change that.
        public static Eq Read(string text)
        {
            var eq = new Eq();
            var lines = Lines(text).Select(l => l.Trim()).ToList();
            int swap = lines.IndexOf(SwapMark);
            if (swap >= 0 && lines.Count > swap + 2 && lines[swap + 2] == SwapCopy) { eq.Swap = true; lines.RemoveRange(swap, 3); }

            var mixing = lines.Select(Command).FirstOrDefault(c => c != null && !sliders.Contains(c));
            if (mixing != null)
            {
                eq.LockedBy = mixing;
                eq.LockedText = string.Join("\r\n", lines).Trim();
                return eq;
            }

            string channel = "all";   // null: a channel this DAC doesn't have
            EqTab tab = null;
            Func<EqTab> current = () =>
            {
                if (tab == null) tab = eq.Tabs.FirstOrDefault(t => t.Channel == channel && t.Name == null && !t.Off);
                if (tab == null) eq.Tabs.Add(tab = new EqTab { Channel = channel });
                return tab;
            };
            foreach (var raw in lines)
            {
                string line = raw;
                if (line == AutoMark) { eq.Auto = true; continue; }
                bool offTab = line.StartsWith(OffTabMark);
                if ((offTab || line.StartsWith(TabMark)) && channel != null)
                {
                    string name = line.Substring((offTab ? OffTabMark : TabMark).Length).Trim();
                    eq.Tabs.Add(tab = new EqTab { Channel = channel, Off = offTab, Name = name == "" ? null : name });
                    continue;
                }
                if (line.StartsWith(OffMark) && tab != null && tab.Off) line = line.Substring(OffMark.Length);
                bool muted = line.StartsWith(MutedMark);
                if (muted) line = line.Substring(MutedMark.Length);

                string command = Command(line);
                if (command == null) continue;
                string value = Argument(line);
                if (command == "Channel") { channel = ChannelOf(value); tab = null; }
                else if (channel == null) continue;
                else if (command == "Preamp") AddPreamp(eq, channel, value);
                else if (command != "Filter") current().Parts.Add(new EqPart { Line = line, On = !muted });
                else if (Regex.IsMatch(value, @"^ON\s+IIR\s", RegexOptions.IgnoreCase)) current().Parts.Add(new EqPart { Line = line, On = !muted });
                else
                {
                    var f = ReadFilter(value);
                    if (f != null) current().Filters.Add(f);
                }
            }
            eq.Sort();
            return eq;
        }

        static string ChannelOf(string value)
        {
            var words = value.ToUpperInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool all = words.Contains("ALL"), left = all || words.Contains("L") || words.Contains("1"), right = all || words.Contains("R") || words.Contains("2");
            return left && right ? "all" : left ? "L" : right ? "R" : null;
        }

        static void AddPreamp(Eq eq, string channel, string value)
        {
            double db = Find(@"^([-+\d.,eE]+)", value) ?? 0;
            if (channel == "L") eq.PreampLeft += db;
            else if (channel == "R") eq.PreampRight += db;
            else eq.Preamp += db;
        }

        static double? Find(string pattern, string text)
        {
            var m = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, inv, out double v) ? v : (double?)null;
        }

        /// One filter with the defaults Equalizer APO uses for what isn't given. Null if it would ignore the line.
        public static EqFilter ReadFilter(string value)
        {
            var m = Regex.Match(value, @"^(ON|OFF)\s+([A-Za-z]+)(.*)$", RegexOptions.IgnoreCase);
            if (!m.Success || !types.TryGetValue(m.Groups[2].Value, out string type)) return null;
            string name = m.Groups[2].Value.ToUpperInvariant(), rest = m.Groups[3].Value;
            var fcText = Regex.Match(rest, @"\sFc\s*([-+\d.,eE]+)\s*Hz", RegexOptions.IgnoreCase);
            double? fc = Find(@"\sFc\s*([-+\d.,eE]+)\s*Hz", rest), gain = Find(@"\sGain\s*([-+\d.,eE]+)\s*dB", rest),
                    q = Find(@"\sQ\s*([-+\d.,eE]+)", rest), octaves = Find(@"\sBW\s+Oct\s*([-+\d.,eE]+)", rest), slope = Find(@"^\s*([-+\d.,eE]+)\s*dB", rest);
            if (fc == null || fc <= 0) return null;
            if (Regex.IsMatch(fcText.Groups[1].Value, @"^\d+[.,]\d{3}$")) fc *= 1000;   // Room EQ Wizard's thousands

            bool shelf = type[1] == 'S';
            if (gain == null && (shelf || type == "PK")) return null;
            if (shelf)
            {
                bool corner = !name.EndsWith("C") && (q > 0 || slope > 0);
                if (!(q > 0))
                {
                    double a = Math.Pow(10, gain.Value / 40), s = slope > 0 ? slope.Value / 12 : 0.9;
                    q = 1 / Math.Sqrt((a + 1 / a) * (1 / s - 1) + 2);
                }
                if (corner) type += "c";
            }
            else if (octaves > 0)
            {
                double w = 2 * Math.PI * fc.Value / 48000;
                q = 1 / (2 * Math.Sinh(Math.Log(2) / 2 * octaves.Value * w / Math.Sin(w)));
            }
            else if (!(q > 0))
            {
                if (type == "PK" || type == "AP") return null;
                q = type == "NO" ? 30 : Math.Sqrt(0.5);
            }
            return new EqFilter
            {
                Type = type, Fc = Math.Round(fc.Value, 2), Gain = EqFilter.HasGainType(type) ? Math.Round(gain.Value, 2) : 0,
                Q = Math.Round(q.Value, 4), On = m.Groups[1].Value.Equals("ON", StringComparison.OrdinalIgnoreCase),
            };
        }
    }
}
