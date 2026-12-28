using System;
using System.Text;

namespace DacEqSwitcher.Tests
{
    /// Simulates the DX1 bank independently of the production encoder.
    sealed class SimPeq
    {
        public readonly uint[][] Data = { new uint[74], new uint[74], new uint[74] };
        int renaming;
        public bool Reject { get; set; }

        public SimPeq()
        {
            for (int i = 0; i < Data.Length; i++) Data[i][0] = BitConverter.ToUInt32(Encoding.ASCII.GetBytes("EQ" + (i + 1) + "\0"), 0);
        }

        public void Read(Action<int, uint, int, int> reply)
        {
            reply(0x1106, 0, 0, 2);
            foreach (var slot in Data)
                for (int i = 0; i < slot.Length; i++) reply(0x1106, slot[i], i, slot.Length);
        }

        public bool Write(int slot, int command, int index, uint value)
        {
            if (command == 0x110C) { renaming = (int)value; return true; }
            if (command == 0x110D) { if (!Reject) Data[renaming][index] = value; return true; }
            var words = Data[slot];
            if (command >= 0x9C01 && command <= 0x9C04)
            {
                if (!Reject) words[4 + ((command - 0x9C01) ^ 1)] = value;
                return true;
            }
            int filter = (command >> 8) - 0x91, key = (command & 255) - 1;
            if (filter < 0 || filter >= 10 || key < 0 || key >= 10) return false;
            int at = 8 + filter * 3 + key / 5 * 33;
            if (!Reject) switch (key % 5)
            {
                case 0: words[at] = (words[at] & ~0xFF00u) | (value << 8); break;
                case 1: words[at + 1] = value; break;
                case 2: words[at] = (words[at] & ~0xFF0000u) | ((value & 255) << 16); break;
                case 3: words[at + 2] = value; break;
                case 4: words[at] = (words[at] & ~1u) | value; break;
            }
            return true;
        }
    }
}
