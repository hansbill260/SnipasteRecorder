using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Test-only entry point. The recorder receives a fixed rectangle strictly
    // inside our own opaque, borderless window, never a desktop-sized capture.
    internal sealed class Smoke : Form
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder text, int size, out int needed);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        static bool InputReady()
        {
            if (!Environment.UserInteractive || Process.GetCurrentProcess().SessionId == 0) return false;
            IntPtr d = OpenInputDesktop(0, false, 1);
            if (d == IntPtr.Zero) return false;
            try
            {
                int needed;
                var name = new StringBuilder(128);
                return GetUserObjectInformation(d, 2, name, name.Capacity * 2, out needed)
                    && string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseDesktop(d); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if (args.Length != 1 || !Directory.Exists(args[0])) return 2;
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)) || !InputReady()) return 77;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                if (area.Width < 600 || area.Height < 400) return 77;
                using (var f = new Smoke(args[0], area))
                {
                    Application.Run(f);
                    return f.result;
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        readonly string directory;
        readonly Timer timer = new Timer { Interval = 40 };
        readonly Stopwatch watch = new Stopwatch();
        Hub hub;
        RecordingOverlay overlay;
        Rectangle region;
        int phase, result = 1;
        string error;
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return p;
            }
        }

        Smoke(string path, Rectangle area)
        {
            directory = path;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(206, 55, 46);
            ClientSize = new Size(448, 280);
            int left = Cursor.Position.X < area.Left + area.Width / 2 ? area.Right - Width - 40 : area.Left + 40;
            Location = new Point(left, area.Top + (area.Height - Height) / 2);
            Shown += delegate
            {
                region = RectangleToScreen(new Rectangle(32, 32, 384, 216));
                watch.Start();
                timer.Start();
            };
            timer.Tick += Tick;
        }

        bool Covered()
        {
            if (!Visible || WindowState != FormWindowState.Normal || !InputReady()
                || !RectangleToScreen(ClientRectangle).Contains(region) || region.Contains(Cursor.Position)) return false;
            for (int i = 0; i <= 8; ++i)
                for (int j = 0; j <= 5; ++j)
                    if (WindowFromPoint(new Point(region.Left + i * (region.Width - 1) / 8,
                        region.Top + j * (region.Height - 1) / 5)) != Handle) return false;
            return true;
        }

        void Finish(int code, string message)
        {
            timer.Stop();
            result = code;
            if(overlay!=null) overlay.Dispose();
            if (!string.IsNullOrEmpty(message)) Console.Error.WriteLine(message);
            if (hub != null)
            {
                if (!string.IsNullOrEmpty(hub.LastFile))
                    File.WriteAllText(Path.Combine(directory, "result.txt"), hub.LastFile, Encoding.UTF8);
                hub.Quit();
            }
            Close();
        }

        void Tick(object sender, EventArgs e)
        {
            timer.Stop();
            try
            {
                long ms = watch.ElapsedMilliseconds;
                if (phase == 0 && ms >= 350)
                {
                    Refresh();
                    DwmFlush();
                    if (!Covered()) { Finish(77, "The test pattern is not fully visible."); return; }
                    hub = new Hub(directory, true);
                    // Ensure the hidden form can marshal asynchronous stop completion.
                    if (hub.Handle == IntPtr.Zero) throw new InvalidOperationException("No hub handle.");
                    if (!Covered()) { Finish(77, "The test pattern is obstructed."); return; }
                    // Limit the actual mask and border to this test window. Only its
                    // interior is handed to FFmpeg, just as in a user-selected region.
                    overlay = new RecordingOverlay(region);
                    var add = typeof(RecordingOverlay).GetMethod("Add",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                    add.Invoke(overlay,new object[]{RectangleToScreen(ClientRectangle),Rectangle.Empty,0});
                    add.Invoke(overlay,new object[]{Rectangle.Inflate(region,8,8),Rectangle.Empty,6});
                    DwmFlush();
                    Point underMask=new Point(region.Left-16,region.Top+40);
                    Point underLine=new Point(region.Left-3,region.Top+40);
                    if(!Covered() || WindowFromPoint(underMask)!=Handle || WindowFromPoint(underLine)!=Handle)
                    { Finish(1,"Overlay is blocking test content or clicks.");return; }
                    Console.WriteLine("PASS | selection unobstructed, external mask and border are click-through");
                    phase = 1;
                    watch.Restart();
                    hub.StartRegion(region);
                }
                else if (phase == 1 || phase == 2)
                {
                    if (!Covered()) error = "Test pattern obscured. Stopping.";
                    else if (!string.IsNullOrEmpty(hub.LastError)) error = hub.LastError;
                    else if (phase == 1 && ms >= 12000) error = "No recording started.";
                    else if (phase == 2 && !hub.Recording) error = "Encoder stopped early.";
                    if (error != null || (phase == 2 && ms >= 2200))
                    {
                        phase = 3;
                        watch.Restart();
                        hub.StopRecording();
                    }
                    else if (phase == 1 && hub.Recording)
                    {
                        phase = 2;
                        watch.Restart();
                    }
                    else if (phase == 2)
                    {
                        BackColor = ms / 310 % 2 == 0 ? Color.FromArgb(206, 55, 46) : Color.FromArgb(33, 95, 222);
                    }
                }
                else if (phase == 3 && !hub.Busy && !hub.Recording)
                {
                    string why = error ?? hub.LastError;
                    if (!string.IsNullOrEmpty(why)) Finish(1, why);
                    else if (!File.Exists(hub.LastFile)) Finish(1, "No MP4 received.");
                    else Finish(0, null);
                    return;
                }
                else if (phase == 3 && ms > 30000) { Finish(1, "Timed out finalizing MP4."); return; }
                timer.Start();
            }
            catch (Exception ex)
            {
                if (hub != null && hub.Recording) hub.StopRecording();
                Finish(1, ex.ToString());
            }
        }
    }
}
