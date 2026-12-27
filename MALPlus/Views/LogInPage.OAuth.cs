using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
    private static void Probe(string text)
    {
#if DEBUG
        try
        {
            File.AppendAllText(Path.Combine(FileSystem.CacheDirectory, "maui_login_probe.txt"),
                DateTime.UtcNow.ToString("HH:mm:ss") + " " + text + "\n");
        }
        catch
        {
        }
#if ANDROID
        try
        {
            // The probe file lives in the app's cache, which cannot be read without a
            // debuggable build, and a failing sign-in is exactly when the navigation
            // history matters. Logcat is readable from adb.
            Android.Util.Log.Info("MALPlusAuth", text);
        }
        catch
        {
        }
#endif
#endif
    }

    private string _cookies;
#pragma warning disable CS0169 // Used only in Android code paths; unused on Windows.
    private bool _reportedEmptyJar;
#pragma warning restore CS0169

    /// <summary>
    /// Reads the MAL session cookies and keeps the longest blob seen. Only the length is logged,
    /// never the value: these cookies are the website session.
    /// </summary>
    private void CaptureSessionCookies(string url = "")
    {
#if ANDROID
        try
        {
            var jar = Android.Webkit.CookieManager.Instance.GetCookie("https://myanimelist.net");
            if (string.IsNullOrWhiteSpace(jar))
            {
                // The CookieManager applies the Set-Cookie of the login response asynchronously, so
                // on the very first navigation after the form post the jar can still be empty. The
                // capture is retried on every later navigation, so this is not fatal.
                if (!_reportedEmptyJar)
                {
                    _reportedEmptyJar = true;
                }
                return;
            }
            _reportedEmptyJar = false;
            if (_cookies != null && jar.Length <= _cookies.Length)
                return;
            _cookies = jar;
            var hasSession = jar.Contains("MAL_SESSION") || jar.Contains("p MAL_") ||
                             jar.Contains("mal_session") || jar.Contains("token=");
        }
        catch (Exception ex)
        {
        }
#elif WINDOWS
        _ = CaptureSessionCookiesWindowsAsync(url);
#endif
    }

    private void NavigateToOAuthAuthorize()
    {
        try
        {
            _oauthInFlight = true;
            if (!_autoMode)
            {
                OverlayHint.Text = "Review and tap Allow to connect MAL+ to your account";
                OverlayHint.IsVisible = true;
            }
            else
            {
                ShowBusy(true, "Connecting your account…");
            }
            var pkce = Vm.RegeneratePkceChallenge();
            var oauthUrl = "https://myanimelist.net/v1/oauth2/authorize?response_type=code&"
                + "client_id=" + Uri.EscapeDataString(MalOAuthSettings.ClientId) + "&"
                + "state=signin&"
                + $"code_challenge={Uri.EscapeDataString(pkce)}&"
                + "code_challenge_method=plain";
            Probe("NavigateToOAuthAuthorize: " + oauthUrl);
            AuthWebView.Source = oauthUrl;
        }
        catch (Exception ex)
        {
            Probe("NavigateToOAuthAuthorize error: " + ex.Message);
        }
    }

    private void OnAuthNavigating(object sender, WebNavigatingEventArgs e)
    {
        try
        {
            var url = e.Url ?? string.Empty;
            if (url.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                return;

            Probe("NAVIGATING " + url);
#if WINDOWS
            EnsureWindowsWebViewConfigured();
#endif

            // From here until the page commits, the DOM belongs to the page being replaced.
            _navigationInFlight = true;
            if (WebOverlay.IsVisible)
                SetWebLoading(true);

            // MyAnimeList accepting the credentials sends it straight into its own OAuth
            // redirect. Anything after that point is the sign in succeeding, not a form to fill.
            if (url.Contains("/v1/oauth2/authorize", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("dialog/authorization", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("submission/authorization", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("maloauth", StringComparison.OrdinalIgnoreCase))
                _oauthInFlight = true;

            // A submit that navigates away from the login form is the success signal the
            // auto-login is blocked on, and this is the only place that knows it happened.
            if (!IsLoginFormUrl(url))
                _leftLoginForm?.TrySetResult(true);

            if (url.Contains("maloauth?state=signin&error="))
            {
                e.Cancel = true;
                _navigationInFlight = false;
                var msg = url.Contains("access_denied", StringComparison.OrdinalIgnoreCase)
                    ? "Authorization was cancelled. Tap Sign in to try again."
                    : "MyAnimeList did not authorize the connection. Please try again.";
                ResetToForm(msg, isError: true);
                return;
            }
            if (url.Contains("maloauth"))
            {
                // Robust extraction of 'code' query parameter regardless of position
                string code = null;
                var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]code=([^&#]+)");
                if (match.Success)
                    code = Uri.UnescapeDataString(match.Groups[1].Value);

                var hadAuto = _autoMode;
                _autoCts?.Cancel();
                _autoMode = false;
                _autoSubmitted = false;
                _consentInFlight = false;
                _consentClicked = false;
                _autoUser = string.Empty;
                _autoPass = string.Empty;
                try
                {
                    Vm.PasswordInput = string.Empty;
                    PassEntry.Text = string.Empty;
                }
                catch
                {
                }
                MainThread.BeginInvokeOnMainThread(() => WebOverlay.IsVisible = false);
                if (!string.IsNullOrEmpty(code))
                {
                    e.Cancel = true;
                    _navigationInFlight = false;
                    Probe("oauth code captured");
#if WINDOWS
                    ShowBusy(true, "Signing you in…");
                    _ = Task.Run(async () =>
                    {
                        await CaptureSessionCookiesWindowsAsync("maloauth callback");
                        MainThread.BeginInvokeOnMainThread(async () =>
                        {
                            await CompleteSignInAsync(_cookies ?? string.Empty, code);
                        });
                    });
#else
                    // Last chance to pick the session cookies up: by now the whole login round trip
                    // is done, so the jar is guaranteed to hold the MAL session.
                    CaptureSessionCookies("maloauth callback");
                    ShowBusy(true, "Signing you in…");
                    _ = CompleteSignInAsync(_cookies ?? string.Empty, code);
#endif
                }
                else
                {
                    ResetToForm(
                        hadAuto
                            ? "Could not complete the connection. Please try again."
                            : "MyAnimeList did not return an authorization code. Please try again.",
                        isError: true);
                }
                return;
            }
            // Keep the freshest session cookie on every MAL navigation, not only when the redirect
            // lands exactly on the site root: the community endpoints authenticate with these
            // cookies, and missing them is what left the forums dead until the next sign in.
            if (url.StartsWith("https://myanimelist.net") && !url.Contains("maloauth") &&
                !url.Contains("/v1/oauth2/"))
            {
                CaptureSessionCookies(url);
            }
#if WINDOWS
            if (IsMalHomeUrl(url))
            {
                if (_autoMode)
                {
                    if (_oauthInFlight)
                        return;

                    // If auto-mode reached the site root without submitting credentials,
                    // an old session in the cookie jar hijacked the login form redirect.
                    // Purge the stale session and reload the clean login form.
                    if (!_autoSubmitted)
                    {
                        Probe("Auto-mode reached home without submit (stale session). Purging jar and reloading form.");
                        e.Cancel = true;
                        ForgetMalSession();
                        _ = ClearWindowsMalSessionAsync();
                        _ = LoadCleanLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                        return;
                    }

                    // On Windows: DO NOT cancel the 302 navigation abruptly with e.Cancel = true!
                    // Canceling the redirect in WebView2 before Set-Cookie headers are committed
                    // causes the subsequent OAuth authorize request to be sent without session cookies,
                    // which causes MAL to bounce to login.php?from=%2Fdialog%2Fauthorization& and result in 400 Bad Request.
                    // Instead, allow navigation to complete to home; OnAuthNavigated will trigger NavigateToOAuthAuthorize().
                    Probe("Windows reached home URL after submit: " + url + " (_autoMode=" + _autoMode + "). Awaiting commit before OAuth.");
                    return;
                }
                else
                {
                    // Manual mode: user logged in on MAL site. Allow navigation to home to commit cookies.
                    Probe("Windows manual mode reached home page: " + url);
                    return;
                }
            }
#else
            if (IsMalHomeUrl(url))
            {
                if (_autoMode)
                {
                    if (_oauthInFlight)
                        return;

                    // If auto-mode reached the site root without submitting credentials,
                    // an old session in the cookie jar hijacked the login form redirect.
                    // Purge the stale session and reload the clean login form.
                    if (!_autoSubmitted)
                    {
                        Probe("Auto-mode reached home without submit (stale session). Purging jar and reloading form.");
                        e.Cancel = true;
                        _navigationInFlight = false;
                        ForgetMalSession();
                        global::Android.Webkit.CookieManager.Instance.RemoveSessionCookies(null);
                        global::Android.Webkit.CookieManager.Instance.Flush();
                        _ = LoadCleanLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                        return;
                    }

                    e.Cancel = true;
                    _navigationInFlight = false;
                    CaptureSessionCookies();
                    NavigateToOAuthAuthorize();
                    return;
                }
                else
                {
                    // In manual mode (Use the MyAnimeList site instead):
                    // Landing on the home page means the user logged in on the website!
                    // Proceed immediately to OAuth authorization so they can connect MAL+.
                    Probe("Manual mode reached home page. Starting OAuth flow.");
                    e.Cancel = true;
                    _navigationInFlight = false;
                    CaptureSessionCookies();
                    NavigateToOAuthAuthorize();
                    return;
                }
            }
#endif
            if (url.StartsWith("https://myanimelist.net/v1/oauth2/authorize"))
            {
                // In auto-mode, if credentials were not submitted, a leftover session hijacked the redirect.
                // Purge the jar cleanly and reload the form.
                if (_autoMode && !_autoSubmitted)
                {
                    Probe("consent reached without submit: stale session. Purging and reloading form.");
                    _oauthInFlight = false;
                    ForgetMalSession();
#if ANDROID
                    global::Android.Webkit.CookieManager.Instance.RemoveSessionCookies(null);
                    global::Android.Webkit.CookieManager.Instance.Flush();
#elif WINDOWS
                    _ = ClearWindowsMalSessionAsync();
#endif
                    _ = LoadCleanLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                    return;
                }

                if (_autoMode)
                {
                    ShowBusy(true, "Connecting your account…");
                }
                return;
            }

            if (url.StartsWith("https://myanimelist.net/dialog/"))
            {
                if (_autoMode && !_autoSubmitted)
                {
                    Probe("consent reached without submit: stale session. Purging and reloading form.");
                    _oauthInFlight = false;
                    ForgetMalSession();
#if ANDROID
                    global::Android.Webkit.CookieManager.Instance.RemoveSessionCookies(null);
                    global::Android.Webkit.CookieManager.Instance.Flush();
#elif WINDOWS
                    _ = ClearWindowsMalSessionAsync();
#endif
                    _ = LoadCleanLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                    return;
                }

                if (_autoMode)
                {
                    // The credentials were accepted, so MyAnimeList is only asking to let
                    // MAL+ use the account. Keep our UI busy while dialog/authorization loads;
                    // OnAuthNavigated will trigger the approval once the DOM is ready.
                    ShowBusy(true, "Connecting your account…");
                }
                else
                {
                    // In manual mode, display the OAuth consent screen with hint to tap Allow
                    OverlayHint.Text = "Review and tap Allow to connect MAL+ to your account";
                    OverlayHint.IsVisible = true;
                }
                return;
            }

            if (url.StartsWith("https://myanimelist.net/submission/")
                || url.Contains("submission/authorization"))
            {
                Probe("OAuth submission in progress: " + url);
                _oauthInFlight = true;
                return;
            }

            // Allow all legitimate MAL URLs and auth providers so nothing in the auth flow is blocked
            if (url.Contains("myanimelist.net")
                || url.Contains("consent") || url.Contains("quantcast") || url.Contains("sourcepoint")
                || url.Contains("privacy-mgmt") || url.Contains("trustarc") || url.Contains("cookielaw")
                || url.Contains("google") || url.Contains("facebook") || url.Contains("apple")
                || url.StartsWith("https://api.twitter") || url.StartsWith("https://accounts.google")
                || url.StartsWith("https://accounts.youtube"))
            {
                return;
            }

            e.Cancel = true;
            _navigationInFlight = false;
            AuthWebView.Source = "https://myanimelist.net/login.php";
        }
        catch (Exception)
        {
        }
    }

    private async Task CompleteSignInAsync(string cookies, string code)
    {
        try
        {
            LoginForm.IsEnabled = false;
            var (success, error) = await Vm.SignInAsync(cookies, code);
            if (!success)
                ResetToForm(string.IsNullOrWhiteSpace(error) ? "Unable to sign in. Please try again." : error, isError: true);
        }
        catch (Exception)
        {
            ResetToForm("Unable to sign in. Please try again.", isError: true);
        }
    }
}
