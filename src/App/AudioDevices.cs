using System;
using System.Runtime.InteropServices;

namespace DacEqSwitcher
{
    /// The DAC's playback and recording devices in Windows: the rate it plays at, and its microphone's volume.
    class AudioDevices
    {
        const int Playback = 0, Recording = 1, Active = 1, ClassContextAll = 23;

        /// The rate Windows sends to the DAC, which is also what Equalizer APO works at. 0 if it isn't there.
        public virtual int SampleRate(string model)
        {
            return With(model, Playback, 0, device =>
            {
                if (device.OpenPropertyStore(0, out var properties) != 0) return 0;
                IntPtr value = NewValue();
                try
                {
                    var key = deviceFormat;
                    if (properties.GetValue(ref key, value) != 0 || Marshal.ReadInt16(value) != TypeBlob) return 0;
                    IntPtr format = Marshal.ReadIntPtr(value, 8 + IntPtr.Size);
                    return Marshal.ReadInt32(value, 8) >= 8 ? Marshal.ReadInt32(format, 4) : 0;   // WAVEFORMATEX.nSamplesPerSec
                }
                finally { FreeValue(value); }
            });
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

        /// Something Windows offers for the DAC's playback device, or null. It has to be released.
        public static T Open<T>(string model) where T : class
        {
            return With<T>(model, Playback, null, device =>
            {
                var id = typeof(T).GUID;
                return device.Activate(ref id, ClassContextAll, IntPtr.Zero, out var o) == 0 ? (T)o : null;
            });
        }

        /// Runs something on the DAC's active device.
        static T With<T>(string model, int direction, T otherwise, Func<IMMDevice, T> use)
        {
            if (model == null) return otherwise;
            IMMDeviceEnumerator all = null;
            IMMDeviceCollection list = null;
            try
            {
                all = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (all.EnumAudioEndpoints(direction, Active, out list) != 0) return otherwise;
                list.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (list.Item(i, out var device) != 0) continue;
                    try { if (Name(device).IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0) return use(device); }
                    finally { Marshal.ReleaseComObject(device); }
                }
            }
            catch (Exception ex) when (ex is COMException || ex is InvalidCastException) { Log.Write("Audio device: " + ex.Message); }
            finally
            {
                if (list != null) Marshal.ReleaseComObject(list);
                if (all != null) Marshal.ReleaseComObject(all);
            }
            return otherwise;
        }

        static string Name(IMMDevice device)
        {
            if (device.OpenPropertyStore(0, out var properties) != 0) return "";
            IntPtr value = NewValue();
            try
            {
                var key = friendlyName;
                return properties.GetValue(ref key, value) == 0 && Marshal.ReadInt16(value) == TypeString ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(value, 8)) ?? "" : "";
            }
            finally { FreeValue(value); }
        }

        // -------------------------------------------------------------- Windows --
        const short TypeString = 31, TypeBlob = 65;
        const int ValueSize = 24;
        static readonly PropertyKey friendlyName = new PropertyKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Number = 14 };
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
