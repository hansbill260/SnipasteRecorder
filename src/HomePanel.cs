using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal sealed partial class Hub : Form
    {
        const int PanelWidth=552, PanelHeight=552;
        const int OutputTop=150, OutputHeight=163;
        const int SettingsTop=OutputTop+OutputHeight+12, SettingsHeight=211;
        Label status, folderNote, hotkeyNote, formatLine, videoName;
        CheckBox cursorBox,countBox,desktopBox,micBox;
        FrameChoice frameBox;
        PanelAction playButton, locateButton, snapButton, pasteButton;
        ToolTip hint;
        string latestVideo;
        float panelScale=1;
        readonly List<Action<float>> homeMetrics=new List<Action<float>>();

        void LayoutHome()
        {
            Text="录屏助手 "+typeof(Hub).Assembly.GetName().Version.ToString(3);
            AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true; SuspendLayout();
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            BackColor=Style.Base;ForeColor=Style.Text;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            hint=new ToolTip { InitialDelay=450, ReshowDelay=200, AutoPopDelay=7000 };
            Heading("屏幕录制",28);
            hotkeyNote=HomeLabel("选区 / 停止    Ctrl + Alt + R",240,28,276,28,13,Style.Muted,false,true);
            var start=ActionButton("选择区域录制",Mark.Area,ActionLook.Main,36,68,214,52,delegate{Pick();});
            snapButton=ActionButton("截图标注",Mark.Camera,ActionLook.Tool,262,68,137,52,delegate{CaptureShot(Rectangle.Empty);});
            pasteButton=ActionButton("贴图",Mark.Pin,ActionLook.Tool,411,68,105,52,delegate{PasteShot();});
            hint.SetToolTip(start,"拖动框选，按 Enter 开始录制。单击或按 F 选择整屏。");
            snapButton.Shortcut=Keys.F1.ToString();
            pasteButton.Shortcut=Keys.F3.ToString();
            hint.SetToolTip(snapButton,"框选截图，画线、标注、复制或贴图");
            hint.SetToolTip(pasteButton,"把剪贴板里的图片置顶到桌面");

            Heading("输出结果",OutputTop+13);
            ActionButton("打开目录",Mark.Folder,ActionLook.Link,410,OutputTop+10,112,35,delegate{OpenFolder();});
            HomeLabel("保存到",34,OutputTop+48,62,32,14,Style.Muted,false,false);
            folderNote=Place(new PathLine(),95,OutputTop+48,345,32,14,false);
            ActionButton("更改",Mark.None,ActionLook.Link,454,OutputTop+47,68,34,delegate{ChangeFolder();});
            videoName=HomeLabel("",88,OutputTop+100,280,25,14,Style.Text,true,false);
            status=HomeLabel("",88,OutputTop+125,280,23,13,Style.Muted,false,false);
            playButton=ActionButton("播放",Mark.Play,ActionLook.Tinted,375,OutputTop+106,80,36,delegate{OpenLatest(true);});
            locateButton=ActionButton("定位",Mark.None,ActionLook.Link,462,OutputTop+106,60,36,delegate{OpenLatest(false);});
            hint.SetToolTip(locateButton,"在文件夹中选中这个视频");
            hint.SetToolTip(playButton,"用系统默认播放器打开");
            SyncFolder();
            SetLatest(null,TimeSpan.Zero);

            Heading("录制设置",SettingsTop+13);
            formatLine=HomeLabel("",202,SettingsTop+13,314,28,13,Style.Muted,false,true);
            desktopBox=Switch("电脑声音",Mark.Speaker,36,SettingsTop+49,false);
            micBox=Switch("麦克风",Mark.Mic,294,SettingsTop+49,false);
            cursorBox=Switch("录入鼠标",Mark.Mouse,36,SettingsTop+95,true);
            countBox=Switch("3 秒倒计时",Mark.Timer,294,SettingsTop+95,true);
            hint.SetToolTip(desktopBox,"录制默认播放设备的声音");
            hint.SetToolTip(micBox,"录制默认麦克风的声音，混录时建议佩戴耳机");
            hint.SetToolTip(cursorBox,"在视频中显示鼠标指针");
            desktopBox.CheckedChanged+=delegate{SyncSound();};
            micBox.CheckedChanged+=delegate{SyncSound();};
            SyncSound();
            HomeLabel("帧率",64,SettingsTop+156,42,38,15,Style.Text,false,false);
            frameBox=Place(new FrameChoice(),108,SettingsTop+156,150,38,14,false);
            hint.SetToolTip(frameBox,"每秒录制的帧数，可用方向键切换");
            SetupStartupOption();
            ScaleHome(Style.ScaleFactor(),Screen.PrimaryScreen.WorkingArea);
            ResumeLayout(false);
        }

        T Place<T>(T c,int left,int top,int w,int h,float size,bool bold) where T:Control
        {
            c.TabIndex=Controls.Count;Controls.Add(c);
            homeMetrics.Add(delegate(float s){
                c.Bounds=Rectangle.FromLTRB(Px(left,s),Px(top,s),Px(left+w,s),Px(top+h,s));
                c.Font=Style.Face(size*s,bold);
            });
            return c;
        }
        Label HomeLabel(string text,int x,int y,int w,int h,float font,Color color,bool bold,bool right)
        {
            return Place(new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,
                TextAlign=right?ContentAlignment.MiddleRight:ContentAlignment.MiddleLeft,
                ForeColor=color,BackColor=Color.White},x,y,w,h,font,bold);
        }
        void Heading(string title,int y){HomeLabel(title,64,y,135,28,18,Style.Text,true,false);}
        PanelAction ActionButton(string text,Mark mark,ActionLook look,int x,int y,int w,int h,EventHandler click)
        {
            return Place(new PanelAction(text,mark,look,click),x,y,w,h,
                look==ActionLook.Main?17:look==ActionLook.Tool?15:14,look==ActionLook.Main);
        }
        CheckBox Switch(string text,Mark mark,int x,int y,bool value)
        {
            return Place(new PanelSwitch(text,mark){Checked=value},x,y,222,42,15,false);
        }
        static int Px(int value,float scale){return (int)Math.Round(value*scale);}
        void ScaleHome(float requested,Rectangle work)
        {
            float s=Math.Min(requested,Math.Min((work.Width-36f)/PanelWidth,(work.Height-70f)/PanelHeight));
            panelScale=Math.Max(0.6f,s);
            SuspendLayout();
            ClientSize=new Size(Px(PanelWidth,panelScale),Px(PanelHeight,panelScale));
            foreach(var apply in homeMetrics)apply(panelScale);
            ResumeLayout(false);
            Invalidate(true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g=e.Graphics;var state=g.Save();
            g.ScaleTransform(panelScale,panelScale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            PanelInk.Round(g,new RectangleF(16,16,520,122),15,Color.White,Style.Border);
            PanelInk.Round(g,new RectangleF(16,OutputTop,520,OutputHeight),15,Color.White,Style.Border);
            PanelInk.Round(g,new RectangleF(16,SettingsTop,520,SettingsHeight),15,Color.White,Style.Border);
            PanelInk.Icon(g,Mark.Screen,Style.Blue,36,31,22);
            PanelInk.Icon(g,Mark.Output,Style.Blue,36,OutputTop+16,22);
            PanelInk.Icon(g,Mark.Settings,Style.Blue,36,SettingsTop+16,22);
            PanelInk.Icon(g,Mark.Speed,Style.Muted,37,SettingsTop+165,20);
            using(var rule=new Pen(Color.FromArgb(228,234,243),1/panelScale))
            {
                g.DrawLine(rule,36,OutputTop+89,516,OutputTop+89);
                g.DrawLine(rule,276,SettingsTop+55,276,SettingsTop+131);
                g.DrawLine(rule,36,SettingsTop+144,516,SettingsTop+144);
                g.DrawLine(rule,276,SettingsTop+158,276,SettingsTop+192);
            }
            bool hasResult=latestVideo!=null;
            PanelInk.Round(g,new RectangleF(36,OutputTop+104,40,40),10,hasResult?Style.BlueLight:Style.Surface,Color.Empty);
            PanelInk.Icon(g,Mark.Video,hasResult?Style.Blue:Style.Muted,45,OutputTop+113,22);
            g.Restore(state);
        }

        void SyncSound()
        {
            formatLine.Text="MP4   ·   H.264   ·   "+(desktopBox.Checked?
                (micBox.Checked?"混合录音":"仅电脑声音"):(micBox.Checked?"仅麦克风":"无声视频"));
        }
        void SyncFolder()
        {
            folderNote.Text=output;
            hint.SetToolTip(folderNote,output);
        }
        void LoadLatest()
        {
            // Only our timestamped MP4 names in the selected folder. No thumbnail or media decoding.
            string chosen=null;
            try
            {
                if(Directory.Exists(output))
                {
                    foreach(string path in Directory.EnumerateFiles(output,"录屏 *.mp4",SearchOption.TopDirectoryOnly))
                    {
                        DateTime stamp;
                        if(!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path),
                            "'录屏 'yyyy-MM-dd HH-mm-ss-fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp))continue;
                        if(chosen!=null && String.CompareOrdinal(path,chosen)<=0)continue;
                        try
                        {
                            var file=new FileInfo(path);
                            if((file.Attributes&FileAttributes.ReparsePoint)==0 && file.Length>0)chosen=path;
                        }
                        catch(IOException){}
                        catch(UnauthorizedAccessException){}
                    }
                }
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            SetLatest(chosen,TimeSpan.Zero);
        }

        void SetLatest(string file,TimeSpan duration)
        {
            FileInfo info=null;
            if(!String.IsNullOrEmpty(file))
            {
                var candidate=new FileInfo(file);
                if(candidate.Exists && candidate.Length>0)info=candidate;
            }
            latestVideo=info==null?null:info.FullName;
            bool ready=info!=null;
            playButton.Visible=locateButton.Visible=ready;
            videoName.Text=ready?info.Name:"暂无录制视频";
            videoName.ForeColor=ready?Style.Text:Style.Muted;
            hint.SetToolTip(videoName,latestVideo??"");
            status.ForeColor=Style.Muted;
            if(ready)
            {
                string size=info.Length<1048576?Math.Ceiling(info.Length/1024.0)+" KB":
                    info.Length<1073741824?(info.Length/1048576.0).ToString("0.0")+" MB":
                    (info.Length/1073741824.0).ToString("0.00")+" GB";
                string time=duration>TimeSpan.Zero?
                    String.Format("{0:00}:{1:00}:{2:00}",(int)duration.TotalHours,duration.Minutes,duration.Seconds):
                    info.LastWriteTime.ToString("MM-dd HH:mm");
                status.Text=(duration>TimeSpan.Zero?"已保存":"最近录制")+"   ·   "+time+"   ·   "+size;
            }
            else status.Text="录制完成后可在这里播放";
            hint.SetToolTip(status,status.Text);
            Invalidate();
        }
        void OpenLatest(bool play)
        {
            if(Busy)return;
            string file=latestVideo;
            if(!File.Exists(file)){LoadLatest();return;}
            try
            {
                if(play)Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
                else Process.Start("explorer.exe","/select,\""+file+"\"");
            }
            catch(Exception e){Warning(e.Message);}
        }
    }
}
