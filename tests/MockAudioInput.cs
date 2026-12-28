using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;

namespace SnipasteRecorder
{
    // Test assembly only. Do not compile the real AudioInput into this assembly.
    internal sealed class AudioInput : IDisposable
    {
        internal const int Rate = 48000;
        readonly double frequency;
        long position;
        bool running;

        internal AudioInput(bool microphone) { frequency = microphone ? 880.0 : 440.0; }
        internal void Start() { running = true; }
        public void Dispose() { running = false; }

        internal void Read(float[] stereo, int frames)
        {
            if (!running) throw new InvalidOperationException("Read outside mock stream lifetime.");
            for (int i = 0; i < frames; i++, position++)
            {
                float value = (float)(0.28 * Math.Sin(2 * Math.PI * frequency * (position % Rate) / Rate));
                stereo[i * 2] = stereo[i * 2 + 1] = value;
            }
        }
    }

    internal static class AudioSmoke
    {
        static void Record(string ffmpeg, string file, bool system, bool microphone)
        {
            using (var capture = new Capture(ffmpeg, new Rectangle(0, 0, 384, 216), file, 30, false, system, microphone))
            {
                var elapsed = Stopwatch.StartNew();
                capture.Start();
                while (!capture.Started && capture.Alive && elapsed.ElapsedMilliseconds < 10000)
                    Thread.Sleep(25);
                if (!capture.Started || !capture.Alive)
                    throw new Exception("No video progress. " + capture.LastError);
                Thread.Sleep(2200);
                if ((capture.DesktopLevel > .15f) != system || (capture.MicrophoneLevel > .15f) != microphone)
                    throw new Exception("Wrong microphone or desktop levels. " + capture.LastError);
                if (!capture.Alive || !capture.Stop())
                    throw new Exception("Recording failed. " + capture.LastError);
                Console.Write("Wall {0:F2}s | ", elapsed.Elapsed.TotalSeconds);
            }
        }

        // One 100 ms window contains exactly 44 and 88 complete cycles. Use both
        // quadratures to be insensitive to AAC delay, then check each channel.
        static void CheckTones(string file, bool system, bool microphone)
        {
            byte[] raw = File.ReadAllBytes(file);
            if (raw.Length % 8 != 0) throw new Exception("Truncated stereo samples.");
            float[] samples = new float[raw.Length / sizeof(float)];
            Buffer.BlockCopy(raw, 0, samples, 0, raw.Length);
            const int count = AudioInput.Rate / 10;
            int windows = samples.Length / (count * 2);
            if (windows < 10) throw new Exception("Expected at least one second of audio.");
            foreach (int hz in new[] { 440, 880 })
            {
                bool expected = hz == 440 ? system : microphone;
                double[] mean = new double[2];
                for (int ch = 0; ch < 2; ch++)
                {
                    int present = 0;
                    for (int w = 0; w < windows; w++)
                    {
                        double re = 0, im = 0;
                        for (int n = 0; n < count; n++)
                        {
                            double t = 2 * Math.PI * hz * n / AudioInput.Rate;
                            double sample = samples[2 * (w * count + n) + ch];
                            re += Math.Cos(t) * sample;
                            im += Math.Sin(t) * sample;
                        }
                        double amp = 2 * Math.Sqrt(re * re + im * im) / count;
                        if (double.IsNaN(amp) || double.IsInfinity(amp)) throw new Exception("Invalid audio samples.");
                        mean[ch] += amp / windows;
                        if (amp > 0.035) present++;
                    }
                    if (expected ? present < 0.70 * windows : (present > 1 || mean[ch] > 0.012))
                        throw new Exception(string.Format("Unexpected {0}Hz content in channel {1}: {2}/{3} windows, mean {4:F4}.",
                            hz, ch, present, windows, mean[ch]));
                }
                Console.Write("{0}Hz L/R {1:F3}/{2:F3} | ", hz, mean[0], mean[1]);
            }
        }

        static int Main(string[] args)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                using (var watchdog = new Timer(delegate
                {
                    Console.Error.WriteLine("Synthetic test timed out.");
                    Environment.Exit(2);
                }, null, 40000, Timeout.Infinite))
                {
                    int flags = int.Parse(args[1]);
                    bool system = (flags & 1) != 0, microphone = (flags & 2) != 0;
                    if (args[0] == "record") Record(args[2], args[3], system, microphone);
                    else if (args[0] == "check") CheckTones(args[2], system, microphone);
                    else throw new ArgumentException("Unknown test.");
                }
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
