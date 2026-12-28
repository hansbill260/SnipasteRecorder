using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace SnipasteRecorder
{
    // The picker owns both painting and input. Coordinates are physical client pixels.
    internal static class CaptureModeBar
    {
        const int Width = 482, Height = 56;

        internal static Rectangle Bounds(Rectangle work, float scale)
        {
            if (work.Width <= 0 || work.Height <= 0) return Rectangle.Empty;
            float s = Math.Min(scale, Math.Min(work.Width / (Width + 16f), work.Height / (Height + 32f)));
            int w = (int)Math.Round(Width * s), h = (int)Math.Round(Height * s);
            if (w < 1 || h < 1) return Rectangle.Empty;
            return new Rectangle(work.Left + (work.Width - w) / 2, work.Top + (int)Math.Round(24 * s), w, h);
        }

        // Scale edges, not lengths. Painting and hit testing use the same rounded
        // rectangles even on a constrained monitor or at a fractional scale.
        static Rectangle Box(Rectangle bar, int x, int y, int w, int h)
        {
            double sx = bar.Width / (double)Width, sy = bar.Height / (double)Height;
            return Rectangle.FromLTRB(bar.Left + (int)Math.Round(x * sx), bar.Top + (int)Math.Round(y * sy),
                bar.Left + (int)Math.Round((x + w) * sx), bar.Top + (int)Math.Round((y + h) * sy));
        }

        static Rectangle Button(Rectangle bar, int id)
        {
            return Box(bar, id == 1 ? 10 : 101, 10, 90, 36);
        }

        internal static int Hit(Rectangle bar, float scale, Point p)
        {
            if (!bar.Contains(p)) return 0;
            if (Button(bar, 1).Contains(p)) return 1;
            if (Button(bar, 2).Contains(p)) return 2;
            return 3;
        }

        internal static void Draw(Graphics g, Rectangle bar, float scale, bool recording, Point hover)
        {
            if (bar.Width <= 0 || bar.Height <= 0) return;
            float s = Math.Min(scale, bar.Width / (float)Width);
            if (s <= 0) return;
            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var outer = new RectangleF(bar.Left + .5f, bar.Top + .5f, bar.Width - 1, bar.Height - 1);
                PanelInk.Round(g, outer, 13 * s, Color.White, Style.Border);
                PanelInk.Round(g, Box(bar, 7, 7, 187, 42), 10 * s, Style.Surface, Color.Empty);
                int hot = hover == new Point(-1, -1) ? 0 : Hit(bar, scale, hover);
                using (var mode = Style.Face(15 * s, true))
                using (var note = Style.Face(14 * s, false))
                using (var key = Style.Face(13 * s, true))
                {
                    for (int i = 1; i <= 2; ++i)
                    {
                        bool active = i == (recording ? 2 : 1);
                        Color color = active ? Color.White : hot == i ? Style.Blue : Style.Text;
                        if (active || hot == i)
                            PanelInk.Round(g, Button(bar, i), 8 * s,
                                active ? (hot == i ? Color.FromArgb(29, 78, 216) : Style.Blue)
                                       : Color.FromArgb(218, 231, 255), Color.Empty);
                        int x = i == 1 ? 10 : 101;
                        Rectangle icon = Box(bar, x + 16, 18, 20, 20);
                        PanelInk.Icon(g, i == 1 ? Mark.Camera : Mark.Screen, color, icon.X, icon.Y, icon.Height);
                        Caption(g, mode, i == 1 ? "截图" : "录屏", Box(bar, x + 39, 10, 38, 36), color);
                    }
                    Rectangle line = Box(bar, 208, 17, 1, 22);
                    using (var rule = new SolidBrush(Style.Border)) g.FillRectangle(rule, line);
                    Caption(g, note, recording ? "拖动框选后确认" : "拖动框选",
                        Box(bar, 210, 10, 112, 36), Style.Text);
                    Shortcut(g, bar, s, key, note, 323, 24, "F", "全屏");
                    Shortcut(g, bar, s, key, note, 393, 36, "Esc", "取消");
                }
            }
            finally { g.Restore(state); }
        }

        static void Shortcut(Graphics g, Rectangle bar, float s, Font key, Font note,
            int x, int width, string name, string action)
        {
            Rectangle cap = Box(bar, x, 16, width, 24);
            PanelInk.Round(g, cap, 5 * s, Style.Base, Style.Border);
            Caption(g, key, name, cap, Style.Muted);
            Caption(g, note, action, Box(bar, x + width + 3, 10, 36, 36), Style.Muted);
        }

        static void Caption(Graphics g, Font font, string text, Rectangle box, Color color)
        {
            using (var paint = new SolidBrush(color))
            using (var format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Alignment = format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, font, paint, box, format);
            }
        }
    }
}
