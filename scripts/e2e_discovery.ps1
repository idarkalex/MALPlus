<#
.SYNOPSIS
    Discovery-only component profiler & smoke test for MAL+ on Android.
#>
[CmdletBinding()]
param(
    [string]$Device = "",
    [int]$StepTimeoutSeconds = 25,
    [switch]$ClearHomeCache,
    [switch]$ColdStartDiscover,
    [switch]$SimulateRollover
)

$ErrorActionPreference = "Stop"
$Package = "com.idarkalex.malplus"
$Receiver = "$Package/$Package.Platforms.Android.DebugSmokeReceiver"
$Action = "$Package.SMOKE_CMD"

function Invoke-Adb {
    param([string[]]$AdbArgs)
    $fullArgs = if ($Device) { @("-s", $Device) + $AdbArgs } else { $AdbArgs }
    & adb @fullArgs
}

if (-not $Device) {
    $lines = (& adb devices) | Select-String -Pattern "^\S+\s+device$"
    if (-not $lines) { throw "No Android device connected. Pass -Device." }
    $Device = ($lines[0].Line -split "\s+")[0]
}

Write-Host "Discovery Profiler Target: $Device" -ForegroundColor Cyan

$resolveOut = Invoke-Adb @("shell", "cmd", "package", "resolve-activity", "--brief", $Package)
$activity = ($resolveOut | Select-Object -Last 1).Trim()
$script:seq = 0

function Wait-SmokeLog {
    param([int]$SeqId, [int]$TimeoutSec)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $logs = Invoke-Adb @("logcat", "-d", "-s", "MALPLUS_SMOKE:I")
        $match = $logs | Select-String -Pattern "seq=$SeqId\s+(.+)$" | Select-Object -Last 1
        if ($match) { return $match.Matches[0].Groups[1].Value }
        Start-Sleep -Milliseconds 120
    }
    return "status=FAIL ms=$($TimeoutSec * 1000) error=Timeout"
}

function Invoke-Probe {
    param([string]$Label, [string]$Cmd, [string]$Arg = "")
    $script:seq++
    $id = $script:seq
    $adbArgs = @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", $Cmd, "--es", "seq", "$id")
    if ($Arg -ne "") { $adbArgs += @("--es", "arg", $Arg) }
    $null = Invoke-Adb $adbArgs
    $line = Wait-SmokeLog -SeqId $id -TimeoutSec $StepTimeoutSeconds
    $status = if ($line -match "status=OK") { "PASS" } else { "FAIL" }
    $color = if ($status -eq "PASS") { "Green" } else { "Red" }
    Write-Host ("[{0}] {1}" -f $status, $Label) -ForegroundColor $color
    Write-Host ("       {0}" -f $line)
    return $status -eq "PASS"
}

Invoke-Adb @("shell", "am", "force-stop", $Package) | Out-Null
if ($ClearHomeCache) {
    Write-Host "Clearing HomeFeed disk cache (keeping user session)..." -ForegroundColor Yellow
    $null = Invoke-Adb @("shell", "run-as", $Package, "rm", "-rf", "files/HomeFeed")
}
if ($SimulateRollover) {
    Write-Host "Simulating daily rollover before cold start..." -ForegroundColor Yellow
    $null = Invoke-Probe -Label "discover_rollover_sim" -Cmd "discover_rollover_sim"
    Invoke-Adb @("shell", "am", "force-stop", $Package) | Out-Null
}
Invoke-Adb @("logcat", "-c") | Out-Null
$startOut = (Invoke-Adb @("shell", "am", "start", "-W", "-n", $activity) | Out-String)
$launchMs = if ($startOut -match "TotalTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }
Write-Host ("[PASS] cold_launch: {0} ms" -f $launchMs) -ForegroundColor Green

if ($ColdStartDiscover) {
    Start-Sleep -Milliseconds 1500
    $null = Invoke-Probe -Label "initial_ready" -Cmd "wait_ready"
    $null = Invoke-Probe -Label "cold_snapshot_t0" -Cmd "discover_report"
    Start-Sleep -Milliseconds 1500
    $null = Invoke-Probe -Label "cold_snapshot_+1.5s" -Cmd "discover_report"
} else {
    Start-Sleep -Milliseconds 600
    $null = Invoke-Probe -Label "initial_ready" -Cmd "wait_ready"
    $null = Invoke-Probe -Label "nav_root:discover" -Cmd "nav_root" -Arg "discover"
    $null = Invoke-Probe -Label "snapshot_t0" -Cmd "discover_report"
    Start-Sleep -Milliseconds 1200
    $null = Invoke-Probe -Label "snapshot_+1.2s" -Cmd "discover_report"
    Start-Sleep -Milliseconds 1500
    $null = Invoke-Probe -Label "snapshot_+2.7s" -Cmd "discover_report"
    $null = Invoke-Probe -Label "force_refresh" -Cmd "discover_refresh"
    Start-Sleep -Milliseconds 1500
    $null = Invoke-Probe -Label "refresh_+1.5s" -Cmd "discover_report"
}

Write-Host ""
Write-Host "=== STARTUP TRACE ===" -ForegroundColor Cyan
$startupLines = Invoke-Adb @("logcat", "-d") | Select-String -Pattern "MALPLUSStartup|hero-prepare|splash-released|Displayed com\.idarkalex"
if ($startupLines) { $startupLines | ForEach-Object { Write-Host $_.Line -ForegroundColor Gray } } else { Write-Host "No MALPLUSStartup lines captured." -ForegroundColor Yellow }

Write-Host ""
Write-Host "=== WATCHDOG / LAG BREADCRUMBS ===" -ForegroundColor Cyan
$lagLines = Invoke-Adb @("logcat", "-d") | Select-String -Pattern "\[Lag\]"
if ($lagLines) { $lagLines | ForEach-Object { Write-Host $_.Line -ForegroundColor Yellow } } else { Write-Host "No UI stalls >= 600ms reported." -ForegroundColor Green }
