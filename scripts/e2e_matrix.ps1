<#
.SYNOPSIS
    Multi-resolution Debug E2E matrix runner for MAL+ on Android emulator.
    Tests startup timings, Discover, Anime/Manga lists (Grid & Detailed List),
    all 3 Hero layouts, More routes (including Stats & Wrapped), strict edge
    back-swipe gestures, layout bounds auditing, and captures screenshots.
#>
[CmdletBinding()]
param(
    [string]$Device = "",
    [string]$Avd = "MALPlus_Test",
    [switch]$StartEmulator,
    [switch]$DeployDebug,
    [switch]$AllowPhysicalDevice,
    [switch]$IncludeTablet,
    [switch]$FullAllResolutions,
    [string[]]$Profiles = @(),
    [int]$AnimeId = 5114,
    [string]$AnimeTitle = "Fullmetal_Alchemist_Brotherhood",
    [int]$MangaId = 2,
    [string]$MangaTitle = "Berserk",
    [int]$StepTimeoutSeconds = 30,
    [string]$LogDir = ""
)

$ErrorActionPreference = "Continue"
$Root = Split-Path -Parent $PSScriptRoot
$Package = "com.idarkalex.malplus"
$Receiver = "$Package/$Package.Platforms.Android.DebugSmokeReceiver"
$Action = "$Package.SMOKE_CMD"

$adb = "D:\Desarrollo\sdks\android-sdk\platform-tools\adb.exe"
if (-not (Test-Path $adb)) { $adb = "adb" }
$emuExe = "D:\Desarrollo\sdks\android-sdk\emulator\emulator.exe"
if (-not $env:ANDROID_AVD_HOME -and (Test-Path "D:\Desarrollo\cache\android\avd")) {
    $env:ANDROID_AVD_HOME = "D:\Desarrollo\cache\android\avd"
}

function Invoke-Adb {
    param([string[]]$AdbArgs)
    $fullArgs = if ($Device) { @("-s", $Device) + $AdbArgs } else { $AdbArgs }
    & $adb @fullArgs
}

function Save-Screenshot {
    param([string]$FileName)
    $remote = "/data/local/tmp/malplus_shot.png"
    $local = Join-Path $ShotDir $FileName
    $null = Invoke-Adb @("shell", "screencap", "-p", $remote)
    $null = Invoke-Adb @("pull", $remote, $local)
    $null = Invoke-Adb @("shell", "rm", "-f", $remote)
    return (Test-Path $local)
}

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
        [string]$ProfileTag,
        [string]$Label,
        [string]$Cmd,
        [string]$Arg = "",
        [int]$TimeoutSec = 0
    )
    if ($TimeoutSec -le 0) { $TimeoutSec = $StepTimeoutSeconds }
    $script:seq++
    $id = $script:seq
    $adbArgs = @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", $Cmd, "--es", "seq", "$id")
    if ($Arg -ne "") { $adbArgs += @("--es", "arg", $Arg) }
    $null = Invoke-Adb $adbArgs
    $line = Wait-SmokeLog -SeqId $id -TimeoutSec $TimeoutSec
    $status = if ($line -match "status=OK") { "PASS" } else { "FAIL" }
    $ms = if ($line -match "ms=(\d+)") { [int]$Matches[1] } else { 0 }
    $detail = ($line -replace "cmd=\S+\s+arg=\S*\s+status=\S+\s+ms=\d+\s*", "").Trim()
    $results.Add([PSCustomObject]@{
        Profile = $ProfileTag
        Step    = $Label
        Status  = $status
        Ms      = $ms
        Detail  = $detail
    })
    $color = if ($status -eq "PASS") { "Green" } else { "Red" }
    Write-Host ("[{0}] [{1}] {2,-34} {3,6} ms  {4}" -f $status, $ProfileTag, $Label, $ms, $detail) -ForegroundColor $color
    return ($status -eq "PASS")
}

function Dismiss-SystemUiAnr {
    param([int]$Width = 1080, [int]$Height = 2340)
    $focus = (Invoke-Adb @("shell", "dumpsys", "window") | Select-String "mCurrentFocus" | Out-String)
    if ($focus -match "Application Not Responding") {
        Write-Host "  [recover] Tapping 'Wait' on System UI ANR dialog..." -ForegroundColor Yellow
        $tx = [int]($Width * 0.32)
        $ty = [int]($Height * 0.58)
        $null = Invoke-Adb @("shell", "input", "tap", "$tx", "$ty")
        Start-Sleep -Milliseconds 600
    }
}

function Invoke-StrictBackSwipe {
    param(
        [string]$ProfileTag,
        [string]$Label,
        [int]$Width,
        [int]$Height
    )
    Dismiss-SystemUiAnr -Width $Width -Height $Height
    $midY = [int]($Height / 2)
    $endX = [int]([Math]::Min(450, [Math]::Max(200, $Width * 0.42)))
    $null = Invoke-Adb @("shell", "input", "swipe", "2", "$midY", "$endX", "$midY", "260")
    Start-Sleep -Milliseconds 900

    $script:seq++
    $id = $script:seq
    $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "pop_check", "--es", "seq", "$id")
    $line = Wait-SmokeLog -SeqId $id -TimeoutSec 8
    $atRoot = $line -match "atRoot=True"

    if ($atRoot) {
        $results.Add([PSCustomObject]@{ Profile = $ProfileTag; Step = $Label; Status = "PASS"; Ms = 0; Detail = "edge_swipe ok" })
        Write-Host ("[PASS] [{0}] {1,-34}        edge_swipe ok" -f $ProfileTag, $Label) -ForegroundColor Green
        return $true
    }

    # Strict: mark FAIL when edge swipe failed, then recover cleanly for subsequent steps.
    $null = Invoke-Adb @("shell", "input", "keyevent", "4")
    Start-Sleep -Milliseconds 450
    $script:seq++
    $rid = $script:seq
    $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "back_pop", "--es", "seq", "$rid")
    $null = Wait-SmokeLog -SeqId $rid -TimeoutSec 8
    $detail = "edge_swipe did NOT pop ($line)"
    $results.Add([PSCustomObject]@{ Profile = $ProfileTag; Step = $Label; Status = "FAIL"; Ms = 0; Detail = $detail })
    Write-Host ("[FAIL] [{0}] {1,-34}        {2}" -f $ProfileTag, $Label, $detail) -ForegroundColor Red
    return $false
}

# 1. Resolve emulator target (never touch physical Release phone by default)
if (-not $Device) {
    $lines = (& $adb devices) | Select-String -Pattern "^emulator-\d+\s+device$"
    if ($lines) {
        $Device = ($lines[0].Line -split "\s+")[0]
    } elseif ($StartEmulator) {
        if (-not (Test-Path $emuExe)) { throw "Emulator not found at $emuExe" }
        Write-Host "Starting emulator '$Avd'..." -ForegroundColor Cyan
        Start-Process -FilePath $emuExe -ArgumentList "-avd", $Avd, "-no-snapshot-load", "-gpu", "auto" -WindowStyle Minimized
        $deadline = (Get-Date).AddSeconds(180)
        while ((Get-Date) -lt $deadline) {
            $lines = (& $adb devices) | Select-String -Pattern "^emulator-\d+\s+device$"
            if ($lines) {
                $Device = ($lines[0].Line -split "\s+")[0]
                $boot = ((& $adb -s $Device shell getprop sys.boot_completed 2>$null) | Out-String).Trim()
                if ($boot -eq "1") { break }
            }
            Start-Sleep -Seconds 2
        }
        if (-not $Device) { throw "Emulator '$Avd' failed to boot in time." }
        Start-Sleep -Seconds 3
    } else {
        throw "No running emulator found. Pass -StartEmulator (or -Device emulator-5554)."
    }
}

if (-not $AllowPhysicalDevice -and $Device -notmatch "^emulator-") {
    throw "Refusing to run Debug matrix against non-emulator device '$Device'. Keep physical phone on Release, or pass -AllowPhysicalDevice explicitly."
}

if ($DeployDebug) {
    Write-Host "Deploying Debug build to $Device..." -ForegroundColor Cyan
    & (Join-Path $Root "build_and_deploy.ps1") -Device $Device -Configuration Debug
    if ($LASTEXITCODE -ne 0) { throw "Debug deploy failed." }
}

if (-not $LogDir) {
    $LogDir = Join-Path $Root ("artifacts\e2e_matrix\" + (Get-Date -Format "yyyyMMdd-HHmmss"))
}
$ShotDir = Join-Path $LogDir "screenshots"
New-Item -ItemType Directory -Force -Path $ShotDir | Out-Null

if ($Profiles.Count -eq 0) {
    # Smaller real-world phones (360dp / 393dp), user baseline (1220x2712), and one higher QHD+ (1440x3200)
    $Profiles = @(
        "720x1280@320",
        "720x1600@320",
        "1080x2340@440",
        "1220x2712@480",
        "1440x3200@560"
    )
    if ($IncludeTablet) {
        $Profiles += "1600x2560@320"
    }
}

Write-Host "Target emulator : $Device" -ForegroundColor Cyan
Write-Host "Profiles        : $($Profiles -join ', ')" -ForegroundColor Cyan
Write-Host "Log dir         : $LogDir" -ForegroundColor Cyan

# Ensure gesture navigation is enabled so edge back swipes are genuinely tested
$null = Invoke-Adb @("shell", "cmd", "overlay", "enable", "com.android.internal.systemui.navbar.gestural")

$resolveOut = Invoke-Adb @("shell", "cmd", "package", "resolve-activity", "--brief", $Package)
$activity = ($resolveOut | Select-Object -Last 1).Trim()
if (-not $activity -or $activity -notmatch "/") {
    throw "Could not resolve launcher activity for $Package on $Device. Pass -DeployDebug first."
}

$results = New-Object System.Collections.Generic.List[object]
$script:seq = 0
$snapshotTaken = $false

try {
    # Initial boot check + snapshot original layout settings
    Invoke-Adb @("logcat", "-c") | Out-Null
    $null = Invoke-Adb @("shell", "am", "start", "-W", "-n", $activity)
    Start-Sleep -Milliseconds 1200
    $snapshotLine = ""
    $null = Invoke-SmokeStep -ProfileTag "init" -Label "session_check" -Cmd "session_check"
    $script:seq++
    $sid = $script:seq
    $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "layout_snapshot", "--es", "seq", "$sid")
    $snapshotLine = Wait-SmokeLog -SeqId $sid -TimeoutSec 10
    $origListArg = ""
    $origHeroArg = ""
    if ($snapshotLine -match "listMode=(\d+)\s+titleBelow=(\w+)\s+spacing=(\d+)\s+cols=(\d+)\s+zoom=([\d\.]+)\s+hero=(\d+)") {
        $origListArg = "mode=$($Matches[1]),titleBelow=$($Matches[2]),spacing=$($Matches[3]),cols=$($Matches[4]),zoom=$($Matches[5])"
        $origHeroArg = $Matches[6]
        $snapshotTaken = $true
        Write-Host "[PASS] [init] layout_snapshot  saved $origListArg hero=$origHeroArg" -ForegroundColor Green
    }

    $profileIdx = 0
    foreach ($prof in $Profiles) {
        if ($prof -notmatch "^(\d+)x(\d+)@(\d+)$") {
            Write-Host "Skipping invalid profile '$prof' (expected WxH@DPI)" -ForegroundColor Yellow
            continue
        }
        $pw = [int]$Matches[1]
        $ph = [int]$Matches[2]
        $pdpi = [int]$Matches[3]
        $tag = "${pw}x${ph}_${pdpi}"
        $isPrimary = ($profileIdx -eq 0)
        $runFull = $isPrimary -or $FullAllResolutions

        Write-Host ""
        Write-Host "=== PROFILE $tag ===" -ForegroundColor Magenta
        $null = Invoke-Adb @("shell", "wm", "size", "${pw}x${ph}")
        $null = Invoke-Adb @("shell", "wm", "density", "$pdpi")
        Start-Sleep -Milliseconds 1200
        Dismiss-SystemUiAnr -Width $pw -Height $ph

        # Cold start on this resolution
        $null = Invoke-Adb @("shell", "am", "force-stop", $Package)
        Invoke-Adb @("logcat", "-c") | Out-Null
        $startOut = (Invoke-Adb @("shell", "am", "start", "-W", "-n", $activity) | Out-String)
        $launchMs = if ($startOut -match "TotalTime:\s*(\d+)") { [int]$Matches[1] } else { 0 }
        $results.Add([PSCustomObject]@{ Profile = $tag; Step = "cold_launch"; Status = "PASS"; Ms = $launchMs; Detail = $activity })
        Write-Host ("[PASS] [{0}] {1,-34} {2,6} ms" -f $tag, "cold_launch", $launchMs) -ForegroundColor Green

        Start-Sleep -Milliseconds 900
        $null = Invoke-SmokeStep -ProfileTag $tag -Label "wait_ready" -Cmd "wait_ready"
        $null = Save-Screenshot "${tag}_01_launch.png"

        # Discover
        if (Invoke-SmokeStep -ProfileTag $tag -Label "nav_root:discover" -Cmd "nav_root" -Arg "discover") {
            $null = Invoke-SmokeStep -ProfileTag $tag -Label "discover:audit" -Cmd "layout_audit"
            $null = Save-Screenshot "${tag}_02_discover.png"
        }

        # Anime list across all list display variants
        if (Invoke-SmokeStep -ProfileTag $tag -Label "nav_root:anime" -Cmd "nav_root" -Arg "anime") {
            if ($runFull) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:completed" -Cmd "list_status" -Arg "mode=0,status=1"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:plantowatch" -Cmd "list_status" -Arg "mode=0,status=4"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:watching" -Cmd "list_status" -Arg "mode=0,status=0"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:top_p1" -Cmd "list_status" -Arg "mode=1,status=0"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:seasonal" -Cmd "list_status" -Arg "mode=2,status=0"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime:back_watching" -Cmd "list_status" -Arg "mode=0,status=0"
            }

            $listVariants = @(
                @{ Name = "grid_below_8dp"; Arg = "mode=0,titleBelow=true,spacing=8,cols=0,zoom=1.0" },
                @{ Name = "grid_overlay_0dp"; Arg = "mode=0,titleBelow=false,spacing=0,cols=0,zoom=1.0" },
                @{ Name = "detailed_list"; Arg = "mode=1" }
            )
            foreach ($lv in $listVariants) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "list_layout:$($lv.Name)" -Cmd "list_layout" -Arg $lv.Arg
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "list_audit:$($lv.Name)" -Cmd "layout_audit"
                $null = Save-Screenshot "${tag}_03_anime_$($lv.Name).png"
            }

            # Restore grid mode before hero tests
            $null = Invoke-SmokeStep -ProfileTag $tag -Label "list_layout:reset_grid" -Cmd "list_layout" -Arg "mode=0,titleBelow=true,spacing=8,cols=0,zoom=1.0"

            # All 3 Hero layouts on a fixed full-featured series (default: FMAB 5114)
            $animeArg = "id=$AnimeId,title=$AnimeTitle,anime=true"
            $heroes = @(
                @{ Name = "TopBanner"; Arg = "6" },
                @{ Name = "FramedPoster"; Arg = "1" },
                @{ Name = "Compact"; Arg = "8" }
            )
            foreach ($hv in $heroes) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "hero_set:$($hv.Name)" -Cmd "hero_layout" -Arg $hv.Arg
                if (Invoke-SmokeStep -ProfileTag $tag -Label "open_anime:$($hv.Name)" -Cmd "open_details" -Arg $animeArg) {
                    $null = Invoke-SmokeStep -ProfileTag $tag -Label "hero_audit:$($hv.Name)" -Cmd "layout_audit"
                    $null = Save-Screenshot "${tag}_04_hero_$($hv.Name).png"
                    if ($runFull -and $hv.Name -eq "TopBanner") {
                        $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime_hero_scroll" -Cmd "details_scroll"
                        foreach ($t in 1..7) {
                            $null = Invoke-SmokeStep -ProfileTag $tag -Label "anime_tab:$t" -Cmd "details_tab" -Arg "$t"
                        }
                    }
                    $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:hero_$($hv.Name)" -Width $pw -Height $ph
                }
            }
        }

        # Manga list & details (fixed full-featured manga, default: Berserk 2)
        $mangaArg = "id=$MangaId,title=$MangaTitle,anime=false"
        if (Invoke-SmokeStep -ProfileTag $tag -Label "nav_root:manga" -Cmd "nav_root" -Arg "manga") {
            if ($runFull) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "manga:completed" -Cmd "list_status" -Arg "mode=0,status=1"
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "manga:top_p1" -Cmd "list_status" -Arg "mode=1,status=0"
            }
            $null = Invoke-SmokeStep -ProfileTag $tag -Label "manga:audit" -Cmd "layout_audit"
            $null = Save-Screenshot "${tag}_05_manga.png"
            if (Invoke-SmokeStep -ProfileTag $tag -Label "open_manga" -Cmd "open_details" -Arg $mangaArg) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "manga_hero:audit" -Cmd "layout_audit"
                $null = Save-Screenshot "${tag}_06_manga_hero.png"
                $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:manga_details" -Width $pw -Height $ph
            }
        }

        # More tab + Stats + Wrapped + Calendar + routes
        if (Invoke-SmokeStep -ProfileTag $tag -Label "nav_root:more" -Cmd "nav_root" -Arg "more") {
            $null = Save-Screenshot "${tag}_07_more.png"

            if (Invoke-SmokeStep -ProfileTag $tag -Label "more:stats" -Cmd "nav_stats" -TimeoutSec 40) {
                $null = Invoke-SmokeStep -ProfileTag $tag -Label "stats:audit" -Cmd "layout_audit"
                $null = Save-Screenshot "${tag}_08_stats.png"
                $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:stats" -Width $pw -Height $ph
            }

            if ($runFull) {
                if (Invoke-SmokeStep -ProfileTag $tag -Label "more:wrapped" -Cmd "nav_wrapped" -TimeoutSec 45) {
                    $null = Save-Screenshot "${tag}_09_wrapped.png"
                    $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:wrapped" -Width $pw -Height $ph
                }

                if (Invoke-SmokeStep -ProfileTag $tag -Label "calendar:mine" -Cmd "calendar_mode" -Arg "mine" -TimeoutSec 75) {
                    $null = Invoke-SmokeStep -ProfileTag $tag -Label "calendar:global" -Cmd "calendar_mode" -Arg "global" -TimeoutSec 90
                    $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:calendar" -Width $pw -Height $ph
                }

                $moreRoutes = @("recommendations", "articles", "videos", "forums", "clubs", "search", "settings", "profile", "history", "friends", "feeds", "notifications", "messaging", "seasonthemes", "randomtheme")
                foreach ($r in $moreRoutes) {
                    if (Invoke-SmokeStep -ProfileTag $tag -Label "more:$r" -Cmd "nav_push" -Arg $r) {
                        if ($r -eq "search") {
                            $null = Invoke-SmokeStep -ProfileTag $tag -Label "search:Frieren" -Cmd "search_query" -Arg "Frieren"
                        }
                        $null = Invoke-StrictBackSwipe -ProfileTag $tag -Label "swipe_back:$r" -Width $pw -Height $ph
                    }
                }
            }
        }

        $profileIdx++
    }
}
finally {
    Write-Host ""
    Write-Host "Restoring emulator resolution/density and app layout settings..." -ForegroundColor Cyan
    if ($snapshotTaken -and $origListArg) {
        $script:seq++
        $id = $script:seq
        $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "list_layout", "--es", "arg", $origListArg, "--es", "seq", "$id")
        $null = Wait-SmokeLog -SeqId $id -TimeoutSec 8
    }
    if ($snapshotTaken -and $origHeroArg) {
        $script:seq++
        $id = $script:seq
        $null = Invoke-Adb @("shell", "am", "broadcast", "-a", $Action, "-n", $Receiver, "--es", "cmd", "hero_layout", "--es", "arg", $origHeroArg, "--es", "seq", "$id")
        $null = Wait-SmokeLog -SeqId $id -TimeoutSec 8
    }
    $null = Invoke-Adb @("shell", "wm", "size", "reset")
    $null = Invoke-Adb @("shell", "wm", "density", "reset")
}

# Dump logs & summary
$fullLog = Join-Path $LogDir "logcat_full.txt"
Invoke-Adb @("logcat", "-d") | Out-File -LiteralPath $fullLog -Encoding utf8
$crashLog = Join-Path $LogDir "crashes.txt"
$crashes = Select-String -Path $fullLog -Pattern "FATAL EXCEPTION|AndroidRuntime.*malplus|UnhandledException"
if ($crashes) { $crashes | ForEach-Object { $_.Line } | Out-File -LiteralPath $crashLog -Encoding utf8 } else { "No crashes matched." | Out-File -LiteralPath $crashLog -Encoding utf8 }
$lagLines = Select-String -Path $fullLog -Pattern "\[Lag\]"
$lagLog = Join-Path $LogDir "lag_breadcrumbs.txt"
if ($lagLines) { $lagLines | ForEach-Object { $_.Line } | Out-File -LiteralPath $lagLog -Encoding utf8 } else { "No UI stalls >= 600ms." | Out-File -LiteralPath $lagLog -Encoding utf8 }

$csvPath = Join-Path $LogDir "results.csv"
$results | Export-Csv -LiteralPath $csvPath -NoTypeInformation

$passed = ($results | Where-Object { $_.Status -eq "PASS" }).Count
$failed = ($results | Where-Object { $_.Status -eq "FAIL" }).Count

$summaryPath = Join-Path $LogDir "summary.md"
$md = New-Object System.Collections.Generic.List[string]
$md.Add("# MAL+ E2E Matrix Summary")
$md.Add("- Device: $Device")
$md.Add("- Profiles: $($Profiles -join ', ')")
$md.Add("- Passed: $passed | Failed: $failed")
$md.Add("- Screenshots: $ShotDir")
$md.Add("")
$md.Add("| Profile | Step | Status | Ms | Detail |")
$md.Add("|---|---|---|---:|---|")
foreach ($row in $results) {
    $safeDetail = ($row.Detail -replace "\|", "/")
    $md.Add("| $($row.Profile) | $($row.Step) | $($row.Status) | $($row.Ms) | $safeDetail |")
}
$md | Out-File -LiteralPath $summaryPath -Encoding utf8

Write-Host ""
Write-Host "=== E2E MATRIX SUMMARY ===" -ForegroundColor Cyan
Write-Host "Passed: $passed  Failed: $failed" -ForegroundColor $(if ($failed -eq 0) { "Green" } else { "Yellow" })
Write-Host "Summary     : $summaryPath"
Write-Host "Results CSV : $csvPath"
Write-Host "Screenshots : $ShotDir"
if ($failed -gt 0) { exit 1 }
