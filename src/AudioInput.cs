using System;
using System.Runtime.InteropServices;

namespace SnipasteRecorder
{
    // Create, start, poll and release on the same MTA thread. No UI thread callbacks.
    internal sealed class AudioInput : IDisposable
    {
        private readonly bool microphone;
        private IAudioClient client;
        private IAudioCaptureClient reader;
        private Converter converter;
        private bool running, disposed;

        internal AudioInput(bool microphone) { this.microphone = microphone; }

        internal void Start()
        {
            if (disposed) throw new ObjectDisposedException("AudioInput");
            if (running) throw new InvalidOperationException("音频设备已经启动。");
            IMMDeviceEnumerator devices = null;
            IMMDevice endpoint = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                devices.GetDefaultAudioEndpoint(microphone ? 1 : 0, 0, out endpoint);
                Guid audioId = typeof(IAudioClient).GUID;
                endpoint.Activate(ref audioId, 23, IntPtr.Zero, out client);
                client.GetMixFormat(out format);
                converter = new Converter(format);
                // Shared mode, 200 ms device buffer. Only a render endpoint uses LOOPBACK.
                client.Initialize(0, microphone ? 0u : 0x20000u, 2000000, 0, format, IntPtr.Zero);
                Guid captureId = typeof(IAudioCaptureClient).GUID;
                client.GetService(ref captureId, out reader);
                client.Start();
                running = true;
            }
            catch (Exception ex)
            {
                Dispose();
                throw DeviceError(ex);
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (devices != null) Marshal.ReleaseComObject(devices);
            }
        }

        internal void Read(float[] stereo, int frames)
        {
            if (!running) throw new InvalidOperationException("音频设备尚未启动。");
            if (stereo == null) throw new ArgumentNullException("stereo");
            if (frames < 0 || frames > stereo.Length / 2) throw new ArgumentOutOfRangeException("frames");
            try
            {
                uint count, flags;
                IntPtr data;
                // Never wait for sound. Render loopback may deliver no packets during silence.
                while (true)
                {
                    reader.GetNextPacketSize(out count);
                    if (count == 0) break;
                    reader.GetBuffer(out data, out count, out flags, IntPtr.Zero, IntPtr.Zero);
                    if (count == 0) break;
                    try { converter.Push(data, checked((int)count), flags); }
                    finally { reader.ReleaseBuffer(count); }
                }
                converter.Pop(stereo, frames);
            }
            catch (COMException ex) { throw DeviceError(ex); }
        }

        private Exception DeviceError(Exception e)
        {
            string name = microphone ? "麦克风" : "系统声音";
            string reason;
            switch ((uint)e.HResult)
            {
                case 0x80070490: case 0x88890004: case 0x88890026:
                    reason = microphone ? "找不到可用的默认录音设备，请检查麦克风连接和启用状态。"
                                        : "找不到可用的默认播放设备，请检查扬声器或耳机连接。";
                    break;
                case 0x80070005:
                    reason = microphone ? "请在 Windows 隐私设置中允许桌面应用访问麦克风。" : "访问音频设备被拒绝。";
                    break;
                case 0x8889000A: reason = "设备已被其他应用独占。"; break;
                case 0x88890010: reason = "Windows 音频服务未运行。"; break;
                default: reason = e.Message; break;
            }
            return new InvalidOperationException(name + "不可用。 " + reason + " (0x" +
                e.HResult.ToString("X8") + ")", e);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (running)
            {
                running = false;
                try { client.Stop(); } catch (COMException) { }
            }
            if (reader != null) Marshal.ReleaseComObject(reader);
            if (client != null) Marshal.ReleaseComObject(client);
            reader = null;
            client = null;
            converter = null;
        }

        // Decoding and resampling share no device state. Phase carries across WASAPI
        // packets so a non-integer ratio, e.g. 44.1 -> 48 kHz, does not accumulate drift.
        private sealed class Converter
        {
            private const int Rate = 48000;
            private readonly int channels, inputRate, bytes;
            private readonly bool floating;
            private readonly float[] gainL, gainR;
            private readonly float[] queue = new float[Rate]; // 500 ms of interleaved samples
            private int head, size, phase;
            private float lastL, lastR;
            private bool first = true;
            private float[] samples = new float[0];
            private byte[] raw = new byte[0];

            internal Converter(IntPtr format)
            {
                int tag = (ushort)Marshal.ReadInt16(format);
                channels = Marshal.ReadInt16(format, 2);
                inputRate = Marshal.ReadInt32(format, 4);
                int bits = Marshal.ReadInt16(format, 14);
                int mask = 0;
                if (tag == 0xfffe && Marshal.ReadInt16(format, 16) >= 22)
                {
                    mask = Marshal.ReadInt32(format, 20);
                    Guid sub = (Guid)Marshal.PtrToStructure(IntPtr.Add(format, 24), typeof(Guid));
                    if (sub == new Guid("00000001-0000-0010-8000-00aa00389b71")) tag = 1;
                    if (sub == new Guid("00000003-0000-0010-8000-00aa00389b71")) tag = 3;
                }
                floating = tag == 3;
                bytes = bits / 8;
                if (channels < 1 || channels > 32 || inputRate < 1000 || inputRate > 768000 ||
                    Marshal.ReadInt16(format, 12) != channels * bytes ||
                    !(floating && bits == 32 || tag == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32)))
                    throw new NotSupportedException("不支持该音频设备的格式，请选择 PCM 或 32 位浮点格式。");
                if (channels <= 2) return;

                // WAVEFORMATEXTENSIBLE stores speakers in ascending channel-mask order.
                gainL = new float[channels];
                gainR = new float[channels];
                for (int i = 0; i < channels; i++)
                {
                    int speaker = mask == 0 ? 1 << i : mask & -mask;
                    mask &= mask - 1;
                    switch (speaker)
                    {
                        case 1: gainL[i] = 1; break;
                        case 2: gainR[i] = 1; break;
                        case 8: break; // LFE
                        case 16: case 64: case 512: gainL[i] = 0.7071f; break;
                        case 32: case 128: case 1024: gainR[i] = 0.7071f; break;
                        default: gainL[i] = gainR[i] = 0.7071f; break;
                    }
                }
            }

            internal void Push(IntPtr data, int frames, uint flags)
            {
                if ((flags & 1) != 0) { first = true; phase = 0; lastL = lastR = 0; }
                if ((flags & 2) != 0 || data == IntPtr.Zero)
                {
                    for (int i = 0; i < frames; ++i) Resample(0, 0);
                    return;
                }
                int count = checked(frames * channels);
                if (samples.Length < count) samples = new float[count];
                if (floating) Marshal.Copy(data, samples, 0, count);
                else
                {
                    int length = checked(count * bytes);
                    if (raw.Length < length) raw = new byte[length];
                    Marshal.Copy(data, raw, 0, length);
                    for (int i = 0, pos = 0; i < count; i++, pos += bytes)
                    {
                        switch (bytes)
                        {
                            case 1: samples[i] = (raw[pos] - 128) / 128f; break;
                            case 2: samples[i] = BitConverter.ToInt16(raw, pos) / 32768f; break;
                            case 3: samples[i] = (raw[pos] << 8 | raw[pos + 1] << 16 |
                                                  raw[pos + 2] << 24) / 2147483648f; break;
                            case 4: samples[i] = BitConverter.ToInt32(raw, pos) / 2147483648f; break;
                        }
                    }
                }
                for (int i = 0; i < count; i += channels)
                {
                    if (channels == 1) Resample(samples[i], samples[i]);
                    else if (channels == 2) Resample(samples[i], samples[i + 1]);
                    else
                    {
                        float l = 0, r = 0;
                        for (int c = 0; c < channels; c++)
                        {
                            l += samples[i + c] * gainL[c];
                            r += samples[i + c] * gainR[c];
                        }
                        Resample(l, r);
                    }
                }
            }

            private void Resample(float left, float right)
            {
                if (inputRate == Rate) { Append(left, right); return; }
                if (inputRate < Rate)
                {
                    if (first) { lastL = left; lastR = right; first = false; }
                    while (phase < Rate)
                    {
                        float f = phase / (float)Rate;
                        Append(lastL + f * (left - lastL), lastR + f * (right - lastR));
                        phase += inputRate;
                    }
                    phase -= Rate;
                    lastL = left;
                    lastR = right;
                    return;
                }

                // Integrate the overlap with each output sample for downsampling.
                int remaining = Rate;
                while (remaining > 0)
                {
                    int part = Math.Min(remaining, inputRate - phase);
                    lastL += left * part;
                    lastR += right * part;
                    remaining -= part;
                    phase += part;
                    if (phase == inputRate)
                    {
                        Append(lastL / inputRate, lastR / inputRate);
                        phase = 0;
                        lastL = lastR = 0;
                    }
                }
            }

            private void Append(float l, float r)
            {
                if (size == queue.Length)
                {
                    head = (head + 2) % queue.Length;
                    size -= 2;
                }
                int tail = (head + size) % queue.Length;
                queue[tail] = l;
                queue[tail + 1] = r;
                size += 2;
            }

            internal void Pop(float[] stereo, int frames)
            {
                int count = Math.Min(size, frames * 2);
                int chunk = Math.Min(queue.Length - head, count);
                Array.Copy(queue, head, stereo, 0, chunk);
                if (chunk < count) Array.Copy(queue, 0, stereo, chunk, count - chunk);
                Array.Clear(stereo, count, frames * 2 - count);
                head = (head + count) % queue.Length;
                size -= count;
            }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IntPtr result);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr options, out IAudioClient client);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            void Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
            void GetBufferSize(out uint size);
            void GetStreamLatency(out long time);
            void GetCurrentPadding(out uint padding);
            void IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long normal, out long minimum);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr handle);
            void GetService(ref Guid iid, out IAudioCaptureClient service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            void GetBuffer(out IntPtr pointer, out uint frames, out uint flags, IntPtr position, IntPtr qpc);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }
    }
}
