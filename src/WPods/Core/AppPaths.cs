using System.Globalization;
using System.Runtime.InteropServices;

namespace WPods.Core;

/// <summary>The portable executable stays portable even when renamed or moved without a marker file.</summary>
internal static class AppPaths
{
#if WPODS_PORTABLE
    public static bool Portable => true;
#else
    public static bool Portable => false;
#endif
    public static bool Standalone { get; private set; } = Portable;
    public static string App { get; } = Portable ? Path.Combine(AppContext.BaseDirectory, "App") : AppContext.BaseDirectory;
    public static string Data { get; } = Portable
        ? Path.Combine(AppContext.BaseDirectory, "Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WPods");

    public static string AudioAssets => App;

    public static string Localized(string korean, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? korean : english;

    // Fail early on read-only media instead of silently losing preferences or opening a blank WebView.
    public static void PrepareData()
    {
        Directory.CreateDirectory(Data);
        using var probe = new FileStream(Path.Combine(Data, Path.GetRandomFileName()), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    public static void ConfigurePortable(bool service)
    {
        Standalone = !service;
        Microsoft.Web.WebView2.Core.CoreWebView2Environment.SetLoaderDllFolderPath(App);
        NativeLibrary.SetDllImportResolver(typeof(AppPaths).Assembly, static (name, assembly, _) =>
            name is "wpods_native.dll" or "avcodec-61" or "avutil-59" or "swresample-5" or "rnnoise" or "deepfilter" or "webrtc_apm" or "onnxruntime"
                ? NativeLibrary.Load(Path.Combine(App, name.EndsWith(".dll", StringComparison.Ordinal) ? name : name + ".dll"), assembly,
                    DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32)
                : 0);
    }
}
