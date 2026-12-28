using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // Compile with src/*.cs and /main:SnipasteRecorder.PanelCheck.
    // Optional first argument: directory for three PNG renderings.
    internal static class PanelCheck
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        static readonly MethodInfo State = typeof(Control).GetMethod("GetState", Instance,
            null, new[] { typeof(int) }, null);
        static string destination;

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static T Field<T>(Hub form, string name) where T : Control
        {
            FieldInfo field = typeof(Hub).GetField(name, Instance);
            T control = field == null ? null : field.GetValue(form) as T;
            Require(control != null && control.FindForm() == form, "Missing or detached control: " + name);
            return control;
        }

        // Never show the form. Control.Visible would always be false on a hidden
        // parent; inspect the child's own STATE_VISIBLE bit in .NET Framework.
        static bool OwnVisible(Control c)
        {
            return (bool)State.Invoke(c, new object[] { 2 });
        }

        static void Layout(Control root)
        {
            Require(root.Handle != IntPtr.Zero, "No handle for " + root.GetType().Name);
            root.PerformLayout();
            foreach (Control c in root.Controls)
                if (OwnVisible(c)) Layout(c);
        }

        static int Validate(Control root)
        {
            int total = 0;
            Rectangle client = root.ClientRectangle;
            client.Inflate(1, 1); // allow one-pixel DPI rounding
            Control[] visible = root.Controls.Cast<Control>().Where(OwnVisible).ToArray();
            for (int i = 0; i < visible.Length; ++i)
            {
                Control c = visible[i];
                string tag = c.GetType().Name + " " + c.Bounds;
                Require(c.Width > 0 && c.Height > 0 && client.Contains(c.Bounds),
                    tag + " outside " + root.GetType().Name + " " + root.ClientRectangle);
                for (int j = 0; j < i; ++j)
                {
                    Control other = visible[j];
                    if (!c.TabStop || !other.TabStop || !c.Enabled || !other.Enabled) continue;
                    Rectangle r = Rectangle.Intersect(c.Bounds, other.Bounds);
                    Require(r.Width <= 1 || r.Height <= 1,
                        tag + " overlaps " + other.GetType().Name + " " + other.Bounds);
                }
                total += 1 + Validate(c);
            }
            return total;
        }

        static byte[] Render(Hub form, string name)
        {
            Layout(form);
            Require(!form.Visible && !form.Busy, "Panel test must stay hidden and idle.");
            using (var image = new Bitmap(form.Width, form.Height))
            using (var memory = new MemoryStream())
            {
                form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(memory, ImageFormat.Png);
                byte[] bytes = memory.ToArray();
                if (destination != null) File.WriteAllBytes(Path.Combine(destination, name + ".png"), bytes);
                Console.WriteLine("{0}: {1}x{2}, {3} controls", name, image.Width, image.Height, Validate(form));
                return bytes;
            }
        }

        static void ExerciseStartup(Hub form)
        {
            const string path = @"C:\My Tools\录屏助手.exe";
            const string expected = "\"" + path + "\" /tray";
            CheckBox box = Field<CheckBox>(form, "startupBox");
            Require(!box.Checked && box.Enabled && OwnVisible(box), "Startup must default to off.");
            FieldInfo field = typeof(Hub).GetField("startup", Instance);
            MethodInfo update = typeof(Hub).GetMethod("RefreshStartupOption", Instance);
            MethodInfo click = box.GetType().GetMethod("OnClick", Instance);
            object original = field.GetValue(form);
            string value = null;
            int writes = 0;
            bool deny = false;
            var mock = new StartupOption(path, () => value, delegate(string command)
            {
                if (deny) throw new UnauthorizedAccessException("Denied for testing.");
                ++writes;
                value = command;
            });
            field.SetValue(form, mock);
            update.Invoke(form, null);
            Require(!box.Checked && writes == 0, "Reading startup unexpectedly wrote a value.");
            click.Invoke(box, new object[] { EventArgs.Empty });
            Require(box.Checked && value == expected && writes == 1, "Incorrect quoted tray command.");
            value = null;
            update.Invoke(form, null);
            Require(!box.Checked && writes == 1, "External removal not recognized.");
            value = expected;
            update.Invoke(form, null);
            Require(box.Checked && writes == 1, "Existing startup setting was ignored.");
            deny = true;
            click.Invoke(box, new object[] { EventArgs.Empty });
            Require(box.Checked && value == expected && !String.IsNullOrEmpty(form.LastError), "Removal rollback failed.");
            deny = false;
            click.Invoke(box, new object[] { EventArgs.Empty });
            Require(!box.Checked && value == null && writes == 2, "Startup setting not removed.");
            deny = true;
            click.Invoke(box, new object[] { EventArgs.Empty });
            Require(!box.Checked && value == null && writes == 2, "Enable rollback failed.");
            deny = false;
            value = "unrelated.exe";
            click.Invoke(box, new object[] { EventArgs.Empty });
            Require(!box.Checked && value == "unrelated.exe" && writes == 2, "Replaced an unrelated startup entry.");
            field.SetValue(form, original);
            update.Invoke(form, null);
            Console.WriteLine("PASS Startup opt-in, external changes, rollback and collision protection (memory only).");
        }

        static void Exercise(Hub form, string file)
        {
            Layout(form);
            ExerciseStartup(form);
            foreach (string name in new[] { "desktopBox", "micBox", "cursorBox", "countBox", "startupBox" })
            {
                CheckBox box = Field<CheckBox>(form, name);
                Require(box.Enabled && OwnVisible(box), "Disabled switch: " + name);
                box.Checked = false;
                int changes = 0;
                box.CheckedChanged += delegate { ++changes; };
                MethodInfo click = box.GetType().GetMethod("OnClick", Instance, null, new[] { typeof(EventArgs) }, null);
                click.Invoke(box, new object[] { EventArgs.Empty });
                Require(box.Checked && changes == 1, "Switch did not turn on: " + name);
                click.Invoke(box, new object[] { EventArgs.Empty });
                Require(!box.Checked && changes == 2, "Switch did not turn off: " + name);
            }
            Control frame = Field<Control>(form, "frameBox");
            PropertyInfo index = frame.GetType().GetProperty("SelectedIndex", Instance);
            Require(frame.Enabled && OwnVisible(frame) && index != null && index.CanWrite, "Missing frame selector.");
            foreach (int i in new[] { 0, 1, 2 })
            {
                index.SetValue(frame, i, null);
                Require((int)index.GetValue(frame, null) == i, "Frame index did not change.");
            }
            byte[] off = Render(form, "panel-off");
            foreach (string name in new[] { "desktopBox", "micBox", "cursorBox", "countBox", "startupBox" })
                Field<CheckBox>(form, name).Checked = true;
            byte[] on = Render(form, "panel-on");
            Require(!off.SequenceEqual(on), "Toggles did not change the rendering.");
            MethodInfo latest = typeof(Hub).GetMethod("SetLatest", Instance, null,
                new[] { typeof(string), typeof(TimeSpan) }, null);
            Require(latest != null, "Missing Hub.SetLatest(string, TimeSpan).");
            latest.Invoke(form, new object[] { file, TimeSpan.FromSeconds(87) });
            byte[] done = Render(form, "panel-result");
            Require(!on.SequenceEqual(done), "SetLatest did not change the rendering.");
            var scan=typeof(Hub).GetMethod("LoadLatest", Instance);
            var label=Field<Label>(form,"videoName");
            var play=Field<Button>(form,"playButton");
            var locate=Field<Button>(form,"locateButton");
            Require(OwnVisible(play) && OwnVisible(locate),"Missing result actions.");
            string sample=Path.Combine(Path.GetDirectoryName(file),"录屏 2026-05-18 10-35-29-012.mp4");
            File.Move(file,sample);
            try
            {
                scan.Invoke(form,null);
                Require(label.Text==Path.GetFileName(sample),"Latest recording not found.");
                var resize=typeof(Hub).GetMethod("ScaleHome",Instance);
                var headings=form.Controls.OfType<Label>().Where(OwnVisible).ToArray();
                var capture=headings.Single(c=>c.Text=="屏幕录制");
                var result=headings.Single(c=>c.Text=="输出结果");
                var settings=headings.Single(c=>c.Text=="录制设置");
                var sounds=new[]{Field<CheckBox>(form,"desktopBox"),Field<CheckBox>(form,"micBox")};
                foreach(int dpi in new[]{100,125,150,200})
                {
                    resize.Invoke(form,new object[]{dpi/100f,new Rectangle(0,0,3840,2160)});
                    Render(form,"panel-"+dpi);
                    Require(capture.Bottom<=result.Top && result.Bottom<=Math.Min(play.Top,locate.Top)
                        && Math.Max(play.Bottom,locate.Bottom)<=settings.Top && sounds.All(c=>settings.Bottom<=c.Top),
                        "Expected 屏幕录制 → 输出结果 → 录制设置 at "+dpi+"%.");
                    Require(play.TabStop && locate.TabStop && play.TabIndex<locate.TabIndex
                        && sounds.All(c=>c.TabStop && locate.TabIndex<c.TabIndex),
                        "Expected playback and location before audio switches in Tab order at "+dpi+"%.");
                }
            }
            finally { File.Move(sample,file); }
            scan.Invoke(form,null);
            Require(!OwnVisible(play) && !OwnVisible(locate),"Playback active for a missing file.");
        }

        [STAThread]
        static int Main(string[] args)
        {
            string dir = Path.Combine(Path.GetTempPath(), "PanelCheck-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "界面测试样例.mp4");
            try
            {
                if (args.Length > 1) throw new ArgumentException("Expected zero or one PNG output directory.");
                if (args.Length == 1) destination = Directory.CreateDirectory(args[0]).FullName;
                SetProcessDpiAwarenessContext(new IntPtr(-4));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Directory.CreateDirectory(dir);
                using (var form = new Hub(dir, true))
                {
                    // Metadata fixture only. No media is recorded, read, or played.
                    using (var mock = File.Create(file)) mock.SetLength(1500000);
                    Exercise(form, file);
                }
                Console.WriteLine("PASS Panel controls, geometry and state renders.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                File.Delete(file);
                if (Directory.Exists(dir)) Directory.Delete(dir, false);
            }
        }
    }
}
