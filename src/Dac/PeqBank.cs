using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DacEqSwitcher
{
    /// Keep the original device words. Unknown fields, reserved slots and unchanged coefficients
    /// must survive an edit. DX1 II stores an extra band per channel that the editor never writes.
    sealed class PeqSlot
    {
        const int Header = 8, Stride = 33, MinWords = Header + 2 * Stride;
        const double Unity = 33554432, QScale = 10000;
        const int PreampRegister = 0x9C01, FilterRegister = 0x9101;
        static readonly EqFilter empty = new EqFilter { On = false, Fc = 632, Q = .707 };
        public uint[] Words { get; }
        public PeqProfile Profile { get; private set; }

        PeqSlot(uint[] words, PeqProfile profile) { Words = words; Profile = profile; }
        static int Offset(int channel, int band) => Header + channel * Stride + band * 3;
        static int Gain(uint flags) => unchecked((sbyte)(flags >> 16));

        public static PeqSlot Decode(uint[] words)
        {
            if (words == null || words.Length < MinWords) return null;
            var profile = new PeqProfile();
            var name = words.Take(4).SelectMany(BitConverter.GetBytes).Take(15).TakeWhile(b => b != 0).ToArray();
            profile.Name = Encoding.UTF8.GetString(name).Trim();
            for (int channel = 0; channel < 2; channel++)
            {
                var side = channel == 0 ? profile.Left : profile.Right;
                int pre = 4 + 2 * channel;
                if ((words[pre] & 1) != 0 && words[pre + 1] != 0)
                    side.Preamp = Math.Round(20 * Math.Log10(words[pre + 1] / Unity), 1);
                for (int band = 0; band < PeqProfile.Capacity; band++)
                {
                    int at = Offset(channel, band);
                    var filter = DecodeFilter(words, at);
                    if (filter != null) side.Filters.Add(filter);
                    else if ((words[at] & 1) != 0) return null;
                }
            }
            profile.Both = profile.Left.SameAs(profile.Right);
            return new PeqSlot((uint[])words.Clone(), profile);
        }

        static EqFilter DecodeFilter(uint[] words, int at)
        {
            uint flags = words[at];
            string type = PeqProfile.Types.ElementAtOrDefault((int)(flags >> 8 & 255));
            if (type == null) return null;
            var filter = new EqFilter { Type = type, On = (flags & 1) != 0, Fc = words[at + 1], Q = words[at + 2] / QScale };
            if (filter.HasGain) filter.Gain = Gain(flags) / 10.0;
            return !filter.On && filter.HasGain && filter.Gain == 0 ? null : filter;
        }

        public uint[] Rename(string value)
        {
            Profile.Name = string.Concat(value.Where(c => c >= ' ' && c <= '~').Take(14)).Trim();
            var bytes = new byte[16];
            Encoding.ASCII.GetBytes(Profile.Name, 0, Profile.Name.Length, bytes, 0);
            var name = Enumerable.Range(0, 4).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToArray();
            uint reserved = Words[3] & 0xFF000000;
            name.CopyTo(Words, 0);
            Words[3] |= reserved;
            return name;
        }

        /// Each group is a complete register update, coalesced as a unit while dragging.
        public Dictionary<int, uint[]> Edit(PeqProfile next)
        {
            var changes = new Dictionary<int, uint[]>();
            for (int channel = 0; channel < 2; channel++)
            {
                var side = channel == 0 ? next.Left : next.Right;
                var old = channel == 0 ? Profile.Left : Profile.Right;
                if (side.SameAs(old)) continue;
                if (side.Preamp != old.Preamp)
                {
                    int at = 4 + 2 * channel;
                    Words[at] = 1;
                    Words[at + 1] = (uint)Math.Round(Unity * Math.Pow(10, side.Preamp / 20));
                    changes[PreampRegister + channel * 2] = new[] { Words[at + 1], 1u };
                }
                for (int band = 0; band < PeqProfile.Capacity; band++)
                {
                    int at = Offset(channel, band);
                    var filter = side.Filters.ElementAtOrDefault(band);
                    if (PeqProfile.SameFilter(filter, DecodeFilter(Words, at))) continue;
                    filter = filter ?? empty;
                    uint type = (uint)Array.IndexOf(PeqProfile.Types, filter.Type);
                    uint on = filter.On ? 1u : 0u;
                    uint gain = unchecked((uint)(int)Math.Round(filter.Gain * 10));
                    Words[at] = on | type << 8 | (gain & 255) << 16;
                    Words[at + 1] = (uint)filter.Fc;
                    Words[at + 2] = (uint)Math.Round(filter.Q * QScale);
                    changes[FilterRegister + (band << 8) + 5 * channel] = new[] { type, Words[at + 1], gain, Words[at + 2], on };
                }
            }
            Profile = next;
            return changes;
        }
    }

    /// Banks arrive as three zero-indexed sequences. Never expose a partial bank to the editor.
    sealed class PeqBank
    {
        public const int ReadCommand = 0x1106;
        readonly List<PeqSlot> slots = new List<PeqSlot>();
        uint[] block;
        int position;

        public PeqSlot[] Receive(Frame f)
        {
            if (f.Count == 2) { slots.Clear(); block = null; }
            if (f.Count <= 2) return null;
            if (f.Index == 0)
            {
                if (block != null) slots.Clear(); // a truncated slot invalidates the entire sequence
                block = new uint[f.Count];
                position = 0;
            }
            if (block == null || f.Count != block.Length || f.Index != position)
            {
                slots.Clear();
                block = null;
                return null;
            }
            block[position++] = f.Value;
            if (position < block.Length) return null;
            var slot = PeqSlot.Decode(block);
            block = null;
            if (slot == null) { slots.Clear(); return null; }
            slots.Add(slot);
            if (slots.Count < PeqProfile.Count) return null;
            var result = slots.ToArray();
            slots.Clear();
            return result;
        }
    }
}
