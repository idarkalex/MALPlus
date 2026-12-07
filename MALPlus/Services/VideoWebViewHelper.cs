using System.Net;
using System.Text.RegularExpressions;
#if ANDROID
using Android.Webkit;
#endif

namespace MALPlus.Services;

public static partial class VideoWebViewHelper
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
