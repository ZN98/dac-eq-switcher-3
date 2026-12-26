namespace DacEqSwitcher
{
    /// One message to or from the DAC: 22 33, operation, number of frames, frame index (from 1),
    /// command (2 bytes), value (4 bytes, big-endian), checksum or 00 00, 66 77.
    struct Frame
    {
        public const int Length = 15;
        const byte OpRead = 0x10, OpWrite = 0x20;

        public int Cmd, Index, Count;
        public uint Value;

        public static byte[] Read(int cmd) => Build(OpRead, cmd, 0, 1, 1);

        public static byte[] Write(int cmd, long value, int index = 1, int count = 1) => Build(OpWrite, cmd, unchecked((uint)value), index, count);

        /// Some commands are refused without a checksum.
        public static byte[] ReadChecked(int cmd) => Checked(Read(cmd));
        public static byte[] WriteChecked(int cmd, long value, int index = 1) => Checked(Write(cmd, value, index));

        static byte[] Checked(byte[] f)
        {
            ushort crc = Crc(f, 2, 9);
            f[11] = (byte)(crc >> 8);
            f[12] = (byte)crc;
            return f;
        }

        static byte[] Build(byte op, int cmd, uint v, int index, int count) => new byte[]
        {
            0x22, 0x33, op, (byte)count, (byte)index, (byte)(cmd >> 8), (byte)cmd,
            (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v, 0, 0, 0x66, 0x77,
        };

        /// CRC-16/MODBUS.
        public static ushort Crc(byte[] data, int start, int length)
        {
            int crc = 0xFFFF;
            for (int i = start; i < start + length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
            }
            return (ushort)crc;
        }

        /// Reads the report at start (its first byte is the report number). False for the empty reports the DAC sends when it has nothing to say.
        public static bool TryParse(byte[] data, int start, int length, out Frame frame)
        {
            frame = default(Frame);
            int o = start + 1;
            if (length < Length + 1 || data[o] != 0x22 || data[o + 1] != 0x33) return false;
            frame.Count = data[o + 3];
            frame.Index = data[o + 4];
            frame.Cmd = data[o + 5] << 8 | data[o + 6];
            frame.Value = (uint)(data[o + 7] << 24 | data[o + 8] << 16 | data[o + 9] << 8 | data[o + 10]);
            return true;
        }
    }
}
