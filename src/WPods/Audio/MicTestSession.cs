using System.Diagnostics;

namespace WPods.Audio;

internal interface IMicTestInput : IDisposable
{
    int Read(short[] buffer);
}

internal readonly record struct MicTestState(string Status, int ElapsedMs = 0, int DurationMs = 0,
    double PeakDb = -60, double MaxDb = -60, string Error = "");

/// <summary>
/// UI-thread commands and notifications. Each operation owns its PCM until the audio worker returns.
/// Going back, hiding the window or picking another input invalidates queued messages immediately.
/// </summary>
internal sealed class MicTestSession(Func<string, IMicTestInput> openInput,
    Action<short[], int, Action<int>, CancellationToken> play)
{
    internal const int Rate = 48000;
    internal const int LimitMs = 10000;
    private const int MinSamples = Rate / 4;
    private const int PerMs = Rate / 1000;
    private const int UpdateMs = 50;
    private CancellationTokenSource? _active;
    private Clip? _saved;
    private Task _worker = Task.CompletedTask;
    private bool _idle = true;

    public event Action<MicTestState>? Changed;
    public event Action<Exception>? Failed;
    public Task Completion => _worker;

    public void Record(string? id)
    {
        if (_active is not null)
        {
            return;
        }
        _saved?.Erase();
        _saved = null;
        if (string.IsNullOrEmpty(id))
        {
            Publish(new("error", Error: "unavailable"));
            return;
        }
        var cancel = _active = new CancellationTokenSource();
        Publish(new("opening"));
        _worker = RunAsync(_worker, cancel, new Clip(), id);
    }

    public void Play()
    {
        if (_active is not null || _saved is not { } clip)
        {
            return;
        }
        _saved = null;
        var cancel = _active = new CancellationTokenSource();
        Publish(clip.Playing(0));
        _worker = RunAsync(_worker, cancel, clip, null);
    }

    public void Stop() => _active?.Cancel();

    public void Clear()
    {
        _active?.Cancel();
        _active = null;
        _saved?.Erase();
        _saved = null;
        if (!_idle)
        {
            Publish(new("idle"));
        }
    }

    private void Publish(MicTestState state)
    {
        _idle = state.Status == "idle";
        Changed?.Invoke(state);
    }

    private async Task RunAsync(Task previous, CancellationTokenSource cancel, Clip clip, string? id)
    {
        IProgress<MicTestState> progress = new Progress<MicTestState>(state =>
        {
            if (_active == cancel && !cancel.IsCancellationRequested)
            {
                Publish(state);
            }
        });
        string error = "";
        try
        {
            // A fast Clear + Record must not start a new stream before the previous one has closed.
            await previous;
            await Task.Run(() =>
            {
                if (id is not null)
                {
                    Capture(id, clip, progress, cancel.Token);
                }
                else
                {
                    int last = 0;
                    play(clip.Samples, clip.Count, ms =>
                    {
                        if (ms - last >= UpdateMs)
                        {
                            progress.Report(clip.Playing(ms));
                            last = ms;
                        }
                    }, cancel.Token);
                }
            }, cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!cancel.IsCancellationRequested)
            {
                error = id is null ? "playback" : e.HResult switch
                {
                    unchecked((int)0x80070005) or unchecked((int)0x800704EC) => "permission",
                    unchecked((int)0x88890004) or unchecked((int)0x8889000A)
                        or unchecked((int)0x80070490) => "unavailable",
                    _ => "capture",
                };
                Failed?.Invoke(e);
            }
        }
        finally
        {
            cancel.Dispose();
        }
        if (_active != cancel)
        {
            clip.Erase();
            return;
        }
        _active = null;
        if (id is not null && (error.Length != 0 || clip.Count < MinSamples))
        {
            clip.Erase();
            // A user who cancelled while the device was opening never submitted a recording.
            Publish(clip.Count == 0 && error.Length == 0
                ? new("idle") : new("error", Error: error.Length == 0 ? "tooShort" : error));
            return;
        }
        _saved = clip;
        Publish(new(error.Length == 0 ? "ready" : "error", DurationMs: clip.DurationMs,
            MaxDb: clip.MaxDb, Error: error.Length > 0 ? error : clip.MaxDb <= -60 ? "silent" : ""));
    }

    private void Capture(string id, Clip clip, IProgress<MicTestState> progress, CancellationToken token)
    {
        using IMicTestInput input = openInput(id);
        token.ThrowIfCancellationRequested();
        short[] buffer = new short[Rate];
        var clock = Stopwatch.StartNew();
        long lastUpdate = 0;
        long lastPacket = 0;
        int level = 0;
        progress.Report(new("recording"));
        try
        {
            while (!token.IsCancellationRequested && clip.Count < clip.Samples.Length && clock.ElapsedMilliseconds < LimitMs)
            {
                int count = input.Read(buffer);
                long now = clock.ElapsedMilliseconds;
                if (count > 0)
                {
                    lastPacket = now;
                    level = Math.Max(level, clip.Append(buffer.AsSpan(0, count)));
                }
                else if (now - lastPacket > 3000)
                {
                    throw new TimeoutException("No input packets.");
                }
                if (now - lastUpdate >= UpdateMs)
                {
                    progress.Report(new("recording", clip.DurationMs, PeakDb: Clip.Db(level), MaxDb: clip.MaxDb));
                    lastUpdate = now;
                    level = 0;
                }
            }
        }
        finally
        {
            Array.Clear(buffer);
        }
    }

    private sealed class Clip
    {
        public short[] Samples { get; } = new short[PerMs * LimitMs];
        public int Count { get; private set; }
        public int DurationMs => Count / PerMs;
        public double MaxDb { get; private set; } = -60;

        public int Append(ReadOnlySpan<short> packet)
        {
            var data = packet[..Math.Min(packet.Length, Samples.Length - Count)];
            data.CopyTo(Samples.AsSpan(Count));
            Count += data.Length;
            int peak = Peak(data);
            MaxDb = Math.Max(MaxDb, Db(peak));
            return peak;
        }

        public MicTestState Playing(int ms)
        {
            int end = Math.Clamp(ms, 0, DurationMs) * PerMs;
            int start = Math.Max(0, end - UpdateMs * PerMs);
            return new("playing", end / PerMs, DurationMs, Db(Peak(Samples.AsSpan(start, end - start))), MaxDb);
        }

        public void Erase() => Array.Clear(Samples);

        private static int Peak(ReadOnlySpan<short> samples)
        {
            int peak = 0;
            foreach (short sample in samples)
            {
                peak = Math.Max(peak, Math.Abs((int)sample));
            }
            return peak;
        }

        public static double Db(int peak) => peak == 0 ? -60 : Math.Max(-60, 20 * Math.Log10(peak / 32768.0));
    }
}
