using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage : ContentPage
{
    /// <summary>
    ///     There is nothing behind this page. The app is unusable without a sign-in, so back must
    ///     never pop into an empty shell: it either stays here or, once signed in, leaves for the
    ///     start tab. Android's default would pop past the login route and land on the blank Shell
    ///     root, which is what "going back leaves the app empty" was.
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
        try
        {
            // A sign-in already in progress owns the screen; going back should not yank the WebView
            // out from under it either.
            if (_autoMode)
                return true;

            if (!Credentials.Authenticated)
                return true;

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var route = (Settings.DefaultMenuTab ?? "anime") switch
                    {
                        "discover" => "//discover",
                        "manga" => "//manga",
                        _ => "//anime"
                    };
                    if (Shell.Current is AppShell appShell)
                        await appShell.SwitchRootTabAsync(route);
                    else
                        await Shell.Current.GoToAsync(route);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("LogIn", "MALPLUS login back nav failed: " + ex.Message);
                }
            });
        }
        catch (Exception)
        {
        }

        // Always handled: there is no page behind this one worth revealing.
        return true;
    }

    private bool _initialized;
    private bool _autoMode;
    private bool _autoSubmitted;
    private bool _loginPageReady;
    private string _autoUser = string.Empty;
    private string _autoPass = string.Empty;
    private CancellationTokenSource _autoCts;
    private volatile bool _consentInFlight;
    private volatile bool _consentClicked;

    private LogInViewModel Vm => (LogInViewModel)BindingContext;

    public LogInPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.LogIn;

        // Signing out from anywhere has to land back here. The view model cannot navigate itself
        // (Core is platform independent), so it raises the request and this page, which is already
        // the login page, just needs to be there to receive it.
        Vm.LogOutRequested += OnLogOutRequested;
#if ANDROID || WINDOWS
        AuthWebView.HandlerChanged += OnAuthWebViewHandlerChanged;
#endif
    }

    private async void OnLogOutRequested(object sender, EventArgs e)
    {
        // Already on the login page: nothing to navigate to, and popping here would leave the app.
        await Task.CompletedTask;
    }

    private void OnEntryHandlerChanged(object sender, EventArgs e)
    {
#if ANDROID
        try
        {
            if (sender is Entry entry && entry.Handler?.PlatformView is global::Android.Widget.EditText edit)
            {
                edit.Background = null;
                edit.SetPadding(0, 0, 0, 0);
                edit.Gravity = global::Android.Views.GravityFlags.CenterVertical |
                               global::Android.Views.GravityFlags.Start;
            }
        }
        catch { }
#endif
    }

    private void StripEntryUnderlines()
    {
#if ANDROID
        try
        {
            if (UserEntry?.Handler?.PlatformView is global::Android.Widget.EditText userEdit)
            {
                userEdit.Background = null;
                userEdit.SetPadding(0, 0, 0, 0);
                userEdit.Gravity = global::Android.Views.GravityFlags.CenterVertical |
                                   global::Android.Views.GravityFlags.Start;
            }
            if (PassEntry?.Handler?.PlatformView is global::Android.Widget.EditText passEdit)
            {
                passEdit.Background = null;
                passEdit.SetPadding(0, 0, 0, 0);
                passEdit.Gravity = global::Android.Views.GravityFlags.CenterVertical |
                                   global::Android.Views.GravityFlags.Start;
            }
        }
        catch { }
#endif
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        StripEntryUnderlines();
        try
        {
            if (!Credentials.Authenticated)
                ShowBusy(false, null);
            Vm.Init();
        }
        catch (Exception)
        {
        }
        if (_initialized)
            return;
        _initialized = true;
        try
        {
#if ANDROID
            Android.Webkit.CookieManager.Instance.SetAcceptCookie(true);
#elif WINDOWS
            EnsureWindowsWebViewConfigured();
#endif
            // Always, not only when unauthenticated. Tokens and cookies are independent: a sign-out
            // whose cookie deletion had not landed yet leaves Credentials.Authenticated false with
            // the previous MAL_SESSION still in the jar, and login.php then redirects straight to
            // the home page of that account instead of showing a form. Cleaning on every entry into
            // the login page is what makes "sign in as somebody else" actually mean somebody else.
            _ = LoadCleanLoginFormAsync(CancellationToken.None);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    ///     The only sign-in button. The typed credentials are filled into MyAnimeList's own login
    ///     form inside the WebView, and everything after that (privacy notice, OAuth consent, token
    ///     exchange) is accepted on the user's behalf, so the app ends up holding a real session
    ///     without ever showing a MAL page.
    /// </summary>
    private async void OnAutoSignInClicked(object sender, EventArgs e)
    {
        try
        {
            var user = (UserEntry.Text ?? string.Empty).Trim();
            var pass = PassEntry.Text ?? string.Empty;
            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
            {
                ShowStatus("Enter your MyAnimeList username and password.", isError: true);
                return;
            }
            _autoUser = user;
            _autoPass = pass;
            _autoMode = true;
            _autoSubmitted = false;
            _oauthInFlight = false;
            _autoVerdictReached = false;
            _leftLoginForm = null;
            _consentInFlight = false;
            _consentClicked = false;
            _cookies = null;
            LoginForm.IsEnabled = false;
            ShowBusy(true, "Connecting to MyAnimeList…");
#if ANDROID
            Android.Webkit.CookieManager.Instance.SetAcceptCookie(true);
#endif
            _autoCts?.Cancel();
            _autoCts = new CancellationTokenSource();
            _ = AutoTimeoutAsync(_autoCts.Token);
            if (_loginPageReady && AuthWebView.Source is UrlWebViewSource { Url: string readyUrl }
                && readyUrl.Contains("login.php"))
            {
                // The URL is not proof that the form is on screen. After a rejected sign-in MAL
                // leaves the WebView on its own error page and a later bounce back to login.php
                // keeps "login.php" in the URL with nothing to fill, so the autofill ran against a
                // page without fields and reported "could not fill the login form" for as long as
                // the user kept tapping. Ask the DOM, which is the only thing that knows.
                var onForm = await IsLoginFormOnScreenAsync();
                if (onForm)
                    _ = AutoFillAndSubmitAsync();
                else
                    _ = LoadCleanLoginFormAsync(_autoCts.Token);
            }
            else
            {
                // Always from a clean jar. A live session redirects login.php to the consent page,
                // where there is no form to fill, and the app then asks for consent and returns a
                // token for whatever account that cookie belonged to instead of the one typed.
                _ = LoadCleanLoginFormAsync(_autoCts.Token);
            }
        }
        catch (Exception)
        {
            ResetToForm("Could not start login. Try again.");
        }
    }

    private void OnUserEntryCompleted(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PassEntry.Text))
            PassEntry.Focus();
        else
            OnAutoSignInClicked(sender, e);
    }

    private void OnPassEntryCompleted(object sender, EventArgs e)
    {
        OnAutoSignInClicked(sender, e);
    }

    /// <summary>
    ///     Reloads the form without touching the jar. Only for the case where the form is already
    ///     loaded and just needs a refresh; anything that starts a sign-in goes through
    ///     LoadCleanLoginFormAsync instead, which clears the MAL session first.
    /// </summary>
    private async Task LoadLoginFormAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(400, token);
            NavigateToLoginPhp();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
    }

    private void NavigateToLoginPhp()
    {
        const string loginUrl = "https://myanimelist.net/login.php";
        if (AuthWebView.Source is UrlWebViewSource { Url: string cur } &&
            string.Equals(cur.TrimEnd('/'), loginUrl, StringComparison.OrdinalIgnoreCase))
        {
#if ANDROID
            if (AuthWebView?.Handler?.PlatformView is global::Android.Webkit.WebView androidWebView)
            {
                androidWebView.LoadUrl(loginUrl);
                return;
            }
#elif WINDOWS
            if (AuthWebView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 winWebView && winWebView.CoreWebView2 != null)
            {
                winWebView.CoreWebView2.Navigate(loginUrl);
                return;
            }
#endif
        }
        AuthWebView.Source = new UrlWebViewSource { Url = loginUrl };
    }

    private const string DesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    private void OnAuthWebViewHandlerChanged(object sender, EventArgs e)
    {
        try
        {
#if ANDROID
            // MyAnimeList serves "Google reCAPTCHA is currently blocked" inside the
            // default Android WebView, because the stock WebView user agent is what its
            // bot detection keys on. Presenting a desktop Chrome is what unblocks it.
            var platform = AuthWebView?.Handler?.PlatformView as global::Android.Webkit.WebView;
            if (platform == null)
                return;
            global::Android.Webkit.WebView.SetWebContentsDebuggingEnabled(true);
            var settings = platform.Settings;
            if (settings != null && settings.UserAgentString != DesktopUserAgent)
                settings.UserAgentString = DesktopUserAgent;
            if (settings != null)
            {
                settings.UseWideViewPort = true;
                settings.LoadWithOverviewMode = true;
            }
            if (_lastAppliedUserAgent == null)
                _lastAppliedUserAgent = settings?.UserAgentString;
            var cookies = global::Android.Webkit.CookieManager.Instance;
            cookies.SetAcceptCookie(true);
            cookies.SetAcceptThirdPartyCookies(platform, true);
            _webViewReady = true;

            // The user agent is only read when the page is first loaded, so a login.php that was
            // already requested with the stock agent keeps running with it and renders either a
            // reCAPTCHA wall or nothing at all. Reloading here is what makes the manual sign-in
            // path work: this used to leave a blank white WebView, which read as "the app is
            // broken" and left the user with no way in at all.
            if (_webViewReady && settings != null && _lastAppliedUserAgent != settings.UserAgentString)
            {
                _lastAppliedUserAgent = settings.UserAgentString;
                Probe("user agent changed, reloading the login form");
                var current = AuthWebView.Source;
                if (current is UrlWebViewSource { Url: string u } && u.Contains("login.php"))
                {
                    _loginPageReady = false;
                    _ = LoadLoginFormAsync(_autoCts?.Token ?? CancellationToken.None);
                }
            }
#elif WINDOWS
            EnsureWindowsWebViewConfigured();
#endif
        }
        catch (Exception)
        {
        }
    }


#pragma warning disable CS0414 // Used only in Android code paths; unused on Windows.
    private string _lastAppliedUserAgent;
#pragma warning restore CS0414
#pragma warning disable CS0169 // Used only in Android code paths; unused on Windows.
    private bool _webViewReady;
#pragma warning restore CS0169

    /// <summary>
    /// MAL+ signs in with the username and password the user typed, so the MAL session in
    /// the WebView has to be gone first. With a live session, login.php redirects straight
    /// to the OAuth consent page: the login form never renders, AutoFillAndSubmitAsync
    /// finds no fields, and the app asks for consent and hands over a token for the
    /// previously logged-in account no matter what was typed. The credentials were never
    /// checked, which is exactly the "it signs in with anything" behaviour.
    /// </summary>
/// <summary>
    ///     Drops the MyAnimeList web session from the WebView's cookie jar.
    ///     <para>
    ///     This is not optional. With a live MAL_SESSION cookie, login.php answers with a 302 to
    ///     the OAuth consent page instead of the login form, so the form never renders, the
    ///     automatic fill finds no fields, and the app ends up asking for consent and handing over
    ///     a token for WHATEVER account that cookie belongs to. That is how the app could end up
    ///     showing a session nobody signed into during this build: a cookie left in the jar by an
    ///     earlier attempt, not credentials the user typed.
    ///     </para>
    ///     <para>
    ///     RemoveSessionCookies alone is not enough on Android: MAL_SESSION is written with an
    ///     explicit expiry rather than as a session cookie, so it has to be expired by name, and
    ///     the deletion is asynchronous, so the caller has to pause before reloading the form or
    ///     the still-present cookie wins the race and redirects again.
    ///     </para>
    /// </summary>
    private static void ForgetMalSession()
    {
        // The narrow sweep, not the sign-out one. Before a login the only thing that has to go is
        // the session that makes login.php redirect to the consent page; clearing the whole jar
        // here took out cookies the form and the POST behind it need, and the automatic sign-in
        // started failing for no reason of its own. One implementation, two scopes: the login asks
        // for the blocker, the sign-out command asks for the whole session.
        MALPlus.XShared.Utils.Credentials.ClearMalLoginBlocker();
    }

    /// <summary>
    ///     Loads the login form from a clean jar. The pause is the point: SetCookie and
    ///     RemoveSessionCookies are asynchronous, and reloading before they land re-races the
    ///     redirect that made this whole path unreliable.
    /// </summary>
    private async Task LoadCleanLoginFormAsync(CancellationToken token)
    {
        try
        {
            ForgetMalSession();
#if WINDOWS
            await ClearWindowsMalSessionAsync();
#endif
            await Task.Delay(600, token);
            _loginPageReady = false;
            NavigateToLoginPhp();
        }
        catch (OperationCanceledException)
        {
            // The reload below is the whole point of this method: without it the WebView keeps
            // showing whatever page it had, and after a sign-out that page belongs to the account
            // just signed out of. A cancellation therefore means the form is NOT loaded, and that
            // has to be visible rather than land in an empty catch.
            Probe("clean form load CANCELLED: the form was not reloaded");
        }
        catch (Exception ex)
        {
            Probe("clean form load failed: " + ex.GetType().Name);
        }
    }

    private async Task AutoTimeoutAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            if (_autoMode)
                FallbackToManual("MyAnimeList took too long to respond. Try again or tap \"Use the MyAnimeList site instead\" below.");
        }
        catch (TaskCanceledException)
        {
        }
    }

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
