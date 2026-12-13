using System.Net;
using System.Text.RegularExpressions;
using Android.Webkit;

namespace MALPlus.Services;

public static partial class VideoWebViewHelper
{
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
            // IsVisible must be restored here too: the controller's auto-hide
            // fades the controls out and then sets IsVisible=false, and
            // opacity alone never brings them back (the desktop X stayed
            // gone after mouse-move/focus, unlike Android's touch path,
            // which goes through ScheduleControlsAutoHide).
            controls.IsVisible = true;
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
                        controls.IsVisible = true;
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
                        controls.IsVisible = true;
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
}
