using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DacEqSwitcher
{
    /// Hears what Windows plays on the DAC, after the EQ, and tells its spectrum. Only while someone looks at it. As with
    /// Equalizer APO itself, a player that takes the DAC for itself (exclusive mode, ASIO) isn't heard.
    class Listener : IDisposable
    {
        protected const int EveryMs = 16;
        const int LookMs = 300;        // while nothing plays
        const int SilentMs = 5000;     // then it lets go of the DAC: hearing it keeps the PC and the DAC from sleeping
        const int RetryMs = 1000;

        readonly SynchronizationContext main = SynchronizationContext.Current;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Spectrum spectrum = new Spectrum();
        volatile string model;
        volatile bool closing;
        string failed;                 // what went wrong last, which is only logged once
        bool heardAny;
        Thread thread;

        /// Raised on the main thread, about 60 times a second while there is sound.
        public event Action<int[]> Heard;

        /// The DAC to listen to, or null to stop.
        public string Model
        {
            set
            {
                if (model == value) return;
                model = value;
                wake.Set();
                if (value == null || thread != null) return;
                thread = new Thread(Run, 256 * 1024) { IsBackground = true, Name = "Spectrum" };
                thread.Start();
            }
        }

        protected bool Wanted(string name) => !closing && name != null && model == name;

        void Run()
        {
            while (!closing)
            {
                string name = model;
                if (name == null) { wake.WaitOne(); continue; }
                int wait = LookMs;
                try { if (Plays(name)) Listen(name, spectrum); }
                catch (Exception ex) when (ex is COMException || ex is InvalidCastException) { Failed(ex.Message); wait = RetryMs; }
                if (Wanted(name)) wake.WaitOne(wait);
            }
        }

        void Failed(string what)
        {
            if (what != failed) Log.Write("Spectrum: " + what);
            failed = what;
        }

        /// Whether Windows did it.
        bool Did(string what, int result)
        {
            if (result != 0) Failed(what + " 0x" + result.ToString("X8"));
            return result == 0;
        }

        protected void Tell()
        {
            failed = null;
            heardAny = true;
            var heights = spectrum.Read();
            main.Post(_ => { if (model != null) Heard?.Invoke(heights); }, null);
        }

        /// Whether there is sound, without opening anything.
        protected virtual bool Plays(string name)
        {
            float peak = Peak(name, out int result);
            if (peak < 0) { if (result == 0) Failed(AudioDevices.Problem); else Did("meter", result); }
            else if (peak == 0 && !heardAny) Failed("Windows plays nothing on it");
            return peak > 0;
        }

        /// How loud it is now, 0 to 1. Below 0 if Windows can't tell; result says why, or is 0 if the device isn't there.
        public static float Peak(string name, out int result)
        {
            result = 0;
            var meter = AudioDevices.Open<IAudioMeterInformation>(name);
            if (meter == null) return -1;
            try { return (result = meter.GetPeakValue(out float peak)) == 0 ? peak : -1; }
            finally { Marshal.ReleaseComObject(meter); }
        }

        /// Returns when it isn't wanted any more, after a while of silence, or when the device changed.
        protected virtual void Listen(string name, Spectrum into)
        {
            var client = AudioDevices.Open<IAudioClient>(name);
            if (client == null) { Failed(AudioDevices.Problem); return; }
            IAudioCaptureClient capture = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                if (!Did("format", client.GetMixFormat(out format))) return;
                int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
                if (bits != 32 || channels < 1) { Failed("sound of " + bits + " bits"); return; }   // what Windows mixes is always 32 bit floating point
                if (!Did("start", client.Initialize(Shared, Loopback, BufferTime, 0, format, IntPtr.Zero))) return;
                var id = typeof(IAudioCaptureClient).GUID;
                if (!Did("service", client.GetService(ref id, out var service))) return;
                capture = (IAudioCaptureClient)service;
                if (!Did("play", client.Start())) return;
                into.Start(rate);
                int heard = Environment.TickCount, received = 0;
                var samples = new float[0];
                while (Wanted(name) && Environment.TickCount - heard < SilentMs)
                {
                    bool any = false;
                    while (true)
                    {
                        if (capture.GetNextPacketSize(out int size) != 0) return;   // another sample rate, unplugged ...
                        if (size == 0) break;
                        if (capture.GetBuffer(out var data, out int frames, out int flags, out _, out _) != 0) return;
                        int count = frames * channels;
                        if (samples.Length < count) samples = new float[count];
                        if ((flags & Silent) != 0) Array.Clear(samples, 0, count); else Marshal.Copy(data, samples, 0, count);
                        capture.ReleaseBuffer(frames);
                        received += frames;
                        for (int i = 0; i < count; i += channels)
                        {
                            float sample = channels == 1 ? samples[i] : (samples[i] + samples[i + 1]) / 2;
                            if (sample > Audible || sample < -Audible) any = true;
                            into.Add(sample);
                        }
                    }
                    if (any) heard = Environment.TickCount;
                    if (Environment.TickCount - heard < LookMs) Tell();
                    wake.WaitOne(EveryMs);
                }
                client.Stop();
                if (Wanted(name) && !heardAny) Failed("the DAC plays, but Windows passed on " + received + " samples without sound");
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                if (capture != null) Marshal.ReleaseComObject(capture);
                Marshal.ReleaseComObject(client);
            }
        }

        public void Dispose()
        {
            closing = true;
            model = null;
            wake.Set();
            thread?.Join(1000);
        }

        // -------------------------------------------------------------- Windows --
        const int Shared = 0, Loopback = 0x20000, Silent = 2;
        const long BufferTime = 2000000;   // 0.2 s
        const float Audible = 1e-5f;       // -100 dB

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioClient
        {
            [PreserveSig] int Initialize(int share, int flags, long buffer, long period, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out int frames);
            [PreserveSig] int GetStreamLatency(out long time);
            [PreserveSig] int GetCurrentPadding(out int frames);
            [PreserveSig] int IsFormatSupported(int share, IntPtr format, IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long usual, out long least);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long time);
            [PreserveSig] int ReleaseBuffer(int frames);
            [PreserveSig] int GetNextPacketSize(out int frames);
        }
    }
}
