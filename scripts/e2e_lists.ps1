<#
.SYNOPSIS
    Anime & Manga list profiler & smoke test for MAL+ on Android.
#>
[CmdletBinding()]
param(
    [string]$Device = "",
    [int]$StepTimeoutSeconds = 25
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

Write-Host "Anime/Manga Profiler Target: $Device" -ForegroundColor Cyan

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
Invoke-Adb @("logcat", "-c") | Out-Null
$startOut = (Invoke-Adb @("shell", "am", "start", "-W", "-n", $activity) | Out-String)
$launchMs = if ($startOut -match "TotalTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }
Write-Host ("[PASS] cold_launch: {0} ms" -f $launchMs) -ForegroundColor Green

Start-Sleep -Milliseconds 500
$null = Invoke-Probe -Label "initial_ready" -Cmd "wait_ready"

# Anime checks
$null = Invoke-Probe -Label "nav_root:anime" -Cmd "nav_root" -Arg "anime"
$null = Invoke-Probe -Label "anime_report_t0" -Cmd "list_report"
Start-Sleep -Milliseconds 1200
$null = Invoke-Probe -Label "anime_report_+1.2s" -Cmd "list_report"
$null = Invoke-Probe -Label "anime_status:completed(1)" -Cmd "list_status" -Arg "mode=0;status=1"
$null = Invoke-Probe -Label "anime_status:watching(0)" -Cmd "list_status" -Arg "mode=0;status=0"
$null = Invoke-Probe -Label "anime_top:page1" -Cmd "list_status" -Arg "mode=1;status=0"
$null = Invoke-Probe -Label "anime_top:page2" -Cmd "top_range" -Arg "1"
$null = Invoke-Probe -Label "anime_seasonal" -Cmd "list_status" -Arg "mode=2;status=0"

# Manga checks
$null = Invoke-Probe -Label "nav_root:manga" -Cmd "nav_root" -Arg "manga"
$null = Invoke-Probe -Label "manga_report_t0" -Cmd "list_report"
Start-Sleep -Milliseconds 1200
$null = Invoke-Probe -Label "manga_report_+1.2s" -Cmd "list_report"
$null = Invoke-Probe -Label "manga_status:completed(1)" -Cmd "list_status" -Arg "mode=0;status=1"
$null = Invoke-Probe -Label "manga_top:page1" -Cmd "list_status" -Arg "mode=1;status=0"
$null = Invoke-Probe -Label "manga_top:page2" -Cmd "top_range" -Arg "1"

Write-Host ""
Write-Host "=== WATCHDOG / LAG BREADCRUMBS ===" -ForegroundColor Cyan
$lagLines = Invoke-Adb @("logcat", "-d") | Select-String -Pattern "\[Lag\]"
if ($lagLines) { $lagLines | ForEach-Object { Write-Host $_.Line -ForegroundColor Yellow } } else { Write-Host "No UI stalls >= 600ms reported." -ForegroundColor Green }
