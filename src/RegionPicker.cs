using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal sealed class RegionPicker : Form
    {
        internal Rectangle Selection { get; private set; }
        internal Rectangle InitialArea { get; set; }
        internal bool UseScreenshot { get; private set; }
        internal bool DesktopSound { get; set; }
        internal bool Microphone { get; set; }

        // The owner receives mouse input even over the cutout. Its two owned
        // windows only draw. No desktop image is read, cached or saved here.
        private sealed class Layer : Form
        {
            internal Layer(Rectangle bounds, Color color, bool artwork)
            {
                FormBorderStyle = FormBorderStyle.None;
                AutoScaleMode = AutoScaleMode.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = color;
                if (artwork)
                {
                    TransparencyKey = color;
                    DoubleBuffered = true;
                }
                else Opacity = 0.54;
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    // WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW
                    p.ExStyle |= 0x080800A0;
                    return p;
                }
            }
        }

        private enum ActionKey { None, Reset, Snip, Record, Cancel, Desktop, Mic }
        private readonly Rectangle desktop = SystemInformation.VirtualScreen;
        private readonly Rectangle[] buttons = new Rectangle[7];
        private readonly Color panel = Color.FromArgb(21, 25, 34);
        private readonly Color accent = Color.FromArgb(95, 224, 193);
        private Layer shade, ink;
        private Rectangle monitor, area, badge, bar;
        private Point anchor;
        private bool pressed, dragging, tooSmall;
        private ActionKey hot, down;
        private float scale;
        private string device;

        internal RegionPicker()
        {
            Text = "选择录制区域";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Bounds = desktop;
            BackColor = Color.Black;
            // A nonzero alpha keeps the underlying application from receiving clicks.
            Opacity = 0.008;
            Cursor = Cursors.Cross;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = desktop;
            shade = new Layer(desktop, Color.FromArgb(9, 17, 26), false);
            ink = new Layer(desktop, Color.FromArgb(1, 2, 3), true);
            ink.Paint += PaintOverlay;
            SetMonitor(MousePosition);
            LayoutControls();
            shade.Show(this);
            shade.Bounds = desktop;
            ink.Show(shade);
            ink.Bounds = desktop;
            if(InitialArea.Width>=32 && InitialArea.Height>=32 && desktop.Contains(InitialArea))
            {
                var r=InitialArea;
                SetMonitor(new Point(r.Left+r.Width/2,r.Top+r.Height/2));
                SetArea(new Rectangle(r.Left-desktop.Left,r.Top-desktop.Top,r.Width&~1,r.Height&~1));
            }
            Activate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (ink != null) ink.Dispose();
            if (shade != null) shade.Dispose();
            base.OnFormClosed(e);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point pt, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint x, out uint y);

        private bool SetMonitor(Point screenPoint)
        {
            Screen screen = Screen.FromPoint(screenPoint);
            if (device == screen.DeviceName) return false;
            device = screen.DeviceName;
            monitor = screen.Bounds;
            monitor.Offset(-desktop.Left, -desktop.Top);
            scale = 1;
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(screenPoint, 2), 0, out x, out y) == 0)
                    scale = x / 96f;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            scale = Math.Min(scale, monitor.Width / 516f);
            return true;
        }

        private int Px(int n) { return (int)Math.Round(n * scale); }
        private bool Valid { get { return area.Width >= 32 && area.Height >= 32; } }

        private void InvalidateArtwork()
        {
            // Avoid repainting every monitor on each mouse movement.
            if (!badge.IsEmpty) ink.Invalidate(Rectangle.Inflate(badge, 2, 2));
            if (!bar.IsEmpty) ink.Invalidate(Rectangle.Inflate(bar, 2, 2));
            if (area.IsEmpty) return;
            const int pad = 12;
            Rectangle frame = Rectangle.Inflate(area, pad, pad);
            using (Region dirty = new Region(frame))
            {
                if (area.Width > 2 * pad && area.Height > 2 * pad)
                    dirty.Exclude(Rectangle.Inflate(area, -pad, -pad));
                ink.Invalidate(dirty);
            }
        }

        private void SetArea(Rectangle next)
        {
            InvalidateArtwork();
            area = next;
            if (area.IsEmpty) shade.Region = null;
            else
            {
                Region mask = new Region(shade.ClientRectangle);
                mask.Exclude(area);
                shade.Region = mask;
            }
            LayoutControls();
            UpdateHover(PointToClient(MousePosition));
            InvalidateArtwork();
        }

        private void FullScreen(Point screenPoint)
        {
            SetMonitor(screenPoint);
            tooSmall = false;
            SetArea(new Rectangle(monitor.X, monitor.Y, monitor.Width & ~1, monitor.Height & ~1));
        }

        private void Perform(ActionKey key)
        {
            if (key == ActionKey.Cancel)
            {
                DialogResult = DialogResult.Cancel;
                return;
            }
            if (pressed) return;
            if (key == ActionKey.Desktop || key == ActionKey.Mic)
            {
                if (!Valid) return;
                if (key == ActionKey.Desktop) DesktopSound = !DesktopSound;
                else Microphone = !Microphone;
                ink.Invalidate(bar);
                return;
            }
            if (key == ActionKey.Reset)
            {
                tooSmall = false;
                SetMonitor(MousePosition);
                SetArea(Rectangle.Empty);
            }
            else if (Valid && (key == ActionKey.Record || key == ActionKey.Snip))
            {
                Selection = new Rectangle(area.X + desktop.X, area.Y + desktop.Y, area.Width, area.Height);
                UseScreenshot = key == ActionKey.Snip;
                DialogResult = DialogResult.OK;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape: Perform(ActionKey.Cancel); break;
                case Keys.Enter: Perform(ActionKey.Record); break;
                case Keys.S: Perform(ActionKey.Snip); break;
                case Keys.D1: case Keys.NumPad1: Perform(ActionKey.Desktop); break;
                case Keys.D2: case Keys.NumPad2: Perform(ActionKey.Mic); break;
                case Keys.R: Perform(ActionKey.Reset); break;
                case Keys.F: if (!pressed) FullScreen(MousePosition); break;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }
            return true;
        }

        private ActionKey Hit(Point p)
        {
            for (int i = 1; i < buttons.Length; ++i)
                if (buttons[i].Contains(p)) return (ActionKey)i;
            return ActionKey.None;
        }

        private void UpdateHover(Point p)
        {
            ActionKey next = Hit(p);
            if (next == hot) return;
            hot = next;
            Cursor = hot == ActionKey.None ? Cursors.Cross : Cursors.Hand;
            if (!bar.IsEmpty) ink.Invalidate(bar);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Perform(ActionKey.Cancel); return; }
            if (e.Button != MouseButtons.Left || ink == null) return;
            down = Hit(e.Location);
            // A click in the gap between toolbar buttons should not change the area.
            if (down == ActionKey.None && Valid && bar.Contains(e.Location)) return;
            anchor = e.Location;
            pressed = true;
            Capture = true;
        }

        private void DragTo(Point p)
        {
            p.X = Math.Max(0, Math.Min(desktop.Width - 1, p.X));
            p.Y = Math.Max(0, Math.Min(desktop.Height - 1, p.Y));
            int dx = Math.Abs(p.X - anchor.X), dy = Math.Abs(p.Y - anchor.Y);
            if (!dragging && Math.Max(dx, dy) < Px(4)) return;
            dragging = true;
            tooSmall = false;
            SetMonitor(PointToScreen(p));
            SetArea(new Rectangle(Math.Min(anchor.X, p.X), Math.Min(anchor.Y, p.Y),
                Math.Max(2, (dx + 1) & ~1), Math.Max(2, (dy + 1) & ~1)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (ink == null) return;
            if (pressed && down == ActionKey.None) DragTo(e.Location);
            else if (area.IsEmpty && SetMonitor(PointToScreen(e.Location)))
            {
                LayoutControls();
                ink.Invalidate();
            }
            else UpdateHover(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!pressed || e.Button != MouseButtons.Left) return;
            pressed = false;
            Capture = false;
            if (down != ActionKey.None)
            {
                if (Hit(e.Location) == down) Perform(down);
                return;
            }
            DragTo(e.Location);
            if (!dragging) FullScreen(PointToScreen(anchor));
            else
            {
                dragging = false;
                tooSmall = !Valid;
                SetArea(tooSmall ? Rectangle.Empty : area);
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        private void LayoutControls()
        {
            Array.Clear(buttons, 0, buttons.Length);
            bar = Rectangle.Empty;
            int m = Px(10);
            if (area.IsEmpty)
            {
                badge = new Rectangle(monitor.Left + (monitor.Width - Px(480)) / 2,
                    monitor.Top + Px(38), Px(480), Px(62));
                return;
            }
            int w = Px(312), h = Px(32);
            int x = Clamp(area.Left, monitor.Left + m, monitor.Right - w - m);
            int y = area.Top - h - m;
            if (y < monitor.Top + m)
                y = area.Bottom + 3 * m + h + Px(99) <= monitor.Bottom
                    ? area.Bottom + m : Math.Max(monitor.Top, area.Top) + m;
            badge = new Rectangle(x, Math.Min(y, monitor.Bottom - h - m), w, h);
            if (dragging || !Valid) return;
            w = Px(472);
            h = Px(99);
            x = Clamp(area.Right - w, monitor.Left + m, monitor.Right - w - m);
            y = Math.Max(area.Bottom, badge.Bottom) + m;
            if (y + h > monitor.Bottom - m)
            {
                y = area.Top - h - m;
                if (badge.Top < area.Top) y = badge.Top - h - m;
                if (y < monitor.Top + m) y = monitor.Bottom - h - m;
            }
            bar = new Rectangle(x, Clamp(y, monitor.Top + m, monitor.Bottom - h - m), w, h);
            if (bar.IntersectsWith(badge))
                badge.Y = bar.Top - badge.Height - m >= monitor.Top + m
                    ? bar.Top - badge.Height - m : bar.Bottom + m;
            buttons[1] = new Rectangle(x + Px(8), bar.Y + Px(53), Px(86), Px(38));
            buttons[2] = new Rectangle(x + Px(100), bar.Y + Px(53), Px(158), Px(38));
            buttons[3] = new Rectangle(x + Px(264), bar.Y + Px(53), Px(154), Px(38));
            buttons[4] = new Rectangle(x + Px(426), bar.Y + Px(53), Px(38), Px(38));
            buttons[5] = new Rectangle(x + Px(8), bar.Y + Px(8), Px(225), Px(37));
            buttons[6] = new Rectangle(x + Px(239), bar.Y + Px(8), Px(225), Px(37));
        }

        private void PanelBox(Graphics g, Rectangle r, int radius, Color color)
        {
            int d = Px(2 * radius);
            using (GraphicsPath path = new GraphicsPath())
            using (Brush brush = new SolidBrush(color))
            {
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        private void LabelText(Graphics g, string text, Rectangle r, int size, Color color, bool bold)
        {
            using (Font f = new Font("Microsoft YaHei UI", size * scale,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (Brush b = new SolidBrush(color))
            using (StringFormat fmt = new StringFormat())
            {
                fmt.Alignment = fmt.LineAlignment = StringAlignment.Center;
                fmt.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, f, b, r, fmt);
            }
        }

        private void PaintOverlay(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int border = Math.Max(1, Px(1));
            Color line = Color.FromArgb(193, 207, 227);
            Color blueInk = Color.FromArgb(25, 71, 177);
            if (area.IsEmpty)
            {
                PanelBox(g, badge, 14, line);
                PanelBox(g, Rectangle.Inflate(badge, -border, -border), 13, Color.White);
                Rectangle top = new Rectangle(badge.X, badge.Y + Px(6), badge.Width, Px(24));
                LabelText(g, tooSmall ? "选区至少为 32 × 32 像素，请重新拖动" : "拖动鼠标框选区域",
                    top, 16, tooSmall ? Style.Pink : Style.Blue, true);
                top.Offset(0, Px(24));
                LabelText(g, "单击或按 F 选择整个屏幕     ·     右键或 Esc 取消", top, 13, Style.Muted, false);
                return;
            }
            g.SmoothingMode = SmoothingMode.None;
            using (Pen edge = new Pen(Valid ? accent : Color.LightSalmon, Math.Max(2, Px(2))))
            using (Pen outline = new Pen(panel, Math.Max(4, Px(4))))
            {
                g.DrawRectangle(outline, area.X, area.Y, area.Width - 1, area.Height - 1);
                g.DrawRectangle(edge, area.X, area.Y, area.Width - 1, area.Height - 1);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            PanelBox(g, badge, 8, line);
            PanelBox(g, Rectangle.Inflate(badge, -border, -border), 7, Color.White);
            string readout = string.Format("X {0}    Y {1}     |     {2} × {3} px",
                area.X + desktop.X, area.Y + desktop.Y, area.Width, area.Height);
            LabelText(g, readout, badge, 14, Valid ? blueInk : Style.Pink, true);
            if (bar.IsEmpty) return;
            PanelBox(g, bar, 12, line);
            PanelBox(g, Rectangle.Inflate(bar, -border, -border), 11, Color.White);
            string[] labels = { "", "重选  R", "截图标注  S", "开始录制  Enter", "×",
                "1    电脑声音      "+(DesktopSound?"● 开":"○ 关"),
                "2    麦克风      "+(Microphone?"● 开":"○ 关") };
            for (int i = 1; i < buttons.Length; ++i)
            {
                bool hover = i == (int)hot;
                bool primary = i == (int)ActionKey.Record;
                bool enabled = (i==5 && DesktopSound) || (i==6 && Microphone);
                bool cancel = i == (int)ActionKey.Cancel;
                Color fill = hover ? Color.FromArgb(224, 233, 246) : Style.Surface;
                Color text = Style.Text;
                if (primary)
                {
                    fill = hover ? Color.FromArgb(29, 78, 216) : Style.Blue;
                    text = Color.White;
                }
                else if (enabled)
                {
                    fill = hover ? Color.FromArgb(211, 229, 255) : Style.BlueLight;
                    text = blueInk;
                }
                else if (cancel && hover)
                {
                    fill = Color.FromArgb(255, 234, 237);
                    text = Style.Pink;
                }
                PanelBox(g, buttons[i], 8, enabled ? Style.Blue : fill);
                if (enabled) PanelBox(g, Rectangle.Inflate(buttons[i], -border, -border), 7, fill);
                LabelText(g, labels[i], buttons[i], i == 4 ? 22 : 14, text, primary || enabled);
            }
        }
    }
}
