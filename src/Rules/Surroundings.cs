using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DacEqSwitcher
{
    /// What rules can wait for on the PC: programs, time, being away. It only watches what a rule that is
    /// switched on uses, and asks Windows to be told where it can instead of looking again and again.
    class Surroundings : IDisposable
    {
        const int ProgramsMs = 3000;    // Windows doesn't tell ordinary programs when another one starts or ends
        const int AwayMs = 1000;        // while waiting for the user to come back
        const int BusyMs = 30000;       // while nobody uses the keyboard or mouse, but something plays

        HashSet<string> open = new HashSet<string>();
        string front = "";
        bool fullScreen, locked;
        bool usesOpen, usesFront, usesFull, usesTime, usesIdle;
        int[] idleMinutes = new int[0];
        IntPtr hook;
        readonly WinEventProc onFront;   // kept here so that it isn't cleaned up while Windows uses it

        /// Another program came to the front.
        public event Action Changed;

        /// Whether the DAC plays something now.
        public Func<bool> Playing = () => false;
        int playedAt = Environment.TickCount;

        public Surroundings() => onFront = (a, b, c, d, e, f, g) => Changed?.Invoke();

        public bool Locked { set { locked = value; Changed?.Invoke(); } }

        /// Whether a condition is about the PC. The others are about the DAC and the EQ.
        public static bool Knows(string type) => Array.IndexOf(types, type) >= 0;
        static readonly string[] types = { "run", "front", "full", "lock", "idle", "day", "time" };

        /// Watches what these rules need.
        public virtual void Watch(IReadOnlyList<Rule> rules)
        {
            usesOpen = rules.Any(r => r.Uses("run"));
            usesFront = rules.Any(r => r.Uses("front"));
            usesFull = rules.Any(r => r.Uses("full"));
            usesTime = rules.Any(r => r.Uses("time") || r.Uses("day"));
            idleMinutes = rules.Where(r => r.On).SelectMany(r => r.When).Where(c => c.Type == "idle").Select(c => c.Number).Distinct().ToArray();
            usesIdle = idleMinutes.Length > 0;
            bool needHook = usesOpen || usesFront || usesFull;
            if (needHook && hook == IntPtr.Zero) hook = SetWinEventHook(EventForeground, EventForeground, IntPtr.Zero, onFront, 0, 0, OutOfContext);
            if (!needHook && hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
        }

        /// Looks at what is being watched. Call before checking the rules.
        public virtual void Look()
        {
            if (usesOpen) open = OpenPrograms();
            if (usesFront || usesFull) LookAtFront();
            if (usesIdle && idleMinutes.Min() * 60000.0 - UntouchedMs() < BusyMs && (Playing() || ShowsVideo())) playedAt = Environment.TickCount;
        }

        /// How long until something could change without Windows saying so, in milliseconds. 0: never.
        public virtual int NextLook()
        {
            var waits = new List<double>();
            if (usesOpen || usesFull) waits.Add(ProgramsMs);
            if (usesTime) waits.Add(60000 - DateTime.Now.TimeOfDay.TotalMilliseconds % 60000 + 20);   // rules use whole minutes
            if (usesIdle)
            {
                double idle = IdleMs(), untouched = UntouchedMs();
                waits.AddRange(idleMinutes.Select(m => idle > m * 60000.0 ? AwayMs : Math.Min(untouched > m * 60000.0 ? BusyMs : double.MaxValue, m * 60000.0 - idle + 20)));
            }
            return waits.Count == 0 ? 0 : (int)Math.Max(1, waits.Min());
        }

        public virtual bool Holds(Condition c, IList<Condition> with)
        {
            switch (c.Type)
            {
                case "run": return open.Contains(c.Text) != c.Not;
                case "front": return (front == c.Text) != c.Not;
                case "full": return fullScreen != c.Not;
                case "lock": return locked != c.Not;
                case "idle": return IdleMs() > c.Number * 60000.0 != c.Not;
                case "day": return OnDay(c.Number, with.FirstOrDefault(o => o.Type == "time" && !o.Not)?.Value as List<object>, DateTime.Now) != c.Not;
                case "time": return During(c.Value as List<object>, DateTime.Now.TimeOfDay) != c.Not;
                default: return false;
            }
        }

        /// days: one bit each from Monday. After midnight a time over midnight still belongs to the day it began on.
        public static bool OnDay(int days, List<object> span, DateTime now)
        {
            if (Span(span, out var from, out var to) && from > to && now.TimeOfDay < to) now = now.AddDays(-1);
            return (days >> ((int)now.DayOfWeek + 6) % 7 & 1) == 1;
        }

        static bool Span(List<object> span, out TimeSpan from, out TimeSpan to)
        {
            from = to = TimeSpan.Zero;
            return span != null && span.Count == 2 && TimeSpan.TryParse(span[0] as string, out from) && TimeSpan.TryParse(span[1] as string, out to);
        }

        /// From the first time up to the second, over midnight if the second is earlier.
        public static bool During(List<object> span, TimeSpan now)
        {
            if (!Span(span, out var from, out var to)) return false;
            return from <= to ? now >= from && now < to : now >= from || now < to;
        }

        void LookAtFront()
        {
            IntPtr window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out int process);
            front = ProgramOf(process);
            fullScreen = false;
            if (!usesFull || window == IntPtr.Zero || window == GetShellWindow() || !GetWindowRect(window, out var w)) return;
            var kind = new StringBuilder(64);
            GetClassName(window, kind, kind.Capacity);
            if (kind.ToString() == "WorkerW" || kind.ToString() == "Progman") return;   // the desktop
            var screen = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), ref screen)) return;
            fullScreen = w.Left <= screen.Whole.Left && w.Top <= screen.Whole.Top && w.Right >= screen.Whole.Right && w.Bottom >= screen.Whole.Bottom;
        }

        static string ProgramOf(int process)
        {
            IntPtr h = OpenProcess(QueryLimited, false, process);
            if (h == IntPtr.Zero) return "";
            try
            {
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                return QueryFullProcessImageName(h, 0, path, ref length) ? Path.GetFileName(path.ToString()).ToLowerInvariant() : "";
            }
            finally { CloseHandle(h); }
        }

        static HashSet<string> OpenPrograms()
        {
            var names = new HashSet<string>();
            IntPtr snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
            if (snapshot == new IntPtr(-1)) return names;
            try
            {
                var entry = new ProcessEntry { Size = Marshal.SizeOf(typeof(ProcessEntry)) };
                for (bool more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry)) names.Add(entry.Name.ToLowerInvariant());
            }
            finally { CloseHandle(snapshot); }
            return names;
        }

        /// How long the PC wasn't used. Someone who watches a film or listens to music doesn't touch it, but does use it.
        double IdleMs() => Math.Min(UntouchedMs(), unchecked((uint)(Environment.TickCount - playedAt)));

        /// Whether a program keeps the screen on, as players do.
        static bool ShowsVideo() => CallNtPowerInformation(ExecutionState, IntPtr.Zero, 0, out int state, 4) == 0 && (state & DisplayRequired) != 0;

        static double UntouchedMs()
        {
            var info = new LastInput { Size = Marshal.SizeOf(typeof(LastInput)) };
            return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) : 0;
        }

        public virtual void Dispose()
        {
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }

        // -------------------------------------------------------------- Windows --
        const uint EventForeground = 3, OutOfContext = 0, SnapProcess = 2, NearestMonitor = 2;
        const int QueryLimited = 0x1000, ExecutionState = 16, DisplayRequired = 2;

        delegate void WinEventProc(IntPtr hook, uint e, IntPtr window, int obj, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Whole, Work; public int Flags; }
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public uint Time; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public int Size, Usage, Id;
            public IntPtr Heap;
            public int Module, Threads, Parent, Priority, Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        }

        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc proc, int process, int thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int length);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int what, IntPtr input, int inputSize, out int output, int outputSize);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, int process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);
    }
}
