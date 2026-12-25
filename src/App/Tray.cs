using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DacEqSwitcher
{
    /// The icon in the notification area. The window only exists while it is open.
    sealed class Tray : ApplicationContext
    {
        const int MaxTip = 63, NoticeMs = 8000, FirstTrimMs = 10000;
        static readonly Color blue = Color.FromArgb(44, 100, 190), grey = Color.FromArgb(120, 124, 130), amber = Color.FromArgb(190, 125, 40);

        readonly App app;
        readonly NotifyIcon icon;
        readonly MenuItem status, eqOn, pause, update;
        readonly WindowsMessages messages;
        readonly Later trim;
        Window window;
        string drawn;
        IntPtr handle;

        public Tray(App app, Surroundings around, bool showWindow)
        {
            this.app = app;
            status = new MenuItem { Enabled = false };
            eqOn = new MenuItem("EQ on\tMiddle-click", (s, e) => ToggleEq());
            pause = new MenuItem("Pause", (s, e) => { app.Dac.Paused = !app.Dac.Paused; Refresh(); });
            update = new MenuItem("", (s, e) => Update()) { Visible = false };
            icon = new NotifyIcon
            {
                ContextMenu = new ContextMenu(new[]
                {
                    new MenuItem("Open", (s, e) => ShowWindow()) { DefaultItem = true }, status, update, new MenuItem("-"),
                    eqOn, pause, new MenuItem("-"), new MenuItem("Exit", (s, e) => ExitThread()),
                }),
            };
            icon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowWindow();
                else if (e.Button == MouseButtons.Middle) ToggleEq();
            };
            icon.BalloonTipClicked += (s, e) => ShowWindow();

            app.Changed += Refresh;
            app.Exit += ExitThread;
            app.Notice += (title, text) => icon.ShowBalloonTip(NoticeMs, title, text, ToolTipIcon.None);
            messages = new WindowsMessages();
            messages.DevicesChanged += app.DevicesChanged;
            messages.TimeChanged += app.RunRules;
            messages.Locked += locked => around.Locked = locked;
            trim = new Later(Memory.Trim);

            Refresh();
            icon.Visible = true;
            if (showWindow) ShowWindow(); else trim.Start(FirstTrimMs);
        }

        void ToggleEq() => app.SetEqOn(!app.Settings.EqOn);

        async void Update()
        {
            string problem = await app.InstallUpdate(window != null);
            if (problem != null) icon.ShowBalloonTip(NoticeMs, Program.Name, problem, ToolTipIcon.None);
        }

        void Refresh()
        {
            bool on = app.Settings.EqOn, none = app.Eq == Settings.NoEq;
            string dac = app.Dac.Paused ? "Paused" : app.Dac.Connected ? app.ModelName : app.Dac.Problem ?? "DAC not connected";
            string eq = on ? app.Eq : "EQ off";
            status.Text = dac + ": " + eq;
            eqOn.Checked = on;
            pause.Checked = app.Dac.Paused;
            update.Visible = app.Updater.Available != null;
            if (update.Visible) update.Text = "Install version " + Updater.Name(app.Updater.Available);
            string tip = Program.Name + "\n" + status.Text;
            icon.Text = tip.Length > MaxTip ? tip.Substring(0, MaxTip - 1) + "…" : tip;

            if (!on) Draw(null, grey);
            else if (app.Dac.Paused) Draw("II", amber);
            else if (!app.Dac.Connected || none) Draw("–", grey);
            else Draw(app.Eq.Substring(0, 1).ToUpper(), blue);
        }

        /// A disc with the first letter of the EQ, or a ring if there is no text.
        void Draw(string text, Color color)
        {
            string what = text + color.ToArgb();
            if (what == drawn) return;
            drawn = what;
            int size = SystemInformation.SmallIconSize.Width;
            using (var picture = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(picture))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    if (text == null)
                        using (var pen = new Pen(color, Math.Max(2f, size / 7f))) g.DrawEllipse(pen, size / 8f, size / 8f, size * 0.75f, size * 0.75f);
                    else
                        using (var brush = new SolidBrush(color))
                        using (var font = new Font("Segoe UI", size * (text.Length > 1 ? 0.42f : 0.58f), FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        {
                            g.FillEllipse(brush, 0, 0, size - 1, size - 1);
                            g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size, size + 1), middle);
                        }
                }
                IntPtr old = handle;
                handle = picture.GetHicon();
                icon.Icon = Icon.FromHandle(handle);
                if (old != IntPtr.Zero) DestroyIcon(old);
            }
        }

        public void ShowWindow()
        {
            if (window == null)
            {
                window = new Window(app);
                window.FormClosed += (s, e) =>
                {
                    window = null;
                    trim.Start(500);   // the window is still being taken down
                };
                window.Show();
            }
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        protected override void ExitThreadCore()
        {
            window?.Close();
            icon.Visible = false;
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                app.Changed -= Refresh;
                messages.DestroyHandle();
                trim.Dispose();
                icon.Dispose();
                if (handle != IntPtr.Zero) DestroyIcon(handle);
                handle = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    }

    /// An invisible window for what Windows tells programs by itself, so that nothing has to be checked regularly.
    sealed class WindowsMessages : NativeWindow
    {
        const int DeviceChange = 0x0219, PowerBroadcast = 0x0218, TimeChange = 0x001E, SessionChange = 0x02B1;
        const int Resumed = 0x12, SessionLock = 7, SessionUnlock = 8;

        public event Action DevicesChanged, TimeChanged;
        public event Action<bool> Locked;

        public WindowsMessages()
        {
            CreateHandle(new CreateParams { Caption = Program.Name });
            WTSRegisterSessionNotification(Handle, 0);
        }

        protected override void WndProc(ref Message m)
        {
            long what = m.WParam.ToInt64();
            if (m.Msg == DeviceChange || m.Msg == PowerBroadcast && what == Resumed) DevicesChanged?.Invoke();
            else if (m.Msg == TimeChange) TimeChanged?.Invoke();
            else if (m.Msg == SessionChange && (what == SessionLock || what == SessionUnlock)) Locked?.Invoke(what == SessionLock);
            base.WndProc(ref m);
        }

        [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr window, int flags);
    }

    static class Memory
    {
        /// Gives memory that isn't needed any more back to Windows.
        public static void Trim()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr smallest, IntPtr largest);
    }
}
