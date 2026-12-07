using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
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
#if DEBUG
            global::Android.Webkit.WebView.SetWebContentsDebuggingEnabled(true);
#endif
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
}
