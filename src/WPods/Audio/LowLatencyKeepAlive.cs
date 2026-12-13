using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WPods.Core;

namespace WPods.Audio;

/// <summary>
/// Keeps the Bluetooth audio stream awake with an 18.5 kHz, 1-LSB tone when the pair's LowLatency setting is on.
/// Standalone mode uses the mixer's linked AirPods output, which may differ from the Windows default.
/// Create before <see cref="ConnectionManager.Start"/>.
/// </summary>
public sealed unsafe partial class LowLatencyKeepAlive
{
    private const uint SndAsync = 0x1;
    private const uint SndMemory = 0x4;
    private const uint SndLoop = 0x8;
    private const uint SndPurge = 0x40;
    private const int SampleRate = 44_100;
    private const int ToneHz = 18_500;
    private const int Channels = 2;
    private const int DataLength = SampleRate * Channels * sizeof(short); // 1 s; 18 500 whole cycles, loops seamlessly
    private const int HeaderLength = 44;

    private readonly SettingsStore _settings;
    private readonly Lock _lock = new();
    private byte[]? _wave;
    private ulong _address;
    private ulong _playing;

    public LowLatencyKeepAlive(ConnectionManager connections)
    {
        _settings = connections.Settings;
        if (AppPaths.Standalone)
        {
            connections.LinkedOutputChanged += OnLinkedOutputChanged;
        }
        else
        {
            connections.Attached += OnAttached;
            connections.Detached += OnDetached;
        }
        _settings.HostSettingsChanged += OnHostSettingsChanged;
    }

    /// <summary>
    /// Windows refused to play the keep-alive sound. Raised on the thread that applied the change (attach:
    /// thread-pool; settings change: the caller of SetHostSettingsAsync); must not block.
    /// </summary>
    public event Action? Failed;

    private void OnAttached(AapSession session) => OnLinkedOutputChanged(session.Address);

    private void OnLinkedOutputChanged(ulong address)
    {
        lock (_lock)
        {
            _address = address;
            ApplyLocked();
        }
    }

    private void OnDetached(AapSession session)
    {
        lock (_lock)
        {
            if (_address == session.Address)
            {
                _address = 0;
                ApplyLocked();
            }
        }
    }

    private void OnHostSettingsChanged(ulong address, HostSettings settings)
    {
        lock (_lock)
        {
            if (address == _address)
            {
                ApplyLocked();
            }
        }
    }

    private void ApplyLocked()
    {
        ulong wanted = _address != 0 && _settings.Get(_address).LowLatency ? _address : 0;
        if (wanted == _playing)
        {
            return;
        }
        if (AppPaths.Standalone)
        {
            int hr = wpn_mixer_set_keepalive(wanted);
            if (hr < 0)
            {
                Log.Warn("keepalive", $"mixer unavailable: error 0x{hr:X8}");
                Failed?.Invoke();
                return;
            }
            _playing = wanted;
            Log.Info("keepalive", wanted == 0 ? "stopped" : $"requested for {Mac.Format(wanted)}");
            return;
        }
        if (wanted == 0)
        {
            PlaySound(null, 0, SndPurge);
            _playing = 0;
            Log.Info("keepalive", "stopped");
            return;
        }
        _wave ??= CreateWave();
        fixed (byte* wave = _wave)
        {
            _playing = PlaySound(wave, 0, SndMemory | SndLoop | SndAsync) ? wanted : 0;
        }
        if (_playing == 0)
        {
            Log.Warn("keepalive", $"PlaySound refused for {Mac.Format(_address)}");
            Failed?.Invoke();
            return;
        }
        Log.Info("keepalive", $"started for {Mac.Format(_address)}");
    }

    // Built once in the pinned heap: PlaySound reads it asynchronously for as long as it loops.
    private static byte[] CreateWave()
    {
        byte[] wave = GC.AllocateArray<byte>(HeaderLength + DataLength, pinned: true);
        Span<byte> span = wave;
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], HeaderLength - 8 + DataLength);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], Channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * Channels * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], Channels * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], DataLength);
        Span<short> samples = MemoryMarshal.Cast<byte, short>(span[HeaderLength..]);
        for (int n = 0; n < SampleRate; n++)
        {
            short value = (short)Math.Round(Math.Sin(2 * Math.PI * ToneHz * n / SampleRate));
            samples[2 * n] = value;
            samples[2 * n + 1] = value;
        }
        return wave;
    }

    [LibraryImport("wpods_native.dll")]
    private static partial int wpn_mixer_set_keepalive(ulong btAddress);

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(void* sound, nint module, uint flags);
}
