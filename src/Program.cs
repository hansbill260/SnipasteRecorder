using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Diagnostics;

[assembly: AssemblyTitle("录屏助手 · Snipaste 伴侣")]
[assembly: AssemblyProduct("录屏助手")]
[assembly: AssemblyDescription("本地选区录屏、截图、贴图与实时标注")]
[assembly: AssemblyVersion("1.7.0.0")]

namespace SnipasteRecorder
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        internal static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr h, int id);

        [STAThread]
        static int Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length != 0 && args[0] == "/check")
            {
                if (!File.Exists(Capture.LocateFFmpeg())) return 2;
                // The screenshot and pin shortcuts may already belong to Snipaste.
                using (Hub h = new Hub(null, true))
                {
                    IntPtr handle = h.Handle;
                    if (!RegisterHotKey(handle, 7, 0x4003, (uint)Keys.R)) return 4;
                    UnregisterHotKey(handle, 7);
                }
                return 0;
            }
            bool first;
            using (var mutex = new Mutex(true, @"Local\ScreenToolbox.Pg.Recorder.v1", out first))
            using (var bring = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ScreenToolbox.Pg.Show.v1"))
            {
                if (!first) { bring.Set(); return 0; }
                try
                {
                    using (var hub = new Hub(null, false))
                    using (var events = new System.Windows.Forms.Timer { Interval=400 })
                    {
                        events.Tick += delegate { if (bring.WaitOne(0)) hub.BringUp(); };
                        events.Start();
                        if (args.Length == 0 || !String.Equals(args[0],"/tray",StringComparison.OrdinalIgnoreCase)) hub.BringUp();
                        Application.Run();
                    }
                }
                catch (Exception e) { MessageBox.Show(e.Message,"录屏助手", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
                finally { mutex.ReleaseMutex(); }
                return 0;
            }
        }
    }

    internal static class SnipasteLink
    {
        internal static string Location
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Snipaste.exe");
            }
        }

        internal static void Invoke(string action)
        {
            string path = Location;
            if (!File.Exists(path)) throw new FileNotFoundException("未找到 Snipaste.exe。请把录屏助手放到 Snipaste 程序旁边。");
            bool running=false;
            foreach (Process p in Process.GetProcessesByName("Snipaste"))
            {
                using (p)
                {
                    try { if (String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase)) running=true; }
                    catch { }
                }
            }
            if (!running)
            {
                using (Process p=Process.Start(new ProcessStartInfo(path) { WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false }))
                {
                    try { p.WaitForInputIdle(3500); } catch { }
                }
                Thread.Sleep(350);
            }
            using (Process p=Process.Start(new ProcessStartInfo(path,action) { WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false })) { }
        }
    }
}
