using System;
using System.Linq;
using System.Collections.Generic;

namespace DacEqSwitcher
{
    /// TOPPING DX1 II. It reports every change by itself once connected.
    ///
    /// Settings (as the interface and the rules use them):
    ///   mask       outputs in use: 1 line out, 2 headphones, 4 optical, added together
    ///   vol        line out and headphones, dB;  optVol  optical, dB
    ///   bal, optBal   balance of the two, dB: to the left below 0, to the right above
    ///   fixed      1 = fixed 0 dB;  link  1 = both volumes move together;  target  what the knob turns: 0 vol, 1 optVol
    ///   input      0 USB, 1 optical;  optMode  optical input mode 0-1;  gain  0 low, 1 high;  filter  0-7
    ///   mute, power, remote   0 off, 1 on
    ///   peq        the Local PEQ, the DAC's own EQ: 0 off, 1-3 the one in use;  peqRoute  what it is for: 0 analog, 1 optical, 2 both
    ///   bright 0-2;  show  0 volume, 1 sample rate;  off  screen off after 5 s, 10 s, 30 s, 60 s, never
    ///   standby    after 1, 5, 10 minutes, never
    ///   arrow      remote arrows: 0 input, 1 track;  rmute  0 mute, 1 play/pause on USB and mute on optical
    ///   k1, k2     what a single and double press do (see KnobActions)
    ///   cycOutput, cycFixed, cycRoute, cycFilter, cycEq, cycScene   what the knob and remote step through, one bit each
    ///   micMute    0, 1;  micVol  its volume, percent;  micReady  1 = the microphone can be used. Only from firmware 16.19 on; before, both were up to Windows
    ///   meters     1 = it can report how loud the sound is (also from 16.19 on)
    ///   scene      the scene just recalled on the DAC;  rate  Hz;  firmware  one byte per part
    sealed class Dx1 : DacModel
    {
        const int Connect = 0x1101, Agree = 0x1120, SampleRate = 0x1107, EqSelect = 0x110E, EqOn = 0x1204, EqInUse = 0x1206,
                  Power = 0x7100, Filter = 0x7300, Gain = 0x7500, SceneSave = 0x7700, SceneCall = 0x7800, Standby = 0x7900, Bright = 0x7A00,
                  Input = 0x7B00, OptMode = 0x7C00, ScreenOff = 0x7D00, RemoteLock = 0x8102, Firmware = 0x8105, Show = 0x8109,
                  Output = 0x810A, Balance = 0x810B, OpticalBalance = 0x810C, Cycle = 0x810D, RemoteArrow = 0x810E, RemoteMute = 0x810F, KnobSingle = 0x8200, KnobDouble = 0x8300,
                  MicVolume = 0x8110, MicMute = 0x8111, MicState = 0x8112, MeterAbility = 0x111E, Meters = 0x111F,
                  Reset = 0x7F00, ResetOwnEq = 0x8106;

        // Frames of the Output block
        const int OutputFrames = 12, FrameFormat = 1, FrameState = 2, FrameHeadphones = 3, FrameLine = 4, FrameBoth = 5, FrameOptical = 6, FrameMute = 7, FrameBefore = 8;   // before: how it was before fixed 0 dB
        const int CycleFrames = 7;
        const int OutputFormat = 2, CycleFormat = 1;   // the first frame of each says how the others are to be read
        bool cycleKnown = true;

        /// It tells its outputs and volumes in a way that isn't known yet.
        public bool OtherFormat { get; private set; }

        // What Power says; any other number means it is busy, for example with a reset
        const int On = 1, Asleep = 2, ScreenIsOff = 11;

        // The DAC counts the balance in half dB: 1-19 to the left, 20-38 to the right
        const int MostBalance = 19;

        // Microphone: the first frame of its state tells the version and what it can do, the second how it is
        const int MicCan = 1, MicIs = 2, MicVersion = 1, MicAbilities = 31, MicMutedBit = 8, MicReadyBit = 9;
        const uint MeterMask = 0xFFFFFF3F, MeterVersion = 0x0214033F;
        bool micKnown;
        volatile bool ownMic, meters;   // read by the thread that sends
        static readonly string[] cycles = { null, null, "cycOutput", "cycFixed", "cycRoute", "cycFilter", "cycEq", "cycScene" };   // by frame

        // The DAC's own number for each choice, in the order the interface lists them
        static readonly int[] standbyCodes = { 5, 0, 1, 4 };
        public static readonly int[] KnobActions = { 1, 2, 3, 4, 6, 7, 14, 16, 17, 8, 9, 11, 13, 12, 10, 5, 15 };

        static readonly Dictionary<int, string> plain = new Dictionary<int, string>
        {
            { Filter, "filter" }, { Gain, "gain" }, { Bright, "bright" }, { Input, "input" }, { OptMode, "optMode" }, { ScreenOff, "off" },
            { Show, "show" }, { RemoteArrow, "arrow" }, { SceneCall, "scene" }, { SampleRate, "rate" }, { Firmware, "firmware" },
        };

        public override string Name => "DX1 II";
        public override string Kind => "dx1";
        public override int Scenes => 3;

        public const int LineOut = 1, Headphones = 2, Optical = 4;
        public override IEnumerable<string> SnapshotKeys => new[]
        {
            "input", "optMode", "gain", "filter", "bal", "optBal", "mask", "fixed", "link", "target", "peqRoute", "bright",
            "show", "off", "standby", "remote", "arrow", "rmute", "k1", "k2", "cycOutput", "cycFixed", "cycRoute", "cycFilter", "cycEq", "cycScene"
        };

        /// Which firmware it has. TOPPING Home asks for this too, whatever the firmware.
        public static byte[] AskFirmware => Frame.Read(Firmware);

        public override string VolumeInUse(DacState state) => VolumeSlot(state);
        public static byte[] SelectPeq(int at) => Frame.Write(EqInUse, at);

        public static IEnumerable<byte[]> RenamePeq(int at, uint[] words)
        {
            yield return Frame.Write(0x110C, at);
            yield return null;
            for (int i = 0; i < words.Length; i++) yield return Frame.Write(0x110D, words[i], i, words.Length);
            yield return null;
        }

        static KeyValuePair<object, string> Option(int value, string name) => SettingInfo.Option((double)value, name);

        // 14 to 16: the two for the DAC's own PEQ have the highest values
        static readonly KeyValuePair<object, string>[] knobActions = new[]
        {
            "Input", "Screen brightness", "PCM filter", "Output", "Headphone gain", "Recall local scene", "Screen shows", "Link LO/HP and OPT volumes", "Volume to control",
            "Screen off", "DAC mute", "Play / pause", "Previous track", "Next track",
        }.Select((name, i) => Option(i, name)).Concat(new[] { Option(15, "Local PEQ profile"), Option(16, "Local PEQ output routing"), Option(14, "Nothing") }).ToArray();

        static readonly SettingInfo[] settings =
        {
            // a sum of bits, so that several can be on
            SettingInfo.List("outs", "Output", new[]
            {
                Option(LineOut, "Line out"), Option(Headphones, "Headphones"), Option(Optical, "Optical"), Option(LineOut + Headphones, "Line out + headphones"),
                Option(LineOut + Optical, "Line out + optical"), Option(Headphones + Optical, "Headphones + optical"), Option(LineOut + Headphones + Optical, "Line out + headphones + optical"),
            }),
            SettingInfo.List("input", "Input", "USB", "Optical"),
            SettingInfo.List("optMode", "Optical input mode", "Mode 1", "Mode 2"),
            SettingInfo.List("gain", "Headphone gain", "Low", "High"),
            SettingInfo.List("filter", "PCM filter", "F-1 Minimum phase", "F-2 Linear phase fast (apodizing)", "F-3 Linear phase fast", "F-4 Linear phase fast (low ripple)",
                "F-5 Linear phase slow", "F-6 Minimum phase fast", "F-7 Minimum phase slow", "F-8 Minimum phase slow (low dispersion)"),
            SettingInfo.List("peq", "Local PEQ profile", "Off", "EQ1", "EQ2", "EQ3"),
            SettingInfo.List("peqRoute", "Local PEQ output routing", "Line out / headphones", "Optical", "Line out / headphones + optical"),
            SettingInfo.Of("vol", "Line out / headphones volume", SettingKind.Db),
            SettingInfo.Of("optVol", "Optical volume", SettingKind.Db),
            SettingInfo.Switch("mute", "DAC mute"),
            SettingInfo.Switch("fixed", "Line out / optical fixed 0dB"),
            SettingInfo.Switch("link", "Link LO/HP and OPT volumes"),
            SettingInfo.List("target", "Volume to control", "Line out / headphones", "Optical"),
            SettingInfo.Of("bal", "Line out / headphones balance", SettingKind.Balance),
            SettingInfo.Of("optBal", "Optical balance", SettingKind.Balance),
            SettingInfo.List("bright", "Screen brightness", "1", "2", "3"),
            SettingInfo.List("show", "Screen shows", "Volume", "Sample rate"),
            SettingInfo.List("off", "Screen off after", "5s", "10s", "30s", "60s", "Never"),
            SettingInfo.List("standby", "Auto standby", "1min", "5min", "10min", "Never"),
            SettingInfo.Switch("power", "DAC power", "Standby"),
            SettingInfo.Switch("remote", "Remote control"),
            SettingInfo.List("arrow", "Remote ◀ ▶ keys", "Input", "Track"),
            SettingInfo.List("rmute", "Remote mute key", "DAC mute", "Play / pause on USB, DAC mute on optical"),
            SettingInfo.List("k1", "Knob single press", knobActions),
            SettingInfo.List("k2", "Knob double press", knobActions),
        };
        public override IReadOnlyList<SettingInfo> Settings => settings;

        public override IEnumerable<byte[]> Hello()
        {
            yield return Frame.Write(Connect, 1);
            yield return null;   // the DAC needs a moment before the next one
            yield return Frame.Write(Agree, 1);   // answered with every setting
            yield return null;
            foreach (var f in Poll()) yield return f;
            yield return Frame.ReadChecked(MicState);       // older firmware doesn't answer these two
            yield return Frame.ReadChecked(MeterAbility);
            yield return Frame.Read(PeqBank.ReadCommand);
        }

        /// Only commands that are safe to read: asking for some of the others sets them to 0.
        public override IEnumerable<byte[]> Poll()
        {
            yield return Frame.Read(Output);
            yield return Frame.Read(Power);
            yield return Frame.Read(EqOn);
            yield return Frame.Read(EqInUse);
            if (ownMic) yield return Frame.ReadChecked(MicState);
        }

        /// The levels have to be asked for again and again, or the DAC stops sending them.
        public override IEnumerable<byte[]> Watch()
        {
            if (ownMic) yield return Frame.ReadChecked(MicState);
            if (meters) yield return Frame.WriteChecked(Meters, 1);
        }

        public override IEnumerable<byte[]> Unwatch()
        {
            if (meters) yield return Frame.WriteChecked(Meters, 0);
        }

        /// Levels come in reports of their own: 56 55, version, number, state of each channel (2 bits: 1 = playing), which of them
        /// clip (1 bit each), three levels, more, and a checksum. The channels are left, right and the microphone.
        public override Levels ReadLevels(byte[] data, int start, int length)
        {
            int o = start + 1;
            if (length < 17 || data[o] != 0x56 || data[o + 1] != 0x55 || data[o + 2] != 2) return null;
            if (Frame.Crc(data, o, 14) != (data[o + 14] << 8 | data[o + 15])) return null;
            bool left = (data[o + 4] & 3) == 1, right = (data[o + 4] >> 2 & 3) == 1;
            return new Levels
            {
                Left = left ? Level(data, o + 6) : 0, Right = right ? Level(data, o + 8) : 0,
                LeftClips = left && (data[o + 5] & 1) != 0, RightClips = right && (data[o + 5] & 2) != 0,
            };
        }

        static double Level(byte[] data, int at)
        {
            int peak = data[at] << 8 | data[at + 1];
            return peak == 0 ? 0 : Math.Max(0, 1 + 20 * Math.Log10(peak / 65535.0) / Levels.Range);
        }

        public override int PollMs(bool windowOpen) => 30000;

        public override bool Read(Frame f, DacState s)
        {
            int v = unchecked((int)f.Value);
            switch (f.Cmd)
            {
                case Output: return ReadOutput(f, s);
                case Cycle: if (f.Index == FrameFormat) cycleKnown = (f.Value & 255) <= CycleFormat; return cycleKnown && f.Index > 0 && f.Index < cycles.Length && cycles[f.Index] != null && s.Set(cycles[f.Index], v);
                case Power: return s.Set("busy", v == On || v == Asleep || v == ScreenIsOff ? 0 : 1) | s.Set("power", v == Asleep ? 0 : 1);
                case Balance: return ReadBalance(s, "bal", v);
                case OpticalBalance: return ReadBalance(s, "optBal", v);
                case RemoteMute: return s.Set("rmute", v == 0 ? 0 : 1);   // 1 is play/pause on both inputs, which TOPPING's own app turns into 2
                case RemoteLock: return s.Set("remote", v == 0 ? 1 : 0);
                case EqOn: s["peqOn"] = ((v & 4) != 0 ? (v & 2) != 0 : (v & 1) != 0) ? 1 : 0; return ReadPeq(s);
                case EqInUse: if (v >= 0 && v < PeqProfile.Count) s["peqAt"] = v; return ReadPeq(s);
                case MicState: return ReadMic(f, s);
                case MeterAbility:
                    meters = (f.Value & MeterMask) == MeterVersion;
                    return meters && s.Set("meters", 1);
                case Standby: return SetChoice(s, "standby", standbyCodes, v);
                case KnobSingle: return SetChoice(s, "k1", KnobActions, v >> 16);
                case KnobDouble: return SetChoice(s, "k2", KnobActions, v >> 16);
                default: return plain.TryGetValue(f.Cmd, out string key) && s.Set(key, v);
            }
        }

        /// Whether it is on and which one it is come one after the other.
        static bool ReadPeq(DacState s) =>
            s.Has("peqOn") && (s["peqOn"] == 0 ? s.Set("peq", 0) : s.Has("peqAt") && s.Set("peq", s["peqAt"] + 1));

        static bool SetChoice(DacState s, string key, int[] codes, int code)
        {
            int i = Array.IndexOf(codes, code);
            return i >= 0 && s.Set(key, i);
        }

        bool ReadMic(Frame f, DacState s)
        {
            if (f.Index == MicCan) micKnown = f.Value >> 16 == MicVersion && (f.Value & MicAbilities) == MicAbilities;
            if (f.Index != MicIs || !micKnown) return false;
            ownMic = true;
            return s.Set("micVol", Math.Min(100, f.Value & 0xFF)) | s.Set("micMute", f.Value >> MicMutedBit & 1) | s.Set("micReady", f.Value >> MicReadyBit & 1);
        }

        static bool ReadBalance(DacState s, string key, int v) => v >= 0 && v <= 2 * MostBalance && s.Set(key, (v <= MostBalance ? -v : v - MostBalance) / 2.0);

        static byte[] SetBalance(int cmd, double db)
        {
            int v = Math.Max(-MostBalance, Math.Min(MostBalance, (int)Math.Round(db * 2)));
            return Frame.Write(cmd, v <= 0 ? -v : v + MostBalance);
        }

        bool ReadOutput(Frame f, DacState s)
        {
            if (f.Index == FrameFormat) OtherFormat = (f.Value & 255) > OutputFormat;
            if (OtherFormat) return false;
            switch (f.Index)
            {
                case FrameState:
                    s["word"] = f.Value;   // kept for the bits this app doesn't change
                    bool changed = s.Set("mask", f.Value & 7);
                    changed |= s.Set("fixed", f.Value >> 3 & 1);
                    changed |= s.Set("link", f.Value >> 4 & 1);
                    changed |= s.Set("target", f.Value >> 5 & 1);
                    changed |= s.Set("peqRoute", Math.Min(2, f.Value >> 6 & 3));
                    return ShowVolume(s) | changed;
                case FrameHeadphones: return ReadVolume(s, "volHp", f.Value) && ShowVolume(s);
                case FrameLine: return ReadVolume(s, "volLo", f.Value) && ShowVolume(s);
                case FrameBoth: return ReadVolume(s, "volBoth", f.Value) && ShowVolume(s);
                case FrameOptical: return ReadVolume(s, "optVol", f.Value);
                case FrameMute: return s.Set("mute", (f.Value & 3) != 0 ? 1 : 0);
                case FrameBefore:
                    bool known = (f.Value & 1) != 0;
                    return s.Set("maskBefore", known ? f.Value >> 1 & 7 : 0) | s.Set("linkBefore", known ? f.Value >> 4 & 1 : 0);
                default: return false;
            }
        }

        /// The DAC remembers a volume for headphones, one for line out and one for both together; vol is the one in use.
        static string VolumeSlot(DacState s)
        {
            int analog = (int)s["mask"] & 3;
            return analog == 2 ? "volHp" : analog == 1 ? "volLo" : "volBoth";
        }

        static bool ShowVolume(DacState s) => s.Has(VolumeSlot(s)) && s.Set("vol", s[VolumeSlot(s)]);

        static bool ReadVolume(DacState s, string key, uint raw) => raw <= 990 && s.Set(key, raw / 10.0 - 99);

        static byte[] Volume(int frame, double db) => Frame.Write(Output, (int)Math.Round((db + 99) * 10), frame, OutputFrames);

        public override IEnumerable<byte[]> Write(string key, DacState s)
        {
            int v = (int)s[key];
            switch (key)
            {
                case "vol":
                    string slot = VolumeSlot(s);
                    s[slot] = s["vol"];
                    yield return Volume(VolumeFrame(slot), s["vol"]);
                    break;
                case "volHp":
                case "volLo":
                case "volBoth":
                    ShowVolume(s);
                    yield return Volume(VolumeFrame(key), s[key]);
                    break;
                case "optVol": yield return Volume(FrameOptical, s["optVol"]); break;
                case "mute": yield return Frame.Write(Output, v != 0 ? 3 : 0, FrameMute, OutputFrames); break;
                case "mask":
                case "fixed":
                case "link":
                case "target":
                case "peqRoute":
                    s["word"] = (uint)s["word"] & ~255u | (uint)((int)s["mask"] & 7 | (int)s["fixed"] << 3 | (int)s["link"] << 4 | (int)s["target"] << 5 | (int)s["peqRoute"] << 6);
                    ShowVolume(s);
                    yield return Frame.Write(Output, (uint)s["word"], FrameState, OutputFrames);
                    break;
                case "bal": yield return SetBalance(Balance, s["bal"]); break;
                case "optBal": yield return SetBalance(OpticalBalance, s["optBal"]); break;
                case "power": yield return Frame.Write(Power, v != 0 ? On : Asleep); break;
                case "remote": yield return Frame.Write(RemoteLock, v != 0 ? 0 : 1); break;
                case "micVol":
                case "micMute":
                    yield return Frame.WriteChecked(key == "micVol" ? MicVolume : MicMute, v);
                    yield return null;
                    yield return Frame.ReadChecked(MicState);
                    break;
                case "peq":
                    yield return v == 0 ? Frame.Write(EqSelect, 0xFFFFFFFF) : Frame.Write(EqInUse, v - 1);
                    yield return null;
                    yield return Frame.Read(EqOn);
                    if (v != 0) yield return Frame.Read(EqInUse);
                    break;
                case "rmute": yield return Frame.Write(RemoteMute, 2 * v); break;
                case "standby": yield return Frame.Write(Standby, standbyCodes[v]); break;
                case "k1": yield return Frame.Write(KnobSingle, KnobActions[v] << 16); break;
                case "k2": yield return Frame.Write(KnobDouble, KnobActions[v] << 16); break;
                case "cycOutput":
                case "cycFixed":
                case "cycRoute":
                case "cycFilter":
                case "cycEq":
                case "cycScene": yield return Frame.Write(Cycle, v, Array.IndexOf(cycles, key), CycleFrames); break;
                default:
                    foreach (var kv in plain) if (kv.Value == key) yield return Frame.Write(kv.Key, v);
                    break;
            }
        }

        // What each bit of the lists for the knob and remote stands for
        static int VolumeFrame(string slot) => slot == "volHp" ? FrameHeadphones : slot == "volLo" ? FrameLine : FrameBoth;

        // A single ordered batch prevents a linked optical volume from moving twice on recall.
        public override IEnumerable<byte[]> WriteAll(IList<string> keys, DacState state, bool quieter)
        {
            var group = new[] { "mask", "fixed", "link", "target", "peqRoute", "vol", "optVol" };
            foreach (var key in keys.Except(group))
                foreach (var frame in Write(key, state)) yield return frame;
            if (!keys.Intersect(group).Any()) yield break;

            const uint linked = 16;
            uint old = (uint)state["word"];
            string slot = VolumeSlot(state);
            state[slot] = state["vol"];
            var analog = Volume(VolumeFrame(slot), state["vol"]);
            var optical = Volume(FrameOptical, state["optVol"]);
            var output = Write("mask", state).Single();
            uint next = (uint)state["word"];
            if ((old & linked) != 0) yield return Frame.Write(Output, old & ~linked, FrameState, OutputFrames);
            yield return analog;
            yield return optical;
            yield return Frame.Write(Output, next & ~linked, FrameState, OutputFrames);
            yield return analog;
            yield return optical;
            if ((next & linked) != 0) yield return output;
        }

        static readonly double[] cycledOutputs = { 1, 2, 4, 3, 5, 6, 7 }, cycledFixed = { 1, 4, 5 }, cycledFilters = { 0, 1, 2, 3, 4, 5, 6, 7 }, cycledPeqs = { 0, 1, 2, 3 }, cycledScenes = { 1, 2, 3 };

        public override IEnumerable<double> StepsThrough(string key, DacState s)
        {
            switch (key)
            {
                case "outs": return s["fixed"] == 1 ? Ticked(s, "cycFixed", cycledFixed) : Ticked(s, "cycOutput", cycledOutputs);
                case "filter": return Ticked(s, "cycFilter", cycledFilters);
                case "peq": return Ticked(s, "cycEq", cycledPeqs);
                case "scene": return Ticked(s, "cycScene", cycledScenes);
                default: return null;
            }
        }

        static IEnumerable<double> Ticked(DacState s, string list, double[] values)
        {
            for (int i = 0; i < values.Length; i++) if (((int)s[list] >> i & 1) != 0) yield return values[i];
        }

        public override IEnumerable<byte[]> RecallScene(int scene)
        {
            yield return Frame.Write(SceneCall, scene);
            yield return null;
            yield return Frame.Read(Output);
        }

        public override IEnumerable<byte[]> SaveScene(int scene)
        {
            yield return Frame.Write(SceneSave, scene);
            yield return null;
        }

        public override byte[] ResetFirst => Frame.Write(ResetOwnEq, 1);
        public override byte[] FactoryReset(bool ownEq) => Frame.Write(Reset, 1);
    }
}
