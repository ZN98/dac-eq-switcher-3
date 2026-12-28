using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DacEqSwitcher
{
    /// Reads impulse responses, to draw them and to check their sample rate: WAV (PCM 8-32 bit and float) and FLAC.
    /// Equalizer APO itself plays more formats; those are used without a check.
    sealed class AudioFile
    {
        public int SampleRate;
        public float[][] Samples;   // [channel][frame]

        static readonly string[] extensions = { ".wav", ".flac", ".ogg", ".oga", ".opus", ".aif", ".aiff", ".aifc", ".w64", ".rf64", ".caf", ".mp3", ".au", ".snd" };

        public static bool IsAudio(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return Array.IndexOf(extensions, ext) >= 0;
        }

        /// Throws NotSupportedException for formats this reader doesn't handle.
        public static AudioFile Read(string path)
        {
            var data = File.ReadAllBytes(path);
            if (data.Length >= 12 && Ascii(data, 0, 4) == "fLaC") return Flac.Decode(data);
            if (data.Length >= 12 && (Ascii(data, 0, 4) == "RIFF" || Ascii(data, 0, 4) == "RF64") && Ascii(data, 8, 4) == "WAVE") return ReadWav(data);
            throw new NotSupportedException("format not readable here");
        }

        static readonly Dictionary<string, int> rates = new Dictionary<string, int>();

        /// The sample rate of a file, or 0 if it can't be read. Remembered for each version of a file.
        public static int RateOf(string path)
        {
            string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            if (rates.TryGetValue(key, out int rate)) return rate;
            try { rate = Read(path).SampleRate; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
            return rates[key] = rate;
        }

        static string Ascii(byte[] d, int o, int n) { return Encoding.ASCII.GetString(d, o, n); }

        static AudioFile ReadWav(byte[] d)
        {
            bool rf64 = Ascii(d, 0, 4) == "RF64";
            long dataSize64 = -1;
            int fmtTag = 0, ch = 0, rate = 0, bits = 0, blockAlign = 0;
            long dataOff = -1, dataLen = 0;
            int pos = 12;
            while (pos + 8 <= d.Length)
            {
                string id = Ascii(d, pos, 4);
                long size = BitConverter.ToUInt32(d, pos + 4);
                int body = pos + 8;
                if (id == "ds64" && rf64)
                    dataSize64 = BitConverter.ToInt64(d, body + 8);
                else if (id == "fmt ")
                {
                    fmtTag = BitConverter.ToUInt16(d, body);
                    ch = BitConverter.ToUInt16(d, body + 2);
                    rate = (int)BitConverter.ToUInt32(d, body + 4);
                    blockAlign = BitConverter.ToUInt16(d, body + 12);
                    bits = BitConverter.ToUInt16(d, body + 14);
                    if (fmtTag == 0xFFFE && size >= 26) fmtTag = BitConverter.ToUInt16(d, body + 24);   // sub-format GUID
                }
                else if (id == "data")
                {
                    dataOff = body;
                    dataLen = size == 0xFFFFFFFF && dataSize64 >= 0 ? dataSize64 : size;
                    dataLen = Math.Min(dataLen, d.Length - body);
                    break;
                }
                if (size == 0xFFFFFFFF) break;
                pos = body + (int)size + (int)(size & 1);
            }
            if (dataOff < 0 || ch <= 0 || rate <= 0 || blockAlign <= 0) throw new NotSupportedException("incomplete WAV file");
            var sample = Decoder(fmtTag, bits);
            int frames = (int)(dataLen / blockAlign), bytes = bits / 8;
            var s = new float[ch][];
            for (int c = 0; c < ch; c++)
            {
                s[c] = new float[frames];
                for (int f = 0; f < frames; f++) s[c][f] = (float)sample(d, (int)dataOff + f * blockAlign + c * bytes);
            }
            return new AudioFile { SampleRate = rate, Samples = s };
        }

        /// How a sample is read from a place in the file.
        static Func<byte[], int, double> Decoder(int format, int bits)
        {
            const int Whole = 1, Floating = 3;
            if (format == Floating && bits == 32) return (d, o) => BitConverter.ToSingle(d, o);
            if (format == Floating && bits == 64) return BitConverter.ToDouble;
            if (format == Whole && bits == 8) return (d, o) => (d[o] - 128) / 128.0;
            if (format == Whole && bits == 16) return (d, o) => BitConverter.ToInt16(d, o) / 32768.0;
            if (format == Whole && bits == 24) return (d, o) => ((d[o] | d[o + 1] << 8 | d[o + 2] << 16) << 8 >> 8) / 8388608.0;
            if (format == Whole && bits == 32) return (d, o) => BitConverter.ToInt32(d, o) / 2147483648.0;
            throw new NotSupportedException("WAV encoding " + format + "/" + bits + " bit");
        }

        // ------------------------------------------------------------- FLAC --
        sealed class Flac
        {
            readonly byte[] d;
            int pos;      // byte
            int bit;      // bits used in d[pos]

            Flac(byte[] data, int start) { d = data; pos = start; }

            long Bits(int n)
            {
                long v = 0;
                for (int i = 0; i < n; i++)
                {
                    if (pos >= d.Length) throw new NotSupportedException("truncated FLAC file");
                    v = (v << 1) | (uint)((d[pos] >> (7 - bit)) & 1);
                    if (++bit == 8) { bit = 0; pos++; }
                }
                return v;
            }

            long Signed(int n)
            {
                if (n == 0) return 0;
                long v = Bits(n);
                return (v & (1L << (n - 1))) != 0 ? v - (1L << n) : v;
            }

            int Unary()
            {
                int n = 0;
                while (Bits(1) == 0) n++;
                return n;
            }

            void Align() { if (bit != 0) { bit = 0; pos++; } }

            int rate, channels, depth;   // of the file
            long total;

            public static AudioFile Decode(byte[] data)
            {
                var r = new Flac(data, 4);
                r.ReadInfo();
                var output = new float[r.channels][];
                int room = r.total > 0 ? (int)r.total : 1 << 16;
                for (int c = 0; c < output.Length; c++) output[c] = new float[room];
                int written = 0;
                double scale = 1.0 / (1L << (r.depth - 1));
                while (r.pos + 2 < data.Length)
                {
                    if (data[r.pos] != 0xFF || (data[r.pos + 1] & 0xFE) != 0xF8) { r.pos++; continue; }   // no frame starts here
                    var frame = r.ReadFrame(out int count);
                    if (written + count > output[0].Length)
                        for (int c = 0; c < output.Length; c++) Array.Resize(ref output[c], Math.Max(output[c].Length * 2, written + count));
                    for (int c = 0; c < Math.Min(output.Length, frame.Length); c++)
                        for (int i = 0; i < count; i++) output[c][written + i] = (float)(frame[c][i] * scale);
                    written += count;
                }
                for (int c = 0; c < output.Length; c++) Array.Resize(ref output[c], written);
                return new AudioFile { SampleRate = r.rate, Samples = output };
            }

            /// The blocks before the sound. Only the first kind is needed.
            void ReadInfo()
            {
                for (bool last = false; !last;)
                {
                    last = Bits(1) == 1;
                    int type = (int)Bits(7), length = (int)Bits(24), start = pos;
                    if (type == 0)
                    {
                        Bits(16); Bits(16); Bits(24); Bits(24);
                        rate = (int)Bits(20);
                        channels = (int)Bits(3) + 1;
                        depth = (int)Bits(5) + 1;
                        total = Bits(36);
                    }
                    pos = start + length; bit = 0;
                }
                if (rate == 0) throw new NotSupportedException("FLAC file without stream info");
            }

            const int LeftSide = 8, SideRight = 9, MidSide = 10;   // how two channels can be stored as one and the difference

            /// One frame: count samples of each channel.
            long[][] ReadFrame(out int count)
            {
                Bits(15); Bits(1);
                int size = (int)Bits(4), rateCode = (int)Bits(4), layout = (int)Bits(4), depthCode = (int)Bits(3);
                Bits(1);
                SkipNumber();
                count = BlockSize(size);
                if (rateCode == 12) Bits(8); else if (rateCode == 13 || rateCode == 14) Bits(16);
                Bits(8);   // CRC-8
                int bits = depthCode == 0 ? depth : new[] { 0, 8, 12, 0, 16, 20, 24, 32 }[depthCode];
                var sub = new long[layout < LeftSide ? layout + 1 : 2][];
                for (int c = 0; c < sub.Length; c++)
                {
                    bool difference = layout == SideRight ? c == 0 : (layout == LeftSide || layout == MidSide) && c == 1;
                    sub[c] = Subframe(count, difference ? bits + 1 : bits);
                }
                Align();
                Bits(16);   // CRC-16
                if (layout >= LeftSide) Separate(layout, sub[0], sub[1]);
                return sub;
            }

            /// The number of the frame or sample, coded like a UTF-8 character.
            void SkipNumber()
            {
                int first = (int)Bits(8);
                int extra = first < 0x80 ? 0 : first < 0xE0 ? 1 : first < 0xF0 ? 2 : first < 0xF8 ? 3 : first < 0xFC ? 4 : first < 0xFE ? 5 : 6;
                for (int i = 0; i < extra; i++) Bits(8);
            }

            int BlockSize(int code)
            {
                if (code == 1) return 192;
                if (code >= 2 && code <= 5) return 576 << (code - 2);
                if (code == 6) return (int)Bits(8) + 1;
                if (code == 7) return (int)Bits(16) + 1;
                if (code >= 8) return 256 << (code - 8);
                throw new NotSupportedException("bad FLAC block size");
            }

            /// Makes left and right of what was stored.
            static void Separate(int layout, long[] one, long[] two)
            {
                for (int i = 0; i < one.Length; i++)
                {
                    long a = one[i], b = two[i];
                    if (layout == LeftSide) two[i] = a - b;
                    else if (layout == SideRight) one[i] = a + b;
                    else
                    {
                        long mid = (a << 1) | (b & 1);
                        one[i] = (mid + b) >> 1;
                        two[i] = (mid - b) >> 1;
                    }
                }
            }

            long[] Subframe(int n, int bps)
            {
                Bits(1);
                int type = (int)Bits(6);
                int wasted = 0;
                if (Bits(1) == 1) wasted = Unary() + 1;
                bps -= wasted;
                var s = new long[n];
                if (type == 0)
                {
                    long v = Signed(bps);
                    for (int i = 0; i < n; i++) s[i] = v;
                }
                else if (type == 1)
                    for (int i = 0; i < n; i++) s[i] = Signed(bps);
                else if (type >= 8 && type <= 12)
                {
                    int order = type - 8;
                    for (int i = 0; i < order; i++) s[i] = Signed(bps);
                    Residual(s, order, n);
                    for (int i = order; i < n; i++)
                    {
                        long p = 0;
                        switch (order)
                        {
                            case 1: p = s[i - 1]; break;
                            case 2: p = 2 * s[i - 1] - s[i - 2]; break;
                            case 3: p = 3 * s[i - 1] - 3 * s[i - 2] + s[i - 3]; break;
                            case 4: p = 4 * s[i - 1] - 6 * s[i - 2] + 4 * s[i - 3] - s[i - 4]; break;
                        }
                        s[i] += p;
                    }
                }
                else if (type >= 32)
                {
                    int order = type - 31;
                    for (int i = 0; i < order; i++) s[i] = Signed(bps);
                    int prec = (int)Bits(4) + 1;
                    int shift = (int)Signed(5);
                    var coef = new long[order];
                    for (int i = 0; i < order; i++) coef[i] = Signed(prec);
                    Residual(s, order, n);
                    for (int i = order; i < n; i++)
                    {
                        long sum = 0;
                        for (int j = 0; j < order; j++) sum += coef[j] * s[i - 1 - j];
                        s[i] += sum >> shift;
                    }
                }
                else throw new NotSupportedException("FLAC subframe type " + type);
                if (wasted > 0) for (int i = 0; i < n; i++) s[i] <<= wasted;
                return s;
            }

            void Residual(long[] s, int order, int n)
            {
                int method = (int)Bits(2);
                int paramBits = method == 0 ? 4 : 5, escape = method == 0 ? 15 : 31;
                int partOrder = (int)Bits(4);
                int parts = 1 << partOrder;
                int idx = order;
                for (int p = 0; p < parts; p++)
                {
                    int count = partOrder == 0 ? n - order : p == 0 ? (n >> partOrder) - order : n >> partOrder;
                    int k = (int)Bits(paramBits);
                    if (k == escape)
                    {
                        int raw = (int)Bits(5);
                        for (int i = 0; i < count; i++) s[idx++] = Signed(raw);
                    }
                    else
                        for (int i = 0; i < count; i++)
                        {
                            long q = Unary();
                            long u = (q << k) | Bits(k);
                            s[idx++] = (u >> 1) ^ -(u & 1);
                        }
                }
            }
        }
    }
}
