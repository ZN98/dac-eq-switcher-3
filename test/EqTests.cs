using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DacEqSwitcher.Tests
{
    static class EqTests
    {
        static readonly double[] frequencies = { 25, 40, 63, 100, 160, 250, 400, 1000, 2500, 4000, 6300, 10000, 16000 };

        public static void Run()
        {
            LikeEqualizerApo();
            WrittenBack();
            Channels();
            Impulses();
            Files();
        }

        /// The app's calculations against the reference.
        static void LikeEqualizerApo()
        {
            string name = null, text = "";
            double rate = 0;
            double[][] sides = null;
            foreach (var line in File.ReadAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reference.txt")))
            {
                if (line.StartsWith("case ")) { name = line.Substring(5); text = ""; sides = null; }
                else if (line.StartsWith("rate ")) rate = double.Parse(line.Substring(5));
                else if (line.StartsWith("| ")) text += line.Substring(2) + "\n";
                else if (line.StartsWith("L ") || line.StartsWith("R "))
                {
                    if (sides == null)
                    {
                        sides = Response.Of(text, "", rate, frequencies);
                        var eq = EqText.Read(text);
                        CompareSound(name + ", stored", Response.Of(EqText.Read(EqText.Write(eq)), "", rate, frequencies), sides);
                    }
                    var expected = line.Substring(2).Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                    var actual = sides[line[0] == 'L' ? 0 : 1];
                    double difference = expected.Zip(actual, (a, b) => a < -40 && b < -40 ? 0 : Math.Abs(a - b)).Max();
                    Check.That(difference < 0.1, name + ", " + line[0] + ": " + difference.ToString("0.000") + " dB off");
                }
            }
        }

        static void CompareSound(string what, double[][] a, double[][] b, double tolerance = 0.02)
        {
            double difference = Enumerable.Range(0, 2).Max(s => a[s].Zip(b[s], (x, y) => x < -40 && y < -40 ? 0 : Math.Abs(x - y)).Max());
            Check.That(difference < tolerance, what + ": " + difference.ToString("0.000") + " dB off");
        }

        static void WrittenBack()
        {
            var eq = new Eq { Preamp = -4.5, PreampRight = -2, Auto = true, Swap = true };
            eq.Tabs.Add(new EqTab { Filters = { new EqFilter { Fc = 1234.56, Gain = 3, Q = 1.234 }, new EqFilter { Type = "LSc", Fc = 1250, Gain = 2, On = false } } });
            eq.Tabs.Add(new EqTab { Channel = "L", Name = "Bass", Off = true, Filters = { new EqFilter { Type = "HP", Fc = 30, Q = 0.7071 } }, Parts = { new EqPart { Line = "Delay: 1 ms", On = false } } });
            string text = EqText.Write(eq);
            Check.Same(Json.Write(eq.ToJson()), Json.Write(EqText.Read(text).ToJson()), "an EQ reads back as it was stored");
            Check.Same(text, EqText.Write(EqText.Read(text)), "and is written the same again");
            Check.Same(Json.Write(eq.ToJson()), Json.Write(Eq.FromJson((Obj)Json.Parse(Json.Write(eq.ToJson()))).ToJson()), "also by way of the page");
            Check.That(!EqText.WriteActive(eq).Contains("30 Hz") && !EqText.WriteActive(eq).Contains("1250"), "what is switched off isn't sent to Equalizer APO");
            Check.That(EqText.Read("Copy: L=R").Locked && EqText.Read("If: 1").LockedBy == "If", "channel mixing and conditions can't be edited");
            Check.That(EqText.Read("something else").Empty, "a text without an EQ");
        }

        static void Channels()
        {
            Func<string, string> where = text => string.Join(" ", EqText.Read(text).Tabs.Select(t => t.Channel + t.Filters.Count));
            const string f = "Filter: ON PK Fc 100 Hz Gain 1 dB Q 1\n";
            Check.Same("all1", where(f), "without a Channel line: all");
            Check.Same("all1 L1 R2", where("Channel: L\n" + f + "Channel: R\n" + f + f + "Channel: all\n" + f), "each channel's own");
            Check.Same("all1", where("Channel: L R\n" + f), "both are all");
            Check.Same("R1", where("Channel: 2\n" + f + "Channel: C\n" + f), "by number; channels a DAC doesn't have are left out");
            var pre = EqText.Read("Preamp: -3 dB\nChannel: L\nPreamp: -2 dB\n");
            Check.Same("-3 -2 0", pre.Preamp + " " + pre.PreampLeft + " " + pre.PreampRight, "preamps");
        }

        static void Impulses()
        {
            using (var folder = new TempFolder())
            {
                // a short decaying impulse response at 44.1 kHz, in stereo
                var left = Enumerable.Range(0, 512).Select(i => (float)(Math.Exp(-i / 40.0) * Math.Cos(i * 0.2) * 0.5)).ToArray();
                var right = left.Select(v => v / 2).ToArray();
                var file = new AudioFile { SampleRate = 44100, Samples = new[] { left, right } };
                file.Save(folder["room.wav"]);
                var back = AudioFile.Read(folder["room.wav"]);
                Check.Same("44100 2 512", back.SampleRate + " " + back.Samples.Length + " " + back.Samples[0].Length, "a WAV file reads back");
                var once = Response.Of("Convolution: room.wav", folder.Path, 44100, frequencies);
                Check.Near(6.02, once[0][5] - once[1][5], 0.01, "one channel for each side");
                back.At(48000).Save(folder["room48.wav"]);
                CompareSound("converted to 48 kHz", Response.Of("Convolution: room48.wav", folder.Path, 48000, frequencies.Where(f => f <= 10000).ToArray()), Response.Of("Convolution: room.wav", folder.Path, 44100, frequencies.Where(f => f <= 10000).ToArray()), 0.1);
            }
        }

        static void Files()
        {
            using (var folder = new TempFolder())
            {
                var store = new EqStore(folder["eqs"]);
                var notes = new System.Collections.Generic.List<string>();
                new AudioFile { SampleRate = 48000, Samples = new[] { new[] { 1f, 0.5f } } }.Save(folder["ir.wav"]);
                var eq = store.Import(folder.Write("a.txt", "Convolution: ir.wav\nConvolution: gone.wav"), "A", notes);
                store.Save("A", eq);
                Check.Same("ir.wav gone.wav wasn't found", string.Join(" ", Directory.GetFiles(store.FilesOf("A")).Select(Path.GetFileName)) + " " + string.Join(" ", notes), "files an EQ needs come with it");
                store.Copy("A", "B");
                store.Rename("B", "C");
                Check.That(store.HasFiles("C") && !store.Exists("B"), "also when it is copied and renamed");
                store.Export("C", folder["export.txt"]);
                Check.That(File.ReadAllText(folder["export.txt"]).Contains("Convolution: ir.wav"), "and exported");
                eq.Tabs[0].Parts.Clear();
                store.Save("A", eq);
                Check.That(!store.HasFiles("A"), "and go when they aren't needed any more");
                var csv = store.Import(folder.Write("curve.csv", "frequency;gain\n20;3,5\n1000;0\n"), "A", notes);
                Check.Same("GraphicEQ: 20 3.5; 1000 0", csv.Tabs[0].Parts[0].Line, "a table becomes a graphic EQ");
                Check.Same("a-b", EqStore.Clean(" a/b. "), "names that can be file names");
            }
        }
    }
}
