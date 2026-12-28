using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace SnipasteRecorder
{
    internal sealed partial class Hub : Form
    {
        const int HotKey=53,ShotKey=54,PinKey=55;
        bool ownShotKey,ownPinKey;
        ShotEditor shot;
        readonly string options=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SnipasteRecorder","settings.txt");
        readonly Timer tick = new Timer {Interval=100};
        readonly Stopwatch watch = new Stopwatch();
        readonly bool testing;
        string output;
        NotifyIcon tray;
        ContextMenuStrip menu;
        ToolStripMenuItem toggle;
        RegionPicker picking;
        RecorderBar bar;
        LiveEditor liveEditor;
        RecordingOverlay overlay;
        Capture engine;
        Rectangle region;
        bool quitting, countdown, saving, restore, pausedForDialog;
        int delay;
        string notice;
        internal string LastFile {get; private set;}
        internal string LastError {get; private set;}
        internal bool CanHotkey {get; private set;}
        internal bool Recording { get { return engine!=null && engine.Started && engine.Alive && !saving; } }
        internal bool Busy { get { return countdown || engine!=null || picking!=null || shot!=null || saving || pausedForDialog; } }

        internal Hub(string outputDirectory,bool testing)
        {
            this.testing=testing;
            string video=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if(String.IsNullOrWhiteSpace(video))
                video=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Videos");
            output=outputDirectory??Path.Combine(video,"Snipaste录屏");
            LayoutHome();
            // Create a stable HWND for the hotkey even when starting in the tray.
            IntPtr hwnd=Handle;
            tick.Tick+=Tick;
            if (testing) return;
            ReadOptions();
            LoadLatest();
            CanHotkey=Program.RegisterHotKey(hwnd,HotKey,0x4003,(uint)Keys.R);
            // Never displace another application's F1/F3 bindings.
            ownShotKey=Program.RegisterHotKey(hwnd,ShotKey,0x4000,(uint)Keys.F1);
            ownPinKey=Program.RegisterHotKey(hwnd,PinKey,0x4000,(uint)Keys.F3);
            if(!ownShotKey)hint.SetToolTip(snapButton,"点击进入内置截图标注。全局 F1 已由其他程序注册。");
            if(!ownPinKey)hint.SetToolTip(pasteButton,"点击置顶剪贴板图片。全局 F3 已由其他程序注册。");
            if(!CanHotkey)
            {
                hotkeyNote.Text="快捷键已占用，请用托盘菜单";
                hotkeyNote.ForeColor=Style.Pink;
            }
            menu=new ContextMenuStrip();
            toggle=new ToolStripMenuItem("选择区域录制",null,delegate{ Toggle(); });
            if(CanHotkey)toggle.ShortcutKeyDisplayString="Ctrl+Alt+R";
            menu.Items.Add(toggle);
            menu.Items.Add("打开录屏面板",null,delegate{BringUp();});
            menu.Items.Add("打开视频目录",null,delegate{OpenFolder();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("截图标注",null,delegate{CaptureShot(Rectangle.Empty);})
                { ShortcutKeyDisplayString=snapButton.Shortcut });
            menu.Items.Add(new ToolStripMenuItem("贴图",null,delegate{PasteShot();})
                { ShortcutKeyDisplayString=pasteButton.Shortcut });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出录屏助手",null,delegate{Quit();});
            tray=new NotifyIcon { Icon=Icon,ContextMenuStrip=menu,Visible=true,Text="录屏助手 · Snipaste 伴侣" };
            tray.MouseClick+=delegate(object s,MouseEventArgs e) { if(e.Button==MouseButtons.Left) BringUp(); };
            tray.BalloonTipClicked+=delegate { if(!Busy && LastFile!=null) ShowFile(); };
            SystemEvents.SessionSwitch+=OnSession;
            SystemEvents.DisplaySettingsChanged+=OnDisplay;
            frameBox.SelectedIndexChanged+=delegate { SaveOptions(); };
            cursorBox.CheckedChanged+=delegate { SaveOptions(); };
            countBox.CheckedChanged+=delegate { SaveOptions(); };
            desktopBox.CheckedChanged+=delegate { SaveOptions(); };
            micBox.CheckedChanged+=delegate { SaveOptions(); };
        }

        void OnSession(object sender, SessionSwitchEventArgs e)
        {
            if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.RemoteDisconnect ||
                e.Reason==SessionSwitchReason.ConsoleDisconnect) EndOnEnvironmentChange();
        }
        void OnDisplay(object sender,EventArgs e) { EndOnEnvironmentChange(); }
        void EndOnEnvironmentChange()
        {
            try { if(IsHandleCreated && !IsDisposed) BeginInvoke((Action)delegate {
                if(shot!=null)shot.DialogResult=DialogResult.Cancel;
                else if(picking!=null)picking.DialogResult=DialogResult.Cancel;
                else StopRecording();
            }); }
            catch(InvalidOperationException) { }
        }
        void ReadOptions()
        {
            try
            {
                if(!File.Exists(options)) return;
                string[] lines=File.ReadAllLines(options);
                if(lines.Length<4) return;
                if(lines[0].Length>=3 && lines[0][1]==':' && lines[0][2]=='\\') output=Path.GetFullPath(lines[0]);
                int i;
                if (Int32.TryParse(lines[1],out i) && i>=0 && i<=2) frameBox.SelectedIndex=i;
                cursorBox.Checked=lines[2]=="1";
                countBox.Checked=lines[3]=="1";
                desktopBox.Checked=lines.Length>4 && lines[4]=="1";
                micBox.Checked=lines.Length>5 && lines[5]=="1";
                SyncFolder();
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(ArgumentException) { }
            catch(NotSupportedException) { }
        }
        void SaveOptions()
        {
            if(testing) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(options));
                File.WriteAllLines(options,new[]{output,frameBox.SelectedIndex.ToString(),cursorBox.Checked?"1":"0",countBox.Checked?"1":"0",
                    desktopBox.Checked?"1":"0",micBox.Checked?"1":"0"});
            }
            catch(Exception) { hotkeyNote.Text="设置仅在此次运行有效";hotkeyNote.ForeColor=Style.Pink; }
        }

        internal void BringUp()
        {
            if(testing || quitting || pausedForDialog) return;
            if(shot!=null) {shot.Activate();return;}
            if(picking!=null) { picking.Activate(); return; }
            if(bar!=null) { bar.BringToFront(); return; }
            if(latestVideo!=null && !File.Exists(latestVideo))LoadLatest();
            if(!Visible) Show();
            WindowState=FormWindowState.Normal;
            Activate();
        }
        void Warning(string message)
        {
            LastError=message;
            if(testing || quitting) return;
            BringUp();
            pausedForDialog=true;
            try { MessageBox.Show(this,message,"录屏助手",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            finally { pausedForDialog=false; }
        }
        void CaptureShot(Rectangle preset)
        {
            if(Busy || quitting || testing)return;
            bool returnToPanel=Visible || (!preset.IsEmpty && restore);
            Rectangle record=Rectangle.Empty;
            Hide();
            pausedForDialog=true;
            try
            {
                System.Threading.Thread.Sleep(95);
                var bounds=SystemInformation.VirtualScreen;
                using(var frozen=ShotFiles.Freeze(bounds))
                using(shot=new ShotEditor(frozen,bounds,preset))
                {
                    bool cancelled=shot.ShowDialog()!=DialogResult.OK;
                    if(shot.PinImage!=null)Pin(shot.PinImage,shot.PinAt);
                    if(!cancelled)record=shot.RecordingArea;
                    if(record.IsEmpty)returnToPanel&=cancelled;
                }
            }
            catch(Exception ex)
            {
                shot=null;pausedForDialog=false;Warning(ex.Message);return;
            }
            finally { shot=null;pausedForDialog=false; }
            if(!record.IsEmpty && !quitting){PickArea(record,returnToPanel);return;}
            if(returnToPanel && !quitting)BringUp();
        }
        void Pin(Bitmap image,Point at)
        {
            var pin=new PinnedShot(image,at);
            try { pin.Show(); }
            catch { pin.Dispose();throw; }
        }
        void PasteShot()
        {
            if(Busy || quitting || testing)return;
            try
            {
                using(var image=Clipboard.GetImage())
                {
                    if(image==null)
                    {
                        if(!ownPinKey && File.Exists(SnipasteLink.Location))
                        {Hide();SnipasteLink.Invoke("paste");return;}
                        throw new InvalidOperationException("请先复制一张图片，或者在截图工具条中点贴图。");
                    }
                    Point p=Cursor.Position;
                    p.Offset(-image.Width/2,-image.Height/2);
                    Pin(new Bitmap(image),p);
                    Hide();
                }
            }
            catch(Exception ex){Warning(ex.Message);}
        }

        void Toggle()
        {
            if(quitting || saving || pausedForDialog) return;
            if(picking!=null) {picking.DialogResult=DialogResult.Cancel; return;}
            if (Busy) StopRecording();
            else Pick();
        }
        void Pick()
        {
            PickArea(Rectangle.Empty,Visible);
        }
        void PickArea(Rectangle initial,bool showAfter)
        {
            if (Busy||quitting||testing) return;
            restore=showAfter;
            Hide();
            Rectangle selected=Rectangle.Empty;
            bool snip=false;
            try
            {
                using (picking=new RegionPicker())
                {
                    picking.InitialArea=initial;
                    picking.DesktopSound=desktopBox.Checked;
                    picking.Microphone=micBox.Checked;
                    if (picking.ShowDialog()==DialogResult.OK)
                    {
                        selected=picking.Selection;
                        snip=picking.UseScreenshot;
                        if(!snip)
                        {
                            desktopBox.Checked=picking.DesktopSound;
                            micBox.Checked=picking.Microphone;
                        }
                    }
                }
            }
            catch(Exception ex) { picking=null; Warning(ex.Message); return; }
            finally { picking=null; }
            if (quitting) return;
            if(selected.IsEmpty) { if (restore) BringUp(); return; }
            if(snip)
            {
                CaptureShot(selected);
                return;
            }
            StartRegion(selected);
        }

        internal void StartRegion(Rectangle selected)
        {
            if(Busy||quitting) return;
            LastError=null;
            LastFile=null;
            notice=null;
            if(selected.Width<32 || selected.Height<32 || !SystemInformation.VirtualScreen.Contains(selected))
            { Warning("选区超出当前桌面，请重新框选。"); return; }
            region=selected;
            delay=testing?0:countBox.Checked?3000:230;
            countdown=true;
            if(!testing)
            {
                Hide();
                try
                {
                    overlay=new RecordingOverlay(selected);
                    overlay.Show();
                    bar=new RecorderBar(selected,StopRecording,desktopBox.Checked,micBox.Checked);
                    bar.InkRequested+=ToggleInk;
                    bar.Status("倒计时",delay==3000?"3":"就绪","取消");
                    bar.Show();
                    toggle.Text="取消倒计时";
                }
                catch(Exception ex)
                {
                    Reset();
                    Warning("无法建立录制区域。"+ex.Message);
                    return;
                }
            }
            watch.Restart();
            tick.Start();
            if(testing) Launch();
        }
        void ToggleInk()
        {
            if(!Recording || bar==null || quitting)return;
            try
            {
                if(liveEditor==null)
                {
                    liveEditor=new LiveEditor(region,bar,InkFailed);
                    liveEditor.Open();
                }
                else liveEditor.ToggleTools();
            }
            catch(Exception ex){InkFailed(ex.Message);}
        }
        void InkFailed(string error)
        {
            CloseInk();
            if(tray!=null)tray.ShowBalloonTip(3500,"标注未能显示，录制仍在继续",error,ToolTipIcon.Warning);
        }
        void CloseInk()
        {
            if(liveEditor!=null){liveEditor.Dispose();liveEditor=null;}
        }
        void Launch()
        {
            countdown=false;
            try
            {
                if(!SystemInformation.VirtualScreen.Contains(region)) throw new Exception("显示器设置变更，请重新框选。");
                string file=Path.Combine(output,"录屏 "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture)+".mp4");
                int fps=FrameChoice.Rates[frameBox.SelectedIndex];
                engine=new Capture(SnipasteRecorder.Capture.LocateFFmpeg(),region,file,fps,!testing && cursorBox.Checked,
                    !testing && desktopBox.Checked,!testing && micBox.Checked);
                engine.Start();
                LastFile=file;
                watch.Restart();
                if(!testing)
                {
                    bar.Status("启动中","00:00:00","停止");
                    toggle.Text="停止并保存";
                    tray.Text="录制中 · 点击控制条停止";
                }
            }
            catch(Exception ex)
            {
                if(engine!=null)engine.Dispose();
                engine=null;
                Reset();
                Warning(ex.Message);
            }
        }

        void Tick(object sender,EventArgs e)
        {
            if(saving) return;
            if(countdown)
            {
                long left=delay-watch.ElapsedMilliseconds;
                if(left<=0) Launch();
                else if(bar!=null && delay>250) bar.Status("倒计时",((left+999)/1000).ToString(),"取消");
                return;
            }
            if(engine==null) return;
            if(engine.AudioError!=null) {notice=engine.AudioError; StopRecording(); return;}
            if(!engine.Alive || (!engine.Started && watch.Elapsed.TotalSeconds>12))
            {
                notice=engine.Alive?"录制启动超时，请重新选择区域。":"录制进程意外结束，请检查视频。";
                StopRecording();return;
            }
            if(bar!=null && engine.Started)
            {
                bar.Status("录制中",TimeText(),"停止");
                bar.ShowLevels(engine.DesktopLevel,engine.MicrophoneLevel);
            }
        }
        string TimeText()
        {
            var t=watch.Elapsed;
            return ((int)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");
        }

        internal async void StopRecording()
        {
            if(saving) return;
            if(countdown)
            {
                Reset();
                if(restore) BringUp();
                return;
            }
            if(engine==null) return;
            saving=true;
            tick.Stop();
            watch.Stop();
            if(bar!=null) bar.Status("保存中",TimeText(),"");
            Capture c=engine;
            bool ok=false;
            try { ok=await Task.Run(new Func<bool>(c.Stop)); }
            catch(Exception ex) { notice=ex.Message; }
            string reason=c.LastError;
            c.Dispose();
            engine=null;
            if(IsDisposed) return;
            Reset();
            if(quitting) { ExitNow(); return; }
            if(!ok || notice!=null)
            {
                string why=String.IsNullOrWhiteSpace(reason)?notice:reason;
                Warning((why??"未能完成录制。")+(File.Exists(LastFile)?Environment.NewLine+"已保留文件，可检查能否播放。"+Environment.NewLine+LastFile:""));
                return;
            }
            SetLatest(LastFile,watch.Elapsed);
            if(testing) return;
            if(restore) BringUp();
            else tray.ShowBalloonTip(4000,"视频已保存，点击查看",LastFile,ToolTipIcon.Info);
        }

        void Reset()
        {
            watch.Stop(); tick.Stop(); countdown=false; saving=false;
            CloseInk();
            if(bar!=null){bar.Dispose(); bar=null;}
            if(overlay!=null){overlay.Dispose(); overlay=null;}
            if(!testing)
            {
                toggle.Text="选择区域录制";
                tray.Text="录屏助手 · Snipaste 伴侣";
            }
        }
        internal void Quit()
        {
            quitting=true;
            if(shot!=null)shot.DialogResult=DialogResult.Cancel;
            if(picking!=null) picking.DialogResult=DialogResult.Cancel;
            if(engine!=null) { StopRecording(); return; }
            ExitNow();
        }
        void ExitNow()
        {
            Dispose();
            if(!testing)Application.ExitThread();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(!quitting && e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; Hide(); return; }
            base.OnFormClosing(e);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState==FormWindowState.Minimized) { Hide(); WindowState=FormWindowState.Normal; }
        }
        // For unregistered local key presses, dispatch to the same actions as the panel.
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(!testing && !Busy && !quitting && (keyData==Keys.F1 || keyData==Keys.F3))
            {
                if(keyData==Keys.F1)CaptureShot(Rectangle.Empty);else PasteShot();
                return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x312 && m.WParam.ToInt32()==HotKey) { Toggle(); return; }
            if(m.Msg==0x312 && m.WParam.ToInt32()==ShotKey && ownShotKey){CaptureShot(Rectangle.Empty);return;}
            if(m.Msg==0x312 && m.WParam.ToInt32()==PinKey && ownPinKey)
            {
                if(shot!=null)shot.PinSelection();else PasteShot();
                return;
            }
            if(m.Msg==0x11 && engine!=null) engine.Stop();
            if(m.Msg==0x02e0 && m.LParam!=IntPtr.Zero && frameBox!=null)
            {
                var position=new Point(Marshal.ReadInt32(m.LParam),Marshal.ReadInt32(m.LParam,4));
                var work=Screen.FromPoint(position).WorkingArea;
                ScaleHome((m.WParam.ToInt64()&65535)/96f,work);
                Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,position.X)),
                    Math.Max(work.Top,Math.Min(work.Bottom-Height,position.Y)));
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !IsDisposed)
            {
                if(!testing)
                {
                    SystemEvents.SessionSwitch-=OnSession;
                    SystemEvents.DisplaySettingsChanged-=OnDisplay;
                }
                if(CanHotkey && IsHandleCreated) Program.UnregisterHotKey(Handle,HotKey);
                if(ownShotKey && IsHandleCreated)Program.UnregisterHotKey(Handle,ShotKey);
                if(ownPinKey && IsHandleCreated)Program.UnregisterHotKey(Handle,PinKey);
                tick.Dispose();
                if(tray!=null) { tray.Visible=false;tray.Dispose(); }
                if(menu!=null) menu.Dispose();
                CloseInk();
                if(bar!=null)bar.Dispose();
                if(overlay!=null)overlay.Dispose();
                if(engine!=null)engine.Dispose();
                if(hint!=null)hint.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
