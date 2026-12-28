using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;

namespace SnipasteRecorder
{
    // Compile with AnnotationModel.cs. All rendering uses synthetic in-memory images.
    internal static class AnnotationModelTest
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        static void Drag(InkModel model, InkTool tool, int x, int y, int toX, int toY, bool shift = false)
        {
            model.Tool = tool;
            model.Begin(new Point(x, y));
            model.End(new Point(toX, toY), shift);
            Check(!model.Drawing, "unfinished " + tool);
        }

        static void Render(InkModel model, Bitmap target, Bitmap source = null)
        {
            using (Graphics g = Graphics.FromImage(target))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.None;
                g.InterpolationMode = InterpolationMode.Bilinear;
                model.Draw(g, source);
                using (Matrix t = g.Transform)
                    Check(t.IsIdentity && g.SmoothingMode == SmoothingMode.None &&
                        g.InterpolationMode == InterpolationMode.Bilinear, "graphics state leaked");
            }
        }

        static bool Painted(Bitmap target, int x, int y)
        {
            return target.GetPixel(x, y).A > 0;
        }

        static void History(Bitmap target)
        {
            var m = new InkModel(1);
            Check(!m.HasInk && !m.CanUndo && !m.CanRedo && m.NextNumber == 1, "initial state");
            m.Width = -1;
            Check(m.Width == 1, "minimum pen width");
            m.Width = 500;
            Check(m.Width == 12, "maximum pen width");
            m.Width = 3;
            Drag(m, InkTool.Arrow, 10, 10, 10, 10);
            Check(!m.HasInk && !m.CanUndo, "zero arrow");
            m.Tool = InkTool.Line;
            m.Begin(new Point(20, 20));
            m.Move(new Point(100, 27), true);
            Render(m, target);
            Check(m.Drawing && Painted(target, 90, 20) && !Painted(target, 90, 26), "line preview");
            m.Cancel();
            Check(!m.Drawing && !m.HasInk && !m.CanUndo, "cancel preview");
            Drag(m, InkTool.Line, 20, 20, 100, 27, true);
            Drag(m, InkTool.Arrow, 20, 60, 100, 60);
            Render(m, target);
            Check(Painted(target, 88, 64) && !Painted(target, 104, 60), "arrowhead");
            Drag(m, InkTool.Eraser, 50, 2, 50, 85);
            Check(!m.HasInk, "eraser skipped a stroke");
            m.Undo();
            Render(m, target);
            Check(Painted(target, 30, 20) && Painted(target, 30, 60), "erase grouped undo");
            Drag(m, InkTool.Eraser, 150, 80, 180, 80);
            Check(m.CanRedo, "empty eraser changed history");
            m.Redo();
            Check(!m.HasInk, "redo erase");
            m.Undo();
            m.Clear();
            Check(!m.HasInk && !m.CanRedo, "clear after undo");
            m.Undo();
            Check(m.HasInk, "undo clear");
        }

        static void Geometry(Bitmap target)
        {
            foreach (int scale in new[] { 1, 2 })
            {
                var m = new InkModel(scale) { Width = 4 };
                Drag(m, InkTool.Rect, 80, 80, 20, 50, true);
                Drag(m, InkTool.Ellipse, 110, 20, 150, 40, true);
                Render(m, target);
                Check(Painted(target, 50, 20) && Painted(target, 130, 60) &&
                    !Painted(target, 50, 50), "shift geometry");
                Check(Painted(target, 50, 23) == (scale == 2), "DPI stroke");
                Drag(m, InkTool.Number, 40, 120, 40, 120);
                Check(m.NextNumber == 2, "number");
                Drag(m, InkTool.Pointer, 40, 120, 130, 132, true);
                Render(m, target);
                Check(!Painted(target, 40, 120) && Painted(target, 130, 120), "move");
                m.Begin(new Point(130, 120));
                m.Move(new Point(210, 110), false);
                m.Cancel();
                Render(m, target);
                Check(Painted(target, 130, 120) && !Painted(target, 210, 110), "cancel move");
                m.Undo();
                Render(m, target);
                Check(Painted(target, 40, 120) && !Painted(target, 130, 120), "undo move");
                m.Undo();
                Check(m.NextNumber == 1, "number rollback");
            }
        }

        static void TestBrushes(Bitmap target)
        {
            var m = new InkModel(1) { Tool = InkTool.Pen };
            m.Begin(new Point(20, 20));
            m.Move(new Point(50, 40), false);
            m.End(new Point(80, 20), false);
            Drag(m, InkTool.Pen, 100, 20, 100, 20);
            Drag(m, InkTool.Highlight, 20, 60, 100, 60);
            m.TextAt(new Point(10, 85), "标注\nABC");
            Render(m, target);
            Check(Painted(target, 50, 40) && Painted(target, 100, 20), "freehand");
            int alpha = target.GetPixel(60, 60).A;
            Check(alpha > 0 && alpha < 255, "highlight");
            int letters = 0;
            for (int y = 85; y < 160; y++)
                for (int x = 10; x < 120; x++) if (Painted(target, x, y)) letters++;
            Check(letters > 50, "text");
        }

        static void DraftStyle(Bitmap target)
        {
            foreach (InkTool tool in new[] { InkTool.Rect, InkTool.Ellipse, InkTool.Line,
                InkTool.Arrow, InkTool.Pen, InkTool.Highlight })
            {
                bool shape = tool == InkTool.Rect || tool == InkTool.Ellipse;
                var m = new InkModel(1) { Tool = tool, Width = 1 };
                Point end = new Point(140, shape ? 100 : 40);
                int x = shape ? 80 : 45, y = tool == InkTool.Highlight ? 52 : 44;
                m.Begin(new Point(20, 40));
                m.Move(end, false);
                Render(m, target);
                Check(!Painted(target, x, y), "thin " + tool);
                m.Width = 12;
                Render(m, target);
                Check(Painted(target, x, y) && !m.CanUndo, "live width " + tool);
                m.End(end, false);
                m.Width = 1;
                Render(m, target);
                Check(Painted(target, x, y), "frozen width " + tool);
                m.Undo();
                Check(!m.HasInk, "width history " + tool);
            }
            foreach (InkTool tool in new[] { InkTool.Rect, InkTool.Ellipse })
            {
                var m = new InkModel(1) { Tool = tool, Color = Color.Blue };
                m.Begin(new Point(20, 20));
                m.Move(new Point(80, 80), false);
                m.Fill = true;
                Render(m, target);
                Check(target.GetPixel(50, 50).ToArgb() == Color.Blue.ToArgb(), "live fill " + tool);
                m.End(new Point(80, 80), false);
                m.Tool = InkTool.Pointer;
                m.Begin(new Point(50, 50));
                m.Width = 11;
                m.Fill = false;
                m.End(new Point(150, 50), false);
                Render(m, target);
                Check(!Painted(target, 50, 50) && Painted(target, 150, 50), "move solid " + tool);
                m.Width = 1;
                Drag(m, tool, 20, 20, 80, 80);
                Drag(m, InkTool.Eraser, 50, 50, 150, 50);
                Check(!m.HasInk, "sweep shapes " + tool);
                m.Undo();
                Drag(m, InkTool.Eraser, 50, 50, 50, 50);
                Drag(m, InkTool.Eraser, 150, 50, 150, 50);
                Render(m, target);
                Check(Painted(target, 50, 20) && !Painted(target, 150, 50), "solid hit " + tool);
                m.Undo();
                Render(m, target);
                Check(Painted(target, 150, 50), "undo solid erase " + tool);
            }
        }

        static void Polyline(Bitmap target)
        {
            var m = new InkModel(1) { Tool = InkTool.Line };
            var start = new Point(20, 20);
            object empty = m.StateToken;
            m.Begin(start);
            m.Move(new Point(21, 20), false);
            m.StartPolyline();
            Render(m, target);
            Check(m.IsPolyline && m.VertexCount == 1 && Painted(target, 20, 20), "polyline start");
            m.Move(new Point(80, 22), true);
            m.FinishPolyline();
            Check(m.StateToken == empty && !m.CanUndo, "preview-only finish");
            m.Begin(start);
            m.StartPolyline();
            m.AddVertex(new Point(80, 22), true);
            m.AddVertex(new Point(80, 20), false);
            m.Move(new Point(84, 80), true);
            Render(m, target);
            Check(m.VertexCount == 2 && Painted(target, 80, 70) && !Painted(target, 84, 79),
                "duplicate and snapped preview");
            m.HidePreview();
            Render(m, target);
            Check(Painted(target, 50, 20) && !Painted(target, 80, 70), "hide preview");
            m.RemoveVertex();
            Check(m.IsPolyline && m.VertexCount == 1, "remove vertex");
            m.RemoveVertex();
            Check(!m.Drawing && !m.HasInk && !m.CanUndo, "remove last vertex");
            m.Begin(start);
            m.StartPolyline();
            m.AddVertex(new Point(80, 20), false);
            m.Cancel();
            Check(m.StateToken == empty && !m.IsPolyline, "cancel polyline");
            m.Begin(start);
            m.StartPolyline();
            m.AddVertex(new Point(80, 20), false);
            m.AddVertex(new Point(84, 80), true);
            m.AddVertex(start, false);
            m.Move(new Point(20, 120), false);
            Check(m.VertexCount == 4 && !m.ResizeLast(2), "fixed vertex count");
            m.FinishPolyline();
            Render(m, target);
            Check(!m.Drawing && !m.IsPolyline && m.VertexCount == 0 &&
                Painted(target, 50, 50) && !Painted(target, 20, 90), "closed polyline, discard tail");
            m.Undo();
            Check(!m.HasInk && !m.CanUndo, "polyline single undo");
            m.Redo();
            Check(m.ResizeLast(7), "resize polyline");
            Render(m, target);
            Check(Painted(target, 50, 24) && Painted(target, 84, 50), "resize all segments");
            m.Undo();
            Drag(m, InkTool.Pointer, 50, 20, 130, 60);
            Render(m, target);
            Check(!Painted(target, 50, 50) && Painted(target, 130, 90) &&
                Painted(target, 160, 90), "move whole polyline");
            Drag(m, InkTool.Eraser, 130, 90, 130, 90);
            Check(!m.HasInk, "erase whole polyline");
            m.Undo();
            Check(m.HasInk, "restore erased polyline");
        }

        static void ResizeLast(Bitmap target)
        {
            foreach (InkTool tool in new[] { InkTool.Line, InkTool.Arrow, InkTool.Pen,
                InkTool.Highlight, InkTool.Rect, InkTool.Ellipse })
            {
                bool shape = tool == InkTool.Rect || tool == InkTool.Ellipse;
                var m = new InkModel(1.25f) { Width = 1 };
                Drag(m, tool, 20, 40, 140, shape ? 100 : 40);
                object thin = m.StateToken;
                m.Width = 10;
                Check(m.ResizeLast(-1) && m.Width == 1 && m.StateToken == thin, "lower bound " + tool);
                Check(m.ResizeLast(2) && m.Width == 3 && m.ResizeLast(9) && m.Width == 12,
                    "resize from original width " + tool);
                object thick = m.StateToken;
                Check(m.ResizeLast(1) && m.Width == 12 && m.StateToken == thick, "upper bound " + tool);
                int x = shape ? 80 : 45, y = tool == InkTool.Highlight ? 56 : 44;
                Render(m, target);
                Check(Painted(target, x, y), "resized pixels " + tool);
                m.Undo();
                Render(m, target);
                Check(!Painted(target, x, y) && m.StateToken == thin && m.CanRedo, "coalesced undo " + tool);
                m.Redo();
                Check(m.StateToken == thick, "coalesced redo " + tool);
                m.ResizeLast(-2);
                m.ResizeLast(2);
                Check(m.StateToken == thick, "no net resize " + tool);
                m.Undo();
                Check(m.StateToken == thin, "no redundant resize history " + tool);
                Check(m.ResizeLast(1) && m.Width == 2 && !m.CanRedo, "resize after undo " + tool);
            }
            var a = new InkModel(1);
            Check(!a.ResizeLast(1), "resize empty canvas");
            Drag(a, InkTool.Line, 20, 20, 80, 20);
            a.Fill = true;
            foreach (InkTool tool in new[] { InkTool.Rect, InkTool.Ellipse, InkTool.Number, InkTool.Mosaic, InkTool.Text })
            {
                if (tool == InkTool.Text) { a.Tool = tool; a.TextAt(Point.Empty, "text"); }
                else Drag(a, tool, 20, 20, 80, 80);
                object token = a.StateToken;
                Check(!a.ResizeLast(2), "ineligible " + tool);
                a.Tool = InkTool.Line;
                Check(!a.ResizeLast(2) && a.StateToken == token, "no search past last " + tool);
                a.Undo();
            }
        }

        static void EditText()
        {
            var m = new InkModel(1.25f) { Color = Color.Blue, FontSize = 17 };
            m.TextAt(new Point(10, 15), "A");
            Drag(m, InkTool.Pointer, 12, 17, 82, 57);
            m.TextAt(new Point(180, 80), "B");
            Point at, hit = new Point(82, 57);
            int id, size;
            string text;
            Color color;
            Check(!m.TryGetText(new Point(12, 17), out id, out at, out text, out size, out color), "old hit");
            Check(m.TryGetText(hit, out id, out at, out text, out size, out color) && id == 0 &&
                at == new Point(80, 55) && text == "A" && size == 17 && color == Color.Blue, "moved text");
            m.Color = Color.Green;
            m.FontSize = 24;
            m.ReplaceText(id, "ABCDE");
            Check(m.TryGetText(new Point(125, 57), out id, out at, out text, out size, out color) &&
                id == 0 && at == new Point(80, 55) && text == "ABCDE" && size == 24 &&
                color == Color.Green, "replace and remeasure");
            m.Undo();
            Check(m.TryGetText(hit, out id, out at, out text, out size, out color) &&
                text == "A" && size == 17 && color == Color.Blue, "undo edit");
            m.ReplaceText(id, "");
            m.Color = Color.FromArgb(Color.Blue.ToArgb());
            m.FontSize = 17;
            m.ReplaceText(id, "A");
            Check(m.CanRedo, "no-op text edit cleared redo");
            m.Redo();
            m.ReplaceText(id, "ABCDE");
            Check(m.TryGetText(hit, out id, out at, out text, out size, out color) && id == 0 &&
                text == "ABCDE" && size == 17 && color.ToArgb() == Color.Blue.ToArgb(), "restyle text");
            m.TextAt(at, "top");
            Check(m.TryGetText(hit, out id, out at, out text, out size, out color) &&
                id == 2 && text == "top", "topmost text");
        }

        static void MoveText()
        {
            foreach (InkTool tool in new[] { InkTool.Text, InkTool.Pointer })
            {
                var m = new InkModel(1.25f) { FontSize = 18, Color = Color.Blue };
                var start = new Point(12, 12);
                var end = new Point(112, 20);
                m.TextAt(new Point(10, 10), "下层");
                m.TextAt(new Point(10, 10), "上层");
                Drag(m, InkTool.Line, 10, 12, 90, 12);
                object original = m.StateToken;
                Check(!m.BeginTextMove(start) && !m.Drawing, "text move with other tool");
                m.Tool = tool;
                Check(!m.BeginTextMove(new Point(230, 155)) && !m.Drawing &&
                    m.StateToken == original, "text move miss");
                Check(m.BeginTextMove(start) && m.Drawing && m.Tool == tool, "text drag start");
                m.Move(end, false);
                Check(!m.BeginTextMove(start) && m.Drawing, "do not interrupt drag");
                m.Cancel();
                Check(m.StateToken == original && m.Tool == tool, "text drag cancel");
                Check(m.BeginTextMove(start), "text click");
                m.End(start, false);
                Check(m.StateToken == original, "click without motion");
                Check(m.BeginTextMove(start), "restart text move");
                m.Move(end, true);
                m.End(end, true);
                object moved = m.StateToken;
                int index, size;
                Point at;
                string text;
                Color color;
                Check(m.Tool == tool && !m.Drawing && m.TryGetText(start, out index, out at, out text,
                    out size, out color) && text == "下层", "move only topmost text");
                m.Undo();
                Check(m.StateToken == original && m.TryGetText(start, out index, out at, out text,
                    out size, out color) && text == "上层", "undo text move");
                m.Redo();
                Check(m.StateToken == moved, "redo text move");
                Check(m.TryGetText(end, out index, out at, out text, out size, out color) &&
                    index == 1 && at == new Point(110, 10) && text == "上层", "snap text move");
                m.ReplaceText(index, "修改");
                Check(m.TryGetText(end, out index, out at, out text, out size, out color) &&
                    at == new Point(110, 10) && text == "修改", "edit after moving");
                Check(m.BeginTextMove(end), "move edited text again");
                m.End(new Point(130, 80), false);
                Check(m.TryGetText(new Point(130, 80), out index, out at, out text, out size, out color) &&
                    at == new Point(128, 70) && text == "修改" && m.Tool == tool, "accumulated translation");
            }
        }

        static void Mosaic(Bitmap target)
        {
            var m = new InkModel(1);
            Drag(m, InkTool.Mosaic, -10, -10, 60, 60);
            using (var source = new Bitmap(120, 120))
            {
                for (int y = 0; y < 120; y++)
                    for (int x = 0; x < 120; x++)
                        source.SetPixel(x, y, x >= 60 ? Color.Red : ((x + y) % 2 == 0 ? Color.Black : Color.White));
                Render(m, target, source);
                Check(!Painted(target, 61, 30) && Painted(target, 30, 30), "mosaic bounds");
                Check(target.GetPixel(30, 30) == target.GetPixel(31, 30) &&
                    source.GetPixel(30, 30).R == 0 && source.GetPixel(31, 30).R == 255, "mosaic source");
                Drag(m, InkTool.Pointer, 30, 30, 100, 30);
                Render(m, target, source);
                Check(target.GetPixel(90, 30).R == 255 && !Painted(target, 30, 30), "mosaic resample");
                using (Graphics g = Graphics.FromImage(target))
                {
                    g.Clear(Color.Transparent);
                    g.TranslateTransform(-50, -15);
                    g.SetClip(new Rectangle(50, 15, 50, 30));
                    m.Draw(g, source);
                }
                Check(target.GetPixel(40, 15).R == 255 && !Painted(target, 4, 15) &&
                    !Painted(target, 51, 15), "translated and clipped export");
            }
            Render(m, target);
            Check(!Painted(target, 90, 30), "mosaic retained source");
        }

        // Each row replays the same undo, color switch, then fresh numbering.
        static readonly int[] samples = { 1, 9, 10, 11, 12, 13, 14, 15, 16, 99, 100, 101 };

        static void NumberRow(Graphics g, int x, int y, int step, float scale, int size, Color color)
        {
            var m = new InkModel(scale) { FontSize = size, Color = color };
            for (int n = 1; n <= samples[samples.Length - 1]; ++n)
            {
                if (n == 10)
                {
                    object token = m.StateToken;
                    m.Color = Color.ForestGreen;
                    Drag(m, InkTool.Number, x, y, x, y);
                    Check(m.StateToken != token, "committed number state");
                    m.Undo();
                    m.Color = color;
                    Check(m.StateToken == token, "number state after undo and color switch");
                }
                int i = Array.IndexOf(samples, n);
                int cx = i < 0 ? -step : x + i * step;
                Check(m.NextNumber == n, "number after undo and color change");
                Drag(m, InkTool.Number, cx, y, cx, y);
            }
            Check(!m.CanRedo, "number branch");
            m.Draw(g, null);
        }

        // Compare only contrasting pixels inside the disks. If GDI+ draws
        // 10, 11, 12 and 1 as the same glyph, their masks will be identical.
        static void CheckNumberPixels(Bitmap b, int x, int y, int step, float radius, bool white)
        {
            var seen = new HashSet<string>();
            int r = (int)(radius * .86f);
            for (int i = 0; i < samples.Length; ++i)
            {
                var mask = new StringBuilder();
                int first = r, last = -r;
                for (int dy = -r; dy <= r; ++dy)
                for (int dx = -r; dx <= r; ++dx)
                {
                    if (dx * dx + dy * dy > r * r) continue;
                    int red = b.GetPixel(x + i * step + dx, y + dy).R;
                    bool ink = white ? red > 160 : red < 128;
                    mask.Append(ink ? '1' : '0');
                    if (!ink) continue;
                    first = Math.Min(first, dx);
                    last = Math.Max(last, dx);
                }
                Check(last >= first && seen.Add(mask.ToString()), "missing or repeated label " + samples[i]);
                Check(samples[i] < 10 || last - first >= radius, "truncated digits " + samples[i]);
            }
        }

        static void Numbers(string file)
        {
            int[] sizes = { 10, 20, 20, 24 };
            float[] scales = { 1, 1, 1.25f, 2 };
            int[] rows = { 52, 98, 159, 244 };
            using (var b = new Bitmap(1120, 302))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (var f = new Font("Segoe UI", 15, GraphicsUnit.Pixel))
                {
                    g.Clear(Color.FromArgb(222, 228, 238));
                    for (int i = 0; i < samples.Length; i++)
                        g.DrawString(samples[i].ToString(), f, Brushes.Black, 141 + 84 * i, 6);
                    for (int i = 0; i < sizes.Length; i++)
                    {
                        g.DrawString(sizes[i] + " / " + scales[i] * 100 + "%", f, Brushes.Black, 8, rows[i] - 10);
                        NumberRow(g, 154, rows[i], 84, scales[i], sizes[i], i % 2 == 0 ? Color.Gold : Color.RoyalBlue);
                    }
                }
                if (file != null) b.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                for (int i = 0; i < sizes.Length; i++)
                {
                    float radius = scales[i] * Math.Max(10, sizes[i] * .8f);
                    CheckNumberPixels(b, 154, rows[i], 84, radius, i % 2 == 1);
                }
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Numbers(args.Length == 1 ? args[0] : null);
                using (var bitmap = new Bitmap(240, 160))
                {
                    History(bitmap);
                    Geometry(bitmap);
                    TestBrushes(bitmap);
                    DraftStyle(bitmap);
                    Polyline(bitmap);
                    ResizeLast(bitmap);
                    EditText();
                    MoveText();
                    Mosaic(bitmap);
                }
                Console.WriteLine("Annotation model checks passed.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
