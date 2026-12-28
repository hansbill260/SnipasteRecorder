using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using Rgba = System.Drawing.Color;

namespace SnipasteRecorder
{
    internal enum InkTool
    {
        Pointer, Rect, Ellipse, Line, Arrow, Pen, Highlight, Number, Text, Mosaic, Eraser
    }

    // Positions are canvas pixels. Width and FontSize are logical units.
    // Each committed mark retains its own style, never the background pixels.
    internal sealed class InkModel
    {
        sealed class Mark
        {
            internal InkTool Tool;
            internal Point A, B, Offset;
            internal float Thickness, Em;
            internal int LogicalWidth;
            internal bool Solid;
            internal Color Ink;
            internal List<Point> Points;
            internal string Text;
            internal SizeF TextSize;
            internal int Number;

            // A committed stroke is immutable; moving it reuses its point list.
            internal Mark Copy() { return (Mark)MemberwiseClone(); }
            internal void SetWidth(int width, float scale)
            {
                LogicalWidth = width;
                Thickness = (Tool == InkTool.Highlight ? 6 + 3 * width : width) * scale;
            }
            internal Rectangle Box
            {
                get
                {
                    return Rectangle.FromLTRB(Math.Min(A.X, B.X), Math.Min(A.Y, B.Y),
                        Math.Max(A.X, B.X), Math.Max(A.Y, B.Y));
                }
            }
            internal bool SingleDot { get { return Points != null && Points.Count == 1 && A == B; } }
            internal bool Filled
            {
                get
                {
                    return Solid || SingleDot || Tool == InkTool.Arrow || Tool == InkTool.Text ||
                        Tool == InkTool.Mosaic || Tool == InkTool.Number;
                }
            }
            internal bool Valid
            {
                get
                {
                    if (Tool == InkTool.Rect || Tool == InkTool.Ellipse || Tool == InkTool.Mosaic)
                        return A.X != B.X && A.Y != B.Y;
                    return Points != null || Tool != InkTool.Line && Tool != InkTool.Arrow || A != B;
                }
            }
        }

        // History snapshots share all unchanged strokes. Each drag, including an
        // eraser pass across several marks, produces just one undo entry.
        const int HistoryLimit = 128;
        readonly List<List<Mark>> undo = new List<List<Mark>>();
        readonly List<List<Mark>> redo = new List<List<Mark>>();
        List<Mark> marks = new List<Mark>(), before;
        readonly float scale;
        int width = 3, fontSize = 20;
        bool fill, resizing;
        InkTool tool, action;
        Mark draft;
        Point anchor, previous, initialOffset;

        internal InkModel(float scale)
        {
            this.scale = scale > 0 && !float.IsInfinity(scale) ? scale : 1f;
            Tool = InkTool.Rect;
            Color = Rgba.FromArgb(230, 44, 56);
        }

        internal InkTool Tool
        {
            get { return tool; }
            set { if (tool != value) resizing = false; tool = value; }
        }
        internal Color Color { get; set; }
        internal int Width
        {
            get { return width; }
            set { width = Math.Max(1, Math.Min(12, value)); UpdateDraft(); }
        }
        internal bool Fill
        {
            get { return fill; }
            set { fill = value; UpdateDraft(); }
        }
        internal int FontSize { get { return fontSize; } set { fontSize = Math.Max(6, Math.Min(256, value)); } }
        internal bool CanUndo { get { return undo.Count != 0; } }
        internal bool CanRedo { get { return redo.Count != 0; } }
        internal bool HasInk { get { return marks.Count != 0; } }
        internal bool Drawing { get { return before != null; } }
        internal bool IsPolyline { get { return action == InkTool.Line && draft != null && draft.Points != null; } }
        internal int VertexCount { get { return IsPolyline ? draft.Points.Count : 0; } }
        internal object StateToken { get { return marks; } }
        internal int NextNumber
        {
            get
            {
                int next = 1;
                foreach (Mark m in marks) next = Math.Max(next, m.Number + 1);
                return next;
            }
        }

        void Edit()
        {
            resizing = false;
            before = marks;
            marks = new List<Mark>(before);
        }

        void Commit()
        {
            if (undo.Count == HistoryLimit) undo.RemoveAt(0);
            undo.Add(before);
            redo.Clear();
            before = null;
            draft = null;
        }

        internal void Cancel()
        {
            if (Drawing) marks = before;
            before = null;
            draft = null;
        }

        void Restore(List<List<Mark>> from, List<List<Mark>> to)
        {
            if (Drawing) { Cancel(); return; }
            if (from.Count == 0) return;
            resizing = false;
            to.Add(marks);
            marks = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
        }

        internal void Undo() { Restore(undo, redo); }
        internal void Redo() { Restore(redo, undo); }
        internal void Clear()
        {
            Cancel();
            if (!HasInk) return;
            Edit();
            marks.Clear();
            Commit();
        }

        void UpdateDraft()
        {
            // Pointer also uses a draft, but it only translates a committed mark.
            if (draft == null || action == InkTool.Pointer) return;
            draft.SetWidth(Width, scale);
            draft.Solid = Fill && (action == InkTool.Rect || action == InkTool.Ellipse);
        }

        internal bool ResizeLast(int steps)
        {
            if (Drawing || !HasInk) return false;
            int last = marks.Count - 1;
            Mark old = marks[last];
            if (old.Tool != Tool || old.Solid) return false;
            if (Tool != InkTool.Line && Tool != InkTool.Arrow && Tool != InkTool.Pen &&
                Tool != InkTool.Highlight && Tool != InkTool.Rect && Tool != InkTool.Ellipse) return false;

            Width = old.LogicalWidth + Math.Max(-12, Math.Min(12, steps));
            if (Width == old.LogicalWidth) return true;
            Mark replacement = old.Copy();
            replacement.SetWidth(Width, scale);
            if (!resizing)
            {
                Edit();
                marks[last] = replacement;
                Commit();
                resizing = true;
            }
            else
            {
                // Keep the original snapshot for the entire run of wheel ticks.
                // Returning to the original width removes the redundant undo step.
                List<Mark> original = undo[undo.Count - 1];
                if (Width == original[last].LogicalWidth)
                {
                    marks = original;
                    undo.RemoveAt(undo.Count - 1);
                    resizing = false;
                }
                else
                {
                    marks = new List<Mark>(marks);
                    marks[last] = replacement;
                }
            }
            return true;
        }

        Mark NewMark(InkTool tool, Point p)
        {
            var m = new Mark { A = p, B = p, Tool = tool, Ink = Color,
                Em = FontSize * scale };
            if (tool == InkTool.Number) m.Number = NextNumber;
            if (tool == InkTool.Pen || tool == InkTool.Highlight) m.Points = new List<Point> { p };
            if (tool == InkTool.Highlight)
                m.Ink = Rgba.FromArgb(Math.Min(100, (int)Color.A), Color);
            return m;
        }

        Mark NewText(Point p, string text)
        {
            Mark m = NewMark(InkTool.Text, p);
            m.Text = text;
            using (var tiny = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(tiny))
            using (Font font = MakeFont(m.Em, false))
            using (StringFormat fmt = StringFormat.GenericTypographic)
                m.TextSize = g.MeasureString(text, font, PointF.Empty, fmt);
            return m;
        }

        internal void TextAt(Point p, string text)
        {
            Cancel();
            if (String.IsNullOrWhiteSpace(text)) return;
            Mark m = NewText(p, text);
            Edit();
            marks.Add(m);
            Commit();
        }

        int TextIndexAt(Point hit)
        {
            var committed = before ?? marks;
            for (int i = committed.Count - 1; i >= 0; --i)
            {
                Mark m = committed[i];
                if (m.Tool == InkTool.Text && Hit(m, hit, hit, 2 * scale)) return i;
            }
            return -1;
        }

        internal bool TryGetText(Point hit, out int index, out Point at, out string value,
            out int size, out Color color)
        {
            index = TextIndexAt(hit);
            if (index >= 0)
            {
                Mark m = (before ?? marks)[index];
                at = m.A;
                at.Offset(m.Offset);
                value = m.Text;
                size = (int)Math.Round(m.Em / scale);
                color = m.Ink;
                return true;
            }
            at = Point.Empty;
            value = String.Empty;
            size = 0;
            color = Rgba.Empty;
            return false;
        }

        internal void ReplaceText(int index, string value)
        {
            var committed = before ?? marks;
            if (String.IsNullOrWhiteSpace(value) || index < 0 || index >= committed.Count) return;
            Mark old = committed[index];
            if (old.Tool != InkTool.Text || (old.Text == value && old.Em == FontSize * scale &&
                old.Ink.ToArgb() == Color.ToArgb())) return;
            Mark replacement = NewText(old.A, value);
            replacement.Offset = old.Offset;
            Cancel();
            Edit();
            marks[index] = replacement;
            Commit();
        }

        void BeginMove(Point p, int index)
        {
            action = InkTool.Pointer;
            anchor = previous = p;
            Edit();
            draft = marks[index].Copy();
            initialOffset = draft.Offset;
            marks[index] = draft;
        }

        internal bool BeginTextMove(Point p)
        {
            if (Drawing || (Tool != InkTool.Text && Tool != InkTool.Pointer)) return false;
            int index = TextIndexAt(p);
            if (index < 0) return false;
            BeginMove(p, index);
            return true;
        }

        internal void Begin(Point p)
        {
            Cancel();
            action = Tool;
            if (action == InkTool.Text) return;
            if (action == InkTool.Pointer)
            {
                for (int i = marks.Count - 1; i >= 0; i--)
                {
                    if (!Hit(marks[i], p, p, 4 * scale)) continue;
                    BeginMove(p, i);
                    return;
                }
                return;
            }
            anchor = previous = p;
            Edit();
            if (action == InkTool.Eraser) { Erase(p, p); return; }
            draft = NewMark(action, p);
            UpdateDraft();
            marks.Add(draft);
        }

        static Point Snap(Point origin, Point p, bool square)
        {
            int x = p.X - origin.X, y = p.Y - origin.Y;
            int w = Math.Abs(x), h = Math.Abs(y);
            if (!square && h < w * 0.41421356) return new Point(p.X, origin.Y);
            if (!square && w < h * 0.41421356) return new Point(origin.X, p.Y);
            int side = square ? Math.Max(w, h) : (w + h) / 2;
            return new Point(origin.X + (x < 0 ? -side : side), origin.Y + (y < 0 ? -side : side));
        }

        // For polylines Points contains only accepted vertices. B follows the
        // cursor until the next click, so it is safe to discard on finish.
        internal void StartPolyline()
        {
            if (action != InkTool.Line || draft == null || IsPolyline) return;
            draft.B = draft.A;
            draft.Points = new List<Point> { draft.A };
        }

        internal void AddVertex(Point p, bool shift)
        {
            if (!IsPolyline) return;
            Move(p, shift);
            if (draft.B != draft.Points[VertexCount - 1]) draft.Points.Add(draft.B);
        }

        internal void HidePreview()
        {
            if (IsPolyline) draft.B = draft.Points[VertexCount - 1];
        }

        internal void RemoveVertex()
        {
            if (!IsPolyline) return;
            if (VertexCount == 1) { Cancel(); return; }
            draft.Points.RemoveAt(VertexCount - 1);
            HidePreview();
        }

        internal void FinishPolyline()
        {
            if (!IsPolyline) return;
            if (VertexCount < 2) { Cancel(); return; }
            HidePreview();
            Commit();
        }

        internal void Move(Point p, bool shift)
        {
            if (!Drawing) return;
            if (IsPolyline)
            {
                draft.B = shift ? Snap(draft.Points[VertexCount - 1], p, false) : p;
                return;
            }
            if (action == InkTool.Eraser)
            {
                if (previous != p) Erase(previous, p);
                previous = p;
                return;
            }
            if (action == InkTool.Pointer)
            {
                int dx = p.X - anchor.X, dy = p.Y - anchor.Y;
                if (shift) { if (Math.Abs(dx) >= Math.Abs(dy)) dy = 0; else dx = 0; }
                draft.Offset = new Point(initialOffset.X + dx, initialOffset.Y + dy);
                return;
            }
            if (action == InkTool.Number) { draft.A = draft.B = p; return; }
            if (shift) p = Snap(anchor, p, action == InkTool.Rect ||
                action == InkTool.Ellipse || action == InkTool.Mosaic);
            if (draft.Points != null)
            {
                if (shift && draft.Points.Count > 1) draft.Points.RemoveRange(1, draft.Points.Count - 1);
                if (draft.Points[draft.Points.Count - 1] != p) draft.Points.Add(p);
            }
            draft.B = p;
        }

        internal void End(Point p, bool shift)
        {
            if (!Drawing || IsPolyline) return;
            Move(p, shift);
            bool changed = action == InkTool.Eraser ? marks.Count != before.Count :
                action == InkTool.Pointer ? draft.Offset != initialOffset : draft.Valid;
            if (changed) Commit(); else Cancel();
        }

        void Erase(Point a, Point b)
        {
            float radius = Math.Max(5f, Width * 1.5f) * scale;
            for (int i = marks.Count - 1; i >= 0; --i)
                if (Hit(marks[i], a, b, radius)) marks.RemoveAt(i);
        }

        bool Hit(Mark m, Point a, Point b, float margin)
        {
            a.Offset(-m.Offset.X, -m.Offset.Y);
            b.Offset(-m.Offset.X, -m.Offset.Y);
            float reach = margin + (m.Filled ? 0 : m.Thickness * .5f);
            using (GraphicsPath path = Shape(m))
            using (var pen = RoundPen(Rgba.Black, 2 * reach))
            {
                RectangleF bounds = path.GetBounds();
                bounds.Inflate(reach, reach);
                if (Math.Max(a.X, b.X) < bounds.Left || Math.Min(a.X, b.X) > bounds.Right ||
                    Math.Max(a.Y, b.Y) < bounds.Top || Math.Min(a.Y, b.Y) > bounds.Bottom) return false;
                int dx = b.X - a.X, dy = b.Y - a.Y;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / reach));
                for (int i = 0; i <= steps; i++)
                {
                    PointF p = new PointF(a.X + dx * (float)i / steps, a.Y + dy * (float)i / steps);
                    if ((m.Filled && path.IsVisible(p)) || path.IsOutlineVisible(p, pen)) return true;
                }
            }
            return false;
        }

        static Pen RoundPen(Color color, float size)
        {
            return new Pen(color, size) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        }

        static Font MakeFont(float em, bool bold)
        {
            return new Font("Microsoft YaHei UI", em, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        GraphicsPath Shape(Mark m)
        {
            var path = new GraphicsPath();
            if (m.Tool == InkTool.Number || m.SingleDot)
            {
                float r = m.SingleDot ? m.Thickness / 2 : Math.Max(10 * scale, .8f * m.Em);
                path.AddEllipse(m.A.X - r, m.A.Y - r, 2 * r, 2 * r);
            }
            else if (m.Tool == InkTool.Text) path.AddRectangle(new RectangleF(m.A, m.TextSize));
            else if (m.Tool == InkTool.Mosaic || m.Tool == InkTool.Rect) path.AddRectangle(m.Box);
            else if (m.Tool == InkTool.Ellipse) path.AddEllipse(m.Box);
            else if (m.Tool == InkTool.Arrow)
            {
                float dx = m.B.X - m.A.X, dy = m.B.Y - m.A.Y;
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                float head = Math.Min(length * .75f, Math.Max(12 * scale, m.Thickness * 5));
                float wing = head * .48f, half = Math.Min(wing * .5f, m.Thickness * .5f);
                path.AddPolygon(new[] { new PointF(0, -half), new PointF(length - head * .8f, -half),
                    new PointF(length - head, -wing), new PointF(length, 0), new PointF(length - head, wing),
                    new PointF(length - head * .8f, half), new PointF(0, half) });
                using (var transform = new Matrix(dx / length, dy / length, -dy / length, dx / length, m.A.X, m.A.Y))
                    path.Transform(transform);
            }
            else if (m.Points != null)
            {
                if (m.Points.Count > 1) path.AddLines(m.Points.ToArray());
                Point last = m.Points[m.Points.Count - 1];
                if (m.Tool == InkTool.Line && last != m.B) path.AddLine(last, m.B);
            }
            else path.AddLine(m.A, m.B);
            return path;
        }

        static Color Contrast(Color color)
        {
            return color.R * 299 + color.G * 587 + color.B * 114 > 145000 ? Rgba.Black : Rgba.White;
        }

        void DrawNumber(Graphics g, Mark m, GraphicsPath path)
        {
            string text = m.Number.ToString(CultureInfo.InvariantCulture);
            Color ink = Contrast(m.Ink);
            using (var border = new Pen(ink, Math.Max(1, scale)))
            using (Font font = MakeFont(64, true))
            using (FontFamily family = font.FontFamily)
            using (var brush = new SolidBrush(ink))
            using (StringFormat fmt = StringFormat.GenericTypographic)
            using (var digits = new GraphicsPath())
            {
                g.DrawPath(border, path);
                // DrawString with a layout rectangle can drop the last digit even
                // with NoClip. Fit the complete unbounded outline inside the disk.
                digits.AddString(text, family, (int)font.Style, font.Size, PointF.Empty, fmt);
                RectangleF bounds = digits.GetBounds();
                float inner = Math.Max(1, path.GetBounds().Width - 2 * border.Width);
                float ratio = Math.Min(inner * .82f / bounds.Width, inner * .56f / bounds.Height);
                float x = m.A.X - (bounds.Left + bounds.Width / 2) * ratio;
                float y = m.A.Y - (bounds.Top + bounds.Height / 2) * ratio;
                using (var transform = new Matrix(ratio, 0, 0, ratio, x, y)) digits.Transform(transform);
                g.FillPath(brush, digits);
            }
        }

        void Mosaic(Graphics g, Bitmap background, Mark m)
        {
            if (background == null) return;
            Rectangle box = m.Box;
            box.Offset(m.Offset);
            box.Intersect(new Rectangle(Point.Empty, background.Size));
            if (box.Width <= 0 || box.Height <= 0) return;
            int block = Math.Max(2, (int)Math.Round(6 * scale + 2 * m.Thickness));
            using (var small = new Bitmap(Math.Max(1, box.Width / block), Math.Max(1, box.Height / block)))
            using (var wrap = new ImageAttributes())
            {
                wrap.SetWrapMode(WrapMode.TileFlipXY);
                using (Graphics reduce = Graphics.FromImage(small))
                {
                    reduce.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    reduce.PixelOffsetMode = PixelOffsetMode.Half;
                    reduce.DrawImage(background, new Rectangle(Point.Empty, small.Size),
                        box.X, box.Y, box.Width, box.Height, GraphicsUnit.Pixel, wrap);
                }
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(small, box, 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, wrap);
            }
        }

        internal void Draw(Graphics g, Bitmap background)
        {
            foreach (Mark m in marks)
            {
                if (!m.Valid) continue;
                GraphicsState state = g.Save();
                try
                {
                    if (m.Tool == InkTool.Mosaic) { Mosaic(g, background, m); continue; }
                    g.TranslateTransform(m.Offset.X, m.Offset.Y);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    if (m.Tool == InkTool.Text)
                    {
                        using (Font font = MakeFont(m.Em, false))
                        using (var brush = new SolidBrush(m.Ink))
                        using (StringFormat fmt = StringFormat.GenericTypographic)
                            g.DrawString(m.Text, font, brush, m.A, fmt);
                        continue;
                    }
                    using (GraphicsPath path = Shape(m))
                    {
                        if (m.Filled)
                        {
                            using (var brush = new SolidBrush(m.Ink)) g.FillPath(brush, path);
                            if (m.Tool == InkTool.Number) DrawNumber(g, m, path);
                        }
                        else using (Pen pen = RoundPen(m.Ink, m.Thickness)) g.DrawPath(pen, path);
                    }
                }
                finally { g.Restore(state); }
            }
        }
    }
}
