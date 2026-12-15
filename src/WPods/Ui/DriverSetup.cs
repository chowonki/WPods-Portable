using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using WPods.Core;
using static WPods.Core.AppPaths;

namespace WPods.Ui;

/// <summary>Only Windows' driver installer and MSI request elevation. The portable UI stays unelevated.</summary>
internal static class DriverSetup
{
    private static readonly string Support = Path.Combine(AppPaths.App, "Setup", "WPods-Portable-Support.msi");
    private static readonly string SupportHash = typeof(DriverSetup).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(m => m.Key == "SupportSha256")?.Value ?? "";
    private static string Marker => Path.Combine(AppPaths.Data, "Setup",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName)))[..20] + ".attempted");
    private static bool _busy;
    private static bool _disabled;
    public static bool CanRetry => !_disabled && !_busy && Probe().CanInstall;

    private static bool Registered(string name)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        return key is not null;
    }

    private static SetupPlan Probe()
    {
        try
        {
            bool client = Mutex.TryOpenExisting(@"Local\WPods", out Mutex? installed);
            installed?.Dispose();
            string usbip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");
            bool driver = File.Exists(usbip) && Registered("usbip2_ude") && Registered("usbip2_filter");
            bool service = Registered("WPodsService");
            return new SetupPlan(driver, service, service && ServiceStatus.WaitsForRestart(), client);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn("setup", "cannot query Windows services: " + e.Message);
            return new SetupPlan(false, false, false, true);
        }
    }

    private static bool CompatibleService()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WPodsService");
        string exe = (key?.GetValue("ImagePath") as string ?? "").Trim().Trim('"');
        string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!(exe.Equals(Path.Combine(root, "WPods Portable Support", "WPods.Service.exe"), StringComparison.OrdinalIgnoreCase)
            || exe.Equals(Path.Combine(root, "WPods", "WPods.Service.exe"), StringComparison.OrdinalIgnoreCase)) || !File.Exists(exe))
        {
            return false;
        }
        FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
        return (v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) == (0, 4, 5);
    }

    internal static bool Initialize(string[] args, bool startup)
    {
        _disabled = args.Contains("--standalone", StringComparer.OrdinalIgnoreCase)
            || File.Exists(Path.Combine(AppPaths.Data, "standalone.flag"));
        if (_disabled)
        {
            return false;
        }
        try
        {
            SetupPlan plan = Probe();
            Log.Info("setup", $"driver={plan.DriverPresent}, service={plan.ServicePresent}, restart={plan.RestartPending}, busy={plan.ClientBusy}");
            if (!startup && plan.ShouldStart(File.Exists(Marker), args.Contains("--setup", StringComparer.OrdinalIgnoreCase)))
            {
                Run(null);
                // A newly installed service starts with Windows once USBip's driver is ready.
                return false;
            }
            if (plan.RestartPending && !startup)
            {
                RestartNotice(null);
            }
            if (!plan.ServicePresent || !plan.DriverPresent || plan.ClientBusy || plan.RestartPending)
            {
                return false;
            }
            return plan.FullMode(ServicePipes.IsRunning(), CompatibleService());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or Win32Exception)
        {
            Log.Warn("setup", "service detection failed: " + e.Message);
            return false;
        }
    }

    /// <summary>Writes the flag that keeps later launches in basic mode. The service and driver stay installed.</summary>
    internal static bool DisableFullMode(IWin32Window? owner)
    {
        try
        {
            File.WriteAllBytes(Path.Combine(AppPaths.Data, "standalone.flag"), []);
            Log.Info("setup", "basic mode chosen: standalone.flag written");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("setup", "could not write standalone.flag", e);
            MessageBox.Show(owner, e.Message, "WPods Portable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private static void RestartNotice(IWin32Window? owner) =>
        MessageBox.Show(owner, Localized(
            "전체 기능을 사용하려면 작업을 저장한 뒤 Windows를 다시 시작하고 WPods.exe를 여세요. 지금은 기본 모드로 실행됩니다.",
            "Save your work and restart Windows, then reopen WPods.exe for full features. Basic mode is available now."),
            "WPods Portable", MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Run(Form? parent)
    {
        if (!CanRetry)
        {
            return;
        }
        _busy = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Marker)!);
            File.WriteAllText(Marker, DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            using var dialog = new SetupProgress(Probe());
            if (dialog.ShowDialog(parent) == DialogResult.OK)
            {
                RestartNotice(parent);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("setup", "could not start setup", e);
            MessageBox.Show(parent, e.Message, "WPods Portable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
        }
    }

    private sealed class SetupProgress : Form
    {
        private readonly CancellationTokenSource _cancel = new();
        private readonly Label _step = new() { AutoSize = false, AutoEllipsis = true, Bounds = new Rectangle(24, 70, 430, 44) };
        private readonly ProgressBar _bar = new() { Bounds = new Rectangle(24, 121, 432, 9), Style = ProgressBarStyle.Marquee };
        private readonly Button _skip = new() { Text = Localized("기본 모드 사용", "Use basic mode"), Bounds = new Rectangle(303, 220, 153, 36) };
        private bool _finished;

        public SetupProgress(SetupPlan plan)
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            Text = "WPods Portable";
            Font = SystemFonts.MessageBoxFont;
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(480, 276);
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            Controls.Add(new Label
            {
                Text = Localized("AirPods 전체 기능 준비", "Preparing full AirPods support"),
                Font = new Font(Font.FontFamily, 14, FontStyle.Bold), Bounds = new Rectangle(22, 22, 436, 38),
            });
            Controls.AddRange([_step, _bar, _skip, new Label
            {
                Text = Localized("관리자 승인이 필요합니다. 설치 중 다른 USB 및 Bluetooth 기기가 잠시 끊길 수 있습니다. PC가 자동으로 다시 시작되지는 않습니다.",
                    "Windows will ask for administrator approval. USB and Bluetooth devices may disconnect briefly. Your PC will not restart automatically."),
                Bounds = new Rectangle(24, 150, 432, 66), ForeColor = SystemColors.GrayText,
            }]);
            ResumeLayout(false);
            _skip.Click += (_, _) => _cancel.Cancel();
            FormClosing += (_, e) =>
            {
                if (!_finished && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    if (_skip.Enabled) { _cancel.Cancel(); }
                }
            };
            Shown += async (_, _) => await StartAsync(plan);
        }

        private async Task StartAsync(SetupPlan plan)
        {
            bool success = false;
            try
            {
                _step.Text = Localized("설치 파일 확인 중", "Checking setup files");
                using FileStream? package = plan.ServicePresent ? null : File.OpenRead(Support);
                if (package is not null)
                {
                    await SetupPlan.VerifyAsync(package, SupportHash, _cancel.Token);
                }
                var notice = Task.Delay(TimeSpan.FromSeconds(5), _cancel.Token);
                if (!plan.DriverPresent)
                {
                    _step.Text = Localized("USBip 드라이버 확인 및 다운로드 중", "Checking and downloading USBip");
                }
                using FileStream? driver = plan.DriverPresent ? null : await DriverPackage.OpenAsync(
                    Path.Combine(AppPaths.Data, "Downloads"), percent =>
                    {
                        _bar.Style = ProgressBarStyle.Continuous;
                        _bar.Value = percent;
                        _step.Text = Localized("USBip 드라이버 다운로드 중", "Downloading USBip driver") + $"   {percent}%";
                    }, _cancel.Token);
                string names = plan.DriverPresent ? "WPods Portable Support"
                    : plan.ServicePresent ? "USBip 0.9.8.1" : "USBip 0.9.8.1 + WPods Portable Support";
                _step.Text = names + Localized(" 자동 설치를 시작합니다.", " setup will start automatically.");
                await notice;
                _cancel.Token.ThrowIfCancellationRequested();
                _skip.Enabled = false;
                _bar.Style = ProgressBarStyle.Marquee;
                await plan.InstallAsync(
                    () => InstallAsync(driver!.Name, SetupPlan.DriverArgs, "USBip 0.9.8.1"),
                    () => InstallAsync(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                        $"/i \"{package!.Name}\" /passive /norestart", "WPods Portable Support"), Probe);
                success = true;
            }
            catch (Exception e) when (_cancel.IsCancellationRequested || e is Win32Exception { NativeErrorCode: 1223 } or OperationCanceledException and not TaskCanceledException)
            {
                Log.Info("setup", "setup cancelled, using basic mode");
            }
            catch (Exception e)
            {
                Log.Error("setup", "installation failed", e);
                MessageBox.Show(this, Localized(
                    "설치를 완료하지 못해 기본 모드로 엽니다. 홈 화면에서 설치를 다시 시도할 수 있습니다.",
                    "Setup could not finish. Opening in basic mode. You can retry from Home.") + "\n\n" + e.Message,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _finished = true;
                _cancel.Dispose();
                DialogResult = success ? DialogResult.OK : DialogResult.Cancel;
            }
        }

        private async Task InstallAsync(string file, string args, string label)
        {
            _step.Text = label + Localized(" 설치 중", " installation in progress");
            Log.Info("setup", "starting " + label);
            await Task.Yield();
            using Process process = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory,
            }) ?? throw new InvalidOperationException("Could not launch " + label);
            await process.WaitForExitAsync();
            Log.Info("setup", $"{label} exit={process.ExitCode}");
            if (process.ExitCode is 1602 or 2)
            {
                throw new OperationCanceledException();
            }
            if (!SetupPlan.Successful(process.ExitCode))
            {
                throw new InvalidOperationException($"{label} ({process.ExitCode})");
            }
        }
    }
}
