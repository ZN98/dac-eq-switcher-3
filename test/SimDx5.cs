using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher.Tests
{
    /// Behaves like a DX5 II on USB as toppingctl describes it: it only says something when it is asked, and then everything at once.
    sealed class SimDx5 : IDacLink
    {
        const int GetAll = 0x710C, Power = 0x7101, Volume = 0x7102, Mute = 0x7103, Commit = 0x7134, FirstScene = 0x7111, Reset = 0x710B;

        // command, place in what it says, highest value
        static readonly int[][] settings =
        {
            new[] { 0x7104, 11, 3 }, new[] { 0x711A, 28, 1 }, new[] { 0x7128, 29, 1 }, new[] { 0x7109, 24, 1 }, new[] { 0x7106, 20, 2 }, new[] { 0x7105, 12, 6 }, new[] { 0x7117, 13, 1 },
            new[] { 0x710D, 18, 7 }, new[] { 0x710E, 19, 1 }, new[] { 0x711D, 33, 1 }, new[] { 0x712B, 42, 2 }, new[] { 0x711E, 32, 1 }, new[] { 0x7121, 34, 2 }, new[] { 0x710A, 25, 2 },
            new[] { 0x7113, 14, 2 }, new[] { 0x7114, 15, 8 }, new[] { 0x713A, 48, 60 }, new[] { 0x713B, 49, 1 }, new[] { 0x711F, 38, 1 }, new[] { 0x7120, 39, 3 }, new[] { 0x7119, 26, 3 },
            new[] { 0x7115, 16, 2 }, new[] { 0x713C, 50, 1 }, new[] { 0x7108, 22, 1 }, new[] { 0x7118, 23, 40 }, new[] { 0x713D, 51, 40 }, new[] { 0x7123, 40, 40 }, new[] { 0x7124, 41, 40 },
        };

        readonly object gate = new object();
        readonly Queue<byte[]> reports = new Queue<byte[]>();
        readonly AutoResetEvent ready = new AutoResetEvent(false);
        readonly uint[] values = new uint[52];
        readonly uint[][] scenes;
        public readonly List<string> Mistakes = new List<string>();
        public int Commits, Resets;

        public SimDx5()
        {
            values[0] = 1;    // on
            values[9] = 80;   // -40 dB
            values[27] = 2;   // 48 kHz
            values[48] = 30;
            scenes = new[] { (uint[])values.Clone(), (uint[])values.Clone() };
            scenes[1][12] = 1;
            scenes[1][9] = 100;
        }

        public static IDacLink Open(SimDx5 dac, out DacModel model) { model = new Dx5(); return dac; }

        public uint this[int at] { get { lock (gate) return values[at]; } }

        /// Someone changes something on the DAC itself.
        public void TurnedTo(int at, uint value) { lock (gate) values[at] = value; }

        public void Answered() { }
        public int ReportLength => 17;

        public int Read(byte[] buffer, WaitHandle wake, int timeoutMs)
        {
            lock (gate) if (reports.Count > 0) return Take(buffer);
            if (WaitHandle.WaitAny(new[] { wake, ready }, timeoutMs) != 1) return 0;
            lock (gate) return Take(buffer);
        }

        int Take(byte[] buffer)
        {
            int n = 0;
            while (reports.Count > 0 && (n + 1) * ReportLength <= buffer.Length) reports.Dequeue().CopyTo(buffer, n++ * ReportLength);
            return n * ReportLength;
        }

        public void Write(byte[] f)
        {
            int cmd = f[5] << 8 | f[6];
            uint value = (uint)(f[7] << 24 | f[8] << 16 | f[9] << 8 | f[10]);
            lock (gate)
            {
                if (f[2] == 0x10)
                {
                    if (cmd != GetAll) { Mistakes.Add("asked for " + cmd.ToString("X4")); return; }
                    for (int i = 0; i < values.Length; i++)
                    {
                        var report = new byte[ReportLength];
                        Frame.Write(GetAll, values[i], i, values.Length).CopyTo(report, 1);
                        reports.Enqueue(report);
                    }
                    ready.Set();
                    return;
                }
                var setting = settings.FirstOrDefault(s => s[0] == cmd);
                if (setting != null)
                {
                    if (value > setting[2]) Mistakes.Add(cmd.ToString("X4") + " to " + value);
                    values[setting[1]] = value;
                }
                else if (cmd == Power)
                {
                    if (Frame.Crc(f, 2, 9) != (f[11] << 8 | f[12])) Mistakes.Add("power without a checksum");
                    values[0] = value;
                }
                else if (cmd == Volume) { if (value > 198) Mistakes.Add("volume " + value); values[9] = value; }
                else if (cmd == Mute) values[10] = value;
                else if (cmd == Commit) Commits++;
                else if (cmd == FirstScene || cmd == FirstScene + 1) scenes[cmd - FirstScene].CopyTo(values, 0);
                else if (cmd == Reset) Resets++;
                else Mistakes.Add("wrote " + cmd.ToString("X4"));
            }
        }

        public void Dispose() { lock (gate) reports.Clear(); }
    }
}
