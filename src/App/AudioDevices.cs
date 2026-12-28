using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace DacEqSwitcher
{
    /// How sound is sent: the rate in Hz, and the bits of each sample.
    struct SoundFormat { public int Rate, Bits; }

    /// The DAC's playback and recording devices in Windows: the rate it plays at, and its microphone's volume.
    class AudioDevices
    {
        const int Playback = 0, Recording = 1, Active = 1, ClassContextAll = 23;

        /// What Windows sends to the DAC. The rate is also what Equalizer APO works at. Nothing if it isn't there.
        public virtual SoundFormat Format(string model) => With(model, Playback, default(SoundFormat), device => WaveFormat.Of(device).Format);

        static readonly int[] rates = { 44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000 }, depths = { 16, 24, 32 };

        /// What can be chosen for it, as Windows finds it out: by asking the DAC about each one.
        public virtual List<SoundFormat> Formats(string model)
        {
            return WithClient(model, Playback, new List<SoundFormat>(), (device, client) =>
            {
                var now = WaveFormat.Of(device);
                var all = rates.SelectMany(r => depths.Select(b => new SoundFormat { Rate = r, Bits = b }));
                return now.Channels == 0 ? new List<SoundFormat>() : all.Where(f => now.Working(f, client) != null).ToList();
            });
        }

        /// Changes it as Windows' own sound settings do. The microphone goes along with the rate, as TOPPING says it should be the
        /// same, unless it doesn't have that one. False if it didn't work.
        public virtual bool SetFormat(string model, SoundFormat wanted)
        {
            if (!Set(model, Playback, wanted)) return false;
            var mic = With(model, Recording, default(SoundFormat), device => WaveFormat.Of(device).Format);
            if (mic.Rate > 0 && mic.Rate != wanted.Rate) Set(model, Recording, new SoundFormat { Rate = wanted.Rate, Bits = mic.Bits });
            return true;
        }

        static bool Set(string model, int direction, SoundFormat wanted)
        {
            return WithClient(model, direction, false, (device, client) =>
            {
                byte[] format = WaveFormat.Of(device).Working(wanted, client);
                IntPtr mix = IntPtr.Zero;
                var windows = (IPolicyConfig)new PolicyConfig();
                try
                {
                    if (format == null || device.GetId(out string id) != 0 || windows.GetMixFormat(id, out mix) != 0) return false;
                    Marshal.WriteInt32(mix, 4, wanted.Rate);
                    Marshal.WriteInt32(mix, 8, wanted.Rate * Marshal.ReadInt16(mix, 12));
                    int result = windows.SetDeviceFormat(id, format, mix);
                    if (result != 0) Log.Write("Sample rate: Windows said " + result.ToString("X8"));
                    return result == 0;
                }
                finally
                {
                    Marshal.FreeCoTaskMem(mix);
                    Marshal.ReleaseComObject(windows);
                }
            });
        }

        static T WithClient<T>(string model, int direction, T otherwise, Func<IMMDevice, Listener.IAudioClient, T> use)
        {
            return With(model, direction, otherwise, device =>
            {
                var id = typeof(Listener.IAudioClient).GUID;
                if (device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var o) != 0) return otherwise;
                try { return use(device, (Listener.IAudioClient)o); }
                finally { Marshal.ReleaseComObject(o); }
            });
        }

        /// The format a device is set to, as Windows keeps it (WAVEFORMATEX, or WAVEFORMATEXTENSIBLE, which has more).
        struct WaveFormat
        {
            const short Extensible = -2;
            const int Exclusive = 1, LeftAndRight = 3, Center = 4;
            static readonly byte[] pcm = new Guid("00000001-0000-0010-8000-00AA00389B71").ToByteArray();

            public SoundFormat Format;
            public short Channels;
            int speakers;

            public static WaveFormat Of(IMMDevice device)
            {
                var found = new WaveFormat();
                if (device.OpenPropertyStore(0, out var properties) != 0) return found;
                IntPtr value = NewValue();
                try
                {
                    var key = deviceFormat;
                    if (properties.GetValue(ref key, value) != 0 || Marshal.ReadInt16(value) != TypeBlob) return found;
                    int size = Marshal.ReadInt32(value, 8);
                    IntPtr p = Marshal.ReadIntPtr(value, 8 + IntPtr.Size);
                    if (size < 16) return found;
                    bool more = size >= 40 && Marshal.ReadInt16(p) == Extensible;
                    found.Channels = Marshal.ReadInt16(p, 2);
                    found.Format = new SoundFormat { Rate = Marshal.ReadInt32(p, 4), Bits = Marshal.ReadInt16(p, more ? 18 : 14) };
                    found.speakers = more ? Marshal.ReadInt32(p, 20) : found.Channels == 1 ? Center : LeftAndRight;
                    return found;
                }
                finally { FreeValue(value); }
            }

            /// Another format for the same speakers, the way the device takes it, or null. 24 bits can also be sent in the room of 32.
            public byte[] Working(SoundFormat wanted, Listener.IAudioClient client)
            {
                foreach (int room in wanted.Bits == 24 ? new[] { 24, 32 } : new[] { wanted.Bits })
                {
                    byte[] format = Bytes(wanted, room);
                    IntPtr p = Marshal.AllocHGlobal(format.Length);
                    try
                    {
                        Marshal.Copy(format, 0, p, format.Length);
                        if (client.IsFormatSupported(Exclusive, p, IntPtr.Zero) == 0) return format;
                    }
                    finally { Marshal.FreeHGlobal(p); }
                }
                return null;
            }

            byte[] Bytes(SoundFormat wanted, int room)
            {
                short frame = (short)(Channels * room / 8);
                using (var stream = new MemoryStream())
                using (var to = new BinaryWriter(stream))
                {
                    to.Write(Extensible); to.Write(Channels); to.Write(wanted.Rate); to.Write(wanted.Rate * frame); to.Write(frame); to.Write((short)room);
                    to.Write((short)22); to.Write((short)wanted.Bits); to.Write(speakers); to.Write(pcm);
                    to.Flush();
                    return stream.ToArray();
                }
            }
        }

        public virtual Listener Listen() => new Listener();

        /// Whether there is sound on it now.
        public virtual bool Plays(string model) => Listener.Peak(model, out _) > 0;

        /// Whether its microphone is muted, or null if the DAC has none in Windows.
        public virtual bool? MicMuted(string model) => WithMic<bool?>(model, null, v => v.GetMute(out bool muted) == 0 ? muted : (bool?)null);

        public virtual void SetMicMuted(string model, bool muted) => WithMic(model, 0, v => v.SetMute(muted, IntPtr.Zero));

        /// Its microphone's volume in percent, or null if the DAC has none in Windows.
        public virtual int? MicVolume(string model) => WithMic<int?>(model, null, v => v.GetMasterVolumeLevelScalar(out float level) == 0 ? (int)Math.Round(level * 100) : (int?)null);

        public virtual void SetMicVolume(string model, int percent) => WithMic(model, 0, v => v.SetMasterVolumeLevelScalar(percent / 100f, IntPtr.Zero));

        static T WithMic<T>(string model, T otherwise, Func<IAudioEndpointVolume, T> use)
        {
            return With(model, Recording, otherwise, device =>
            {
                var id = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var o) != 0) return otherwise;
                try { return use((IAudioEndpointVolume)o); }
                finally { Marshal.ReleaseComObject(o); }
            });
        }

        /// Why Open returned null on this thread: what Windows said, or which playback devices there are.
        public static string Problem => problem ?? "the DAC is not among the playback devices: " + (seen == null || seen.Count == 0 ? "none" : string.Join(", ", seen));
        [ThreadStatic] static string problem;
        [ThreadStatic] static List<string> seen;

        /// Something Windows offers for the DAC's playback device, or null. It has to be released.
        public static T Open<T>(string model) where T : class
        {
            return With<T>(model, Playback, null, device =>
            {
                var id = typeof(T).GUID;
                int result = device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var o);
                if (result != 0) problem = typeof(T).Name + " 0x" + result.ToString("X8") + " from " + Text(device, friendlyName);
                return result == 0 ? (T)o : null;
            });
        }

        /// Runs something on the DAC's active device.
        static T With<T>(string model, int direction, T otherwise, Func<IMMDevice, T> use)
        {
            T result = otherwise;
            if (model == null) return otherwise;
            problem = null;
            seen = new List<string>();
            Each(direction, device =>
            {
                string name = Text(device, friendlyName);
                seen.Add(name);
                if (!IsDac(name, Text(device, hardware), model)) return false;
                result = use(device);
                return true;
            });
            return result;
        }

        /// By its name, or by its USB numbers, whatever Windows calls it.
        public static bool IsDac(string name, string hardware, string model) =>
            Plain(name).Contains(Plain(model)) || (hardware ?? "").IndexOf(HidLink.UsbNumbers, StringComparison.OrdinalIgnoreCase) >= 0;

        static string Plain(string name) => (name ?? "").ToUpperInvariant().Replace("Ⅱ", "II").Replace(" ", "").Replace("-", "");

        /// Goes through the active devices until one was the right one.
        static void Each(int direction, Func<IMMDevice, bool> use)
        {
            Enumerate<object>(all =>
            {
                int result = all.EnumAudioEndpoints(direction, Active, out var list);
                if (result != 0) { problem = "devices 0x" + result.ToString("X8"); return null; }
                try
                {
                    list.GetCount(out int count);
                    for (int i = 0; i < count; i++)
                    {
                        if (list.Item(i, out var device) != 0) continue;
                        try { if (use(device)) break; }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(list); }
                return null;
            });
        }

        static T Enumerate<T>(Func<IMMDeviceEnumerator, T> use) where T : class
        {
            IMMDeviceEnumerator all = null;
            try { return use(all = (IMMDeviceEnumerator)new MMDeviceEnumerator()); }
            catch (Exception ex) when (ex is COMException || ex is InvalidCastException) { Log.Write("Audio device: " + ex.Message); return null; }
            finally { if (all != null) Marshal.ReleaseComObject(all); }
        }

        /// A property of a device that is a text, or nothing.
        static string Text(IMMDevice device, PropertyKey wanted)
        {
            if (device.OpenPropertyStore(0, out var properties) != 0) return "";
            IntPtr value = NewValue();
            try
            {
                var key = wanted;
                return properties.GetValue(ref key, value) == 0 && Marshal.ReadInt16(value) == TypeString ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(value, 8)) ?? "" : "";
            }
            finally { FreeValue(value); }
        }

        // -------------------------------------------------------------- Windows --
        const short TypeString = 31, TypeBlob = 65;
        const int ValueSize = 24;
        static readonly PropertyKey friendlyName = new PropertyKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Number = 14 };
        static readonly PropertyKey hardware = new PropertyKey { Id = new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), Number = 2 };   // such as {1}.USB\VID_...
        static readonly PropertyKey deviceFormat = new PropertyKey { Id = new Guid("f19f064d-082c-4e27-bc73-6882a1bb8e4c"), Number = 0 };

        static IntPtr NewValue()
        {
            IntPtr p = Marshal.AllocHGlobal(ValueSize);
            for (int i = 0; i < ValueSize; i += 8) Marshal.WriteInt64(p, i, 0);
            return p;
        }

        static void FreeValue(IntPtr p)
        {
            PropVariantClear(p);
            Marshal.FreeHGlobal(p);
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(IntPtr value);

        [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Id; public int Number; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int direction, int state, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfig { }

        /// What Windows' sound settings use. Microsoft doesn't describe it, but it has been the same since Windows 7.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string device, out IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, int standard, out IntPtr format);   // only here to keep the order
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.LPArray)] byte[] format, IntPtr mix);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, IntPtr value);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float decibels, IntPtr context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
            [PreserveSig] int GetMasterVolumeLevel(out float decibels);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(int channel, float decibels, IntPtr context);
            [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, IntPtr context);
            [PreserveSig] int GetChannelVolumeLevel(int channel, out float decibels);
            [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
    }
}
