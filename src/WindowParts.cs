using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace SnipasteRecorder
{
    internal static class Style
    {
        internal static readonly Color Base = Color.FromArgb(242,246,252);
        internal static readonly Color Surface = Color.FromArgb(239,243,249);
        internal static readonly Color Text = Color.FromArgb(24,41,67);
        internal static readonly Color Muted = Color.FromArgb(85,105,133);
        internal static readonly Color Pink = Color.FromArgb(202,44,66);
        internal static readonly Color Mint = Color.FromArgb(12,133,109);
        internal static readonly Color Blue = Color.FromArgb(37,99,235);
        internal static readonly Color BlueLight = Color.FromArgb(232,241,255);
        internal static readonly Color Border = Color.FromArgb(218,227,239);
        internal static Font Face(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal static Label Label(Control parent,string text,int x,int y,int w,int h,float size,Color color,bool bold)
        {
            Label l=new Label { Text=text,UseMnemonic=false,ForeColor=color,BackColor=Color.Transparent,Font=Face(size,bold),
                Bounds=new Rectangle(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true };
            parent.Controls.Add(l);
            return l;
        }
        internal static float ScaleFactor()
        {
            using (Graphics g=Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }
        internal static void Zoom(Form f,float scale)
        {
            if (Math.Abs(scale - 1f)<0.02f) return;
            f.Scale(new SizeF(scale,scale));
            foreach (Control c in f.Controls)
                c.Font=new Font(c.Font.FontFamily,c.Font.Size*scale,c.Font.Style,GraphicsUnit.Pixel);
        }
    }

    internal sealed class RecorderBar : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        readonly Label state,clock;
        readonly Button action, annotate;
        const int BarWidth=426;
        readonly Action stop;
        readonly bool desktop,mic;
        float desktopLevel,micLevel;
        protected override bool ShowWithoutActivation { get { return true; } }
        internal event Action InkRequested;

        internal RecorderBar(Rectangle region,Action handler,bool desktop,bool mic)
        {
            stop=handler;
            this.desktop=desktop;
            this.mic=mic;
            DoubleBuffered=true;
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.White;
            ControlBox=false;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;
            TopMost=true;
            ClientSize=new Size(BarWidth,48);
            Text="录屏控制";
            state=Style.Label(this,"准备中",12,0,62,48,14,Style.Pink,true);
            clock=Style.Label(this,"00:00:00",76,0,88,48,16,Style.Text,true);
            annotate=new PanelAction("标注",Mark.None,ActionLook.Tinted,delegate {
                if(InkRequested!=null)InkRequested();
            }) { Bounds=new Rectangle(267,7,74,34),Font=Style.Face(14,true),Enabled=false };
            Controls.Add(annotate);
            action=new PanelAction("取消",Mark.None,ActionLook.Stop,delegate { stop(); })
                { Bounds=new Rectangle(349,7,69,34),Font=Style.Face(15,true) };
            Controls.Add(action);
            if(desktop||mic)
            {
                if(desktop)Style.Label(this,"电脑",164,mic?2:13,44,22,12,Style.Mint,false);
                if(mic)Style.Label(this,"麦克风",164,desktop?23:13,49,22,12,Style.Mint,false);
            }
            else Style.Label(this,"无声视频",169,0,90,48,13,Style.Muted,false);
            foreach(Control c in new Control[] {state,clock,this})
            {
                c.Cursor=Cursors.SizeAll;
                c.MouseDown+=delegate(object s,MouseEventArgs e) {
                    if (e.Button!=MouseButtons.Left) return;
                    ReleaseCapture(); SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);
                };
            }
            var working=Screen.FromRectangle(region).WorkingArea;
            Location=working.Location;
            float scale=Style.ScaleFactor();
            try { uint dpi=GetDpiForWindow(Handle); if(dpi>0)scale=dpi/96f; } catch { }
            Style.Zoom(this,scale);
            // A native top-level window can acquire a minimum height on handle creation.
            // Keep the bar's meters aligned with the two audio labels after DPI scaling.
            ClientSize=new Size((int)Math.Round(BarWidth*scale),(int)Math.Round(48*scale));
            int x=Math.Max(working.Left+4,Math.Min(working.Right-Width-4,region.Right-Width));
            int y=working.Top+10;
            int gap=(int)Math.Ceiling(8*scale);
            if (region.Bottom+Height+gap<=working.Bottom) y=region.Bottom+gap;
            else if (region.Top-Height-gap>=working.Top) y=region.Top-Height-gap;
            else if (region.Right+Width+gap<=working.Right) x=region.Right+gap;
            else if (region.Left-Width-gap>=working.Left) x=region.Left-Width-gap;
            else x=working.Right-Width-10;
            Location=new Point(x,y);
            SetWindowDisplayAffinity(Handle,0x11);
        }
        internal void ShowLevels(float pc,float voice)
        {
            if(!desktop && !mic)return;
            desktopLevel=pc;
            micLevel=voice;
            int x=ClientSize.Width*212/BarWidth;
            Invalidate(new Rectangle(x,0,ClientSize.Width*50/BarWidth,ClientSize.Height));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using(var border=new Pen(Style.Border))
                e.Graphics.DrawRectangle(border,0,0,ClientSize.Width-1,ClientSize.Height-1);
            if(!desktop && !mic) return;
            e.Graphics.ScaleTransform(ClientSize.Width/(float)BarWidth,ClientSize.Height/48f);
            if(desktop) Level(e.Graphics,mic?10:21,desktopLevel);
            if(mic) Level(e.Graphics,desktop?31:21,micLevel);
        }
        static void Level(Graphics g,float y,float level)
        {
            float width=level<=0?0:Math.Min(1,Math.Max(0,(float)(1+Math.Log10(level)/2.5)));
            using(Brush back=new SolidBrush(Style.Border))
            using(Brush active=new SolidBrush(level>.98f?Style.Pink:Style.Mint))
            {
                g.FillRectangle(back,215,y,40,6);
                g.FillRectangle(active,215,y,40*width,6);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; stop(); }
            base.OnFormClosing(e);
        }
        internal void InkOpen(bool open)
        {
            annotate.Text=annotate.AccessibleName=open?"收起":"标注";
        }
        internal void Status(string label,string value,string command)
        {
            state.Text=label;
            annotate.Enabled=label=="录制中";
            clock.Text=value;
            action.Enabled=command.Length!=0;
            action.Text=command.Length==0?"…":command;
            action.AccessibleName=command.Length==0?label:command;
        }
    }

    internal sealed partial class Hub : Form
    {
        void ChangeFolder()
        {
            if (Busy) return;
            using (var picker=new FolderBrowserDialog { Description="选择 MP4 保存目录",ShowNewFolderButton=true })
            {
                if(Directory.Exists(output)) picker.SelectedPath=output;
                pausedForDialog=true;
                try { if(picker.ShowDialog(this)!=DialogResult.OK) return; }
                finally { pausedForDialog=false; }
                string chosen = picker.SelectedPath;
                if (chosen.Length<3 || chosen[1]!=':' || chosen[2]!='\\' ||
                    new DriveInfo(Path.GetPathRoot(chosen)).DriveType==DriveType.Network)
                {
                    Warning("请选用本地磁盘上的视频目录。");
                    return;
                }
                output=picker.SelectedPath;
                SyncFolder();
                LoadLatest();
                SaveOptions();
            }
        }
        void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(output);
                Process.Start("explorer.exe","\""+output+"\"");
            }
            catch (Exception e) { Warning(e.Message); }
        }
        void ShowFile()
        {
            if (!File.Exists(LastFile)) { OpenFolder(); return; }
            try { Process.Start("explorer.exe","/select,\""+LastFile+"\""); }
            catch(Exception e) { Warning(e.Message); }
        }
    }
}
