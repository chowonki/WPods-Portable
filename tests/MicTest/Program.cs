using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WPods.Audio;

// dotnet run --project tests/MicTest
// No Windows audio APIs. Synthetic packets and an in-memory player exercise the real session.
using var ui = new UiPump();
SynchronizationContext.SetSynchronizationContext(ui);
int checks = 0;
void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
    checks++;
}

static void Wait(ManualResetEventSlim signal)
{
    if (!signal.Wait(TimeSpan.FromSeconds(5)))
    {
        throw new TimeoutException("Audio worker did not reach its checkpoint.");
    }
}

static bool Erased(short[]? data) => data is not null && data.All(static x => x == 0);
static bool HalfScale(double db) => Math.Abs(db + 6.0206) < 0.001;

// An idle session cannot play, and an empty selection cannot open the default device.
{
    var p = new Probe(_ => throw new InvalidOperationException("Unexpected open"));
    p.Session.Play();
    p.Session.Stop();
    p.Session.Clear();
    Check(p.States.Count == 0 && p.Session.Completion.IsCompleted, "Idle commands do nothing");
    foreach (string? id in new string?[] { null, "" })
    {
        p.Session.Record(id);
        Check(p.Last is { Status: "error", Error: "unavailable" } && p.Failures.Count == 0, "Missing input");
    }
    p.Session.Clear();
    p.Session.Clear();
    Check(p.States.Count == 3 && p.Last == new MicTestState("idle"), "Clear resets the error once");
}

foreach ((uint hr, string code) in new (uint, string)[]
{
    (0x80070005, "permission"), (0x800704EC, "permission"),
    (0x88890004, "unavailable"), (0x8889000A, "unavailable"), (0x80070490, "unavailable"),
    (0x80004005, "capture"),
})
{
    var error = new COMException("Synthetic failure", unchecked((int)hr));
    var p = new Probe(_ => throw error);
    p.Session.Record("selected");
    ui.Finish(p);
    Check(p.States[0].Status == "opening" && p.Last == new MicTestState("error", Error: code), $"Map {hr:X8}");
    Check(p.Failures.Single() == error, $"Report failure {hr:X8} once");
    p.Session.Play();
    Check(p.Last.Status == "error" && p.Plays.Count == 0, "No clip on failed open");
}

// A device disappears after delivering enough samples for a playable clip.
{
    var input = new Input((buffer, n) =>
    {
        buffer[0] = 123;
        return n == 1 ? buffer.Length : throw new COMException("Disconnected", unchecked((int)0x88890004));
    });
    var p = new Probe(_ => input);
    p.Session.Record("lost");
    ui.Finish(p);
    Check(p.Last == new MicTestState("error", Error: "unavailable") && p.Failures.Count == 1, "Disconnected during capture");
    Check(input.Closed && Erased(input.Buffer), "Failure closes device and clears input");
    p.Session.Play();
    Check(p.Plays.Count == 0 && p.Last.Status == "error", "Cannot replay a failed capture");
}

// Cancelling while Windows opens a microphone returns to idle without a spurious warning.
{
    using var waiting = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();
    var input = new Input((_, _) => throw new InvalidOperationException("Cancelled input should not be read"));
    var p = new Probe(_ =>
    {
        waiting.Set();
        Wait(release);
        return input;
    });
    p.Session.Record("opening");
    Wait(waiting);
    p.Session.Stop();
    release.Set();
    ui.Finish(p);
    Check(input.Closed && input.Reads == 0 && p.Failures.Count == 0, "Cancelled open releases microphone");
    Check(p.Last == new MicTestState("idle"), "Cancel during open resets to idle");
}

// Stop while a read is outstanding. Check both sides of the exact 250 ms boundary.
foreach (int count in new[] { 11999, 12000, 24000 })
{
    using var waiting = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();
    var input = new Input((buffer, n) =>
    {
        if (n == 1)
        {
            if (count == 24000)
            {
                buffer[0] = short.MinValue;
                buffer[2400] = 16384;
                // This packet must cross the session's 50 ms level-update interval.
                Thread.Sleep(65);
            }
            return count;
        }
        waiting.Set();
        Wait(release);
        return 0;
    });
    var p = new Probe(_ => input);
    p.Session.Record("test");
    Wait(waiting);
    ui.Drain();
    Check(p.Last.Status == "recording", "Recording status before stop");
    if (count == 24000)
    {
        Check(p.Last is { ElapsedMs: 500, PeakDb: 0, MaxDb: 0 }, "short.MinValue is full scale during capture");
    }
    p.Session.Stop();
    release.Set();
    ui.Finish(p);
    Check(input.Closed && Erased(input.Buffer) && p.Failures.Count == 0, "Stop closes and clears input");
    if (count == 11999)
    {
        Check(p.Last == new MicTestState("error", Error: "tooShort"), "Reject a clip one sample too short");
        p.Session.Play();
        Check(p.Plays.Count == 0, "Cannot play rejected clip");
        continue;
    }
    if (count == 12000)
    {
        Check(p.Last == new MicTestState("ready", DurationMs: 250, Error: "silent"), "Silent 250 ms is playable");
        p.Session.Play();
        ui.Finish(p);
        Check(Erased(p.Plays.Single().Data) && p.Plays[0].Count == count && p.Last.Error == "silent", "Silent replay");
        continue;
    }
    Check(p.Last is { Status: "ready", DurationMs: 500, MaxDb: 0 }, "Early stop keeps a valid clip");
    p.Play = (report, token) =>
    {
        foreach (int ms in new[] { 49, 50, 99, 100, 150, 800 })
        {
            report(ms);
        }
        if (!token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("Player was not stopped.");
        }
        token.ThrowIfCancellationRequested();
    };
    p.Session.Play();
    p.Session.Play();
    p.Session.Record("ignored during playback");
    ui.Until(() => p.Last is { Status: "playing", ElapsedMs: 500 });
    MicTestState[] playing = [.. p.States.Where(s => s.Status == "playing")];
    Check(playing.Select(s => s.ElapsedMs).SequenceEqual([0, 50, 100, 150, 500]), "Throttled and clamped progress");
    Check(playing[1].PeakDb == 0 && HalfScale(playing[2].PeakDb) && playing[3].PeakDb == -60, "50 ms playback peaks");
    p.Session.Stop();
    ui.Finish(p);
    Check(p.Last.Status == "ready" && p.Failures.Count == 0 && p.Plays.Count == 1, "Stop playback keeps the clip");
    p.Play = (_, _) => throw new IOException("Simulated playback failure");
    p.Session.Play();
    ui.Finish(p);
    Check(p.Last is { Status: "error", Error: "playback", DurationMs: 500 }, "Playback error preserves duration");
    p.Play = null;
    p.Session.Play();
    ui.Finish(p);
    Check(p.Last.Status == "ready" && p.Plays.Count == 3 && p.Failures.Count == 1, "Retry playback");
    Check(p.Plays.All(x => x.Count == count && x.Data[0] == short.MinValue && x.Data[2400] == 16384), "Replay PCM intact");
    p.Session.Clear();
    Check(p.Plays.All(x => Erased(x.Data)), "Clear erases retained PCM");
}

// Deliberately cross the ten-second cap in the middle of a packet.
{
    var input = new Input((buffer, n) =>
    {
        Array.Fill(buffer, (short)16384);
        if (n == 11)
        {
            buffer[9] = 1234;
            buffer[10] = short.MinValue; // beyond the cap, must not influence MaxDb
        }
        return 47999;
    });
    var p = new Probe(_ => input);
    p.Session.Record("fast");
    ui.Finish(p);
    Check(input.Reads == 11 && input.Closed && Erased(input.Buffer), "Automatic stop after a partial packet");
    Check(p.Last is { Status: "ready", DurationMs: 10000 } && HalfScale(p.Last.MaxDb), "Cap excludes truncated peak");
    using var transferring = new ManualResetEventSlim();
    using var resume = new ManualResetEventSlim();
    p.Play = (report, _) =>
    {
        report(50);
        transferring.Set();
        Wait(resume);
        report(100);
        throw new IOException("Late device failure");
    };
    p.Session.Play();
    Wait(transferring);
    (short[] data, int samples) = p.Plays.Single();
    Check(samples == 480000 && data[^1] == 1234, "Exactly 480000 samples delivered");
    p.Session.Clear();
    int messages = p.States.Count;
    resume.Set();
    ui.Finish(p);
    Check(p.Last.Status == "idle" && p.States.Count == messages && p.Failures.Count == 0, "No late UI or failure after clear");
    Check(Erased(data), "PCM erased after the player releases its buffer");
    p.Session.Play();
    Check(p.Plays.Count == 1 && p.Last.Status == "idle", "Cleared transfer cannot replay");
}

// Clear + Record while the first input is still reading. Its queued progress must
// not reach the new session and the second device must wait for the first to close.
{
    using var reading = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();
    var first = new Input((buffer, _) =>
    {
        buffer[0] = 123;
        reading.Set();
        Wait(release);
        return 1;
    });
    var next = new Input((buffer, _) => buffer.Length);
    var opened = new ConcurrentQueue<string>();
    var p = new Probe(id =>
    {
        opened.Enqueue(id);
        return id == "first" ? first : first.Closed ? next : throw new InvalidOperationException("Input overlap");
    });
    p.Session.Record("first");
    Wait(reading);
    p.Session.Record("ignored");
    p.Session.Clear();
    p.Session.Record("next");
    ui.Drain();
    Check(p.States.Select(s => s.Status).SequenceEqual(["opening", "idle", "opening"]), "Discard stale recording progress");
    Check(opened.SequenceEqual(["first"]), "Wait for outstanding read");
    release.Set();
    ui.Finish(p);
    Check(opened.SequenceEqual(["first", "next"]) && first.Closed && next.Closed, "One stream at a time");
    Check(Erased(first.Buffer) && p.Failures.Count == 0 && p.Last is { Status: "ready", Error: "silent" }, "New clip is independent");
}

Console.WriteLine($"MicTest: {checks} checks passed using synthetic PCM");

internal sealed class Input(Func<short[], int, int> read) : IMicTestInput
{
    public short[]? Buffer { get; private set; }
    public int Reads { get; private set; }
    public bool Closed { get; private set; }
    public int Read(short[] buffer)
    {
        Buffer = buffer;
        return read(buffer, ++Reads);
    }
    public void Dispose() => Closed = true;
}

internal sealed class Probe
{
    public MicTestSession Session { get; }
    public List<MicTestState> States { get; } = [];
    public MicTestState Last => States[^1];
    public List<Exception> Failures { get; } = [];
    public List<(short[] Data, int Count)> Plays { get; } = [];
    public Action<Action<int>, CancellationToken>? Play { get; set; }

    public Probe(Func<string, IMicTestInput> open)
    {
        Session = new MicTestSession(open, (data, count, report, token) =>
        {
            Plays.Add((data, count));
            Play?.Invoke(report, token);
        });
        Session.Changed += States.Add;
        Session.Failed += Failures.Add;
    }
}

// Mimic a single UI thread, including progress already posted when Clear runs.
internal sealed class UiPump : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<Action> _pending = [];
    public override void Post(SendOrPostCallback d, object? state) => _pending.Add(() => d(state));
    public void Drain()
    {
        while (_pending.TryTake(out Action? action))
        {
            action();
        }
    }
    public void Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.ElapsedMilliseconds > 5000 || !_pending.TryTake(out Action? action, 5000))
            {
                throw new TimeoutException("Session did not complete.");
            }
            action();
        }
    }
    public void Finish(Probe p)
    {
        Task worker = p.Session.Completion;
        Until(() => worker.IsCompleted);
        worker.GetAwaiter().GetResult();
        Drain();
    }
    public void Dispose() => _pending.Dispose();
}
