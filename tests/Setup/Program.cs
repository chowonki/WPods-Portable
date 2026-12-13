using WPods.Core;

// dotnet run --project tests/Setup [-- path-to-downloaded-driver | --download]
// No setup executable is started. Only --download uses the network.
int checks = 0;
void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
    checks++;
}

async Task ExpectAsync<T>(Func<Task> run, string description) where T : Exception
{
    try
    {
        await run();
    }
    catch (T)
    {
        checks++;
        return;
    }
    throw new InvalidOperationException(description);
}

SetupPlan missing = new(false, false, false, false);
SetupPlan driverOnly = missing with { DriverPresent = true };
SetupPlan serviceOnly = missing with { ServicePresent = true };
SetupPlan ready = new(true, true, false, false);
SetupPlan busy = missing with { ClientBusy = true };
SetupPlan pending = missing with { RestartPending = true };
Check(missing.ShouldStart(attempted: false, manual: false), "First launch with missing components");
Check(!missing.ShouldStart(attempted: true, manual: false), "No automatic retry after a cancellation");
Check(missing.ShouldStart(attempted: true, manual: true), "Explicit retry allowed");
Check(driverOnly.CanInstall && serviceOnly.CanInstall, "Either missing component needs setup");
Check(ready.FullMode(true, true), "Both present and service running and compatible");
Check(!ready.FullMode(false, true) && !ready.FullMode(true, false), "Stopped or incompatible service");
Check(!driverOnly.FullMode(true, true) && !serviceOnly.FullMode(true, true), "Incomplete installation");
Check(!(ready with { ClientBusy = true }).FullMode(true, true), "Installed client already active");
Check(!(ready with { RestartPending = true }).FullMode(true, true), "Restart still pending");

// Capture both the order and the count of calls to ensure a failed check cannot silently proceed.
var calls = new List<string>();
Task Simulate(SetupPlan initial, SetupPlan first, SetupPlan last, string? cancel = null)
{
    calls.Clear();
    int probes = 0;
    Task Step(string name)
    {
        calls.Add(name);
        return name == cancel ? Task.FromCanceled(new CancellationToken(true)) : Task.CompletedTask;
    }
    SetupPlan Probe()
    {
        calls.Add("probe");
        return ++probes == 1 ? first : last;
    }
    return initial.InstallAsync(() => Step("driver"), () => Step("service"), Probe);
}

foreach (SetupPlan blocked in new[] { busy, pending, ready })
{
    Check(!blocked.ShouldStart(attempted: false, manual: false) && !blocked.ShouldStart(attempted: true, manual: true),
        $"Blocked automatic setup and manual retry for {blocked}");
    await Simulate(blocked, missing, missing);
    Check(calls.Count == 0, $"No actions for {blocked}");
}
await Simulate(missing, driverOnly, ready);
Check(calls.SequenceEqual(["driver", "probe", "service", "probe"]), "Fresh setup confirms driver before service");
await Simulate(driverOnly, driverOnly, ready);
Check(calls.SequenceEqual(["probe", "service", "probe"]), "Install service only");
await Simulate(serviceOnly, ready, ready);
Check(calls.SequenceEqual(["driver", "probe", "probe"]), "Install driver only");
await Simulate(missing, ready, ready);
Check(calls.SequenceEqual(["driver", "probe", "probe"]), "A service appeared while installing the driver");
await ExpectAsync<InvalidOperationException>(() => Simulate(missing, missing, ready), "Unconfirmed driver must fail");
Check(calls.SequenceEqual(["driver", "probe"]), "Never install a service after driver verification fails");
await ExpectAsync<InvalidOperationException>(() => Simulate(driverOnly, driverOnly, driverOnly), "Unconfirmed service must fail");
Check(calls.SequenceEqual(["probe", "service", "probe"]), "Verify service without a second installation attempt");
await ExpectAsync<InvalidOperationException>(() => Simulate(serviceOnly, driverOnly, driverOnly), "Existing service disappeared");
Check(!calls.Contains("service"), "Never reinstall a pre-existing service");
await ExpectAsync<InvalidOperationException>(() => Simulate(missing, driverOnly with { ClientBusy = true }, driverOnly),
    "A newly active client blocks service setup");
Check(!calls.Contains("service"), "No service setup while busy");
await ExpectAsync<OperationCanceledException>(() => Simulate(missing, driverOnly, ready, "driver"), "Driver cancellation");
Check(calls.SequenceEqual(["driver"]), "Do not probe or install the service after cancellation");
await ExpectAsync<OperationCanceledException>(() => Simulate(driverOnly, driverOnly, ready, "service"), "Service cancellation");
Check(calls.SequenceEqual(["probe", "service"]), "Do not continue after service cancellation");
Check(SetupPlan.Successful(0) && SetupPlan.Successful(3010), "Success and success requiring restart");
Check(!SetupPlan.Successful(1223) && !SetupPlan.Successful(1602) && !SetupPlan.Successful(1), "Rejected, cancelled or failed");

const string abcHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
static async Task VerifySample(byte[] bytes, string digest, CancellationToken token = default)
{
    using var stream = new MemoryStream(bytes, writable: false);
    await SetupPlan.VerifyAsync(stream, digest, token);
}
await VerifySample("abc"u8.ToArray(), abcHash);
checks++;
await ExpectAsync<InvalidDataException>(() => VerifySample("abd"u8.ToArray(), abcHash), "Corrupted data");
await ExpectAsync<InvalidDataException>(() => VerifySample("ab"u8.ToArray(), abcHash), "Truncated data");
await ExpectAsync<InvalidDataException>(() => VerifySample("abc"u8.ToArray(), abcHash[..63]), "Malformed digest");
await ExpectAsync<OperationCanceledException>(() => VerifySample("abc"u8.ToArray(), abcHash, new CancellationToken(true)),
    "Cancellation during verification");

string cache = Path.Combine(AppContext.BaseDirectory, "tests", Path.GetRandomFileName());
await ExpectAsync<InvalidDataException>(() => DriverPackage.OpenAsync(cache, _ => { }, default, new Response([0, 1])),
    "Reject truncated HTTP response");
Check(!Directory.EnumerateFiles(cache).Any(), "Delete partial downloads");
using (var stop = new CancellationTokenSource())
{
    await ExpectAsync<OperationCanceledException>(() =>
        DriverPackage.OpenAsync(cache, _ => stop.Cancel(), stop.Token, new Response(new byte[327680])), "Cancel download");
}
Check(!Directory.EnumerateFiles(cache).Any(), "Remove cancelled downloads");
if (args.Length > 0)
{
    string source = args.Single();
    string path = Path.Combine(cache, "USBip-0.9.8.1-x64.exe");
    File.WriteAllText(path, "invalid cache");
    int percent = 0;
    using (FileStream file = await DriverPackage.OpenAsync(cache, p => percent = p, default,
        source == "--download" ? null : new Response(await File.ReadAllBytesAsync(source))))
    {
        Check(percent == 100 && file.Name == path, "Replace a corrupt cached installer");
        Check(file.Length == SetupPlan.DriverSize, "Downloaded installer size differs from the pin");
        file.Position = 0;
        await SetupPlan.VerifyAsync(file, SetupPlan.DriverSha256, CancellationToken.None);
        checks++;
        Console.WriteLine($"Driver file verified ({file.Length} bytes, SHA-256 {SetupPlan.DriverSha256})");
    }
    using (FileStream cached = await DriverPackage.OpenAsync(cache, _ => { }, default, new Response([])))
    {
        Check(cached.Length == SetupPlan.DriverSize, "Reuse a verified cache offline");
    }
    File.Delete(path);
}
Directory.Delete(cache);
Console.WriteLine($"Setup: {checks} checks passed");

internal sealed class Response(byte[] bytes) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(bytes) });
}
