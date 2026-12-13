using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Controls;
using SkiaSharp;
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

public sealed class FeedbackAttachment
{
    public string FileName { get; set; }
    public string ContentType { get; set; }
    public byte[] Data { get; set; }
    public bool IsImage { get; set; }
    public string ThumbnailPath { get; set; }
}

public static class GitHubStarService
{
    public const string RepoUrl = "https://github.com/idarkalex/MALPlus";

    // Attachment limits mirror Web3Forms' uploader ceiling (5 MB per file);
    // multiple attachments themselves need the Pro plan server-side, so
    // past that the direct send fails cleanly and offers the mail app.
    public const int FeedbackMaxAttachments = 3;
    public const long FeedbackMaxFileBytes = 5 * 1024 * 1024;
    public const string IssuesUrl = "https://github.com/idarkalex/MALPlus/issues";
    public const int StartupThreshold = 10;
    public const int LaterCooldownLaunches = 30;
    private const string PromptedVersionPrefKey = "GitHubStarPromptedVersion";
    private static bool _checkedThisLaunch;

    // Web3Forms form access key for the MAL+ Feedback form. Public by design
    // (it is meant to ship in client code); deliveries land in the Proton
    // inbox configured on the form. Rotate it from the Web3Forms dashboard
    // if it ever gets abused.
    private const string FeedbackAccessKey = "7a501084-d239-4ee2-ad61-064fcdd1354d";
    private static readonly HttpClient FeedbackClient = new() { Timeout = TimeSpan.FromSeconds(30) };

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
                    await SendFeedbackAsync();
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

    /// <summary>One-line environment summary shown under the feedback composer title.</summary>
    public static string FeedbackEnvironmentLine()
        => $"MAL+ v{AppInfo.VersionString} · {DeviceInfo.Platform} {DeviceInfo.VersionString} · {DeviceInfo.Manufacturer} {DeviceInfo.Model}";

    private static string FeedbackSubject() => $"[MAL+ Feedback v{AppInfo.VersionString}]";

    private static string BuildFeedbackBody(string userText)
    {
        var env = $"App: MAL+ v{AppInfo.VersionString} (Build {AppInfo.BuildString})\n" +
                  $"Platform: {DeviceInfo.Platform} {DeviceInfo.VersionString}\n" +
                  $"Device: {DeviceInfo.Manufacturer} {DeviceInfo.Model}";
        var text = (userText ?? string.Empty).Trim();
        return string.IsNullOrEmpty(text) ? $"Hi,\n\n\n---\n{env}" : $"{text}\n\n---\n{env}";
    }

    /// <summary>Opens the in-app feedback composer (direct send or by email).</summary>
    public static async Task SendFeedbackAsync() => await OptionsSheetHost.ShowFeedbackAsync();

    /// <summary>
    ///     Loads and validates one picked photo/video for attachment: images
    ///     are recompressed to fit the per-file limit, files over it are
    ///     rejected with a reason the composer can show.
    /// </summary>
    public static async Task<(FeedbackAttachment Attachment, string Error)> CreateAttachmentAsync(
        Microsoft.Maui.Storage.FileResult file)
    {
        try
        {
            using var stream = await file.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            var data = memory.ToArray();

            var contentType = file.ContentType ?? string.Empty;
            var isImage = contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".heic", ".heif" }
                    .Any(ext => file.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            var isVideo = contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                || new[] { ".mp4", ".mov", ".3gp", ".webm", ".mkv", ".avi" }
                    .Any(ext => file.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            if (!isImage && !isVideo)
                return (null, "Only photos and videos can be attached.");

            if (isImage)
                data = CompressImageIfNeeded(data);

            if (data.Length > FeedbackMaxFileBytes)
                return (null, $"'{file.FileName}' is too large (max 5 MB).");

            return (new FeedbackAttachment
            {
                FileName = file.FileName,
                ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
                Data = data,
                IsImage = isImage,
                ThumbnailPath = isImage ? file.FullPath : null,
            }, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private static byte[] CompressImageIfNeeded(byte[] data)
    {
        try
        {
            using var src = SKBitmap.Decode(data);
            if (src == null)
                return data;

            const int maxDimension = 2048;
            var scale = Math.Min(1f, maxDimension / (float)Math.Max(src.Width, src.Height));
            if (scale >= 1f && data.Length <= FeedbackMaxFileBytes)
                return data;

            var width = Math.Max(1, (int)(src.Width * scale));
            var height = Math.Max(1, (int)(src.Height * scale));
            using var resized = new SKBitmap(width, height);
            using (var canvas = new SKCanvas(resized))
            using (var srcImage = SKImage.FromBitmap(src))
            {
                canvas.DrawImage(srcImage, new SKRect(0, 0, width, height),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            using var image = SKImage.FromBitmap(resized);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 82);
            return encoded.ToArray();
        }
        catch
        {
            return data;
        }
    }

    /// <summary>Sends the composed feedback straight to the Proton inbox via Web3Forms.</summary>
    public static async Task SendFeedbackDirectAsync(string userText, IReadOnlyList<FeedbackAttachment> attachments = null)
    {
        if (string.IsNullOrWhiteSpace(userText) && (attachments == null || attachments.Count == 0))
        {
            await OptionsSheetHost.ConfirmAsync("Feedback", "Please write something first.", "OK");
            return;
        }

        try
        {
            HttpResponseMessage response;
            if (attachments != null && attachments.Count > 0)
            {
                using var form = new MultipartFormDataContent();
                form.Add(new StringContent(FeedbackAccessKey), "access_key");
                form.Add(new StringContent(FeedbackSubject()), "subject");
                form.Add(new StringContent(BuildFeedbackBody(userText), Encoding.UTF8), "message");
                foreach (var attachment in attachments)
                {
                    var fileContent = new ByteArrayContent(attachment.Data);
                    if (!string.IsNullOrWhiteSpace(attachment.ContentType) &&
                        MediaTypeHeaderValue.TryParse(attachment.ContentType, out var mediaType))
                        fileContent.Headers.ContentType = mediaType;
                    form.Add(fileContent, "attachment", attachment.FileName);
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                response = await FeedbackClient.PostAsync("https://api.web3forms.com/submit", form, cts.Token);
            }
            else
            {
                var payload = JsonSerializer.Serialize(new
                {
                    access_key = FeedbackAccessKey,
                    subject = FeedbackSubject(),
                    message = BuildFeedbackBody(userText),
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                response = await FeedbackClient.PostAsync("https://api.web3forms.com/submit", content);
            }

            using (response)
            {
            var responseBody = await response.Content.ReadAsStringAsync();

            var sent = false;
            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                sent = doc.RootElement.TryGetProperty("success", out var success) && success.GetBoolean();
            }
            catch { }

            if (sent)
            {
                await OptionsSheetHost.ConfirmAsync("Feedback", "Thanks! Your feedback was sent.", "Great");
                return;
            }

            AppLog.Warn("GitHubStarService", $"MALPLUS feedback direct send refused: {(int)response.StatusCode} {responseBody}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("GitHubStarService", "MALPLUS feedback direct send failed: " + ex.Message);
        }

        var hasAttachments = attachments != null && attachments.Count > 0;
        var useMail = await OptionsSheetHost.ConfirmAsync("Feedback",
            hasAttachments
                ? "Couldn't send it from here. Attachments need the Pro plan on the form service, and mail can't carry them either. Want to send just the text from your mail app instead?"
                : "Couldn't send it from here. Want to send it from your mail app instead?",
            "Send by email", cancelLabel: "Cancel");
        if (useMail)
            await OpenFeedbackMailtoAsync(userText);
    }

    /// <summary>Hands the composed text to the device mail app (the pre-composer behaviour).</summary>
    public static async Task OpenFeedbackMailtoAsync(string userText)
    {
        try
        {
            var subject = FeedbackSubject();
            var body = BuildFeedbackBody(userText);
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

    public static Task SendFeedbackEmailAsync() => OpenFeedbackMailtoAsync(null);
}
