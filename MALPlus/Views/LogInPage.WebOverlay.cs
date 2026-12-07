using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
    private async void OnResetSessionClicked(object sender, EventArgs e)
    {
        try
        {
            ShowBusy(true, "Resetting session…");
            Credentials.ClearMalWebSession();
            Credentials.PurgeAllWebCookies();
#if WINDOWS
            await PurgeAllWindowsCookiesAsync();
#endif
            _cookies = null;
            _loginPageReady = false;
            ResetToForm(null);
            await LoadCleanLoginFormAsync(CancellationToken.None);
            ShowStatus("Session reset. You can sign in now.");
        }
        catch (Exception)
        {
            ShowBusy(false, "Session reset failed. Try again.", isError: true);
        }
    }

    private async void OnWebClearSessionClicked(object sender, EventArgs e)
    {
        try
        {
            _cookies = null;
            _oauthInFlight = false;
            _consentInFlight = false;
            _consentClicked = false;
            _loginPageReady = false;
            WebEmptyState.IsVisible = false;
            SetWebLoading(true);
            OverlayHint.Text = "Clearing session…";
            OverlayHint.IsVisible = true;
            Credentials.ClearMalWebSession();
            Credentials.PurgeAllWebCookies();
#if WINDOWS
            await PurgeAllWindowsCookiesAsync();
#endif
            OverlayHint.Text = "Sign in with MyAnimeList, then tap Close";
            await LoadCleanLoginFormAsync(CancellationToken.None);
            _ = WatchForBlankPageAsync();
        }
        catch (Exception)
        {
            SetWebLoading(false);
        }
    }

    /// <summary>
    ///     Closing the site overlay always lands back on the form with both routes offered. The
    ///     site button used to be a single control that hid itself while the overlay was open, so
    ///     coming back from a failed captcha left nothing to retry with.
    /// </summary>
    private void OnWebCloseClicked(object sender, EventArgs e)
    {
        ResetToForm(null, isError: false);
    }

    private void OnWebRetryClicked(object sender, EventArgs e)
    {
        try
        {
            WebEmptyState.IsVisible = false;
            SetWebLoading(true);
            _loginPageReady = false;
            _lastAppliedUserAgent = null;
#if ANDROID
            var platform = AuthWebView?.Handler?.PlatformView as global::Android.Webkit.WebView;
            if (platform?.Settings != null)
                platform.Settings.UserAgentString = DesktopUserAgent;
#elif WINDOWS
            EnsureWindowsWebViewConfigured();
#endif
            _ = LoadCleanLoginFormAsync(CancellationToken.None);
            _ = WatchForBlankPageAsync();
        }
        catch (Exception)
        {
            SetWebLoading(false);
        }
    }

    private void OnTogglePasswordClicked(object sender, EventArgs e)
    {
        PassEntry.IsPassword = !PassEntry.IsPassword;
        if (PassToggleLabel != null)
            PassToggleLabel.Text = PassEntry.IsPassword ? "\uf06e" : "\uf070";
    }

    private void SetWebLoading(bool loading)
    {
        if (WebLoadingSpinner != null)
        {
            WebLoadingSpinner.IsRunning = loading;
            WebLoadingSpinner.IsVisible = loading;
        }
    }

    private async Task ApplyMobileLayoutToWebOverlayAsync()
    {
        try
        {
            const string js = @"(function(){
                var m = document.querySelector('meta[name=""viewport""]');
                if (!m) {
                    m = document.createElement('meta');
                    m.name = 'viewport';
                    document.head && document.head.appendChild(m);
                }
                if (m) m.content = 'width=device-width, initial-scale=1.0, maximum-scale=1.0';
                if (!document.getElementById('malplus-mobile-style')) {
                    var s = document.createElement('style');
                    s.id = 'malplus-mobile-style';
                    s.textContent = 'html,body{max-width:100vw!important;min-width:0!important;overflow-x:hidden!important;margin:0 auto!important;}'
                        + '.wrapper,#myanimelist,#contentWrapper,#content,#dialog,.login-form,.page-common,.box-unit-list{width:100%!important;min-width:0!important;max-width:100%!important;margin-left:auto!important;margin-right:auto!important;box-sizing:border-box!important;}'
                        + '.login-form,form[name=""login""],#dialog .login-form{padding:16px!important;}'
                        + 'input[type=""text""],input[type=""password""],.inputtext{max-width:100%!important;box-sizing:border-box!important;}';
                    (document.head || document.documentElement).appendChild(s);
                }
            })();";
            await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    ///     A WebView that rendered nothing is indistinguishable from a white rectangle. Measured
    ///     against the element box rather than the viewport, because the overlay stacks a header
    ///     and a hint above the page and a tall WebView can be "on screen" while its body is empty.
    /// </summary>
    private async Task WatchForBlankPageAsync()
    {
        try
        {
            await Task.Delay(2500);
            if (!WebOverlay.IsVisible)
                return;

            var js = "(function(){var b=document.body;return (b&&b.innerText&&b.innerText.trim().length>0)?'ok':'blank';})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe("blank check=" + result);
            if (result != null && result.Contains("blank"))
            {
                WebEmptyState.IsVisible = true;
                ShowStatus("MyAnimeList did not load.");
            }
        }
        catch (Exception)
        {
            // A WebView with no handler yet throws here; nothing to report.
        }
    }

    private void ShowBusy(bool busy, string status, bool isError = false)
    {
        BusySpinner.IsRunning = busy;
        BusySpinner.IsVisible = busy;
        ShowStatus(status, isError);
    }

    private void ShowStatus(string status, bool isError = false)
    {
        if (string.IsNullOrEmpty(status))
        {
            StatusLabel.Text = string.Empty;
            StatusLabel.IsVisible = false;
            if (StatusBanner != null)
                StatusBanner.IsVisible = false;
            return;
        }
        StatusLabel.Text = status;
        StatusLabel.IsVisible = true;
        if (StatusBanner != null)
        {
            StatusBanner.IsVisible = true;
            if (isError)
            {
                StatusBanner.BackgroundColor = Color.FromArgb("#1AFF5252");
                StatusBanner.Stroke = Color.FromArgb("#66FF5252");
                StatusLabel.TextColor = Color.FromArgb("#FFFF8A80");
            }
            else
            {
                StatusBanner.BackgroundColor = Color.FromArgb("#14FFFFFF");
                StatusBanner.Stroke = Color.FromArgb("#33FFFFFF");
                StatusLabel.TextColor = Colors.White;
            }
        }
    }

    private void ShowBackupOptions(bool visible)
    {
        if (ManualLoginButton != null)
            ManualLoginButton.IsVisible = visible;
        if (ResetSessionButton != null)
            ResetSessionButton.IsVisible = visible;
    }

    private void FailAuto(string message)
    {
        ResetToForm(message, isError: true);
    }

    /// <summary>
    /// The automatic sign-in gave up. MyAnimeList's page is NOT shown: the app says what
    /// happened on our own screen and only reveals the WebView if the user explicitly asks
    /// for it. This used to flip the overlay on by itself, which is how MAL kept ending up
    /// in the foreground.
    /// </summary>
    private void FallbackToManual(string hint)
    {
        try
        {
            Probe("fallback: " + hint);
            _autoMode = false;
            _autoSubmitted = false;
            _autoCts?.Cancel();
            LoginForm.IsEnabled = true;
            WebOverlay.IsVisible = false;
            ShowBackupOptions(true);
            ShowBusy(false, string.IsNullOrEmpty(hint) ? "Sign-in needs one more step." : hint, isError: true);
        }
        catch (Exception)
        {
        }
    }

    private void OnManualLoginClicked(object sender, EventArgs e)
    {
        try
        {
            _autoCts?.Cancel();
            // Anything the automatic pass was doing is abandoned: from here the user is in charge,
            // and a half-finished auto submit must not keep steering the page underneath them.
            _autoMode = false;
            _autoSubmitted = false;
            _autoUser = string.Empty;
            _autoPass = string.Empty;
            _oauthInFlight = false;
            _autoVerdictReached = false;
            _leftLoginForm = null;
            _navigationInFlight = false;
            _consentInFlight = false;
            _consentClicked = false;
            _cookies = null;
            _loginPageReady = false;
            LoginForm.IsEnabled = true;
            ShowBusy(false, null);

            OverlayHint.Text = "Sign in with MyAnimeList, then tap Close";
            OverlayHint.IsVisible = true;
            WebEmptyState.IsVisible = false;
            SetWebLoading(true);
            _lastAppliedUserAgent = null;
            WebOverlay.IsVisible = true;
            // Same clean jar as the automatic path, so the site option cannot be handed a live
            // session either.
            //
            // CancellationToken.None, deliberately, and not _autoCts.Token. This method cancels
            // _autoCts on its way in, so that token is already dead: the delay at the top of
            // LoadCleanLoginFormAsync threw TaskCanceledException on the spot, the catch swallowed
            // it, and the reload of login.php below it never ran. The WebView was left showing the
            // page it already had, which after a sign-out is the previous account's home page, and
            // that is how a sign-in could end up completing as somebody else.
            _ = LoadCleanLoginFormAsync(CancellationToken.None);
            _ = WatchForBlankPageAsync();
        }
        catch (Exception)
        {
        }
    }

    private void ResetToForm(string message, bool isError = false)
    {
        try
        {
            _autoCts?.Cancel();
            _autoMode = false;
            _autoSubmitted = false;
            _autoUser = string.Empty;
            _autoPass = string.Empty;
            // Every guard that remembers this attempt has to be cleared here, not just in the
            // branches that happened to reach it. _oauthInFlight in particular survives a rejected
            // password, because the rejection travels back through MyAnimeList's OAuth pages, and
            // left set it tells the next attempt it has already moved on: the diagnosis is skipped,
            // nothing decides anything, and the form sits on its busy message until the timeout.
            _oauthInFlight = false;
            _autoVerdictReached = false;
            _leftLoginForm = null;
            _navigationInFlight = false;
            _consentInFlight = false;
            _consentClicked = false;
            _cookies = null;
            SetWebLoading(false);
            try
            {
                Vm.PasswordInput = string.Empty;
                PassEntry.Text = string.Empty;
            }
            catch
            {
            }
            WebOverlay.IsVisible = false;
            OverlayHint.IsVisible = false;
            WebEmptyState.IsVisible = false;
            LoginForm.IsVisible = true;
            LoginForm.IsEnabled = true;
            ShowBackupOptions(isError);
            ShowBusy(false, message, isError);
        }
        catch (Exception)
        {
        }
    }
}
