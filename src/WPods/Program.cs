using WPods.Audio;
using WPods.Core;
using WPods.Nearby;
using WPods.Ui;

namespace WPods;

internal static class Program
{
    /// <summary>A second instance asked this one to show itself. Fires on a thread-pool thread.</summary>
    public static event Action? ActivationRequested;

    /// <summary>Set before exit to start a fresh instance once this one has let go of the single-instance name.</summary>
    public static bool RelaunchOnExit { get; set; }

    [STAThread]
    private static void Main(string[] args)
    {
        bool startup = false;
        foreach (string arg in args)
        {
            if (arg.Equals("--register-startup", StringComparison.OrdinalIgnoreCase))
            {
                // Setup's "Start WPods when I sign in": register and exit at once, no UI.
                StartupRegistration.SetEnabled(true);
                return;
            }
            if (arg.Equals("--startup", StringComparison.OrdinalIgnoreCase))
            {
                startup = true;
            }
        }

        string instanceName = AppPaths.Portable ? @"Local\WPods.Portable" : @"Local\WPods";
        using var instance = new Mutex(initiallyOwned: true, instanceName, out bool firstInstance);
        using var activation = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Activate");
        if (!firstInstance)
        {
            NativeUi.AllowSetForegroundWindow(-1);
            activation.Set();
            return;
        }
        RegisteredWaitHandle activationWait = ThreadPool.RegisterWaitForSingleObject(
            activation, static (_, _) => OnActivationRequested(), null, Timeout.Infinite, executeOnlyOnce: false);

        Log.Info("app", $"start WPods {Application.ProductVersion} on Windows {Environment.OSVersion.Version} args=[{string.Join(' ', args)}] pid={Environment.ProcessId}");
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => Log.Flush();
        TaskScheduler.UnobservedTaskException += static (_, e) => Log.Error("app", "unobserved task exception", e.Exception);
        Application.ThreadException += OnThreadException;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        TrayMenu.AllowDarkMode();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (AppPaths.Portable)
        {
            try
            {
                AppPaths.PrepareData();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                MessageBox.Show(AppPaths.Localized(
                    "설정을 저장할 수 없습니다. ZIP 전체를 쓰기 가능한 폴더에 풀고 다시 실행하세요.",
                    "Cannot save settings. Extract the entire ZIP into a writable folder and try again.")
                    + "\n\n" + e.Message, "WPods Portable", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            string[] required = ["web/index.html", "web/main.js", "web/app.css", "WebView2Loader.dll",
                "wpods_native.dll", "locales/en-US.json", "avcodec-61.dll", "onnxruntime.dll", "models/nsnet2_48k.onnx"];
            if (required.Any(file => !File.Exists(Path.Combine(AppPaths.App, file))))
            {
                MessageBox.Show(AppPaths.Localized("필수 파일이 없습니다. ZIP 전체를 다시 풀어 주세요.",
                    "Missing files. Extract the entire ZIP again."), "WPods Portable", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            AppPaths.ConfigurePortable(DriverSetup.Initialize(args, startup));
            Log.Info("app", $"portable: standalone={AppPaths.Standalone}");
        }

        if (Localization.Load(Path.Combine(AppPaths.App, "locales")) is not { } locales)
        {
            Log.Error("app", "no locales found");
            Log.Flush();
            MessageBox.Show("No locales found", "WPods", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Log.Info("app", $"locales loaded: {string.Join(',', locales.Files.Keys)}");

        var settings = new SettingsStore();
        var connections = new ConnectionManager(settings);
        var mic = new MicPipeline(connections);
        var keepAlive = new LowLatencyKeepAlive(connections);
        var ducker = new ConversationDucker(connections, mic);
        var mixer = new Mixer(connections, mic);
        _ = new EarPause(connections);
        var nearby = new NearbyService(connections);
        // Opening the case releases a pair the user disconnected while Windows still has its link up.
        nearby.CaseOpened += connections.OnCaseOpened;
        var app = new TrayApp(settings, connections, nearby, mic, keepAlive, ducker, mixer, locales, startHidden: startup);
        using var defaultOutput = new DefaultOutputWatcher(connections);
        connections.Start();
        nearby.Start();
        Application.Run(app);

        activationWait.Unregister(null);
        Log.Info("app", "exit");
        Log.Flush();
        if (RelaunchOnExit && Environment.ProcessPath is { } exe)
        {
            // The next instance must be able to create the name, so close it before starting it.
            instance.ReleaseMutex();
            instance.Dispose();
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log.Error("app", "could not reopen WPods", e);
                Log.Flush();
            }
        }
    }

    private static void OnActivationRequested()
    {
        Log.Info("app", "second instance asked to show the window");
        ActivationRequested?.Invoke();
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Error("app", $"unhandled exception (terminating={e.IsTerminating})", e.ExceptionObject as Exception);
        Log.Flush();
    }

    // Subscribing replaces WinForms' default handling, so this logs and then does what the default does: the
    // standard exception dialog, and Abort ends the process.
    private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
    {
        Log.Error("app", "UI thread exception", e.Exception);
        Log.Flush();
        if (!SystemInformation.UserInteractive)
        {
            return;
        }
        using var dialog = new ThreadExceptionDialog(e.Exception);
        if (dialog.ShowDialog() == DialogResult.Abort)
        {
            Environment.Exit(0);
        }
    }
}
