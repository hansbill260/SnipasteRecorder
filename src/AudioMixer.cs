using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace SnipasteRecorder
{
    // FFmpeg receives a constant-rate stereo stream. The audio devices may deliver
    // variable-size packets or, for a silent loopback endpoint, no packets at all.
    internal sealed class AudioMixer : IDisposable
    {
        const int Rate = 48000;
        const int Frames = Rate / 50;
        const int BlockMs = 20;
        readonly bool desktop, microphone;
        readonly string pipeName = "RecorderAudio-" + Guid.NewGuid().ToString("N");
        readonly ManualResetEvent halt = new ManualResetEvent(false);
        readonly NamedPipeServerStream pipe;
        Thread worker;
        int processId;
        bool disposed;
        volatile string error;
        volatile float desktopLevel, microphoneLevel;

        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint id);
        internal string PathName { get { return @"\\.\pipe\" + pipeName; } }
        internal string LastError { get { return error; } }
        internal float DesktopLevel { get { return desktopLevel; } }
        internal float MicrophoneLevel { get { return microphoneLevel; } }

        internal AudioMixer(bool desktop, bool microphone)
        {
            this.desktop=desktop;
            this.microphone=microphone;
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            using(var identity=WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            pipe=new NamedPipeServerStream(pipeName,PipeDirection.Out,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,0,Rate*4,acl);
        }
        internal void Start(int pid)
        {
            processId=pid;
            worker=new Thread(Pump) { IsBackground=true,Name="WASAPI stereo" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }
        void Pump()
        {
            try
            {
                var request=pipe.BeginWaitForConnection(null,null);
                using (WaitHandle ready=request.AsyncWaitHandle)
                {
                    int index=WaitHandle.WaitAny(new WaitHandle[]{halt,ready},11000);
                    if(index==0) return;
                    if(index==WaitHandle.WaitTimeout) throw new TimeoutException("FFmpeg 未连接到录音通道。");
                    pipe.EndWaitForConnection(request);
                }
                uint clientId;
                if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out clientId) || clientId!=processId)
                    throw new IOException("录音通道连接异常。");
                Stopwatch clock=Stopwatch.StartNew();
                using(AudioInput pc=desktop?new AudioInput(false):null)
                using(AudioInput mic=microphone?new AudioInput(true):null)
                {
                    if (halt.WaitOne(0)) return;
                    if(pc!=null) pc.Start();
                    if(mic!=null) mic.Start();
                    float[] a=new float[Frames*2], b=new float[Frames*2];
                    byte[] bytes=new byte[Frames*4];
                    bool mix=pc!=null && mic!=null;
                    long t=0;
                    // Device setup occurs after the first video frame. Pad startup
                    // with silence rather than moving speech ahead of the picture.
                    long warmup=clock.ElapsedMilliseconds;
                    while(t+BlockMs<=warmup && !halt.WaitOne(0))
                    {
                        pipe.Write(bytes,0,bytes.Length);
                        t+=BlockMs;
                    }
                    while(!halt.WaitOne(0))
                    {
                        t+=BlockMs;
                        int until=(int)(t-clock.ElapsedMilliseconds);
                        if(until>0 && halt.WaitOne(until)) break;
                        if(pc!=null) pc.Read(a,Frames);
                        if(mic!=null) mic.Read(b,Frames);
                        float p=0, m=0;
                        for(int i=0;i<a.Length;++i)
                        {
                            float av=a[i], bv=b[i];
                            p=Math.Max(p,Math.Abs(av));
                            m=Math.Max(m,Math.Abs(bv));
                            float v=mix?(av+bv)*0.5f:av+bv;
                            int s=(int)(Math.Max(-1f,Math.Min(1f,v))*32767f);
                            bytes[i*2]=unchecked((byte)s);
                            bytes[i*2+1]=unchecked((byte)(s>>8));
                        }
                        desktopLevel=Math.Max(p,desktopLevel*.91f);
                        microphoneLevel=Math.Max(m,microphoneLevel*.91f);
                        pipe.Write(bytes,0,bytes.Length);
                    }
                }
            }
            catch(Exception e)
            {
                if(!halt.WaitOne(0)) error="录音中断。"+e.Message;
            }
            finally { pipe.Dispose(); }
        }
        internal void RequestStop() { if(!disposed)halt.Set(); }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            halt.Set();
            if(worker!=null && worker.IsAlive && !worker.Join(700))
            {
                pipe.Dispose();
                if(!worker.Join(1500)) return;
            }
            pipe.Dispose();
            halt.Dispose();
        }
    }
}
