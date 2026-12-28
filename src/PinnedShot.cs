using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal sealed class PinnedShot : Form
    {
        Bitmap image;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem toggle;
        Rectangle picture; // Full image in screen coordinates, including any cropped portion.
        Point grip, press;
        Size restoreOffset;
        bool dragging, moved, compact;
        double zoom;

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        internal PinnedShot(Bitmap image, Point at)
        {
            if (image == null) throw new ArgumentNullException("image");
            this.image = image;
            try
            {
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                ResizeRedraw = true;
                SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
                BackColor = Color.White;
                Cursor = Cursors.SizeAll;
                Text = "贴图";
                menu = new ContextMenuStrip { ShowImageMargin = false };
                menu.Items.Add(new ToolStripMenuItem("复制", null, delegate { Export(false); }, Keys.Control | Keys.C));
                menu.Items.Add(new ToolStripMenuItem("另存为…", null, delegate { Export(true); }, Keys.Control | Keys.S));
                menu.Items.Add(new ToolStripSeparator());
                toggle = new ToolStripMenuItem("收为图标", null, delegate { ToggleIcon(CenterPoint); })
                    { ShortcutKeyDisplayString = "Shift + 双击" };
                menu.Items.Add(toggle);
                menu.Items.Add(new ToolStripMenuItem("原始大小", null, delegate {
                    if (compact) ToggleIcon(CenterPoint);
                    ZoomAt(CenterPoint, 1);
                }));
                menu.Items.Add(new ToolStripMenuItem("关闭", null, delegate { Close(); }) { ShortcutKeyDisplayString = "双击 / Esc" });
                ContextMenuStrip = menu;

                Rectangle work = Screen.FromRectangle(new Rectangle(at, image.Size)).WorkingArea;
                zoom = Math.Min(1, Math.Min((work.Width - 2d) / image.Width, (work.Height - 2d) / image.Height));
                Place(at, work);
            }
            catch { Dispose(); throw; }
        }

        // Keep small images inside the work area. At large zoom levels a drag
        // pans the image behind a screen-sized viewport, without a huge back buffer.
        static int Constrain(int value, int first, int last)
        {
            return Math.Min(Math.Max(first, last), Math.Max(Math.Min(first, last), value));
        }

        Point CenterPoint { get { return new Point(Left + Width / 2, Top + Height / 2); } }

        static int IconSize(Point at)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(at, 2), 0, out x, out y) == 0 && x > 0)
                    return Math.Max(40, (int)Math.Round(48 * x / 96d));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return 48;
        }

        static GraphicsPath Tile(float side, float inset)
        {
            float d = side * 0.38f, end = side - inset - d;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(inset, inset, d, d, 180, 90);
            path.AddArc(end, inset, d, d, 270, 90);
            path.AddArc(end, end, d, d, 0, 90);
            path.AddArc(inset, end, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void PlaceIcon(Point center, Rectangle work)
        {
            int size = Math.Min(IconSize(center), Math.Min(work.Width, work.Height));
            Rectangle next = new Rectangle(Constrain(center.X - size / 2, work.Left, work.Right - size),
                Constrain(center.Y - size / 2, work.Top, work.Bottom - size), size, size);
            if (Region == null || Size != next.Size)
                using (var outline = Tile(size, 0)) Region = new Region(outline);
            Bounds = next;
            Invalidate();
        }

        void ToggleIcon(Point focus)
        {
            EndDrag();
            if (compact)
            {
                Point center = CenterPoint;
                compact = false;
                Region = null;
                Place(center + restoreOffset, Screen.FromPoint(center).WorkingArea);
            }
            else
            {
                compact = true;
                PlaceIcon(focus, Screen.FromPoint(focus).WorkingArea);
                // The original image and its zoomed viewport are untouched. Anchor
                // to the clamped center so even an edge click round-trips exactly.
                restoreOffset = new Size(picture.Left - CenterPoint.X, picture.Top - CenterPoint.Y);
            }
            toggle.Text = compact ? "还原贴图" : "收为图标";
            Text = compact ? "贴图图标" : "贴图";
        }

        void Place(Point at, Rectangle work)
        {
            int w = Math.Max(1, (int)Math.Round(image.Width * zoom));
            int h = Math.Max(1, (int)Math.Round(image.Height * zoom));
            int x = Constrain(at.X, work.Left + 1, work.Right - 1 - w);
            int y = Constrain(at.Y, work.Top + 1, work.Bottom - 1 - h);
            picture = new Rectangle(x, y, w, h);
            Bounds = Rectangle.Intersect(work, Rectangle.Inflate(picture, 1, 1));
            Invalidate();
        }

        void ZoomAt(Point focus, double factor)
        {
            double minimum = Math.Min(1, 32d / Math.Max(image.Width, image.Height));
            zoom = Math.Max(minimum, Math.Min(8, factor));
            int x = (int)Math.Round((focus.X - picture.Left) * zoom * image.Width / picture.Width);
            int y = (int)Math.Round((focus.Y - picture.Top) * zoom * image.Height / picture.Height);
            Place(new Point(focus.X - x, focus.Y - y), Screen.FromPoint(focus).WorkingArea);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!compact && !dragging) ZoomAt(PointToScreen(e.Location), zoom * Math.Pow(1.15, e.Delta / 120d));
        }

        protected override void WndProc(ref Message m)
        {
            // Consume the second down once. WinForms normally delays MouseDoubleClick
            // until button-up, by which time capture or the Shift state can change.
            if (m.Msg == 0x0203) // WM_LBUTTONDBLCLK
            {
                EndDrag();
                if ((m.WParam.ToInt64() & 4) == 0) Close(); // MK_SHIFT
                else
                {
                    long xy = m.LParam.ToInt64();
                    ToggleIcon(PointToScreen(new Point((short)xy, (short)(xy >> 16))));
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        void BeginDrag(Point p)
        {
            press = p;
            Point at = compact ? CenterPoint : picture.Location;
            grip = new Point(p.X - at.X, p.Y - at.Y);
            moved = false;
            dragging = true;
        }

        void DragTo(Point p)
        {
            if (!dragging) return;
            if (!moved)
            {
                Size threshold = SystemInformation.DragSize;
                if (Math.Abs(p.X - press.X) * 2 < threshold.Width &&
                    Math.Abs(p.Y - press.Y) * 2 < threshold.Height) return;
                moved = true;
            }
            Point target = new Point(p.X - grip.X, p.Y - grip.Y);
            Rectangle work = Screen.FromPoint(p).WorkingArea;
            if (compact) PlaceIcon(target, work);
            else Place(target, work);
        }

        void EndDrag()
        {
            dragging = false;
            if (Capture) Capture = false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || e.Clicks > 1) return;
            BeginDrag(PointToScreen(e.Location));
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) DragTo(PointToScreen(e.Location));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) EndDrag();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) dragging = false;
            base.OnMouseCaptureChanged(e);
        }

        void PaintIcon(Graphics g)
        {
            float size = ClientSize.Width, s = size / 48f;
            Color blue = Color.FromArgb(37, 99, 235);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Tile(size, s))
            using (var border = new Pen(blue, 2 * s)) g.DrawPath(border, path);
            float fit = Math.Min(38 * s / image.Width, 38 * s / image.Height);
            float w = Math.Max(1, image.Width * fit), h = Math.Max(1, image.Height * fit);
            GraphicsState state = g.Save();
            using (var clip = Tile(size, 5 * s)) g.SetClip(clip, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new RectangleF((size - w) / 2, (size - h) / 2, w, h));
            g.Restore(state);
            g.ScaleTransform(s, s);
            g.FillEllipse(Brushes.White, 25, 25, 23, 23);
            using (var badge = new SolidBrush(blue)) g.FillEllipse(badge, 26.5f, 26.5f, 20, 20);
            g.TranslateTransform(36.5f, 36.5f);
            g.RotateTransform(35);
            g.FillPolygon(Brushes.White, new[] {new Point(-4,-6), new Point(4,-6), new Point(3,-4),
                new Point(3,-1), new Point(5,2), new Point(-5,2), new Point(-3,-1), new Point(-3,-4)});
            using (var pin = new Pen(Color.White, 1.7f)) g.DrawLine(pin, 0, 1, 0, 7);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (image == null) return;
            if (compact) { PaintIcon(e.Graphics); return; }
            Rectangle dest = picture;
            dest.Offset(-Left, -Top);
            Graphics g = e.Graphics;
            if (dest.Size == image.Size) g.DrawImageUnscaled(image, dest.Location);
            else using (var wrap = new ImageAttributes())
            {
                wrap.SetWrapMode(WrapMode.TileFlipXY);
                GraphicsState state = g.Save();
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.InterpolationMode = zoom < 1 ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
                g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrap);
                g.Restore(state);
            }
            ControlPaint.DrawBorder(g, ClientRectangle, Color.FromArgb(85, 105, 133), ButtonBorderStyle.Solid);
        }

        void Export(bool save)
        {
            try
            {
                if (save) ShotFiles.Save(image, this);
                else ShotFiles.Copy(image);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, save ? "贴图保存失败" : "贴图复制失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { Export(false); return true; }
            if (keyData == (Keys.Control | Keys.S)) { Export(true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (image != null) { image.Dispose(); image = null; }
                if (menu != null) menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
