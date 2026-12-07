using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
#if WINDOWS
    private void EnsureWindowsWebViewConfigured()
    {
        try
        {
            if (AuthWebView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 platform)
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        if (platform.CoreWebView2 == null)
                        {
                            await platform.EnsureCoreWebView2Async();
                        }
                    }
                    catch (Exception ex)
                    {
                        Probe("Windows EnsureWindowsWebViewConfigured failed: " + ex.Message);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Probe("Windows EnsureWindowsWebViewConfigured error: " + ex.Message);
        }
    }

    private async Task<string> CaptureSessionCookiesWindowsAsync(string caller = "")
    {
        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                if (AuthWebView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 platform)
                {
                    if (platform.CoreWebView2 == null)
                    {
                        await platform.EnsureCoreWebView2Async();
                    }

                    if (platform.CoreWebView2 != null)
                    {
                        var cookieManager = platform.CoreWebView2.CookieManager;
                        var cookieList = await cookieManager.GetCookiesAsync("https://myanimelist.net");
                        if (cookieList != null && cookieList.Count > 0)
                        {
                            var jar = string.Join("; ", cookieList.Select(c => $"{c.Name}={c.Value}"));
                            if (!string.IsNullOrWhiteSpace(jar))
                            {
                                var hasSession = jar.Contains("MAL_SESSION") || jar.Contains("is_logged_in") ||
                                                 jar.Contains("m_flag") || jar.Contains("token=");
                                if (_cookies == null || jar.Length >= _cookies.Length || hasSession)
                                {
                                    _cookies = jar;
                                    Probe($"Windows captured cookies ({caller}): count={cookieList.Count}, len={jar.Length}, hasSession={hasSession}");
                                }
                                return _cookies;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Probe("Windows CaptureSessionCookiesWindowsAsync error: " + ex.Message);
            }
            return _cookies;
        });
    }

    private async Task ClearWindowsMalSessionAsync()
    {
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                if (AuthWebView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 platform)
                {
                    if (platform.CoreWebView2 == null)
                    {
                        await platform.EnsureCoreWebView2Async();
                    }
                    if (platform.CoreWebView2 != null)
                    {
                        var cookieManager = platform.CoreWebView2.CookieManager;
                        var cookieList = await cookieManager.GetCookiesAsync("https://myanimelist.net");
                        foreach (var c in cookieList)
                        {
                            if (c.Name.Contains("MAL_SESSION", StringComparison.OrdinalIgnoreCase) ||
                                c.Name.Contains("is_logged_in", StringComparison.OrdinalIgnoreCase) ||
                                c.Name.Contains("m_flag", StringComparison.OrdinalIgnoreCase) ||
                                c.Name.Contains("MALSESSIONID", StringComparison.OrdinalIgnoreCase) ||
                                c.Name.Contains("token", StringComparison.OrdinalIgnoreCase))
                            {
                                cookieManager.DeleteCookie(c);
                            }
                        }
                        Probe("Windows cleared MAL session blocker cookies");
                    }
                }
            }
            catch (Exception ex)
            {
                Probe("Windows ClearWindowsMalSessionAsync error: " + ex.Message);
            }
        });
    }

    private async Task PurgeAllWindowsCookiesAsync()
    {
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                if (AuthWebView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 platform)
                {
                    if (platform.CoreWebView2 == null)
                    {
                        await platform.EnsureCoreWebView2Async();
                    }
                    if (platform.CoreWebView2 != null)
                    {
                        var cookieManager = platform.CoreWebView2.CookieManager;
                        var cookieList = await cookieManager.GetCookiesAsync("https://myanimelist.net");
                        foreach (var c in cookieList)
                        {
                            cookieManager.DeleteCookie(c);
                        }
                        Probe("Windows purged all cookies");
                    }
                }
            }
            catch (Exception ex)
            {
                Probe("Windows PurgeAllWindowsCookiesAsync error: " + ex.Message);
            }
        });
    }

    private static bool IsMalHomeUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return false;
        var trimmed = url.TrimEnd('/');
        return trimmed == "https://myanimelist.net" ||
               url.StartsWith("https://myanimelist.net/?", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("https://myanimelist.net/#", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("https://myanimelist.net/index.php", StringComparison.OrdinalIgnoreCase);
    }
#endif

#if !WINDOWS
    private static bool IsMalHomeUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return false;
        var trimmed = url.TrimEnd('/');
        return trimmed == "https://myanimelist.net" ||
               url.StartsWith("https://myanimelist.net/?", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("https://myanimelist.net/#", StringComparison.OrdinalIgnoreCase) ||
               url.StartsWith("https://myanimelist.net/index.php", StringComparison.OrdinalIgnoreCase);
    }
#endif
}
