# Read-only check for #57. Run with 64-bit PowerShell after building the helper.
# To also check a matching pair, set it as default and pass -DefaultPair 0x112233445566 (its Bluetooth address).
param(
    [string]$Helper = "$PSScriptRoot\..\..\.build\native\bin\wpods_native.dll",
    [uint64]$DefaultPair
)
$ErrorActionPreference = 'Stop'
$dll = (Resolve-Path -LiteralPath $Helper).ProviderPath
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class ConversationEndpointTest {
    [DllImport(@"$dll", EntryPoint = "wpn_audio_open_default_volume", ExactSpelling = true)]
    public static extern int Open(ulong address, ref IntPtr volume);
}
"@

# No paired endpoint can belong to the broadcast address. The call must clear
# the output even if a caller has left a non-null value in the slot.
$volume = [IntPtr]1
$result = [ConversationEndpointTest]::Open(0xFFFFFFFFFFFF, [ref]$volume)
if ($volume -ne [IntPtr]::Zero -or $result -ne 0) {
    throw "Expected a mismatch and null volume for an unrelated pair. Result = $result, volume = $volume"
}
Write-Host 'PASS: no volume control for an unrelated pair.'

if ($PSBoundParameters.ContainsKey('DefaultPair')) {
    $result = [ConversationEndpointTest]::Open($DefaultPair, [ref]$volume)
    if ($result -ne 1 -or $volume -eq [IntPtr]::Zero) {
        throw "Expected a volume control for the default pair. Result = $result, volume = $volume"
    }
    [void][Runtime.InteropServices.Marshal]::Release($volume)
    Write-Host 'PASS: opened and released the default pair volume control without changing it.'
}
