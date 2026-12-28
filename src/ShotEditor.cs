using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal static class ShotFiles
    {
        internal static void Copy(Bitmap image)
        {
            // Persist the clipboard data before the caller disposes the export bitmap.
            var data=new DataObject(DataFormats.Bitmap,image);
            Clipboard.SetDataObject(data,true,6,55);
        }
        internal static bool Save(Bitmap image,IWin32Window owner)
        {
            using(var dialog=new SaveFileDialog {
                Title="保存标注截图",FileName="截图 "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"),
                Filter="PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg",DefaultExt="png",
                RestoreDirectory=true,OverwritePrompt=true,AddExtension=true })
            {
                if(dialog.ShowDialog(owner)!=DialogResult.OK)return false;
                string ext=Path.GetExtension(dialog.FileName).ToLowerInvariant();
                if(ext!=".jpg" && ext!=".jpeg" && ext!=".png")
                    throw new InvalidOperationException("请使用 .png、.jpg 或 .jpeg 文件名。");
                image.Save(dialog.FileName,ext==".png"?ImageFormat.Png:ImageFormat.Jpeg);
                return true;
            }
        }
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        internal static Bitmap Freeze(Rectangle screen)
        {
            // Only called on an explicit screenshot action, after the picker is closed.
            DwmFlush();
            var result=new Bitmap(screen.Width,screen.Height,PixelFormat.Format32bppRgb);
            try
            {
                using(var g=Graphics.FromImage(result))
                    g.CopyFromScreen(screen.Location,Point.Empty,screen.Size,CopyPixelOperation.SourceCopy);
                return result;
            }
            catch{result.Dispose();throw;}
        }
    }

    internal sealed class ShotEditor : InkSurface
    {
        readonly Bitmap source;
        readonly Rectangle screen;
        readonly Action<Bitmap> copyImage;
        readonly System.Diagnostics.Stopwatch tapClock=new System.Diagnostics.Stopwatch();
        Point firstTap;
        object beforeTap, clickMark;
        InkTool tapTool;
        Rectangle selection, original;
        Point start;
        Rectangle modeWork, modeBar;
        Point modeHover=new Point(-1,-1);
        int modePressed;
        bool recordingChoice, tooSmall;
        internal Rectangle RecordingArea {get;private set;}
        int resize;
        bool framing,finishing;
        const int LeftSide=1,RightSide=2,TopSide=4,BottomSide=8,MoveBox=16;
        internal Bitmap PinImage {get;private set;}
        internal Point PinAt {get;private set;}
        protected override Rectangle Canvas {get{return selection;}}

        internal ShotEditor(Bitmap image,Rectangle desktop,Rectangle selected,Action<Bitmap> copyImage=null) : base(desktop,false)
        {
            if(image==null || image.Size!=desktop.Size)throw new ArgumentException("截图大小与屏幕范围不一致。");
            DoubleBuffered=true;
            screen=desktop;source=image;
            this.copyImage=copyImage??ShotFiles.Copy;
            selection=Rectangle.Intersect(desktop,selected);
            if(selection.Width<2 || selection.Height<2)selection=Rectangle.Empty;
            else selection.Offset(-desktop.X,-desktop.Y);
            scale=Dpi(Cursor.Position);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds=screen;
            if(!selection.IsEmpty)Ready();
            else PositionModeBar(PointToClient(Cursor.Position));
            Activate();
        }
        void PositionModeBar(Point p)
        {
            Point absolute=PointToScreen(p);
            var work=Rectangle.Intersect(screen,Screen.FromPoint(absolute).WorkingArea);
            if(work.Width<=0 || work.Height<=0)work=screen;
            if(work==modeWork)return;
            modeWork=work;
            if(!modeBar.IsEmpty)Invalidate(Rectangle.Inflate(modeBar,4,4));
            scale=Dpi(absolute);
            work.Offset(-screen.X,-screen.Y);
            modeBar=CaptureModeBar.Bounds(work,scale);
            modeHover=new Point(-1,-1);
            Invalidate();
        }
        int HoverMode(Point p)
        {
            PositionModeBar(p);
            int hit=CaptureModeBar.Hit(modeBar,scale,p);
            if(hit!=CaptureModeBar.Hit(modeBar,scale,modeHover))
                Invalidate(Rectangle.Inflate(modeBar,4,4));
            modeHover=p;
            Cursor=hit==1 || hit==2?Cursors.Hand:hit==3?Cursors.Default:Cursors.Cross;
            return hit;
        }
        void Ready()
        {
            var r=RectangleToScreen(selection);
            if(recordingChoice)
            {
                if(r.Width<32 || r.Height<32)
                {
                    tooSmall=true;
                    selection=Rectangle.Empty;
                    Invalidate();
                    return;
                }
                // The live picker confirms audio and start. Drop only an odd
                // trailing pixel for the existing 4:2:0 encoder.
                RecordingArea=new Rectangle(r.X,r.Y,r.Width&~1,r.Height&~1);
                DialogResult=DialogResult.OK;
                return;
            }
            if(ink==null)StartTools(r,InkTool.Rect);
            else
            {
                palette.PlaceNear(r);
                if(!palette.Visible)palette.Show(this);
                SetTool();
            }
            Invalidate();
        }
        protected override void DisplayInk()
        {
            if(!selection.IsEmpty)Invalidate(selection);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.DrawImageUnscaled(source,0,0);
            using(var outside=new Region(ClientRectangle))
            using(var shade=new SolidBrush(Color.FromArgb(114,10,19,33)))
            {
                if(!selection.IsEmpty)outside.Exclude(selection);
                g.FillRegion(shade,outside);
            }
            if(selection.IsEmpty)
            {
                if(framing)return;
                if(modeBar.IsEmpty)PositionModeBar(PointToClient(Cursor.Position));
                CaptureModeBar.Draw(g,modeBar,scale,recordingChoice,modeHover);
                if(tooSmall && recordingChoice)
                {
                    Rectangle note=new Rectangle(modeBar.X,modeBar.Bottom+(int)(6*scale),modeBar.Width,(int)(32*scale));
                    PanelInk.Round(g,note,6*scale,Style.Text,Color.Empty);
                    using(var f=Style.Face(13*scale,true))
                        PanelInk.Caption(g,f,"录屏区域至少需要 32 × 32 像素，请重新框选",note,Color.White,true);
                }
                return;
            }
            if(ink!=null)
            {
                var state=g.Save();
                g.SetClip(selection,CombineMode.Intersect);
                ink.Draw(g,source);
                g.Restore(state);
            }
            int s=Math.Max(1,(int)Math.Round(scale));
            var border=Rectangle.Inflate(selection,s,s);
            using(var shadow=new Pen(Color.FromArgb(180,17,36,54),s*3))
            using(var pen=new Pen(Color.FromArgb(49,236,179),s*2))
            {
                g.DrawRectangle(shadow,border);g.DrawRectangle(pen,border);
            }
            if(!framing && selection.Width>22*s && selection.Height>22*s)
            {
                using(var line=new Pen(Style.Blue,s))
                foreach(int x in new[]{selection.Left,selection.Left+selection.Width/2,selection.Right})
                foreach(int y in new[]{selection.Top,selection.Top+selection.Height/2,selection.Bottom})
                {
                    if(x!=selection.Left && x!=selection.Right && y!=selection.Top && y!=selection.Bottom)continue;
                    var dot=new Rectangle(x-3*s,y-3*s,6*s,6*s);
                    g.FillRectangle(Brushes.White,dot);g.DrawRectangle(line,dot);
                }
            }
            int bh=(int)(26*scale);
            int bw=Math.Min((int)(152*scale),Width);
            int by=selection.Top>=bh+10*s?selection.Top-bh-6*s:
                selection.Bottom+bh+6*s<Height?selection.Bottom+6*s:selection.Top+8*s;
            var badge=new Rectangle(Math.Max(0,Math.Min(Width-bw,selection.Left)),by,bw,bh);
            if(!framing && selection.IntersectsWith(badge))return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            PanelInk.Round(g,badge,5*scale,Style.Text,Color.Empty);
            using(var f=Style.Face(13*scale,true))
                PanelInk.Caption(g,f,selection.Width+" × "+selection.Height+" px",badge,Color.White,true);
        }

        int Hit(Point p)
        {
            int n=Math.Max(3,(int)(5*scale));
            if(selection.IsEmpty || !Rectangle.Inflate(selection,n,n).Contains(p))return 0;
            int edge=Math.Abs(p.X-selection.Left)<=n?LeftSide:Math.Abs(p.X-selection.Right)<=n?RightSide:0;
            edge|=Math.Abs(p.Y-selection.Top)<=n?TopSide:Math.Abs(p.Y-selection.Bottom)<=n?BottomSide:0;
            if(edge==0 && ink!=null && ink.Tool==InkTool.Pointer && !ink.HasInk && !ink.CanRedo)return MoveBox;
            return edge;
        }
        bool NearFirstTap(Point p)
        {
            Size tolerance=SystemInformation.DoubleClickSize;
            return Math.Abs(p.X-firstTap.X)*2<=tolerance.Width &&
                Math.Abs(p.Y-firstTap.Y)*2<=tolerance.Height;
        }
        void ResetTap()
        {
            tapClock.Reset();
            beforeTap=clickMark=null;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(finishing)return;
            if(ContinuePath(e)){ResetTap();return;}
            if(e.Button==MouseButtons.Right)
            {
                ResetTap();
                if(Typing)EndText(false);
                else if(ink!=null && ink.CanUndo)Command("undo");
                else Finish("close");
                return;
            }
            if(e.Button!=MouseButtons.Left || Stroking || framing)return;
            if(selection.IsEmpty)
            {
                modePressed=HoverMode(e.Location);
                if(modePressed!=0){Capture=true;return;}
                tooSmall=false;
            }
            if(ink!=null && selection.Contains(e.Location))
            {
                // A popup can change focus between clicks. Accept the native flag
                // as well as a second press within the Windows time/distance limits.
                bool paired=tapClock.IsRunning && tapClock.ElapsedMilliseconds<=SystemInformation.DoubleClickTime &&
                    NearFirstTap(e.Location) && (Typing || (tapTool==ink.Tool && tapTool!=InkTool.Text));
                if(e.Clicks>1 || paired)
                {
                    if(Typing)EndText(true);
                    // A number, pen dot or erasure from the first click should
                    // never appear in the copy. Keep every previous annotation.
                    if(clickMark!=null && NearFirstTap(e.Location) && Object.ReferenceEquals(clickMark,ink.StateToken))
                        ink.Undo();
                    ResetTap();
                    Command("copy");
                    return;
                }
            }
            ResetTap();
            if(Typing){EndText(true);return;}
            resize=Hit(e.Location);
            if(resize==0 && selection.Contains(e.Location) && ink!=null)
            {
                firstTap=e.Location;
                beforeTap=ink.StateToken;
                tapTool=ink.Tool;
                tapClock.Restart();
                BeginMark(e.Location);return;
            }
            if(resize==0 && ink!=null && (ink.HasInk||ink.CanRedo))return;
            original=selection;
            start=e.Location;
            framing=true;Capture=true;
            if(palette!=null)palette.Hide();
            if(resize==0)selection=Rectangle.Empty;
            Invalidate();
        }
        void Drag(Point p)
        {
            int x=Math.Max(0,Math.Min(ClientSize.Width,p.X)),y=Math.Max(0,Math.Min(ClientSize.Height,p.Y));
            if(resize==MoveBox)
            {
                selection.Location=new Point(Math.Max(0,Math.Min(ClientSize.Width-original.Width,original.X+x-start.X)),
                    Math.Max(0,Math.Min(ClientSize.Height-original.Height,original.Y+y-start.Y)));
            }
            else
            {
                int left=resize==0?start.X:(resize&LeftSide)!=0?x:original.Left;
                int top=resize==0?start.Y:(resize&TopSide)!=0?y:original.Top;
                int right=resize==0 || (resize&RightSide)!=0?x:original.Right;
                int bottom=resize==0 || (resize&BottomSide)!=0?y:original.Bottom;
                selection=Rectangle.FromLTRB(Math.Min(left,right),Math.Min(top,bottom),Math.Max(left,right),Math.Max(top,bottom));
            }
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(framing){ Drag(e.Location);return; }
            if(selection.IsEmpty){HoverMode(e.Location);return;}
            if(Stroking || Polyline || ink==null)return;
            switch(Hit(e.Location))
            {
                case LeftSide:case RightSide:Cursor=Cursors.SizeWE;break;
                case TopSide:case BottomSide:Cursor=Cursors.SizeNS;break;
                case TopSide|LeftSide:case BottomSide|RightSide:Cursor=Cursors.SizeNWSE;break;
                case TopSide|RightSide:case BottomSide|LeftSide:Cursor=Cursors.SizeNESW;break;
                case MoveBox:Cursor=Cursors.SizeAll;break;
                default:MarkCursor(e.Location);break;
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool mark=Stroking && e.Button==MouseButtons.Left && tapClock.IsRunning;
            base.OnMouseUp(e);
            if(e.Button==MouseButtons.Left && modePressed!=0)
            {
                int key=modePressed;
                modePressed=0;
                Capture=false;
                if(HoverMode(e.Location)==key && (key==1 || key==2))
                {
                    recordingChoice=key==2;
                    tooSmall=false;
                    Invalidate();
                }
                return;
            }
            if(Polyline){ResetTap();return;}
            if(mark)
            {
                if(!NearFirstTap(e.Location))ResetTap();
                else if(!Object.ReferenceEquals(beforeTap,ink.StateToken))clickMark=ink.StateToken;
            }
            if(!framing || e.Button!=MouseButtons.Left)return;
            Drag(e.Location);framing=false;Capture=false;
            if(!recordingChoice && (selection.Width<8 || selection.Height<8))selection=original;
            if(selection.IsEmpty){Invalidate();return;}
            Ready();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture)modePressed=0;
            if(framing && !Capture)
            {
                framing=false;selection=original;
                if(selection.IsEmpty)Invalidate();else Ready();
            }
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key)
        {
            ResetTap();
            if(framing || modePressed!=0 || finishing || Typing || (Polyline && key==Keys.Enter))return base.ProcessCmdKey(ref m,key);
            if(key==Keys.F && !Stroking)
            {
                CompletePath();
                selection=RectangleToClient(Screen.FromPoint(Cursor.Position).Bounds);
                selection.Intersect(ClientRectangle);
                if(!selection.IsEmpty)Ready();
                return true;
            }
            if(ink!=null && !Stroking)
            {
                if(key==Keys.Enter || key==(Keys.Control|Keys.C)){Command("copy");return true;}
                if(key==(Keys.Control|Keys.S)){Command("save");return true;}
                if(key==Keys.F3 || key==(Keys.Control|Keys.P)){Command("pin");return true;}
            }
            return base.ProcessCmdKey(ref m,key);
        }
        internal void PinSelection()
        {
            if(!framing && !finishing && ink!=null && !Stroking)Command("pin");
        }

        // The exported pixels come from the frozen frame, never from the UI windows.
        internal Bitmap Compose()
        {
            if(selection.Width<=0 || selection.Height<=0)throw new InvalidOperationException("请先框选截图区域。");
            Bitmap result=source.Clone(selection,PixelFormat.Format32bppRgb);
            try
            {
                using(var g=Graphics.FromImage(result))
                {
                    g.TranslateTransform(-selection.X,-selection.Y);
                    if(ink!=null)ink.Draw(g,source);
                }
                return result;
            }
            catch{result.Dispose();throw;}
        }
        protected override void Finish(string cmd)
        {
            if(finishing)return;
            if(cmd=="close"){DialogResult=DialogResult.Cancel;return;}
            if(ink==null || selection.Width<1 || selection.Height<1)return;
            finishing=true;
            try
            {
                if(cmd=="pin")
                {
                    PinAt=PointToScreen(selection.Location);
                    PinImage=Compose();
                }
                else using(Bitmap image=Compose())
                {
                    if(cmd=="copy")copyImage(image);
                    else if(cmd=="save")
                    {
                        palette.Hide();
                        if(!ShotFiles.Save(image,this)){palette.Show(this);Activate();return;}
                    }
                    else return;
                }
                DialogResult=DialogResult.OK;
            }
            catch(Exception ex)
            {
                MessageBox.Show(this,ex.Message,"无法导出截图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                if(!palette.Visible)palette.Show(this);
            }
            finally{finishing=false;}
        }
    }
}
