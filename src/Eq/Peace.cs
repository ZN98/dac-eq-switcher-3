using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// Turns a Peace preset (.peace, an INI file) into Equalizer APO text.
    ///
    /// Speaker 0 is in the sections General, Frequencies, Gains, Qualities and Filters; other speakers use the
    /// same names with their number added. Each filter's values share a number: Frequency3, Gain3, Quality3, Filter3.
    static class Peace
    {
        static readonly CultureInfo inv = CultureInfo.InvariantCulture;

        /// Peace's filter type numbers that are known. No number means a peak filter.
        static readonly Dictionary<string, string> types = new Dictionary<string, string> { { "", "PK" }, { "14", "LSC" }, { "15", "HSC" } };

        sealed class Section : Dictionary<string, string>
        {
            public Section() : base(StringComparer.OrdinalIgnoreCase) { }
            public string Get(string key, string otherwise = "") => TryGetValue(key, out string v) && v != "" ? v : otherwise;
            public double Number(string key) => double.TryParse(Get(key), NumberStyles.Float, inv, out double v) ? v : 0;
        }

        public static string Convert(string text)
        {
            var file = Read(text);
            Func<string, Section> section = name => file.TryGetValue(name, out var s) ? s : new Section();
            var speakers = section("Speakers");
            var ids = speakers.Keys.Where(k => k.StartsWith("SpeakerId", StringComparison.OrdinalIgnoreCase)).Select(k => k.Substring(9)).Where(id => int.TryParse(id, out _)).OrderBy(int.Parse).ToList();
            if (ids.Count == 0) ids.Add("0");

            var o = new StringBuilder();
            foreach (var id in ids)
            {
                string suffix = id == "0" ? "" : id;
                Section frequencies = section("Frequencies" + suffix), gains = section("Gains" + suffix), qualities = section("Qualities" + suffix), filters = section("Filters" + suffix);
                o.Append("Channel: ").AppendLine(speakers.Get("SpeakerTargets" + id, "all"));
                double preamp = section("General").Number("PreAmp" + suffix);
                if (preamp != 0) o.AppendLine("Preamp: " + preamp.ToString("0.##", inv) + " dB");
                foreach (var n in frequencies.Keys.Select(k => k.Substring("Frequency".Length)))
                {
                    double gain = gains.Number("Gain" + n);
                    if (gain == 0) continue;
                    if (!types.TryGetValue(filters.Get("Filter" + n), out string type))
                        throw new FormatException("Filter " + n + " has a type that cannot be converted. Export the preset from Peace as a .txt file and import that instead");
                    o.AppendLine(string.Format(inv, "Filter: ON {0} Fc {1:0.##} Hz Gain {2:0.##} dB Q {3}", type, frequencies.Number("Frequency" + n), gain, qualities.Get("Quality" + n, "1.41")));
                }
            }
            return o.ToString();
        }

        static Dictionary<string, Section> Read(string text)
        {
            var file = new Dictionary<string, Section>(StringComparer.OrdinalIgnoreCase);
            Section current = null;
            foreach (var line in EqText.Lines(text).Select(l => l.Trim()))
            {
                int equals = line.IndexOf('=');
                if (line.StartsWith("[") && line.EndsWith("]")) file[line.Substring(1, line.Length - 2)] = current = new Section();
                else if (equals > 0 && current != null) current[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            return file;
        }
    }
}
