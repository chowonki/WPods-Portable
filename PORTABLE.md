# WPods Portable 0.4.5-portable.4

Unofficial Windows x64 build based on [FPNDev/wpods](https://github.com/FPNDev/wpods) commit
30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef. Modified on 2026-12-13 and 2026-12-15.
The original project description and credits are in the [upstream README](README.upstream.md).
See the [Korean user guide](docs/PORTABLE-KO.txt) for setup and removal.

## Run

Extract the entire archive to a writable local folder. Keep WPods.exe, App and Data
together. All application assets, languages, codecs, the support MSI and local
noise suppression models are in App. Settings, logs, WebView2 profile, downloaded
driver and setup attempt markers are under Data. The .NET runtime is bundled.
The UI requires Edge WebView2. An optional fixed version x64 runtime can be put
in App/WebView2Runtime with msedgewebview2.exe directly inside.

Close the installed tray app before starting. On the first interactive launch for
a PC name and Data directory the app checks the USBip client, the UDE and filter
drivers and the WPods service. If needed, it downloads the upstream
[USBip 0.9.8.1 x64 installer](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1)
and verifies the length and SHA-256 against the pin in Core/SetupPlan.cs.
An existing verified Data/Downloads/USBip-0.9.8.1-x64.exe works offline.
The support-only MSI is included in App/Setup. Its expected SHA-256 is embedded
in WPods.exe at publish time. Setup skips existing components and offers a basic
mode option before it requests elevation. Administrator approval may be required
twice. USB and Bluetooth devices may disconnect temporarily. There is no forced
reboot. After installation, restart Windows and reopen WPods.exe for full mode.

Use Home to retry after a cancellation or error, or completely quit then launch
with --setup. To bypass setup and service detection, start with --standalone
or create Data/standalone.flag. A compatible running service from WPods Portable
Support or the default WPods 0.4.5 installation is detected automatically.
The portable client skips startup registration, install-edition updates and
automatic disabling of the Hands-Free profile. The support service has no updater.
Availability of device features depends on Bluetooth hardware and AirPods model.

Only the GUI and its data travel with the folder. The service and drivers are
system-wide. Windows starts the support service at boot. It manages the USB
Bluetooth adapter and can restore the original driver on removal. To uninstall,
exit the tray app, remove WPods Portable Support via Windows Installed Apps and
then remove USBip if no other programs need it. Restart Windows. An existing
installation of WPods retains its own uninstall path.

## Microphone test

Choose Microphone test from Home and select an active Windows input. In full
mode the WPods virtual microphone is preferred when available. Testing this
endpoint records the audio that other Windows applications receive. Record
starts a single WASAPI capture stream. Press Stop or wait up to ten seconds.
Check the live and maximum levels in dBFS. Play sends the clip to the current
default Windows multimedia output. No loopback or live monitoring is used by
the test. Only status, timing and level data are sent to the WebView.

The recording is kept in memory only. Clear it with the trash button. Recording
again, changing the input, leaving the page, minimizing or closing the window
also clears it. Use Settings to grant desktop microphone access if needed.

## Build

Use 64-bit Windows with PowerShell 7, .NET SDK 10.0.402 (global.json), MSVC x64,
the C++/WinRT headers in Windows SDK 10.0.28000.0 or 10.0.26100.0, Node.js/npm
and WiX Toolset 5.0.2 available on PATH. From the source root run

~~~powershell
./build-portable.ps1
~~~

The script builds the client, helper and support MSI in separate staging paths
and produces dist/WPods-0.4.5-portable.4-win-x64.zip. It does not install anything
on the system. The .NET 10.0.15 runtimes are part of the two self-contained builds.
native/portable-audio.ps1 extracts the unmodified codecs, models and notices from
the official WPods v0.4.5 package with innounp. Both archives are pinned by SHA-256.
native/build-helper.ps1 uses the pinned liblc3 source. Internet access is needed
on a clean machine for these inputs and the npm/NuGet dependencies.
The portable executable and custom MSI are unsigned.

## Regression checks

~~~powershell
dotnet run --project tests/Setup -c Release
dotnet run --project tests/Nearby -c Release
dotnet run --project tests/MicTest -c Release
./tests/Conversation/Check-Endpoint.ps1
~~~

To check the live download and offline reuse without running the installer, use
'dotnet run --project tests/Setup -c Release -- --download'. A local installer path
in place of --download runs the same checks using a simulated HTTP response.
Setup tests cover the installer flow, transfer cancellation and invalid file rejection.
MicTest exercises the host with synthetic PCM, including metering, stop, replay,
device loss, cancellation, clearing and zeroing of temporary buffers.
Nearby tests cover case-lid bounce ([#61](https://github.com/FPNDev/wpods/issues/61)),
expiry, model grouping and estimates. The read-only endpoint test checks the guard
against changing unrelated speakers ([#57](https://github.com/FPNDev/wpods/issues/57)).
Actual driver installation, service removal, AAP and microphone behavior require
a separate test PC with supported hardware.
