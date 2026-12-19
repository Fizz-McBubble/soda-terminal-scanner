[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeArchive,
    [Parameter(Mandatory)][string]$VCRuntimeArchive,
    [Parameter(Mandatory)][string]$BuildRoot,
    [Parameter(Mandatory)][string]$RejectedBuildRoot,
    [Parameter(Mandatory)][string]$OutputRoot
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../build-identity.ps1')
if ([IO.Path]::GetPathRoot([IO.Path]::GetFullPath($OutputRoot)) -cne 'F:\' -or (Test-Path -LiteralPath $OutputRoot)) { throw 'fresh_f_test_root_required' }
[IO.Directory]::CreateDirectory($OutputRoot) | Out-Null
$source = Join-Path $PSScriptRoot '..'
$checks = [Collections.Generic.List[string]]::new()
function Test([string]$Name, [scriptblock]$Action) { & $Action; $checks.Add($Name); Write-Output "PASS $Name" }
# The published catalogs predate Git's LF checkout rule. Ignore only CRLF
# representation; keep every UTF-8 character, including any leading BOM.
function HistoricalCatalogSha256([string]$Path) {
    $encoding = [Text.UTF8Encoding]::new($false, $true)
    $canonical = $encoding.GetString([IO.File]::ReadAllBytes($Path)).Replace(([string][char]13 + [char]10), [string][char]10)
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($encoding.GetBytes($canonical))).ToLowerInvariant()
}
function Refuses([scriptblock]$Action, [string]$Prefix) {
    $refused = $false
    try { & $Action } catch { if (-not $_.Exception.Message.StartsWith($Prefix)) { throw }; $refused = $true }
    if (-not $refused) { throw 'expected_identity_rejection' }
}
try {
    $versionMatch = [regex]::Match((Get-Content -LiteralPath (Join-Path $source 'src/Soda.Scanner.Core/ScannerConstants.cs') -Raw), 'DisplayVersion = "([^"]+)"')
    $version = $versionMatch.Groups[1].Value
    Test 'source versions align' { Assert-InstallerSourceVersion (Join-Path $source 'Directory.Build.props') $version }
    Test 'new owned product versions enforce decimal carry while major can grow' {
        $props = Join-Path $OutputRoot 'decimal-version.props'
        foreach ($invalid in @('1.2.10', '1.10.0', '01.2.5', '1.2.5+candidate', '1.2')) {
            Refuses { Assert-InstallerSourceVersion (Join-Path $source 'Directory.Build.props') $invalid } 'installer_decimal_version_invalid'
        }
        [IO.File]::WriteAllText($props, '<Project><PropertyGroup><Version>10.0.0</Version><AssemblyVersion>10.0.0.0</AssemblyVersion><FileVersion>10.0.0.0</FileVersion></PropertyGroup></Project>')
        Assert-InstallerSourceVersion $props '10.0.0'
    }
    Test 'delivered 124 catalog keeps the exact UTF-8 content and remains distinct from 123' {
        $history = Join-Path $source 'src/Soda.Scanner.Core/runtime-files-1.2.4.json'
        if ((HistoricalCatalogSha256 $history) -cne '57c1c3c2b859c1e2123841027429be232da5d10e6be3864726f9c5ecf3a7913f') { throw '124_catalog_not_byte_exact' }
        if ((HistoricalCatalogSha256 (Join-Path $source 'src/Soda.Scanner.Core/runtime-files-1.2.3.json')) -cne '3a3c8f63b6f3e8e92ae71aa638eac2cf71c9098ab228987c60a5a630ca71c6cc') { throw '123_catalog_not_byte_exact' }
    }
    Test 'delivered 125 catalog keeps the exact UTF-8 content' {
        $history = Join-Path $source 'src/Soda.Scanner.Core/runtime-files-1.2.5.json'
        if ((HistoricalCatalogSha256 $history) -cne '851ae4a4ce813ac3e7f807d958e4136b8d321f0f411a0e9722489eb801b7a460') { throw '125_catalog_not_byte_exact' }
    }
    Test 'stale capture revision is rejected even with matching product version' {
        $coreSource = Join-Path $source '../zzz-scanner-next/Program.cs'
        Refuses { Assert-ScannerCaptureIdentity $coreSource 'ZZZ-Scanner.Next-1.0.49-soda-r47' } 'installer_scanner_capture_mismatch'
    }
    Test 'real current inner and stub align' {
        Assert-InstallerFileVersion (Join-Path $BuildRoot 'Soda-Scanner-Setup-inner.exe') $version
        Assert-InstallerFileVersion (Join-Path $BuildRoot 'Soda-Scanner-Uninstall.exe') $version
    }
    Test 'first mixed build inner and stub are rejected' {
        Refuses { Assert-InstallerFileVersion (Join-Path $RejectedBuildRoot 'Soda-Scanner-Setup-inner.exe') $version } 'installer_file_version_mismatch'
        Refuses { Assert-InstallerFileVersion (Join-Path $RejectedBuildRoot 'Soda-Scanner-Uninstall.exe') $version } 'installer_file_version_mismatch'
    }
    Test 'stale source props are rejected' {
        $oldProps = Join-Path $OutputRoot 'stale.props'
        [IO.File]::WriteAllText($oldProps, '<Project><PropertyGroup><Version>1.2.3</Version><AssemblyVersion>1.2.3.0</AssemblyVersion><FileVersion>1.2.3.0</FileVersion></PropertyGroup></Project>')
        Refuses { Assert-InstallerSourceVersion $oldProps $version } 'installer_source_version_mismatch'
    }
    $catalog = Get-Content -LiteralPath (Join-Path $source 'src/Soda.Scanner.Core/runtime-files.json') -Raw | ConvertFrom-Json
    $runtimeVersion = [regex]::Match((Get-Content -LiteralPath (Join-Path $source 'src/Soda.Scanner.Core/ScannerConstants.cs') -Raw), 'LockedRuntimeVersion = "([^"]+)"').Groups[1].Value
    $actual = Read-InstallerPayloadCatalog $RuntimeArchive $VCRuntimeArchive $runtimeVersion
    Test 'real runtime and supplement exactly match current catalog' { Assert-InstallerCatalog (Join-Path $source 'src/Soda.Scanner.Core/runtime-files.json') $actual }
    Test 'real 123 catalog cannot masquerade as current payload' {
        Refuses { Assert-InstallerCatalog (Join-Path $source 'src/Soda.Scanner.Core/runtime-files-1.2.3.json') $actual } 'installer_catalog_file_mismatch'
    }
    Test 'wrong runtime version is rejected' { Refuses { Read-InstallerPayloadCatalog $RuntimeArchive $VCRuntimeArchive 'wrong-version' } 'installer_runtime_descriptor_mismatch' }
    Test 'size hash duplicate and missing file mismatches are rejected' {
        $path = Join-Path $OutputRoot 'invalid-catalog.json'
        foreach ($kind in @('size','hash','duplicate','missing')) {
            $changed = $catalog | ConvertTo-Json -Depth 5 | ConvertFrom-Json
            switch ($kind) {
                size { $changed[0].size++ }
                hash { $changed[0].sha256 = '0' * 64 }
                duplicate { $changed = @($changed) + @($changed[0]) }
                missing { $changed = @($changed | Select-Object -Skip 1) }
            }
            [IO.File]::WriteAllText($path, ($changed | ConvertTo-Json -Depth 5))
            Refuses { Assert-InstallerCatalog $path $actual } 'installer_catalog_'
        }
    }
    $report = @{exitCode=0;checks=@($checks);registryWrites=0;helperStarted=$false;actualInstall=$false;uac=$false}
} catch {
    $report = @{exitCode=1;checks=@($checks);error=$_.Exception.ToString()}
    throw
} finally {
    [IO.File]::WriteAllText((Join-Path $OutputRoot 'build-identity.json'), ($report | ConvertTo-Json -Depth 5))
}
