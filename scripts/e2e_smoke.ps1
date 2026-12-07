<#
.SYNOPSIS
    Automated E2E smoke test + timing benchmark for MAL+ on Android emulator/device.
#>
[CmdletBinding()]
param(
    [string]$Device = "",
    [string]$Avd = "MALPlus_Test",
    [switch]$StartEmulator,
    [int]$StepTimeoutSeconds = 20,
    [string]$LogDir = ""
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
    $emulators = $lines | Where-Object { $_.Line -match "^emulator-" }
    if ($emulators) {
        $Device = ($emulators[0].Line -split "\s+")[0]
    } elseif ($StartEmulator) {
        $emuExe = "D:\Desarrollo\sdks\android-sdk\emulator\emulator.exe"
        Write-Host "Starting emulator '$Avd'..." -ForegroundColor Cyan
        Start-Process -FilePath $emuExe -ArgumentList "-avd", $Avd, "-no-snapshot-load" -WindowStyle Minimized
        & adb wait-for-device
        while ((& adb shell getprop sys.boot_completed 2>$null).Trim() -ne "1") {
            Start-Sleep -Seconds 2
        }
        $lines = (& adb devices) | Select-String -Pattern "^emulator-\d+\s+device$"
        $Device = ($lines[0].Line -split "\s+")[0]
    } elseif ($lines) {
        $Device = ($lines[0].Line -split "\s+")[0]
    } else {
        throw "No Android device or emulator connected. Pass -StartEmulator or -Device."
    }
}

Write-Host "Target device: $Device" -ForegroundColor Cyan
if (-not $LogDir) {
    $LogDir = Join-Path $env:TEMP ("opencode\e2e_logs\" + (Get-Date -Format "yyyyMMdd-HHmmss"))
}
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
Write-Host "Log dir: $LogDir" -ForegroundColor Cyan

# Determine screen size for edge back swipe
$wmSize = (Invoke-Adb @("shell", "wm", "size") | Out-String)
$screenW = 1080
$screenH = 1920
if ($wmSize -match "(\d+)x(\d+)") {
    $screenW = [int]$Matches[1]
    $screenH = [int]$Matches[2]
}
$midY = [int]($screenH / 2)
$swipeEndX = [int]([Math]::Min(450, $screenW * 0.42))

# Resolve launcher component
$resolveOut = Invoke-Adb @("shell", "cmd", "package", "resolve-activity", "--brief", $Package)
$activity = ($resolveOut | Select-Object -Last 1).Trim()
if (-not $activity -or $activity -notmatch "/") {
    throw "Could not resolve launcher activity for $Package. Is it installed?"
}

$results = New-Object System.Collections.Generic.List[object]
$script:seq = 0

function Wait-SmokeLog {
    param([int]$SeqId, [int]$TimeoutSec)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $logs = Invoke-Adb @("logcat", "-d", "-s", "MALPLUS_SMOKE:I")
        $match = $logs | Select-String -Pattern "seq=$SeqId\s+(.+)$" | Select-Object -Last 1
        if ($match) {
            return $match.Matches[0].Groups[1].Value
        }
        Start-Sleep -Milliseconds 150
    }
    return "status=FAIL ms=$($TimeoutSec * 1000) error=Timeout waiting for logcat"
}

function Invoke-SmokeStep {
    param(
        [string]$Label,
        [string]$Cmd,
        [string]$Arg = "",
        [int]$TimeoutSec = 0
    )
    if ($TimeoutSec -le 0) { $TimeoutSec = $StepTimeoutSeconds }
    $script:seq++
    $id = $script:seq
    $adbArgs = @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", $Cmd, "--es", "seq", "$id")
    if ($Arg -ne "") {
        $adbArgs += @("--es", "arg", $Arg)
    }
    $null = Invoke-Adb $adbArgs
    $line = Wait-SmokeLog -SeqId $id -TimeoutSec $TimeoutSec
    $status = if ($line -match "status=OK") { "PASS" } else { "FAIL" }
    $ms = if ($line -match "ms=(\d+)") { [int]$Matches[1] } else { 0 }
    $stall = if ($line -match "stallMaxMs=(\d+)") { [int]$Matches[1] } else { 0 }
    $deltaKb = if ($line -match "heapDeltaKB=(-?\d+)") { [int]$Matches[1] } else { 0 }
    $gc = if ($line -match "gc=(\S+)") { $Matches[1] } else { "" }
    $detail = ($line -replace "cmd=\S+\s+arg=\S*\s+status=\S+\s+ms=\d+\s+stallMaxMs=\d+\s+stalls=\d+\s+heapMB=\d+\s+heapDeltaKB=-?\d+\s+gc=\S+\s*", "").Trim()
    $results.Add([PSCustomObject]@{
        Step    = $Label
        Status  = $status
        Ms      = $ms
        StallMs = $stall
        DeltaKB = $deltaKb
        GC      = $gc
        Detail  = $detail
    })
    $color = if ($status -eq "PASS") { "Green" } else { "Red" }
    Write-Host ("[{0}] {1,-32} {2,6} ms  stall={3,4}ms  dHeap={4,6}KB  gc={5,-7} {6}" -f $status, $Label, $ms, $stall, $deltaKb, $gc, $detail) -ForegroundColor $color
    return $status -eq "PASS"
}

function Invoke-BackSwipeAndCheck {
    param([string]$Label)
    # Try real left-edge back swipe first
    $null = Invoke-Adb @("shell", "input", "swipe", "8", "$midY", "$swipeEndX", "$midY", "180")
    Start-Sleep -Milliseconds 800
    $script:seq++
    $id = $script:seq
    $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "pop_check", "--es", "seq", "$id")
    $line = Wait-SmokeLog -SeqId $id -TimeoutSec 8
    $backMethod = "edge_swipe"
    if ($line -match "atRoot=False") {
        # Fallback if 3-button nav is active on emulator instead of gesture nav
        $null = Invoke-Adb @("shell", "input", "keyevent", "4")
        Start-Sleep -Milliseconds 500
        $script:seq++
        $id = $script:seq
        $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "pop_check", "--es", "seq", "$id")
        $line = Wait-SmokeLog -SeqId $id -TimeoutSec 8
        $backMethod = "keyevent_back"
    }
    $ok = ($line -match "atRoot=True") -or ($line -match "stackDepth=1")
    $status = if ($ok) { "PASS" } else { "FAIL" }
    $detail = "$backMethod -> " + ($line -replace "cmd=\S+\s+arg=\S*\s+status=\S+\s+ms=\d+\s+stallMaxMs=\d+\s+stalls=\d+\s+heapMB=\d+\s+heapDeltaKB=-?\d+\s+gc=\S+\s*", "").Trim()
    $results.Add([PSCustomObject]@{ Step = $Label; Status = $status; Ms = 0; StallMs = 0; DeltaKB = 0; GC = ""; Detail = $detail })
    $color = if ($ok) { "Green" } else { "Red" }
    Write-Host ("[{0}] {1,-32}        {2}" -f $status, $Label, $detail) -ForegroundColor $color
}

# 1. Cold start
Invoke-Adb @("shell", "am", "force-stop", $Package) | Out-Null
Invoke-Adb @("logcat", "-c") | Out-Null
$startOut = (Invoke-Adb @("shell", "am", "start", "-W", "-n", $activity) | Out-String)
$launchMs = if ($startOut -match "TotalTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }
$results.Add([PSCustomObject]@{ Step = "cold_launch (am start -W)"; Status = "PASS"; Ms = $launchMs; StallMs = 0; DeltaKB = 0; GC = ""; Detail = $activity })
Write-Host ("[PASS] {0,-32} {1,6} ms  {2}" -f "cold_launch (am start -W)", $launchMs, $activity) -ForegroundColor Green

# Wait for initial screen population
Start-Sleep -Milliseconds 800
$null = Invoke-SmokeStep -Label "initial_ready" -Cmd "wait_ready"

# 1b. Discovery check (navigate to discover first so it works regardless of user's start tab)
$null = Invoke-SmokeStep -Label "nav_root:discover" -Cmd "nav_root" -Arg "discover"
$null = Invoke-SmokeStep -Label "discover:rails" -Cmd "discover_check"
Start-Sleep -Seconds 2
$null = Invoke-SmokeStep -Label "discover:settled(+2s)" -Cmd "discover_check"

# 2. Anime list: user statuses + Top (page 1 & page 2 + Airing) + Seasonal + details + scroll + all tabs + back swipe
$null = Invoke-SmokeStep -Label "nav_root:anime" -Cmd "nav_root" -Arg "anime"
$null = Invoke-SmokeStep -Label "anime_status:completed(1)" -Cmd "list_status" -Arg "mode=0;status=1"
$null = Invoke-SmokeStep -Label "anime_status:plantowatch(4)" -Cmd "list_status" -Arg "mode=0;status=4"
$null = Invoke-SmokeStep -Label "anime_status:watching(0)" -Cmd "list_status" -Arg "mode=0;status=0"
$null = Invoke-SmokeStep -Label "anime_top:page1(1-250)" -Cmd "list_status" -Arg "mode=1;status=0"
$null = Invoke-SmokeStep -Label "anime_top:page2(251-500)" -Cmd "top_range" -Arg "1"
$null = Invoke-SmokeStep -Label "anime_top:airing" -Cmd "list_status" -Arg "mode=1;status=0;type=Airing"
$null = Invoke-SmokeStep -Label "anime_seasonal:current" -Cmd "list_status" -Arg "mode=2;status=0"
$null = Invoke-SmokeStep -Label "anime_seasonal:Winter_2025" -Cmd "list_status" -Arg "mode=2;status=0;season=Winter_2025"
if (Invoke-SmokeStep -Label "open_first_anime" -Cmd "open_first") {
    $null = Invoke-SmokeStep -Label "anime_hero_scroll" -Cmd "details_scroll"
    $tabNames = @{ 1 = "episodes"; 2 = "oped"; 3 = "reviews"; 4 = "recs"; 5 = "related"; 6 = "characters"; 7 = "staff" }
    foreach ($t in 1..7) {
        $null = Invoke-SmokeStep -Label "anime_tab:$($tabNames[$t])" -Cmd "details_tab" -Arg "$t"
    }
    Invoke-BackSwipeAndCheck -Label "back_from_anime_details"
}

# 3. Manga list: user statuses + Top (page 1 & page 2) + details + tabs + back swipe
$null = Invoke-SmokeStep -Label "nav_root:manga" -Cmd "nav_root" -Arg "manga"
$null = Invoke-SmokeStep -Label "manga_status:completed(1)" -Cmd "list_status" -Arg "mode=0;status=1"
$null = Invoke-SmokeStep -Label "manga_top:page1(1-250)" -Cmd "list_status" -Arg "mode=1;status=0"
$null = Invoke-SmokeStep -Label "manga_top:page2(251-500)" -Cmd "top_range" -Arg "1"
if (Invoke-SmokeStep -Label "open_first_manga" -Cmd "open_first") {
    foreach ($t in 3..7) {
        $null = Invoke-SmokeStep -Label "manga_tab:$t" -Cmd "details_tab" -Arg "$t"
    }
    Invoke-BackSwipeAndCheck -Label "back_from_manga_details"
}

# 4. More tab + calendar (personal & global, waiting for each build) + all entries + real Search query
$null = Invoke-SmokeStep -Label "nav_root:more" -Cmd "nav_root" -Arg "more"
# Calendar gets its own section: generic nav_push only measured page creation, not the
# personal/global builds. calendar_mode waits until the VM has rebuilt for the requested
# mode (building flag off, built-for/key match, DayGrid synced), so the ms shown is the
# real build time. Global also fails if it builds empty.
$null = Invoke-SmokeStep -Label "calendar:open(mine)" -Cmd "calendar_mode" -Arg "mine" -TimeoutSec 75
$null = Invoke-SmokeStep -Label "calendar:day(summary)" -Cmd "calendar_day" -Arg "summary" -TimeoutSec 30
$null = Invoke-SmokeStep -Label "calendar:mode(global)" -Cmd "calendar_mode" -Arg "global" -TimeoutSec 90
$null = Invoke-SmokeStep -Label "calendar:mode(mine)" -Cmd "calendar_mode" -Arg "mine" -TimeoutSec 75
Invoke-BackSwipeAndCheck -Label "back_from:calendar"
$moreRoutes = @("recommendations", "articles", "videos", "forums", "clubs", "search", "settings", "profile", "history", "friends", "feeds", "notifications", "messaging")
foreach ($r in $moreRoutes) {
    if (Invoke-SmokeStep -Label "more:$r" -Cmd "nav_push" -Arg $r) {
        if ($r -eq "search") {
            $null = Invoke-SmokeStep -Label "search:Frieren" -Cmd "search_query" -Arg "Frieren"
        }
        Invoke-BackSwipeAndCheck -Label "back_from:$r"
    }
}

# 5. Theme fallback + today picks simulation (DebugSmokeRunner)
$null = Invoke-SmokeStep -Label "todaypicks:30" -Cmd "todaypicks" -Arg "30" -TimeoutSec 90
$null = Invoke-SmokeStep -Label "themeforce:fallback" -Cmd "themeforce" -Arg "fallback"
$null = Invoke-SmokeStep -Label "themeforce:searchfail" -Cmd "themeforce" -Arg "searchfail"
$null = Invoke-SmokeStep -Label "themeforce:off" -Cmd "themeforce" -Arg "off"

# 6. YouTube search scrape (fallback video-id resolution). Underscores because --es arg
# cannot carry spaces reliably through adb shell.
$null = Invoke-SmokeStep -Label "ytsearch:SPIN_Kroi" -Cmd "ytsearch" -Arg "SPIN_Kroi" -TimeoutSec 45
$null = Invoke-SmokeStep -Label "ytsearch:Sparkle_RADWIMPS" -Cmd "ytsearch" -Arg "Sparkle_RADWIMPS" -TimeoutSec 45

Write-Host ""
Write-Host "=== WATCHDOG / LAG BREADCRUMBS ===" -ForegroundColor Cyan
$lagLines = Invoke-Adb @("logcat", "-d") | Select-String -Pattern "\[Lag\]|MALPLUS_SMOKE" | Select-String -Pattern "\[Lag\]"
if ($lagLines) { $lagLines | ForEach-Object { Write-Host $_.Line -ForegroundColor Yellow } } else { Write-Host "No UI stalls >= 600ms reported." -ForegroundColor Green }

Write-Host ""
Write-Host "=== DUMPING LOGS ===" -ForegroundColor Cyan
$fullLog = Join-Path $LogDir "logcat_full.txt"
Invoke-Adb @("logcat", "-d") | Out-File -LiteralPath $fullLog -Encoding utf8
$smokeLog = Join-Path $LogDir "malplus_smoke.txt"
Invoke-Adb @("logcat", "-d", "-s", "MALPLUS_SMOKE:I") | Out-File -LiteralPath $smokeLog -Encoding utf8
$tagLog = Join-Path $LogDir "malplus_tag.txt"
Invoke-Adb @("logcat", "-d", "-s", "MALPLUS:I", "MALPlusVideoOpen:I", "MALPlus_VideoOverlay:I", "MALPlus Calendar:I") | Out-File -LiteralPath $tagLog -Encoding utf8
# logcat -s does not match the space-containing "MALPlus Calendar" tag reliably; pull those lines from the full dump.
Select-String -Path $fullLog -Pattern "MALPlus Calendar" | ForEach-Object { $_.Line } | Out-File -LiteralPath $tagLog -Encoding utf8 -Append
$crashLog = Join-Path $LogDir "crashes.txt"
$crashes = Invoke-Adb @("logcat", "-d") | Select-String -Pattern "FATAL EXCEPTION|AndroidRuntime.*malplus|JsonException"
if ($crashes) { $crashes | ForEach-Object { $_.Line } | Out-File -LiteralPath $crashLog -Encoding utf8 } else { "No crashes matched." | Out-File -LiteralPath $crashLog -Encoding utf8 }
$resultsCsv = Join-Path $LogDir "results.csv"
$results | Export-Csv -LiteralPath $resultsCsv -NoTypeInformation
Write-Host "Full logcat : $fullLog"
Write-Host "Smoke log   : $smokeLog"
Write-Host "Tag log     : $tagLog"
Write-Host "Crashes     : $crashLog"
Write-Host "Results CSV : $resultsCsv"

Write-Host ""
Write-Host "=== E2E SMOKE SUMMARY ===" -ForegroundColor Cyan
$passed = ($results | Where-Object { $_.Status -eq "PASS" }).Count
$failed = ($results | Where-Object { $_.Status -eq "FAIL" }).Count
$results | Format-Table -AutoSize
Write-Host "Passed: $passed  Failed: $failed" -ForegroundColor $(if ($failed -eq 0) { "Green" } else { "Yellow" })
if ($failed -gt 0) { exit 1 }
