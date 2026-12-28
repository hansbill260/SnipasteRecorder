using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    internal enum Mark { Screen, Area, Camera, Pin, Settings, Speaker, Mic, Mouse, Timer, Speed, Output, Folder, Video, Play, None, Startup }

    internal static class PanelInk
    {
        internal static void Round(Graphics g, RectangleF r, float corner, Color fill, Color edge)
        {
            float d=Math.Min(Math.Min(r.Width,r.Height),corner*2);
            if(d<=0)return;
            using(var path=new GraphicsPath())
            {
                path.AddArc(r.X,r.Y,d,d,180,90);
                path.AddArc(r.Right-d,r.Y,d,d,270,90);
                path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
                path.AddArc(r.X,r.Bottom-d,d,d,90,90);
                path.CloseFigure();
                if(!fill.IsEmpty)using(var b=new SolidBrush(fill))g.FillPath(b,path);
                if(!edge.IsEmpty)using(var p=new Pen(edge))g.DrawPath(p,path);
            }
        }

        internal static void Caption(Graphics g,Font font,string label,Rectangle r,Color color,bool center)
        {
            TextRenderer.DrawText(g,label,font,r,color,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
                (center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }

        // Stroke coordinates share a 24-pixel grid so icons stay sharp at each display DPI.
        internal static void Icon(Graphics g,Mark mark,Color color,float x,float y,float size)
        {
            if(mark==Mark.None)return;
            var state=g.Save();
            g.TranslateTransform(x,y); g.ScaleTransform(size/24,size/24);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=new Pen(color,1.85f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            using(var b=new SolidBrush(color))
            {
                switch(mark)
                {
                    case Mark.Screen:
                        Box(g,p,2,3.5f,20,14,2.6f);
                        g.DrawLine(p,12,18,12,21); g.DrawLine(p,8,21,16,21);
                        g.FillEllipse(b,9,7.5f,6,6); break;
                    case Mark.Area:
                        for(int i=0;i<4;++i)
                        {
                            g.DrawLines(p,new[]{new Point(3,8),new Point(3,3),new Point(8,3)});
                            g.TranslateTransform(24,0);g.RotateTransform(90);
                        }
                        g.FillEllipse(b,7.5f,7.5f,9,9);break;
                    case Mark.Camera:
                        g.DrawPolygon(p,new[]{new Point(2,8),new Point(2,19),new Point(22,19),new Point(22,7),
                            new Point(16,7),new Point(14,4),new Point(10,4),new Point(8,7),new Point(2,7)});
                        g.DrawEllipse(p,8,9,8,8);break;
                    case Mark.Pin:
                        g.DrawPolygon(p,new[]{new Point(15,2),new Point(22,9),new Point(19,9),new Point(15,14),
                            new Point(15,18),new Point(6,9),new Point(10,9),new Point(15,5)});
                        g.DrawLine(p,10,14,3,21);break;
                    case Mark.Settings:
                        g.DrawLine(p,3,7,6,7);g.DrawEllipse(p,6,4,6,6);g.DrawLine(p,12,7,21,7);
                        g.DrawLine(p,3,17,12,17);g.DrawEllipse(p,12,14,6,6);g.DrawLine(p,18,17,21,17);break;
                    case Mark.Speaker:
                        g.DrawPolygon(p,new[]{new Point(3,9),new Point(7,9),new Point(12,5),new Point(12,19),new Point(7,15),new Point(3,15)});
                        g.DrawArc(p,10,7,8,10,-57,114);g.DrawArc(p,8,3,14,18,-54,108);break;
                    case Mark.Mic:
                        Box(g,p,8.5f,2,7,12,3.5f);
                        g.DrawArc(p,5,4,14,14,0,180);g.DrawLine(p,12,18,12,22);g.DrawLine(p,9,22,15,22);break;
                    case Mark.Mouse:
                        Box(g,p,5,2,14,20,7);g.DrawLine(p,12,6,12,10);break;
                    case Mark.Timer:
                        g.DrawEllipse(p,4,6,16,16);g.DrawLine(p,12,10,12,14);g.DrawLine(p,12,14,15,15);
                        g.DrawLine(p,10,2,14,2);g.DrawLine(p,12,2,12,5);g.DrawLine(p,18,7,20,5);break;
                    case Mark.Speed:
                        g.DrawArc(p,2,4,20,20,150,240);g.DrawLine(p,3.34f,19,20.66f,19);
                        g.DrawLine(p,12,14,16,9);g.FillEllipse(b,10,12,4,4);break;
                    case Mark.Startup:
                        g.DrawLine(p,12,2,12,12);g.DrawArc(p,3,3.5f,18,18,-52,284);break;
                    case Mark.Output:
                        g.DrawLine(p,12,3,12,14);
                        g.DrawLines(p,new[]{new Point(7,10),new Point(12,15),new Point(17,10)});
                        g.DrawLines(p,new[]{new Point(3,14),new Point(3,20),new Point(21,20),new Point(21,14)});break;
                    case Mark.Folder:
                        g.DrawPolygon(p,new[]{new Point(2,5),new Point(10,5),new Point(13,8),new Point(22,8),new Point(22,20),new Point(2,20)});
                        g.DrawLine(p,3,11,21,11);break;
                    case Mark.Video:
                        Box(g,p,2,4,20,16,3);
                        g.FillPolygon(b,new[]{new Point(10,8),new Point(16,12),new Point(10,16)});break;
                    case Mark.Play:
                        g.FillPolygon(b,new[]{new Point(6,3),new Point(21,12),new Point(6,21)});break;
                }
            }
            g.Restore(state);
        }

        private static void Box(Graphics g,Pen pen,float x,float y,float w,float h,float radius)
        {
            float d=radius*2;
            using(var path=new GraphicsPath())
            {
                path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
                path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90);
                path.CloseFigure();g.DrawPath(pen,path);
            }
        }
    }

    internal sealed class PathLine : Label
    {
        internal PathLine()
        {
            BackColor=Color.White;ForeColor=Style.Text;
            UseMnemonic=false;DoubleBuffered=true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.NoPrefix|
                TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.PathEllipsis|
                TextFormatFlags.EndEllipsis);
        }
    }

    internal enum ActionLook { Main, Tool, Link, Tinted, Stop }
    internal sealed class PanelAction : Button
    {
        readonly Mark mark;
        readonly ActionLook look;
        bool hover,down;
        internal string Shortcut
        {
            get { return AccessibleDescription; }
            set { AccessibleDescription=value; Invalidate(); }
        }
        internal PanelAction(string text,Mark mark,ActionLook look,EventHandler handler)
        {
            this.mark=mark;this.look=look;
            Text=AccessibleName=text;
            FlatStyle=FlatStyle.Flat;
            BackColor=Color.White;
            UseVisualStyleBackColor=false; UseMnemonic=false;
            Cursor=Cursors.Hand;
            DoubleBuffered=true;
            Click+=handler;
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=e.Button==MouseButtons.Left;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            bool primary=look==ActionLook.Main;
            bool link=look==ActionLook.Link;
            float s=Font.Size/(primary?17:look==ActionLook.Tool?15:14);
            Color fg=primary?Color.White:look==ActionLook.Tool?Style.Text:Style.Blue;
            Color bg=primary?(down?Color.FromArgb(26,69,174):hover?Color.FromArgb(28,82,211):Style.Blue):
                down?Color.FromArgb(208,225,255):hover?Color.FromArgb(219,232,255):link?Color.White:
                look==ActionLook.Tinted?Style.BlueLight:Style.Surface;
            if(look==ActionLook.Stop)
            {
                s=Font.Size/15;
                fg=Color.White;
                bg=hover?Color.FromArgb(180,35,59):Style.Pink;
            }
            if(!Enabled){fg=Style.Muted;bg=Style.Surface;}
            g.Clear(Color.White);
            PanelInk.Round(g,new RectangleF(0.5f,0.5f,Width-1,Height-1),s*(link?7:10),bg,Color.Empty);
            int symbol=(int)Math.Round(s*(primary?24:look==ActionLook.Tool?20:17));
            int gap=mark==Mark.None?0:(int)Math.Round(s*(primary?10:6))+symbol;
            int tw=TextRenderer.MeasureText(g,Text,Font,new Size(Width,Height),TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
            bool withKey=!String.IsNullOrEmpty(Shortcut);
            int keyWidth=(int)Math.Round(s*24);
            int x=Math.Max(1,(Width-gap-tw-(withKey?keyWidth+(int)Math.Round(s*6):0))/2);
            PanelInk.Icon(g,mark,fg,x,(Height-symbol)/2f,symbol);
            PanelInk.Caption(g,Font,Text,new Rectangle(x+gap,0,Width-x-gap,Height),fg,false);
            if(withKey)
            {
                int keyHeight=(int)Math.Round(21*s);
                var r=new Rectangle(Width-x-keyWidth,(Height-keyHeight)/2,keyWidth,keyHeight);
                PanelInk.Round(g,r,4*s,Color.White,Style.Border);
                using(var small=Style.Face(s*12,false))
                    PanelInk.Caption(g,small,Shortcut,r,Style.Muted,true);
            }
            if(Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),fg,bg);
        }
    }

    internal sealed class PanelSwitch : CheckBox
    {
        readonly Mark mark;
        bool hover;
        internal PanelSwitch(string label,Mark mark)
        {
            this.mark=mark;
            Text=AccessibleName=label;
            DoubleBuffered=true;
            BackColor=Color.White;Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.Clear(Color.White);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float s=Font.Size/15f;
            float x=Width-42*s,y=(Height-22*s)/2;
            Color c=Checked?(hover?Color.FromArgb(29,80,202):Style.Blue):
                hover?Color.FromArgb(142,159,184):Color.FromArgb(181,194,212);
            PanelInk.Icon(g,mark,hover?Style.Blue:Style.Muted,1,(Height-20*s)/2,20*s);
            int start=(int)Math.Round(30*s);
            PanelInk.Caption(g,Font,Text,new Rectangle(start,0,(int)x-start,Height),Style.Text,false);
            PanelInk.Round(g,new RectangleF(x,y,40*s,22*s),11*s,c,Color.Empty);
            g.FillEllipse(Brushes.White,x+(Checked?21:3)*s,y+3*s,16*s,16*s);
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1));
        }
    }

    internal sealed class FrameChoice : Control
    {
        internal static readonly int[] Rates={15,25,30};
        int selected=2, hover=-1;
        internal event EventHandler SelectedIndexChanged;
        internal int SelectedIndex
        {
            get{return selected;}
            set
            {
                if(value<0 || value>=Rates.Length || selected==value)return;
                selected=value;
                AccessibleName="录制帧率，"+Rates[selected]+" 帧每秒";
                Invalidate();
                if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);
            }
        }
        internal FrameChoice()
        {
            BackColor=Color.White;Cursor=Cursors.Hand;
            AccessibleName="录制帧率，30 帧每秒";AccessibleRole=AccessibleRole.Slider;
            DoubleBuffered=true;TabStop=true;
        }
        int Hit(int x){return Math.Max(0,Math.Min(Rates.Length-1,x*Rates.Length/Width));}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left){Focus();SelectedIndex=Hit(e.X);}
        }
        protected override void OnMouseMove(MouseEventArgs e)
        { base.OnMouseMove(e);int i=Hit(e.X);if(i!=hover){hover=i;Invalidate();} }
        protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();base.OnMouseLeave(e);}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override bool IsInputKey(Keys key)
        {
            return key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Down)SelectedIndex--;
            else if(e.KeyCode==Keys.Right || e.KeyCode==Keys.Up)SelectedIndex++;
            else if(e.KeyCode==Keys.Space)SelectedIndex=(selected+1)%Rates.Length;
            else {base.OnKeyDown(e);return;}
            e.Handled=true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            float s=Font.Size/14;
            g.Clear(Color.White);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            PanelInk.Round(g,new RectangleF(0,0,Width-1,Height-1),9*s,Style.Surface,Color.Empty);
            for(int i=0;i<Rates.Length;i++)
            {
                Rectangle r=Rectangle.FromLTRB(i*Width/3,0,(i+1)*Width/3,Height);
                int pad=(int)Math.Round(3*s);
                Rectangle box=Rectangle.Inflate(r,-pad,-pad);
                if(i==selected || i==hover)PanelInk.Round(g,box,7*s,i==selected?Color.White:Style.BlueLight,
                    i==selected?Color.FromArgb(195,213,244):Color.Empty);
                PanelInk.Caption(g,Font,Rates[i]+(Width<210*s?" 帧":" 帧/秒"),r,i==selected?Style.Blue:Style.Muted,true);
                if(i==selected && Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,-2,-2));
            }
        }
    }
}
