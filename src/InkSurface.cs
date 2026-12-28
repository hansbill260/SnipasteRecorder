using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace SnipasteRecorder
{
    // Both editors use physical coordinates relative to the top-left of their canvas.
    internal abstract class InkSurface : Form, IMessageFilter
    {
        protected InkModel ink;
        protected InkToolbar palette;
        protected float scale;
        protected readonly bool live;
        InkTextInput input;
        bool stroking,dragged,movingText,filterInstalled;
        string wheelTarget;
        object stateAtPress,recentMark;
        readonly System.Diagnostics.Stopwatch vertexClock=new System.Diagnostics.Stopwatch();
        Point lastVertexClick;
        Point anchor, pressPoint;
        int textIndex=-1, previousSize, wheelRemainder;
        Color previousColor;

        protected InkSurface(Rectangle area,bool live)
        {
            this.live=live;
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false; TopMost=true;
            Bounds=area;
            BackColor=Color.Black;
            Cursor=Cursors.Cross;
            KeyPreview=true;
            Text=live?"录屏标注":"截图标注";
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt,uint flags);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
        [DllImport("user32.dll")] protected static extern bool SetWindowDisplayAffinity(IntPtr window,uint flags);

        protected static float Dpi(Point where)
        {
            try {
                uint dx,dy;
                if(GetDpiForMonitor(MonitorFromPoint(where,2),0,out dx,out dy)==0 && dx>0)return dx/96f;
            } catch(DllNotFoundException){} catch(EntryPointNotFoundException){}
            return Style.ScaleFactor();
        }

        protected void StartTools(Rectangle screenArea,InkTool tool)
        {
            scale=Dpi(Screen.FromRectangle(screenArea).Bounds.Location);
            ink=new InkModel(scale){ Tool=tool };
            palette=new InkToolbar(ink,live,screenArea,scale,Command);
            palette.MouseWheel+=delegate(object sender,MouseEventArgs e){
                string target=palette.WheelTarget(palette.PointToScreen(e.Location));
                if(target!=null)Roll(e.Delta,target);
                var handled=e as HandledMouseEventArgs;
                if(handled!=null)handled.Handled=true;
            };
            Application.AddMessageFilter(this);
            filterInstalled=true;
            palette.Show(this);
            palette.PlaceNear(screenArea);
            palette.RefreshState();
            SetTool();
        }

        protected abstract void DisplayInk();
        protected abstract void Finish(string command);
        protected abstract Rectangle Canvas {get;}
        protected virtual void SetTool()
        {
            Cursor=ink.Tool==InkTool.Text?Cursors.IBeam:ink.Tool==InkTool.Pointer?Cursors.Default:Cursors.Cross;
        }
        protected void ChangeTool(InkTool next)
        {
            if(ink==null || (live && next==InkTool.Mosaic))return;
            ink.Tool=next;
            Command("tool");
        }

        protected void Command(string command)
        {
            if(IsDisposed || Disposing || ink==null)return;
            if(command=="style")
            {
                if(input!=null)input.ApplyStyle(ink.FontSize,ink.Color);
                Updated();
                return;
            }
            if(input!=null)EndText(true);
            if(stroking)CancelStroke();
            if(Polyline)
            {
                if(command=="undo"){BackOnePoint();return;}
                if(command=="redo")return;
                if(command=="clear")ink.Cancel();
                else CompletePath();
            }
            if(command=="tool" || command=="clear" || command=="undo" || command=="redo")
                recentMark=null;
            switch(command)
            {
                case "tool": wheelRemainder=0;SetTool();break;
                case "undo":ink.Undo();break;
                case "redo":ink.Redo();break;
                case "clear":ink.Clear();break;
                default:Finish(command);return;
            }
            Updated();
        }

        protected void Updated()
        {
            if(palette!=null && !palette.IsDisposed)palette.RefreshState();
            DisplayInk();
        }
        protected bool Stroking {get{return stroking;}}
        protected bool Polyline {get{return ink!=null && ink.IsPolyline;}}
        protected bool Typing {get{return input!=null;}}
        void BackOnePoint()
        {
            vertexClock.Reset();
            ink.RemoveVertex();
            Updated();
        }
        protected void CompletePath()
        {
            if(!Polyline)return;
            vertexClock.Reset();
            bool usable=ink.VertexCount>=2;
            ink.FinishPolyline();
            recentMark=usable?ink.StateToken:null;
            Updated();
        }
        // The first press of a double click has already placed the last vertex.
        // Leave the final hover segment out, even if the pointer jittered a bit.
        protected bool ContinuePath(MouseEventArgs e)
        {
            if(!Polyline)return false;
            if(e.Button==MouseButtons.Right){BackOnePoint();return true;}
            if(e.Button!=MouseButtons.Left || !Canvas.Contains(e.Location))return true;
            var size=SystemInformation.DoubleClickSize;
            bool near=Math.Abs(e.X-lastVertexClick.X)*2<=size.Width &&
                Math.Abs(e.Y-lastVertexClick.Y)*2<=size.Height;
            bool paired=near && vertexClock.IsRunning &&
                vertexClock.ElapsedMilliseconds<=SystemInformation.DoubleClickTime;
            if(e.Clicks>1 || paired)
            {
                if(!near)ink.AddVertex(e.Location,(ModifierKeys&Keys.Shift)!=0);
                // Double clicking an empty area should still copy the screenshot
                // when the line tool is selected but no segment has been drawn.
                bool copy=!live && ink.VertexCount==1 && near;
                CompletePath();
                if(copy)Command("copy");
            }
            else
            {
                ink.AddVertex(e.Location,(ModifierKeys&Keys.Shift)!=0);
                lastVertexClick=e.Location;
                vertexClock.Restart();
                Updated();
            }
            return true;
        }
        protected void CancelStroke()
        {
            if(!stroking)return;
            stroking=false;
            movingText=false;
            stateAtPress=null;
            ink.Cancel(); Capture=false;
            Updated();
        }
        protected void MarkCursor(Point p)
        {
            if(ink==null)return;
            int index,size;Point at;string value;Color color;
            if((ink.Tool==InkTool.Text || ink.Tool==InkTool.Pointer) && Canvas.Contains(p)
                && ink.TryGetText(p,out index,out at,out value,out size,out color))Cursor=Cursors.SizeAll;
            else Cursor=ink.Tool==InkTool.Text?Cursors.IBeam:ink.Tool==InkTool.Pointer?Cursors.Default:Cursors.Cross;
        }
        protected bool EditExistingText(Point point)
        {
            int index,size;
            Point at;
            string value;
            Color color;
            if(ink==null || input!=null || stroking ||
                !ink.TryGetText(point,out index,out at,out value,out size,out color))return false;
            if(ink.Tool!=InkTool.Text)ChangeTool(InkTool.Text);
            ShowText(at,point,index,value,size,color);
            return true;
        }
        void ShowText(Point p,Point click,int index,string value,int size,Color color)
        {
            anchor=p;
            textIndex=index;
            previousSize=ink.FontSize;
            previousColor=ink.Color;
            ink.FontSize=size;
            ink.Color=color;
            wheelRemainder=0;
            input=new InkTextInput(PointToScreen(p),PointToScreen(click),size,scale,color,value,EndText,Roll);
            if(live)SetWindowDisplayAffinity(input.Handle,0x11);
            input.Show(this);
            input.FocusEditor();
            if(palette!=null)palette.RefreshState();
        }
        protected void BeginMark(Point p)
        {
            if(input!=null){EndText(true);return;}
            if(!Canvas.Contains(p) || ink==null)return;
            stateAtPress=ink.StateToken;
            movingText=ink.BeginTextMove(p);
            if(ink.Tool==InkTool.Text && !movingText)
            {
                stateAtPress=null;
                ShowText(p,p,-1,String.Empty,ink.FontSize,ink.Color);
                return;
            }
            pressPoint=p;
            dragged=false;
            recentMark=null;
            vertexClock.Reset();
            stroking=true;
            Capture=true;
            if(movingText)Cursor=Cursors.SizeAll;
            else ink.Begin(p);
            DisplayInk();
        }
        protected void EndText(bool commit)
        {
            if(input==null)return;
            var editor=input;input=null;
            string value=editor.Value;
            editor.Dispose();
            if(commit && !String.IsNullOrWhiteSpace(value))
            {
                if(textIndex>=0)ink.ReplaceText(textIndex,value);
                else ink.TextAt(anchor,value);
            }
            else
            {
                ink.FontSize=previousSize;
                ink.Color=previousColor;
            }
            textIndex=-1;
            wheelRemainder=0;
            if(Visible)Activate();
            Updated();
        }
        Point Within(Point p)
        {
            var r=Canvas;
            return new Point(Math.Max(r.Left,Math.Min(r.Right-1,p.X)),Math.Max(r.Top,Math.Min(r.Bottom-1,p.Y)));
        }
        bool LeftStart(Point p)
        {
            var size=SystemInformation.DragSize;
            return Math.Abs(p.X-pressPoint.X)*2>=size.Width || Math.Abs(p.Y-pressPoint.Y)*2>=size.Height;
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if(Polyline){ink.HidePreview();DisplayInk();}
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(Polyline)
            {
                if(Canvas.Contains(e.Location))ink.Move(e.Location,(ModifierKeys&Keys.Shift)!=0);
                else ink.HidePreview();
                DisplayInk();
                return;
            }
            if(!stroking)
            {
                if(live && ink!=null && ink.Tool==InkTool.Text)MarkCursor(e.Location);
                return;
            }
            if((ink.Tool==InkTool.Line || movingText) && LeftStart(e.Location))dragged=true;
            if(movingText && !dragged)return;
            ink.Move(Within(e.Location),(ModifierKeys&Keys.Shift)!=0);
            DisplayInk();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(!stroking || e.Button!=MouseButtons.Left)return;
            stroking=false;
            bool clickText=movingText && !dragged && !LeftStart(e.Location);
            movingText=false;
            if(clickText)ink.Cancel();
            else if(ink.Tool==InkTool.Line && !dragged && !LeftStart(e.Location))
            {
                ink.StartPolyline();
                lastVertexClick=pressPoint;
                vertexClock.Restart();
            }
            else
            {
                ink.End(Within(e.Location),(ModifierKeys&Keys.Shift)!=0);
                if(!Object.ReferenceEquals(stateAtPress,ink.StateToken))recentMark=ink.StateToken;
            }
            stateAtPress=null;
            Capture=false;
            if(clickText)EditExistingText(pressPoint);
            Updated();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture && stroking)CancelStroke();
        }
        // Non-activating toolbars may receive wheel messages at the focused
        // editor or its text box. Route only events over our own visible controls.
        bool IMessageFilter.PreFilterMessage(ref Message m)
        {
            if(m.Msg!=0x020A || palette==null || !palette.Visible || palette.IsDisposed)return false;
            long xy=m.LParam.ToInt64();
            var point=new Point(unchecked((short)xy),unchecked((short)(xy>>16)));
            var target=palette.WheelTarget(point);
            if(target==null || (m.HWnd!=palette.Handle && WindowFromPoint(point)!=palette.Handle))return false;
            Roll(unchecked((short)(m.WParam.ToInt64()>>16)),target);
            return true;
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(ink==null)return;
            var point=PointToScreen(e.Location);
            var target=palette!=null && palette.Visible?palette.WheelTarget(point):null;
            if(target!=null && WindowFromPoint(point)!=palette.Handle)target=null;
            if(target==null && ink.Tool==InkTool.Pointer)return;
            var handled=e as HandledMouseEventArgs;
            if(handled!=null)handled.Handled=true;
            Roll(e.Delta,target);
        }
        void Roll(int delta){Roll(delta,null);}
        void Roll(int delta,string target)
        {
            bool font=target!=null?target=="font":input!=null || ink.Tool==InkTool.Text;
            string setting=font?"font":"width";
            if(wheelTarget!=setting){wheelTarget=setting;wheelRemainder=0;}
            // High-resolution mice may send several partial ticks or a batch of notches.
            wheelRemainder+=delta;
            int steps=wheelRemainder/120;
            wheelRemainder%=120;
            if(steps==0)return;
            if(font)
            {
                ink.FontSize+=steps*2;
                if(input!=null)input.ApplyStyle(ink.FontSize,ink.Color);
            }
            else if((ink.Tool==InkTool.Rect || ink.Tool==InkTool.Ellipse) && ink.Fill)
            {
                if(target==null)return;
                ink.Width+=steps;
            }
            else if(!stroking && !Polyline && Object.ReferenceEquals(recentMark,ink.StateToken) && ink.ResizeLast(steps))
            {
                recentMark=ink.StateToken;
                DisplayInk();
            }
            else ink.Width+=steps;
            if(palette!=null)palette.RefreshState();
            if(stroking || Polyline)DisplayInk();
        }

        protected override bool ProcessCmdKey(ref Message message,Keys key)
        {
            if(key==Keys.Escape)
            {
                if(input!=null)EndText(false);
                else if(stroking)CancelStroke();
                else if(Polyline){vertexClock.Reset();ink.Cancel();Updated();}
                else Finish("close");
                return true;
            }
            if(ink==null || input!=null || stroking)return base.ProcessCmdKey(ref message,key);
            if(Polyline && key==Keys.Enter){CompletePath();return true;}
            if(Polyline && key==Keys.Back){BackOnePoint();return true;}
            switch(key)
            {
                case Keys.Control|Keys.Z:Command("undo");break;
                case Keys.Control|Keys.Y:
                case Keys.Control|Keys.Shift|Keys.Z:Command("redo");break;
                case Keys.Control|Keys.Delete:Command("clear");break;
                case Keys.R:ChangeTool(InkTool.Rect);break;
                case Keys.O:ChangeTool(InkTool.Ellipse);break;
                case Keys.L:ChangeTool(InkTool.Line);break;
                case Keys.A:ChangeTool(InkTool.Arrow);break;
                case Keys.P:ChangeTool(InkTool.Pen);break;
                case Keys.H:ChangeTool(InkTool.Highlight);break;
                case Keys.N:ChangeTool(InkTool.Number);break;
                case Keys.T:ChangeTool(InkTool.Text);break;
                case Keys.M:ChangeTool(InkTool.Mosaic);break;
                case Keys.E:ChangeTool(InkTool.Eraser);break;
                case Keys.V:ChangeTool(InkTool.Pointer);break;
                default:return base.ProcessCmdKey(ref message,key);
            }
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                if(filterInstalled){Application.RemoveMessageFilter(this);filterInstalled=false;}
                if(input!=null){input.Dispose();input=null;}
                if(palette!=null){palette.Dispose();palette=null;}
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class InkTextInput : Form
    {
        // The native multiline EDIT control scrolls before the parent sees
        // MouseWheel. Consume it here without recreating the edit handle or IME.
        sealed class SizeBox : TextBox
        {
            internal Action<int> Wheel;
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==0x020A && Wheel!=null)
                {
                    Wheel(unchecked((short)(m.WParam.ToInt64()>>16)));
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
        }
        readonly TextBox box;
        readonly Action<bool> finish;
        readonly Action<int> wheel;
        readonly Panel inside;
        readonly Label help;
        readonly Point at,click;
        readonly float scale;
        Font current;
        internal string Value {get{return box.Text;}}
        internal InkTextInput(Point at,Point click,int fontSize,float s,Color color,string value,Action<bool> finish,Action<int> wheel)
        {
            this.finish=finish;
            this.at=at;this.click=click;this.scale=s;this.wheel=wheel;
            AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=false;TopMost=true;
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            BackColor=Style.Blue;
            inside=new Panel{BackColor=Color.White};
            Controls.Add(inside);
            box=new SizeBox {Multiline=true,AcceptsReturn=true,BorderStyle=BorderStyle.None,
                Wheel=wheel,MaxLength=2048,ScrollBars=ScrollBars.Vertical,Text=value};
            inside.Controls.Add(box);
            help=Style.Label(inside,"",0,0,1,1,12*s,Style.Muted,false);
            ApplyStyle(fontSize,color);
            box.Select(box.TextLength,0);
        }
        internal void ApplyStyle(int size,Color color)
        {
            var area=Screen.FromPoint(at).WorkingArea;
            int padding=(int)Math.Round(9*scale);
            int footer=(int)Math.Round(31*scale);
            int width=Math.Min(area.Width,(int)(Math.Max(410,size*5+32)*scale));
            int height=Math.Min(area.Height,(int)((Math.Max(66,size*2.95)+43)*scale));
            var corner=new Point(
                Math.Max(area.Left,Math.Min(area.Right-width,at.X-padding-2)),
                Math.Max(area.Top,Math.Min(area.Bottom-height,at.Y-padding-2)));
            // Keep the second half of a double click on the canvas instead of
            // accidentally sending it to a newly opened text box.
            int gap=Math.Max(padding,SystemInformation.DoubleClickSize.Height);
            if(Rectangle.Inflate(new Rectangle(corner,new Size(width,height)),gap,gap).Contains(click))
            {
                if(click.Y+gap+height<=area.Bottom)corner.Y=click.Y+gap;
                else if(click.Y-gap-height>=area.Top)corner.Y=click.Y-gap-height;
                else if(click.X+gap+width<=area.Right)corner.X=click.X+gap;
                else if(click.X-gap-width>=area.Left)corner.X=click.X-gap-width;
            }
            int start=box.SelectionStart,length=box.SelectionLength;
            SuspendLayout();
            inside.SuspendLayout();
            Bounds=new Rectangle(corner,new Size(width,height));
            inside.Bounds=Rectangle.Inflate(ClientRectangle,-2,-2);
            box.Bounds=new Rectangle(padding,padding,inside.Width-padding*2,inside.Height-footer-padding);
            help.Bounds=new Rectangle(padding,box.Bottom,inside.Width-padding*2,footer);
            help.Text="字号 "+size+" · 滚轮调整     Enter 确定     Shift + Enter 换行     Esc 取消";
            if(current==null || Math.Abs(current.Size-size*scale)>.001)
            {
                Font old=current;
                current=Style.Face(size*scale,false);
                box.Font=current;
                if(old!=null)old.Dispose();
            }
            box.BackColor=color.R*2+color.G*5+color.B>1280?Style.Text:Color.White;
            box.ForeColor=color;
            inside.ResumeLayout(false);
            ResumeLayout(false);
            if(box.SelectionStart!=start || box.SelectionLength!=length)box.Select(start,length);
            if(box.IsHandleCreated)box.ScrollToCaret();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var handled=e as HandledMouseEventArgs;
            if(handled!=null)handled.Handled=true;
            wheel(e.Delta);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && current!=null){current.Dispose();current=null;}
        }
        internal void FocusEditor(){Activate();box.Focus();box.ScrollToCaret();}
        protected override bool ProcessCmdKey(ref Message m,Keys key)
        {
            if(key==Keys.Escape || key==Keys.Enter || key==(Keys.Control|Keys.Enter)){
                finish(key!=Keys.Escape);return true;
            }
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;finish(false);return;}
            base.OnFormClosing(e);
        }
    }
}
