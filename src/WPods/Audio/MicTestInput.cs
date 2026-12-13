using System.Runtime.InteropServices;

namespace WPods.Audio;

/// <summary>A single WASAPI capture stream. Open, read and close on the same worker thread.</summary>
internal sealed partial class MicTestInput : IMicTestInput
{
    private nint _capture;

    public MicTestInput(string id)
    {
        int hr = wpn_mic_test_open(id, out _capture);
        Marshal.ThrowExceptionForHR(hr, -1);
        if (_capture == 0)
        {
            throw new InvalidOperationException("Missing input stream.");
        }
    }

    public unsafe int Read(short[] buffer)
    {
        fixed (short* samples = buffer)
        {
            int result = wpn_mic_test_read(_capture, samples, (uint)buffer.Length, 50);
            Marshal.ThrowExceptionForHR(result, -1);
            return result;
        }
    }

    public void Dispose()
    {
        if (_capture != 0)
        {
            wpn_mic_test_close(_capture);
            _capture = 0;
        }
    }

    [LibraryImport("wpods_native.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int wpn_mic_test_open(string id, out nint capture);

    [LibraryImport("wpods_native.dll")]
    private static unsafe partial int wpn_mic_test_read(nint capture, short* samples, uint capacity, uint timeoutMs);

    [LibraryImport("wpods_native.dll")]
    private static partial void wpn_mic_test_close(nint capture);
}
