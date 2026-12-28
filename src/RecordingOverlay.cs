using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal sealed class RecordingOverlay : IDisposable
    {
        private readonly Rectangle recording;
        private readonly List<Layer> layers = new List<Layer>();
        private bool shown, disposed;

        internal RecordingOverlay(Rectangle region)
        {
            if (region.Width <= 0 || region.Height <= 0)
                throw new ArgumentOutOfRangeException("region");
            recording = region;
        }

        internal void Show()
        {
            if (disposed) throw new ObjectDisposedException("RecordingOverlay");
            if (shown) return;
            shown = true;
            try
            {
                Rectangle tray = NotificationArea();
                foreach (Screen screen in Screen.AllScreens)
                {
                    Rectangle bounds = screen.Bounds;
                    if (recording.Contains(bounds)) continue;
                    Add(bounds, tray, 0);

                    // Keep the same physical recording rectangle on every display.
                    // Only the thickness of the frame scales with monitor DPI.
                    float scale = MonitorScale(bounds);
                    int line = Math.Max(3, (int)Math.Round(3 * scale));
                    int outline = Math.Max(1, (int)Math.Round(scale));
                    Rectangle frame = Rectangle.Inflate(recording, line + outline, line + outline);
                    frame.Intersect(bounds);
                    if (frame.Width > 0 && frame.Height > 0)
                        Add(frame, Rectangle.Empty, line);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Add(Rectangle bounds, Rectangle tray, int line)
        {
            Layer window = new Layer(bounds, recording, tray, line);
            layers.Add(window);
            window.Show();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            for (int i = layers.Count - 1; i >= 0; --i) layers[i].Dispose();
            layers.Clear();
        }

        // Rectangles are signed physical desktop pixels. Clip before converting to
        // window coordinates, including on monitors left of or above the primary.
        private static Rectangle Local(Rectangle bounds, Rectangle rect)
        {
            rect.Intersect(bounds);
            if (rect.Width <= 0 || rect.Height <= 0) return Rectangle.Empty;
            rect.Offset(-bounds.Left, -bounds.Top);
            return rect;
        }

        private static Region Outside(Rectangle bounds, Rectangle selection, Rectangle tray)
        {
            Region visible = new Region(new Rectangle(Point.Empty, bounds.Size));
            if (bounds.IntersectsWith(selection)) visible.Exclude(Local(bounds, selection));
            if (!tray.IsEmpty && bounds.IntersectsWith(tray)) visible.Exclude(Local(bounds, tray));
            return visible;
        }

        private sealed class Layer : Form
        {
            private readonly Rectangle mint;
            private static readonly Color FrameColor = Color.FromArgb(63, 255, 197);

            internal Layer(Rectangle bounds, Rectangle selection, Rectangle tray, int line)
            {
                bool frame = line > 0;
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                Bounds = bounds;
                BackColor = Color.FromArgb(6, 14, 24);
                // Both windows must remain layered for click-through across processes.
                Opacity = frame ? 254.0 / 255.0 : 0.40;
                // A real window cutout, not just a transparent paint operation,
                // guarantees that neither window owns pixels inside the video.
                Region = Outside(bounds, selection, tray);
                if (frame)
                {
                    Rectangle bright = Rectangle.Inflate(selection, line, line);
                    mint = Local(bounds, bright);
                }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    // WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW
                    cp.ExStyle |= 0x080800A0;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0084) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
                if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }  // MA_NOACTIVATE
                base.WndProc(ref m);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                if (mint.IsEmpty) return;
                // A fill clipped by the HWND's region has no half-pixel stroke
                // or antialiasing at the inside edge of the frame.
                using (Brush brush = new SolidBrush(FrameColor))
                    e.Graphics.FillRectangle(brush, mint);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point pt, uint flags);
        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        private static float MonitorScale(Rectangle screen)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(screen.Location, 2), 0, out x, out y) == 0 && x > 0)
                    return x / 96f;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return 1f;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        private static Rectangle NotificationArea()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return Rectangle.Empty;
            IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            NativeRect rc;
            if (tray != IntPtr.Zero && IsWindowVisible(tray) && GetWindowRect(tray, out rc))
                return Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
            return Rectangle.Empty;
        }
    }
}
