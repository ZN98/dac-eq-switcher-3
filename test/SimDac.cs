using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher.Tests
{
    /// Behaves like a DX1 II on USB: it reports everything once connected, confirms every change and reports what is
    /// done on the DAC itself. Asking for a setting that a real one would reset by that is a mistake.
    sealed class SimDac : IDacLink
    {
        const int Output = 0x810A, Cycle = 0x810D;
        static readonly int[] safeToRead = { Output, 0x7100, 0x1204, 0x1206, 0x1106, 0x8105 };

        readonly object gate = new object();
        readonly Queue<byte[]> reports = new Queue<byte[]>();
        readonly AutoResetEvent ready = new AutoResetEvent(false);
        readonly Dictionary<int, uint> values = new Dictionary<int, uint>
        {
            { 0x7300, 4 }, { 0x7500, 0 }, { 0x7900, 0 }, { 0x7A00, 1 }, { 0x7B00, 0 }, { 0x7C00, 0 }, { 0x7D00, 2 }, { 0x8102, 0 }, { 0x8105, 0x23071607 },
            { 0x8109, 0 }, { 0x810E, 0 }, { 0x810F, 0 }, { 0x8200, 1 << 16 }, { 0x8300, 4 << 16 }, { 0x7100, 1 }, { 0x1204, 0 }, { 0x1206, 0 }, { 0x1107, 48000 },
            { 0x810B, 0 }, { 0x810C, 0 },
        };
        readonly uint[] output = { 0, 0x3F02, 1, 590, 650, 600, 700, 0, 0, 0, 0, 0, 0 };   // by frame: state, headphones, line out, both, optical, mute
        readonly uint[] cycle = { 0, 0x3F01, 127, 7, 7, 255, 15, 7 };
        readonly Dictionary<uint, uint[]> scenes = new Dictionary<uint, uint[]>();
        static readonly int[] sceneRegisters = { 0x7300, 0x7500, 0x7B00, 0x7C00, 0x810B, 0x810C };
        bool connected;
        int filled = Environment.TickCount;

        /// Sends an empty report every millisecond when there is nothing to say, as a real one does. Windows keeps the last 512.
        public bool Chatty;

        /// How long it takes for each volume, one after the other. What it reports then comes late.
        public int SlowMs;
        int busyUntil = Environment.TickCount;

        /// Has firmware that mutes the microphone itself and reports how loud the sound is.
        public bool Modern;
        public uint MicMuted, MicVolume = 70, MetersOn;
        public uint Peq { get { lock (gate) return values[0x1204] == 6 ? values[0x1206] + 1 : 0; } }

        /// Its own EQs as it stores them: name, preamps, then type and gain, frequency and Q of 11 filters for left and for right, and four more.
        public readonly uint[][] Peqs = Enumerable.Range(1, 3).Select(n => FlatPeq("EQ" + n)).ToArray();
        public bool KeepsPeqs;     // doesn't take changes of them
        public int PeqWrites;
        uint peqNamed;

        static uint[] FlatPeq(string name)
        {
            var w = new uint[78];
            for (int i = 0; i < name.Length; i++) w[i / 4] |= (uint)name[i] << i % 4 * 8;
            w[3] |= 11u << 24;
            w[4] = w[6] = 1;
            w[5] = w[7] = 0x2000000;
            for (int i = 0; i < 22; i++) SetFilter(w, i / 11, i % 11, 1, 632, 0, 0.707, false);
            return w;
        }

        public static void SetFilter(uint[] w, int side, int i, int type, int hz, double gain, double q, bool on)
        {
            int at = 8 + 33 * side + 3 * i;
            w[at] = (on ? 1u : 0) | (uint)type << 8 | (uint)((int)Math.Round(gain * 10) & 0xFF) << 16;
            w[at + 1] = (uint)hz;
            w[at + 2] = (uint)Math.Round(q * 10000);
        }

        void ReportPeqs()
        {
            Report(0x1106, 3, 0, 2);
            Report(0x1106, 0, 1, 2);
            foreach (var w in Peqs) for (int i = 0; i < w.Length; i++) Report(0x1106, w[i], i, w.Length);
        }

        void SetPeq(int cmd, uint value)
        {
            PeqWrites++;
            if (KeepsPeqs) return;
            var w = Peqs[values[0x1206]];
            int number = cmd & 0xFF;
            if (cmd >> 8 == 0x9C) { if (number < 1 || number > 4) Mistakes.Add("preamp " + number); else w[number % 2 == 1 ? 4 + number : 2 + number] = value; return; }
            int at = 8 + 33 * (number > 5 ? 1 : 0) + 3 * ((cmd >> 8) - 0x91);
            if (number < 1 || number > 10) Mistakes.Add("filter setting " + number);
            switch ((number - 1) % 5)
            {
                case 0: if (value < 1 || value > 5) Mistakes.Add("filter type " + value); w[at] = w[at] & ~0xFF00u | value << 8; break;
                case 1: if (value < 20 || value > 20000) Mistakes.Add("filter frequency " + value); w[at + 1] = value; break;
                case 2: if (Math.Abs((int)value) > 120) Mistakes.Add("filter gain " + (int)value); w[at] = w[at] & ~0xFF0000u | (value & 0xFF) << 16; break;
                case 3: if (value < 1000 || value > 150000) Mistakes.Add("filter Q " + value); w[at + 2] = value; break;
                case 4: if (value > 1) Mistakes.Add("filter on " + value); w[at] = w[at] & ~0xFFu | value; break;
            }
        }

        /// Which resets were done, in order. While it is busy with one it reports that as its state.
        public string Resets = "";
        const int ResetMs = 2200;
        uint micChanges;

        public bool Unplugged;
        public DacProblem Problem;   // it is plugged in, but can't be used
        public int Looks;            // how often it was looked for
        public readonly List<string> Mistakes = new List<string>();
        public int Written;

        public SimDac()
        {
            for (uint n = 1; n <= 3; n++) StoreScene(n);
            scenes[2][0] = 2;
            scenes[3][0] = 4;
        }

        public static IDacLink Open(SimDac dac, out DacModel model)
        {
            if (dac != null) dac.Looks++;
            if (dac != null && dac.Problem != DacProblem.None) throw new DacUnavailableException(dac.Problem, "a test");
            model = dac == null || dac.Unplugged ? null : new Dx1();
            if (model == null) return null;
            dac.connected = false;
            return dac;
        }

        public uint this[int cmd] { get { lock (gate) return values[cmd]; } }
        public uint OutputFrame(int frame) { lock (gate) return output[frame]; }
        public uint CycleFrame(int frame) { lock (gate) return cycle[frame]; }
        public double Decibels(int frame) => OutputFrame(frame) / 10.0 - 99;

        /// The highest volume that line out or headphones played at.
        public uint Loudest;
        void Hear() { if ((output[2] & 3) != 0) Loudest = Math.Max(Loudest, output[(output[2] & 3) == 3 ? 5 : (output[2] & 3) == 2 ? 3 : 4]); }

        /// Someone changes something on the DAC itself.
        public void TurnedTo(int cmd, uint value) { lock (gate) { values[cmd] = value; Report(cmd, value); } }
        public void TurnedOutputTo(int frame, uint value) { lock (gate) { output[frame] = value; ReportOutput(); } }

        void Fill()
        {
            int now = Environment.TickCount;
            for (; Chatty && filled - now < 0; filled++) reports.Enqueue(new byte[ReportLength]);
            while (Chatty && reports.Count > 512) reports.Dequeue();
            filled = now;
        }

        void Report(int cmd, uint value, int index = 1, int count = 1)
        {
            Fill();
            var report = new byte[ReportLength];
            Frame.Write(cmd, value, index, count).CopyTo(report, 1);
            reports.Enqueue(report);
            ready.Set();
        }

        void ReportMic()
        {
            if (!Modern) return;
            Report(0x8112, 1 << 16 | 127, 1, 4);
            Report(0x8112, MicVolume | MicMuted << 8 | 1 << 9 | 1 << 10, 2, 4);
            Report(0x8112, ++micChanges, 3, 4);
            Report(0x8112, MicVolume, 4, 4);
        }

        /// Sends the levels, as a real one does all the time when it was asked to.
        public void Play(bool clipping)
        {
            lock (gate)
            {
                if (MetersOn == 0) return;
                var report = new byte[ReportLength];
                new byte[] { 0x56, 0x55, 2, 0, 0x80 | 5, (byte)(clipping ? 1 : 0), 0xFF, 0xFF, 0x40, 0, 0, 0, 0, 0x20 }.CopyTo(report, 1);
                ushort crc = Frame.Crc(report, 1, 14);
                report[15] = (byte)(crc >> 8);
                report[16] = (byte)crc;
                reports.Enqueue(report);
                ready.Set();
            }
        }

        public uint Format { set { lock (gate) output[1] = value; } }   // of the outputs and volumes; 2 is the one that is known
        public int Lost;           // a setting it doesn't tell the next time
        public int Greeted;        // how often it was asked for everything
        public bool Deaf;          // it is there, but never answers
        public bool OldFirmware;   // before 16.01, without this command
        void ReportOutput() { if (!OldFirmware) for (int i = 1; i <= 12; i++) Report(Output, output[i], i, 12); }

        void ReportAll()
        {
            Greeted++;
            foreach (var v in values.Where(v => v.Key != 0x1204 && v.Key != 0x1206 && v.Key != Lost)) Report(v.Key, v.Value);
            Lost = 0;
            for (int i = 1; i <= 7; i++) Report(Cycle, cycle[i], i, 7);
            ReportOutput();
        }

        void Reset(int cmd, string what, uint state)
        {
            if (values[0x7100] == 5 || values[0x7100] == 8) Mistakes.Add("reset while busy");
            Resets += what + " ";
            Report(cmd, 1);
            values[0x7100] = state;
            Report(0x7100, state);
            new Timer(t => { ((Timer)t).Dispose(); TurnedTo(0x7100, 1); }).Change(ResetMs, Timeout.Infinite);
        }

        void StoreScene(uint n) => scenes[n] = output.Skip(2).Take(5).Concat(sceneRegisters.Select(r => values[r])).ToArray();

        void RecallScene(uint n)
        {
            Report(0x7800, n);
            Array.Copy(scenes[n], 0, output, 2, 5);
            for (int i = 0; i < sceneRegisters.Length; i++) { values[sceneRegisters[i]] = scenes[n][5 + i]; Report(sceneRegisters[i], values[sceneRegisters[i]]); }
            ReportOutput();
        }

        // -------------------------------------------------------------- IDacLink --
        public int ReportLength => 17;
        public void Answered() { }

        public int Read(byte[] buffer, WaitHandle wake, int timeoutMs)
        {
            if (Unplugged) throw new IOException("The DAC was unplugged");
            lock (gate) { Fill(); if (reports.Count > 0) return Take(buffer); }
            if (WaitHandle.WaitAny(new[] { wake, ready }, timeoutMs) != 1) return 0;
            lock (gate) return Take(buffer);
        }

        int Take(byte[] buffer)
        {
            int n = 0;
            while (reports.Count > 0 && (n + 1) * ReportLength <= buffer.Length) reports.Dequeue().CopyTo(buffer, n++ * ReportLength);
            if (reports.Count > 0) ready.Set();
            return n * ReportLength;
        }

        public void Write(byte[] f)
        {
            if (Deaf) return;
            if (Unplugged) throw new IOException("The DAC was unplugged");
            int cmd = f[5] << 8 | f[6], index = f[4], count = f[3];
            uint value = (uint)(f[7] << 24 | f[8] << 16 | f[9] << 8 | f[10]);
            lock (gate)
            {
                if (cmd == 0x8110 || cmd == 0x8111 || cmd == 0x8112 || cmd == 0x111E || cmd == 0x111F)
                {
                    if (Frame.Crc(f, 2, 9) != (f[11] << 8 | f[12])) Mistakes.Add("no checksum for " + cmd.ToString("X4"));
                    if (f[2] == 0x20 && !Modern) Mistakes.Add("wrote " + cmd.ToString("X4"));
                    if (!Modern) return;
                    if (cmd == 0x111E) { Report(cmd, 0x0214037F); return; }
                    if (cmd == 0x111F) { MetersOn = value; Report(cmd, value); return; }
                    if (cmd == 0x8111) MicMuted = value;
                    if (cmd == 0x8110) { MicVolume = value; MicMuted = 0; }
                    ReportMic();
                    return;
                }
                if (f[2] == 0x10)
                {
                    if (!safeToRead.Contains(cmd)) Mistakes.Add("asked for " + cmd.ToString("X4"));
                    else if (cmd == Output) ReportOutput();
                    else if (cmd == 0x1106) ReportPeqs();
                    else Report(cmd, values[cmd]);
                    return;
                }
                Written++;
                if (cmd >= 0x9100 && cmd <= 0x9CFF) { SetPeq(cmd, value); return; }
                switch (cmd)
                {
                    case 0x1101: connected = true; return;
                    case 0x1120: if (connected) ReportAll(); else Mistakes.Add("agreed before connecting"); return;
                    case 0x110E:
                        if (value != 0xFFFFFFFF) Mistakes.Add("a PEQ that way");
                        values[0x1204] = 4;
                        return;
                    case 0x1206:
                        if (value > 2) Mistakes.Add("PEQ " + value);
                        values[0x1206] = value;
                        values[0x1204] = 6;
                        Report(cmd, value);
                        return;
                    case 0x110C: peqNamed = value; return;
                    case 0x110D:
                        if (count != 4 || index > 3) Mistakes.Add("name frame " + index + " of " + count);
                        if (!KeepsPeqs) Peqs[peqNamed][index] = index < 3 ? value : Peqs[peqNamed][3] & 0xFF000000 | value & 0xFFFFFF;
                        return;
                    case 0x7700: StoreScene(value); return;
                    case 0x7800: RecallScene(value); return;
                    case 0x8106: Reset(cmd, "eq", 8); return;
                    case 0x7F00:
                        values[0x7500] = values[0x810B] = values[0x810C] = 0;
                        output[5] = 670;
                        Reset(cmd, "settings", 5);
                        return;
                    case Output:
                        if (count != 12) Mistakes.Add("output frame with count " + count);
                        if (index >= 3 && index <= 6 && value > 990) Mistakes.Add("volume " + value);
                        if (index == 2 && (value & 7) == 0) Mistakes.Add("no output left");
                        if (index == 2)
                        {
                            bool analog = (value & 3) != 0, optical = (value & 4) != 0, isFixed = (value & 8) != 0, wasFixed = (output[2] & 8) != 0;
                            if (!isFixed && ((value & 32) != 0 ? !optical : !analog)) Mistakes.Add("the volume to control is of an output that is off: " + value);
                            if ((value & 16) != 0 && (isFixed || !analog || !optical)) Mistakes.Add("linked without both: " + value);
                            if (isFixed && !wasFixed) output[8] = 1 | (output[2] & 7) << 1 | (output[2] >> 4 & 1) << 4 | (output[2] >> 5 & 1) << 5;   // it remembers how it was before
                            if (!isFixed) output[8] = 0;
                        }
                        if (index == ((output[2] & 3) == 3 ? 5 : (output[2] & 3) == 2 ? 3 : 4) && (output[2] & 16) != 0) output[6] = (uint)Math.Max(0, Math.Min(990, output[6] + ((int)value - (int)output[index])));
                        if (SlowMs > 0 && index >= 3 && index <= 6)
                        {
                            int now = Environment.TickCount;
                            busyUntil = Math.Max(now, busyUntil) + SlowMs;
                            new Timer(t => { ((Timer)t).Dispose(); TurnedOutputTo(index, value); }).Change(busyUntil - now, Timeout.Infinite);
                            return;
                        }
                        output[index] = value;
                        Hear();
                        ReportOutput();
                        return;
                    case Cycle:
                        if (value == 0) Mistakes.Add("nothing left to cycle through");
                        cycle[index] = value;
                        Report(Cycle, value, index, 7);
                        return;
                    default:
                        if (!values.ContainsKey(cmd)) Mistakes.Add("wrote " + cmd.ToString("X4"));
                        values[cmd] = value;
                        Report(cmd, value);
                        return;
                }
            }
        }

        public void Dispose() { lock (gate) reports.Clear(); }
    }
}
