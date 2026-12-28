using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Interactive integration test. Only a fixed inset of this opaque, borderless
    // swatch may be passed to Capture. Neither audio source nor the cursor is enabled.
    internal sealed class InkSmoke : Form
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetUserObjectInformation(IntPtr desktop, int index, StringBuilder name, int size, out int needed);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint direction);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Edges rect);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int which, out int value, int length);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [StructLayout(LayoutKind.Sequential)]
        struct Edges { internal int Left, Top, Right, Bottom; }

        static bool Ready()
        {
            if (!Environment.UserInteractive || Process.GetCurrentProcess().SessionId == 0) return false;
            IntPtr d = OpenInputDesktop(0, false, 1);
            if (d == IntPtr.Zero) return false;
            try
            {
                var name = new StringBuilder(128);
                int needed;
                return GetUserObjectInformation(d, 2, name, name.Capacity * 2, out needed)
                    && String.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseDesktop(d); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if ((args.Length != 2 && !(args.Length == 3 && args[2] == "--overlap")) ||
                    !File.Exists(args[0]) || !Directory.Exists(args[1])) return 2;
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)) || !Ready()) return 77;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                if (work.Width < 1024 || work.Height < 600) return 77;
                using (var f = new InkSmoke(work, args[0], Path.Combine(args[1], "ink.mp4"), args.Length == 3))
                {
                    Application.Run(f);
                    return f.result;
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        readonly Timer timer = new Timer { Interval = 16 };
        readonly Stopwatch watch = new Stopwatch();
        readonly string encoder, movie;
        readonly bool overlap;
        Rectangle palettePosition;
        Rectangle area;
        RecorderBar bar;
        LiveEditor editor;
        Form palette, layer;
        InkModel ink;
        Capture recorder;
        string failure;
        int phase, result = 1;
        bool finished;

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; }
        }

        InkSmoke(Rectangle work, string executable, string output, bool overlap)
        {
            encoder = executable;
            movie = output;
            this.overlap = overlap;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(18, 80, 232);
            ClientSize = new Size(480, 280);
            int x = Cursor.Position.X < work.Left + work.Width / 2 ? work.Right - Width - 36 : work.Left + 36;
            Location = new Point(x, work.Top + (work.Height - Height) / 2);
            Shown += delegate
            {
                area = RectangleToScreen(new Rectangle(48, 32, 384, 216));
                watch.Start();
                timer.Start();
            };
            timer.Tick += Tick;
        }

        bool ExpectedWindow(Point where)
        {
            // In pointer mode the palette itself must still accept clicks. Outside
            // its rounded region, even the red outline must pass through.
            bool onPalette = !palettePosition.IsEmpty && palettePosition.Contains(where) &&
                (palette.Region == null || palette.Region.IsVisible(palette.PointToClient(where)));
            return WindowFromPoint(where) == (onPalette ? palette.Handle : Handle);
        }

        bool Unobstructed()
        {
            if (!Ready() || !Visible || WindowState != FormWindowState.Normal || Opacity != 1 ||
                area.Size != new Size(384, 216) || !RectangleToScreen(ClientRectangle).Contains(area) ||
                Bounds.Contains(Cursor.Position) || !Screen.PrimaryScreen.WorkingArea.Contains(area)) return false;
            if (editor != null && (!editor.Visible || editor.Bounds != area || !layer.Visible ||
                layer.Bounds != area || !bar.Visible || area.IntersectsWith(bar.Bounds) ||
                (palettePosition.IsEmpty && palette.Visible && area.IntersectsWith(palette.Bounds)))) return false;
            if (!palettePosition.IsEmpty && (!palette.Visible || !palette.Enabled ||
                palette.Bounds != palettePosition || palettePosition.Contains(Cursor.Position) ||
                ink.Tool != InkTool.Pointer)) return false;

            // Check the whole z-order above the swatch, even transparent windows that
            // WindowFromPoint can skip. Exempt only the two ink layers and, in the
            // explicit overlap test, this one identified and position-checked palette.
            int limit = 256;
            for (IntPtr w = GetWindow(Handle, 3); w != IntPtr.Zero; w = GetWindow(w, 3))
            {
                if (--limit == 0) return false;
                if (editor != null && (w == editor.Handle || w == layer.Handle)) continue;
                if (!palettePosition.IsEmpty && w == palette.Handle) continue;
                if (!IsWindowVisible(w) || IsIconic(w)) continue;
                int cloaked;
                if (DwmGetWindowAttribute(w, 14, out cloaked, 4) == 0 && cloaked != 0) continue;
                Edges r;
                if (!GetWindowRect(w, out r) ||
                    Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).IntersectsWith(area)) return false;
            }
            for (int x = 0; x <= 6; ++x)
                for (int y = 0; y <= 4; ++y)
                    if (!ExpectedWindow(new Point(area.Left + x * 383 / 6, area.Top + y * 215 / 4)))
                        return false;
            return ExpectedWindow(new Point(area.Left + 64, area.Top + 108)) &&
                WindowFromPoint(new Point(area.Left + 64, area.Bottom - 2)) == Handle;
        }

        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        void InvokeTool(InkTool tool)
        {
            typeof(InkSurface).GetMethod("ChangeTool", Hidden).Invoke(editor, new object[] { tool });
        }
        void RefreshInk()
        {
            typeof(LiveEditor).GetMethod("DisplayInk", Hidden).Invoke(editor, null);
        }
        void PositionPalette()
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int x = area.Left + (area.Width - palette.Width) / 2;
            int y = area.Top + Math.Min((area.Height - palette.Height) / 2, area.Height - palette.Height - 12);
            palette.Location = new Point(Math.Max(work.Left, Math.Min(work.Right - palette.Width, x)), y);
            palette.BringToFront();
            palette.Refresh();
            DwmFlush();
            palettePosition = palette.Bounds;
            // Both side edges of the red rectangle and the clear center must be
            // physically beneath the live toolbar, never just next to it.
            if (!palettePosition.Contains(new Rectangle(area.Left + 54, area.Top + 88, 276, 40)) ||
                palettePosition.IntersectsWith(bar.Bounds) || !Unobstructed())
                throw new InvalidOperationException("Could not place the live toolbar over the swatch safely.");
            Console.WriteLine("PASS | toolbar overlaps both red sides and blue center, pointer mode active");
        }
        void PaletteAction(string key)
        {
            // Exercise the real toolbar hit map and action without sending input
            // to Windows or moving the user's mouse.
            Type type = typeof(InkToolbar);
            float scale = (float)type.GetField("scale", Hidden).GetValue(palette);
            var items = (System.Collections.IEnumerable)type.GetField("items", Hidden).GetValue(palette);
            foreach (object item in items)
            {
                Type t = item.GetType();
                if ((string)t.GetField("Key", Hidden).GetValue(item) != key) continue;
                RectangleF box = (RectangleF)t.GetField("Box", Hidden).GetValue(item);
                Point point = new Point((int)((box.Left + box.Width / 2) * scale),
                    (int)((box.Top + box.Height / 2) * scale));
                if (WindowFromPoint(palette.PointToScreen(point)) != palette.Handle ||
                    type.GetMethod("Hit", Hidden).Invoke(palette, new object[] { point }) != item)
                    throw new InvalidOperationException("Toolbar action unreachable: " + key);
                type.GetMethod("InvokeItem", Hidden).Invoke(palette, new object[] { item });
                return;
            }
            throw new InvalidOperationException("Toolbar action missing: " + key);
        }
        void Prepare()
        {
            bar = new RecorderBar(area, delegate { failure = "Test cancelled."; }, false, false);
            bar.Show();
            bar.Status("录制中", "00:00:00", "停止");
            editor = new LiveEditor(area, bar, delegate(string problem) { failure = problem; });
            bar.InkRequested += editor.ToggleTools;
            editor.Open();
            ink = (InkModel)typeof(InkSurface).GetField("ink", Hidden).GetValue(editor);
            palette = (Form)typeof(InkSurface).GetField("palette", Hidden).GetValue(editor);
            layer = (Form)typeof(LiveEditor).GetField("layer", Hidden).GetValue(editor);
            if (bar.Bounds.IntersectsWith(area) || palette.Bounds.IntersectsWith(area))
                throw new InvalidOperationException("A toolbar covers the recording rectangle.");

            // Validate the shared text editor and fill commands before the encoder starts.
            InvokeTool(InkTool.Text);
            for(int i=0;i<2;++i)
            {
                if(i==1)
                {
                    foreach(string op in new[]{"OnMouseDown","OnMouseMove","OnMouseUp"})
                    {
                        bool start=op=="OnMouseDown";
                        typeof(LiveEditor).GetMethod(op,Hidden).Invoke(editor,
                            new object[]{new MouseEventArgs(MouseButtons.Left,1,start?56:160,start?56:114,0)});
                    }
                    int index,em;Point at;string contents;Color color;
                    if(!ink.TryGetText(new Point(160,114),out index,out at,out contents,out em,out color)
                        || at!=new Point(154,108) || contents!="文字" || ink.Tool!=InkTool.Text)
                        throw new InvalidOperationException("Live drag failed");
                }
                foreach(string op in new[]{"OnMouseDown","OnMouseUp"})
                    typeof(LiveEditor).GetMethod(op,Hidden).Invoke(editor,
                        new object[]{new MouseEventArgs(MouseButtons.Left,1,i==0?50:160,i==0?50:114,0)});
                var text=(InkTextInput)typeof(InkSurface).GetField("input",Hidden).GetValue(editor);
                var box=(TextBox)typeof(InkTextInput).GetField("box",Hidden).GetValue(text);
                if(i==1 && box.Text!="文字")throw new InvalidOperationException("Live edit did not reopen.");
                box.Text=i==0?"文字":"修改后";
                typeof(InkSurface).GetMethod("OnMouseWheel",Hidden).Invoke(editor,
                    new object[]{new MouseEventArgs(MouseButtons.None,0,50,50,120)});
                typeof(InkSurface).GetMethod("EndText",Hidden).Invoke(editor,new object[]{true});
            }
            if(ink.FontSize!=24)throw new InvalidOperationException("Live text resize failed.");
            ink.Clear();
            InvokeTool(InkTool.Ellipse);
            PaletteAction("solid");
            if(!ink.Fill)throw new InvalidOperationException("Fill unavailable");
            InvokeTool(InkTool.Rect);
            PaletteAction("outline");
            if(ink.Fill)throw new InvalidOperationException("Outline unavailable");
            Console.WriteLine("PASS | live text drag, edit after move, wheel and fill buttons");
            ink.Color = Color.FromArgb(242, 26, 32);
            ink.Width = 2;
            if (WindowFromPoint(editor.PointToScreen(new Point(64,40)))!=editor.Handle)
                throw new InvalidOperationException("Drawing mode did not accept mouse input.");
            // Call only our own window's event handlers, without moving the user's cursor.
            if(overlap)
            {
                InvokeTool(InkTool.Line);
                int count=0;
                foreach(Point p in new[]{new Point(64,40),new Point(320,40),new Point(320,176),
                                         new Point(64,176),new Point(64,40),new Point(64,40)})
                {
                    ++count;
                    typeof(LiveEditor).GetMethod("OnMouseMove",Hidden).Invoke(editor,
                        new object[]{new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,0)});
                    foreach(string name in new[]{"OnMouseDown","OnMouseUp"})
                        typeof(LiveEditor).GetMethod(name,Hidden).Invoke(editor,
                            new object[]{new MouseEventArgs(MouseButtons.Left,count==6?2:1,p.X,p.Y,0)});
                    if(count<6 && ink.VertexCount!=count)throw new InvalidOperationException("Live vertices lost.");
                }
                if(ink.IsPolyline || !ink.HasInk)throw new InvalidOperationException("Polyline failed to finish.");
                var thin=ink.StateToken;
                typeof(LiveEditor).GetMethod("OnMouseWheel",Hidden).Invoke(editor,
                    new object[]{new MouseEventArgs(MouseButtons.None,0,64,40,1200)});
                if(ink.StateToken==thin || ink.Width!=12)throw new InvalidOperationException("Live resize failed.");
                Console.WriteLine("PASS | closed polyline, finish by double click, resize after release");
            }
            else foreach(string name in new[]{"OnMouseDown","OnMouseMove","OnMouseUp"})
            {
                var p=name=="OnMouseDown"?new Point(64,40):new Point(320,176);
                typeof(LiveEditor).GetMethod(name,Hidden).Invoke(editor,
                    new object[]{new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0)});
                if(name=="OnMouseMove")
                {
                    typeof(LiveEditor).GetMethod("OnMouseWheel",Hidden).Invoke(editor,
                        new object[]{new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,1200)});
                    if(!ink.Drawing || ink.Width!=12)throw new InvalidOperationException("Live width change failed.");
                }
            }
            RefreshInk();
            InvokeTool(InkTool.Pointer);
            if (!ink.HasInk || !Unobstructed()) throw new InvalidOperationException("Pointer mode failed.");

            var toggle = (Button)typeof(RecorderBar).GetField("annotate", Hidden).GetValue(bar);
            toggle.PerformClick();
            if (palette.Visible || !bar.Visible || !toggle.Enabled || toggle.Text != "标注" || !Unobstructed())
                throw new InvalidOperationException("Collapse did not preserve the live recording bar.");
            toggle.PerformClick();
            if (!palette.Visible || !bar.Visible || toggle.Text != "收起" || ink.Tool != (overlap?InkTool.Line:InkTool.Rect))
                throw new InvalidOperationException("The annotation tools failed to reopen.");
            InvokeTool(InkTool.Pointer);
            if (!Unobstructed()) throw new InvalidOperationException("Reopened pointer mode failed.");
            Console.WriteLine("PASS | pointer mode, toolbar collapse and reopen");
            if (overlap) PositionPalette();
        }

        void Tick(object sender, EventArgs e)
        {
            timer.Stop();
            try
            {
                if (failure != null) throw new InvalidOperationException(failure);
                if (!Unobstructed()) { Finish(77, "Swatch obstructed or pointer entered. Aborting."); return; }
                long ms = watch.ElapsedMilliseconds;
                if (phase == 0 && ms >= 250)
                {
                    Refresh();
                    DwmFlush();
                    Prepare();
                    phase = 1;
                    watch.Restart();
                }
                else if (phase == 1 && ms >= 250)
                {
                    DwmFlush();
                    recorder = new Capture(encoder, area, movie, 15, false, false, false);
                    if (!Unobstructed()) { Finish(77, "Swatch obscured before capture."); return; }
                    recorder.Start();
                    phase = 2;
                    watch.Restart();
                }
                else if (phase >= 2)
                {
                    if (!recorder.Alive) throw new InvalidOperationException("Encoder exited. " + recorder.LastError);
                    if (phase == 2 && ms > 9000) throw new TimeoutException("No encoder progress.");
                    if (phase == 2 && recorder.Started) { phase = 3; watch.Restart(); }
                    else if (phase == 3 && ms >= 620)
                    {
                        if (overlap)
                        {
                            PaletteAction("undo");
                            if(!ink.HasInk)throw new InvalidOperationException("Undo of width removed the line");
                            PaletteAction("undo");
                            if(ink.HasInk)throw new InvalidOperationException("Undo of line failed");
                        }
                        else { ink.Undo(); RefreshInk(); }
                        phase = 4; watch.Restart();
                    }
                    else if (phase == 4 && ms >= 480)
                    {
                        if (overlap)
                        {
                            PaletteAction("redo");PaletteAction("redo");
                            if(!ink.HasInk || ink.CanRedo)throw new InvalidOperationException("Redo of line and width failed");
                        }
                        else { ink.Redo(); RefreshInk(); }
                        phase = 5; watch.Restart();
                    }
                    else if (phase == 5 && ms >= 620) { Finish(0, null); return; }
                }
                timer.Start();
            }
            catch (Exception ex) { Finish(1, ex.ToString()); }
        }

        void Finish(int code, string message)
        {
            if (finished) return;
            finished = true;
            timer.Stop();
            // Keep the opaque swatch in place until the encoder has stopped.
            if (recorder != null)
            {
                bool ok = recorder.Stop();
                if (!ok && code == 0) { code = 1; message = recorder.LastError; }
                recorder.Dispose();
            }
            if (editor != null)
            {
                bar.InkRequested -= editor.ToggleTools;
                editor.Dispose();
                if (code == 0 && (bar.IsDisposed || !bar.Visible || bar.Owner != null))
                { code = 1; message = "Editor disposal destroyed or hid the recording bar."; }
            }
            if (bar != null) bar.Dispose();
            if (message != null) Console.Error.WriteLine(message);
            result = code;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!finished && recorder != null) recorder.Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (recorder != null) recorder.Dispose();
                if (editor != null) editor.Dispose();
                if (bar != null) bar.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
