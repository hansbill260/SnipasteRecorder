using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Only the ink is composited. No screenshot, color key or constant window opacity.
    internal sealed class LiveInkLayer : Form
    {
        private readonly Rectangle area;
        private readonly InkModel model;
        private IntPtr dc, dib, previous;
        private Bitmap surface;

        internal LiveInkLayer(Rectangle area, InkModel model)
        {
            if (area.Width <= 0 || area.Height <= 0 || (long)area.Width * area.Height > Int32.MaxValue / 4)
                throw new ArgumentOutOfRangeException("area");
            if (model == null) throw new ArgumentNullException("model");
            this.area = area;
            this.model = model;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = area;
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

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        internal void Render()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                DrawInk();
                Point destination = area.Location, source = Point.Empty;
                Size size = area.Size;
                Blend blend = new Blend { ConstantAlpha = 255, AlphaFormat = 1 }; // AC_SRC_ALPHA
                if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref size, dc,
                    ref source, 0, ref blend, 2)) // ULW_ALPHA
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            catch
            {
                ReleaseSurface();
                throw;
            }
        }

        private void DrawInk()
        {
            if (surface == null) CreateSurface();
            // The bitmap wraps the DIB directly. Disposing Graphics flushes its draws
            // before User32 reads those pixels and resets drawing state for the next frame.
            using (Graphics g = Graphics.FromImage(surface))
            {
                g.PageUnit = GraphicsUnit.Pixel;
                g.Clear(Color.FromArgb(0, 0, 0, 0));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                model.Draw(g, null);
            }
        }

        private void CreateSurface()
        {
            dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            BitmapHeader header = new BitmapHeader
            {
                HeaderSize = (uint)Marshal.SizeOf(typeof(BitmapHeader)),
                Width = area.Width,
                Height = -area.Height, // top-down DIB, positive GDI+ stride
                Planes = 1,
                BitCount = 32
            };
            IntPtr pixels;
            dib = CreateDIBSection(dc, ref header, 0, out pixels, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || pixels == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            previous = SelectObject(dc, dib);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            surface = new Bitmap(area.Width, area.Height, area.Width * 4,
                PixelFormat.Format32bppPArgb, pixels);
        }

        private void ReleaseSurface()
        {
            if (surface != null) { surface.Dispose(); surface = null; }
            if (dc != IntPtr.Zero)
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
                DeleteDC(dc);
                dc = previous = IntPtr.Zero;
            }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
        }

        protected override void Dispose(bool disposing)
        {
            try { ReleaseSurface(); }
            finally { base.Dispose(disposing); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            internal uint HeaderSize;
            internal int Width, Height;
            internal ushort Planes, BitCount;
            internal uint Compression, ImageSize;
            internal int XPelsPerMeter, YPelsPerMeter;
            internal uint ColorsUsed, ColorsImportant;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Blend
        {
            internal byte Operation, Flags, ConstantAlpha, AlphaFormat;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header,
            uint usage, out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destinationDC,
            ref Point destination, ref Size size, IntPtr sourceDC, ref Point source,
            uint colorKey, ref Blend blend, uint flags);
    }
}
