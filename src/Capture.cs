using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SnipasteRecorder
{
    internal sealed class Capture : IDisposable
    {
        private readonly object gate = new object();
        private readonly string executable, output, arguments;
        private readonly bool desktopAudio, micAudio;
        private AudioMixer mixer;
        private volatile Process child;
        private SafeFileHandle job;
        private volatile bool started;
        private volatile string error = "";
        private bool finished, success;

        internal static string LocateFFmpeg()
        {
            string name = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(name)) return name;

            foreach (string root in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (String.IsNullOrEmpty(root)) continue;
                name = Path.Combine(root, @"FFmpeg\bin\ffmpeg.exe");
                if (File.Exists(name)) return name;
                name = Path.Combine(root, @"FFmpeg\ffmpeg.exe");
                if (File.Exists(name)) return name;
            }

            string packages = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
            foreach (string package in Folders(packages, "Gyan.FFmpeg_*"))
            {
                foreach (string build in Folders(package, "ffmpeg-*"))
                {
                    name = Path.Combine(build, @"bin\ffmpeg.exe");
                    if (File.Exists(name)) return name;
                }
            }

            foreach (string item in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string dir = Environment.ExpandEnvironmentVariables(item.Trim().Trim('"'));
                    // Skip empty and relative entries so a working directory cannot shadow FFmpeg.
                    if (dir.Length < 3 || dir[1] != ':' || (dir[2] != '\\' && dir[2] != '/')) continue;
                    name = Path.GetFullPath(Path.Combine(dir, "ffmpeg.exe"));
                    if (File.Exists(name)) return name;
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (NotSupportedException) { }
            }
            return null;
        }

        private static string[] Folders(string path, string pattern)
        {
            try { return Directory.GetDirectories(path, pattern); }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        internal Capture(string ffmpeg, Rectangle region, string outputFile, int fps, bool cursor,
            bool systemSound = false, bool microphone = false)
        {
            if (region.Width <= 0 || region.Height <= 0) throw new ArgumentOutOfRangeException("region");
            if (fps < 1 || fps > 240) throw new ArgumentOutOfRangeException("fps");
            if (!File.Exists(ffmpeg)) throw new FileNotFoundException("未找到 FFmpeg。", ffmpeg);
            executable = Path.GetFullPath(ffmpeg);
            output = Path.GetFullPath(outputFile);
            if (output.Length < 4 || output[1] != ':' || output.IndexOf(':', 2) >= 0 ||
                !String.Equals(Path.GetExtension(output), ".mp4", StringComparison.OrdinalIgnoreCase) ||
                new DriveInfo(Path.GetPathRoot(output)).DriveType == DriveType.Network)
                throw new ArgumentException("请选择本机磁盘上的 MP4 文件。", "outputFile");

            // Offsets are signed physical desktop coordinates. Pad odd sizes after capture
            // so we never read a pixel outside the selection. Finalize to a regular MP4
            // on q, keeping one-second recoverable fragments while recording.
            desktopAudio=systemSound;
            micAudio=microphone;
            arguments = String.Format(CultureInfo.InvariantCulture,
                "-hide_banner -loglevel error -nostats -n -stdin -progress pipe:1 -stats_period 0.25 " +
                "-probesize 32 -f gdigrab -framerate {0} -draw_mouse {1} -offset_x {2} -offset_y {3} " +
                "-video_size {4}x{5} -i desktop <AUDIO> -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 " +
                "-c:v libx264 -preset ultrafast -tune zerolatency -crf 18 -pix_fmt yuv420p " +
                "-g {0} -movflags +hybrid_fragmented+frag_keyframe -flush_packets 1 -f mp4 \"{6}\"",
                fps, cursor ? 1 : 0, region.Left, region.Top, region.Width, region.Height, output);
        }

        internal bool Started { get { return started; } }
        internal string LastError { get { return AudioError??error; } }
        internal string AudioError { get { return mixer==null?null:mixer.LastError; } }
        internal float DesktopLevel { get { return mixer==null?0:mixer.DesktopLevel; } }
        internal float MicrophoneLevel { get { return mixer==null?0:mixer.MicrophoneLevel; } }
        internal bool Alive
        {
            get
            {
                Process p = child;
                try { return p != null && !p.HasExited; }
                catch (InvalidOperationException) { return false; }
            }
        }

        internal void Start()
        {
            lock (gate)
            {
                if (finished || child != null) throw new InvalidOperationException("此录制任务已使用。");
                var p = new Process();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    if (File.Exists(output)) throw new IOException("录制文件已存在，请更换文件名。");
                    job = CreateRecordingJob();
                    string audio="-an";
                    if (desktopAudio || micAudio)
                    {
                        mixer=new AudioMixer(desktopAudio,micAudio);
                        audio="-f s16le -ar 48000 -ac 2 -probesize 32 -analyzeduration 1000 -i \"" +
                              mixer.PathName + "\" -map 0:v:0 -map 1:a:0 -c:a aac -b:a 192k";
                    }
                    int placeholder=arguments.IndexOf("<AUDIO>",StringComparison.Ordinal);
                    string command=arguments.Remove(placeholder,7).Insert(placeholder,audio);
                    p.StartInfo = new ProcessStartInfo(executable, command)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true,
                        RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
                    };
                    p.OutputDataReceived += OnProgress;
                    p.ErrorDataReceived += OnError;
                    if (!p.Start()) throw new IOException("无法启动 FFmpeg。");
                    child = p;
                    if (!AssignProcessToJobObject(job, p.Handle))
                    {
                        int code = Marshal.GetLastWin32Error();
                        if (!p.HasExited) throw new Win32Exception(code);
                    }
                    p.BeginErrorReadLine();
                    p.BeginOutputReadLine();
                    if(mixer!=null) mixer.Start(p.Id);
                }
                catch (Exception ex)
                {
                    finished = true;
                    error = ex.Message;
                    if (child != null) Kill(p);
                    Release(p);
                    throw;
                }
            }
        }

        private void OnProgress(object sender, DataReceivedEventArgs e)
        {
            long frames;
            if (!started && e.Data != null && e.Data.StartsWith("frame=", StringComparison.Ordinal)
                && Int64.TryParse(e.Data.Substring(6), out frames) && frames > 0)
                started = true;
        }

        private void OnError(object sender, DataReceivedEventArgs e)
        {
            if (String.IsNullOrWhiteSpace(e.Data)) return;
            string message = error.Length == 0 ? e.Data : error + Environment.NewLine + e.Data;
            error = message.Length <= 1800 ? message : message.Substring(message.Length - 1800);
        }

        internal bool Stop()
        {
            lock (gate)
            {
                if (finished) return success;
                finished = true;
                Process p = child;
                if (p == null) return false;
                try
                {
                    if(mixer!=null) mixer.RequestStop();
                    if (!p.HasExited)
                    {
                        try
                        {
                            Stream input = p.StandardInput.BaseStream;
                            input.WriteByte((byte)'q');
                            input.Flush();
                        }
                        catch (IOException) { } // FFmpeg may already be shutting down.
                    }
                    if (!p.WaitForExit(12000))
                    {
                        Kill(p);
                        error = "FFmpeg 未能及时结束，录制文件可能不完整。";
                        return false;
                    }
                    p.WaitForExit(); // Drain both asynchronous readers, including the last frame count.
                    success = AudioError==null && p.ExitCode == 0 && started && File.Exists(output) && new FileInfo(output).Length > 0;
                    if (!success && error.Length == 0)
                        error = p.ExitCode != 0 ? "FFmpeg 异常退出，退出码 " + p.ExitCode : "未录制到视频帧。";
                    return success;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    Kill(p);
                    return false;
                }
                finally { Release(p); }
            }
        }

        private static void Kill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }

        private void Release(Process p)
        {
            child = null;
            if(mixer!=null) mixer.Dispose();
            if (job != null) job.Dispose();
            p.Dispose();
        }

        public void Dispose() { Stop(); }

        // Windows closes this non-inheritable job handle on a UI crash as well.
        private static SafeFileHandle CreateRecordingJob()
        {
            SafeFileHandle handle = CreateJobObject(IntPtr.Zero, null);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var limits = new ExtendedLimits();
            limits.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf(typeof(ExtendedLimits))))
            {
                var ex = new Win32Exception(Marshal.GetLastWin32Error());
                handle.Dispose();
                throw ex;
            }
            return handle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            internal long ProcessTime, JobTime;
            internal uint LimitFlags;
            internal UIntPtr MinWorkingSet, MaxWorkingSet;
            internal uint ActiveProcesses;
            internal UIntPtr Affinity;
            internal uint Priority, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle handle, int infoClass,
            ref ExtendedLimits info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle handle, IntPtr process);
    }
}
