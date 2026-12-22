using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoodooClick
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--self-test") return Tests.Run();
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--ui-test") {
                using (var window = new MainWindow()) {
                    window.ShowInTaskbar = false;
                    window.StartPosition = FormStartPosition.Manual;
                    window.Location = new Point(-32000, -32000);
                    window.Show();
                    Application.DoEvents();
                    window.PerformLayout();
                    using (var bmp = new Bitmap(window.Width, window.Height)) {
                        window.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                        bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-preview.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                return 0;
            }
            using (var mutex = new Mutex(true, @"Local\VoodooClick-v01", out boolDummy)) {
                if (!boolDummy) { MessageBox.Show("VoodooClick is already running.", "VoodooClick"); return 1; }
                Application.Run(new MainWindow());
            }
            return 0;
        }
        static bool boolDummy;
    }

    internal sealed class RunOptions
    {
        public int Rate, DelaySeconds, DurationSeconds, Count, Button;
        public bool Double, Fixed;
        public Point Position;
        public int Mode; // 0 unlimited, 1 duration, 2 count
    }

    internal sealed class Engine
    {
        readonly RunOptions options;
        readonly Func<RunOptions, bool> send;
        readonly ManualResetEvent cancel = new ManualResetEvent(false);
        readonly Stopwatch elapsed = new Stopwatch();
        readonly Stopwatch countdown = new Stopwatch();
        Thread worker;
        int total, phase; // 0 ready, 1 countdown, 2 running, 3 finished
        string result = "Ready";
        public int Total { get { return Interlocked.CompareExchange(ref total, 0, 0); } }
        public int Phase { get { return Interlocked.CompareExchange(ref phase, 0, 0); } }
        public double Seconds { get { return elapsed.Elapsed.TotalSeconds; } }
        public double RemainingDelay { get { return Math.Max(0, options.DelaySeconds - countdown.Elapsed.TotalSeconds); } }
        public string Result { get { return result; } }
        public Engine(RunOptions opts, Func<RunOptions, bool> sink) { options = opts; send = sink; }
        public void Start()
        {
            countdown.Start();
            Interlocked.Exchange(ref phase, 1);
            worker = new Thread(Run); worker.IsBackground = true; worker.Start();
        }
        public void Stop()
        {
            cancel.Set();
            if (worker != null && worker != Thread.CurrentThread) worker.Join();
        }
        public void Dispose() { Stop(); cancel.Dispose(); }
        void Run()
        {
            bool highResolution = false;
            try
            {
                if (cancel.WaitOne(options.DelaySeconds * 1000)) { result = "Stopped"; return; }
                highResolution = Native.timeBeginPeriod(1) == 0;
                elapsed.Start();
                Interlocked.Exchange(ref phase, 2);
                double interval = 1.0 / options.Rate;
                double next = 0;
                while (!cancel.WaitOne(0))
                {
                    double now = elapsed.Elapsed.TotalSeconds;
                    if (options.Mode == 1 && now >= options.DurationSeconds) { result = "Time limit reached"; return; }
                    if (options.Mode == 2 && Total >= options.Count) { result = "Click limit reached"; return; }
                    if (now < next)
                    {
                        double wait = next - now;
                        if (options.Mode == 1) wait = Math.Min(wait, options.DurationSeconds - now);
                        // Wait interruptibly; never send a burst to catch up after a scheduling delay.
                        if (wait > 0.002) cancel.WaitOne(Math.Max(1, (int)(wait * 1000) - 1));
                        else Thread.Sleep(0);
                        continue;
                    }
                    if (cancel.WaitOne(0)) break;
                    if (!send(options)) { result = "Input was blocked or failed"; return; }
                    Interlocked.Increment(ref total);
                    // Preserve cadence, skipping missed slots rather than sending bursts.
                    double after = elapsed.Elapsed.TotalSeconds;
                    next += interval;
                    if (next <= after) next = after + interval;
                }
                result = "Stopped";
            }
            catch (Exception ex) { result = "Error: " + ex.Message; }
            finally { if (highResolution) Native.timeEndPeriod(1); elapsed.Stop(); countdown.Stop(); Interlocked.Exchange(ref phase, 3); }
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, flags, time;
            public UIntPtr extraInfo;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT
        {
            public uint type;
            public MOUSEINPUT mouse;
        }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("winmm.dll")] internal static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] internal static extern uint timeEndPeriod(uint period);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        static INPUT Mouse(uint flags) { return new INPUT { type = 0, mouse = new MOUSEINPUT { flags = flags } }; }
        internal static bool Click(RunOptions o)
        {
            if (o.Fixed && !SetCursorPos(o.Position.X, o.Position.Y)) return false;
            uint down = o.Button == 1 ? 0x0008u : o.Button == 2 ? 0x0020u : 0x0002u;
            uint up = down << 1;
            INPUT[] inputs = o.Double ? new[] { Mouse(down), Mouse(up), Mouse(down), Mouse(up) } : new[] { Mouse(down), Mouse(up) };
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent != (uint)inputs.Length)
            {
                // Best effort release if Windows accepted only a mouse-down.
                if (sent % 2 == 1) SendInput(1, new[] { Mouse(up) }, Marshal.SizeOf(typeof(INPUT)));
                return false;
            }
            return true;
        }
    }

    internal sealed class MainWindow : Form
    {
        static readonly Color Bg = Color.FromArgb(19, 23, 30), PanelBg = Color.FromArgb(29, 35, 44),
            Ink = Color.FromArgb(238, 242, 248), Muted = Color.FromArgb(158, 173, 190),
            Accent = Color.FromArgb(103, 230, 178), Border = Color.FromArgb(58, 69, 83);
        readonly NumericUpDown rate = Number(1, 100, 10), duration = Number(1, 86400, 60), count = Number(1, 10000000, 500), delay = Number(0, 10, 3);
        readonly ComboBox button = Choice("Left", "Right", "Middle"), clickType = Choice("Single", "Double"),
            mode = Choice("Unlimited", "Time limit", "Click limit"), location = Choice("Follow cursor", "Fixed position");
        readonly Label rateHint = Caption(""), limitHint = Caption(""), positionHint = Caption("No position captured"), status = Caption("Ready"),
            hotkeyStatus = Caption(""), total = Metric("0"), elapsed = Metric("00:00.0");
        readonly Button capture = Action("Capture in 3s"), start = Action("Start   F6"), stop = Action("Stop   F8");
        System.Windows.Forms.Timer ui = new System.Windows.Forms.Timer(), captureTimer = new System.Windows.Forms.Timer();
        Engine engine;
        Point fixedPoint;
        bool hasPosition, hotkeysOk, closing;
        int captureLeft;
        Control durationRow, countRow;
        public MainWindow()
        {
            Text = "VoodooClick  |  v0.1";
            Font = new Font("Segoe UI", 10f);
            ForeColor = Ink; BackColor = Bg;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 680);
            MinimumSize = new Size(510, 695);
            AutoScaleMode = AutoScaleMode.Dpi;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Bg, ColumnCount = 1, RowCount = 5, Padding = new Padding(20, 14, 20, 14) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 83));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            Controls.Add(root);
            var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 47)); heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            var brand = new Label { Text = "VoodooClick", ForeColor = Ink, Font = new Font("Segoe UI Semibold", 22), AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0) };
            heading.Controls.Add(brand, 0, 0);
            var version = Caption("v0.1"); version.ForeColor = Accent; version.TextAlign = ContentAlignment.MiddleRight; version.Dock = DockStyle.Fill;
            heading.Controls.Add(version, 1, 0);
            heading.Controls.Add(Caption("Windows mouse automation"), 0, 1);
            root.Controls.Add(heading, 0, 0);
            var settings = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = PanelBg, Padding = new Padding(14, 8, 14, 8), ColumnCount = 2, RowCount = 10, Margin = new Padding(0,0,0,10) };
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46)); settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            for (int i=0;i<10;i++) settings.RowStyles.Add(new RowStyle(SizeType.Percent, 10));
            root.Controls.Add(settings, 0, 1);
            AddRow(settings, 0, "Clicks / second", rate);
            AddRow(settings, 1, "", rateHint);
            AddRow(settings, 2, "Mouse button", button);
            AddRow(settings, 3, "Click type", clickType);
            AddRow(settings, 4, "Run duration", mode);
            var limits = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            durationRow = Field("Seconds", duration); countRow = Field("Actions", count);
            limits.Controls.Add(durationRow); limits.Controls.Add(countRow);
            limits.Controls.Add(limitHint); limitHint.Dock = DockStyle.Fill; limitHint.TextAlign = ContentAlignment.MiddleLeft;
            settings.Controls.Add(limits, 1, 5);
            var limitLabel = Caption("Limit"); limitLabel.Dock = DockStyle.Fill; limitLabel.TextAlign = ContentAlignment.MiddleLeft; settings.Controls.Add(limitLabel, 0, 5);
            AddRow(settings, 6, "Cursor behavior", location);
            var captureBox = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            captureBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); captureBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            captureBox.Controls.Add(positionHint, 0, 0); captureBox.Controls.Add(capture, 1, 0);
            AddRow(settings, 7, "Fixed target  (F7)", captureBox);
            AddRow(settings, 8, "Start delay (seconds)", delay);
            var safety = Caption("F8 stops immediately. Set a delay to move your cursor.");
            safety.Dock = DockStyle.Fill; safety.TextAlign = ContentAlignment.MiddleLeft;
            settings.Controls.Add(safety, 0, 9); settings.SetColumnSpan(safety, 2);
            var stats = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = PanelBg, ColumnCount = 2, RowCount = 2, Padding = new Padding(14,6,14,6), Margin = new Padding(0,0,0,10) };
            stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            stats.RowStyles.Add(new RowStyle(SizeType.Absolute, 23)); stats.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            stats.Controls.Add(Caption("Completed actions"),0,0); stats.Controls.Add(Caption("Elapsed"),1,0);
            stats.Controls.Add(total,0,1); stats.Controls.Add(elapsed,1,1);
            root.Controls.Add(stats,0,2);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            start.BackColor = Accent; start.ForeColor = Bg; start.FlatAppearance.BorderSize = 0;
            stop.BackColor = Color.FromArgb(87, 35, 45); stop.ForeColor = Color.FromArgb(255, 200, 205);
            actions.Controls.Add(start,0,0); actions.Controls.Add(stop,1,0);
            status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
            actions.Controls.Add(status,0,1); actions.SetColumnSpan(status,2);
            root.Controls.Add(actions,0,3);
            hotkeyStatus.Dock = DockStyle.Fill; hotkeyStatus.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(hotkeyStatus,0,4);
            rate.ValueChanged += delegate { UpdateOptions(); };
            clickType.SelectedIndexChanged += delegate { UpdateOptions(); };
            mode.SelectedIndexChanged += delegate { UpdateOptions(); };
            location.SelectedIndexChanged += delegate { UpdateOptions(); };
            capture.Click += delegate { BeginCapture(); };
            start.Click += delegate { Toggle(); }; stop.Click += delegate { StopRun(); };
            ui.Interval = 50; ui.Tick += delegate { RefreshRun(); };
            captureTimer.Interval = 1000; captureTimer.Tick += delegate {
                captureLeft--; if (captureLeft <= 0) { captureTimer.Stop(); CapturePoint(); }
                else capture.Text = "In " + captureLeft + "s";
            };
            LoadPreferences();
            UpdateOptions(); SetRunning(false); ui.Start();
            SystemEvents.SessionSwitch += SessionChanged;
        }
        static NumericUpDown Number(int min, int max, int val)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = val, BackColor = Bg, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, ThousandsSeparator = true, TextAlign = HorizontalAlignment.Right, Dock = DockStyle.Fill, Margin = new Padding(0,4,0,0) };
        }
        static ComboBox Choice(params string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Ink, Dock = DockStyle.Fill, Margin = new Padding(0,4,0,0) };
            c.Items.AddRange(items); c.SelectedIndex = 0; return c;
        }
        static Label Caption(string s) { return new Label { Text = s, ForeColor = Muted, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0), Font = new Font("Segoe UI", 9f) }; }
        static Label Metric(string s) { return new Label { Text = s, ForeColor = Ink, Dock = DockStyle.Fill, Font = new Font("Segoe UI Semibold", 20f), Margin = new Padding(0), TextAlign = ContentAlignment.MiddleLeft }; }
        static Button Action(string s) { var b = new Button { Text = s, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Ink, Margin = new Padding(1), UseVisualStyleBackColor = false, Cursor = Cursors.Hand }; b.FlatAppearance.BorderColor = Border; return b; }
        static Control Field(string unit, Control c)
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65)); p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            p.Controls.Add(c,0,0); var l = Caption(unit); l.Padding = new Padding(6,0,0,0); p.Controls.Add(l,1,0); return p;
        }
        static void AddRow(TableLayoutPanel p,int row,string label,Control value)
        {
            var l = new Label { Text = label, ForeColor = Ink, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0) };
            value.Dock = DockStyle.Fill; p.Controls.Add(l,0,row); p.Controls.Add(value,1,row);
        }
        void UpdateOptions()
        {
            rateHint.Text = String.Format("{0:0.##} ms per {1}", 1000m/rate.Value, clickType.SelectedIndex == 1 ? "pair" : "click");
            durationRow.Visible = mode.SelectedIndex == 1; countRow.Visible = mode.SelectedIndex == 2;
            if (durationRow.Visible) durationRow.BringToFront();
            if (countRow.Visible) countRow.BringToFront();
            limitHint.Visible = mode.SelectedIndex == 0; limitHint.Text = "Until manually stopped";
            positionHint.Text = hasPosition ? fixedPoint.X + ", " + fixedPoint.Y : "Not set";
            capture.Enabled = location.SelectedIndex == 1 && engine == null && !captureTimer.Enabled;
        }
        void BeginCapture()
        {
            if (engine != null || location.SelectedIndex != 1) return;
            captureLeft = 3; capture.Text = "In 3s"; capture.Enabled = false; captureTimer.Start();
            status.Text = "Move your cursor to the target";
            start.Enabled = false; stop.Enabled = true;
        }
        void CapturePoint()
        {
            if (engine != null) return;
            captureTimer.Stop(); capture.Text = "Capture in 3s";
            location.SelectedIndex = 1; fixedPoint = Cursor.Position; hasPosition = true;
            status.Text = "Fixed position saved"; UpdateOptions(); SetRunning(false);
        }
        void SetRunning(bool active)
        {
            foreach (Control c in new Control[] { rate, duration, count, delay, button, clickType, mode, location }) c.Enabled = !active;
            capture.Enabled = !active && location.SelectedIndex == 1 && !captureTimer.Enabled;
            start.Enabled = !active && hotkeysOk && !captureTimer.Enabled; stop.Enabled = active || captureTimer.Enabled;
        }
        void Toggle()
        {
            if (engine != null) { StopRun(); return; }
            if (!hotkeysOk || captureTimer.Enabled) return;
            if (location.SelectedIndex == 1 && !hasPosition) { status.Text = "Capture a fixed position with F7 first."; return; }
            var opts = new RunOptions { Rate = (int)rate.Value, DelaySeconds = (int)delay.Value,
                DurationSeconds = (int)duration.Value, Count = (int)count.Value, Button = button.SelectedIndex,
                Double = clickType.SelectedIndex == 1, Fixed = location.SelectedIndex == 1, Position = fixedPoint, Mode = mode.SelectedIndex };
            SavePreferences();
            total.Text = "0"; elapsed.Text = "00:00.0";
            engine = new Engine(opts, Native.Click); SetRunning(true); engine.Start(); RefreshRun();
        }
        void StopRun()
        {
            if (captureTimer.Enabled) { captureTimer.Stop(); capture.Text = "Capture in 3s"; status.Text = "Capture cancelled"; }
            if (engine != null) { engine.Stop(); RefreshRun(); }
            else SetRunning(false);
        }
        void RefreshRun()
        {
            if (engine == null) return;
            total.Text = engine.Total.ToString("N0");
            var t = TimeSpan.FromSeconds(engine.Seconds);
            elapsed.Text = String.Format("{0:00}:{1:00}.{2}", (int)t.TotalMinutes, t.Seconds, t.Milliseconds / 100);
            if (engine.Phase == 1) { status.Text = "Starting in " + Math.Ceiling(engine.RemainingDelay) + "s   |   F8 to cancel"; status.ForeColor = Accent; }
            else if (engine.Phase == 2) { status.Text = "Clicking   |   F6 / F8 to stop"; status.ForeColor = Accent; }
            else if (engine.Phase == 3)
            {
                status.Text = engine.Result; status.ForeColor = Muted;
                engine.Dispose(); engine = null; SetRunning(false);
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            bool a = Native.RegisterHotKey(Handle, 1, 0x4000, (uint)Keys.F6);
            bool b = Native.RegisterHotKey(Handle, 2, 0x4000, (uint)Keys.F8);
            bool c = Native.RegisterHotKey(Handle, 3, 0x4000, (uint)Keys.F7);
            hotkeysOk = a && b;
            hotkeyStatus.Text = hotkeysOk ? "F6  Start / stop    •    F8  Emergency stop" + (c ? "    •    F7  Capture" : "    •    F7 unavailable") : "F6/F8 unavailable. Close conflicting apps and restart.";
            SetRunning(false);
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (IsHandleCreated) { Native.UnregisterHotKey(Handle, 1); Native.UnregisterHotKey(Handle, 2); Native.UnregisterHotKey(Handle, 3); }
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                int id = m.WParam.ToInt32();
                if (id == 1) Toggle(); else if (id == 2) StopRun(); else if (id == 3 && engine == null) CapturePoint();
                return;
            }
            base.WndProc(ref m);
        }
        void SessionChanged(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionLogoff || e.Reason == SessionSwitchReason.RemoteDisconnect || e.Reason == SessionSwitchReason.ConsoleDisconnect)
                try { if (!closing && IsHandleCreated) BeginInvoke(new Action(StopRun)); } catch (InvalidOperationException) { }
        }
        string PrefPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoodooClick", "settings.txt"); } }
        void LoadPreferences()
        {
            try {
                string[] p = File.ReadAllLines(PrefPath);
                if (p.Length != 7) return;
                rate.Value = Clamp(Int32.Parse(p[0]), 1, 100);
                button.SelectedIndex = Clamp(Int32.Parse(p[1]),0,2);
                clickType.SelectedIndex = Clamp(Int32.Parse(p[2]),0,1);
                mode.SelectedIndex = Clamp(Int32.Parse(p[3]),0,2);
                duration.Value = Clamp(Int32.Parse(p[4]),1,86400);
                count.Value = Clamp(Int32.Parse(p[5]),1,10000000);
                delay.Value = Clamp(Int32.Parse(p[6]),0,10);
            } catch { }
        }
        static int Clamp(int value, int min, int max) { return Math.Max(min,Math.Min(max,value)); }
        void SavePreferences()
        {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(PrefPath));
                File.WriteAllLines(PrefPath, new[] { rate.Value.ToString(), button.SelectedIndex.ToString(), clickType.SelectedIndex.ToString(), mode.SelectedIndex.ToString(), duration.Value.ToString(), count.Value.ToString(), delay.Value.ToString() });
            } catch { }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { SystemEvents.SessionSwitch -= SessionChanged; if (engine != null) { engine.Dispose(); engine = null; } ui.Dispose(); captureTimer.Dispose(); }
            base.Dispose(disposing);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true; StopRun(); SavePreferences(); ui.Stop(); captureTimer.Stop(); SystemEvents.SessionSwitch -= SessionChanged;
            base.OnFormClosing(e);
        }
    }

    internal static class Tests
    {
        static void Check(bool ok, string name, StreamWriter report)
        {
            report.WriteLine((ok ? "PASS " : "FAIL ") + name); report.Flush();
            if (!ok) throw new Exception(name);
        }
        internal static int Run()
        {
            using (var log = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt")))
            {
                try
                {
                    Check(Marshal.SizeOf(typeof(Native.INPUT)) == (IntPtr.Size == 8 ? 40 : 28), "Win32 INPUT layout", log);
                    int n = 0; var a = new Engine(new RunOptions { Rate=20, Mode=2, Count=5 }, delegate { Interlocked.Increment(ref n); return true; });
                    a.Start(); Wait(a,3000); Check(a.Total==5 && n==5 && a.Result=="Click limit reached", "Exact click-count limit",log); a.Dispose();
                    var b = new Engine(new RunOptions { Rate=10, Mode=1, DurationSeconds=1 }, delegate { return true; });
                    b.Start(); Wait(b,3000); Check(b.Result=="Time limit reached" && b.Total>=8 && b.Total<=10 && b.Seconds>=1 && b.Seconds<1.5,"Time limit and approximate cadence",log); b.Dispose();
                    var c = new Engine(new RunOptions { Rate=30, Mode=0 }, delegate { return true; });
                    c.Start(); Thread.Sleep(250); c.Stop(); int before=c.Total; Thread.Sleep(100); Check(before>0 && c.Total==before && c.Result=="Stopped","Unlimited mode and cancellation",log); c.Dispose();
                    var d = new Engine(new RunOptions { Rate=10, DelaySeconds=3 }, delegate { return true; });
                    d.Start(); Thread.Sleep(50); d.Stop(); Check(d.Total==0 && d.Result=="Stopped","Cancel start countdown",log); d.Dispose();
                    var f = new Engine(new RunOptions { Rate=10 }, delegate { return false; }); f.Start(); Wait(f,1000);
                    Check(f.Total==0 && f.Result.Contains("failed"),"Input failure stops run",log); f.Dispose();
                    log.WriteLine("All engine tests passed; no real mouse input was generated."); return 0;
                } catch (Exception ex) { log.WriteLine(ex); return 1; }
            }
        }
        static void Wait(Engine e,int timeout)
        {
            Stopwatch watch=Stopwatch.StartNew(); while(e.Phase!=3 && watch.ElapsedMilliseconds<timeout) Thread.Sleep(5);
            if(e.Phase!=3) { e.Dispose(); throw new Exception("Engine timeout"); }
        }
    }
}



