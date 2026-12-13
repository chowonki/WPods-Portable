# Use the unmodified codecs and models shipped in the official WPods 0.4.5 release.
# Setup is only an input archive. No installer, service or driver is executed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][string]$App
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. "$PSScriptRoot\common.ps1"

foreach ($path in $Stage, $App) {
    if ($path -notmatch '^(?:[A-Za-z]:[\\/]|\\\\)') {
        throw "Expected an absolute Windows path, got $path"
    }
}
$deps = [IO.Path]::GetFullPath("$PSScriptRoot\..\.build\portable-deps")
$setup = Join-Path $deps 'WPods-Setup.exe'
$archive = Join-Path $deps 'innounp.zip'
Get-Pinned 'https://github.com/FPNDev/wpods/releases/download/v0.4.5/WPods-Setup.exe' $setup '88D49A2560449C59DA99F599D07225C592C459AE942E0000F6F6C282945F4E7A'
Get-Pinned 'https://github.com/jrathlev/InnoUnpacker-Windows-GUI/releases/download/ui_2_2_14/innounp-2.zip' $archive '078DDB005AA17E669F0B5545980BFF92200F7401418174172DCA0D75F9E5D8F0'

# Never reuse an extracted binary or accidentally copy the upstream app/helper over the portable build.
$tool = Join-Path $Stage 'audio-tool'
$assets = Join-Path $Stage 'audio-assets'
New-Item -ItemType Directory -Path $tool, $assets | Out-Null
Expand-Archive -LiteralPath $archive -DestinationPath $tool
$audio = @(
    'avcodec-61.dll', 'avutil-59.dll', 'swresample-5.dll', 'rnnoise.dll',
    'webrtc_apm.dll', 'deepfilter.dll', 'DeepFilterNet3_onnx.tar.gz', 'onnxruntime.dll'
)
$models = @(
    'dpdfnet2_48khz_hr', 'dpdfnet8_48khz_hr', 'fastenhancer48k_t', 'fastenhancer48k_b',
    'fastenhancer48k_s', 'fastenhancer48k_m', 'fastenhancer48k_l', 'fevd_gtcrn_spec',
    'gtcrn_simple', 'nsnet2_48k'
) | ForEach-Object { "models\$_.onnx" }
$notices = 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'dotnet-THIRD-PARTY-NOTICES.txt'
$files = $audio + $models + $notices
$masks = $files | ForEach-Object { "{app}\$_" }
& "$tool\innounp.exe" -x -b -q -h -o "-d$assets" $setup @masks
if ($LASTEXITCODE) {
    throw "Audio extraction failed (innounp exit code $LASTEXITCODE)"
}
$source = Join-Path $assets '{app}'
foreach ($name in $files) {
    if ((Get-Item -LiteralPath "$source\$name").Length -le 0) {
        throw "Empty release file: $name"
    }
}

New-Item -ItemType Directory -Force -Path "$App\models", "$App\licenses" | Out-Null
foreach ($name in $audio + $models) {
    Copy-Item -LiteralPath "$source\$name" -Destination "$App\$name"
}
foreach ($name in 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path -LiteralPath "$App\$name")) {
        Copy-Item -LiteralPath "$source\$name" -Destination "$App\$name"
    }
}
Copy-Item -LiteralPath "$source\dotnet-THIRD-PARTY-NOTICES.txt" -Destination "$App\licenses\service-THIRD-PARTY-NOTICES.txt"
Write-Host "Copied $($audio.Count) audio assets and $($models.Count) ONNX models from WPods 0.4.5"
