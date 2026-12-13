# Build only. No service commands, driver setup or MSI execution.
[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [string]$Wix = 'wix',
    [string]$Source,
    [string]$Output = (Join-Path $PSScriptRoot '..\..\.build\portable-service\WPods-Portable-Support.msi')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$outputFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($outputFile) -ne '.msi') { throw 'Output must be an .msi file' }
$build = Join-Path $root ('.build\portable-service\' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$publish = Join-Path $build 'service'
$msi = Join-Path $build 'WPods-Portable-Support.msi'
$version = '0.4.5'
$runtime = '10.0.15'
$dotnetPath = (Get-Command $DotNet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$wixPath = (Get-Command $Wix -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$flags = @(
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $publish,
    '-p:PortableSupport=true', '-p:UseSharedCompilation=false', '-p:DebugType=None',
    "-p:Version=$version", "-p:RuntimeFrameworkVersion=$runtime"
)
if ($Source) {
    $flags += @('--source', (Resolve-Path -LiteralPath $Source).Path, '-p:NuGetAudit=false')
}
Push-Location $root
try {
    & $dotnetPath publish src\WPods.Service\WPods.Service.csproj @flags
    if ($LASTEXITCODE) { throw "Service publish failed ($LASTEXITCODE)" }
    $exe = Get-Item -LiteralPath "$publish\WPods.Service.exe"
    if ($exe.VersionInfo.FileVersion -ne "$version.0" -or (Get-ChildItem $publish -Filter '*.dll' -Recurse)) {
        throw 'Expected a self-contained, single executable of the matching version'
    }
    $assets = Get-Content -LiteralPath src\WPods.Service\obj\project.assets.json -Raw | ConvertFrom-Json
    $packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    $runtimeRoot = Join-Path $packages "microsoft.netcore.app.runtime.win-x64\$runtime"
    & $wixPath build "$PSScriptRoot\Support.wxs" -arch x64 -d "Version=$version" -d "Publish=$publish" `
        -d "Root=$root" -d "Runtime=$runtimeRoot" -intermediatefolder "$build\wix" -pdbtype none -out $msi
    if ($LASTEXITCODE) { throw "WiX build failed ($LASTEXITCODE)" }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outputFile) | Out-Null
    Copy-Item -LiteralPath $msi -Destination $outputFile -Force
    Get-FileHash -LiteralPath $outputFile -Algorithm SHA256
} finally {
    Pop-Location
}
