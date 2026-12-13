<#
.SYNOPSIS
    Publishes MAL+ for Windows as a sideloadable MSIX package.

.DESCRIPTION
    Companion to publish_windows.ps1 (unpackaged). Builds the same app as
    an MSIX package signed with a development certificate (created on
    first use under CurrentUser\My, subject CN=MALPlus Dev). Installing
    it on a machine requires trusting that certificate first:

      .\publish_msix.ps1 -TrustAndInstall

    launches one elevated step (UAC) that imports the .cer into
    LocalMachine\TrustedPeople and installs the package. Later updates
    of the same identity install in place, preserving app data; the
    in-app updater detects the packaged install and downloads the
    .msixbundle asset instead of the setup .exe.

    For real distribution use a proper code-signing certificate (pass
    its thumbprint with -Thumbprint) or the Microsoft Store (which
    re-signs with the store publisher identity).

.EXAMPLE
    .\publish_msix.ps1
    .\publish_msix.ps1 -TrustAndInstall
    .\publish_msix.ps1 -Thumbprint <sha1> -TrustAndInstall
#>
param(
    [string]$OutputFolder = "",
    [string]$CertificateSubject = "CN=MALPlus Dev",
    [string]$Thumbprint = "",
    [string]$ApplicationDisplayVersion = "",
    [string]$ApplicationVersion = "",
    [switch]$TrustAndInstall,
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
    $OutputFolder = Join-Path $Root "dist\msix"
}

# --- signing certificate (find by thumbprint/subject, else create dev cert) ---
$cert = $null
if (-not [string]::IsNullOrWhiteSpace($Thumbprint)) {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object Thumbprint -eq $Thumbprint | Select-Object -First 1
    if (-not $cert) { throw "Certificate $Thumbprint not found in CurrentUser\My" }
} else {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $CertificateSubject | Select-Object -First 1
    if (-not $cert) {
        Write-Host "Creating self-signed dev certificate ($CertificateSubject)..." -ForegroundColor Cyan
        $cert = New-SelfSignedCertificate -Type Custom -Subject $CertificateSubject `
            -KeyUsage DigitalSignature -FriendlyName "MALPlus Dev" `
            -CertStoreLocation Cert:\CurrentUser\My `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
            -NotAfter (Get-Date).AddYears(3)
    }
}
$certSubject = $cert.Subject
Write-Host "Signing identity: $certSubject ($($cert.Thumbprint))"

$projectPath = Join-Path $Root "MALPlus\MALPlus.csproj"
$publishArgs = @(
    "publish", $projectPath,
    "-f", "net11.0-windows10.0.19041.0",
    "-c", "Release",
    "-r", "win-x64",
    "-p:WindowsPackageType=MSIX",
    "-p:GenerateAppxPackageOnBuild=true",
    "-p:AppxPackageSigningEnabled=true",
    "-p:PackageCertificateThumbprint=$($cert.Thumbprint)",
    "-p:PackageIdentityName=com.idarkalex.malplus",
    "-p:PackagePublisher=$certSubject",
    "-p:PackageDisplayName=MAL+",
    "-p:SatelliteResourceLanguages=en",
    "-p:SelfContained=true",
    "-clp:ErrorsOnly", "-nologo"
)
if (-not [string]::IsNullOrWhiteSpace($ApplicationDisplayVersion)) {
    $publishArgs += "-p:ApplicationDisplayVersion=$ApplicationDisplayVersion"
}
if (-not [string]::IsNullOrWhiteSpace($ApplicationVersion)) {
    $publishArgs += "-p:ApplicationVersion=$ApplicationVersion"
}
if ($NoRestore) { $publishArgs += "--no-restore" }

Write-Host "Publishing MAL+ as MSIX (sideload)..." -ForegroundColor Cyan
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "MSIX publish failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

$binDir = Join-Path $Root "MALPlus\bin\Release\net11.0-windows10.0.19041.0\win-x64"
$msix = Get-ChildItem $binDir -Filter "*_x64.msix" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $msix) {
    Write-Error "No .msix package found under $binDir"
    exit 1
}

New-Item -ItemType Directory -Force $OutputFolder | Out-Null
$destMsix = Join-Path $OutputFolder $msix.Name
Copy-Item $msix.FullName $destMsix -Force
$cerPath = Join-Path $OutputFolder "malplus_dev.cer"
Export-Certificate -Cert $cert -FilePath $cerPath | Out-Null

Write-Host ""
Write-Host ("Package: {0} ({1:N1} MB)" -f $destMsix, ($msix.Length / 1MB)) -ForegroundColor Green
Write-Host ("Certificate: {0}" -f $cerPath)

if ($TrustAndInstall) {
    Write-Host "Requesting elevation to trust the certificate and install..." -ForegroundColor Cyan
    $cmd = "Import-Certificate -FilePath '$cerPath' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null; Add-AppxPackage -Path '$destMsix'"
    $proc = Start-Process powershell -Verb RunAs -ArgumentList @('-NoProfile', '-Command', $cmd) -PassThru -Wait
    if ($proc.ExitCode -ne 0) {
        Write-Error "Elevated trust/install step failed with exit code $($proc.ExitCode)."
        exit $proc.ExitCode
    }
    Write-Host "Installed. Launch MAL+ from the Start menu." -ForegroundColor Green
} else {
    Write-Host "To install: trust $cerPath in LocalMachine\TrustedPeople (admin), then double-click the .msix or run:"
    Write-Host "  Add-AppxPackage -Path '$destMsix'"
    Write-Host "Or re-run with -TrustAndInstall to do both steps elevated."
}
