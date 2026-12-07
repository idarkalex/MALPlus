using System.Net;
using System.Text.RegularExpressions;
#if ANDROID
using Android.Webkit;
#endif

namespace MALPlus.Services;

public static class VideoWebViewHelper
{
    // Never youtube.com: YouTube refuses to configure a player whose own origin is
    // youtube.com (error 152/153, onReady then onError in the same millisecond).
    // myanimelist.net is the v2 base and is known to work.
    private const string PlaybackBaseUrl = "https://myanimelist.net";

    private const string ChromeUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    private static readonly HttpClient SearchClient = new HttpClient(
        new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        })
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    /// <summary>
    ///     Set by an open video overlay so the Android back gesture closes the player instead of
    ///     navigating away from the page underneath. Returns true when it consumed the back.
    ///     MAUI 7 has no Page.BackButtonPressed and a SwipeGestureRecognizer never sees the drag
    ///     because the WebView child consumes it, so MainActivity.OnBackPressed routes here.
    /// </summary>
    public static Func<bool> BackHandler { get; set; }

    public static global::Android.Webkit.WebView ActivePlatformWebView { get; set; }

#if ANDROID
    private static LoggingWebChromeClient CurrentChromeClient { get; set; }
#endif

    public static bool TryExitCustomView()
    {
#if ANDROID
        if (CurrentChromeClient != null && CurrentChromeClient.HasFullscreenView)
        {
            CurrentChromeClient.ExitCustomView();
            return true;
        }
#endif
        return false;
    }

    public static void ToggleFullscreen()
    {
        if (FullscreenVideo.IsActive)
        {
            if (TryExitCustomView())
                return;
            FullscreenVideo.Exit();
        }
        else
        {
            FullscreenVideo.Enter();
        }
    }

#if ANDROID
    public static void RequestWebViewFullscreen()
    {
        var wv = ActivePlatformWebView;
        if (wv == null) return;
        wv.Post(() =>
        {
            try
            {
                wv.EvaluateJavascript(
                    "(function(){" +
                    "try{" +
                    "  var el = document.getElementById('video') || document.querySelector('video') || document.getElementById('player') || document.querySelector('iframe');" +
                    "  if (el) {" +
                    "    if (el.requestFullscreen) { el.requestFullscreen(); }" +
                    "    else if (el.webkitRequestFullscreen) { el.webkitRequestFullscreen(); }" +
                    "  }" +
                    "}catch(e){ console.log('REQ_FS_ERR: ' + e); }" +
                    "})()",
                    null);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "RequestWebViewFullscreen failed: " + ex.Message);
            }
        });
    }
#else
    public static void RequestWebViewFullscreen() { }
#endif

#if ANDROID
    public static void ConfigurePlatformView(global::Android.Views.View platformView)
    {
        if (platformView is not global::Android.Webkit.WebView wv) return;
        try
        {
            ActivePlatformWebView = wv;
            wv.SetBackgroundColor(global::Android.Graphics.Color.Black);
            wv.SetLayerType(global::Android.Views.LayerType.Hardware, null);
            wv.Settings.JavaScriptEnabled = true;
            wv.Settings.DomStorageEnabled = true;
            wv.Settings.MediaPlaybackRequiresUserGesture = false;
            // YouTube needs third-party cookies to authenticate video streams (blocked by default on Android 13+)
            global::Android.Webkit.CookieManager.Instance.SetAcceptThirdPartyCookies(wv, true);
            var chromeClient = new LoggingWebChromeClient();
            CurrentChromeClient = chromeClient;
            wv.SetWebChromeClient(chromeClient);
            // A client of our own, so a media element's error reaches the app. The stock client swallows
            // it and the overlay is left on a black splash with nothing able to answer, which is what made
            // a refusal look like a broken player instead of a file worth asking for again.
            wv.SetWebViewClient(new InlineVideoWebViewClient());
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "ConfigurePlatformView: " + ex.GetType().Name);
        }
    }
#else
    public static void ConfigurePlatformView(object platformView) { }
#endif

    /// <summary>
    ///     Must be called AFTER assigning <c>Source</c>. MAUI's WebView handler re-applies the
    ///     platform settings on every source update and puts
    ///     <c>MediaPlaybackRequiresUserGesture</c> back to true, which blocked the
    ///     <c>&lt;video&gt;</c> autoplay and left Chromium's grey placeholder up forever
    ///     (readyState 0, 0:00 / 0:00, no frames).
    /// </summary>
    public static void ApplyMediaSettings(global::Microsoft.Maui.Controls.WebView webView)
    {
#if ANDROID
        if (webView?.Handler?.PlatformView is not global::Android.Webkit.WebView wv) return;
        try
        {
            wv.Settings.MediaPlaybackRequiresUserGesture = false;
            wv.Settings.AllowFileAccessFromFileURLs = true;
            wv.Settings.AllowContentAccess = true;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "ApplyMediaSettings: " + ex.GetType().Name);
        }
#elif WINDOWS
        AttachWindowsMediaBehavior(webView);
#endif
    }

    /// <summary>
    ///     The player WebView every overlay/inline host starts from: full-bleed black surface
    ///     with Windows media behaviour attached. Placement (grid row/span, container) stays
    ///     with the host page, as does Android handler wiring, which differs per page.
    /// </summary>
    public static global::Microsoft.Maui.Controls.WebView CreatePlayerWebView()
    {
        var webView = new global::Microsoft.Maui.Controls.WebView
        {
            HorizontalOptions = global::Microsoft.Maui.Controls.LayoutOptions.Fill,
            VerticalOptions = global::Microsoft.Maui.Controls.LayoutOptions.Fill,
            BackgroundColor = global::Microsoft.Maui.Graphics.Colors.Black
        };
#if WINDOWS
        AttachWindowsMediaBehavior(webView);
#endif
        return webView;
    }

#if WINDOWS
    private const string PlayerVirtualUrlPrefix = "https://myanimelist.net/__malplus_player__";
    private static int _winPlayerSeq;

    private sealed class WinPlayerState
    {
        public string CurrentHtml;
        public string UserAgent;
        public bool HandlerHooked;
        public Action MouseMoved;
        public WeakReference<Microsoft.Web.WebView2.Core.CoreWebView2> HookedCore;
        public WeakReference<Microsoft.UI.Xaml.Controls.WebView2> EnsuredWv2;
        public WeakReference<Microsoft.UI.Xaml.Controls.WebView2> LoadedHookedWv2;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.Maui.Controls.WebView, WinPlayerState> WinPlayerStates = new();

#if WINDOWS
    /// <summary>
    ///     Overrides the WebView2 user agent. Needed by the article reader: ANN's image CDN
    ///     answers 403 to every Edge user agent (the WebView2 default) and 200 to a plain
    ///     Chrome one, which is why the pictures inside ANN stories never loaded.
    /// </summary>
    public static void SetWindowsUserAgent(global::Microsoft.Maui.Controls.WebView webView, string userAgent)
    {
        if (webView == null || string.IsNullOrWhiteSpace(userAgent))
            return;

        var state = WinPlayerStates.GetOrCreateValue(webView);
        state.UserAgent = userAgent;
        AttachWindowsMediaBehavior(webView);

        try
        {
            if (webView.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 wv2 &&
                wv2.CoreWebView2 != null)
                wv2.CoreWebView2.Settings.UserAgent = userAgent;
        }
        catch { }
    }
#endif

    public static void LoadSource(global::Microsoft.Maui.Controls.WebView webView, string url, bool autoplay = true)
    {
        if (webView == null)
            return;
#if WINDOWS
        LoadHtml(webView, BuildPlayerHtml(url, autoplay));
#else
        webView.Source = BuildSource(url, autoplay);
        ApplyMediaSettings(webView);
#endif
    }

    public static void LoadLoadingHtml(global::Microsoft.Maui.Controls.WebView webView)
    {
        if (webView == null)
            return;
#if WINDOWS
        LoadHtml(webView, BuildLoadingHtml());
#else
        webView.Source = new HtmlWebViewSource { Html = BuildLoadingHtml(), BaseUrl = PlaybackBaseUrl };
#endif
    }

    public static void LoadHtml(global::Microsoft.Maui.Controls.WebView webView, string html)
    {
        if (webView == null)
            return;
        var state = WinPlayerStates.GetOrCreateValue(webView);
        state.CurrentHtml = html ?? string.Empty;
        AttachWindowsMediaBehavior(webView);
        NavigateWindowsPlayer(webView, state);
    }

    private static void NavigateWindowsPlayer(global::Microsoft.Maui.Controls.WebView webView, WinPlayerState state)
    {
        try
        {
            if (webView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 wv2 && wv2.CoreWebView2 != null)
            {
                var seq = System.Threading.Interlocked.Increment(ref _winPlayerSeq);
                wv2.CoreWebView2.Navigate($"{PlayerVirtualUrlPrefix}?v={seq}");
            }
        }
        catch { }
    }

    private static void HookWindowsCore(
        global::Microsoft.Maui.Controls.WebView webView,
        Microsoft.Web.WebView2.Core.CoreWebView2 core,
        WinPlayerState state)
    {
        if (core == null)
            return;
        if (state.HookedCore != null && state.HookedCore.TryGetTarget(out var existingCore) && ReferenceEquals(existingCore, core))
            return;
        state.HookedCore = new WeakReference<Microsoft.Web.WebView2.Core.CoreWebView2>(core);

        try
        {
            if (!string.IsNullOrEmpty(state.UserAgent))
                core.Settings.UserAgent = state.UserAgent;
        }
        catch { }

        core.AddWebResourceRequestedFilter(
            PlayerVirtualUrlPrefix + "*",
            Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            "*youtube*",
            Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);

        core.WebResourceRequested += async (_, args) =>
        {
            var uri = args.Request?.Uri ?? string.Empty;
            if (uri.StartsWith(PlayerVirtualUrlPrefix, StringComparison.Ordinal))
            {
                var docHtml = string.IsNullOrEmpty(state.CurrentHtml) ? BuildLoadingHtml() : state.CurrentHtml;
                var deferral = args.GetDeferral();
                try
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(docHtml);
                    var ras = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
                    using (var writer = new global::Windows.Storage.Streams.DataWriter(ras))
                    {
                        writer.WriteBytes(bytes);
                        await writer.StoreAsync();
                        writer.DetachStream();
                    }
                    ras.Seek(0);
                    args.Response = core.Environment.CreateWebResourceResponse(
                        ras,
                        200,
                        "OK",
                        "Content-Type: text/html; charset=utf-8\nCache-Control: no-store");
                }
                catch { }
                finally
                {
                    deferral.Complete();
                }
                return;
            }

            try
            {
                if (uri.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                    uri.Contains("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase))
                {
                    if (!args.Request.Headers.Contains("Referer"))
                        args.Request.Headers.SetHeader("Referer", "https://myanimelist.net/");
                }
            }
            catch { }
        };

        core.NewWindowRequested += (s, args) =>
        {
            try
            {
                args.Handled = true;
                if (!string.IsNullOrWhiteSpace(args.Uri))
                    s.Navigate(args.Uri);
            }
            catch { }
        };

        core.WebMessageReceived += (_, args) =>
        {
            try
            {
                var msg = args.TryGetWebMessageAsString();
                if (string.Equals(msg, "MOUSEMOVE", StringComparison.Ordinal))
                    state.MouseMoved?.Invoke();
            }
            catch { }
        };

        if (!string.IsNullOrEmpty(state.CurrentHtml))
            NavigateWindowsPlayer(webView, state);
    }

    private sealed class AutoHideControlsState
    {
        public bool PointerInsideControls;
        public CancellationTokenSource HideCts;
        public bool Hooked;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<global::Microsoft.Maui.Controls.View, AutoHideControlsState> AutoHideStates = new();

    public static void ShowDesktopControlsTemporarily(global::Microsoft.Maui.Controls.View controls)
    {
        if (controls == null)
            return;

        var st = AutoHideStates.GetOrCreateValue(controls);
        st.HideCts?.Cancel();
        st.HideCts?.Dispose();
        st.HideCts = new CancellationTokenSource();
        var token = st.HideCts.Token;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            controls.InputTransparent = false;
            controls.Opacity = 1;
        });

        _ = System.Threading.Tasks.Task.Delay(2200, token).ContinueWith(t =>
        {
            if (t.IsCanceled)
                return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (token.IsCancellationRequested || st.PointerInsideControls)
                    return;
                controls.Opacity = 0;
                controls.InputTransparent = true;
            });
        });
    }

    public static void AttachDesktopAutoHideControls(
        global::Microsoft.Maui.Controls.View overlayRoot,
        global::Microsoft.Maui.Controls.View controls,
        global::Microsoft.Maui.Controls.WebView webView = null)
    {
        if (overlayRoot == null || controls == null)
            return;

        if (webView != null && WinPlayerStates.TryGetValue(webView, out var playerState))
            playerState.MouseMoved = () => ShowDesktopControlsTemporarily(controls);
        else if (webView != null)
            WinPlayerStates.GetOrCreateValue(webView).MouseMoved = () => ShowDesktopControlsTemporarily(controls);

        var st = AutoHideStates.GetOrCreateValue(controls);
        if (st.Hooked)
            return;
        st.Hooked = true;

        void HookRoot()
        {
            if (overlayRoot.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement rootEl)
            {
                rootEl.PointerMoved += (_, _) => ShowDesktopControlsTemporarily(controls);
                rootEl.PointerEntered += (_, _) => ShowDesktopControlsTemporarily(controls);
                rootEl.PointerExited += (_, _) =>
                {
                    if (!st.PointerInsideControls)
                        ShowDesktopControlsTemporarily(controls);
                };
            }
        }

        void HookControls()
        {
            if (controls.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement ctrlEl)
            {
                ctrlEl.PointerEntered += (_, _) =>
                {
                    st.PointerInsideControls = true;
                    st.HideCts?.Cancel();
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        controls.InputTransparent = false;
                        controls.Opacity = 1;
                    });
                };
                ctrlEl.PointerExited += (_, _) =>
                {
                    st.PointerInsideControls = false;
                    ShowDesktopControlsTemporarily(controls);
                };
                ctrlEl.GotFocus += (_, _) =>
                {
                    st.PointerInsideControls = true;
                    st.HideCts?.Cancel();
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        controls.InputTransparent = false;
                        controls.Opacity = 1;
                    });
                };
                ctrlEl.LostFocus += (_, _) =>
                {
                    st.PointerInsideControls = false;
                    ShowDesktopControlsTemporarily(controls);
                };
            }
        }

        overlayRoot.HandlerChanged += (_, _) => HookRoot();
        controls.HandlerChanged += (_, _) => HookControls();
        HookRoot();
        HookControls();
    }

    private static async System.Threading.Tasks.Task EnsureCoreAndHookAsync(
        global::Microsoft.Maui.Controls.WebView webView,
        Microsoft.UI.Xaml.Controls.WebView2 wv2,
        WinPlayerState state)
    {
        try
        {
            await wv2.EnsureCoreWebView2Async();
            if (wv2.CoreWebView2 != null)
                HookWindowsCore(webView, wv2.CoreWebView2, state);
        }
        catch
        {
            if (state.EnsuredWv2 != null && state.EnsuredWv2.TryGetTarget(out var current) && ReferenceEquals(current, wv2))
                state.EnsuredWv2 = null;
        }
    }


    public static void AttachWindowsMediaBehavior(global::Microsoft.Maui.Controls.WebView webView)
    {
        if (webView == null)
            return;

        var state = WinPlayerStates.GetOrCreateValue(webView);

        void TryHook()
        {
            try
            {
                if (webView.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 wv2)
                    return;

                try
                {
                    wv2.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(255, 0, 0, 0);
                }
                catch { }

                if (state.LoadedHookedWv2 == null ||
                    !state.LoadedHookedWv2.TryGetTarget(out var hookedLoaded) ||
                    !ReferenceEquals(hookedLoaded, wv2))
                {
                    state.LoadedHookedWv2 = new WeakReference<Microsoft.UI.Xaml.Controls.WebView2>(wv2);
                    wv2.Loaded += (_, _) => TryHook();
                    wv2.CoreWebView2Initialized += (_, _) =>
                    {
                        if (wv2.CoreWebView2 != null)
                            HookWindowsCore(webView, wv2.CoreWebView2, state);
                    };
                }

                if (wv2.CoreWebView2 != null)
                {
                    HookWindowsCore(webView, wv2.CoreWebView2, state);
                    return;
                }

                if (state.EnsuredWv2 == null ||
                    !state.EnsuredWv2.TryGetTarget(out var ensuredWv2) ||
                    !ReferenceEquals(ensuredWv2, wv2))
                {
                    // WinUI WebView2 does not initialize CoreWebView2 until Source is set or
                    // EnsureCoreWebView2Async is called explicitly once the control enters the tree.
                    if (wv2.IsLoaded || wv2.XamlRoot != null)
                    {
                        state.EnsuredWv2 = new WeakReference<Microsoft.UI.Xaml.Controls.WebView2>(wv2);
                        _ = EnsureCoreAndHookAsync(webView, wv2, state);
                    }
                }
            }
            catch { }
        }

        if (!state.HandlerHooked)
        {
            state.HandlerHooked = true;
            webView.HandlerChanged += (_, _) => TryHook();
        }
        TryHook();
    }
#else
    public static void ShowDesktopControlsTemporarily(global::Microsoft.Maui.Controls.View controls) { }

    public static void AttachDesktopAutoHideControls(
        global::Microsoft.Maui.Controls.View overlayRoot,
        global::Microsoft.Maui.Controls.View controls,
        global::Microsoft.Maui.Controls.WebView webView = null) { }

    public static void LoadSource(global::Microsoft.Maui.Controls.WebView webView, string url, bool autoplay = true)
    {
        if (webView == null)
            return;
        webView.Source = BuildSource(url, autoplay);
        ApplyMediaSettings(webView);
    }

    public static void LoadLoadingHtml(global::Microsoft.Maui.Controls.WebView webView)
    {
        if (webView == null)
            return;
        webView.Source = new HtmlWebViewSource { Html = BuildLoadingHtml(), BaseUrl = PlaybackBaseUrl };
    }
#endif

    /// <summary>
    ///     Silences and tears down the WebView's document.
    ///
    ///     Assigning Source = null on its own does NOT stop playback: the document keeps running
    ///     inside the WebView, which is why the audio survived closing the overlay, and a fast
    ///     close gesture raced the unload and won. So the media elements are paused first, the
    ///     page is pointed at about:blank to destroy the document rather than navigate it, and
    ///     loading is stopped. about:blank is also not a remote origin, so nothing is fetched on
    ///     the way out. Evaluating JS is asynchronous and nothing here waits on it: that is
    ///     deliberate, because blocking the close gesture on a round trip is what made the old
    ///     version feel unresponsive.
    /// </summary>
    public static void StopMediaAndClear(global::Microsoft.Maui.Controls.WebView webView)
    {
        ActivePlatformWebView = null;
#if ANDROID
        WindowInsetsHelper.RestoreViewUnderBars();
        if (webView?.Handler?.PlatformView is not global::Android.Webkit.WebView wv)
        {
            if (webView != null)
                webView.Source = null;
            return;
        }
        try
        {
            wv.EvaluateJavascript(
                "(function(){try{var m=document.querySelectorAll('video,audio');for(var i=0;i<m.length;i++){m[i].pause();m[i].src='';}}catch(e){}})()",
                null);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "StopMediaAndClear eval: " + ex.GetType().Name);
        }
        try
        {
            wv.SetBackgroundColor(global::Android.Graphics.Color.Black);
            wv.StopLoading();
            wv.LoadData("<html><body style='margin:0;background:#000'></body></html>", "text/html", "utf-8");
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "StopMediaAndClear url: " + ex.GetType().Name);
        }
#elif WINDOWS
        if (webView != null && WinPlayerStates.TryGetValue(webView, out var st))
            st.CurrentHtml = "<html><body style='margin:0;background:#000'></body></html>";
        if (webView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 wv2)
        {
            try
            {
                wv2.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(255, 0, 0, 0);
                if (wv2.CoreWebView2 != null)
                {
                    _ = wv2.CoreWebView2.ExecuteScriptAsync(
                        "(function(){try{var m=document.querySelectorAll('video,audio');for(var i=0;i<m.length;i++){m[i].pause();m[i].src='';}}catch(e){}})()");
                    wv2.CoreWebView2.Stop();
                    wv2.CoreWebView2.NavigateToString("<html><body style='margin:0;background:#000'></body></html>");
                }
            }
            catch { }
        }
#endif
        if (webView != null)
            webView.Source = null;
    }

#if ANDROID
    public static void Resume(global::Android.Views.View platformView)
    {
        if (platformView is not global::Android.Webkit.WebView wv) return;
        try { wv.OnResume(); } catch { }
    }
#else
    public static void Resume(object platformView) { }
#endif

    /// <summary>
    ///     The tag the player page reports a failed or started file under, on its way to the console.
    /// </summary>
    /// <remarks>
    ///     The console is used rather than a JavaScript bridge because the chrome client that reads it is
    ///     already installed on every video WebView in the app, while AddJavaScriptInterface is not
    ///     surfaced by this binding at all. The line therefore reaches the app from whichever page is
    ///     playing, with no per page wiring for a new overlay to forget.
    /// </remarks>
    private const string ReportPrefix = "ATVIDEO:";

    /// <summary>
    ///     Raised when a theme reported that it could not play its file.
    /// </summary>
    public static event Action<string> PlaybackError;

    /// <summary>
    ///     Raised when a theme reported that it is playing, which is what ends a wait.
    /// </summary>
    public static event Action<string> PlaybackStarted;

    /// <summary>
    ///     Reports a theme that refused, so whoever is showing it can ask again.
    /// </summary>
    /// <remarks>
    ///     Raised by the watcher rather than by the event itself: a C# event can only be invoked from
    ///     inside the type that declares it, and the watcher is deliberately a separate type so it can be
    ///     shared by every overlay.
    /// </remarks>
    public static void ReportError(string url) => PlaybackError?.Invoke(url);

    /// <summary>
    ///     Reports a theme that is playing, which ends its retry accounting.
    /// </summary>
    public static void ReportStarted(string url) => PlaybackStarted?.Invoke(url);

    internal static void Report(string line)
    {
        try
        {
            if (string.IsNullOrEmpty(line) || !line.StartsWith(ReportPrefix, StringComparison.Ordinal))
                return;
            var payload = line.Substring(ReportPrefix.Length);
            var url = payload;
            var kind = 0;
            var dash = url.IndexOf('|');
            if (dash > 0)
            {
                kind = url[0] == 'e' ? 1 : 0;
                url = url.Substring(dash + 1);
            }

            if (kind == 1)
                PlaybackError?.Invoke(url);
            else
                PlaybackStarted?.Invoke(url);
        }
        catch
        {
        }
    }

    /// <summary>
    ///     When a theme was last asked for, used to spot one opened right after another.
    /// </summary>
    private static DateTime _lastRequestedUtc = DateTime.MinValue;

    /// <summary>
    ///     Smallest gap between two themes when they are being flipped through back to back.
    /// </summary>
    /// <remarks>
    ///     The origin lets a handful of requests through per IP and then refuses the rest until it
    ///     refills. Tapping down a list of themes spends them in a burst, because each one is a fresh
    ///     transfer on top of the one still being torn down, and the player is asking again before the
    ///     previous abort has finished landing.
    /// </remarks>
    private static readonly TimeSpan BurstGap = TimeSpan.FromMilliseconds(700);

    /// <summary>
    ///     The window in which a new theme counts as part of the same burst.
    /// </summary>
    /// <remarks>
    ///     Deliberately short, so the wait only ever applies to someone who is actually flipping. Anyone
    ///     who stops to watch, or who comes back minutes later, is never delayed by this.
    /// </remarks>
    private static readonly TimeSpan BurstWindow = TimeSpan.FromMilliseconds(900);

    /// <summary>
    ///     How long the caller must wait before asking for this theme, zero when it can go now.
    /// </summary>
    /// <remarks>
    ///     Not a fixed delay on every video: a single theme opened from a cold page must start at once,
    ///     and a delay there would be a delay on every entry into the app. This only returns a wait when
    ///     the previous theme was requested within <see cref="BurstWindow"/>, which is the case where
    ///     the origin is actually refusing.
    /// </remarks>
    public static TimeSpan BurstDelay()
    {
        var now = DateTime.UtcNow;
        var since = now - _lastRequestedUtc;
        _lastRequestedUtc = now;
        if (since > BurstWindow)
            return TimeSpan.Zero;
        var remaining = BurstGap - since;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>
    ///     Forgets the last request, so the next theme is never delayed by something from a previous
    ///     page or a previous minute.
    /// </summary>
    public static void ResetBurst() => _lastRequestedUtc = DateTime.MinValue;

    public static string ExtractYouTubeId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var match = Regex.Match(url, @"(?:vnd\.youtube:|v=|/embed/|youtu\.be/)([A-Za-z0-9_\-]{6,})");
            return match.Success ? match.Groups[1].Value : null;
        }
        catch { return null; }
    }

    private static bool IsSearchUrl(string url) =>
        !string.IsNullOrEmpty(url) && url.Contains("search_query=", StringComparison.OrdinalIgnoreCase);

    public static bool IsDirectMedia(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var lower = url.Split('?')[0].ToLowerInvariant();
        return lower.EndsWith(".webm") || lower.EndsWith(".mp4") || lower.EndsWith(".m4v")
               || lower.EndsWith(".ogg") || lower.EndsWith(".mp3") || lower.EndsWith(".m4a");
    }

    public static string ToEmbedUrl(string url, bool autoplay)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        try
        {
            var id = ExtractYouTubeId(url);
            if (!string.IsNullOrEmpty(id))
                return $"https://www.youtube.com/embed/{id}" + (autoplay ? "?autoplay=1" : "");
            return url;
        }
        catch { return url; }
    }

    /// <summary>
    /// Single entry point for every video overlay in the app. Returns the source to hand to
    /// a WebView, already routed to the right player (YouTube iframe or direct media element).
    /// </summary>
    public static HtmlWebViewSource BuildSource(string url, bool autoplay = true)
    {
        return new HtmlWebViewSource
        {
            Html = BuildPlayerHtml(url, autoplay),
            BaseUrl = PlaybackBaseUrl
        };
    }

    public static string BuildPlayerHtml(string url, bool autoplay = true)
    {
        if (string.IsNullOrWhiteSpace(url))
            return BuildPlayerShell("<p style='color:#d4e4f7;font-family:sans-serif;padding:24px'>No video</p>");

        if (IsDirectMedia(url))
            return BuildDirectMediaHtml(url, autoplay);

        if (IsSearchUrl(url))
        {
            // A search page is not a player and YouTube refuses to frame it (X-Frame-Options on
            // m.youtube.com), so this must navigate the WebView itself rather than embed results in
            // an iframe. Pages normally open this externally; this is only a safety net.
            var match = Regex.Match(url, @"search_query=([^&]+)");
            var results = match.Success
                ? "https://www.youtube.com/results?search_query=" + match.Groups[1].Value
                : url;
            return BuildPlayerShell(
                "<p style='color:#d4e4f7;font-family:sans-serif;padding:24px'>Opening YouTube search results...</p>" +
                "<script>window.location.replace('" + results.Replace("'", "%27") + "');</script>");
        }

        return BuildEmbedHtml(ToEmbedUrl(url, autoplay));
    }

    public static string BuildEmbedHtml(string embedUrl)
    {
        if (!embedUrl.Contains("?")) embedUrl += "?enablejsapi=1&playsinline=1&origin=https%3A%2F%2Fmyanimelist.net";
        else embedUrl += "&enablejsapi=1&playsinline=1&origin=https%3A%2F%2Fmyanimelist.net";
        return BuildPlayerShell(
            "<iframe src='" + embedUrl + "' referrerpolicy='strict-origin-when-cross-origin' allow='autoplay;encrypted-media;fullscreen' allowfullscreen></iframe>",
            "<script>window.addEventListener('message',function(e){try{var d=e.data||{};if(typeof d==='string'){console.log('YTRAW '+d);}else if(d.event){console.log('YTEVT '+d.event+(d.info?JSON.stringify(d.info):''));}}catch(x){}});</script>");
    }

    /// <summary>
    ///     A direct media file, played by Chromium's own controls.
    /// </summary>
    /// <remarks>
    ///     This used to ship a hand written transport: a four pixel bar with no thumb, and a single
    ///     onclick to seek. That is why the player looked broken and was replaced by ExoPlayer — a touch
    ///     drag on a four pixel target either did nothing or jumped somewhere arbitrary, and the duration
    ///     read 0:00 until the metadata arrived because it was only written once v.duration existed.
    ///     <para>
    ///     None of that was a limit of the WebView. Native controls give the real thing: a seek bar with
    ///     a thumb that drags under the finger, the duration, volume and fullscreen, all handled by the
    ///     same engine that decodes the file. So this is now one element and no script, where before it
    ///     was an element plus two dozen lines that reimplemented it badly.
    ///     </para>
    /// </remarks>
    private static string BuildDirectMediaHtml(string url, bool autoplay)
    {
        var autoplayAttr = autoplay ? " autoplay" : "";
        return BuildPlayerShell(
            "<div id='splash'></div>" +
            "<div id='stage'><video id='video' src='" + url + "'" + autoplayAttr +
            " playsinline controls preload='auto'></video></div>",
            "<script>" +
            "var v=document.getElementById('video'),splash=document.getElementById('splash');" +
            "v.addEventListener('dblclick',function(e){e.preventDefault();if(document.fullscreenElement||document.webkitFullscreenElement){if(document.exitFullscreen)document.exitFullscreen();else if(document.webkitExitFullscreen)document.webkitExitFullscreen();}else{if(v.requestFullscreen)v.requestFullscreen();else if(v.webkitRequestFullscreen)v.webkitRequestFullscreen();}});" +
            "v.onplaying=function(){splash.style.opacity='0';};" +
            // Watchdog. The element's own error event is not enough: the origin refuses with a 503 and
            // an empty body, which Chromium does not always surface as an error on the element, so the
            // page sat on the splash with the app never told. If it has not started playing by now,
            // report it as failed so the app can ask again. A slow connection could trip this, which is
            // why the wait is generous and why a successful play cancels it.
            "var started=false,timer=setTimeout(function(){" +
            "if(!started){splash.style.opacity='0';console.log('ATVIDEO:e|'+v.currentSrc);}},8000);" +
            "v.addEventListener('playing',function(){started=true;clearTimeout(timer);},{once:true});" +
            "v.addEventListener('loadeddata',function(){started=true;clearTimeout(timer);},{once:true});" +
            // Chromium refuses to start a media element from an attribute alone when the document was
            // not opened by a gesture, and a rejected play() leaves the black splash up over the player
            // for good. Retrying gets it going without the reader having to tap twice.
            "function kick(){var p=v.play();if(p&&p.catch){p.catch(function(e){console.log('play-rejected '+e.name);setTimeout(function(){v.play().catch(function(){});},900);});}}" +
            "v.addEventListener('canplay',function(){kick();},{once:true});" +
            "v.addEventListener('loadedmetadata',function(){kick();},{once:true});" +
            // The element error still reports too, for when Chromium does raise it.
            "v.addEventListener('error',function(){splash.style.opacity='0';console.error('video-error code='+(v.error?v.error.code:-1)+' net='+v.networkState);" +
            "console.log('ATVIDEO:e|'+v.currentSrc);});" +
            "v.addEventListener('playing',function(){" +
            "console.log('ATVIDEO:o|'+v.currentSrc);},{once:true});" +
            "kick();" +
            // The splash is removed on a timer as well as on playback, so a file that never starts shows
            // the native controls over black rather than an unexplained black rectangle.
            "setTimeout(function(){splash.style.opacity='0';},6000);" +
            "</script>",
            directMedia: true);
    }

    /// <summary>Resolution spinner shown while we look for the OP/ED source.</summary>
    public static string BuildLoadingHtml()
    {
        return "<html><head><meta name='viewport' content='width=device-width,initial-scale=1'/><meta name='color-scheme' content='dark'/><style>" +
               "@keyframes spin{to{transform:rotate(360deg)}}" +
               "html,body{margin:0;padding:0;background:#000;height:100%;overflow:hidden}" +
               "#s{position:absolute;top:50%;left:50%;width:44px;height:44px;margin:-22px 0 0 -22px;" +
               $"border:4px solid rgba(255,255,255,0.2);border-top-color:{ThemeService.CurrentAccent.ToArgbHex()};border-radius:50%;animation:spin 1s linear infinite}}" +
               "</style></head><body><div id='s'></div></body></html>";
    }

    private static double StatusBarTopDp()
    {
#if ANDROID
        try
        {
            var density = Math.Max(1, Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density);
            return WindowInsetsHelper.Insets().Top / density;
        }
        catch { return 0; }
#else
        return 0;
#endif
    }

    private static string BuildPlayerShell(string body, string script = null, bool directMedia = false)
    {
        var videoStyle = directMedia
            // The stage fills the container and the element fills the stage. It used to stop 56px short
            // of the bottom "so Chromium's own control bar sits on its own strip", but the native
            // controls draw over the <video> element itself and never used that strip; with it, the
            // element was also sized by the file's intrinsic size (width/height auto, capped by
            // max-width/max-height), so a direct-media file rendered letterboxed with black down each
            // side instead of filling the box. object-fit:contain keeps the picture undistorted, so the
            // only letterboxing left is the unavoidable top/bottom one when the box is not the video's
            // aspect. The iframe branch below was already width/height 100% all along, which is why a
            // YouTube-sourced theme filled the box and an AnimeThemes one did not.
            ? "#stage{position:absolute;top:0;left:0;right:0;bottom:0;display:flex;align-items:center;justify-content:center;background:#000}" +
              "#video{width:100%;height:100%;max-width:100%;max-height:100%;object-fit:contain;background:#000}" +
              "#splash{position:absolute;top:0;left:0;width:100%;height:100%;background:#000;z-index:20;transition:opacity 0.3s;pointer-events:none}"
            : "iframe{position:absolute;top:" + StatusBarTopDp().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "px;left:0;width:100%;height:calc(100% - " + StatusBarTopDp().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "px);border:none;background:#000}";

        var wheelBridge =
            "<script>(function(){try{if(window.chrome&&window.chrome.webview){" +
            "window.addEventListener('wheel',function(e){try{window.chrome.webview.postMessage('WHEEL:'+Math.round(e.deltaY));}catch(err){}},{passive:true});" +
            "var _lastMove=0;document.addEventListener('mousemove',function(){var now=Date.now();if(now-_lastMove>160){_lastMove=now;try{window.chrome.webview.postMessage('MOUSEMOVE');}catch(err){}}},{passive:true});" +
            "}}catch(err){}})();</script>";

        return "<html><head><meta name='viewport' content='width=device-width,initial-scale=1'/><meta name='color-scheme' content='dark'/>" +
               "<style>*{box-sizing:border-box}" +
               "html,body{margin:0;padding:0;height:100%;background:#000;overflow:hidden;font-family:sans-serif;user-select:none}" +
               videoStyle + "</style></head><body>" + body +
               wheelBridge +
               (string.IsNullOrEmpty(script) ? "" : script) +
               "</body></html>";
    }

    /// <summary>
    /// Scrapes the first video id out of a YouTube search results page. Used as the
    /// secondary source when AnimeThemes has no usable match.
    /// </summary>
    /// <summary>Debug-only: forces the search scrape to miss so the external-search path can be tested.</summary>
    public static bool ForceSearchFailure;

    public static async Task<string> SearchYouTubeVideoId(string query)
    {
        if (ForceSearchFailure) return null;
        if (string.IsNullOrWhiteSpace(query)) return null;

        var variants = new System.Collections.Generic.List<string> { query.Trim() };
        var stripped = Regex.Replace(
            query.Trim(), @"\s+(?:OP|ED)\s*\d+\s*$", "", RegexOptions.IgnoreCase).Trim();
        if (stripped.Length > 0 &&
            !string.Equals(stripped, variants[0], StringComparison.OrdinalIgnoreCase))
        {
            variants.Add(stripped);
        }

        foreach (var variant in variants)
        {
            var encoded = System.Net.WebUtility.UrlEncode(variant);
            var urls = new[]
            {
                "https://www.youtube.com/results?search_query=" + encoded + "&hl=en&gl=US",
                "https://m.youtube.com/results?search_query=" + encoded + "&hl=en&gl=US"
            };

            foreach (var url in urls)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);
                    request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
                    // EU consent wall: without this YouTube answers a consent page with no video ids.
                    request.Headers.TryAddWithoutValidation("Cookie", "CONSENT=YES+cb.1501384868; SOCS=CAI");
                    using var response = await SearchClient.SendAsync(request, cts.Token);
                    if (!response.IsSuccessStatusCode)
                        continue;
                    var html = await response.Content.ReadAsStringAsync(cts.Token);
                    if (string.IsNullOrEmpty(html)) continue;
                    var match = Regex.Match(html, "\"videoId\":\"([A-Za-z0-9_\\-]{11})\"");
                    if (match.Success)
                        return match.Groups[1].Value;
                    match = Regex.Match(html, "(?:/watch\\?v=|watch\\?v%3D|\\\\u0026v=)([A-Za-z0-9_\\-]{11})");
                    if (match.Success)
                        return match.Groups[1].Value;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("MALPlus Video", "YouTube search failed: " + ex.GetType().Name);
                }
            }
        }
        return null;
    }

#if ANDROID
    /// <summary>
    /// Keeps http(s) inside the overlay and rewrites the YouTube app hand-off schemes
    /// (vnd.youtube:, intent://) back into the embed player. Without this the WebView
    /// escapes to the YouTube app instead of playing in place.
    /// </summary>
    private sealed class InlineVideoWebViewClient : WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(global::Android.Webkit.WebView view, IWebResourceRequest request)
        {
            var url = request?.Url?.ToString();
            if (string.IsNullOrEmpty(url)) return false;
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return false;
            var id = ExtractYouTubeId(url);
            if (!string.IsNullOrEmpty(id))
            {
                view.LoadUrl($"https://www.youtube.com/embed/{id}?autoplay=1");
                return true;
            }
            return true;
        }
    }

    private sealed class LoggingWebChromeClient : WebChromeClient
    {
        public override bool OnConsoleMessage(ConsoleMessage consoleMessage)
        {
            var msg = consoleMessage?.Message();
            if (!string.IsNullOrWhiteSpace(msg))
            {
                global::Android.Util.Log.Info("MALPlus VideoOverlay", msg);
                Report(msg);
            }

            return base.OnConsoleMessage(consoleMessage);
        }

        // THE FULL SCREEN BUTTON THE PLAYER ALREADY DRAWS.
        //
        // Chromium draws a full screen control on its own because the html carries the `controls`
        // attribute, but WebView deliberately drops the request unless the host app implements these
        // two callbacks. AOSP WebChromeClient.java: "If this method is not overridden, WebView will
        // report to the web page it does not support fullscreen mode and will not honor the web page's
        // request to run in fullscreen mode." The Chromium WebView docs say the same thing. So the
        // button was always there and always did nothing, silently, and that was the whole bug.
        //
        // Implementing them here rather than per page is deliberate: this client is installed on
        // every video WebView in the app, so this is the one place that makes full screen work on the
        // details overlay, the videos page, the discovery overlay, the season themes page and the
        // random theme page, which has no button of its own at all.
        private global::Android.Views.View _fullscreenView;
        private ICustomViewCallback _fullscreenCallback;
        private global::Android.Views.View _fullscreenCloseButton;
        // Transparent overlay that sits above the video surface to intercept taps.
        // The YouTube SurfaceView consumes touches internally, so a listener on
        // _fullscreenView never fires. This sibling view is added on top (last in
        // the decor child list) and always returns false from its touch listener,
        // so the event falls through to the video underneath.
        private global::Android.Views.View _touchInterceptorView;
        // Token used to cancel the auto-hide timer when the user taps before it fires.
        private System.Threading.CancellationTokenSource _autoHideCts;

        // Duration the close button stays visible before auto-hiding.
        private static readonly TimeSpan AutoHideDelay = TimeSpan.FromSeconds(3);

        public bool HasFullscreenView => _fullscreenView != null;

        public void ExitCustomView()
        {
            // Exit the WebView's custom (fullscreen) view back to portrait.
            // Leaving playback running in portrait allows the user to continue watching
            // or close the overlay via the portrait close button.
            OnHideCustomView();
        }

        // ── Close-button visibility helpers ──────────────────────────────────────

        /// <summary>
        /// Shows the close button and schedules an auto-hide after <see cref="AutoHideDelay"/>.
        /// Call on every tap detected via the transparent interceptor so the button
        /// reappears and the timer restarts.
        /// </summary>
        private void ShowCloseButtonTemporarily()
        {
            if (_fullscreenCloseButton == null) return;
            try
            {
                _fullscreenCloseButton.Visibility = global::Android.Views.ViewStates.Visible;
                // Cancel any pending hide and start a fresh one.
                _autoHideCts?.Cancel();
                _autoHideCts = new System.Threading.CancellationTokenSource();
                var token = _autoHideCts.Token;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(AutoHideDelay, token);
                        global::Android.App.Application.SynchronizationContext?.Post(_ =>
                        {
                            try
                            {
                                if (_fullscreenCloseButton != null)
                                    _fullscreenCloseButton.Visibility = global::Android.Views.ViewStates.Gone;
                            }
                            catch { }
                        }, null);
                    }
                    catch (TaskCanceledException) { /* new tap — timer restarted */ }
                });
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "ShowCloseButtonTemporarily: " + ex.Message);
            }
        }

        private void ShowFullscreenCloseButton(global::Android.Views.ViewGroup decor)
        {
            try
            {
                HideFullscreenCloseButton();
                if (decor == null)
                    return;

                var context = decor.Context;
                var density = context.Resources.DisplayMetrics.Density;
                int sizePx = (int)(44 * density);
                int marginPx = (int)(16 * density);
                int paddingPx = (int)(10 * density);

                // ── Transparent touch interceptor ──────────────────────────────
                // The YouTube fullscreen surface (SurfaceView/TextureView) swallows
                // all touch events, so a listener on _fullscreenView never fires.
                // This transparent sibling sits above the video in Z order; its touch
                // listener returns false (Handled = false) so the event falls through
                // to the player controls underneath.
                var interceptor = new global::Android.Widget.FrameLayout(context);
                interceptor.LayoutParameters = new global::Android.Views.ViewGroup.LayoutParams(
                    global::Android.Views.ViewGroup.LayoutParams.MatchParent,
                    global::Android.Views.ViewGroup.LayoutParams.MatchParent);
                interceptor.SetBackgroundColor(global::Android.Graphics.Color.Transparent);
                interceptor.Clickable = false;
                interceptor.Touch += (s, e) =>
                {
                    if (e.Event?.Action == global::Android.Views.MotionEventActions.Down)
                        ShowCloseButtonTemporarily();
                    e.Handled = false; // pass through to video
                };
                decor.AddView(interceptor);
                _touchInterceptorView = interceptor;

                // ── Close button ───────────────────────────────────────────────
                var closeButton = new global::Android.Widget.ImageView(context)
                {
                    ContentDescription = "Exit fullscreen"
                };

                var resId = context.Resources.GetIdentifier("icon_close", "drawable", context.PackageName);
                if (resId != 0)
                    closeButton.SetImageResource(resId);

                closeButton.SetPadding(paddingPx, paddingPx, paddingPx, paddingPx);
                closeButton.Background = null;

                var layoutParams = new global::Android.Widget.FrameLayout.LayoutParams(sizePx, sizePx)
                {
                    Gravity = global::Android.Views.GravityFlags.Top | global::Android.Views.GravityFlags.Start,
                    TopMargin = (int)(24 * density),
                    LeftMargin = (int)(12 * density)
                };
                closeButton.LayoutParameters = layoutParams;
                closeButton.Elevation = 300f;
                closeButton.TranslationZ = 300f;

                closeButton.Click += (s, e) => ExitCustomView();

                _fullscreenCloseButton = closeButton;
                decor.AddView(closeButton);

                // Show immediately and start the auto-hide timer.
                ShowCloseButtonTemporarily();
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "ShowFullscreenCloseButton failed: " + ex.Message);
            }
        }

        private void HideFullscreenCloseButton()
        {
            try
            {
                _autoHideCts?.Cancel();
                _autoHideCts = null;

                if (_touchInterceptorView != null)
                {
                    if (_touchInterceptorView.Parent is global::Android.Views.ViewGroup ip)
                        ip.RemoveView(_touchInterceptorView);
                    _touchInterceptorView = null;
                }

                if (_fullscreenCloseButton != null)
                {
                    if (_fullscreenCloseButton.Parent is global::Android.Views.ViewGroup parent)
                        parent.RemoveView(_fullscreenCloseButton);
                    _fullscreenCloseButton = null;
                }
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "HideFullscreenCloseButton failed: " + ex.Message);
            }
        }

        /// <summary>
        ///     The web content asked for full screen. WebView builds the surface and hands it over;
        ///     attaching it to the window is the app's half of the contract.
        /// </summary>
        public override void OnShowCustomView(global::Android.Views.View view, ICustomViewCallback callback)
        {
            base.OnShowCustomView(view, callback);

            try
            {
                if (view == null)
                    return;

                // A second request while one is already up: tell the page to stand down rather than
                // attaching a second surface on top of the first.
                //
                // OnCustomViewHidden is the only exit member the .NET Android binding exposes on
                // ICustomViewCallback; onRequestCustomViewExit and onCustomViewPositionChanged exist
                // in the Java interface and are simply not mapped, and asking for one is a compile
                // error. It is also the correct one: the surface is not going away, the page is being
                // told its request was refused, and WebView then raises OnHideCustomView by itself.
                if (_fullscreenView != null)
                {
                    callback?.OnCustomViewHidden();
                    return;
                }

                var decor = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?
                    .Window?.DecorView as global::Android.Views.ViewGroup;
                if (decor == null)
                    return;

                _fullscreenView = view;
                _fullscreenCallback = callback;

                decor.AddView(view, new global::Android.Views.ViewGroup.LayoutParams(
                    global::Android.Views.ViewGroup.LayoutParams.MatchParent,
                    global::Android.Views.ViewGroup.LayoutParams.MatchParent));

                ShowFullscreenCloseButton(decor);

                // Landscape, bars hidden and the cutout released: the whole of what a video wants,
                // and already handled for the three overlays that used to carry a button of our own.
                FullscreenVideo.Enter(view);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "fullscreen enter failed: " + ex.GetType().Name);
            }
        }

        /// <summary>
        ///     The web content left full screen, whoever asked. WebView calls this on its own when the
        ///     player closes it, so the teardown does not depend on us noticing first.
        /// </summary>
        public override void OnHideCustomView()
        {
            base.OnHideCustomView();

            try
            {
                HideFullscreenCloseButton();

                if (_fullscreenView == null)
                    return;

                if (_fullscreenView.Parent is global::Android.Views.ViewGroup parent)
                    parent.RemoveView(_fullscreenView);

                _fullscreenView = null;
                var callback = _fullscreenCallback;
                _fullscreenCallback = null;
                callback?.OnCustomViewHidden();

                FullscreenVideo.Exit();
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPlus Video", "fullscreen exit failed: " + ex.GetType().Name);
            }
        }
    }
#endif

    /// <summary>
    ///     The object the player page posts to. Exists so a media element's error or its first playback
    ///     crosses into the app, which is the only way a refused file can be asked for again by itself.
    /// </summary>
    /// <remarks>
    ///     Android.Java.Interop's annotation interface is required here and is not available in this
    ///     assembly, so the members are plain public methods taking string. That is exactly the shape the
    ///     WebView's JavaScript bridge expects, and it is why the page posts strings rather than an
    ///     object: anything it cannot marshal is silently dropped.
    /// </remarks>
    private sealed class PlaybackBridge
    {
        /// <summary>
        ///     Called from the page when its video element fails. The URL comes back with it so the
        ///     caller knows which attempt failed rather than assuming the one it started with is still
        ///     the one on screen.
        /// </summary>
        public void Post(string payload)
        {
            Report(payload);
        }
    }
}
