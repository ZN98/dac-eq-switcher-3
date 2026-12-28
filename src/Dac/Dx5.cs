// The setting numbers and commands come from toppingctl (github.com/gjcourt/toppingctl),
// Copyright George Courtsunis, Apache License 2.0. See NOTICE.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// TOPPING DX5 II. One question gets every setting at once; it doesn't report changes by itself.
    ///
    /// vol, mute, power, input, gain, filter and bright mean the same as on the DX1 II (input also has
    /// 2 coaxial and 3 Bluetooth). out is the output, 0-6. The rest is only shown on DAC settings.
    sealed class Dx5 : DacModel
    {
        /// One row on DAC settings.
        sealed class Row
        {
            public readonly int Index, Cmd;
            public readonly string Key, Card, Label;
            public readonly string[] Options;
            public readonly int[] Codes;   // the DAC's number for each option; null: 0, 1, 2 ...

            public Row(int index, int cmd, string key, string card, string label, string options, int[] codes = null)
            {
                Index = index; Cmd = cmd; Key = key; Card = card; Label = label;
                Options = options.Split('|');
                Codes = codes;
            }
        }

        const int GetAll = 0x710C, SetPower = 0x7101, SetVolume = 0x7102, SetMute = 0x7103, Commit = 0x7134, Recall = 0x7111, Reset = 0x710B;
        const int IndexPower = 0, IndexVolume = 9, IndexMute = 10, IndexRate = 27;
        const string OffOn = "Off|On", Memory = "By input|By output|Off";
        const string Keys = "Input|Output|Home screen|Screen brightness|Screen off|DAC mute|Local PEQ profile|Power trigger|PCM filter|Headphone gain|Local PEQ|Crossfeed|Crossfeed setting|Play / pause|Previous track|Next track";

        static readonly Row[] rows =
        {
            new Row(11, 0x7104, "input", "Input", "Input", "USB|Optical|Coaxial|Bluetooth"),
            new Row(28, 0x711A, "inputMode", "Input", "Input selection", "Automatic|Manual"),
            new Row(29, 0x7128, "spdif", "Input", "Optical input mode", "Mode 1|Mode 2"),
            new Row(24, 0x7109, "uac", "Input", "USB audio", "UAC 1.0|UAC 2.0"),
            new Row(20, 0x7106, "bluetooth", "Input", "Bluetooth", "Off|Always|When selected"),
            new Row(12, 0x7105, "out", "Output", "Output", "All outputs|Headphones|Line out|Headphones (single-ended)|Headphones (balanced)|Line out (RCA)|Line out (balanced)"),
            new Row(13, 0x7117, "gain", "Output", "Headphone gain", "Low|High"),
            new Row(18, 0x710D, "filter", "Output", "PCM filter", "F-1|F-2|F-3|F-4|F-5|F-6|F-7|F-8"),
            new Row(19, 0x710E, "lineMode", "Output", "Line out", "Variable|Fixed"),
            new Row(33, 0x711D, "polarity", "Output", "Polarity", "Normal|Reversed"),
            new Row(42, 0x712B, "crossfeed", "Output", "Crossfeed", "Convolution|Simple|Off"),
            new Row(32, 0x711E, "volStep", "Volume", "Volume step", "0.5dB|1dB"),
            new Row(34, 0x7121, "volMemory", "Volume", "Remember volume", Memory),
            new Row(25, 0x710A, "bright", "Display", "Screen brightness", "1|2|3"),
            new Row(14, 0x7113, "home", "Display", "Home screen", "Normal|VU meter|Spectrum"),
            new Row(15, 0x7114, "theme", "Display", "Theme", "Aurora|Orange|Peru|Pea green|Dark khaki|Rosy brown|Blue|Purple|White"),
            new Row(48, 0x713A, "dim", "Display", "Screen dims after", "10s|30s|60s|Never", new[] { 10, 30, 60, 0 }),
            new Row(49, 0x713B, "dimShows", "Display", "Dimmed screen shows", "Input|Nothing"),
            new Row(38, 0x711F, "vuLevel", "Display", "VU meter level", "+4dBu|+10dBu"),
            new Row(39, 0x7120, "vuBars", "Display", "VU bars", "All on|Normal|Spectrum|All off"),
            new Row(26, 0x7119, "language", "Display", "Language", "English|中文|日本語|繁體中文"),
            new Row(16, 0x7115, "powerTrigger", "Power", "Turn on with", "Signal|12V trigger|Neither"),
            new Row(50, 0x713C, "triggerOut", "Power", "Trigger output follows", "Power|Line out"),
            new Row(22, 0x7108, "remote", "Keys", "Remote control", OffOn),
            new Row(23, 0x7118, "key", "Keys", "Knob single press", Keys),
            new Row(51, 0x713D, "keyDouble", "Keys", "Knob double press", Keys),
            new Row(40, 0x7123, "remoteA", "Keys", "Remote key A", Keys),
            new Row(41, 0x7124, "remoteB", "Keys", "Remote key B", Keys),
        };

        public override IEnumerable<Obj> Page => rows.Select(r => new Obj { ["key"] = r.Key, ["card"] = r.Card });

        static SettingInfo Info(string key, Row r) => r.Options.SequenceEqual(OffOn.Split('|')) ? SettingInfo.Switch(key, r.Label) : SettingInfo.List(key, r.Label, r.Options);

        static readonly SettingInfo[] settings = rows.Select(r => Info(r.Key, r)).Concat(new[]
        {
            Info("outs", rows.First(r => r.Key == "out")),
            SettingInfo.Of("vol", "Line out / headphones volume", SettingKind.Db),
            SettingInfo.Switch("mute", "DAC mute"),
            SettingInfo.Switch("power", "DAC power", "Standby"),
        }).ToArray();
        public override IReadOnlyList<SettingInfo> Settings => settings;

        static readonly int[] rates = { 0, 44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000, 705600, 768000 };

        public override IEnumerable<string> SnapshotKeys => rows.Select(s => s.Key);
        public override string Name => "DX5 II";
        public override string Kind => "dx5";
        public override int Scenes => 2;
        public override IEnumerable<byte[]> Hello() => Poll();
        public override IEnumerable<byte[]> Poll() { yield return Frame.Read(GetAll); }
        public override int PollMs(bool windowOpen) => windowOpen ? 300 : 1000;
        public override bool TellsChanges => false;

        static double Step(DacState s) => s["volStep"] == 1 ? 1 : 0.5;

        public override bool Read(Frame f, DacState s)
        {
            if (f.Cmd != GetAll) return false;
            int v = unchecked((int)f.Value);
            switch (f.Index)
            {
                case IndexPower: return s.Set("power", v);
                case IndexVolume: return s.Set("volRaw", v) | s.Set("vol", -v * Step(s));
                case IndexMute: return s.Set("mute", v);
                case IndexRate: return s.Set("rate", v >= 0 && v < rates.Length ? rates[v] : v >= 8000 ? v : 0);
            }
            var setting = rows.FirstOrDefault(x => x.Index == f.Index);
            if (setting == null) return false;
            if (setting.Codes != null) v = Array.IndexOf(setting.Codes, v);
            bool changed = v >= 0 && v < setting.Options.Length && s.Set(setting.Key, v);
            return setting.Key == "volStep" && s.Has("volRaw") ? s.Set("vol", -s["volRaw"] * Step(s)) | changed : changed;
        }

        public override IEnumerable<byte[]> Write(string key, DacState s)
        {
            int v = (int)s[key];
            if (key == "power") { yield return Frame.WriteChecked(SetPower, v, 0); yield break; }
            if (key == "vol") yield return Frame.Write(SetVolume, (int)Math.Round(-s["vol"] / Step(s)));
            else if (key == "mute") yield return Frame.Write(SetMute, v);
            else
            {
                var setting = rows.FirstOrDefault(x => x.Key == key);
                if (setting == null) yield break;
                yield return Frame.Write(setting.Cmd, setting.Codes == null ? v : setting.Codes[v]);
            }
            yield return Frame.Write(Commit, 1);
        }

        public override byte[] FactoryReset(bool ownEq) => Frame.Write(Reset, ownEq ? 1 : 0);

        public override IEnumerable<byte[]> RecallScene(int scene)
        {
            yield return Frame.Write(Recall + scene - 1, 1);
            yield return Frame.Write(Commit, 1);
        }
    }
}
