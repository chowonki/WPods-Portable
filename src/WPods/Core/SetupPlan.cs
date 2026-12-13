using System.Security.Cryptography;

namespace WPods.Core;

/// <summary>No device or process access. Only install missing pieces, never replace an existing service.</summary>
internal readonly record struct SetupPlan(bool DriverPresent, bool ServicePresent, bool RestartPending, bool ClientBusy)
{
    internal bool CanInstall => !ClientBusy && !RestartPending && (!DriverPresent || !ServicePresent);
    internal bool ShouldStart(bool attempted, bool manual) => CanInstall && (!attempted || manual);
    internal bool FullMode(bool running, bool compatible) =>
        DriverPresent && ServicePresent && !RestartPending && !ClientBusy && running && compatible;

    internal const string DriverUrl = "https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe";
    internal const string DriverSha256 = "38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A";
    internal const long DriverSize = 26_083_632;
    internal const string DriverArgs = "/SILENT /NORESTART /RESTARTEXITCODE=3010 /TYPE=compact /MERGETASKS=\"!desktopicon\"";
    internal static bool Successful(int exitCode) => exitCode is 0 or 3010;

    internal static async Task VerifyAsync(Stream stream, string expected, CancellationToken token)
    {
        if (expected.Length != 64 || !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, token)
            .ConfigureAwait(false)), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("SHA-256 verification failed.");
        }
    }

    // Runs under a visible progress dialog. Only proceed when the driver is present after its setup.
    internal async Task InstallAsync(Func<Task> driver, Func<Task> service, Func<SetupPlan> probe)
    {
        if (!CanInstall)
        {
            return;
        }
        if (!DriverPresent)
        {
            await driver();
        }
        SetupPlan current = probe();
        if (!current.DriverPresent)
        {
            throw new InvalidOperationException("USBip driver installation could not be confirmed.");
        }
        if (!ServicePresent && !current.ServicePresent && !current.ClientBusy)
        {
            await service();
        }
        if (!probe().ServicePresent)
        {
            throw new InvalidOperationException("WPodsService installation could not be confirmed.");
        }
    }
}
