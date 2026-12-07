using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.AdapterModels;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Notifications;

namespace MALPlus.Services;


public class MauiMessageDialogProvider : IMessageDialogProvider
    {
        public void ShowMessageDialog(string content, string title)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (Shell.Current != null)
                    await OptionsSheetHost.ConfirmAsync(title ?? string.Empty, content ?? string.Empty, "OK");
            });
        }

        public Task ShowMessageDialogAsync(string content, string title)
        {
            if (Shell.Current == null)
                return Task.CompletedTask;
            return OptionsSheetHost.ConfirmAsync(title ?? string.Empty, content ?? string.Empty, "OK");
        }

        public void ShowMessageDialogWithInput(string content, string title, string trueCommand, string falseCommand,
            Action callbackOnTrue, Action callBackOnFalse = null)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (Shell.Current == null)
                    return;
                // The two labels are the whole point of the signature: callers have always passed a
                // real word for each answer and it used to be dropped on the floor, which is why every
                // one of them got a sheet reading "Yes" and then "Cancel". Handing the false label
                // through also puts the two answers on one row, because a question with a real word
                // for each side is not a menu.
                var yes = await OptionsSheetHost.ConfirmAsync(title ?? string.Empty, content ?? string.Empty,
                    trueCommand, destructive: false, cancelLabel: falseCommand);
                if (yes)
                    callbackOnTrue?.Invoke();
                else
                    callBackOnFalse?.Invoke();
            });
        }

    public void ShowLoadingPopup(string title, string content) { }

    public void HideLoadingDialog() { }

    public void UpdateLoadingPopup(string title, string content) { }
}

public class MauiSnackbarProvider : ISnackbarProvider
{
    public void ShowText(string text)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
#if ANDROID
            try
            {
                Android.Widget.Toast.MakeText(
                    Android.App.Application.Context,
                    text ?? string.Empty,
                    Android.Widget.ToastLength.Short)?.Show();
            }
            catch
            {
            }
#elif WINDOWS
            if (Shell.Current != null)
                await OptionsSheetHost.ConfirmAsync("MAL+", text ?? string.Empty, "OK");
#endif
        });
    }
}

public class MauiLocalDiagnosticsProvider : ILocalDiagnosticsProvider
{
    public void Init()
    {
        AppLog.Debug("Diagnostics", "Local diagnostics provider initialized (100% local).");
    }

    public void TrackEvent(DiagnosticsEvent @event)
    {
        AppLog.Info("Event", $"Event: {@event}");
    }

    public void TrackEvent(DiagnosticsEvent @event, params (string Key, string Param)[] args)
    {
        var details = args != null && args.Length > 0
            ? string.Join(", ", args.Select(a => $"{a.Key}={a.Param}"))
            : string.Empty;
        AppLog.Info("Event", $"Event: {@event} ({details})");
    }

    public void TrackNavigation(PageIndex page)
    {
        AppLog.Info("Navigation", $"PageIndex: {page}");
    }

    public void TrackNavigation(ForumsPageIndex page)
    {
        AppLog.Info("Navigation", $"ForumsPageIndex: {page}");
    }

    public void LogEvent(string @event)
    {
        // Callers pass raw API payloads here on parse failure; a 1000-item library response is
        // ~2 MB and writing that to the log file on every retry thrashes the disk and the log.
        if (@event != null && @event.Length > 8192)
            @event = @event.Substring(0, 8192) + $"…[truncated, total {@event.Length} chars]";
        AppLog.Debug("Event", @event);
    }

    public void TrackExceptionWithMessage(Exception e, string message)
    {
        AppLog.Error("Core", $"{message}: {e?.Message}", e);
    }

    public void TrackException(Exception e, [System.Runtime.CompilerServices.CallerMemberName] string caller = null)
    {
        AppLog.Error("Core", $"Exception in {caller}: {e?.Message}", e);
    }

    public void TrackExceptionWithAttachment(Exception e, string attachment = null, [System.Runtime.CompilerServices.CallerMemberName] string caller = null)
    {
        // Attachments are raw API payloads (a full 1000-item library JSON is ~2 MB). Logging one
        // verbatim per failure both stalls the writer and rolls the 2 MB log file instantly.
        if (attachment != null && attachment.Length > 8192)
            attachment = attachment.Substring(0, 8192) + $"…[truncated, total {attachment.Length} chars]";
        var msg = !string.IsNullOrEmpty(attachment)
            ? $"Exception in {caller} [attachment: {attachment}]: {e?.Message}"
            : $"Exception in {caller}: {e?.Message}";
        AppLog.Error("Core", msg, e);
    }
}

public class MauiDialogsProvider : MALPlus.XShared.Interfaces.IDialogsProvider
{
    /// <summary>
    /// Reached whenever a list item is marked Completed with the "ask for a score" setting on,
    /// and from the Details score entry. It was an empty method, so the row highlighted, the
    /// sheet closed and nothing happened.
    ///
    /// It cannot reuse ShowMessageDialogWithInput: that one shows an action sheet with no text
    /// field, so it can only ever confirm. ChangeScore also takes the value as a string and
    /// parses it, so the value is formatted back out to text before being handed over.
    /// </summary>
public void ShowScoreDialog(MALPlus.XShared.ViewModels.AnimeItemViewModel vm)
        {
            if (vm == null)
                return;

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                var page = Shell.Current?.CurrentPage;
                if (page == null)
                    return;

                var current = vm.MyScore > 0 ? vm.MyScore.ToString("0") : string.Empty;
                var input = await OptionsSheetHost.PromptAsync("Score",
                    $"Your score for {vm.Title}\nLeave empty to remove it.", current, "0 - 10", maxLength: 3);

                if (string.IsNullOrWhiteSpace(input))
                    return;

                if (!double.TryParse(input.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    await OptionsSheetHost.ConfirmAsync("Score", "That is not a number from 0 to 10.", "OK");
                    return;
                }

                if (parsed is < 0 or > 10)
                {
                    await OptionsSheetHost.ConfirmAsync("Score", "The score has to be between 0 and 10.", "OK");
                    return;
                }

            // ChangeScore reads the value as a string, so it is passed as text on purpose.
            vm.ChangeScore(parsed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });
    }
}
