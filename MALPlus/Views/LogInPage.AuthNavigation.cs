using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
    private void OnAuthNavigated(object sender, WebNavigatedEventArgs e)
    {
        try
        {
            var url = e.Url ?? string.Empty;
            _navigationInFlight = false;
            SetWebLoading(false);

            if (e.Result == WebNavigationResult.Cancel)
                return;

            if (e.Result == WebNavigationResult.Failure || e.Result == WebNavigationResult.Timeout)
            {
                _loginPageReady = false;
                Probe($"NAVIGATED FAILED ({e.Result}) {url}");
                if (_autoMode)
                {
                    _autoVerdictReached = true;
                    var msg = e.Result == WebNavigationResult.Timeout
                        ? "Connection to MyAnimeList timed out. Check your internet and try again."
                        : "Could not reach MyAnimeList. Check your internet connection and try again.";
                    FailAuto(msg);
                    return;
                }
                if (WebOverlay.IsVisible)
                {
                    WebEmptyState.IsVisible = true;
                }
                return;
            }

            if (url.StartsWith("https://myanimelist.net") && !url.Contains("maloauth") &&
                !url.Contains("/v1/oauth2/"))
            {
                // Loaded pages are the reliable moment: the login response Set-Cookie is already
                // applied by the time the navigation completes.
                CaptureSessionCookies(url);
            }
            Probe("NAVIGATED " + url);
            if (url.Contains("login.php"))
                _loginPageReady = true;
            if (!_autoMode && WebOverlay.IsVisible && url.Contains("myanimelist.net", StringComparison.OrdinalIgnoreCase))
                _ = ApplyMobileLayoutToWebOverlayAsync();
#if WINDOWS
            if (IsMalHomeUrl(url) && !_oauthInFlight)
            {
                if (_autoMode && !_autoSubmitted)
                {
                    Probe("Windows OnAuthNavigated home: stale session before submit. Purging and reloading form.");
                    _ = Task.Run(async () =>
                    {
                        await ClearWindowsMalSessionAsync();
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            _ = LoadCleanLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                        });
                    });
                    return;
                }

                Probe($"Windows OnAuthNavigated for home URL: {url} (_autoMode={_autoMode}, _autoSubmitted={_autoSubmitted}). Triggering OAuth flow.");
                _oauthInFlight = true;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(500);
                    var jar = await CaptureSessionCookiesWindowsAsync("home-navigated");
                    Probe($"Windows OnAuthNavigated home: cookies captured, len={jar?.Length ?? 0}");
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        NavigateToOAuthAuthorize();
                    });
                });
                return;
            }
            if (!_autoMode && !_oauthInFlight && !url.Contains("login.php") && !url.Contains("register.php") &&
                url.StartsWith("https://myanimelist.net") && !url.Contains("/v1/oauth2/"))
            {
                _ = Task.Run(async () =>
                {
                    var jar = await CaptureSessionCookiesWindowsAsync("navigated manual check");
                    if (jar != null && (jar.Contains("is_logged_in=1") || jar.Contains("MAL_SESSION")))
                    {
                        Probe("Windows: detected logged-in cookies in manual mode on " + url + ". Triggering OAuth flow.");
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            if (_oauthInFlight) return;
                            NavigateToOAuthAuthorize();
                        });
                    }
                });
            }
#endif
#if !WINDOWS
            if (!_autoMode && !_oauthInFlight && !url.Contains("login.php") && !url.Contains("register.php") &&
                url.StartsWith("https://myanimelist.net") && !url.Contains("/v1/oauth2/") &&
                !url.Contains("dialog/authorization") && !url.Contains("submission/authorization"))
            {
                var jar = global::Android.Webkit.CookieManager.Instance.GetCookie("https://myanimelist.net");
                if (!string.IsNullOrEmpty(jar) && (jar.Contains("is_logged_in=1") || jar.Contains("MAL_SESSION")))
                {
                    Probe("Android: detected logged-in cookies in manual mode on " + url + ". Triggering OAuth flow.");
                    CaptureSessionCookies(url);
                    NavigateToOAuthAuthorize();
                    return;
                }
            }
#endif
            if (!_autoMode)
                return;
            // Hard guarantee: while we drive the sign-in ourselves, MyAnimeList's pages are
            // never on screen. Whatever it renders - the privacy wall, the consent screen,
            // a 400 - stays behind our own form.
            WebOverlay.IsVisible = false;
            if (!url.Contains("login.php"))
            {
                // Landing back on any /login URL after a submit is MAL bouncing us, and the page
                // itself says why: a captcha, a rate limit, or the credentials. Never call it a bad
                // password from the URL alone; the diagnosis below reads the actual text.
                if (_autoSubmitted && url.Contains("login"))
                {
                    _ = DiagnoseReturnToLoginAsync();
                    return;
                }
                if (!_oauthInFlight && !url.Contains("oauth") && !url.Contains("dialog") && !url.Contains("submission"))
                {
                    _ = InspectAndFailIfErrorAsync();
                }
                if ((url.Contains("dialog/authorization") || url.Contains("/v1/oauth2/authorize")) && _autoMode)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var dom = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(
                                "(function(){ return (document.title||'') + ' >> ' + (document.body ? document.body.innerText.slice(0, 300) : ''); })()"));
                            Probe("OAUTH DOM: " + dom);
                        }
                        catch { }
                    });

                    if (!_consentClicked && !_consentInFlight)
                    {
                        _consentInFlight = true;
                        _ = AcceptConsentOrFallBackAsync();
                    }
                }
                if (url.Contains("submission/authorization"))
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var dom = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(
                                "(function(){ return (document.title||'') + ' >> ' + (document.body ? document.body.innerText.slice(0, 300) : ''); })()"));
                            Probe("SUBMISSION DOM: " + dom);
                        }
                        catch { }
                    });
                }
                return;
            }
            if (_autoSubmitted)
            {
                // Only a page that came BACK to the form is a failed sign-in to diagnose. This
                // branch also fires for the pages a successful sign-in travels through, and running
                // the classifier on those is what produced "wrong username or password" for a
                // password that had been accepted.
                if (!IsLoginFormUrl(url) || _oauthInFlight)
                {
                    Probe("diagnose not run: " + url);
                    return;
                }

                _ = DiagnoseReturnToLoginAsync();
                return;
            }
            _ = AutoFillAndSubmitAsync();
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// MyAnimeList answers a rejected sign-in with its own error page ("400 Bad Request -
    /// please return to the previous screen"). Rendering it and then bouncing back to
    /// login.php is what made the user stare at MAL's site, so the page is inspected while
    /// it is still hidden and reported through our own message instead.
    /// </summary>
    private async Task InspectAndFailIfErrorAsync()
    {
        try
        {
            if (_oauthInFlight)
                return;

            var js = "(function(){"
                + "var t=(document.title||'')+' '+(document.body?document.body.innerText:'');"
                + "if(/too many requests|rate limit|slow down|429/i.test(t))return 'throttled';"
                + "if(/400\\s*bad request|bad request|403|forbidden|access denied|error occurred|500|502|503|504|service unavailable/i.test(t))return 'error';"
                + "if(/we value your privacy/i.test(t))return 'wall';"
                + "return 'ok';})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe("page check=" + result);
            if (result == null)
                return;
            if (!_autoMode || _oauthInFlight)
                return;
            if (result.Contains("wall"))
            {
                if (await TryClickButtonAsync("privacy", "privacy", "agree", "accept", "i agree", "allow", "accept all"))
                    ShowBusy(true, "Accepting MyAnimeList's privacy notice…");
                return;
            }
            if (result.Contains("throttled"))
            {
                _autoVerdictReached = true;
                WebOverlay.IsVisible = false;
                FallbackToManual("MyAnimeList is rate limiting requests. Wait a moment and try again.");
                return;
            }
            if (!result.Contains("error"))
                return;
            _autoVerdictReached = true;
            WebOverlay.IsVisible = false;
            FailAuto("MyAnimeList returned an error. Try again or use the MyAnimeList site instead.");
        }
        catch (Exception)
        {
        }
    }

    private async Task AutoFillAndSubmitAsync()
    {
        try
        {
            await AutoFillAndSubmitAsync(_autoCts?.Token ?? CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            FallbackToManual("Could not fill the login form. Tap \"Use the MyAnimeList site instead\" below.");
        }
    }

    /// <summary>
    ///     Whether the login form is actually on screen, as opposed to the URL still naming it.
    ///     <para>
    ///     A rejected sign-in leaves MyAnimeList's error page loaded, and the bounce back to
    ///     login.php keeps the word in the URL with no form behind it. Deciding from the URL meant
    ///     autofilling a page that had no fields, which is where the endless "could not fill the
    ///     login form" came from.
    ///     </para>
    /// </summary>
    private async Task<bool> IsLoginFormOnScreenAsync()
    {
        try
        {
            const string js =
                "(function(){return (document.querySelector('input[name=\"user_name\"]')"
                + "||document.querySelector('input[type=\"text\"]'))"
                + "&&(document.querySelector('input[name=\"password\"]')"
                + "||document.querySelector('input[type=\"password\"]')))?'yes':'no';})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            return result != null && result.Contains("yes");
        }
        catch (Exception)
        {
            return false;
        }
    }
}
