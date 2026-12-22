using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Utils;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace MALPlus.Services;

public static class AppUpdateService
{
    private static DateTime? _lastStartupCheckUtc;
    private static readonly SemaphoreSlim _downloadLock = new(1, 1);
#pragma warning disable CS0169 // Used only in Android code paths; unused on Windows.
    private static string _pendingInstallApkPath;
#pragma warning restore CS0169

    public static async Task CheckStartupUpdateAsync()
    {
        try
        {
            // Courtesy throttle: don't check more than once every 15 minutes during quick app switches/restarts
            if (_lastStartupCheckUtc.HasValue && (DateTime.UtcNow - _lastStartupCheckUtc.Value).TotalMinutes < 15)
            {
                AppLog.Debug("Update", $"Startup update check throttled (last checked {_lastStartupCheckUtc.Value:HH:mm:ss} UTC)");
                return;
            }

            _lastStartupCheckUtc = DateTime.UtcNow;
            Settings.LastUpdateCheckUtc = DateTime.UtcNow;
            AppLog.Info("Update", "Performing startup background update check...");

            var query = new AppUpdateQuery();
            var info = await query.GetUpdateInfo();
            if (info == null)
            {
                AppLog.Info("Update", "Startup check completed: no new release found.");
                return;
            }

            var currentVersionStr = GetCurrentAppVersion();
            if (TryParseVersion(info.Version, out var remoteVer) &&
                TryParseVersion(currentVersionStr, out var currentVer))
            {
                if (remoteVer > currentVer)
                {
                    if (string.Equals(Settings.SkippedUpdateVersion, info.Version, StringComparison.OrdinalIgnoreCase) &&
                        Settings.SkippedUpdateAtUtc.HasValue &&
                        (DateTime.UtcNow - Settings.SkippedUpdateAtUtc.Value).TotalDays < 7)
                    {
                        AppLog.Info("Update", $"Startup update prompt for v{info.Version} snoozed (within 7-day Later window).");
                        return;
                    }

                    AppLog.Info("Update", $"New version found: v{info.Version} (current: v{currentVersionStr})");
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await PromptUpdateAsync(info);
                    });
                }
                else
                {
                    AppLog.Info("Update", $"App is up to date: v{currentVersionStr} >= v{info.Version}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Update", $"Startup update check failed: {ex.Message}");
        }
    }

    private const string WhatsNewPromptedVersionKey = "WhatsNewPromptedVersion_v091_v4";

    public static async Task<bool> MaybeShowWhatsNewAsync()
    {
        try
        {
            var currentVersion = GetCurrentAppVersion();
            var prompted = Preferences.Default.Get(WhatsNewPromptedVersionKey, string.Empty);
            AppLog.Info("Update", $"MaybeShowWhatsNew: auth={Credentials.Authenticated} ver={currentVersion} prompted='{prompted}'");

            if (!Credentials.Authenticated)
                return false;

            if (!TryParseVersion(currentVersion, out var parsed) || parsed < new Version(0, 9, 1))
                return false;

            if (string.Equals(prompted, currentVersion, StringComparison.OrdinalIgnoreCase))
                return false;

            Preferences.Default.Set(WhatsNewPromptedVersionKey, currentVersion);

            // Warm the Wrapped report & top anime theme audio while the user reads the popup.
            var preloadReportTask = Task.Run(async () =>
            {
                var r = await MALPlus.XShared.BL.LocalStatsCalculator.ComputeAsync(DateTime.Now.Year).ConfigureAwait(false);
                if (r != null && !r.IsEmpty)
                    _ = Views.WrappedPage.PreloadThemeAudioAsync(r);
                return r;
            });

            var choice = await MainThread.InvokeOnMainThreadAsync(() =>
                OptionsSheetHost.ShowWhatsNewAsync(currentVersion));

            if (choice == WhatsNewChoice.TryWrapped)
            {
                var report = await preloadReportTask;
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if (Shell.Current != null)
                    {
                        if (report != null && !report.IsEmpty)
                            await Shell.Current.Navigation.PushAsync(new Views.WrappedPage(report));
                        else
                            await Shell.Current.Navigation.PushAsync(new Views.StatsPage());
                    }
                });
            }
            else if (choice == WhatsNewChoice.TryStats)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if (Shell.Current != null)
                        await Shell.Current.Navigation.PushAsync(new Views.StatsPage());
                });
            }
            else if (choice == WhatsNewChoice.Notifications)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if (Shell.Current != null)
                        await Shell.Current.Navigation.PushAsync(new Views.SettingsPage());
                });
            }
            else if (choice == WhatsNewChoice.ReportIssue)
            {
                await Launcher.Default.OpenAsync(new Uri("https://github.com/idarkalex/MALPlus/issues/new"));
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Update", $"What's new prompt failed: {ex.Message}");
            return false;
        }
    }

    public static async Task CheckManualUpdateAsync()
    {
        try
        {
            AppLog.Info("Update", "Manual update check initiated by user.");
            var query = new AppUpdateQuery();
            var info = await query.GetUpdateInfo();

            var currentVersionStr = GetCurrentAppVersion();
            if (info != null &&
                TryParseVersion(info.Version, out var remoteVer) &&
                TryParseVersion(currentVersionStr, out var currentVer) &&
                remoteVer > currentVer)
            {
                await PromptUpdateAsync(info);
            }
            else
            {
                await OptionsSheetHost.ConfirmAsync("Updates",
                    $"You are using the latest version (v{currentVersionStr}).", "OK");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "Manual update check failed", ex);
            await OptionsSheetHost.ConfirmAsync("Updates",
                $"Unable to check for updates: {ex.Message}", "OK");
        }
    }

    private static async Task PromptUpdateAsync(AppUpdateInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
            return;

        bool accepted;
#if WINDOWS
        AppLog.Info("Update", $"Showing Windows update prompt for v{info.Version}. URL: {info.DownloadUrl}");
        accepted = await OptionsSheetHost.ShowUpdateAsync(info, async (reportProgress) =>
        {
            return await DownloadAndInstallWindowsAsync(info.DownloadUrl, info.Version, reportProgress, info.Checksum);
        });
#else
        if (!info.DownloadUrl.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
        {
            accepted = await OptionsSheetHost.ShowUpdateAsync(info);
            if (accepted)
            {
                try
                {
                    await Launcher.Default.OpenAsync(new Uri(info.DownloadUrl));
                }
                catch (Exception ex)
                {
                    AppLog.Error("Update", $"Failed to launch update URL: {ex.Message}", ex);
                }
            }
        }
        else
        {
            AppLog.Info("Update", $"Showing update prompt for v{info.Version}. URL: {info.DownloadUrl}");
            accepted = await OptionsSheetHost.ShowUpdateAsync(info, async (reportProgress) =>
            {
                return await DownloadAndInstallApkAsync(info.DownloadUrl, info.Version, reportProgress);
            });
        }
#endif
        if (accepted)
        {
            Settings.SkippedUpdateVersion = null;
            Settings.SkippedUpdateAtUtc = null;
        }
        else
        {
            Settings.SkippedUpdateVersion = info.Version;
            Settings.SkippedUpdateAtUtc = DateTime.UtcNow;
        }
    }

    private static async Task<bool> DownloadAndInstallApkAsync(
        string downloadUrl,
        string version,
        Action<double, string> onProgress = null)
    {
        if (!await _downloadLock.WaitAsync(0))
        {
            AppLog.Warn("Update", "A download is already in progress, ignoring duplicate request.");
            return false;
        }

        try
        {
            var cacheDir = FileSystem.CacheDirectory;
            var apkPath = Path.Combine(cacheDir, $"malplus_{version}.apk");

            if (File.Exists(apkPath))
            {
                var existingLength = new FileInfo(apkPath).Length;
                if (existingLength > 20 * 1024 * 1024)
                {
                    AppLog.Info("Update", $"Found complete valid APK at {apkPath} ({existingLength:N0} bytes), installing directly.");
                    onProgress?.Invoke(1.0, "Ready to install. Starting installer...");
                    await Task.Delay(350);
#if ANDROID
                    InstallApk(apkPath);
#else
                    await Launcher.Default.OpenAsync(new Uri(downloadUrl));
#endif
                    return true;
                }
                try { File.Delete(apkPath); } catch { }
            }

            onProgress?.Invoke(0.0, "Connecting to GitHub Releases...");
            AppLog.Info("Update", $"Starting download: {downloadUrl} -> {apkPath}");

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MALPlus-Android");
            using var response = await httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var tmpPath = apkPath + ".tmp";
            var totalBytes = response.Content.Headers.ContentLength;
            await using (var stream = await response.Content.ReadAsStreamAsync())
            await using (var fileStream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                var lastReport = DateTime.UtcNow;

                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, read);
                    totalRead += read;

                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 200)
                    {
                        lastReport = DateTime.UtcNow;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            var fraction = (double)totalRead / totalBytes.Value;
                            var mbRead = totalRead / (1024.0 * 1024.0);
                            var mbTotal = totalBytes.Value / (1024.0 * 1024.0);
                            onProgress?.Invoke(fraction, $"{mbRead:F1} / {mbTotal:F1} MB ({(int)(fraction * 100)}%)");
                        }
                        else
                        {
                            var mbRead = totalRead / (1024.0 * 1024.0);
                            onProgress?.Invoke(-1, $"{mbRead:F1} MB downloaded");
                        }
                    }
                }
            }

            File.Move(tmpPath, apkPath, overwrite: true);

            AppLog.Info("Update", $"Download completed successfully ({new FileInfo(apkPath).Length:N0} bytes).");
            onProgress?.Invoke(1.0, "Download finished. Starting installer...");
            await Task.Delay(300);

#if ANDROID
            InstallApk(apkPath);
#else
            await Launcher.Default.OpenAsync(new Uri(downloadUrl));
#endif
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "DownloadAndInstallApkAsync failed", ex);
            throw;
        }
        finally
        {
            _downloadLock.Release();
        }
    }

#if WINDOWS
    // Packaged (MSIX) installs are replaced by the Windows deployment
    // service, never by copying files over the running app: the updater
    // downloads the new .msixbundle and launches the system installer,
    // which swaps the package in place (data preserved).
    private static bool IsPackagedApp()
    {
        try
        {
            _ = Windows.ApplicationModel.Package.Current;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> DownloadAndInstallWindowsAsync(
        string downloadUrl,
        string version,
        Action<double, string> onProgress = null,
        string expectedSha256 = null)
    {
        if (!await _downloadLock.WaitAsync(0))
        {
            AppLog.Warn("Update", "A download is already in progress, ignoring duplicate request.");
            return false;
        }

        try
        {
            var cacheDir = FileSystem.CacheDirectory;
            var packaged = IsPackagedApp();
            var installerExt = packaged
                ? (downloadUrl.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase) ? ".msixbundle"
                    : downloadUrl.EndsWith(".msix", StringComparison.OrdinalIgnoreCase) ? ".msix"
                    : ".msixbundle")
                : downloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ".zip" : ".exe";
            var installerPath = Path.Combine(cacheDir, $"malplus_setup_{version}{installerExt}");
            AppLog.Info("Update", $"Windows install kind: {(packaged ? "packaged (MSIX)" : "unpackaged")} -> {installerPath}");

            onProgress?.Invoke(0.0, "Connecting to download server...");
            AppLog.Info("Update", $"Starting Windows download: {downloadUrl} -> {installerPath}");

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MALPlus-Windows");
            using var response = await httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength;
            await using (var stream = await response.Content.ReadAsStreamAsync())
            await using (var fileStream = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                var lastReport = DateTime.UtcNow;

                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, read);
                    totalRead += read;

                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 200)
                    {
                        lastReport = DateTime.UtcNow;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            var fraction = (double)totalRead / totalBytes.Value;
                            var mbRead = totalRead / (1024.0 * 1024.0);
                            var mbTotal = totalBytes.Value / (1024.0 * 1024.0);
                            onProgress?.Invoke(fraction, $"{mbRead:F1} / {mbTotal:F1} MB ({(int)(fraction * 100)}%)");
                        }
                        else
                        {
                            var mbRead = totalRead / (1024.0 * 1024.0);
                            onProgress?.Invoke(-1, $"{mbRead:F1} MB downloaded");
                        }
                    }
                }
            }

            AppLog.Info("Update", $"Windows download completed successfully ({new FileInfo(installerPath).Length:N0} bytes).");

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                onProgress?.Invoke(0.99, "Verifying download...");
                using var hashStream = File.OpenRead(installerPath);
                var actual = Convert.ToHexString(SHA256.HashData(hashStream));
                if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Error("Update", $"Checksum mismatch for {installerPath}: expected {expectedSha256}, got {actual}. Deleting download.");
                    try { File.Delete(installerPath); } catch { }
                    throw new InvalidOperationException("Downloaded installer failed checksum verification and was discarded.");
                }
                AppLog.Info("Update", "Installer checksum verified (SHA-256).");
            }

            onProgress?.Invoke(1.0, "Download finished. Starting installer...");
            await Task.Delay(500);

            // Execute the installer and close the app so files can be updated.
            // Inno setups run silently (the .iss [Run] entry relaunches the app
            // afterwards); MSIX files go through the system installer UI.
            //
            // The installer MUST be launched detached (via cmd /c start): a
            // direct Process.Start puts it in this app's process tree/job, and
            // it gets killed the instant the app quits below — verified by
            // polling: setup stub+clone appear and die with MALPlus within a
            // second, leaving the user with a closed app and no installer.
            var installerName = Path.GetFileName(installerPath);
            var installerArgs = "";
            if (installerName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                installerName.Contains("installer", StringComparison.OrdinalIgnoreCase))
            {
                installerArgs = " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{installerPath}\"{installerArgs}",
                UseShellExecute = false,
                CreateNoWindow = true
            });

            MainThread.BeginInvokeOnMainThread(() =>
            {
                Application.Current?.Quit();
            });

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "DownloadAndInstallWindowsAsync failed", ex);
            throw;
        }
        finally
        {
            _downloadLock.Release();
        }
    }
#endif

#if ANDROID
    private static void InstallApk(string apkPath)
    {
        try
        {
            var context = Android.App.Application.Context;
            var file = new Java.IO.File(apkPath);
            if (!file.Exists())
            {
                AppLog.Error("Update", $"APK file does not exist at {apkPath}");
                throw new FileNotFoundException("Downloaded APK file was not found.", apkPath);
            }

            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(
                context,
                $"{context.PackageName}.fileprovider",
                file);

            var intent = new Android.Content.Intent(Android.Content.Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            intent.AddFlags(Android.Content.ActivityFlags.ClearTop);

            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
            {
                if (!context.PackageManager.CanRequestPackageInstalls())
                {
                    AppLog.Warn("Update", "CanRequestPackageInstalls is false, saving pending path and opening settings for unknown app sources");
                    _pendingInstallApkPath = apkPath;
                    Preferences.Default.Set("pending_update_apk_path", apkPath);

                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        Android.Widget.Toast.MakeText(
                            context,
                            "Please allow MAL+ to install updates, then return to the app.",
                            Android.Widget.ToastLength.Long)?.Show();
                    });

                    var settingsIntent = new Android.Content.Intent(Android.Provider.Settings.ActionManageUnknownAppSources);
                    settingsIntent.SetData(Android.Net.Uri.Parse($"package:{context.PackageName}"));
                    settingsIntent.AddFlags(Android.Content.ActivityFlags.NewTask);
                    context.StartActivity(settingsIntent);
                    return;
                }
            }

            AppLog.Info("Update", $"Starting package installer intent for {uri}...");
            _pendingInstallApkPath = null;
            Preferences.Default.Remove("pending_update_apk_path");
            context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "InstallApk failed", ex);
            throw;
        }
    }

    public static void ResumePendingInstallIfAny()
    {
        try
        {
            var pendingPath = _pendingInstallApkPath;
            if (string.IsNullOrEmpty(pendingPath))
            {
                pendingPath = Preferences.Default.Get("pending_update_apk_path", string.Empty);
            }

            if (string.IsNullOrEmpty(pendingPath) || !File.Exists(pendingPath))
                return;

            var context = Android.App.Application.Context;
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
            {
                if (!context.PackageManager.CanRequestPackageInstalls())
                {
                    AppLog.Debug("Update", "ResumePendingInstall: CanRequestPackageInstalls is still false.");
                    return;
                }
            }

            AppLog.Info("Update", $"ResumePendingInstall: Permission granted! Resuming pending install for {pendingPath}");
            _pendingInstallApkPath = null;
            Preferences.Default.Remove("pending_update_apk_path");
            InstallApk(pendingPath);
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "ResumePendingInstallIfAny failed", ex);
        }
    }
#endif

    public static async Task ShowCurrentChangelogAsync()
    {
        try
        {
            string changelogText = null;
            string releaseTitle = $"MAL+ v{AppInfo.VersionString} (Build {AppInfo.BuildString})";

            try
            {
                var query = new AppUpdateQuery();
                var info = await query.GetUpdateInfo();
                if (info != null && !string.IsNullOrWhiteSpace(info.ReleaseNotes))
                {
                    changelogText = info.ReleaseNotes;
                    if (string.IsNullOrWhiteSpace(info.ReleaseName) ||
                        info.ReleaseName.Equals($"MAL+ v{info.Version}", StringComparison.OrdinalIgnoreCase) ||
                        info.ReleaseName.Equals($"v{info.Version}", StringComparison.OrdinalIgnoreCase))
                    {
                        releaseTitle = $"MAL+ v{info.Version}";
                    }
                    else
                    {
                        releaseTitle = $"MAL+ v{info.Version} - {info.ReleaseName}";
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Update", $"Could not fetch remote release notes: {ex.Message}");
            }

            const string v091Highlights = @"v0.9.1 (Experimental Features & Performance)
• New (Experimental) — Stats & Wrapped: local library analytics with All-Time & yearly views, redesigned Formats & Sources bars, heatmap legend, and an animated Wrapped recap with ambient glow, Ken Burns backdrop, count-up metrics, pause/play controls, and poster/video/slide sharing.
• New (Experimental) — Notifications: airing & update checks are available (disabled by default — enable or review them in Settings).
• Please report any bugs or quirks you find in these experimental features via GitHub Issues.
• Smooth 120Hz Android Scrolling: native single-view Canvas poster & detailed list cards cut View counts and memory usage dramatically during fast scrolling.
• Seasonal & Adapted Lists: faster fresh Seasonal anime loads and real pagination for Adapted to Anime (no longer capped at 48–50 entries).
• Compact Hero Polish: flush-aligned poster, compact score chip, right-aligned action row (favorite, trailer, more, compact stepper) verified on 360dp+ screens.";

            const string v081Highlights = @"v0.8.1
• Redesigned Discover hub with Today's Pick, personalized bento rails, and AnimeThemes / ANN integrations.
• Complete Windows Desktop Edition redesign with navigation sidebar, Quick Inspector drawer, and 2-column details view.
• Unified poster & detailed list cards with custom tags, clickable episode/volume progress, and independent tag/note icons.
• Full-screen cover viewer with pinch/double-tap zoom, save to Pictures, and share.
• Fixed missing gray-flagged library entries, airing episode countdowns, startup tab loading, and Windows Quick Inspector stability.";

            if (string.IsNullOrWhiteSpace(changelogText))
            {
                changelogText = v091Highlights + "\n\n" + v081Highlights;
            }
            else if (AppInfo.VersionString == "0.9.1" &&
                     !changelogText.Contains("0.9.1", StringComparison.OrdinalIgnoreCase))
            {
                changelogText = $"{v091Highlights}\n\n{changelogText.TrimEnd()}";
            }
            else if (AppInfo.VersionString == "0.8.2" &&
                     !changelogText.Contains("0.8.1", StringComparison.OrdinalIgnoreCase))
            {
                changelogText = $"{changelogText.TrimEnd()}\n\n{v081Highlights}";
            }

            await OptionsSheetHost.ShowChangelogAsync(
                "Release Notes",
                releaseTitle,
                changelogText);
        }
        catch (Exception ex)
        {
            AppLog.Error("Update", "ShowCurrentChangelogAsync failed", ex);
        }
    }

    public static string GetCurrentAppVersion()
    {
#if WINDOWS
        try
        {
            var asmVer = typeof(AppUpdateService).Assembly.GetName().Version;
            if (asmVer != null && (asmVer.Major > 0 || asmVer.Minor > 0 || asmVer.Build > 0))
            {
                return $"{asmVer.Major}.{asmVer.Minor}.{asmVer.Build}";
            }
        }
        catch { }
#endif
        var v = AppInfo.VersionString;
        if (TryParseVersion(v, out var parsed))
        {
            return $"{parsed.Major}.{parsed.Minor}.{parsed.Build}";
        }
        return v;
    }

    private static bool TryParseVersion(string versionStr, out Version version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(versionStr))
            return false;

        var clean = versionStr.Trim();
        if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            clean = clean.Substring(1);

        var plusIdx = clean.IndexOf('+');
        if (plusIdx >= 0)
            clean = clean.Substring(0, plusIdx);

        var dashIdx = clean.IndexOf('-');
        if (dashIdx >= 0)
            clean = clean.Substring(0, dashIdx);

        var parts = clean.Split('.');
        if (parts.Length >= 3 &&
            int.TryParse(parts[0], out var maj) &&
            int.TryParse(parts[1], out var min) &&
            int.TryParse(parts[2], out var build))
        {
            version = new Version(maj, min, build);
            return true;
        }

        if (parts.Length == 2 &&
            int.TryParse(parts[0], out var m) &&
            int.TryParse(parts[1], out var n))
        {
            version = new Version(m, n, 0);
            return true;
        }

        return Version.TryParse(clean, out version);
    }
}
