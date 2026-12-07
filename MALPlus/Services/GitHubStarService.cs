using System;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.XShared.Utils;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;

namespace MALPlus.Services;

public enum GitHubStarChoice
{
    Star,
    Issue,
    Feedback,
    Later,
    Dismiss
}

public static class GitHubStarService
{
    public const string RepoUrl = "https://github.com/idarkalex/MALPlus";
    public const string IssuesUrl = "https://github.com/idarkalex/MALPlus/issues";
    public const int StartupThreshold = 10;
    public const int LaterCooldownLaunches = 30;
    private const string PromptedVersionPrefKey = "GitHubStarPromptedVersion";
    private static bool _checkedThisLaunch;

    public static async Task MaybePromptOnStartupAsync()
    {
        try
        {
            if (_checkedThisLaunch)
                return;
            _checkedThisLaunch = true;

            if (!Credentials.Authenticated)
                return;

            var currentVersion = AppInfo.Current.VersionString ?? string.Empty;
            var promptedVersion = Microsoft.Maui.Storage.Preferences.Default.Get(PromptedVersionPrefKey, string.Empty);
            if (string.Equals(currentVersion, "0.8.3", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(promptedVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
            {
                Microsoft.Maui.Storage.Preferences.Default.Set(PromptedVersionPrefKey, currentVersion);
                await ShowPromptAsync();
                return;
            }

            if (!Settings.RatePopUpEnable)
                return;

            var count = Settings.RatePopUpStartupCounter + 1;
            if (count < StartupThreshold)
            {
                Settings.RatePopUpStartupCounter = count;
                return;
            }

            await ShowPromptAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS GitHubStar startup check failed: " + ex.Message);
        }
    }

    public static async Task ShowPromptAsync()
    {
        try
        {
            var choice = await MainThread.InvokeOnMainThreadAsync(
                () => OptionsSheetHost.ShowGitHubStarAsync());

            AppLog.Info("Diagnostics", $"GitHub star prompt result: {choice}");

            switch (choice)
            {
                case GitHubStarChoice.Star:
                    Settings.RatePopUpEnable = false;
                    Settings.RatePopUpStartupCounter = 0;
                    await Launcher.Default.OpenAsync(new Uri(RepoUrl));
                    break;

                case GitHubStarChoice.Issue:
                    Settings.RatePopUpEnable = true;
                    Settings.RatePopUpStartupCounter = StartupThreshold - LaterCooldownLaunches;
                    await OpenGitHubIssuesAsync();
                    break;

                case GitHubStarChoice.Feedback:
                    Settings.RatePopUpEnable = true;
                    Settings.RatePopUpStartupCounter = StartupThreshold - LaterCooldownLaunches;
                    await SendFeedbackEmailAsync();
                    break;

                case GitHubStarChoice.Dismiss:
                    Settings.RatePopUpEnable = false;
                    Settings.RatePopUpStartupCounter = 0;
                    break;

                case GitHubStarChoice.Later:
                default:
                    Settings.RatePopUpEnable = true;
                    Settings.RatePopUpStartupCounter = StartupThreshold - LaterCooldownLaunches;
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS GitHubStar prompt failed: " + ex.Message);
        }
    }

    public static async Task OpenGitHubForStarAsync()
    {
        try
        {
            Settings.RatePopUpEnable = false;
            Settings.RatePopUpStartupCounter = 0;
            await Launcher.Default.OpenAsync(new Uri(RepoUrl));
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS open github star failed: " + ex.Message);
        }
    }

    public static async Task OpenGitHubIssuesAsync()
    {
        try
        {
            var rows = new[]
            {
                new OptionsSheetItem("Bug report", null, description: "Report a crash, glitch, or unexpected behavior (pre-fills app & device info)"),
                new OptionsSheetItem("Feature request", null, description: "Suggest a new feature or improvement"),
                new OptionsSheetItem("Browse open issues", null, description: "View existing issues on GitHub")
            };
            var picked = await OptionsSheetHost.PickAsync("GitHub Issues",
                "Choose what you want to open", rows);
            if (string.IsNullOrEmpty(picked))
                return;

            string url;
            if (picked == "Bug report")
            {
                var platform = DeviceInfo.Platform == DevicePlatform.WinUI ? "Windows" : "Android";
                var env = $"{AppInfo.VersionString} (Build {AppInfo.BuildString}) · {DeviceInfo.Manufacturer} {DeviceInfo.Model} ({platform} {DeviceInfo.VersionString})";
                url = $"https://github.com/idarkalex/MALPlus/issues/new?template=bug_report.yml&platform={Uri.EscapeDataString(platform)}&environment={Uri.EscapeDataString(env)}";
            }
            else if (picked == "Feature request")
            {
                url = "https://github.com/idarkalex/MALPlus/issues/new?template=feature_request.yml";
            }
            else
            {
                url = IssuesUrl;
            }

            await Launcher.Default.OpenAsync(new Uri(url));
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS open github issues failed: " + ex.Message);
        }
    }

    public static async Task SendFeedbackEmailAsync()
    {
        try
        {
            var subject = $"[MAL+ Feedback v{AppInfo.VersionString}]";
            var env = $"App: MAL+ v{AppInfo.VersionString} (Build {AppInfo.BuildString})\n" +
                      $"Platform: {DeviceInfo.Platform} {DeviceInfo.VersionString}\n" +
                      $"Device: {DeviceInfo.Manufacturer} {DeviceInfo.Model}";
            var body = $"Hi,\n\n\n---\n{env}";
            var mailto = $"mailto:malplus-app@proton.me?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}";
            var opened = await Launcher.Default.OpenAsync(new Uri(mailto));
            if (!opened)
            {
                await OptionsSheetHost.ConfirmAsync("Send feedback",
                    "No email app was found on this device. You can write directly to malplus-app@proton.me.",
                    "OK");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS send feedback failed: " + ex.Message);
            await OptionsSheetHost.ConfirmAsync("Send feedback",
                "Could not open an email app. You can write directly to malplus-app@proton.me.",
                "OK");
        }
    }
}
