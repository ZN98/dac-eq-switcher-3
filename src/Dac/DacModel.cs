using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What is known about the DAC's settings, by name. Every value is a number; the names and
    /// meanings are listed in Dx1.cs and Dx5.cs.
    sealed class DacState
    {
        readonly Dictionary<string, double> values = new Dictionary<string, double>();

        public double this[string key]
        {
            get => values.TryGetValue(key, out double v) ? v : 0;
            set => values[key] = value;
        }

        public bool Has(string key) => values.ContainsKey(key);
        public IEnumerable<KeyValuePair<string, double>> All => values;

        /// True if this changed anything.
        public bool Set(string key, double value)
        {
            if (values.TryGetValue(key, out double old) && old == value) return false;
            values[key] = value;
            return true;
        }

        public void Clear() => values.Clear();
    }

    /// How loud the sound is right now: 0 is -80 dBFS or less, 1 is 0 dBFS, as loud as it can be.
    sealed class Levels
    {
        public const double Range = 80;   // dB, as on the graph of Home

        public double Left, Right;
        public bool LeftClips, RightClips;

        /// The loudest of both.
        public Levels With(Levels other) => other == null ? this
            : new Levels { Left = Math.Max(Left, other.Left), Right = Math.Max(Right, other.Right), LeftClips = LeftClips || other.LeftClips, RightClips = RightClips || other.RightClips };
    }

    /// How to talk to one model of DAC.
    abstract class DacModel
    {
        public abstract string Name { get; }

        /// Short name the interface uses to choose what to show.
        public abstract string Kind { get; }

        /// Sent once when the DAC connects, to learn all its settings.
        public abstract IEnumerable<byte[]> Hello();

        /// Sent every PollMs. Models that report changes by themselves only need this as a safety net.
        public abstract IEnumerable<byte[]> Poll();
        public abstract int PollMs(bool windowOpen);

        /// Sent every second while the window is open, and once when it closes: for what only the window shows.
        public virtual IEnumerable<byte[]> Watch() => new byte[0][];
        public virtual IEnumerable<byte[]> Unwatch() => new byte[0][];

        /// How loud the sound is, if a report (its first byte is the report number) tells that. Otherwise null.
        public virtual Levels ReadLevels(byte[] data, int start, int length) => null;

        /// Puts what the DAC said into the state. True if anything changed.
        public abstract bool Read(Frame frame, DacState state);

        /// For models without a page of their own: the settings to show.
        public virtual IEnumerable<Obj> Describe() => null;

        /// What a setting (outs, input, gain, filter or bright) can be set to: the values and their names.
        public abstract IEnumerable<KeyValuePair<double, string>> Choices(string key);

        protected static IEnumerable<KeyValuePair<double, string>> Numbered(params string[] names)
        {
            for (int i = 0; i < names.Length; i++) yield return new KeyValuePair<double, string>(i, names[i]);
        }

        /// What the DAC's own knob and remote step through for a setting (outs, scene, filter ...), or null if it has no such list.
        public virtual IEnumerable<double> StepsThrough(string key, DacState state) => null;

        /// The setting that "vol" is now, for a model with a volume for each output.
        public virtual string VolumeInUse(DacState state) => "vol";

        /// The messages that change a setting. The state already holds the new value.
        public abstract IEnumerable<byte[]> Write(string key, DacState state);

        /// The same for many settings at once. quieter: the volume goes down.
        public virtual IEnumerable<byte[]> WriteAll(IList<string> keys, DacState state, bool quieter)
        {
            bool volume = keys.Contains("vol");
            if (volume && quieter) foreach (var f in Write("vol", state)) yield return f;
            foreach (var key in keys.Where(k => k != "vol")) foreach (var f in Write(key, state)) yield return f;
            if (volume) foreach (var f in Write("vol", state)) yield return f;
        }

        /// The scenes the DAC has, and the messages to recall one and to store the DAC's settings as one (from 1).
        public abstract int Scenes { get; }
        public abstract IEnumerable<byte[]> RecallScene(int scene);
        public virtual IEnumerable<byte[]> SaveScene(int scene) => throw new NotSupportedException();

        /// Puts the settings back to how the DAC came. ownEq: the EQs stored in it too. ResetFirst: for a model that resets those
        /// by a message of its own; it is busy with that for a while, and only then takes the other one.
        public abstract byte[] FactoryReset(bool ownEq);
        public virtual byte[] ResetFirst => null;

        /// The settings that a snapshot saves, apart from the volumes and which Local PEQ is on.
        public abstract IEnumerable<string> SnapshotKeys { get; }

        /// The EQs in the DAC as it last told them, or null; peqsRead in its state counts how often it did.
        public PeqProfile[] Peqs { get; protected set; }
        public virtual IEnumerable<byte[]> ReadPeqs() => new byte[0][];
        public virtual byte[] SelectPeq(int at) => throw new NotSupportedException();
        public virtual byte[] SetPeq(int setting, uint value) => throw new NotSupportedException();
        public virtual IEnumerable<byte[]> RenamePeq(int at, uint[] name) => throw new NotSupportedException();

        /// The model for a USB product name, or null if it isn't supported.
        public static DacModel For(string product)
        {
            string name = (product ?? "").ToUpperInvariant().Replace("Ⅱ", "II").Replace(" ", "").Replace("-", "");
            if (name.Contains("DX1II")) return new Dx1();
            if (name.Contains("DX5II")) return new Dx5();
            return null;
        }
    }
}
