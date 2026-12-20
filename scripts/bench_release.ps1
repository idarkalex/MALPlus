<#
.SYNOPSIS
    Non-destructive Release startup & runtime benchmark for MAL+ on a physical Android phone.
    Does NOT build, install, clear data, or modify settings.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Device,
    [int]$Runs = 3,
    [int]$SettleSeconds = 6,
    [string]$OutCsv = ""
)

$ErrorActionPreference = "Continue"
$Package = "com.idarkalex.malplus"
$adb = "D:\Desarrollo\sdks\android-sdk\platform-tools\adb.exe"
if (-not (Test-Path $adb)) { $adb = "adb" }

$state = ((& $adb -s $Device get-state 2>&1) | Out-String).Trim()
if ($state -ne "device") {
    throw "Device '$Device' is not ready (state='$state')."
}

$resolveOut = & $adb -s $Device shell cmd package resolve-activity --brief $Package
$activity = ($resolveOut | Select-Object -Last 1).Trim()
if (-not $activity -or $activity -notmatch "/") {
    throw "Could not resolve launcher activity for $Package on $Device."
}

$rows = New-Object System.Collections.Generic.List[object]

for ($i = 1; $i -le $Runs; $i++) {
    Write-Host "=== Release Run $i/$Runs on $Device ===" -ForegroundColor Cyan
    $null = & $adb -s $Device shell am force-stop $Package
    $null = & $adb -s $Device logcat -c
    Start-Sleep -Milliseconds 600

    $startOut = (& $adb -s $Device shell am start -W -n $activity | Out-String)
    $totalMs = if ($startOut -match "TotalTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }
    $waitMs = if ($startOut -match "WaitTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }

    Start-Sleep -Seconds $SettleSeconds

    $logs = (& $adb -s $Device logcat -d)
    $lagLines = $logs | Select-String -Pattern "\[Lag\]"
    $maxStall = 0
    foreach ($l in $lagLines) {
        if ($l.Line -match "stalled\s+(\d+)ms") {
            $v = [int]$Matches[1]
            if ($v -gt $maxStall) { $maxStall = $v }
        }
    }

    $crashes = ($logs | Select-String -Pattern "FATAL EXCEPTION|AndroidRuntime.*malplus|UnhandledException").Count
    $memOut = (& $adb -s $Device shell dumpsys meminfo $Package | Out-String)
    $totalPssMb = 0.0
    if ($memOut -match "TOTAL PSS:\s*(\d+)") {
        $totalPssMb = [Math]::Round([int]$Matches[1] / 1024.0, 1)
    } elseif ($memOut -match "TOTAL:\s*(\d+)") {
        $totalPssMb = [Math]::Round([int]$Matches[1] / 1024.0, 1)
    }

    $rows.Add([PSCustomObject]@{
        Run        = $i
        TotalMs    = $totalMs
        WaitMs     = $waitMs
        StallCount = $lagLines.Count
        MaxStallMs = $maxStall
        TotalPssMB = $totalPssMb
        Crashes    = $crashes
    })
    Write-Host ("Run {0}: TotalTime={1}ms  WaitTime={2}ms  Stalls={3} (max={4}ms)  PSS={5}MB  Crashes={6}" -f $i, $totalMs, $waitMs, $lagLines.Count, $maxStall, $totalPssMb, $crashes) -ForegroundColor Green
}

$avgTotal = [Math]::Round(($rows | Measure-Object -Property TotalMs -Average).Average, 0)
$avgWait = [Math]::Round(($rows | Measure-Object -Property WaitMs -Average).Average, 0)
$avgPss = [Math]::Round(($rows | Measure-Object -Property TotalPssMB -Average).Average, 1)

Write-Host ""
$rows | Format-Table -AutoSize
Write-Host ("Average: TotalTime={0}ms  WaitTime={1}ms  PSS={2}MB" -f $avgTotal, $avgWait, $avgPss) -ForegroundColor Cyan

if ($OutCsv) {
    $dir = Split-Path -Parent $OutCsv
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $rows | Export-Csv -LiteralPath $OutCsv -NoTypeInformation
    Write-Host "CSV saved: $OutCsv"
}
