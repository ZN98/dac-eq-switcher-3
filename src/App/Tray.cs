using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DacEqSwitcher
{
    /// The icon in the notification area. The window only exists while it is open.
    sealed class Tray : ApplicationContext
    {
        const int MaxTip = 63, NoticeMs = 8000, FirstTrimMs = 10000;
        static readonly Color orange = Color.FromArgb(204, 76, 40), grey = Color.FromArgb(120, 124, 130);

        readonly App app;
        readonly NotifyIcon icon;
        readonly ContextMenu menu = new ContextMenu();
        readonly WindowsMessages messages;
        readonly Later trim;
        Window window;
        string drawn;
        IntPtr handle;

        public Tray(App app, Surroundings around, bool showWindow)
        {
            this.app = app;
            menu.Popup += (s, e) => FillMenu();
            icon = new NotifyIcon { ContextMenu = menu };
            icon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowWindow();
                else if (e.Button == MouseButtons.Middle) ToggleEq();
            };
            icon.BalloonTipClicked += (s, e) => ShowWindow();

            app.Changed += Refresh;
            app.Updates.Exit += ExitThread;
            app.Notifications.Notice += (title, text) => icon.ShowBalloonTip(NoticeMs, title, text, ToolTipIcon.None);
            messages = new WindowsMessages();
            messages.DevicesChanged += app.DevicesChanged;
            messages.Resumed += app.Resumed;
            messages.TimeChanged += app.RunRules;
            messages.Locked += locked => around.Locked = locked;
            trim = new Later(Memory.Trim);

            Refresh();
            icon.Visible = true;
            if (showWindow) ShowWindow(); else trim.Start(FirstTrimMs);
        }

        /// The menu is only made when it is opened.
        void FillMenu()
        {
            foreach (var old in menu.MenuItems.Cast<MenuItem>().ToList()) old.Dispose();
            menu.MenuItems.Clear();
            void Add(string text, Action act, bool on = false, bool enabled = true) => menu.MenuItems.Add(Line(text, act, on, enabled));

            Add("Open", ShowWindow);
            menu.MenuItems[0].DefaultItem = true;
            Add(Plain(Status), null, false, false);
            if (app.Updates.Updater.Available != null) Add("Update to version " + Updater.Name(app.Updates.Updater.Available), Update);
            Add("-", null);
            var quick = app.Menu.Now();
            foreach (var item in quick)
            {
                var line = Line(item.Name, item.Act, item.On, item.Enabled);
                if (item.Choices != null)
                    foreach (var choice in item.Choices)
                    {
                        var option = Line(Plain(choice.Name), choice.Act, choice.On, true);
                        option.RadioCheck = true;
                        line.MenuItems.Add(option);
                    }
                menu.MenuItems.Add(line);
            }
            if (quick.Count > 0) Add("-", null);
            Add("Pause " + AppInfo.Name, () => app.Paused = !app.Paused, app.Paused);
            Add("Exit", ExitThread);
        }

        static MenuItem Line(string text, Action act, bool on, bool enabled) => new MenuItem(text, (s, e) => act?.Invoke()) { Checked = on, Enabled = enabled };

        /// Windows underlines the letter after a single &.
        static string Plain(string text) => text.Replace("&", "&&");

        EqPlayback Eq => app.Playback;

        string Away => app.Dac.Problem == DacProblem.NotSupported ? "DAC not supported" : app.Dac.Problem == DacProblem.NotAnswering ? "DAC not answering" : app.Dac.Problem == DacProblem.InUse ? "DAC in use by another program" : app.Dac.Problem == DacProblem.OldFirmware || app.Dac.Problem == DacProblem.NewFirmware ? "DAC firmware not supported" : "DAC not connected";

        string Status => (app.Dac.Paused ? "Paused" : app.Dac.Connected && app.Dac.Problem == DacProblem.None ? app.Audio.Model : Away) + ": " + (!Eq.On ? app.Menu.EqSwitch + " off" : Eq.Local ? "Local PEQ profile EQ" + Eq.PeqToUse : "EAPO profile " + EqStore.Title(Eq.Selected));

        void ToggleEq()
        {
            if (Eq.Local || Eq.Selected != EqStore.None) app.Actions.TurnEq(!Eq.On);   // otherwise nothing would show that it's off
        }

        async void Update()
        {
            string problem = await app.Updates.InstallUpdate(window != null);
            if (problem != null) MessageBox.Show(problem, AppInfo.Name);
        }

        void Refresh()
        {
            bool on = Eq.On, none = !Eq.Local && Eq.Selected == EqStore.None;
            string tip = AppInfo.Name + "\n" + Status;
            icon.Text = tip.Length > MaxTip ? tip.Substring(0, MaxTip - 1) + "…" : tip;

            if (!on) Draw(null, grey);
            else if (app.Dac.Paused) Draw("II", grey);
            else if (!app.Dac.Connected || none) Draw("–", grey);
            else Draw(Eq.Local ? Eq.PeqToUse.ToString() : Eq.Selected.Substring(0, 1).ToUpper(), orange);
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
                window = app.CreateWindow();
                window.FormClosed += (s, e) =>
                {
                    window = null;
                    trim.Start(500);   // the window is still being taken down
                };
                window.Show();
            }
            else if (!window.Visible) window.Show();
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
                menu.Dispose();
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
        const int Awake = 0x12, SessionLock = 7, SessionUnlock = 8;

        public event Action DevicesChanged, Resumed, TimeChanged;
        public event Action<bool> Locked;

        public WindowsMessages()
        {
            CreateHandle(new CreateParams { Caption = AppInfo.Name });
            WTSRegisterSessionNotification(Handle, 0);
        }

        protected override void WndProc(ref Message m)
        {
            long what = m.WParam.ToInt64();
            if (m.Msg == DeviceChange) DevicesChanged?.Invoke();
            else if (m.Msg == PowerBroadcast && what == Awake) Resumed?.Invoke();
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
