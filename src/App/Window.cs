using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace DacEqSwitcher
{
    /// The window: a frame around the interface, which is a web page inside the program shown by WebView2 (part of Windows).
    /// All of WebView2's processes end when the window is closed.
    sealed class Window : Form, IUiHost
    {
        const int PageWidth = 1300, PageHeight = 770, Dpi = 96, RefreshMs = 3000, Handhold = 60;
        const string Address = "https://app.invalid/";   // never leaves the program: every request is answered from its resources
        const int DpiMessage = 0x02E0, DarkTitle = 20, TitleColor = 35;
        static readonly Color back = Color.FromArgb(13, 11, 11), title = Color.FromArgb(17, 14, 14);

        readonly Settings settings;
        readonly DacControl dac;
        readonly Action lookAgain;   // at what Windows does not tell by itself
        readonly UiBridge bridge;
        readonly Later refresh;
        readonly SynchronizationContext main = SynchronizationContext.Current;
        CoreWebView2Controller view;
        CoreWebView2Environment environment;
        int dpi = Dpi;
        bool opening, closeOnceOpen;   // WebView2 can't be stopped while it starts: its processes would stay

        /// connect: joins the page in this window to the app.
        public Window(Settings settings, DacControl dac, Action lookAgain, Func<IUiHost, UiBridge> connect)
        {
            this.settings = settings;
            this.dac = dac;
            this.lookAgain = lookAgain;
            Text = Program.Name;
            Icon = Icon.ExtractAssociatedIcon(App.ExePath);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = back;
            bridge = connect(this);
            refresh = new Later(OnRefresh);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // a contrast theme has its own colours
            if (!SystemInformation.HighContrast)
            {
                int dark = 1, color = ColorTranslator.ToWin32(title);
                DwmSetWindowAttribute(Handle, DarkTitle, ref dark, sizeof(int));
                DwmSetWindowAttribute(Handle, TitleColor, ref color, sizeof(int));   // Windows 11
            }
            // the side bar has the icon; the taskbar and Alt+Tab still show both
            var hidden = new CaptionOptions { Which = NoCaption | NoIcon, Mask = NoCaption | NoIcon };
            SetWindowThemeAttribute(Handle, 1, ref hidden, Marshal.SizeOf(hidden));
            dpi = GetDpiForWindow(Handle);
            Point? last = settings.Left == null ? (Point?)null : new Point(settings.Left.Value, settings.Top.Value);
            // where it was, unless that screen is gone
            if (last is Point at && Screen.AllScreens.Any(s => s.WorkingArea.Contains(at.X + Handhold, at.Y + Handhold))) FitTo(Screen.FromPoint(new Point(at.X + Handhold, at.Y + Handhold)), at);
            else FitTo(Screen.FromPoint(Cursor.Position), null);
        }

        /// The size of the page, or as much of it as the screen has room for. at: its corner, or in the middle.
        void FitTo(Screen screen, Point? at, bool dragged = false)
        {
            var room = screen.WorkingArea;
            var frame = new Rect();
            AdjustWindowRectExForDpi(ref frame, (int)GetWindowLongPtr(Handle, -16), false, 0, dpi);
            int frameWidth = frame.Right - frame.Left, frameHeight = frame.Bottom - frame.Top;
            double scale = new[] { dpi / (double)Dpi, (room.Width - frameWidth) / (double)PageWidth, (room.Height - frameHeight) / (double)PageHeight }.Min();
            int width = (int)Math.Round(PageWidth * scale) + frameWidth, height = (int)Math.Round(PageHeight * scale) + frameHeight;
            int x = at?.X ?? room.X + (room.Width - width) / 2, y = at?.Y ?? room.Y + (room.Height - height) / 2;
            if (dragged) SetBounds(x, y, width, height);   // stays under the mouse
            else SetBounds(Math.Max(room.X, Math.Min(x, room.Right - width)), Math.Max(room.Y, Math.Min(y, room.Bottom - height)), width, height);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            opening = true;
            try { await Open(); }
            catch (WebView2RuntimeNotFoundException)
            {
                opening = false;
                if (MessageBox.Show(this, "The window needs Microsoft Edge WebView2, which is missing on this PC. Open its download page?", Program.Name, MessageBoxButtons.OKCancel) == DialogResult.OK)
                    Links.Open(Links.WebView);
                Close();
            }
            catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                opening = false;
                if (IsDisposed) return;   // closed before it was ready
                Log.Write("Window: " + ex);
                MessageBox.Show(this, "Could not open the window: " + ex.Message, Program.Name);
                Close();
            }
        }

        async System.Threading.Tasks.Task Open()
        {
            environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Resources.LocalFolder, "WebView"));
            if (IsDisposed) return;
            var created = await environment.CreateCoreWebView2ControllerAsync(Handle);
            opening = false;
            if (IsDisposed || closeOnceOpen) { created.Close(); Close(); return; }
            view = created;
            view.DefaultBackgroundColor = back;
            view.AllowExternalDrop = false;
            FillWithView();

            var web = view.CoreWebView2;
            var options = web.Settings;
            options.AreDefaultContextMenusEnabled = options.AreDevToolsEnabled = options.IsStatusBarEnabled = options.IsZoomControlEnabled = false;
            options.AreBrowserAcceleratorKeysEnabled = options.IsBuiltInErrorPageEnabled = options.AreHostObjectsAllowed = false;
            options.IsReputationCheckingRequired = false;
            web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            web.WebResourceRequested += (s, a) => a.Response = Answer(a.Request.Uri);
            web.NewWindowRequested += (s, a) => a.Handled = true;
            web.WebMessageReceived += (s, a) =>
            {
                string message = a.WebMessageAsJson;
                main.Post(_ => { if (!IsDisposed) bridge.Receive(message); }, null);   // file dialogs must not open inside this event
            };
            web.ProcessFailed += (s, a) =>
            {
                Log.Write("Window: " + a.ProcessFailedKind);
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited || a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) main.Post(_ => Close(), null);
            };
            web.Navigate(Address + "index.html");
            view.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            dac.WindowOpen = true;
            OnRefresh();
        }

        CoreWebView2WebResourceResponse Answer(string address)
        {
            var file = address.StartsWith(Address) ? Resources.Open("ui." + address.Substring(Address.Length)) : null;
            if (file == null) return environment.CreateWebResourceResponse(null, 404, "Not found", "");
            string type = address.EndsWith(".js") ? "text/javascript" : address.EndsWith(".css") ? "text/css" : address.EndsWith(".woff2") ? "font/woff2" : "text/html";
            return environment.CreateWebResourceResponse(file, 200, "OK", "Content-Type: " + type + "; charset=utf-8");
        }

        void FillWithView()
        {
            if (view == null || ClientSize.Width == 0) return;
            view.Bounds = ClientRectangle;
            view.ZoomFactor = ClientSize.Width / (double)PageWidth / (dpi / (double)Dpi);
        }

        void OnRefresh()
        {
            lookAgain();
            refresh.Start(RefreshMs);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (view == null) return;
            bool visible = WindowState != FormWindowState.Minimized;
            view.IsVisible = visible;
            dac.WindowOpen = bridge.Awake = visible;
            if (visible) { FillWithView(); OnRefresh(); }
            else
            {
                refresh.Stop();
                Hide();   // only the icon in the notification area is left; the page stays as it is
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            view?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == DpiMessage)
            {
                dpi = m.WParam.ToInt32() & 0xFFFF;
                // Windows says where it should go, so that it stays under the mouse while it is dragged to another screen
                var wanted = (Rect)Marshal.PtrToStructure(m.LParam, typeof(Rect));
                FitTo(Screen.FromRectangle(Rectangle.FromLTRB(wanted.Left, wanted.Top, wanted.Right, wanted.Bottom)), new Point(wanted.Left, wanted.Top), true);
                FillWithView();
                return;
            }
            base.WndProc(ref m);
            const int Move = 0x0003;
            if (m.Msg == Move) view?.NotifyParentWindowPositionChanged();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!opening || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
            closeOnceOpen = true;
        }

        /// It can be asked for again before that.
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) closeOnceOpen = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            var place = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            settings.StorePlace(place.Left, place.Top);
            dac.WindowOpen = false;
            refresh.Dispose();
            bridge.Dispose();
            view?.Close();
            view = null;
            environment = null;
            base.OnFormClosed(e);
        }

        // --------------------------------------------------- what the page needs --
        void IUiHost.Post(string json) => view?.CoreWebView2.PostWebMessageAsJson(json);

        string[] IUiHost.OpenFiles(string filter, bool several)
        {
            using (var d = new OpenFileDialog { Filter = filter, Multiselect = several }) return d.ShowDialog(this) == DialogResult.OK ? d.FileNames : new string[0];
        }

        string IUiHost.SaveFile(string name, string filter)
        {
            using (var d = new SaveFileDialog { Filter = filter, FileName = name }) return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
        }

        const int NoCaption = 1, NoIcon = 2;
        [StructLayout(LayoutKind.Sequential)] struct CaptionOptions { public int Which, Mask; }
        [DllImport("uxtheme.dll")] static extern int SetWindowThemeAttribute(IntPtr window, int kind, ref CaptionOptions options, int size);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool AdjustWindowRectExForDpi(ref Rect rect, int style, bool menu, int extended, int dpi);
        [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    }

    /// Files inside the program.
    static class Resources
    {
        /// For what can be made again at any time.
        public static string LocalFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DAC EQ Switcher 3");

        public static Stream Open(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        /// WebView2 comes as two libraries. Both are inside the program so that it stays a single file; Windows can load
        /// one of them only from a real file.
        public static void PrepareWebView()
        {
            const string Library = "Microsoft.Web.WebView2.Core", Loader = "WebView2Loader.dll";
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => new AssemblyName(e.Name).Name == Library ? Assembly.Load(Read(Library + ".dll")) : null;
            Directory.CreateDirectory(LocalFolder);
            string file = Path.Combine(LocalFolder, Loader);
            byte[] wanted = Read(Loader);
            if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(wanted)) File.WriteAllBytes(file, wanted);
            UseLoader();
        }

        /// On its own because it needs the library that is only found from here on.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void UseLoader() => CoreWebView2Environment.SetLoaderDllFolderPath(LocalFolder);

        static byte[] Read(string name)
        {
            using (var from = Open(name))
            using (var to = new MemoryStream())
            {
                from.CopyTo(to);
                return to.ToArray();
            }
        }
    }
}
