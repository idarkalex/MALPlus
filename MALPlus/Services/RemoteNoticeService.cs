using System.Net.Http;
using System.Text.Json;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace MALPlus.Services;

/// <summary>
/// Fetches an optional remote announcement JSON from GitHub raw content so the
/// maintainer can alert users even if the in-app release updater channel breaks
/// (e.g. instructing them to install manually from GitHub Releases).
/// Disabled by default (notice.json has "active": false).
/// </summary>
public static class RemoteNoticeService
{
    private const string NoticeUrl = "https://raw.githubusercontent.com/idarkalex/MALPlus/main/notice.json";
    private const string DismissedIdKey = "RemoteNoticeDismissedId";
    private const string LastCheckUtcKey = "RemoteNoticeLastCheckUtc";

    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    static RemoteNoticeService()
    {
        Client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MALPlus/0.9.3");
    }

    public static async Task CheckStartupNoticeAsync(bool force = false)
    {
        try
        {
            if (!force)
            {
                var lastTicks = Preferences.Default.Get(LastCheckUtcKey, 0L);
                if (lastTicks > 0 && (DateTime.UtcNow - new DateTime(lastTicks, DateTimeKind.Utc)).TotalHours < 12)
                    return;
            }

            Preferences.Default.Set(LastCheckUtcKey, DateTime.UtcNow.Ticks);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var json = await Client.GetStringAsync(NoticeUrl, cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return;

            var active = root.TryGetProperty("active", out var actEl) && actEl.ValueKind == JsonValueKind.True;
            if (!active)
                return;

            var id = GetString(root, "id");
            var title = GetString(root, "title");
            var message = GetString(root, "message");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(message))
                return;

            var dismissedId = Preferences.Default.Get(DismissedIdKey, string.Empty);
            if (string.Equals(dismissedId, id, StringComparison.Ordinal))
                return;

            var currentStr = AppInfo.VersionString;
            if (TryParseVersion(currentStr, out var current))
            {
                var minStr = GetString(root, "minVersion");
                var maxStr = GetString(root, "maxVersion");
                if (TryParseVersion(minStr, out var minVer) && current < minVer)
                    return;
                if (TryParseVersion(maxStr, out var maxVer) && current > maxVer)
                    return;
            }

            var actionText = GetString(root, "actionText");
            var actionUrl = GetString(root, "actionUrl");
            var dismissible = !root.TryGetProperty("dismissible", out var disEl) || disEl.ValueKind != JsonValueKind.False;

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var hasAction = !string.IsNullOrWhiteSpace(actionText) &&
                                Uri.TryCreate(actionUrl, UriKind.Absolute, out var uri) &&
                                uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);

                if (hasAction)
                {
                    var confirmed = await OptionsSheetHost.ConfirmAsync(
                        string.IsNullOrWhiteSpace(title) ? "Notice" : title,
                        message,
                        actionText,
                        destructive: false,
                        cancelLabel: dismissible ? "Dismiss" : "Later");

                    if (dismissible)
                        Preferences.Default.Set(DismissedIdKey, id);

                    if (confirmed)
                    {
                        try { await Launcher.Default.OpenAsync(new Uri(actionUrl)); }
                        catch (Exception ex) { AppLog.Warn("RemoteNotice", "Open actionUrl failed: " + ex.Message); }
                    }
                }
                else
                {
                    await OptionsSheetHost.ConfirmAsync(
                        string.IsNullOrWhiteSpace(title) ? "Notice" : title,
                        message,
                        "OK");

                    if (dismissible)
                        Preferences.Default.Set(DismissedIdKey, id);
                }
            });
        }
        catch (Exception ex)
        {
            AppLog.Debug("RemoteNotice", "Notice check skipped: " + ex.Message);
        }
    }

    private static string GetString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? string.Empty
            : string.Empty;

    private static bool TryParseVersion(string value, out Version version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var clean = value.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash >= 0)
            clean = clean[..dash];
        return Version.TryParse(clean, out version);
    }
}
