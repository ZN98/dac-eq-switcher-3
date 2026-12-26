using System;
using System.Collections.Generic;

namespace DacEqSwitcher
{
    /// TOPPING DX1 II. It reports every change by itself once connected.
    ///
    /// Settings (as the interface and the rules use them):
    ///   mask       outputs in use: 1 line out, 2 headphones, 4 optical, added together
    ///   vol        line out and headphones, dB;  optVol  optical, dB
    ///   fixed      1 = fixed 0 dB;  link  1 = both volumes move together;  target  what the knob turns: 0 vol, 1 optVol
    ///   input      0 USB, 1 optical;  optMode  optical compatibility 0-1;  gain  0 low, 1 high;  filter  0-7
    ///   mute, power, remote, dacEq (the DAC's own EQ)   0 off, 1 on
    ///   bright 0-2;  show  0 volume, 1 sample rate;  off  screen off after 5 s, 10 s, 30 s, 60 s, never
    ///   standby    after 1, 5, 10 minutes, never
    ///   arrow      remote arrows: 0 input, 1 track;  rmute  0 mute, 1 play/pause on USB
    ///   k1, k2     what a single and double press do (see KnobActions)
    ///   cycOutput, cycFixed, cycRoute, cycFilter, cycEq, cycScene   what the knob and remote step through, one bit each
    ///              (cycRoute and cycEq belong to the DAC's own EQ)
    ///   scene      the scene just recalled on the DAC;  rate  Hz;  firmware  one byte per part
    sealed class Dx1 : DacModel
    {
        const int Connect = 0x1101, Agree = 0x1120, SampleRate = 0x1107, EqSelect = 0x110E, EqOn = 0x1204, EqSlot = 0x1206,
                  Power = 0x7100, Filter = 0x7300, Gain = 0x7500, SceneSave = 0x7700, SceneCall = 0x7800, Standby = 0x7900, Bright = 0x7A00,
                  Input = 0x7B00, OptMode = 0x7C00, ScreenOff = 0x7D00, RemoteLock = 0x8102, Firmware = 0x8105, Show = 0x8109,
                  Output = 0x810A, Cycle = 0x810D, RemoteArrow = 0x810E, RemoteMute = 0x810F, KnobSingle = 0x8200, KnobDouble = 0x8300;

        // Frames of the Output block
        const int OutputFrames = 12, FrameState = 2, FrameHeadphones = 3, FrameLine = 4, FrameBoth = 5, FrameOptical = 6, FrameMute = 7;
        const int CycleFrames = 7;
        static readonly string[] cycles = { null, null, "cycOutput", "cycFixed", "cycRoute", "cycFilter", "cycEq", "cycScene" };   // by frame

        // The DAC's own number for each choice, in the order the interface lists them
        static readonly int[] standbyCodes = { 5, 0, 1, 4 };
        public static readonly int[] KnobActions = { 1, 2, 3, 4, 6, 7, 14, 16, 17, 8, 9, 11, 13, 12, 10, 5, 15 };

        static readonly Dictionary<int, string> plain = new Dictionary<int, string>
        {
            { Filter, "filter" }, { Gain, "gain" }, { Bright, "bright" }, { Input, "input" }, { OptMode, "optMode" }, { ScreenOff, "off" },
            { Show, "show" }, { RemoteArrow, "arrow" }, { RemoteMute, "rmute" }, { SceneCall, "scene" }, { SampleRate, "rate" }, { Firmware, "firmware" },
        };

        public override string Name => "DX1 II";
        public override string Kind => "dx1";
        public override int Scenes => 3;

        public override IEnumerable<byte[]> Hello()
        {
            yield return Frame.Write(Connect, 1);
            yield return null;   // the DAC needs a moment before the next one
            yield return Frame.Write(Agree, 1);   // answered with every setting
            yield return null;
            foreach (var f in Poll()) yield return f;
        }

        /// Only commands that are safe to read: asking for some of the others sets them to 0.
        public override IEnumerable<byte[]> Poll()
        {
            yield return Frame.Read(Output);
            yield return Frame.Read(Power);
            yield return Frame.Read(EqOn);
            yield return Frame.Read(EqSlot);
        }

        public override int PollMs(bool windowOpen) => 30000;

        public override bool Read(Frame f, DacState s)
        {
            int v = unchecked((int)f.Value);
            switch (f.Cmd)
            {
                case Output: return ReadOutput(f, s);
                case Cycle: return f.Index > 0 && f.Index < cycles.Length && cycles[f.Index] != null && s.Set(cycles[f.Index], v);
                case Power: return s.Set("power", v == 2 ? 0 : 1);   // 1 on, 2 standby, 11 on with the screen off
                case RemoteLock: return s.Set("remote", v == 0 ? 1 : 0);
                case EqSlot: return s.Set("eqSlot", v);
                case EqOn: return s.Set("dacEq", ((v & 4) != 0 ? (v & 2) != 0 : (v & 1) != 0) ? 1 : 0);
                case Standby: return SetChoice(s, "standby", standbyCodes, v);
                case KnobSingle: return SetChoice(s, "k1", KnobActions, v >> 16);
                case KnobDouble: return SetChoice(s, "k2", KnobActions, v >> 16);
                default: return plain.TryGetValue(f.Cmd, out string key) && s.Set(key, v);
            }
        }

        static bool SetChoice(DacState s, string key, int[] codes, int code)
        {
            int i = Array.IndexOf(codes, code);
            return i >= 0 && s.Set(key, i);
        }

        bool ReadOutput(Frame f, DacState s)
        {
            switch (f.Index)
            {
                case FrameState:
                    s["word"] = f.Value;   // kept for the bits this app doesn't change
                    bool changed = s.Set("mask", f.Value & 7);
                    changed |= s.Set("fixed", f.Value >> 3 & 1);
                    changed |= s.Set("link", f.Value >> 4 & 1);
                    changed |= s.Set("target", f.Value >> 5 & 1);
                    return ShowVolume(s) | changed;
                case FrameHeadphones: return ReadVolume(s, "volHp", f.Value) && ShowVolume(s);
                case FrameLine: return ReadVolume(s, "volLo", f.Value) && ShowVolume(s);
                case FrameBoth: return ReadVolume(s, "volBoth", f.Value) && ShowVolume(s);
                case FrameOptical: return ReadVolume(s, "optVol", f.Value);
                case FrameMute: return s.Set("mute", (f.Value & 3) != 0 ? 1 : 0);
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
                    yield return Volume(slot == "volHp" ? FrameHeadphones : slot == "volLo" ? FrameLine : FrameBoth, s["vol"]);
                    break;
                case "optVol": yield return Volume(FrameOptical, s["optVol"]); break;
                case "mute": yield return Frame.Write(Output, v != 0 ? 3 : 0, FrameMute, OutputFrames); break;
                case "mask":
                case "fixed":
                case "link":
                case "target":
                    SetWord(s);
                    ShowVolume(s);
                    yield return Frame.Write(Output, (uint)s["word"], FrameState, OutputFrames);
                    break;
                case "power": yield return Frame.Write(Power, v != 0 ? 1 : 2); break;
                case "remote": yield return Frame.Write(RemoteLock, v != 0 ? 0 : 1); break;
                case "dacEq": yield return Frame.Write(EqSelect, 0xFFFFFFFF); break;   // it is only ever turned off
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

        static void SetWord(DacState s) =>
            s["word"] = (uint)s["word"] & ~63u | (uint)((int)s["mask"] & 7 | (int)s["fixed"] << 3 | (int)s["link"] << 4 | (int)s["target"] << 5);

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

        /// What a scene holds besides volumes. word has the outputs, fixed 0 dB, link and target.
        public override string[] SceneKeys => new[] { "input", "optMode", "gain", "filter", "word", "volHp", "volLo", "volBoth", "optVol", "dacEq", "eqSlot" };

        public override void Compose(DacState s)
        {
            SetWord(s);
            s[VolumeSlot(s)] = s["vol"];
        }

        public override IEnumerable<byte[]> WriteScene(DacState s)
        {
            foreach (var key in new[] { "input", "optMode", "gain", "filter" }) foreach (var f in Write(key, s)) yield return f;
            yield return Frame.Write(Output, (uint)s["word"], FrameState, OutputFrames);
            yield return Volume(FrameHeadphones, s["volHp"]);
            yield return Volume(FrameLine, s["volLo"]);
            yield return Volume(FrameBoth, s["volBoth"]);
            yield return Volume(FrameOptical, s["optVol"]);
            yield return Frame.Write(EqSelect, s["dacEq"] == 0 ? 0xFFFFFFFF : (long)s["eqSlot"]);
            yield return null;
        }
    }
}
