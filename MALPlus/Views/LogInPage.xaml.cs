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





}
