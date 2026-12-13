using System.Runtime.InteropServices;

namespace WPods.Audio;

/// <summary>Plays a recorded microphone test through an independent, shared WASAPI stream on an MTA worker.</summary>
internal static class MicTestPlayback
{
    private const int Rate = 48_000;
    private const int SamplesPerMs = Rate / 1000;
    private const int SharedMode = 0;
    private const int Render = 0;
    private const int Multimedia = 1;
    private const int ClsCtxAll = 0x17;
    private const uint AutoConvertPcm = 0x80000000;
    private const uint SrcDefaultQuality = 0x08000000;
    private const uint NoPersist = 0x00080000;
    private const long BufferDuration = 80 * 10_000L; // 80 ms in 100 ns units

    internal static void Play(short[] samples, int sampleCount, Action<int> progressMs, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(progressMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleCount, Math.Min(samples.Length, Rate * 10));
        token.ThrowIfCancellationRequested();

        var enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioRenderClient? renderer = null;
        bool started = false;
        try
        {
            enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out device);
            device.Activate(typeof(IAudioClient).GUID, ClsCtxAll, 0, out client);
            WaveFormat format = new()
            {
                Tag = 1, Channels = 1, SampleRate = Rate, BytesPerSecond = Rate * sizeof(short),
                BlockAlign = sizeof(short), BitsPerSample = 16,
            };
            client.Initialize(SharedMode, AutoConvertPcm | SrcDefaultQuality | NoPersist, BufferDuration, 0, format, 0);
            client.GetBufferSize(out int capacity);
            client.GetService(typeof(IAudioRenderClient).GUID, out renderer);

            int submitted = 0;
            int lastMs = -50;
            long deadline = Environment.TickCount64 + sampleCount / SamplesPerMs + 3_000;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                client.GetCurrentPadding(out int queued);
                int played = submitted - queued;
                if (played == sampleCount)
                {
                    progressMs(sampleCount / SamplesPerMs);
                    return;
                }
                if (Environment.TickCount64 >= deadline)
                {
                    throw new TimeoutException("WASAPI playback did not finish.");
                }
                int frames = Math.Min(capacity - queued, sampleCount - submitted);
                if (frames > 0)
                {
                    renderer.GetBuffer(frames, out nint buffer);
                    // Only WASAPI's own memory remains queued. No pointer into the recording survives this copy.
                    int copied = 0;
                    try
                    {
                        Marshal.Copy(samples, submitted, buffer, frames);
                        copied = frames;
                    }
                    finally
                    {
                        renderer.ReleaseBuffer(copied, 0);
                    }
                    submitted += frames;
                    if (!started)
                    {
                        token.ThrowIfCancellationRequested();
                        client.Start();
                        started = true;
                    }
                }
                int ms = played / SamplesPerMs;
                if (ms >= lastMs + 50)
                {
                    progressMs(ms);
                    lastMs = ms;
                }
                token.WaitHandle.WaitOne(10);
            }
        }
        finally
        {
            // Stop and discard only this stream. Cleanup HRESULTs must not mask a cancellation or device error.
            if (started)
            {
                client!.Stop();
                client.Reset();
            }
            if (renderer is not null) Marshal.ReleaseComObject(renderer);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint SampleRate;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out nint devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid iid, int context, nint parameters, out IAudioClient client);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, in WaveFormat format, nint session);
        void GetBufferSize(out int frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out int frames);
        void IsFormatSupported(int shareMode, nint format, out nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        void SetEventHandle(nint handle);
        void GetService(in Guid iid, out IAudioRenderClient renderer);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        void GetBuffer(int frames, out nint data);
        void ReleaseBuffer(int frames, int flags);
    }
}
