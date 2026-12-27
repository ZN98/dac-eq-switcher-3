using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DacEqSwitcher
{
    static class RecycleBin
    {
        /// Moves a file or folder there. Windows asks first if it is too big to be kept.
        public static Action<string> Put = path =>
        {
            var move = new Operation { Do = Delete, From = path + "\0", Flags = AllowUndo | NoConfirmation | Silent | NoErrorWindow | WarnIfForGood };
            if (SHFileOperation(ref move) != 0 || move.Cancelled) throw new IOException("Could not move the EAPO profiles to the Recycle Bin");
        };

        const int Delete = 3;
        const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorWindow = 0x400, WarnIfForGood = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Operation
        {
            public IntPtr Window;
            public int Do;
            public string From, To;   // From ends with two zeros, because it could be a list
            public ushort Flags;
            public bool Cancelled;
            public IntPtr Names;
            public string Title;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref Operation operation);
    }
}
