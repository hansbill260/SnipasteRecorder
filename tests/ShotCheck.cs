using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnipasteRecorder
{
    // No screen capture, clipboard, foreground window or synthetic keyboard input.
    // Render the real editor and toolbar against a deterministic dummy chart.
    internal static class ShotCheck
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr handle,uint id,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr handle,uint id,IntPtr w,IntPtr l);
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        static void Require(bool ok, string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }
        static void Key(ShotEditor f, Keys keys)
        {
            var args = new object[] {new Message(),keys};
            Require((bool)typeof(ShotEditor).GetMethod("ProcessCmdKey", Hidden).Invoke(f,args),"Key "+keys);
        }
        static void Stroke(InkModel model, int x, int y, int x2, int y2)
        {
            model.Begin(new Point(x,y));
            model.Move(new Point(x2,y2),false);
            model.End(new Point(x2,y2),false);
        }
        static void Mouse(ShotEditor f,string eventName,int x,int y)
        {
            typeof(ShotEditor).GetMethod("OnMouse"+eventName,Hidden).Invoke(f,
                new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,0)});
        }
        static void Wheel(Control c,int delta)
        {
            SendMessageW(c.Handle,0x020A,new IntPtr(delta<<16),IntPtr.Zero);
        }
        static void HoverWheel(InkToolbar bar,string key,int delta,Control focus)
        {
            Point p=new Point(bar.Left,bar.Top+(int)(bar.Height*.74));
            while(p.X<bar.Right && bar.WheelTarget(p)!=key)++p.X;
            Require(p.X<bar.Right,"Wheel control missing");
            p.X+=8;
            IntPtr coords=new IntPtr((p.X&65535)|(p.Y<<16));
            if(focus==null)SendMessageW(bar.Handle,0x020A,new IntPtr(delta<<16),coords);
            else
            {
                Require(PostMessageW(focus.Handle,0x020A,new IntPtr(delta<<16),coords),"Queue wheel");
                Application.DoEvents();
            }
        }
        static TextBox Input(ShotEditor editor)
        {
            var input=(InkTextInput)typeof(InkSurface).GetField("input",Hidden).GetValue(editor);
            Require(input!=null && input.Visible && input.Enabled,"Missing text editor");
            return (TextBox)typeof(InkTextInput).GetField("box",Hidden).GetValue(input);
        }
        static void Confirm(TextBox box,bool save)
        {
            var msg=Message.Create(box.Handle,0x100,new IntPtr(save?13:27),IntPtr.Zero);
            Require(box.PreProcessMessage(ref msg) && box.IsDisposed,"Enter or Escape did not finish");
        }
        static void VerifyText(InkModel ink,string expected,int expectedSize)
        {
            int index,size; string value;Point where;Color color;
            bool hit=ink.TryGetText(new Point(122,110),out index,out where,out value,out size,out color);
            Require(hit && where==new Point(100,90) && value==expected && size==expectedSize,
                "Incorrect text after edit: "+value+" ("+size+")");
        }
        static int InkPixels(ShotEditor f)
        {
            int result=0;
            using(var b=f.Compose())
                for(int x=0;x<b.Width;x+=2)for(int y=0;y<b.Height;y+=2)
                    if(b.GetPixel(x,y).R>45)result++;
            return result;
        }
        static void ClickPoint(ShotEditor f,int x,int y,bool twice)
        {
            var location=new IntPtr(x|(y<<16));
            SendMessageW(f.Handle,twice?0x0203u:0x0201u,new IntPtr(1),location);
            SendMessageW(f.Handle,0x0202,IntPtr.Zero,location);
        }
        static void CheckPath(ShotEditor f,InkModel model)
        {
            Key(f,Keys.L);model.Width=3;
            ClickPoint(f,80,220,false);
            Require(model.IsPolyline && model.VertexCount==1 && !f.Capture,"Start after releasing mouse");
            SendMessageW(f.Handle,0x0200,IntPtr.Zero,new IntPtr(180|(90<<16)));
            int segment=InkPixels(f);
            Require(segment>50 && model.VertexCount==1,"Hover preview");
            ClickPoint(f,180,90,false);
            ClickPoint(f,300,200,false);
            Require(model.VertexCount==3,"Three vertices");
            Key(f,Keys.Control|Keys.Z);
            Require(model.VertexCount==2 && InkPixels(f)==segment,"Back up one node");
            ClickPoint(f,320,205,false);
            ClickPoint(f,460,95,false);
            ClickPoint(f,461,95,true);
            Require(!model.Drawing && model.HasInk && f.DialogResult==DialogResult.None,"Finish without copying");
            int total=InkPixels(f);
            SendMessageW(f.Handle,0x0200,IntPtr.Zero,new IntPtr(580|(170<<16)));
            Require(total>segment && InkPixels(f)==total,"No ghost line");
            Wheel(f,120);Wheel(f,360);
            Require(model.Width==7 && InkPixels(f)>total*1.6,"Thicken the entire finished polyline");
            Key(f,Keys.Control|Keys.Z);
            Require(InkPixels(f)==total,"Undo grouped wheel adjustments");
            Key(f,Keys.Control|Keys.Z);
            Require(!model.HasInk,"All segments share one history entry");
            ClickPoint(f,100,110,false);
            ClickPoint(f,270,240,false);
            Key(f,Keys.Escape);
            Require(!model.HasInk && !model.Drawing && f.DialogResult==DialogResult.None,"Esc cancelled screenshot");
            ClickPoint(f,100,110,false);
            ClickPoint(f,270,240,false);
            SendMessageW(f.Handle,0x0204,new IntPtr(2),new IntPtr(270|(240<<16)));
            SendMessageW(f.Handle,0x0205,IntPtr.Zero,new IntPtr(270|(240<<16)));
            Require(model.IsPolyline && model.VertexCount==1,"Right click did not remove one point");
            ClickPoint(f,320,100,false);
            SendMessageW(f.Handle,0x0200,IntPtr.Zero,new IntPtr(320|(240<<16)));
            Key(f,Keys.Enter);
            using(var b=f.Compose())Require(b.GetPixel(320-32,200-33).R==0,"Hover segment leaked");
            Require(!model.Drawing && model.HasInk && f.DialogResult==DialogResult.None,"Enter path");
            Key(f,Keys.Control|Keys.Z);
            Console.WriteLine("PASS | continuous path via native mouse messages, preview, vertices, finish, resize, undo, Enter and Esc");
        }
        static void DragMark(ShotEditor f,int x,int y,int dx,int dy)
        {
            IntPtr start=new IntPtr(x|(y<<16)),end=new IntPtr((x+dx)|((y+dy)<<16));
            SendMessageW(f.Handle,0x0201,new IntPtr(1),start);
            SendMessageW(f.Handle,0x0200,new IntPtr(1),end);
            SendMessageW(f.Handle,0x0202,IntPtr.Zero,end);
        }
        static void CheckMode(bool record)
        {
            var work=Screen.PrimaryScreen.WorkingArea;
            var bounds=new Rectangle(work.Left+36,work.Top+32,868,492);
            using(var source=new Bitmap(bounds.Width,bounds.Height))
            using(var f=new ShotEditor(source,bounds,Rectangle.Empty,delegate{throw new Exception("Unexpected copy");}))
            {
                using(var g=Graphics.FromImage(source))g.Clear(Color.SlateGray);
                Exception error=null;
                f.Shown+=delegate
                {
                    f.BeginInvoke((Action)delegate
                    {
                        try
                        {
                            var type=typeof(ShotEditor);
                            var bar=(Rectangle)type.GetField("modeBar",Hidden).GetValue(f);
                            var choice=type.GetField("recordingChoice",Hidden);
                            Require(!bar.IsEmpty && !(bool)choice.GetValue(f),"Expected screenshot by default");
                            int y=bar.Top+bar.Height/2;
                            int shot=bar.X+bar.Width*55/482,video=bar.X+bar.Width*146/482;
                            ClickPoint(f,video,y,false);
                            Require((bool)choice.GetValue(f) && f.DialogResult==DialogResult.None,"Recording choice");
                            DragMark(f,122,270,15,9);
                            Require(f.RecordingArea.IsEmpty && f.DialogResult==DialogResult.None,"Tiny recording");
                            ClickPoint(f,shot,y,false);
                            Require(!(bool)choice.GetValue(f),"Return to screenshot");
                            if(record)ClickPoint(f,video,y,false);
                            DragMark(f,695,451,-421,-247);
                            if(record)
                            {
                                Require(f.RecordingArea==new Rectangle(bounds.X+274,bounds.Y+204,420,246) &&
                                    f.DialogResult==DialogResult.OK,"Wrong recording area "+f.RecordingArea);
                                Require(typeof(InkSurface).GetField("palette",Hidden).GetValue(f)==null,"Screenshot tools in recording");
                            }
                            else
                            {
                                Require(f.RecordingArea.IsEmpty && f.DialogResult==DialogResult.None,"Default screenshot");
                                using(var picture=f.Compose())Require(picture.Size==new Size(421,247),"Odd screenshot size");
                            }
                        }
                        catch(Exception e){error=e;}
                        finally{if(f.DialogResult==DialogResult.None)f.DialogResult=DialogResult.Cancel;}
                    });
                };
                f.ShowDialog();
                if(error!=null)throw new Exception("Capture bar: "+error.Message);
            }
            Console.WriteLine("PASS | F1 header, toggle, tiny region, "+(record?"recording preset":"ordinary screenshot"));
        }
        // Optional live UI test, on a small artificial canvas. This exercises the
        // actual modal editor, ownership of tool windows, and a Chinese text entry.
        static void CheckDialog()
        {
            var work=Screen.PrimaryScreen.WorkingArea;
            var bounds=new Rectangle(work.Left+35,work.Top+35,682,310);
            using(var src=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb))
            using(var f=new ShotEditor(src,bounds,Rectangle.Empty,delegate{throw new Exception("Unexpected copy");}))
            {
                using(var g=Graphics.FromImage(src))g.Clear(Color.Navy);
                Exception failure=null;
                var parent=typeof(InkSurface);
                f.Shown+=delegate
                {
                    f.BeginInvoke((Action)delegate
                    {
                        try
                        {
                            Mouse(f,"Down",650,275);Mouse(f,"Move",32,33);Mouse(f,"Up",32,33);
                            var bar=(InkToolbar)parent.GetField("palette",Hidden).GetValue(f);
                            var model=(InkModel)parent.GetField("ink",Hidden).GetValue(f);
                            Require(bar!=null && bar.Visible && bar.Enabled,"Toolbar in modal editor");
                            Key(f,Keys.R);
                            HoverWheel(bar,"font",120,null);
                            Require(model.FontSize==22 && model.Width==3 && model.Tool==InkTool.Rect,"Direct font wheel");
                            HoverWheel(bar,"font",-120,f);
                            Require(model.FontSize==20 && model.Width==3,"Focused window hover routing");
                            CheckPath(f,model);
                            foreach(Keys tool in new[]{Keys.L,Keys.A,Keys.R,Keys.O,Keys.P,Keys.H})
                            {
                                Key(f,tool);
                                model.Width=2;
                                Mouse(f,"Down",100,90);Mouse(f,"Move",500,200);
                                int thin=InkPixels(f);
                                Wheel(f,60);Wheel(f,60);Wheel(f,600);
                                Require(model.Drawing && model.Width==8 && InkPixels(f)>thin,"Width during "+tool);
                                Wheel(f,-120);
                                Require(model.Width==7,"Negative scroll");
                                Mouse(f,"Up",500,200);
                                Require(!model.Drawing,"Drag did not end "+tool);
                                int completed=InkPixels(f);
                                Wheel(f,-120);Wheel(f,-240);
                                Require(model.Width==4 && InkPixels(f)<completed,"Width after "+tool);
                                Key(f,Keys.Control|Keys.Z);
                                Require(InkPixels(f)==completed,"Undo resize "+tool);
                                Key(f,Keys.Control|Keys.Z);
                                Require(!model.HasInk,"Undo after "+tool);
                            }
                            foreach(Keys tool in new[]{Keys.R,Keys.O})
                            {
                                Key(f,tool);model.Fill=true;
                                Mouse(f,"Down",100,90);Mouse(f,"Move",500,200);Mouse(f,"Up",500,200);
                                var solid=model.StateToken;
                                int width=model.Width;
                                Wheel(f,240);
                                Require(solid==model.StateToken && model.Width==width,"Solid changed width");
                                Key(f,Keys.Control|Keys.Z);model.Fill=false;
                            }
                            Key(f, Keys.A);
                            Mouse(f,"Down",440,180);Mouse(f,"Move",485,95);Mouse(f,"Up",485,95);
                            Key(f, Keys.T);
                            Mouse(f,"Down",100,90);Mouse(f,"Up",100,90);
                            var box=Input(f);
                            box.Text="测试中文";
                            box.Select(1,2);
                            float previous=box.Font.Size;
                            int initialWidth=model.Width;
                            HoverWheel(bar,"width",120,box);
                            Require(model.Width==initialWidth+1 && box.Font.Size==previous && model.Tool==InkTool.Text,"Width in text mode");
                            HoverWheel(bar,"font",120,box);
                            Require(model.FontSize==22 && box.Font.Size>previous,"Text hover resize");
                            HoverWheel(bar,"font",-120,null);
                            Wheel(box,240);
                            Require(box.Font.Size>previous && model.FontSize==24 && box.SelectionStart==1 &&
                                box.SelectionLength==2 && box.Text=="测试中文","Font/selection during input");
                            Confirm(box,true);
                            VerifyText(model,"测试中文",24);
                            DragMark(f,124,108,64,52);
                            int index,size;Point location;string value;Color color;
                            Require(model.Tool==InkTool.Text && !model.Drawing &&
                                model.TryGetText(new Point(185,156),out index,out location,out value,out size,out color) &&
                                location==new Point(164,142) && value=="测试中文","Drag text in T mode");
                            Require(parent.GetField("input",Hidden).GetValue(f)==null,"Moving reopened editor");
                            ClickPoint(f,185,156,false);
                            box=Input(f);
                            Require(box.Text=="测试中文","Reopen at moved location");
                            Confirm(box,false);
                            Key(f,Keys.Control|Keys.Z);
                            VerifyText(model,"测试中文",24);
                            Mouse(f,"Down",125,105);Mouse(f,"Up",125,105);
                            box=Input(f);
                            Require(box.Text=="测试中文" && model.FontSize==24,"Reopen previous annotation");
                            box.Text="重新修改";
                            Wheel(box,-120);
                            Confirm(box,true);
                            VerifyText(model,"重新修改",22);
                            Key(f,Keys.Control|Keys.Z);
                            VerifyText(model,"测试中文",24);
                            Key(f,Keys.Control|Keys.Y);
                            VerifyText(model,"重新修改",22);
                            Key(f,Keys.V);
                            Mouse(f,"Down",125,105);Mouse(f,"Up",125,105);
                            box=Input(f);
                            box.Text="取消修改";
                            Wheel(box,120);
                            Confirm(box,false);
                            VerifyText(model,"重新修改",22);
                            Key(f,Keys.Control|Keys.P);
                        }
                        catch(Exception e){failure=e;f.DialogResult=DialogResult.Cancel;}
                        finally{if(f.DialogResult==DialogResult.None)f.DialogResult=DialogResult.Cancel;}
                    });
                };
                var done=f.ShowDialog();
                if(failure!=null)
                {
                    Console.Error.WriteLine("ShotCheck failure: {0} {1}",failure.GetType().Name,failure.Message);
                    if(failure.InnerException!=null)Console.Error.WriteLine(failure.InnerException.Message);
                    Environment.ExitCode=1;
                    return;
                }
                Require(done==DialogResult.OK && f.PinImage!=null,"Pin output");
                using(var bmp=f.PinImage)
                {
                    Require(bmp.Size==new Size(618,242),"Selection from reverse drag");
                    int textPixels=0,arrowPixels=0;
                    for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++)
                    {
                        if(bmp.GetPixel(x,y).R<175)continue;
                        if(x<380)textPixels++;else arrowPixels++;
                    }
                    Require(textPixels>60 && arrowPixels>60,"Missing text or arrow");
                }
            }
            Console.WriteLine("PASS | live width x6, native textbox wheel, caret, Chinese edit + undo/redo/Esc, Ctrl+P");
        }
        static void CheckCopy(string directory,Keys active)
        {
            var work=Screen.PrimaryScreen.WorkingArea;
            var bounds=new Rectangle(work.Left+28,work.Top+28,754,226);
            var crop=Rectangle.Inflate(bounds,-12,-12);
            using(var src=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb))
            {
                using(var g=Graphics.FromImage(src))g.Clear(Color.FromArgb(24,24,24));
                Bitmap copy=null;
                int copies=0;
                Exception failure=null;
                using(var f=new ShotEditor(src,bounds,crop,delegate(Bitmap image){copies++;copy=new Bitmap(image);}))
                {
                    f.Shown+=delegate
                    {
                        f.BeginInvoke((Action)delegate
                        {
                            try
                            {
                                var model=(InkModel)typeof(InkSurface).GetField("ink",Hidden).GetValue(f);
                                Key(f,Keys.N);
                                for(int i=1;i<=16;i++)
                                {
                                    if(i==4)model.Color=Color.FromArgb(133,70,231);
                                    if(i==10)
                                    {
                                        Mouse(f,"Down",600,110);Mouse(f,"Up",600,110);
                                        typeof(ShotEditor).GetMethod("OnMouseDown",Hidden).Invoke(f,
                                            new object[]{new MouseEventArgs(MouseButtons.Right,1,600,110,0)});
                                        model.Color=Color.FromArgb(0,177,209);
                                        Require(model.NextNumber==10,"Right click undo and recolor");
                                    }
                                    int x=62+(i-1)%8*90,y=68+(i-1)/8*90;
                                    Mouse(f,"Down",x,y);Mouse(f,"Up",x,y);
                                    Require(model.NextNumber==i+1,"Number sequence "+i);
                                }
                                Key(f,active);
                                var original=model.StateToken;
                                // Only send events to the test editor's own handle.
                                IntPtr point=new IntPtr(390|(112<<16));
                                SendMessageW(f.Handle,0x0201,new IntPtr(1),point);
                                SendMessageW(f.Handle,0x0202,IntPtr.Zero,point);
                                if(active==Keys.N)Require(model.NextNumber==18,"Initial number click");
                                if(active==Keys.T)Require(Input(f).Text.Length==0,"Initial text click");
                                SendMessageW(f.Handle,active==Keys.P?0x0201u:0x0203u,new IntPtr(1),point);
                                SendMessageW(f.Handle,0x0202,IntPtr.Zero,point);
                                Require(copies==1 && copy!=null && copy.Size==crop.Size,"Double click did not copy "+active);
                                Require(model.StateToken==original && model.NextNumber==17,"First tap changed the export");
                                Require(copy.GetPixel(378,100).R==24,"Double click left a mark");
                                if(active==Keys.N)copy.Save(Path.Combine(directory,"numbering-1.7.0.png"),ImageFormat.Png);
                            }
                            catch(Exception e){failure=e;}
                            finally{if(f.DialogResult==DialogResult.None)f.DialogResult=DialogResult.Cancel;}
                        });
                    };
                    var done=f.ShowDialog();
                    if(copy!=null)copy.Dispose();
                    if(failure!=null)throw new Exception("Copy with "+active+": "+failure.Message);
                    Require(done==DialogResult.OK,"Did not finish screenshot");
                }
            }
            Console.WriteLine("PASS | right-click, recolor, sequence, double-click export without extra marks: "+active);
        }
        static void Pattern(Bitmap b)
        {
            using(Graphics g=Graphics.FromImage(b))
            using(var grid=new Pen(Color.FromArgb(34,46,64)))
            using(var up=new Pen(Color.FromArgb(255,92,93),1.5f))
            using(var down=new Pen(Color.FromArgb(41,209,187),1.5f))
            using(var title=Style.Face(19,true))
            using(var info=Style.Face(17,false))
            {
                g.Clear(Color.FromArgb(13,21,35));
                for(int i=159;i<b.Height;i+=70) g.DrawLine(grid,0,i,b.Width,i);
                for(int i=110;i<b.Width;i+=165) g.DrawLine(grid,i,140,i,b.Height);
                g.DrawString("示例走势",title,Brushes.White,98,93);
                g.DrawString("15 分钟    /    模拟数据",info,Brushes.LightSteelBlue,205,96);
                int[] knots = {430,390,420,354,322,313,259,282,334,347,300,316,255,221,198,230,262,244,212,177,156};
                var rnd=new Random(96);
                float last=knots[0];
                float[] ema={last,last,last,last,last};
                Color[] colors={Color.FromArgb(246,189,51),Color.FromArgb(206,124,238),Color.FromArgb(79,170,253),Color.FromArgb(67,135,220),Color.FromArgb(66,105,172)};
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int i=0;i<100;i++)
                {
                    int k=i/5;
                    float now=knots[k]+(knots[k+1]-knots[k])*(i%5)/5f+rnd.Next(-13,14);
                    float x=90+10*i;
                    Pen p=now<last ? up : down;
                    g.DrawLine(p,x,Math.Min(now,last)-rnd.Next(3,16),x,Math.Max(now,last)+rnd.Next(3,16));
                    using(var brush = new SolidBrush(p.Color)) g.FillRectangle(brush,x-3,Math.Min(now,last),6,Math.Max(2,Math.Abs(now-last)));
                    for(int j=0;j<ema.Length;j++)
                    {
                        float v=ema[j]+(now-ema[j])*2f/(7+7*j);
                        using(var pen = new Pen(colors[j],1.6f)) g.DrawLine(pen,x-10,ema[j],x,v);
                        ema[j]=v;
                    }
                    last=now;
                }
            }
        }

        [STAThread] static void Main(string[] args)
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Rectangle desktop=new Rectangle(-280,-40,1180,652);
            Rectangle region=new Rectangle(70,72,1040,422);
            Rectangle absolute=region;absolute.Offset(desktop.Location);
            using(var src=new Bitmap(desktop.Width,desktop.Height,PixelFormat.Format32bppRgb))
            using(var f=new ShotEditor(src,desktop,absolute))
            {
                Pattern(src);
                var model=new InkModel(1.5f);
                var surface=typeof(InkSurface);
                surface.GetField("ink",Hidden).SetValue(f,model);
                surface.GetField("scale",Hidden).SetValue(f,1.5f);
                IntPtr h=f.Handle;
                f.Bounds=desktop;
                using(var clean=f.Compose())
                {
                    Require(clean.Size==region.Size,"Size");
                    Require(clean.GetPixel(0,0)==src.GetPixel(region.Left,region.Top),"Corner");
                    Key(f,Keys.R);
                    Stroke(model,467,315,572,386);
                    using(var r=f.Compose())Require(r.GetPixel(397,277).R>205,"Red border and crop");
                    Key(f,Keys.Control|Keys.Z);
                    using(var r=f.Compose())Require(r.GetPixel(397,277)==clean.GetPixel(397,277),"Undo and source");
                    Key(f,Keys.Control|Keys.Y);
                    Require(model.HasInk&&!model.CanRedo,"Redo");
                }
                Key(f,Keys.N); Stroke(model,465,311,465,311);
                Key(f,Keys.T); model.TextAt(new Point(638,403),"回踩区域");
                Key(f,Keys.A); Stroke(model,623,420,568,379);
                model.Color=Color.FromArgb(255,206,23);
                Key(f,Keys.O); Stroke(model,855,226,939,301);
                Key(f,Keys.N); Stroke(model,851,230,851,230);
                Key(f,Keys.T); model.TextAt(new Point(923,363),"二次回踩");
                Key(f,Keys.A); Stroke(model,962,358,917,306);
                Key(f,Keys.Control|Keys.Delete);
                Require(!model.HasInk,"Clear");
                Key(f,Keys.Control|Keys.Z);
                Require(model.HasInk,"Restore");
                Key(f,Keys.L);
                model.Color=Color.FromArgb(36,160,255);
                model.Begin(new Point(101,363));model.StartPolyline();
                model.AddVertex(new Point(391,185),false);
                model.AddVertex(new Point(538,292),false);
                model.Move(new Point(770,135),false);
                using(var toolbar=new InkToolbar(model,false,region,1.5f,delegate{}))
                using(var screen=new Bitmap(desktop.Width,desktop.Height))
                {
                    IntPtr handle=toolbar.Handle;
                    f.DrawToBitmap(screen,new Rectangle(Point.Empty,screen.Size));
                    var target=new Rectangle(toolbar.Location,toolbar.Size);
                    Require(!target.IntersectsWith(region),"Toolbar should fit outside the crop.");
                    using(var image=new Bitmap(toolbar.Width,toolbar.Height))
                    {
                        toolbar.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                        using(var g=Graphics.FromImage(screen))
                        {
                            g.TranslateTransform(toolbar.Left,toolbar.Top);
                            g.SetClip(toolbar.Region,CombineMode.Replace);
                            g.DrawImageUnscaled(image,0,0);
                        }
                    }
                    screen.Save(Path.Combine(args[0],"preview-1.7.0.png"),ImageFormat.Png);
                }
                Key(f,Keys.Control|Keys.P);
                using(var result=f.PinImage)
                {
                    Require(f.DialogResult==DialogResult.OK && result.Size==region.Size,"Pin");
                    Require(f.PinAt==absolute.Location,"Desktop location "+f.PinAt);
                    Require(result.GetPixel(397,277).R>205,"Pin contains ink");
                    Require(result.GetPixel(0,0)==src.GetPixel(region.Left,region.Top),"No UI edges");
                    Require(result.GetPixel(397,277)!=src.GetPixel(467,349),"Original preserved");
                    using(var pinned=new PinnedShot(new Bitmap(result),f.PinAt))
                        Require(pinned.TopMost && !pinned.ShowInTaskbar,"Pinned window");
                }
            }
            Console.WriteLine("PASS | crop, negative origin, tool hotkeys, clear/undo/redo, pin, untouched source and UI preview");
            if(args.Length>1 && args[1]=="--dialog")
            {
                CheckMode(true);
                CheckMode(false);
                CheckDialog();
                foreach(var tool in new[]{Keys.N,Keys.P,Keys.R,Keys.T,Keys.L})CheckCopy(args[0],tool);
            }
        }
    }
}
