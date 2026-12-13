namespace WPods.Core;

internal static class DriverPackage
{
    internal static async Task<FileStream> OpenAsync(string cache, Action<int> progress, CancellationToken token, HttpMessageHandler? handler = null)
    {
        string folder = Directory.CreateDirectory(cache).FullName;
        string path = Path.Combine(folder, "USBip-0.9.8.1-x64.exe");
        if (!File.Exists(path) || !await IsValidAsync(path, token))
        {
            using var http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromMinutes(5) };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WPods-Portable/0.4.5");
            using var response = await http.GetAsync(SetupPlan.DriverUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token);
            string part = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                await using (var dest = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[] buffer = new byte[81920];
                    int n;
                    while ((n = await source.ReadAsync(buffer, timeout.Token)) != 0)
                    {
                        if (dest.Length + n > SetupPlan.DriverSize)
                        {
                            throw new InvalidDataException("Unexpected installer size.");
                        }
                        await dest.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
                        progress((int)(100 * dest.Length / SetupPlan.DriverSize));
                    }
                }
                if (!await IsValidAsync(part, token))
                {
                    throw new InvalidDataException("USBip SHA-256 verification failed.");
                }
                File.Move(part, path, overwrite: true);
            }
            finally
            {
                File.Delete(part);
            }
        }
        // Keep the verified setup open read-only until the installer exits.
        FileStream held = File.OpenRead(path);
        try
        {
            await SetupPlan.VerifyAsync(held, SetupPlan.DriverSha256, token);
            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    private static async Task<bool> IsValidAsync(string path, CancellationToken token)
    {
        using FileStream file = File.OpenRead(path);
        if (file.Length != SetupPlan.DriverSize)
        {
            return false;
        }
        try
        {
            await SetupPlan.VerifyAsync(file, SetupPlan.DriverSha256, token);
            return true;
        }
        catch (InvalidDataException) { return false; }
    }
}
