using System;

namespace DacEqSwitcher
{
    /// Turns sound into the heights that Home shows behind the graph: evenly spread over a logarithmic scale from 20 Hz to
    /// 20 kHz. They are true levels, from -80 dBFS at the bottom to 0 dBFS, a full sine, at the top.
    sealed class Spectrum
    {
        public const int Points = 240;
        const int Size = 8192;                 // samples looked at together: enough to tell bass notes apart, and still quick
        const int MostRate = 50000;            // nothing above 20 kHz is shown, so higher rates are brought down first
        const double Lowest = 20, Highest = 20000, Floor = -Levels.Range;   // dBFS

        readonly float[] ring = new float[Size];
        readonly double[] window = new double[Size], re = new double[Size], im = new double[Size], power = new double[Size / 2];
        readonly double[] cos = new double[Size / 2], sin = new double[Size / 2];
        int at, rate, every, waiting;
        double sum;

        public Spectrum()
        {
            for (int i = 0; i < Size; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size);
            for (int i = 0; i < Size / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / Size); sin[i] = -Math.Sin(2 * Math.PI * i / Size); }
        }

        /// Starts anew with sound at this rate.
        public void Start(int sampleRate)
        {
            every = Math.Max(1, (int)Math.Ceiling(sampleRate / (double)MostRate));
            rate = sampleRate / every;
            Array.Clear(ring, 0, Size);
            at = waiting = 0;
            sum = 0;
        }

        /// One sample, both sides together.
        public void Add(float sample)
        {
            sum += sample;
            if (++waiting < every) return;
            ring[at] = (float)(sum / every);
            at = (at + 1) % Size;
            waiting = 0;
            sum = 0;
        }

        /// The heights now, 0 to 100.
        public int[] Read()
        {
            for (int i = 0; i < Size; i++) { re[i] = ring[(at + i) % Size] * window[i]; im[i] = 0; }
            Transform();
            for (int i = 0; i < Size / 2; i++) power[i] = (re[i] * re[i] + im[i] * im[i]) * 16 / ((double)Size * Size);   // a full sine is 1
            var heights = new int[Points];
            double step = Math.Pow(Highest / Lowest, 1.0 / (Points - 1)), hz = Lowest, half = Math.Sqrt(step);
            for (int i = 0; i < Points; i++, hz *= step)
            {
                double db = 10 * Math.Log10(Loudest(hz / half, hz * half) + 1e-12);
                heights[i] = (int)Math.Round(100 * Math.Max(0, Math.Min(1, 1 - db / Floor)));
            }
            return heights;
        }

        /// Between two frequencies. Low ones are closer together than what is measured, so there it goes smoothly from one to the next.
        double Loudest(double from, double to)
        {
            double a = from * Size / rate, b = to * Size / rate;
            int first = (int)Math.Ceiling(a), last = Math.Min(Size / 2 - 1, (int)b);
            double most = first > last ? 0 : power[first];
            for (int i = first + 1; i <= last; i++) most = Math.Max(most, power[i]);
            double middle = (a + b) / 2;
            int low = (int)middle;
            if (last - first >= 2 || low + 1 >= Size / 2) return most;
            double part = middle - low, ease = part * part * (3 - 2 * part);
            return power[low] * (1 - ease) + power[low + 1] * ease;
        }

        /// Fast Fourier transform, in place.
        void Transform()
        {
            for (int i = 1, j = 0; i < Size; i++)
            {
                int bit = Size >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; }   // the sound has no imaginary part
            }
            for (int length = 2; length <= Size; length <<= 1)
                for (int start = 0, half = length / 2, stride = Size / length; start < Size; start += length)
                    for (int k = 0; k < half; k++)
                    {
                        int a = start + k, b = a + half;
                        double c = cos[k * stride], s = sin[k * stride], x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                        re[b] = re[a] - x; im[b] = im[a] - y;
                        re[a] += x; im[a] += y;
                    }
        }
    }
}
