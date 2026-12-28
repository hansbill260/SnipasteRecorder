using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Build with src/AnnotationModel.cs and src/InkToolbar.cs, or select
    // /main:SnipasteRecorder.ToolbarWheelCheck in a full build. No windows
    // are shown and no input events are sent. Optional argument: preview PNG.
    internal static class ToolbarWheelCheck
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly Type Toolbar = typeof(InkToolbar);
        static int checks;

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static Point Local(InkToolbar bar, int x, int y)
        {
            return new Point((int)Math.Round(x * bar.Width / 668.0),
                             (int)Math.Round(y * bar.Height / 84.0));
        }

        static void Probe(InkToolbar bar, int x, int y, string expected)
        {
            Point p = Local(bar, x, y);
            p.Offset(bar.Left, bar.Top);
            string actual = bar.WheelTarget(p);
            Require(actual == expected, "Wheel target at " + p + ": expected " +
                (expected ?? "none") + ", got " + (actual ?? "none"));
            ++checks;
        }

        static void Exercise(bool live, float scale)
        {
            var model = new InkModel(scale);
            int calls = 0;
            var area = new Rectangle(100, 80, 900, 520);
            using (var bar = new InkToolbar(model, live, area, scale, delegate { ++calls; }))
            {
                bool hadHandle = bar.IsHandleCreated;
                int initialWidth = model.Width, initialSize = model.FontSize;
                foreach (Point origin in new[] { new Point(119, 82), new Point(-1680, -375) })
                {
                    bar.Location = origin;
                    Require(bar.Location == origin, "Origin changed in offscreen test");
                    foreach (InkTool tool in new[] { InkTool.Pointer, InkTool.Rect, InkTool.Ellipse,
                                                    InkTool.Pen, InkTool.Text, InkTool.Line })
                    foreach (bool solid in new[] { false, true })
                    {
                        model.Tool = tool;
                        model.Fill = solid;
                        // Left padding, caption, divider, sample, number, mouse and right padding.
                        foreach (int dx in new[] { 3, 20, 41, 60, 88, 110, 119 })
                        foreach (int y in new[] { 51, 62, 74 })
                        {
                            Probe(bar, 406 + dx, y, "width");
                            Probe(bar, 536 + dx, y, "font");
                        }
                        foreach (int x in new[] { -6, 5, 24, 221, 303, 396, 403, 532, 661, 678 })
                            Probe(bar, x, 62, null);
                        foreach (int y in new[] { -2, 21, 44, 80, 93 }) Probe(bar, 454, y, null);
                    }
                }
                Require(model.Width == initialWidth && model.FontSize == initialSize && calls == 0,
                    "A geometry query modified the editor");
                Require(!bar.Visible && hadHandle == bar.IsHandleCreated, "A geometry query showed or created a window");
                Require(Toolbar.GetMethod("OnMouseWheel", Private | BindingFlags.DeclaredOnly) == null,
                    "Only the editor should handle wheel messages");
            }
        }

        static void Row(Graphics canvas, int y, bool live, InkTool tool, bool solid, int weight, int size, int hoverX)
        {
            var model = new InkModel(1.5f) { Tool = tool, Fill = solid, Width = weight, FontSize = size };
            var area = new Rectangle(0, 0, 1180, 652);
            using (var bar = new InkToolbar(model, live, area, 1.5f, delegate { }))
            using (var image = new Bitmap(bar.Width, bar.Height))
            using (Graphics g = Graphics.FromImage(image))
            using (var args = new PaintEventArgs(g, bar.ClientRectangle))
            {
                if (hoverX >= 0)
                {
                    object item = Toolbar.GetMethod("Hit", Private).Invoke(bar, new object[] { Local(bar, hoverX, 62) });
                    Toolbar.GetField("hot", Private).SetValue(bar, item);
                }
                g.SetClip(bar.Region, System.Drawing.Drawing2D.CombineMode.Replace);
                g.FillRectangle(Brushes.White, bar.ClientRectangle);
                Toolbar.GetMethod("OnPaint", Private).Invoke(bar, new object[] { args });
                canvas.DrawImageUnscaled(image, (1180 - image.Width) / 2, y);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                Exercise(false, scale);
                Exercise(true, scale);
            }
            if (args.Length != 0)
            {
                using (var preview = new Bitmap(1180, 652))
                using (Graphics g = Graphics.FromImage(preview))
                {
                    g.Clear(Color.FromArgb(229, 237, 247));
                    Row(g, 65, false, InkTool.Rect, false, 3, 20, -1);
                    Row(g, 263, true, InkTool.Ellipse, true, 12, 256, 460);
                    Row(g, 461, false, InkTool.Text, false, 1, 6, 600);
                    preview.Save(args[0], ImageFormat.Png);
                }
            }
            Console.WriteLine("PASS | " + checks + " offscreen wheel targets, including negative screen origins");
            return 0;
        }
    }
}
