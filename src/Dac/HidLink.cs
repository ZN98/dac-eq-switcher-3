using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DacEqSwitcher
{
    /// A connection that carries reports to and from the DAC.
    interface IDacLink : IDisposable
    {
        /// Size of one incoming report. Read may return several, one after the other.
        int ReportLength { get; }

        /// Waits for reports. Returns the number of bytes read, or 0 if there were none before wake was set or
        /// the time was up. Throws if the DAC is gone.
        int Read(byte[] buffer, WaitHandle wake, int timeoutMs);

        void Write(byte[] frame);

        /// It said something that makes sense.
        void Answered();
    }

    /// The DAC's control interface over USB HID.
    sealed class HidLink : IDacLink
    {
        const int VendorId = 0x152A;          // Thesycon, used by TOPPING
        const int DriverBuffer = 512;         // reports; Windows drops the oldest when it is full

        readonly SafeFileHandle handle;
        readonly int inLength, outLength;
        readonly Overlapped reading = new Overlapped(), writing = new Overlapped();
        readonly IntPtr inBuffer, outBuffer;

        public int ReportLength => inLength;

        static string silent;   // the path of the last one that never answered
        string path;
        public void Answered() { if (silent == path) silent = null; path = null; }

        HidLink(SafeFileHandle handle, int inLength, int outLength)
        {
            this.handle = handle; this.inLength = inLength; this.outLength = outLength;
            inBuffer = Marshal.AllocHGlobal(inLength * DacConnection.ReportsPerRead);
            outBuffer = Marshal.AllocHGlobal(outLength);
        }

        /// Opens the first supported DAC. Null if none is connected; throws if there is one that can't be used.
        public static IDacLink Open(out DacModel model)
        {
            model = null;
            var all = Interfaces();
            bool taken = false;
            foreach (var control in DacFinder.Controls(all, silent))
            {
                var h = CreateFile(control.Path, GenericRead | GenericWrite, ShareAll, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
                if (h.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    taken |= error == AccessDenied || error == SharingViolation;
                    h.Dispose();
                    continue;
                }
                HidD_SetNumInputBuffers(h, DriverBuffer);
                Log.Write("USB: " + control);
                model = DacModel.For(control.Product);
                return new HidLink(h, control.InputLength, control.OutputLength) { path = control.Path };
            }
            var problem = taken ? DacProblem.InUse : DacFinder.ProblemOf(all);
            if (problem == DacProblem.None) return null;
            throw new DacUnavailableException(problem, problem + ": " + DacFinder.Describe(all));
        }

        /// Everything from this maker of USB chips, which is also in DACs of other brands.
        static List<HidInterface> Interfaces()
        {
            var all = new List<HidInterface>();
            foreach (var path in Paths())
            {
                if (path.IndexOf("vid_" + VendorId.ToString("x4"), StringComparison.OrdinalIgnoreCase) < 0) continue;
                using (var probe = CreateFile(path, 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    var found = new HidInterface { Path = path };
                    all.Add(found);
                    if (probe.IsInvalid) continue;
                    found.Product = Product(probe) ?? ProductByOpening(path);
                    if (!Caps(probe, out var caps)) continue;
                    found.UsagePage = caps.UsagePage;
                    found.Usage = caps.Usage;
                    found.InputLength = caps.InputLength;
                    found.OutputLength = caps.OutputLength;
                }
            }
            return all;
        }

        static string Product(SafeFileHandle h)
        {
            var text = new byte[256];
            return HidD_GetProductString(h, text, text.Length) && text[0] + text[1] != 0 ? Encoding.Unicode.GetString(text).Split('\0')[0] : null;
        }

        /// Some systems only give the name to a program that could also use the device.
        static string ProductByOpening(string path)
        {
            using (var h = CreateFile(path, GenericRead | GenericWrite, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                return h.IsInvalid ? null : Product(h);
        }

        static bool Caps(SafeFileHandle h, out HidCaps caps)
        {
            caps = default(HidCaps);
            if (!HidD_GetPreparsedData(h, out IntPtr data)) return false;
            HidP_GetCaps(data, out caps);
            HidD_FreePreparsedData(data);
            return true;
        }

        static IEnumerable<string> Paths()
        {
            var paths = new List<string>();
            HidD_GetHidGuid(out Guid hid);
            IntPtr set = SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, PresentInterfaces);
            if (set == new IntPtr(-1)) return paths;
            try
            {
                var item = new DeviceInterface { Size = Marshal.SizeOf(typeof(DeviceInterface)) };
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref item); i++)
                {
                    SetupDiGetDeviceInterfaceDetail(set, ref item, IntPtr.Zero, 0, out int size, IntPtr.Zero);
                    if (size <= 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(detail, 8);   // size of the fixed part, 64-bit
                        if (SetupDiGetDeviceInterfaceDetail(set, ref item, detail, size, out size, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringUni(detail + 4));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }

        public int Read(byte[] buffer, WaitHandle wake, int timeoutMs)
        {
            int size = Math.Min(buffer.Length / inLength, DacConnection.ReportsPerRead) * inLength;
            if (!ReadFile(handle, inBuffer, size, IntPtr.Zero, reading.Pointer))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != IoPending) throw new Win32Exception(error);
                if (WaitHandle.WaitAny(new[] { reading.Done, wake }, timeoutMs) != 0) CancelIoEx(handle, reading.Pointer);
            }
            if (!GetOverlappedResult(handle, reading.Pointer, out int count, true))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == Cancelled) return 0;   // otherwise a report came in just before the cancel, or the DAC is gone
                throw new Win32Exception(error);
            }
            Marshal.Copy(inBuffer, buffer, 0, count);
            return count;
        }

        public void Write(byte[] frame)
        {
            var report = new byte[outLength];   // starts with report number 0
            Array.Copy(frame, 0, report, 1, frame.Length);
            Marshal.Copy(report, 0, outBuffer, outLength);
            if (!WriteFile(handle, outBuffer, outLength, IntPtr.Zero, writing.Pointer))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != IoPending) throw new Win32Exception(error);
                if (!writing.Done.WaitOne(1000))
                {
                    CancelIoEx(handle, writing.Pointer);
                    GetOverlappedResult(handle, writing.Pointer, out _, true);
                    throw new IOException("The DAC did not accept a command");
                }
            }
            if (!GetOverlappedResult(handle, writing.Pointer, out _, true)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Dispose()
        {
            if (path != null) silent = path;
            handle.Dispose();
            Marshal.FreeHGlobal(inBuffer);
            Marshal.FreeHGlobal(outBuffer);
            reading.Dispose();
            writing.Dispose();
        }

        /// The memory Windows needs while a read or write is under way, and the event it sets when that's done.
        sealed class Overlapped : IDisposable
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public readonly IntPtr Pointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));

            public Overlapped() => Marshal.StructureToPtr(new NativeOverlapped { EventHandle = Done.SafeWaitHandle.DangerousGetHandle() }, Pointer, false);

            public void Dispose()
            {
                Marshal.FreeHGlobal(Pointer);
                Done.Dispose();
            }
        }

        // -------------------------------------------------------------- Windows --
        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareAll = 3, OpenExisting = 3, FlagOverlapped = 0x40000000;
        const int PresentInterfaces = 0x12, IoPending = 997, Cancelled = 995, AccessDenied = 5, SharingViolation = 32;

        [StructLayout(LayoutKind.Sequential)]
        struct DeviceInterface { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        struct HidCaps { public ushort Usage, UsagePage, InputLength, OutputLength; }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] text, int length);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
        [DllImport("hid.dll")] static extern bool HidD_SetNumInputBuffers(SafeFileHandle h, int count);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr window, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref DeviceInterface item);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref DeviceInterface item, IntPtr detail, int size, out int needed, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr buffer, int length, IntPtr read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, IntPtr buffer, int length, IntPtr written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr overlapped, out int count, bool wait);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
    }
}
