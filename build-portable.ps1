# Windows x64 portable release. Builds the support MSI without launching it or installing drivers.
[CmdletBinding()]
param(
    [string]$Version = '0.4.5-portable.4',
    [string]$Runtime = '10.0.15',
    [switch]$SkipDependencyInstall,
    [switch]$SkipRestore
)
$ErrorActionPreference = 'Stop'
$shell = (Get-Process -Id $PID).Path
$stage = Join-Path $PSScriptRoot ('.build\portable\' + [guid]::NewGuid().ToString('N').Substring(0,8))
$root = Join-Path $stage 'WPods-Portable'
$app = Join-Path $root 'App'
$dist = Join-Path $PSScriptRoot 'dist'
$zip = Join-Path $dist "WPods-$Version-win-x64.zip"

Push-Location $PSScriptRoot
try {
    # Build a fresh helper, even if the standard build has populated .build before.
    & $shell -NoProfile -File (Join-Path $PSScriptRoot 'native\build-helper.ps1')
    if ($LASTEXITCODE) { throw 'Native build failed' }
    Push-Location ui
    try {
        if (-not $SkipDependencyInstall) {
            npm.cmd ci --ignore-scripts --no-audit --no-fund
            if ($LASTEXITCODE) { throw 'npm ci failed' }
        }
        npm.cmd run build
        if ($LASTEXITCODE) { throw 'TypeScript or web bundle build failed' }
    } finally {
        Pop-Location
    }

    New-Item -ItemType Directory -Path "$app\Setup","$root\Data" -Force | Out-Null
    $support = Join-Path $app 'Setup\WPods-Portable-Support.msi'
    & "$PSScriptRoot\installer\portable\build.ps1" -Output $support
    $supportHash = (Get-FileHash -LiteralPath $support -Algorithm SHA256).Hash
    $flags = @(
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $app,
        '-p:PortableBuild=true', '-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true',
        '-p:UseSharedCompilation=false', "-p:RuntimeFrameworkVersion=$Runtime", "-p:Version=$Version",
        "-p:SupportSha256=$supportHash"
    )
    if ($SkipRestore) { $flags += '--no-restore' }
    dotnet publish src\WPods\WPods.csproj @flags
    if ($LASTEXITCODE) { throw 'dotnet publish failed' }
    Move-Item -LiteralPath "$app\WPods.exe" -Destination "$root\WPods.exe"
    & "$PSScriptRoot\native\portable-audio.ps1" -Stage $stage -App $app
    $assets = Get-Content -LiteralPath src\WPods\obj\project.assets.json -Raw | ConvertFrom-Json
    $packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    $licenses = New-Item -ItemType Directory -Path "$app\licenses" -Force
    Copy-Item -LiteralPath "$packages\microsoft.netcore.app.runtime.win-x64\$Runtime\LICENSE.TXT" -Destination "$licenses\dotnet-LICENSE.txt"
    Copy-Item -LiteralPath "$packages\microsoft.netcore.app.runtime.win-x64\$Runtime\THIRD-PARTY-NOTICES.TXT" -Destination "$licenses\dotnet-THIRD-PARTY-NOTICES.txt"
    Copy-Item -LiteralPath "$packages\microsoft.windowsdesktop.app.runtime.win-x64\$Runtime\LICENSE" -Destination "$licenses\windowsdesktop-LICENSE.txt"
    Copy-Item -LiteralPath docs\PORTABLE-KO.txt -Destination "$app\README-KO.txt"

    # Never zip an old publish folder containing someone's settings, logs or WebView2 profile.
    foreach ($expected in 'wpods_native.dll','WebView2Loader.dll','locales\ko-KR.json','web\main.js','web\index.html','web\app.css',
            'avcodec-61.dll','avutil-59.dll','swresample-5.dll','webrtc_apm.dll','deepfilter.dll','DeepFilterNet3_onnx.tar.gz',
            'rnnoise.dll','onnxruntime.dll','models\nsnet2_48k.onnx','Setup\WPods-Portable-Support.msi') {
        if (-not (Test-Path -LiteralPath "$app\$expected" -PathType Leaf)) { throw "Missing $expected" }
    }
    if (!(Test-Path "$root\WPods.exe" -PathType Leaf) -or (Test-Path "$app\Data") -or
        (Get-ChildItem "$root\Data" -Force) -or (Get-ChildItem $app -Filter *.exe -Recurse) -or
        (Get-ChildItem "$app\models" -Filter *.onnx).Count -ne 10 -or
        (Get-FileHash -LiteralPath $support -Algorithm SHA256).Hash -ne $supportHash) { throw 'Unexpected payload' }
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = Join-Path $stage 'release.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($root, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
    Copy-Item -LiteralPath $archive -Destination $zip -Force
    Get-FileHash $zip -Algorithm SHA256 | Format-List
} finally {
    Pop-Location
}
