namespace MALPlus.Services;

/// <summary>
///     The one video player behaviour for the whole app: overlay/inline host, burst delay,
///     retry policy, fallback notice, back handling, system bars and teardown.
/// </summary>
/// <remarks>
///     Pages keep only what differs: creating their WebView and building the theme request.
///     The fallback itself (alternative AnimeThemes file, then YouTube) is shared through
///     <see cref="ResolveFallbackAsync" /> and passed to
///     <see cref="Play(string, Func{string, string, Task{ValueTuple{string, bool}}})" />.
/// </remarks>
public sealed class VideoOverlayController : IDisposable
{
    private readonly Func<Microsoft.Maui.Controls.WebView> _webViewFactory;
    private readonly Microsoft.Maui.Controls.View _container;
    private readonly Microsoft.Maui.Controls.View _controls;
    private readonly Microsoft.Maui.Controls.Label _fallbackNotice;
    private readonly bool _isOverlay;
    private readonly Action _onClosed;
    private readonly Action<Microsoft.Maui.Controls.WebView> _onWebViewClosed;
    private readonly Action _onGiveUp;

    private readonly VideoRetryPolicy _retry = new();
    private readonly Func<bool> _backHandler;
    private CancellationTokenSource _retryCts;
    private CancellationTokenSource _noticeCts;
    private CancellationTokenSource _controlsAutoHideCts;
    private Microsoft.Maui.Controls.WebView _webView;
    private Func<string, string, Task<(string Url, bool ShowNotice)>> _fallbackProvider;
    private string _currentUrl;
    private string _pendingBurstUrl;
    private bool _fallbackAttempted;
    private bool _attached;

    public VideoOverlayController(
        Func<Microsoft.Maui.Controls.WebView> webViewFactory,
        Microsoft.Maui.Controls.View container,
        Microsoft.Maui.Controls.View controls = null,
        Microsoft.Maui.Controls.Label fallbackNotice = null,
        bool isOverlay = true,
        Action onClosed = null,
        Action<Microsoft.Maui.Controls.WebView> onWebViewClosed = null,
        Action onGiveUp = null)
    {
        _webViewFactory = webViewFactory;
        _container = container;
        _controls = controls;
        _fallbackNotice = fallbackNotice;
        _isOverlay = isOverlay;
        _onClosed = onClosed;
        _onWebViewClosed = onWebViewClosed;
        _onGiveUp = onGiveUp;
        _backHandler = HandleBack;
    }

    public string CurrentUrl => _currentUrl;

    public bool IsOpen =>
        _container != null && _container.IsVisible && !string.IsNullOrEmpty(_currentUrl);

    /// <summary>
    ///     Shared theme fallback: another AnimeThemes file for the same slot first, then the
    ///     YouTube resolution with AnimeThemes skipped. A bare search-results URL cannot be
    ///     embedded, so it is handed to the system browser and playback stops here.
    /// </summary>
    public async Task<(string Url, bool ShowNotice)> ResolveFallbackAsync(ThemeRequest request, string failedUrl, string reason)
    {
        AppLog.Warn("Themes", $"fallback malId={request.MalId} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(request, failedUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            AppLog.Warn("Themes", $"alternative malId={request.MalId} reason={alternative.Reason}");
            return (alternative.Url, false);
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(request, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            Stop();
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return (null, false);
        }

        return (resolution.Url, resolution.IsFallback);
    }

    public void Attach()
    {
        if (_attached)
            return;
        _attached = true;
        VideoWebViewHelper.PlaybackError += OnPlaybackError;
        VideoWebViewHelper.PlaybackStarted += OnPlaybackStarted;
    }

    private void Detach()
    {
        if (!_attached)
            return;
        _attached = false;
        VideoWebViewHelper.PlaybackError -= OnPlaybackError;
        VideoWebViewHelper.PlaybackStarted -= OnPlaybackStarted;
    }

    private void ApplyControlsInset()
    {
        if (_controls == null)
            return;
        var onLeft = _controls.HorizontalOptions == LayoutOptions.Start;
        VideoOverlayInsets.Apply(onLeft ? _controls : null, onLeft ? null : _controls);
    }

    public void ShowLoading()
    {
        var webView = EnsureWebView();
        if (webView == null || _container == null)
            return;
        _container.IsVisible = true;
        if (_isOverlay)
        {
            VideoOverlayInsets.ExtendUnderBars(_container);
            ApplyControlsInset();
            ExtendNativeUnderBars(webView);
        }
        webView.IsVisible = true;
        if (_controls != null)
        {
#if ANDROID
            AttachAndroidTouch(webView);
#endif
            VideoWebViewHelper.AttachDesktopAutoHideControls(_container, _controls, webView);
            VideoWebViewHelper.ShowDesktopControlsTemporarily(_controls);
            ScheduleControlsAutoHide();
        }
        ResumeWebView(webView);
        VideoWebViewHelper.LoadLoadingHtml(webView);
        ArmBackAndBars(webView);
    }

    public void Play(string url)
    {
        Play(url, null);
    }

    public void Play(string url, Func<string, string, Task<(string Url, bool ShowNotice)>> fallbackProvider)
    {
        PlayInternal(url, fallbackProvider, resetFallbackAttempt: true);
    }

    private void PlayInternal(
        string url,
        Func<string, string, Task<(string Url, bool ShowNotice)>> fallbackProvider,
        bool resetFallbackAttempt)
    {
        if (string.IsNullOrWhiteSpace(url) || _container == null)
            return;

        if (resetFallbackAttempt)
            _fallbackAttempted = false;
        _fallbackProvider = fallbackProvider;

        var webView = EnsureWebView();
        if (webView == null)
            return;

        _container.IsVisible = true;
        if (_isOverlay)
        {
            VideoOverlayInsets.ExtendUnderBars(_container);
            ApplyControlsInset();
            ExtendNativeUnderBars(webView);
        }
        webView.IsVisible = true;
        if (_controls != null)
        {
#if ANDROID
            AttachAndroidTouch(webView);
#endif
            VideoWebViewHelper.AttachDesktopAutoHideControls(_container, _controls, webView);
            VideoWebViewHelper.ShowDesktopControlsTemporarily(_controls);
            ScheduleControlsAutoHide();
        }
        ResumeWebView(webView);
        ArmBackAndBars(webView);

        var delay = VideoWebViewHelper.BurstDelay();
        _currentUrl = url;
        if (delay <= TimeSpan.Zero)
        {
            VideoWebViewHelper.LoadSource(webView, url);
            return;
        }

        _pendingBurstUrl = url;
        VideoWebViewHelper.LoadLoadingHtml(webView);
        _ = PlayAfterBurstAsync(url, delay);
    }

    private async Task PlayAfterBurstAsync(string url, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay);
            if (_container == null || !_container.IsVisible || _pendingBurstUrl != url || _currentUrl != url)
                return;
            _pendingBurstUrl = null;
            var webView = EnsureWebView();
            if (webView == null)
                return;
            ResumeWebView(webView);
            VideoWebViewHelper.LoadSource(webView, url);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "PlayAfterBurst: " + ex.GetType().Name);
        }
    }

    public bool HandleBack()
    {
        if (_container == null || !_container.IsVisible || string.IsNullOrEmpty(_currentUrl))
            return false;
        Close();
        return true;
    }

    /// <summary>
    ///     Closes the player, or leaves fullscreen if that is what is up. Returns true when the
    ///     press was consumed.
    /// </summary>
    public bool Close()
    {
        try
        {
            if (FullscreenVideo.IsActive)
            {
                if (VideoWebViewHelper.TryExitCustomView())
                    return true;
                FullscreenVideo.Exit();
                return true;
            }

            StopInternal(invokeClosed: true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "Close: " + ex.GetType().Name);
            return true;
        }
    }

    /// <summary>Stops playback without navigating away (reroll / page disappearing).</summary>
    public void Stop()
    {
        try
        {
            StopInternal(invokeClosed: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "Stop: " + ex.GetType().Name);
        }
    }

    private void StopInternal(bool invokeClosed)
    {
        CancelControlsAutoHide();
        if (_controls != null)
        {
            _controls.Opacity = 1;
            _controls.IsVisible = true;
        }
        FullscreenVideo.Exit();
        OrientationPolicy.SetVideoActive(false);
        CancelRetries();
        _pendingBurstUrl = null;

        if (ReferenceEquals(VideoWebViewHelper.BackHandler, _backHandler))
            VideoWebViewHelper.BackHandler = null;
        MainActivity.DisarmVideoBackCallback();

        if (_webView != null)
        {
#if ANDROID
            DetachAndroidTouch(_webView);
#endif
            VideoWebViewHelper.StopMediaAndClear(_webView);
            _onWebViewClosed?.Invoke(_webView);
            _webView = null;
        }

        _currentUrl = null;
        _fallbackProvider = null;
        HideFallbackNotice();
        VideoOverlayInsets.RestoreUnderBars(_container);
        SetSystemBars(false);

        if (_isOverlay && _container != null)
            _container.IsVisible = false;
        if (invokeClosed)
            _onClosed?.Invoke();
    }

    public void ShowFallbackNotice(ThemeSource source)
    {
        if (_fallbackNotice == null)
            return;
        try { _noticeCts?.Cancel(); _noticeCts?.Dispose(); } catch { }
        _noticeCts = new CancellationTokenSource();
        var token = _noticeCts.Token;
        _fallbackNotice.Text = source == ThemeSource.YouTubeSearch
            ? "AnimeThemes is unavailable. Showing YouTube search results."
            : "AnimeThemes is unavailable. Using YouTube instead.";
        _fallbackNotice.IsVisible = true;
        _ = HideFallbackNoticeAfterDelayAsync(token);
    }

    private async Task HideFallbackNoticeAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(5000, token);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!token.IsCancellationRequested && _fallbackNotice != null)
                    _fallbackNotice.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void HideFallbackNotice()
    {
        try { _noticeCts?.Cancel(); _noticeCts?.Dispose(); } catch { }
        _noticeCts = null;
        if (_fallbackNotice != null)
            _fallbackNotice.IsVisible = false;
    }

    private void OnPlaybackError(string url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                url = _currentUrl;
            if (string.IsNullOrWhiteSpace(url) || url != _currentUrl)
                return;

            _retry.NoteFailed(url);
            var delay = _retry.DelayFor(url);
            if (!delay.HasValue)
            {
                if (!_fallbackAttempted && _fallbackProvider != null && VideoWebViewHelper.IsDirectMedia(url))
                {
                    _fallbackAttempted = true;
                    _ = RunFallbackAsync(url, $"webview:{url}");
                    return;
                }

                AppLog.Warn("Themes", "giving up on " + url);
                if (_isOverlay)
                    StopInternal(invokeClosed: true);
                else
                    _onGiveUp?.Invoke();
                return;
            }

            if (_container == null || !_container.IsVisible)
                return;

            AppLog.Warn("Themes", $"refused, retrying in {delay.Value.TotalSeconds}s: {url}");
            CancelRetries();
            _retryCts = new CancellationTokenSource();
            var token = _retryCts.Token;
            _ = RetryVideoAsync(url, delay.Value, token);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "OnPlaybackError: " + ex.GetType().Name);
        }
    }

    private void OnPlaybackStarted(string url)
    {
        try
        {
            if (!string.IsNullOrEmpty(url) && url == _currentUrl)
                _retry.NotePlaying(url);
        }
        catch
        {
        }
    }

    private async Task RetryVideoAsync(string url, TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token);
            if (token.IsCancellationRequested || _currentUrl != url ||
                _container == null || !_container.IsVisible)
                return;
            var webView = EnsureWebView();
            if (webView == null)
                return;
            ResumeWebView(webView);
            VideoWebViewHelper.LoadSource(webView, url);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "RetryVideo: " + ex.GetType().Name);
        }
    }

    private async Task RunFallbackAsync(string failedUrl, string reason)
    {
        try
        {
            var next = await _fallbackProvider(failedUrl, reason);
            if (!string.IsNullOrEmpty(next.Url))
            {
                if (next.ShowNotice)
                    ShowFallbackNotice(ThemeSource.YouTube);
                PlayInternal(next.Url, _fallbackProvider, resetFallbackAttempt: false);
                return;
            }

            if (_isOverlay)
                StopInternal(invokeClosed: true);
            else
                _onGiveUp?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Themes", "RunFallback: " + ex.GetType().Name);
            if (_isOverlay)
                StopInternal(invokeClosed: true);
            else
                _onGiveUp?.Invoke();
        }
    }

    private void CancelRetries()
    {
        try { _retryCts?.Cancel(); _retryCts?.Dispose(); } catch { }
        _retryCts = null;
        _pendingBurstUrl = null;
    }

    private Microsoft.Maui.Controls.WebView EnsureWebView()
    {
        _webView ??= _webViewFactory?.Invoke();
        return _webView;
    }

    private void ArmBackAndBars(Microsoft.Maui.Controls.WebView webView)
    {
        VideoWebViewHelper.BackHandler = _backHandler;
        MainActivity.ArmVideoBackCallback();
        OrientationPolicy.SetVideoActive(true);
        SetSystemBars(true);
#if ANDROID
        VideoWebViewHelper.ActivePlatformWebView =
            webView?.Handler?.PlatformView as global::Android.Webkit.WebView;
#endif
    }

    private static void ExtendNativeUnderBars(Microsoft.Maui.Controls.WebView webView)
    {
#if ANDROID
        try
        {
            WindowInsetsHelper.ExtendViewUnderBars(
                webView?.Handler?.PlatformView as global::Android.Views.View);
        }
        catch { }
#endif
    }

    private static void ResumeWebView(Microsoft.Maui.Controls.WebView webView)
    {
#if ANDROID
        try
        {
            VideoWebViewHelper.Resume(webView?.Handler?.PlatformView as global::Android.Views.View);
        }
        catch { }
#endif
    }

    private static void SetSystemBars(bool video)
    {
#if ANDROID
        try
        {
            var window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
            if (window == null)
                return;
            if (video)
            {
                window.SetStatusBarColor(global::Android.Graphics.Color.Black);
                window.SetNavigationBarColor(global::Android.Graphics.Color.Black);
            }
            else
            {
                var bg = ThemeService.CurrentBackground;
                var color = global::Android.Graphics.Color.Argb(
                    (int)(bg.Alpha * 255),
                    (int)(bg.Red * 255),
                    (int)(bg.Green * 255),
                    (int)(bg.Blue * 255));
                window.SetStatusBarColor(color);
                window.SetNavigationBarColor(color);
            }
        }
        catch { }
#endif
    }

    public void RevealControls() => ScheduleControlsAutoHide();

#if ANDROID
    private global::Android.Views.View _androidTouchTarget;

    private void AttachAndroidTouch(Microsoft.Maui.Controls.WebView webView)
    {
        if (webView == null || _controls == null)
            return;
        if (webView.Handler?.PlatformView is global::Android.Views.View pv)
            HookAndroidTouch(pv);
        webView.HandlerChanged -= OnWebViewHandlerChangedForTouch;
        webView.HandlerChanged += OnWebViewHandlerChangedForTouch;
    }

    private void OnWebViewHandlerChangedForTouch(object sender, EventArgs e)
    {
        if (sender is Microsoft.Maui.Controls.WebView wv && wv.Handler?.PlatformView is global::Android.Views.View pv)
            HookAndroidTouch(pv);
    }

    private void HookAndroidTouch(global::Android.Views.View pv)
    {
        if (ReferenceEquals(_androidTouchTarget, pv))
            return;
        if (_androidTouchTarget != null)
            _androidTouchTarget.Touch -= OnAndroidWebViewTouch;
        _androidTouchTarget = pv;
        _androidTouchTarget.Touch += OnAndroidWebViewTouch;
    }

    private void DetachAndroidTouch(Microsoft.Maui.Controls.WebView webView)
    {
        if (webView != null)
            webView.HandlerChanged -= OnWebViewHandlerChangedForTouch;
        if (_androidTouchTarget != null)
        {
            _androidTouchTarget.Touch -= OnAndroidWebViewTouch;
            _androidTouchTarget = null;
        }
    }

    private void OnAndroidWebViewTouch(object sender, global::Android.Views.View.TouchEventArgs e)
    {
        e.Handled = false;
        if (e.Event?.ActionMasked == global::Android.Views.MotionEventActions.Down)
            global::Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(ScheduleControlsAutoHide);
    }
#endif

    private void ScheduleControlsAutoHide()
    {
        if (_controls == null)
            return;

        CancelControlsAutoHide();
        _controls.Opacity = 1;
        _controls.IsVisible = true;

        var cts = new CancellationTokenSource();
        _controlsAutoHideCts = cts;
        _ = AutoHideControlsAfterDelayAsync(cts.Token);
    }

    private void CancelControlsAutoHide()
    {
        try
        {
            _controlsAutoHideCts?.Cancel();
            _controlsAutoHideCts?.Dispose();
            _controlsAutoHideCts = null;
        }
        catch
        {
        }
    }

    private async Task AutoHideControlsAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            if (token.IsCancellationRequested || _controls == null || _container == null || !_container.IsVisible)
                return;

            await global::Microsoft.Maui.ApplicationModel.MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (token.IsCancellationRequested || _controls == null || _container == null || !_container.IsVisible)
                    return;
                await _controls.FadeToAsync(0, 220);
                if (!token.IsCancellationRequested && _controls != null)
                    _controls.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        Detach();
        CancelRetries();
        CancelControlsAutoHide();
        HideFallbackNotice();
    }
}
