using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace SnipasteRecorder
{
    // A nearly invisible input window lets Windows deliver ordinary pen/mouse events
    // over the live desktop. The separate alpha layer is what appears in the MP4.
    internal sealed class LiveEditor : InkSurface
    {
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        static extern int WindowStyle(IntPtr hwnd,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]
        static extern int SetStyleBits(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        readonly RecorderBar bar;
        readonly Rectangle area;
        readonly Timer redraw=new Timer{Interval=20};
        readonly Action<string> failed;
        LiveInkLayer layer;
        bool dirty,passThrough,ending;
        InkTool lastTool=InkTool.Pen;
        IntPtr previous;
        protected override Rectangle Canvas {get{return ClientRectangle;}}

        internal LiveEditor(Rectangle region,RecorderBar controlBar,Action<string> failed) : base(region,true)
        {
            area=region;bar=controlBar;this.failed=failed;
            Opacity=1.0/255;
            redraw.Tick+=delegate{
                if(!dirty || ending)return;
                dirty=false;
                try {layer.Render();}
                catch(Exception ex) {redraw.Stop();failed(ex.Message);}
            };
        }

        internal void Open()
        {
            previous=GetForegroundWindow();
            Show();Bounds=area;
            StartTools(area,InkTool.Pen);
            layer=new LiveInkLayer(area,ink);
            layer.Show(this);
            layer.Render();
            AddOwnedForm(bar);
            bar.BringToFront();
            palette.BringToFront();
            AvoidBar();
            bar.InkOpen(true);
            redraw.Start();
        }
        void AvoidBar()
        {
            if(!palette.Bounds.IntersectsWith(bar.Bounds))return;
            var work=Screen.FromRectangle(area).WorkingArea;
            int gap=(int)Math.Ceiling(9*scale);
            int left=Math.Max(work.Left,Math.Min(work.Right-palette.Width,palette.Left));
            int[] rows={area.Top-gap-palette.Height,bar.Bottom+gap,bar.Top-gap-palette.Height,work.Bottom-palette.Height-gap,work.Top+gap};
            foreach(int y in rows)
            {
                Rectangle r=new Rectangle(left,y,palette.Width,palette.Height);
                if(work.Contains(r) && !r.IntersectsWith(bar.Bounds)){palette.Location=r.Location;return;}
            }
        }
        protected override void SetTool()
        {
            base.SetTool();
            if(ink.Tool!=InkTool.Pointer)lastTool=ink.Tool;
            SetPassThrough(ink.Tool==InkTool.Pointer);
        }
        void SetPassThrough(bool pass)
        {
            if(passThrough==pass)return;
            passThrough=pass;
            const int flags=0x08000020; // WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
            int old=WindowStyle(Handle,-20);
            SetStyleBits(Handle,-20,pass?old|flags:old&~flags);
            if(pass)
            {
                if(GetForegroundWindow()==Handle && previous!=IntPtr.Zero)SetForegroundWindow(previous);
            }
            else
            {
                previous=GetForegroundWindow();
                Activate();
            }
        }
        internal void ToggleTools()
        {
            if(ending)return;
            if(palette.Visible)Finish("close");
            else
            {
                ChangeTool(lastTool);
                palette.Show(this);
                palette.BringToFront();
                AvoidBar();
                bar.InkOpen(true);
            }
        }
        protected override void Finish(string cmd)
        {
            if(ending)return;
            if(Typing)EndText(true);
            CompletePath();
            CancelStroke();
            palette.Hide();
            bar.InkOpen(false);
            SetPassThrough(true);
        }
        protected override void DisplayInk(){dirty=true;}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(ending || passThrough)return;
            if(ContinuePath(e))return;
            if(e.Button==MouseButtons.Right){Command("undo");return;}
            if(e.Button==MouseButtons.Left)
            {
                if(e.Clicks>1 && ink.Tool!=InkTool.Number && EditExistingText(e.Location))return;
                BeginMark(e.Location);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(!ending && e.CloseReason==CloseReason.UserClosing)
            { e.Cancel=true;Finish("close");return; }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !ending)
            {
                ending=true; redraw.Dispose();
                if(bar!=null && !bar.IsDisposed)
                {
                    if(bar.Owner==this)RemoveOwnedForm(bar);
                    bar.InkOpen(false);
                }
                if(layer!=null)layer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
