using System;
using System.Collections.Generic;

namespace DacEqSwitcher
{
    /// Windows owns the playback format. The DAC reports the current signal rate independently.
    /// The microphone belongs to the DAC on recent firmware and to Windows on older firmware.
    sealed class AudioSession : IDisposable
    {
        readonly DacControl dac;
        readonly AudioDevices windows;
        readonly Settings settings;
        string formatsFor;
        double? deferredLevel;
        int? windowsVolume;
        bool? windowsMute;
        public int Rate { get; private set; }
        public int Bits { get; private set; }
        public List<SoundFormat> Formats { get; private set; } = new List<SoundFormat>();
        public string Model => dac.Model?.Name ?? settings.Model;
        public bool HasHardwareMic => dac.State.Has("micMute");
        public bool? MicMuted => !HasHardwareMic ? windowsMute : dac.State["micReady"] == 1 ? dac.State["micMute"] == 1 : (bool?)null;
        public int? MicVolume => !HasHardwareMic ? windowsVolume : dac.State["micReady"] == 1 ? (int)dac.State["micVol"] : (int?)null;
        public Listener Listener { get; }
        public event Action RateChanged;
        public event Action<string> Changed;

        public AudioSession(DacControl dac, AudioDevices windows, Settings settings)
        {
            this.dac = dac;
            this.windows = windows;
            this.settings = settings;
            Listener = windows.Listen();
        }

        public bool ReadFormat()
        {
            var format = windows.Format(Model);
            if (format.Rate <= 0) return false;
            bool changed = Bits != format.Bits;
            if (Formats.Count == 0 || formatsFor != Model)
            {
                formatsFor = Model;
                Formats = windows.Formats(Model);
                changed = true;
            }
            Bits = format.Bits;
            if (Rate == format.Rate) return changed;
            Rate = format.Rate;
            RateChanged?.Invoke();
            return true;
        }

        public bool SetFormat(int rate, int bits)
        {
            if (!windows.SetFormat(Model, new SoundFormat { Rate = rate, Bits = bits })) return false;
            ReadFormat();
            Changed?.Invoke("rate");
            return true;
        }

        public bool ReadMic()
        {
            if (HasHardwareMic) return false;
            var muted = windows.MicMuted(Model);
            var volume = windows.MicVolume(Model);
            bool changed = windowsMute != muted || windowsVolume != volume;
            windowsVolume = volume;
            windowsMute = muted;
            return changed;
        }

        public void Mute(bool muted)
        {
            if (HasHardwareMic) dac.Set("micMute", muted ? 1 : 0);
            if (!HasHardwareMic || !muted)
            {
                windows.SetMicMuted(Model, muted);
                windowsMute = muted;
            }
            Changed?.Invoke("micMute");
        }

        public void SetLevel(double percent)
        {
            deferredLevel = null;
            int level = (int)SettingInfo.Nearest(SettingKind.Percent, percent);
            if (HasHardwareMic) dac.Set("micVol", level);
            else
            {
                windows.SetMicVolume(Model, level);
                windowsVolume = level;
            }
            Changed?.Invoke("micVol");
        }

        // Writing a level on the newer mic also unmutes it. A snapshot must respect the current mute.
        public void RecallLevel(double? percent)
        {
            deferredLevel = null;
            ReadMic();
            if (percent == null || percent == MicVolume) return;
            if (HasHardwareMic && MicMuted == true) deferredLevel = percent;
            else SetLevel(percent.Value);
        }

        public void Follow()
        {
            if (!dac.Connected) deferredLevel = null;
            if (deferredLevel.HasValue && MicMuted == false) SetLevel(deferredLevel.Value);
        }

        public void Dispose() => Listener.Dispose();
    }
}
