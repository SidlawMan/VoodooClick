using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
[assembly:System.Reflection.AssemblyVersion("1.0.1.0")]
[assembly:System.Reflection.AssemblyProduct("VoodooClick")]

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
                using (var window = new MainWindow(true)) {
                    window.ShowInTaskbar = false;
                    window.StartPosition = FormStartPosition.Manual;
                    window.Location = new Point(-32000, -32000);
                    window.Show();
                    Application.DoEvents();
                    window.PerformLayout(); try {window.Verify(); File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-test.txt"),"PASS 600 seconds to 10 minutes, mixed units, 24-hour boundary, zero-time rejection, count / unlimited / timed simulation, capture cancellation. PASS 100 redraws, 10 minimize/restore cycles and offscreen band/corner pixel checks. No real mouse input or global hotkeys used.");} catch(Exception err){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-error.txt"),err.ToString());return 1;}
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
                    if (!send(options)) { result = "Input blocked or failed"; return; }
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
        static readonly Color Ink=VoodooStyle.Ink, Muted=VoodooStyle.Cream, Accent=Color.LightGoldenrodYellow;
        readonly NumericUpDown rate=Number(1,100,10), minutes=Number(0,1440,1), seconds=new SecondsField(),
            count=Number(1,10000000,500),delay=Number(0,10,3);
        readonly ComboBox button=Choice("Left","Right","Middle"), clickType=Choice("Single","Double"),
            mode=Choice("Unlimited","Time limit","Click limit"),location=Choice("Follow cursor","Fixed position");
        readonly Label rateHint=Caption(""),limitHint=Caption("Until manually stopped"),positionHint=Caption("Not set"),
            status=Caption("Ready"),hotkeyStatus=Caption(""),total=Caption("0"),elapsed=Caption("00:00.0"),
            limitLabel=Caption("Limit"),minLabel=Caption("min"),secLabel=Caption("sec");
        readonly Button capture=new EnamelButton("Capture in 3s","FFFAE2","ECD9B7","B3966A"),
            start=new EnamelButton("Start   F6","BCC335","687309","313A03"),
            stop=new EnamelButton("Stop   F8","F09037","A54515","591401");
        readonly System.Windows.Forms.Timer ui=new System.Windows.Forms.Timer(), captureTimer=new System.Windows.Forms.Timer();
        Engine engine;
        Point fixedPoint;
        bool hasPosition,hotkeysOk,closing;
        int captureLeft;
        readonly bool testing;
        int simulated;
        int Duration {get{return (int)(minutes.Value*60+seconds.Value);}set{minutes.Value=value/60;seconds.Value=value%60;}}
        sealed class SecondsField : NumericUpDown {
            public SecondsField(){Maximum=59;BackColor=VoodooStyle.Field;ForeColor=Ink;BorderStyle=BorderStyle.FixedSingle;UpdateEditText();}
            protected override void UpdateEditText(){Text=Value.ToString("00");}
        }
        static NumericUpDown Number(int min,int max,int val){
            return new NumericUpDown{Minimum=min,Maximum=max,Value=val,BackColor=VoodooStyle.Field,ForeColor=Ink,BorderStyle=BorderStyle.FixedSingle};
        }
        static ComboBox Choice(params string[] items){
            var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=VoodooStyle.Field,ForeColor=Ink};
            c.Items.AddRange(items);c.SelectedIndex=0;return c;
        }
        static Label Caption(string t){return new Label{Text=t,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,ForeColor=Ink};}
        void Put(Control c,int x,int y,int w,int h,float size=16,bool bold=false){
            c.Font=VoodooStyle.Type(size,bold);c.SetBounds(x,y,w,h);Controls.Add(c);
            if(c is NumericUpDown || c is ComboBox)c.Top=y+(h-c.Height)/2;
        }
        public MainWindow(bool test=false){
            testing=test;SuspendLayout();DoubleBuffered=true;Text="VoodooClick v1.0.1";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(540,546);BackColor=VoodooStyle.Paper;ForeColor=Ink;
            var art=new PictureBox{SizeMode=PictureBoxSizeMode.StretchImage};
            using(var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("Banner.png"))
            using(var img=Image.FromStream(stream))art.Image=new Bitmap(img);
            art.Paint+=delegate(object sender,PaintEventArgs e){
                using(var f=VoodooStyle.Type(16,true))TextRenderer.DrawText(e.Graphics,"v1.0.1",f,new Rectangle(art.Width*85/100,0,art.Width*15/100,art.Height),Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            };
            Put(art,0,0,540,40);
            string[] names={"Clicks per second","Mouse button","Click type","Run duration","Limit","Cursor behavior","Fixed target (F7)","Start delay"};
            var fields=new Control[]{rate,button,clickType,mode,minutes,location,positionHint,delay};
            for(int i=0;i<8;i++){
                int y=56+i*42;
                var label=i==4?limitLabel:Caption(names[i]);Put(label,24,y,200,32,16,true);
                fields[i].AccessibleName=names[i];Put(fields[i],227,y,i==0||i==4||i==7?86:i==6?163:288,32,i==6?15:16);
            }
            Put(rateHint,329,56,200,32,14);Put(minLabel,319,224,50,32,15);
            Put(seconds,375,224,84,32);Put(secLabel,468,224,55,32,15);
            Put(count,227,224,165,32);Put(limitHint,227,224,300,32,15);
            minutes.AccessibleName="Minutes";seconds.AccessibleName="Seconds";count.AccessibleName="Number of actions";
            Put(capture,391,308,124,32,14,true);Put(Caption("sec"),320,350,50,32,15);
            var stats=Caption("Completed actions");var time=Caption("Elapsed");
            Put(stats,24,396,158,56,14,true);Put(total,184,396,112,56,20);
            Put(time,299,396,78,56,14,true);Put(elapsed,377,396,161,56,22);
            foreach(Control c in new Control[]{stats,time,total,elapsed})c.BackColor=VoodooStyle.Stats;
            Put(start,22,465,241,46,19,true);Put(stop,277,465,241,46,19,true);
            Put(status,16,514,209,29,13,true);Put(hotkeyStatus,225,514,306,29,12);
            foreach(Control c in new Control[]{start,stop,status,hotkeyStatus}){c.BackColor=VoodooStyle.Espresso;c.ForeColor=Muted;}
            // Dock the footer first (last in z-order), then the stats strip above it.
            MountBand(statsBand,396,56,VoodooStyle.Stats,stats,time,total,elapsed);
            MountBand(footer,452,94,VoodooStyle.Espresso,start,stop,status,hotkeyStatus);
            var tip=new ToolTip();status.TextChanged+=delegate{tip.SetToolTip(status,status.Text);};
            rate.ValueChanged+=delegate{UpdateOptions();};clickType.SelectedIndexChanged+=delegate{UpdateOptions();};
            mode.SelectedIndexChanged+=delegate{UpdateOptions();};location.SelectedIndexChanged+=delegate{UpdateOptions();};
            minutes.ValueChanged+=delegate{seconds.Maximum=minutes.Value==1440?0:59;};
            capture.Click+=delegate{BeginCapture();};start.Click+=delegate{Toggle();};stop.Click+=delegate{StopRun();};
            ui.Interval=50;ui.Tick+=delegate{RefreshRun();};
            captureTimer.Interval=1000;captureTimer.Tick+=delegate{
                if(--captureLeft<=0)CapturePoint();else capture.Text="In "+captureLeft+"s";
            };
            if(!testing)LoadPreferences();
            UpdateOptions();SetRunning(false);ui.Start();SystemEvents.SessionSwitch+=SessionChanged;
            ResumeLayout(true);
        }
        readonly Panel statsBand=new SolidBand(), footer=new SolidBand();
        void MountBand(Panel band,int top,int height,Color color,params Control[] children){
            band.SuspendLayout();
            band.BackColor=color;
            band.SetBounds(0,top,540,height);
            band.Dock=DockStyle.Bottom;
            foreach(var child in children){
                int y=child.Top-top;
                band.Controls.Add(child);
                child.Top=y;
            }
            Controls.Add(band);
            band.ResumeLayout(false);
        }
        void CheckBand(Panel band){
            using(var bmp=new Bitmap(band.Width,band.Height)){
                band.DrawToBitmap(bmp,band.ClientRectangle);
                for(int y=0;y<band.Height;y+=3)
                    for(int x=0;x<band.Width;x+=3){
                        bool covered=false;
                        foreach(Control c in band.Controls)if(c.Bounds.Contains(x,y)){covered=true;break;}
                        if(!covered && bmp.GetPixel(x,y).ToArgb()!=band.BackColor.ToArgb())
                            throw new Exception("Background mismatch at "+x+", "+y);
                    }
                if(band==footer)foreach(Button button in new[]{start,stop}){
                    if(bmp.GetPixel(button.Left,button.Top).ToArgb()!=band.BackColor.ToArgb())
                        throw new Exception("Button corner mismatch");
                }
            }
        }
        void CheckRepaints(){
            if(!testing)throw new InvalidOperationException();
            mode.SelectedIndex=0;delay.Value=0;Toggle();
            for(int i=0;i<100;i++){
                if(i%10==0){
                    WindowState=FormWindowState.Minimized;Application.DoEvents();
                    if(WindowState!=FormWindowState.Minimized)throw new Exception("Minimize failed");
                    WindowState=FormWindowState.Normal;Application.DoEvents();
                    if(WindowState!=FormWindowState.Normal)throw new Exception("Restore failed");
                }
                RefreshRun();
                footer.Invalidate(new Rectangle((i*23)%footer.Width,0,95,footer.Height),true);
                footer.Update();Application.DoEvents();
                if(footer.Bottom!=ClientSize.Height || statsBand.Bottom!=footer.Top || footer.Width!=ClientSize.Width)
                    throw new Exception("Band alignment failed");
                CheckBand(footer);CheckBand(statsBand);
            }
            StopRun();CheckBand(footer);CheckBand(statsBand);
        }
        void UpdateOptions(){
            rateHint.Text=String.Format("{0:0.##} ms per {1}",1000m/rate.Value,clickType.SelectedIndex==1?"pair":"click");
            minutes.Visible=seconds.Visible=minLabel.Visible=secLabel.Visible=mode.SelectedIndex==1;
            count.Visible=mode.SelectedIndex==2;limitHint.Visible=mode.SelectedIndex==0;
            limitLabel.Text=mode.SelectedIndex==1?"Time limit":mode.SelectedIndex==2?"Actions":"Limit";
            positionHint.Text=hasPosition?fixedPoint.X+", "+fixedPoint.Y:"Not set";
            capture.Enabled=location.SelectedIndex==1&&engine==null&&!captureTimer.Enabled;
        }
        internal void Verify(){
            mode.SelectedIndex=1;Duration=600;
            if(minutes.Value!=10||seconds.Value!=0||!minutes.Visible||count.Visible)throw new Exception("600 second migration");
            minutes.Value=2;seconds.Value=35;if(Duration!=155)throw new Exception("Minutes and seconds");
            minutes.Value=1440;if(Duration!=86400)throw new Exception("Day limit");
            hotkeysOk=true;SetRunning(false);Duration=0;Toggle();if(engine!=null)throw new Exception("Zero time");
            mode.SelectedIndex=2;count.Value=3;delay.Value=0;rate.Value=20;
            if(!count.Visible||seconds.Visible)throw new Exception("Count controls");
            Toggle();Thread.Sleep(550);RefreshRun();
            if(engine!=null||simulated!=3||total.Text!="3")throw new Exception("Count test");
            mode.SelectedIndex=0;if(!limitHint.Visible||count.Visible)throw new Exception("Unlimited controls");
            Toggle();Thread.Sleep(90);StopRun();if(engine!=null||simulated<=3)throw new Exception("Unlimited stop");
            mode.SelectedIndex=1;Duration=1;Toggle();Thread.Sleep(1250);RefreshRun();
            if(engine!=null||status.Text!="Time limit reached")throw new Exception("Timed stop");
            location.SelectedIndex=1;BeginCapture();StopRun();if(captureTimer.Enabled)throw new Exception("Capture cancel");
            CheckRepaints();location.SelectedIndex=0;mode.SelectedIndex=1;Duration=600;rate.Value=10;delay.Value=3;
            status.Text="Ready";total.Text="0";elapsed.Text="00:00.0";hotkeyStatus.Text="F6 Start / stop    F7 Capture    F8 Emergency stop";
        }
        void BeginCapture()
        {
            if (engine != null || location.SelectedIndex != 1) return; location.Enabled=false;
            captureLeft = 3; capture.Text = "In 3s"; capture.Enabled = false; captureTimer.Start();
            status.Text = "Move your cursor to the target";
            start.Enabled = false; stop.Enabled = true;
        }
        void CapturePoint()
        {
            if (engine != null) return;
            captureTimer.Stop(); location.Enabled=true; capture.Text = "Capture in 3s";
            location.SelectedIndex = 1; fixedPoint = Cursor.Position; hasPosition = true;
            status.Text = "Fixed position saved"; UpdateOptions(); SetRunning(false);
        }
        void SetRunning(bool active)
        {
            foreach (Control c in new Control[] { rate, minutes, seconds, count, delay, button, clickType, mode, location }) c.Enabled = !active;
            capture.Enabled = !active && location.SelectedIndex == 1 && !captureTimer.Enabled;
            start.Enabled = !active && hotkeysOk && !captureTimer.Enabled; stop.Enabled = active || captureTimer.Enabled;
        }
        void Toggle()
        {
            if (engine != null) { StopRun(); return; }
            if (!hotkeysOk || captureTimer.Enabled) return;
            if (location.SelectedIndex == 1 && !hasPosition) { status.Text = "Capture a position first"; return; }
            if(mode.SelectedIndex==1 && Duration==0){status.Text="Enter a time above zero";return;}
            var opts = new RunOptions { Rate = (int)rate.Value, DelaySeconds = (int)delay.Value,
                DurationSeconds = Duration, Count = (int)count.Value, Button = button.SelectedIndex,
                Double = clickType.SelectedIndex == 1, Fixed = location.SelectedIndex == 1, Position = fixedPoint, Mode = mode.SelectedIndex };
            SavePreferences();
            total.Text = "0"; elapsed.Text = "00:00.0";
            engine = new Engine(opts, testing ? new Func<RunOptions,bool>(delegate { Interlocked.Increment(ref simulated);return true; }) : Native.Click); SetRunning(true); engine.Start(); RefreshRun();
        }
        void StopRun()
        {
            if (captureTimer.Enabled) { captureTimer.Stop(); location.Enabled=true; capture.Text = "Capture in 3s"; status.Text = "Capture cancelled"; }
            if (engine != null) { engine.Stop(); RefreshRun(); }
            else SetRunning(false);
        }
        void RefreshRun()
        {
            if (engine == null) return;
            total.Text = engine.Total.ToString("N0");
            var t = TimeSpan.FromSeconds(engine.Seconds);
            elapsed.Text = String.Format("{0:00}:{1:00}.{2}", (int)t.TotalMinutes, t.Seconds, t.Milliseconds / 100);
            if (engine.Phase == 1) { status.Text = "Starting in " + Math.Ceiling(engine.RemainingDelay) + "s"; status.ForeColor = Accent; }
            else if (engine.Phase == 2) { status.Text = "Clicking"; status.ForeColor = Accent; }
            else if (engine.Phase == 3)
            {
                status.Text = engine.Result; status.ForeColor = Muted;
                engine.Dispose(); engine = null; SetRunning(false);
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if(testing)return;
            bool a = Native.RegisterHotKey(Handle, 1, 0x4000, (uint)Keys.F6);
            bool b = Native.RegisterHotKey(Handle, 2, 0x4000, (uint)Keys.F8);
            bool c = Native.RegisterHotKey(Handle, 3, 0x4000, (uint)Keys.F7);
            hotkeysOk = a && b;
            hotkeyStatus.Text = hotkeysOk ? "F6 Start / stop    "+(c?"F7 Capture":"F7 busy")+"    F8 Emergency stop" : "F6/F8 busy. Close conflicting apps and restart.";
            SetRunning(false);
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (!testing && IsHandleCreated) { Native.UnregisterHotKey(Handle, 1); Native.UnregisterHotKey(Handle, 2); Native.UnregisterHotKey(Handle, 3); }
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (!testing && m.Msg == 0x0312)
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
                Duration = Clamp(Int32.Parse(p[4]),1,86400);
                count.Value = Clamp(Int32.Parse(p[5]),1,10000000);
                delay.Value = Clamp(Int32.Parse(p[6]),0,10);
            } catch { }
        }
        static int Clamp(int value, int min, int max) { return Math.Max(min,Math.Min(max,value)); }
        void SavePreferences(){ if(testing)return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(PrefPath));
                File.WriteAllLines(PrefPath, new[] { rate.Value.ToString(), button.SelectedIndex.ToString(), clickType.SelectedIndex.ToString(), mode.SelectedIndex.ToString(), Duration.ToString(), count.Value.ToString(), delay.Value.ToString() });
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






