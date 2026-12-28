using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Compile with src/*.cs and /main:SnipasteRecorder.PinCheck.
    // Optional first argument is a directory for the synthetic preview.
    // Forms stay hidden. No desktop capture, input injection, clipboard or file dialogs.
    internal static class PinCheck
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", EntryPoint="GetClassLongW")] static extern uint ClassStyle(IntPtr hwnd, int index);
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException(why);
        }
        static object Call(PinnedShot f, string name, params object[] args)
        {
            return typeof(PinnedShot).GetMethod(name, Hidden).Invoke(f, args);
        }
        static T Value<T>(PinnedShot f, string name)
        {
            return (T)typeof(PinnedShot).GetField(name, Hidden).GetValue(f);
        }
        static void DoubleTap(PinnedShot f, bool shift, int x, int y)
        {
            // Dispatch directly to the test object's method, never the input queue.
            Message m = Message.Create(f.Handle, 0x0203, new IntPtr(shift ? 5 : 1),
                new IntPtr((y << 16) | (x & 65535)));
            Call(f, "WndProc", m);
        }
        static void Drag(PinnedShot f, Size offset)
        {
            Point start = new Point(f.Left + f.Width / 2, f.Top + f.Height / 2);
            Call(f, "BeginDrag", start);
            Call(f, "DragTo", start + offset);
            Call(f, "EndDrag");
        }
        static void Scroll(PinnedShot f, int delta)
        {
            Call(f, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, f.Width / 2, f.Height / 2, delta));
        }
        static ToolStripMenuItem Action(PinnedShot f, string text)
        {
            foreach (ToolStripItem item in f.ContextMenuStrip.Items)
                if (item.Text == text) return (ToolStripMenuItem)item;
            throw new Exception("Missing action " + text);
        }
        static Bitmap Canvas()
        {
            Bitmap b = new Bitmap(404, 216, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var grid = new Pen(Color.FromArgb(44, 61, 88)))
            using (var cyan = new Pen(Color.FromArgb(51, 213, 222), 4))
            using (var gold = new Pen(Color.FromArgb(254, 191, 65), 3))
            {
                g.Clear(Color.FromArgb(18, 34, 58));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int y = 36; y < b.Height; y += 36) g.DrawLine(grid, 0, y, b.Width, y);
                for (int x = 50; x < b.Width; x += 50) g.DrawLine(grid, x, 0, x, b.Height);
                float last = 162, avg = 170;
                for (int i = 1; i < 51; ++i)
                {
                    float v = (float)(171 - 2.45 * i + Math.Cos(i * .45) * 21 + Math.Sin(i * 1.57) * 9);
                    float next = avg + .16f * (v - avg);
                    g.DrawLine(cyan, 8 * i - 8, last, i * 8, v);
                    g.DrawLine(gold, 8 * i - 8, avg, i * 8, next);
                    last = v; avg = next;
                }
            }
            return b;
        }
        static Bitmap Paint(PinnedShot f)
        {
            Check(!f.Visible, "Unexpected visible window.");
            Bitmap b = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size));
            return b;
        }
        static void Preview(string folder, Bitmap picture, Bitmap tile, Region clip)
        {
            Directory.CreateDirectory(folder);
            using (var page = new Bitmap(744, 332))
            using (var g = Graphics.FromImage(page))
            using (var face = new Font("Microsoft YaHei UI", 18, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var size = new Font("Microsoft YaHei UI", 14, GraphicsUnit.Pixel))
            using (var dark = new SolidBrush(Color.FromArgb(24, 41, 67)))
            using (var blue = new SolidBrush(Color.FromArgb(37, 99, 235)))
            {
                g.Clear(Color.FromArgb(242, 246, 252));
                g.DrawString("贴图", face, dark, 32, 25);
                g.DrawString("图标", face, dark, 537, 25);
                g.DrawString("Shift + 双击切换", size, blue, 537, 263);
                g.DrawImageUnscaled(picture, 32, 65);
                g.TranslateTransform(557, 171 - tile.Height / 2);
                g.SetClip(clip, CombineMode.Intersect);
                g.DrawImageUnscaled(tile, 0, 0);
                page.Save(Path.Combine(folder, "pin-1.6.0.png"), ImageFormat.Png);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                Point at = new Point(work.Left + 80, work.Top + 65);
                using (var f = new PinnedShot(Canvas(), at))
                {
                    IntPtr handle = f.Handle;
                    Check((ClassStyle(handle, -26) & 8) != 0, "Window class does not receive WM_LBUTTONDBLCLK");
                    Check(f.TopMost && !f.ShowInTaskbar && !f.Visible, "Unexpected pin style");
                    Check(Action(f, "复制").ShortcutKeys == (Keys.Control | Keys.C) &&
                        Action(f, "另存为…").ShortcutKeys == (Keys.Control | Keys.S), "Export shortcuts");
                    Check(String.IsNullOrEmpty(Action(f, "原始大小").ShortcutKeyDisplayString), "Stale double-click hint");
                    Bitmap src = Value<Bitmap>(f, "image");
                    Color sample = src.GetPixel(92, 120);
                    Rectangle start = f.Bounds;
                    using (var full = Paint(f))
                    {
                        DoubleTap(f, true, 130, 100);
                        Check(Value<bool>(f, "compact") && f.Region != null && f.Width == f.Height &&
                            f.Width >= 40 && f.Width <= 240 && work.Contains(f.Bounds), "Compact dimensions");
                        using (var tile = Paint(f))
                        {
                            Check(tile.GetPixel(tile.Width / 2, tile.Height / 2).R < 150, "Missing thumbnail");
                            if (args.Length != 0) Preview(args[0], full, tile, f.Region);
                        }
                    }
                    Rectangle icon = f.Bounds;
                    Scroll(f, -480);
                    Check(icon == f.Bounds && Value<double>(f, "zoom") == 1, "Icon wheel changed the image");
                    DoubleTap(f, true, 14, 18);
                    Check(!Value<bool>(f, "compact") && f.Region == null && f.Bounds == start, "Restore geometry");
                    Scroll(f, 120);
                    Check(Value<double>(f, "zoom") > 1, "Image did not zoom");
                    Rectangle before = Value<Rectangle>(f, "picture");
                    double zoom = Value<double>(f, "zoom");
                    Action(f, "收为图标").PerformClick();
                    Size delta = new Size(34, 27);
                    Drag(f, delta);
                    Action(f, "还原贴图").PerformClick();
                    before.Offset(delta.Width, delta.Height);
                    Check(Value<Rectangle>(f, "picture") == before && Value<double>(f, "zoom") == zoom,
                        "Moved icon lost the original anchor or zoom");
                    Action(f, "收为图标").PerformClick();
                    Action(f, "原始大小").PerformClick();
                    Check(!Value<bool>(f, "compact") && Value<double>(f, "zoom") == 1 &&
                        Value<Rectangle>(f, "picture").Size == src.Size, "Original size");
                    Check(Object.ReferenceEquals(src, Value<Bitmap>(f, "image")) &&
                        src.GetPixel(92, 120) == sample, "Modified source");

                    Call(f, "Place", work.Location, work);
                    Rectangle edge = f.Bounds;
                    Call(f, "BeginDrag", new Point(f.Left + 2, f.Top + 2));
                    DoubleTap(f, true, 1, 1);
                    Check(!Value<bool>(f, "dragging") && work.Contains(f.Bounds), "Edge drag stuck");
                    DoubleTap(f, true, 5, 6);
                    Check(f.Bounds == edge, "Edge anchor changed");
                    Call(f, "BeginDrag", f.Location);
                    Call(f, "OnMouseCaptureChanged", EventArgs.Empty);
                    Call(f, "DragTo", new Point(f.Left + 80, f.Top + 50));
                    Check(f.Bounds == edge, "Drag continued after capture loss");
                    DoubleTap(f, false, 12, 16);
                    Check(f.IsDisposed, "Plain double click did not close image");
                }
                using (var f = new PinnedShot(Canvas(), at))
                {
                    DoubleTap(f, true, 60, 80);
                    Drag(f, new Size(work.Right - 1 - (f.Left + f.Width / 2), work.Bottom - 1 - (f.Top + f.Height / 2)));
                    Check(work.Contains(f.Bounds), "Icon exceeded the work area");
                    DoubleTap(f, true, 18, 21);
                    Check(work.Contains(f.Bounds), "Restored image exceeded the work area");
                    DoubleTap(f, true, 60, 80);
                    DoubleTap(f, false, 18, 21);
                    Check(f.IsDisposed, "Plain double click did not close icon");
                }
                using (var f = new PinnedShot(Canvas(), at))
                {
                    DoubleTap(f, true, 60, 80);
                    Call(f, "ProcessCmdKey", new Message(), Keys.Escape);
                    Check(f.IsDisposed, "Escape did not close icon");
                }
                Console.WriteLine("PASS | hidden pin, icon, move/restore, capture loss, zoom, original, export bindings, double-click, Esc");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
