<#
.SYNOPSIS
    Publishes MAL+ for Windows desktop (unpackaged Release) to a folder.

.DESCRIPTION
    Builds the Release unpackaged distribution (WindowsPackageType=None,
    no MSIX) that run_windows.ps1 launches from bin\Debug, and reports the
    total size of the published folder. The MALPlus.csproj AI-removal
    targets also strip the unused WindowsAppSDK AI binaries from the
    publish output.

    The publish is SELF-CONTAINED: a framework-dependent build only runs
    where the .NET 11 desktop runtime is installed system-wide (our dev
    SDK lives in a side-by-side folder, so double-clicking the exe fails
    with "You must install or update .NET"). Self-contained costs size
    (the runtime is bundled) but the folder runs anywhere.

.EXAMPLE
    .\publish_windows.ps1
    .\publish_windows.ps1 -OutputFolder dist\malplus-windows -NoRestore
#>
param(
    [string]$OutputFolder = "",
    [string]$RuntimeIdentifier = "win-x64",
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Root)) {
    $Root = (Get-Location).Path
}

$dotnetCandidates = @(
    "D:\Desarrollo\sdks\dotnet11-ga",
    "D:\Desarrollo\sdks\dotnet11",
    "D:\Desarrollo\dotnet11",
    (Join-Path $Root "..\sdks\dotnet11-ga"),
    (Join-Path $Root "..\sdks\dotnet11"),
    (Join-Path $Root "..\dotnet11"),
    "D:\Descargas\dotnet11"
)
$DotnetRoot = $null
foreach ($cand in $dotnetCandidates) {
    if (Test-Path "$cand\dotnet.exe") {
        $DotnetRoot = $cand
        break
    }
}
if ($DotnetRoot -and (Test-Path "$DotnetRoot\dotnet.exe")) {
    $env:DOTNET_ROOT = $DotnetRoot
    $dotnet = "$DotnetRoot\dotnet.exe"
} else {
    $dotnet = "dotnet"
}

if ([string]::IsNullOrWhiteSpace($OutputFolder)) {
    $OutputFolder = Join-Path $Root "dist\malplus-windows"
}

$projectPath = Join-Path $Root "MALPlus\MALPlus.csproj"
$publishArgs = @(
    "publish", $projectPath,
    "-f", "net11.0-windows10.0.19041.0",
    "-c", "Release",
    "-r", $RuntimeIdentifier,
    "-p:WindowsPackageType=None",
    "-p:SelfContained=true",
    "-o", $OutputFolder,
    "-clp:ErrorsOnly", "-nologo"
)
if ($NoRestore) { $publishArgs += "--no-restore" }

Write-Host "Publishing MAL+ for Windows desktop (Release, unpackaged)..." -ForegroundColor Cyan
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "Publish failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

$files = Get-ChildItem $OutputFolder -Recurse -File
$totalMb = ($files | Measure-Object Length -Sum).Sum / 1MB
Write-Host ""
Write-Host ("Published to {0}" -f $OutputFolder) -ForegroundColor Green
Write-Host ("Size: {0:N1} MB ({1} files)" -f $totalMb, $files.Count)
Write-Host "Launch with:  & (Join-Path `$OutputFolder 'MALPlus.exe')"
