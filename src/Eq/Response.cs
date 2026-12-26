using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace DacEqSwitcher
{
    /// Works out the frequency response of an EQ, for the graph and for the automatic preamp.
    static class Response
    {
        const int MaxIncludeDepth = 10, MaxSpectra = 8;
        static readonly Dictionary<string, Complex[][]> spectra = new Dictionary<string, Complex[][]>();
        static readonly Regex number = new Regex(@"[-+]?(\d+[.,]?\d*|[.,]\d+)([eE][-+]?\d+)?");
        static readonly Regex copyTerm = new Regex(@"^([-+]?[\d.,]+(?:dB)?)?\*?([A-Za-z]\w*|\d+)?$", RegexOptions.IgnoreCase);

        /// Left and right in dB at each frequency, or null if the EQ uses something that can't be worked out
        /// (conditions, expressions, plug-ins) or a file that can't be read. As in Equalizer APO, an impulse response at another
        /// sample rate does nothing.
        public static double[][] Of(Eq eq, string folder, double sampleRate, double[] frequencies) => Of(EqText.WriteActive(eq), folder, sampleRate, frequencies);

        /// The highest preamp at which nothing gets louder than the music itself, in steps of 0.1 dB.
        public static double SafePreamp(Eq eq, string folder, double sampleRate)
        {
            var steps = Steps(600, 10, Math.Min(24000, sampleRate / 2) * 0.99);
            string text = EqText.WriteActive(eq.WithPreamp(0));
            // it has to be safe with and without the impulse responses, because the DAC can change its rate at any time
            double peak = new[] { true, false }.Take(text.Contains("Convolution:") ? 2 : 1)
                .Select(all => Of(text, folder, sampleRate, steps, all)).Max(levels => levels == null ? 0 : levels.Max(side => side.Max()));
            return peak <= 0 ? 0 : -Math.Ceiling(peak * 10 - 1e-6) / 10;
        }

        /// Frequencies spread evenly over a logarithmic scale.
        public static double[] Steps(int count, double from, double to) =>
            Enumerable.Range(0, count + 1).Select(i => from * Math.Pow(to / from, (double)i / count)).ToArray();

        public static double[][] Of(string text, string folder, double sampleRate, double[] frequencies, bool anyRate = false)
        {
            var run = new Run { Folder = folder, Rate = sampleRate, F = frequencies, AnyRate = anyRate };
            try { run.Text(text, 0); }
            catch (Exception ex) when (ex is NotSupportedException || ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) { return null; }
            return new[] { run.Decibels("L"), run.Decibels("R") };
        }

        sealed class Run
        {
            public string Folder;
            public double Rate;
            public bool AnyRate;   // also impulse responses at another rate
            public double[] F;
            readonly Dictionary<string, Complex[]> channels = new Dictionary<string, Complex[]>();
            List<string> selected = new List<string> { "L", "R" };

            Complex[] Channel(string name)
            {
                if (!channels.TryGetValue(name, out var c))
                    channels[name] = c = Enumerable.Repeat(name == "L" || name == "R" ? Complex.One : Complex.Zero, F.Length).ToArray();
                return c;
            }

            public double[] Decibels(string name) => Channel(name).Select(c => 20 * Math.Log10(Math.Max(1e-6, c.Magnitude))).ToArray();

            void Apply(string channel, Func<double, Complex> gain)
            {
                var c = Channel(channel);
                for (int i = 0; i < F.Length; i++) c[i] *= gain(F[i]);
            }

            void Apply(Func<double, Complex> gain) => selected.ForEach(c => Apply(c, gain));

            /// The delay of one sample at a frequency.
            Complex Unit(double f) => Complex.FromPolarCoordinates(1, -2 * Math.PI * f / Rate);

            public void Text(string text, int depth)
            {
                var outer = selected;
                foreach (var line in EqText.Lines(text))
                {
                    string command = EqText.Command(line);
                    if (command == null) continue;
                    string value = EqText.Argument(line);
                    if (value.IndexOf('`') >= 0) throw new NotSupportedException();
                    switch (command)
                    {
                        case "Device": break;
                        case "Channel": selected = Select(value); break;
                        case "Preamp": double gain = Math.Pow(10, Numbers(value).FirstOrDefault() / 20); Apply(f => gain); break;
                        case "Filter": Filter(value); break;
                        case "Delay": Delay(value); break;
                        case "Copy": Copy(value); break;
                        case "GraphicEQ": Graphic(value); break;
                        case "Convolution": Convolve(PathOf(value)); break;
                        case "Include":
                            if (depth >= MaxIncludeDepth) throw new NotSupportedException();
                            Text(File.ReadAllText(PathOf(value)), depth + 1);
                            break;
                        default: throw new NotSupportedException();
                    }
                }
                selected = outer;
            }

            string PathOf(string value) => Path.Combine(Folder, value.Replace('\\', Path.DirectorySeparatorChar));

            List<string> Select(string value)
            {
                var words = value.ToUpperInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w == "1" ? "L" : w == "2" ? "R" : w).ToList();
                return words.Contains("ALL") ? new[] { "L", "R" }.Union(channels.Keys).ToList() : words.Where(w => w == "L" || w == "R" || channels.ContainsKey(w)).ToList();
            }

            void Filter(string value)
            {
                var iir = Regex.Match(value, @"^ON\s+IIR\s+Order\s+(\d+)\s+Coefficients\s+(.*)$", RegexOptions.IgnoreCase);
                if (iir.Success)
                {
                    int order = int.Parse(iir.Groups[1].Value);
                    var c = Numbers(iir.Groups[2].Value);
                    if (c.Count == 2 * (order + 1)) Apply(f => Polynomial(c.Take(order + 1), Unit(f)) / Polynomial(c.Skip(order + 1), Unit(f)));
                    return;
                }
                var filter = EqText.ReadFilter(value);
                if (filter == null || !filter.Works) return;
                var k = Biquad(filter);
                Apply(f => Polynomial(k.Take(3), Unit(f)) / Polynomial(k.Skip(3), Unit(f)));
            }

            static Complex Polynomial(IEnumerable<double> coefficients, Complex z) => coefficients.Reverse().Aggregate(Complex.Zero, (sum, c) => sum * z + c);

            /// b0 b1 b2 a0 a1 a2, as in Equalizer APO (Robert Bristow-Johnson's formulas).
            double[] Biquad(EqFilter x)
            {
                double a = Math.Pow(10, x.Gain / 40), fc = x.Fc;
                string type = x.Type;
                if (type.EndsWith("c"))   // corner to centre frequency
                {
                    double slope = 1 / ((1 / (x.Q * x.Q) - 2) / (a + 1 / a) + 1), factor = Math.Pow(10, Math.Abs(x.Gain) / 80 / slope);
                    fc = type[0] == 'L' ? fc * factor : fc / factor;
                    type = type.Substring(0, 2);
                }
                double w = 2 * Math.PI * Math.Min(fc / Rate, 0.499), c = Math.Cos(w), alpha = Math.Sin(w) / 2 / x.Q, root = 2 * Math.Sqrt(a) * alpha, s = type == "LS" ? 1 : -1;
                switch (type)
                {
                    case "PK": return new[] { 1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a };
                    case "LS":
                    case "HS":
                        return new[] { a * (a + 1 - s * (a - 1) * c + root), s * 2 * a * (a - 1 - s * (a + 1) * c), a * (a + 1 - s * (a - 1) * c - root),
                                       a + 1 + s * (a - 1) * c + root, -s * 2 * (a - 1 + s * (a + 1) * c), a + 1 + s * (a - 1) * c - root };
                    case "LP": return new[] { (1 - c) / 2, 1 - c, (1 - c) / 2, 1 + alpha, -2 * c, 1 - alpha };
                    case "HP": return new[] { (1 + c) / 2, -1 - c, (1 + c) / 2, 1 + alpha, -2 * c, 1 - alpha };
                    case "BP": return new[] { alpha, 0, -alpha, 1 + alpha, -2 * c, 1 - alpha };
                    case "NO": return new[] { 1, -2 * c, 1, 1 + alpha, -2 * c, 1 - alpha };
                    default: return new[] { 1 - alpha, -2 * c, 1 + alpha, 1 + alpha, -2 * c, 1 - alpha };
                }
            }

            void Delay(string value)
            {
                double amount = Numbers(value).FirstOrDefault();
                double samples = Math.Floor((value.IndexOf("sample", StringComparison.OrdinalIgnoreCase) >= 0 ? amount : amount * Rate / 1000) + 0.5);
                Apply(f => Complex.FromPolarCoordinates(1, -2 * Math.PI * f / Rate * samples));
            }

            /// "L=0.5*L+-3dB*R" and so on. Every assignment on the line uses the values from before it.
            void Copy(string value)
            {
                var result = new Dictionary<string, Complex[]>();
                foreach (var assignment in value.ToUpperInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var sides = assignment.Split('=');
                    if (sides.Length != 2) continue;
                    var sum = new Complex[F.Length];
                    foreach (var term in Regex.Split(sides[1], @"(?<=[A-Z0-9])\+"))
                    {
                        var m = copyTerm.Match(term);
                        if (!m.Success) throw new NotSupportedException();
                        string factor = m.Groups[1].Value, from = m.Groups[2].Value;
                        double gain = factor == "" ? 1 : Numbers(factor).FirstOrDefault();
                        if (factor.EndsWith("DB")) gain = Math.Pow(10, gain / 20);
                        if (from == "") continue;   // a constant: silence for our purpose
                        var source = Channel(from == "1" ? "L" : from == "2" ? "R" : from);
                        for (int i = 0; i < sum.Length; i++) sum[i] += gain * source[i];
                    }
                    result[sides[0]] = sum;
                }
                foreach (var r in result) channels[r.Key] = r.Value;
            }

            /// Straight lines between the points on a logarithmic scale, flat outside.
            void Graphic(string value)
            {
                var n = Numbers(value);
                var points = Enumerable.Range(0, n.Count / 2).Select(i => new { Hz = n[2 * i], Db = n[2 * i + 1] }).Where(p => p.Hz > 0).OrderBy(p => p.Hz).ToList();
                if (points.Count == 0) return;
                Apply(f =>
                {
                    int i = points.FindIndex(p => p.Hz >= f);
                    double db = i == 0 ? points[0].Db : i < 0 ? points[points.Count - 1].Db
                        : points[i - 1].Db + (points[i].Db - points[i - 1].Db) * Math.Log(f / points[i - 1].Hz) / Math.Log(points[i].Hz / points[i - 1].Hz);
                    return Math.Pow(10, db / 20);
                });
            }

            /// Each selected channel in turn uses the file's next channel.
            void Convolve(string path)
            {
                int rate = AudioFile.RateOf(path);
                if (rate > 0 && rate != Rate && !AnyRate) return;
                var file = Spectrum(path);
                for (int i = 0; i < selected.Count; i++)
                {
                    var c = Channel(selected[i]);
                    for (int k = 0; k < F.Length; k++) c[k] *= file[i % file.Length][k];
                }
            }

            /// Each channel of a file at every frequency. The last few are kept, because an EQ is worked out again at every
            /// move of a slider.
            Complex[][] Spectrum(string path)
            {
                string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + F.Length + "|" + F[F.Length - 1];
                if (spectra.TryGetValue(key, out var known)) return known;
                var file = AudioFile.Read(path);
                if (spectra.Count >= MaxSpectra) spectra.Clear();
                return spectra[key] = file.Samples.Select(samples => F.Select(f => Transform(samples, f / file.SampleRate)).ToArray()).ToArray();
            }

            /// The response of an impulse response at one frequency, given in cycles per sample.
            static Complex Transform(float[] samples, double f)
            {
                double stepRe = Math.Cos(2 * Math.PI * f), stepIm = -Math.Sin(2 * Math.PI * f), re = 1, im = 0, sumRe = 0, sumIm = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    sumRe += samples[i] * re;
                    sumIm += samples[i] * im;
                    double next = re * stepRe - im * stepIm;
                    im = re * stepIm + im * stepRe;
                    re = next;
                }
                return new Complex(sumRe, sumIm);
            }

            static List<double> Numbers(string text)
            {
                if (text.IndexOf('.') < 0) text = text.Replace(',', '.');
                return number.Matches(text).Cast<Match>().Select(m => double.Parse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();
            }
        }
    }
}
