using System;
using System.Windows.Forms;
using System.Drawing;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;

namespace SnipasteRecorder
{
    internal sealed class ControlsTest
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        const BindingFlags Private = BindingFlags.Instance|BindingFlags.NonPublic;
        static object Call(object obj,string name,params object[] args)
        { return obj.GetType().GetMethod(name,Private).Invoke(obj,args); }
        static void Key(RegionPicker picker,Keys key)
        {
            Call(picker,"ProcessCmdKey",new Message(),key);
        }
        static void Check(bool ok,string reason)
        { if(!ok) throw new Exception(reason); }
        [STAThread]
        static int Main(string[] args)
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Console.WriteLine("Screen: "+SystemInformation.VirtualScreen);
            using(var hub=new Hub(null,true))
            {
                Check(!hub.Busy && !hub.Recording,"Not idle");
                Console.WriteLine("UI: "+hub.Size);
                if(args.Length>0)
                {
                    hub.ShowInTaskbar=false;
                    hub.StartPosition=FormStartPosition.Manual;
                    hub.Location=new Point(SystemInformation.VirtualScreen.Left-3000,20);
                    hub.Show();
                    hub.Refresh();
                    var desktop=(CheckBox)typeof(Hub).GetField("desktopBox",Private).GetValue(hub);
                    var mic=(CheckBox)typeof(Hub).GetField("micBox",Private).GetValue(hub);
                    Check(!desktop.Checked && !mic.Checked,"Audio should default off");
                    desktop.Checked=true;
                    mic.Checked=true;
                    hub.Refresh();
                    using(var image=new Bitmap(hub.Width,hub.Height))
                    {
                        hub.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                        image.Save(args[0]);
                    }
                    hub.Hide();
                }
            }
            var preset=new Rectangle(Screen.PrimaryScreen.Bounds.X+90,Screen.PrimaryScreen.Bounds.Y+125,420,246);
            using(var picker=new RegionPicker{InitialArea=preset,DesktopSound=true,Microphone=false})
            {
                picker.Shown+=delegate{picker.BeginInvoke((Action)delegate
                {
                    if(picker.DialogResult!=DialogResult.None){picker.DialogResult=DialogResult.Cancel;return;}
                    Key(picker,Keys.D2);
                    Key(picker,Keys.Enter);
                    if(picker.DialogResult==DialogResult.None)picker.DialogResult=DialogResult.Cancel;
                });};
                Check(picker.ShowDialog()==DialogResult.OK && picker.Selection==preset && !picker.UseScreenshot &&
                    picker.DesktopSound && picker.Microphone,"Picker lost F1 preset or audio choice");
                Console.WriteLine("PASS F1 selection reached audio confirmation. No recording.");
            }
            foreach(Keys action in new[]{Keys.S,Keys.Enter,Keys.Escape})
            {
                using(var picker=new RegionPicker())
                {
                    Exception fail=null;
                    picker.Shown+=delegate
                    {
                        picker.BeginInvoke((Action)delegate
                        {
                            try
                            {
                                Key(picker,Keys.F);
                                Check(picker.Bounds==SystemInformation.VirtualScreen,"Wrong overlay size");
                                Key(picker,Keys.R);
                                Call(picker,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,505,317,0));
                                Call(picker,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,1,122,102,0));
                                Call(picker,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,122,102,0));
                                Check(!picker.DesktopSound && !picker.Microphone,"new selection not silent");
                                Key(picker,Keys.D1);
                                Check(picker.DesktopSound && !picker.Microphone,"desktop-only");
                                Key(picker,Keys.D2);
                                Check(picker.DesktopSound && picker.Microphone,"mixed");
                                Key(picker,Keys.NumPad1);
                                Check(!picker.DesktopSound && picker.Microphone,"mic-only");
                                Key(picker,Keys.NumPad2);
                                Check(!picker.DesktopSound && !picker.Microphone,"muted");
                                Rectangle[] buttons=(Rectangle[])typeof(RegionPicker).GetField("buttons",Private).GetValue(picker);
                                for(int i=5;i<=6;i++)
                                {
                                    Rectangle b=buttons[i];
                                    var hit=new MouseEventArgs(MouseButtons.Left,1,b.Left+b.Width/2,b.Top+b.Height/2,0);
                                    Call(picker,"OnMouseDown",hit);
                                    Call(picker,"OnMouseUp",hit);
                                }
                                Check(picker.DesktopSound && picker.Microphone,"audio buttons");
                                Key(picker,action);
                                Check(picker.DialogResult!=DialogResult.None,"No picker result");
                            }
                            catch(Exception ex){fail=ex;picker.DialogResult=DialogResult.Cancel;}
                        });
                    };
                    var result=picker.ShowDialog();
                    if(fail!=null)throw fail;
                    Check(result==(action==Keys.Escape?DialogResult.Cancel:DialogResult.OK),"Dialog action mismatch");
                    if(action!=Keys.Escape)
                    {
                        var bounds=SystemInformation.VirtualScreen;
                        Check(picker.Selection==new Rectangle(bounds.X+122,bounds.Y+102,384,216),"Bad selection "+picker.Selection);
                        Check(picker.UseScreenshot==(action==Keys.S),"Incorrect screenshot dispatch");
                    }
                    Console.WriteLine("PASS "+action+" "+result+" "+picker.Selection);
                }
            }
            using(var hub=new Hub(null,false))
            {
                var box=(CheckBox)typeof(Hub).GetField("countBox",Private).GetValue(hub);
                if(box.Checked)
                {
                    var screen=Screen.PrimaryScreen.Bounds;
                    hub.StartRegion(new Rectangle(screen.Left+10,screen.Top+10,64,64));
                    // Synchronous cancel, with no event loop or recording between calls.
                    hub.StopRecording();
                    Check(hub.LastFile==null && !hub.Busy && !hub.Recording, "Countdown cancellation");
                    Console.WriteLine("PASS cancel timer; no recording. Hotkey status = "+hub.CanHotkey);
                }
            }
            return 0;
        }
    }
}
