using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal sealed class InkToolbar : Form
    {
        // All item coordinates are logical pixels. Window placement and capture
        // exclusion use native desktop coordinates, including negative origins.
        const int BarHeight = 84;
        const int NoActivate = 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        static readonly Color Blue = Color.FromArgb(32, 99, 230);
        static readonly Color TextInk = Color.FromArgb(40, 59, 83);
        static readonly Color Rule = Color.FromArgb(220, 228, 238);
        static readonly Color Muted = Color.FromArgb(90, 109, 133);
        static readonly Color Hover = Color.FromArgb(232, 240, 253);
        static readonly Color[] Swatches = {
            Color.FromArgb(230,44,56), Color.FromArgb(252,130,35), Color.FromArgb(255,206,23),
            Color.FromArgb(19,175,99), Color.FromArgb(0,177,209), Color.FromArgb(36,105,242),
            Color.FromArgb(135,70,231), Color.FromArgb(238,61,145), Color.FromArgb(26,31,39), Color.White
        };
        static readonly string[] Names = { "红色", "橙色", "黄色", "绿色", "青色", "蓝色", "紫色", "粉色", "黑色", "白色" };
        static readonly int[] Weights = { 1, 2, 3, 4, 6, 8, 10, 12 };
        static readonly int[] Sizes = { 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 56, 64, 72, 96, 128, 160, 192, 256 };

        sealed class Item
        {
            internal RectangleF Box;
            internal string Key, Hint;
            internal InkTool? Tool;
            internal int ColorIndex = -1;
        }

        readonly List<Item> items = new List<Item>();
        readonly List<float> dividers = new List<float>();
        readonly InkModel model;
        readonly bool live;
        readonly Action<string> command;
        readonly Timer tips = new Timer { Interval = 400 };
        InkToolTip hint;
        Item hot, down;
        int designWidth, fillX;
        bool dragging;
        PointF grab;
        float scale, preferredScale;
        string monitor;

        [DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        internal InkToolbar(InkModel model, bool live, Rectangle screenArea, float scale, Action<string> command)
        {
            if (model == null) throw new ArgumentNullException("model");
            if (command == null) throw new ArgumentNullException("command");
            this.model = model;
            this.live = live;
            this.command = command;
            preferredScale = scale > 0 && !float.IsInfinity(scale) ? scale : 1f;
            Text = live ? "录屏标注" : "截图标注";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            TopMost = DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, false);
            BuildItems();
            tips.Tick += ShowHint;
            PlaceNear(screenArea);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= NoActivate; return cp; }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (live) SetWindowDisplayAffinity(Handle, 0x11);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible && !IsDisposed) HideHint();
            base.OnVisibleChanged(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                tips.Dispose();
                if (hint != null) hint.Dispose();
            }
            base.Dispose(disposing);
        }

        int ItemAt(int x, string key, string tip, InkTool? tool = null, int width = 31)
        {
            items.Add(new Item { Box = new RectangleF(x, 6, width - 2, 30), Key = key, Hint = tip, Tool = tool });
            return x + width;
        }
        int Divide(int x) { dividers.Add(x + 3.5f); return x + 9; }

        void BuildItems()
        {
            int x = ItemAt(24, "pointer", live ? "操作原窗口  V" : "移动标注  V", InkTool.Pointer);
            x = Divide(x);
            x = ItemAt(x, "rect", "矩形  R", InkTool.Rect);
            x = ItemAt(x, "ellipse", "椭圆  O", InkTool.Ellipse);
            x = ItemAt(x, "line", "直线 / 折线  L\n按住左键拖动画直线，松开即完成\n单击起点，再逐点连线，双击结束", InkTool.Line);
            x = ItemAt(x, "arrow", "箭头  A", InkTool.Arrow);
            x = Divide(x);
            x = ItemAt(x, "pen", "画笔  P", InkTool.Pen);
            x = ItemAt(x, "highlight", "荧光笔  H", InkTool.Highlight);
            x = ItemAt(x, "number", "连续编号  N", InkTool.Number);
            x = ItemAt(x, "text", "文字  T\n单击文字修改，拖动文字移动", InkTool.Text);
            if (!live) x = ItemAt(x, "mosaic", "马赛克  M", InkTool.Mosaic);
            x = ItemAt(x, "eraser", "橡皮擦  E", InkTool.Eraser);
            x = Divide(x);
            x = ItemAt(x, "undo", "撤销  Ctrl + Z", null, live ? 65 : 31);
            x = ItemAt(x, "redo", "重做  Ctrl + Y", null, live ? 65 : 31);
            x = ItemAt(x, "clear", "清空标注", null, live ? 63 : 31);
            x = Divide(x);
            if (live) x = ItemAt(x, "close", "退出标注，继续录屏", null, 99);
            else
            {
                x = ItemAt(x, "save", "保存图片  Ctrl + S");
                x = ItemAt(x, "pin", "贴图  Ctrl + P");
                x = ItemAt(x, "copy", "复制图片  Ctrl + C", null, 75);
                x = ItemAt(x, "close", "取消截图  Esc");
            }
            designWidth = x + 6;
            int fontX = designWidth - 132, widthX = fontX - 130;
            fillX = widthX - 132;
            float pitch = (fillX - 14f) / Swatches.Length;
            for (int i = 0; i < Swatches.Length; ++i)
                items.Add(new Item { Box = new RectangleF(9 + i * pitch, 47, pitch, 31),
                    Key = "color", ColorIndex = i, Hint = Names[i] });
            items.Add(new Item { Box = new RectangleF(fillX, 49, 56, 27), Key = "outline", Hint = "空心，仅绘制矩形或椭圆的轮廓" });
            items.Add(new Item { Box = new RectangleF(fillX + 56, 49, 56, 27), Key = "solid", Hint = "实心，用当前颜色填充矩形或椭圆" });
            items.Add(new Item { Box = new RectangleF(widthX, 48, 122, 29), Key = "width",
                Hint = "滚轮直接调粗细，单击切换常用值" });
            items.Add(new Item { Box = new RectangleF(fontX, 48, 122, 29), Key = "font",
                Hint = "滚轮直接调字号，单击切换常用值" });
        }

        static int Limit(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }
        int Px(float n) { return (int)Math.Round(n * scale); }

        void Fit(Screen screen)
        {
            if (monitor != null && monitor != screen.DeviceName)
            {
                try
                {
                    uint dx, dy;
                    if (GetDpiForMonitor(MonitorFromPoint(screen.Bounds.Location, 2), 0, out dx, out dy) == 0 && dx > 0)
                        preferredScale = dx / 96f;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }
            monitor = screen.DeviceName;
            Rectangle work = screen.WorkingArea;
            float next = Math.Min(preferredScale, Math.Min((work.Width - 8f) / designWidth, (work.Height - 8f) / BarHeight));
            if (next <= 0) next = 1f;
            if (next == scale && ClientSize == new Size(Px(designWidth), Px(BarHeight))) return;
            scale = next;
            ClientSize = new Size(Px(designWidth), Px(BarHeight));
            using (GraphicsPath outline = Rounded(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 9 * scale))
                Region = new Region(outline);
            Invalidate();
        }

        internal void PlaceNear(Rectangle area)
        {
            HideHint();
            Screen screen = Screen.FromRectangle(area);
            Fit(screen);
            Rectangle work = screen.WorkingArea;
            int gap = Px(9);
            int x = area.Right - Width, y;
            if (area.Bottom + gap + Height <= work.Bottom) y = area.Bottom + gap;
            else if (area.Top - gap - Height >= work.Top) y = area.Top - gap - Height;
            else if (area.Right + gap + Width <= work.Right) { x = area.Right + gap; y = area.Bottom - Height; }
            else if (area.Left - gap - Width >= work.Left) { x = area.Left - gap - Width; y = area.Bottom - Height; }
            else { x -= gap; y = Math.Min(work.Bottom, area.Bottom) - Height - gap; }
            MoveInside(work, x, y);
        }

        void MoveInside(Rectangle work, int x, int y)
        {
            Location = new Point(Limit(x, work.Left + 3, work.Right - Width - 3),
                                 Limit(y, work.Top + 3, work.Bottom - Height - 3));
        }

        internal void RefreshState()
        {
            if (IsDisposed) return;
            if (hot != null && !dragging) Cursor = EnabledFor(hot) ? Cursors.Hand : Cursors.Default;
            if (hot != null && hint != null && hint.Visible && hint.Text != HintText(hot))
                ShowHint(this, EventArgs.Empty);
            Invalidate();
        }

        bool SolidShape
        {
            get { return model.Fill && (model.Tool == InkTool.Rect || model.Tool == InkTool.Ellipse); }
        }

        bool EnabledFor(Item item)
        {
            switch (item.Key)
            {
                case "outline":
                case "solid": return !model.IsPolyline && (model.Tool == InkTool.Rect || model.Tool == InkTool.Ellipse);
                case "undo": return model.IsPolyline || model.CanUndo;
                case "redo": return !model.IsPolyline && model.CanRedo;
                case "clear": return model.HasInk;
                default: return true;
            }
        }

        static int Next(int value, int[] values)
        {
            foreach (int v in values) if (v > value) return v;
            return values[0];
        }
        void InvokeItem(Item item)
        {
            if (!EnabledFor(item)) return;
            string action = "style";
            if (item.Tool.HasValue) { model.Tool = item.Tool.Value; action = "tool"; }
            else switch (item.Key)
            {
                case "color": model.Color = Swatches[item.ColorIndex]; break;
                case "outline": model.Fill = false; break;
                case "solid": model.Fill = true; break;
                case "width": model.Width = Next(model.Width, Weights); break;
                case "font": model.FontSize = Next(model.FontSize, Sizes); break;
                default: action = item.Key; break;
            }
            command(action);
            RefreshState();
        }

        Item Hit(Point p)
        {
            foreach (Item item in items) if (item.Box.Contains(p.X / scale, p.Y / scale)) return item;
            return null;
        }

        // Geometry only. The editor routes wheel messages for a visible toolbar;
        // no prior click, mouse-move notification, focus change or HWND is needed.
        internal string WheelTarget(Point screenPoint)
        {
            if (IsDisposed || Disposing || !Bounds.Contains(screenPoint)) return null;
            Item item = Hit(new Point(screenPoint.X - Left, screenPoint.Y - Top));
            return item != null && (item.Key == "width" || item.Key == "font") ? item.Key : null;
        }

        void Track(Item item)
        {
            if (item == hot) return;
            HideHint();
            hot = item;
            Cursor = hot == null ? Cursors.SizeAll : EnabledFor(hot) ? Cursors.Hand : Cursors.Default;
            if (hot != null && down == null) tips.Start();
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) { Track(Hit(e.Location)); return; }
            Point p = PointToScreen(e.Location);
            Screen screen = Screen.FromPoint(p);
            if (monitor != screen.DeviceName) Fit(screen);
            MoveInside(screen.WorkingArea, p.X - Px(grab.X), p.Y - Px(grab.Y));
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            if (!dragging) Track(null);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            HideHint();
            down = hot = Hit(e.Location);
            dragging = down == null;
            grab = new PointF(e.X / scale, e.Y / scale);
            Capture = true;
            if (dragging) Cursor = Cursors.SizeAll;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Item clicked = down;
            ResetPress();
            Capture = false;
            if (clicked != null && Hit(e.Location) == clicked) InvokeItem(clicked);
        }
        void ResetPress()
        {
            down = null;
            dragging = false;
            Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && (dragging || down != null)) ResetPress();
            base.OnMouseCaptureChanged(e);
        }

        // The hint has its own excluded HWND so hovering over a live tool does
        // not place the keyboard shortcut or its background in the recording.
        sealed class InkToolTip : Form
        {
            readonly bool live;
            Font face;
            int padX, padY;
            const TextFormatFlags TextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            internal InkToolTip(bool live)
            {
                this.live = live;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                FormBorderStyle = FormBorderStyle.None;
                AutoScaleMode = AutoScaleMode.None;
                BackColor = TextInk;
                ForeColor = Color.White;
                DoubleBuffered = true;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams p = base.CreateParams; p.ExStyle |= NoActivate; return p; }
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                if (live) SetWindowDisplayAffinity(Handle, 0x11);
            }
            internal Size Measure(string text, float scale, int maxWidth)
            {
                if (face == null || Math.Abs(face.Size - 12.5f * scale) > .01f)
                {
                    if (face != null) face.Dispose();
                    face = new Font("Microsoft YaHei UI", 12.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
                }
                Text = text;
                padX = (int)Math.Ceiling(10 * scale);
                padY = (int)Math.Ceiling(6 * scale);
                int available = Math.Max(1, maxWidth - 2 * padX);
                Size size = TextRenderer.MeasureText(text, face, new Size(available, int.MaxValue), TextFlags);
                int width = Math.Min(available, size.Width + 2);
                // Layout and draw with the same wrapping rules, including CJK line breaks.
                size = TextRenderer.MeasureText(text, face, new Size(width, int.MaxValue), TextFlags);
                return new Size(width + 2 * padX, size.Height + 2 * padY);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Rectangle body = Rectangle.Inflate(ClientRectangle, -padX, -padY);
                TextRenderer.DrawText(e.Graphics, Text, face, body, ForeColor, TextFlags);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing && face != null) { face.Dispose(); face = null; }
                base.Dispose(disposing);
            }
        }

        void HideHint()
        {
            tips.Stop();
            if (hint != null && !hint.IsDisposed) hint.Hide();
        }
        string HintText(Item item)
        {
            if (item.Key == "outline" || item.Key == "solid")
            {
                if (model.IsPolyline)
                    return "折线已选 " + model.VertexCount + " 个点，单击添加下一点\n双击结束，Ctrl + Z 回退上一点";
                if (!EnabledFor(item)) return "选择矩形或椭圆后可切换空心、实心";
            }
            if (model.IsPolyline && item.Key == "undo") return "回退上一点  Ctrl + Z";
            if (model.IsPolyline && item.Key == "redo") return "绘制折线时暂不能重做";
            if (SolidShape && item.Key == "width")
                return "滚轮调默认粗细，单击切换常用值\n实心图形的外观不会改变";
            if (item.Tool == InkTool.Number) return item.Hint + "    下一个 " + model.NextNumber;
            if (item.Tool == InkTool.Rect || item.Tool == InkTool.Ellipse)
                return item.Hint + "\n空心图形在绘制中或刚画完可用滚轮调粗细\n实心图形不能调粗细";
            if (item.Tool == InkTool.Line || item.Tool == InkTool.Arrow ||
                item.Tool == InkTool.Pen || item.Tool == InkTool.Highlight)
                return item.Hint + "\n绘制中或刚画完，可用滚轮调粗细";
            return item.Hint;
        }

        void ShowHint(object sender, EventArgs e)
        {
            tips.Stop();
            if (hot == null || down != null || dragging || !Visible) return;
            if (hint == null || hint.IsDisposed) hint = new InkToolTip(live);
            Rectangle work = Screen.FromRectangle(Bounds).WorkingArea;
            Size size = hint.Measure(HintText(hot), scale, work.Width - 6);
            int w = size.Width, h = size.Height;
            int x = Left + Px(hot.Box.Left + hot.Box.Width / 2) - w / 2;
            int y = Top - h - Px(6);
            if (y < work.Top) y = Bottom + Px(6);
            hint.Bounds = new Rectangle(Limit(x, work.Left, work.Right - w), Limit(y, work.Top, work.Bottom - h), w, h);
            if (!hint.Visible) hint.Show(this);
            hint.Invalidate();
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
        static void Box(Graphics g, RectangleF rect, float radius, Color fill, Color border)
        {
            using (GraphicsPath path = Rounded(rect, radius))
            {
                if (!fill.IsEmpty) using (Brush b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!border.IsEmpty) using (Pen p = new Pen(border)) g.DrawPath(p, path);
            }
        }
        static void Caption(Graphics g, string s, float size, RectangleF rect, Color color, bool strong)
        {
            using (Font font = new Font("Microsoft YaHei UI", size, strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (Brush brush = new SolidBrush(color))
            using (StringFormat fmt = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(s, font, brush, rect, fmt);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (Brush wash = new SolidBrush(Color.FromArgb(248, 250, 254)))
                g.FillRectangle(wash, 0, 42, designWidth, 42);
            using (Pen p = new Pen(Rule))
            {
                g.DrawLine(p, 1, 42, designWidth - 1, 42);
                foreach (float x in dividers) g.DrawLine(p, x, 12, x, 30);
                g.DrawLine(p, fillX + 122, 52, fillX + 122, 73);
            }
            using (Brush grip = new SolidBrush(Color.FromArgb(150, 169, 194)))
                for (int i = 0; i < 6; ++i) g.FillEllipse(grip, 10 + 5 * (i % 2), 14 + 6 * (i / 2), 2.6f, 2.6f);
            RectangleF fillBox = new RectangleF(fillX, 49, 112, 27);
            if (model.IsPolyline)
            {
                Box(g, fillBox, 6, Hover, Color.FromArgb(192, 214, 250));
                using (Brush dot = new SolidBrush(Blue)) g.FillEllipse(dot, fillX + 8, 59.5f, 6, 6);
                Caption(g, "折线 · 双击结束", 12, new RectangleF(fillX + 16, 49, 93, 27), Blue, true);
            }
            else Box(g, fillBox, 6, Color.White, Rule);
            foreach (Item item in items) PaintItem(g, item);
            Box(g, new RectangleF(.6f, .6f, designWidth - 1.2f, BarHeight - 1.2f), 8.5f, Color.Empty, Color.FromArgb(181, 198, 220));
        }

        void PaintWheelField(Graphics g, Item item, bool over, bool pressed)
        {
            RectangleF r = item.Box;
            bool width = item.Key == "width";
            float x = r.Left, y = r.Top + r.Height / 2;
            Color tone = over ? Blue : TextInk;
            Color edge = over ? Blue : Color.FromArgb(182, 200, 223);
            Box(g, r, 6, pressed ? Color.FromArgb(213, 230, 255) : over ? Hover : Color.White, edge);
            Caption(g, width ? "粗细" : "字号", 12, new RectangleF(x + 4, r.Y, 34, r.Height),
                over ? Blue : Muted, false);
            using (Pen divider = new Pen(over ? Color.FromArgb(183, 205, 243) : Rule))
                g.DrawLine(divider, x + 41, y - 7, x + 41, y + 7);
            if (width)
            {
                using (Pen line = new Pen(tone, model.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(line, x + 54, y, x + 66, y);
            }
            else Caption(g, "Aa", 13, new RectangleF(x + 46, r.Y, 28, r.Height), over ? Blue : Muted, false);
            Caption(g, (width ? model.Width : model.FontSize).ToString(), 13,
                new RectangleF(x + 72, r.Y, 32, r.Height), tone, true);

            // A single mouse glyph marks the full field as a wheel target.
            Box(g, new RectangleF(r.Right - 17, y - 7.5f, 10, 15), 5, Color.Empty,
                over ? Blue : Color.FromArgb(118, 139, 165));
            using (Pen wheel = new Pen(Blue, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(wheel, r.Right - 12, y - 4, r.Right - 12, y - 1);
        }

        void PaintItem(Graphics g, Item item)
        {
            RectangleF r = item.Box;
            float x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
            bool enabled = EnabledFor(item), over = hot == item && enabled;
            bool pressed = over && down == item;
            if (item.Key == "width" || item.Key == "font")
            {
                PaintWheelField(g, item, over, pressed);
                return;
            }
            if (item.Key == "outline" || item.Key == "solid")
            {
                if (model.IsPolyline) return;
                bool solid = item.Key == "solid";
                bool selected = model.Fill == solid;
                Color tone = !enabled ? Color.FromArgb(157, 170, 189) : selected || over ? Blue : TextInk;
                if (selected || over)
                {
                    Color bg = !enabled ? Color.FromArgb(239, 243, 249) :
                        pressed || selected ? Color.FromArgb(213, 230, 255) : Hover;
                    Box(g, r, 6, bg, selected && enabled ? Color.FromArgb(157, 194, 251) : Color.Empty);
                }
                bool oval = model.Tool == InkTool.Ellipse;
                RectangleF shape = new RectangleF(r.X + 7, y - 5, 12, 10);
                using (Pen edge = new Pen(tone, 1.5f))
                using (Brush fill = new SolidBrush(tone))
                {
                    if (oval)
                    {
                        if (solid) g.FillEllipse(fill, shape);
                        g.DrawEllipse(edge, shape);
                    }
                    else
                    {
                        if (solid) g.FillRectangle(fill, shape);
                        g.DrawRectangle(edge, shape.X, shape.Y, shape.Width, shape.Height);
                    }
                }
                Caption(g, solid ? "实心" : "空心", 12, new RectangleF(r.X + 21, r.Y, 32, r.Height),
                    tone, selected && enabled);
                return;
            }
            if (item.ColorIndex >= 0)
            {
                Color color = Swatches[item.ColorIndex];
                bool selected = model.Color.ToArgb() == color.ToArgb();
                float d = over ? 19 : 17;
                using (Brush brush = new SolidBrush(color)) g.FillEllipse(brush, x - d / 2, y - d / 2, d, d);
                if (color == Color.White)
                    using (Pen p = new Pen(Color.FromArgb(180, 196, 217))) g.DrawEllipse(p, x - d / 2, y - d / 2, d, d);
                if (selected || over)
                    using (Pen p = new Pen(selected ? Blue : Color.FromArgb(157, 181, 224), selected ? 2 : 1))
                        g.DrawEllipse(p, x - 11, y - 11, 22, 22);
                if (selected)
                    using (Pen p = new Pen(item.ColorIndex == 2 || item.ColorIndex == 9 ? TextInk : Color.White, 1.8f))
                        g.DrawLines(p, new[] { new PointF(x-4,y), new PointF(x-1,y+3), new PointF(x+4,y-3) });
                return;
            }
            bool active = item.Tool == model.Tool;
            bool primary = item.Key == "copy" || (live && item.Key == "close");
            bool danger = item.Key == "close" || item.Key == "clear";
            Color ink = !enabled ? Color.FromArgb(183, 194, 209) : primary ? Color.White :
                (danger && over ? Color.FromArgb(201, 52, 64) : active || over ? Blue : TextInk);
            if (primary || active || over)
            {
                Color fill = primary ? (over ? Color.FromArgb(21, 77, 197) : Blue) :
                    (danger ? Color.FromArgb(255, 234, 234) : pressed || active ? Color.FromArgb(213, 230, 255) : Hover);
                Box(g, r, 6, fill, active ? Color.FromArgb(157, 194, 251) : Color.Empty);
            }
            if (primary)
            {
                Symbol(g, live ? "done" : "copy", r.Left + 17, y, ink);
                Caption(g, live ? "完成标注" : "复制", 13, new RectangleF(r.Left + 28, r.Top, r.Width - 34, r.Height), ink, true);
            }
            else if (live && (item.Key == "undo" || item.Key == "redo" || item.Key == "clear"))
            {
                Symbol(g, item.Key, r.Left + 15, y, ink);
                Caption(g, item.Key == "undo" ? "撤销" : item.Key == "redo" ? "重做" : "清空",
                    12, new RectangleF(r.Left + 26, r.Top, 32, r.Height), ink, false);
            }
            else Symbol(g, item.Key, x, y, ink);
        }

        // Original line drawings on a shared 20-unit grid.
        void Symbol(Graphics g, string name, float cx, float cy, Color color)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(cx - 10, cy - 10);
            using (Pen p = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (Brush b = new SolidBrush(color))
            {
                switch (name)
                {
                    case "pointer":
                        g.DrawPolygon(p, new[] { new Point(3,2), new Point(17,9), new Point(11,11), new Point(9,17) }); break;
                    case "rect":
                        if (model.Fill) g.FillRectangle(b, 2, 4, 16, 12);
                        g.DrawRectangle(p, 2, 4, 16, 12); break;
                    case "ellipse":
                        if (model.Fill) g.FillEllipse(b, 2, 3, 16, 14);
                        g.DrawEllipse(p, 2, 3, 16, 14); break;
                    case "line":
                        if (model.IsPolyline)
                        {
                            Point[] path = { new Point(2, 15), new Point(7, 5), new Point(13, 14), new Point(18, 4) };
                            g.DrawLines(p, path);
                            foreach (Point point in path) g.FillEllipse(b, point.X - 2, point.Y - 2, 4, 4);
                        }
                        else
                        {
                            g.DrawLine(p, 3, 17, 17, 3);
                            g.FillEllipse(b, 1, 15, 4, 4);
                            g.FillEllipse(b, 15, 1, 4, 4);
                        }
                        break;
                    case "arrow":
                        g.DrawLine(p, 3, 17, 17, 3);
                        g.DrawLines(p, new[] { new Point(9,3), new Point(17,3), new Point(17,11) }); break;
                    case "pen":
                        g.DrawPolygon(p, new[] { new Point(2,18), new Point(3,13), new Point(14,2), new Point(18,6), new Point(7,17) });
                        g.DrawLine(p, 11, 5, 15, 9); g.DrawLine(p, 3, 13, 7, 17); break;
                    case "highlight":
                        g.DrawPolygon(p, new[] { new Point(4,11), new Point(13,2), new Point(18,7), new Point(9,16) });
                        g.DrawLines(p, new[] { new Point(5,12), new Point(2,16), new Point(6,16), new Point(8,15) });
                        g.FillRectangle(b, 2, 17, 16, 2); break;
                    case "number":
                        int n = model.NextNumber;
                        g.DrawEllipse(p, 2, 2, 16, 16);
                        Caption(g, n > 99 ? "#" : n.ToString(), n >= 10 ? 9 : 12, new RectangleF(0,0,20,20), color, true); break;
                    case "text":
                        g.DrawLines(p, new[] { new Point(3,6), new Point(3,3), new Point(17,3), new Point(17,6) });
                        g.DrawLine(p, 10, 3, 10, 17); g.DrawLine(p, 7, 17, 13, 17); break;
                    case "mosaic":
                        for (int i = 0; i < 9; ++i)
                        {
                            int x = 2 + (i % 3) * 6, y = 2 + (i / 3) * 6;
                            if ((i & 1) == 0) g.FillRectangle(b, x, y, 4, 4);
                            else g.DrawRectangle(p, x + 1, y + 1, 2, 2);
                        }
                        break;
                    case "eraser":
                        g.DrawPolygon(p, new[] { new Point(2,12), new Point(12,2), new Point(18,8), new Point(9,17), new Point(7,17) });
                        g.DrawLine(p, 6, 8, 12, 14); g.DrawLine(p, 8, 17, 18, 17); break;
                    case "undo": case "redo":
                        if (name == "redo") { g.TranslateTransform(20, 0); g.ScaleTransform(-1, 1); }
                        g.DrawBezier(p, 17, 16, 17, 5, 11, 6, 3, 6);
                        g.DrawLines(p, new[] { new Point(7,2), new Point(3,6), new Point(7,10) }); break;
                    case "clear":
                        g.DrawLine(p, 2, 5, 18, 5); g.DrawLine(p, 7, 2, 13, 2);
                        g.DrawLines(p, new[] { new Point(4,5), new Point(5,18), new Point(15,18), new Point(16,5) });
                        g.DrawLine(p, 8, 9, 8, 14); g.DrawLine(p, 12, 9, 12, 14); break;
                    case "save":
                        g.DrawLine(p, 10, 2, 10, 13);
                        g.DrawLines(p, new[] { new Point(5,8), new Point(10,13), new Point(15,8) });
                        g.DrawLines(p, new[] { new Point(2,13), new Point(2,17), new Point(18,17), new Point(18,13) }); break;
                    case "copy":
                        g.DrawRectangle(p, 7, 6, 10, 12);
                        g.DrawLines(p, new[] { new Point(4,14), new Point(3,14), new Point(3,2), new Point(13,2), new Point(13,3) }); break;
                    case "pin":
                        g.DrawLine(p, 10, 2, 18, 10);
                        g.DrawLines(p, new[] { new Point(11,3), new Point(8,7), new Point(4,8), new Point(12,16), new Point(13,12), new Point(17,9) });
                        g.DrawLine(p, 8, 12, 2, 18); break;
                    case "done": g.DrawLines(p, new[] { new Point(3,10), new Point(8,15), new Point(17,5) }); break;
                    case "close": g.DrawLine(p, 4, 4, 16, 16); g.DrawLine(p, 16, 4, 4, 16); break;
                }
            }
            g.Restore(state);
        }
    }
}
