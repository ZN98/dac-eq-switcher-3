using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace DacEqSwitcher.Tests
{
    static class Check
    {
        static int failed, passed;

        public static void That(bool ok, string what)
        {
            if (ok) { passed++; return; }
            failed++;
            Console.WriteLine("FAIL  " + what);
        }

        public static void Same(object expected, object actual, string what) =>
            That(Equals(expected, actual), what + "\n      expected: " + expected + "\n      actual:   " + actual);

        public static void Near(double expected, double actual, double tolerance, string what) =>
            That(Math.Abs(expected - actual) <= tolerance, what + ": expected " + expected + ", got " + actual);

        public static int Report()
        {
            Console.WriteLine(passed + " checks passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }

    /// Stands in for the Windows message loop: everything the app does on its main thread runs here.
    sealed class Loop : SynchronizationContext
    {
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();

        public override void Post(SendOrPostCallback d, object state)
        {
            // The USB reader can post one last callback as the test page closes.
            try { work.Add(() => d(state)); }
            catch (InvalidOperationException) when (work.IsAddingCompleted) { }
        }

        public Loop() => SetSynchronizationContext(this);

        /// Runs until something is true. False if that takes too long.
        public bool Until(Func<bool> done, int ms = 4000)
        {
            int start = Environment.TickCount;
            while (!done())
            {
                int left = ms - (Environment.TickCount - start);
                if (left <= 0) return false;
                if (work.TryTake(out var action, Math.Min(left, 20))) action();
            }
            return true;
        }

        /// Whether the app is still at something, such as sending to the DAC. Null: there is no app.
        public Func<bool> Busy;
        const int EchoMs = 60, MostMs = 10000;

        /// Runs for a while, and on until the app is done: a slow PC takes longer than the time says.
        public void For(int ms)
        {
            Until(() => false, ms);
            bool late = Busy?.Invoke() == true;
            if (late)
            {
                Until(() => !Busy(), MostMs);
                Until(() => false, EchoMs);   // the DAC answers
            }
            while (work.TryTake(out var action)) action();
        }
        public void Forever() { foreach (var action in work.GetConsumingEnumerable()) action(); }
        public void Stop() => work.CompleteAdding();
    }

    sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dac-eq-" + Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Path);
        public string this[string name] => System.IO.Path.Combine(Path, name);
        public string Write(string name, string text) { File.WriteAllText(this[name], text); return this[name]; }
        public void Dispose() => Directory.Delete(Path, true);
    }

    static class WavFile
    {
        /// Writes a 32-bit float WAV file.
        public static void Save(this AudioFile file, string path)
        {
            int channels = file.Samples.Length, frames = file.Samples[0].Length, bytes = frames * channels * 4;
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + bytes);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)3);   // float
                w.Write((short)channels);
                w.Write(file.SampleRate);
                w.Write(file.SampleRate * channels * 4);
                w.Write((short)(channels * 4));
                w.Write((short)32);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(bytes);
                for (int i = 0; i < frames; i++)
                    for (int c = 0; c < channels; c++) w.Write(file.Samples[c][i]);
            }
        }
    }

    /// Programs, time and so on, as a test sets them.
    sealed class FakeSurroundings : Surroundings
    {
        public readonly HashSet<string> True = new HashSet<string>();
        readonly HashSet<string> watched = new HashSet<string>();   // as the real one, it knows nothing about the rest
        public override void Watch(IReadOnlyList<Rule> rules)
        {
            watched.Clear();
            watched.UnionWith(rules.Where(r => r.On).SelectMany(r => r.When).Select(c => c.Type));
        }
        public override void Look() { }
        public override int NextLook() => 0;
        public override bool Holds(Condition c, IList<Condition> with) => (watched.Contains(c.Type) && True.Contains(c.Value as string ?? c.Type)) != c.Not;
        public override void Dispose() { }
    }

    // Backups and new installations must never write to the tester's startup key or read their v2 profiles.
    sealed class TestUser : IUserEnvironment
    {
        public bool StartWithWindows { get; set; }
        public void Migrate(Settings settings, EqStore eqs) { }
    }

    sealed class FakeAudio : AudioDevices
    {
        public int Rate = 48000, SlowMs, Volume = 80;
        public readonly FakeListener Music = new FakeListener();
        public override Listener Listen() => Music;
        public override bool Plays(string model) => Music.Playing;
        public bool Muted;
        public override SoundFormat Format(string model) { System.Threading.Thread.Sleep(SlowMs); return new SoundFormat { Rate = Rate, Bits = Bits }; }
        public int Bits = 24;
        public override List<SoundFormat> Formats(string model) => new[] { 44100, 48000, 96000 }.SelectMany(r => new[] { 16, 24, 32 }.Select(b => new SoundFormat { Rate = r, Bits = b })).ToList();
        public bool Refuses;
        public override bool SetFormat(string model, SoundFormat f) { if (Refuses) return false; Rate = f.Rate; Bits = f.Bits; return true; }
        public override bool? MicMuted(string model) => Muted;
        public override void SetMicMuted(string model, bool muted) => Muted = muted;
        public override int? MicVolume(string model) => Volume;
        public override void SetMicVolume(string model, int percent) => Volume = percent;
    }

    /// Plays a tone, if a test says so.
    sealed class FakeListener : Listener
    {
        public volatile bool Playing;
        public volatile int Opened;
        protected override bool Plays(string name) => Playing;
        protected override void Listen(string name, Spectrum into)
        {
            Opened++;
            into.Start(48000);
            for (int n = 0; Playing && Wanted(name); System.Threading.Thread.Sleep(EveryMs))
            {
                for (int i = 0; i < 1600; i++, n++) into.Add((float)(0.4 * Math.Sin(n * 2 * Math.PI * 1000 / 48000) + 0.3 * Math.Sin(n * 2 * Math.PI * 80 / 48000)));
                Tell();
            }
        }
    }

    /// Presses the keys a test wants. Taken: keys another program has.
    sealed class FakeKeyboard : IKeyboard
    {
        public readonly HashSet<int> Taken = new HashSet<int>(), Down = new HashSet<int>();
        readonly Dictionary<int, int[]> registered = new Dictionary<int, int[]>();

        public event Action<int> Pressed;
        public int Count => registered.Count;

        public bool Register(int id, int modifiers, int key, bool repeats)
        {
            if (Taken.Contains(key) || registered.Values.Any(r => r[0] == modifiers && r[1] == key)) return false;
            registered.Add(id, new[] { modifiers, key });
            return true;
        }

        public void Unregister(int id) => Check.That(registered.Remove(id), "only what was registered is given back");
        int releaseChecks;

        public bool IsDown(int key)
        {
            if (Down.Contains(key)) return true;
            releaseChecks++;
            return false;
        }

        public void ReleaseAndWait(Loop loop)
        {
            int previous = releaseChecks;
            Down.Clear();
            // Observe the timer's actual poll, including on a busy CI runner.
            Check.That(loop.Until(() => releaseChecks > previous, 1000), "key release polled");
        }

        /// Presses it, or lets it repeat if it is down already.
        public void Press(int modifiers, int key, bool hold = false)
        {
            if (hold) Down.Add(key);
            foreach (var r in registered.Where(r => r.Value[0] == modifiers && r.Value[1] == key).ToList()) Pressed(r.Key);
        }

        public void Dispose() => Check.Same(0, registered.Count, "every key is given back");
    }

    /// A Local PEQ profile in one line, for comparing.
    static class PeqText
    {
        public static string Of(uint[] words) => PeqSlot.Decode(words) is PeqSlot slot ? Of(slot.Profile) : null;
        public static string Of(PeqProfile p) => p.Name + "|" + Of(p.Left) + "|" + Of(p.Right);
        static string Of(PeqProfile.Side s) => FormattableString.Invariant($"{s.Preamp}:") +
            string.Join(",", s.Filters.Select(f => FormattableString.Invariant($"{f.Type} {f.Fc} {f.Gain} {f.Q} {f.On}")));
    }
}
