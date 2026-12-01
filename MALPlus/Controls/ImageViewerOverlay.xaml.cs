using System;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using SkiaSharp;

namespace MALPlus.Controls;

/// <summary>
///     Full screen cover viewer: the best quality cover MAL has, with save and share.
///     Dropped into a details page and driven with <see cref="Show" /> / <see cref="Hide" />.
///
///     Pinch scales the picture around its centre and panning is clamped to the rendered image
///     inside the host (not to the host itself), so a zoomed cover cannot be dragged out of reach.
///     Double tap toggles between reset and 2x, and a 1:1 chip appears while zoomed because the pan
///     recognizer can swallow the double tap once the picture is larger than the screen.
/// </summary>
public partial class ImageViewerOverlay : ContentView
{
    private const double MaxScale = 4d;
    private const double MinScale = 1d;

    private string _url;
    private string _title;

    // Natural aspect (width / height) of the picture, decoded off the UI thread in Show. Used to
    // clamp panning to the actual rendered picture instead of the letterboxed host. Zero until the
    // bounds are known, in which case the host aspect is used instead.
    private double _sourceAspect;

    // Guards the aspect probe against a late result from a cover the user already closed or
    // replaced: only the newest generation may write _sourceAspect.
    private int _loadGeneration;

    private CancellationTokenSource _statusToken;

    // Gesture state. Device independent units, same space as the layout properties.
    // Only one gesture drives the transform at a time: on Android the pan recognizer also fires
    // during a two finger pinch, and letting both write TranslationX/Y made the picture jump
    // between two positions (which read as the image being drawn twice).
    private double _pinchStartScale = MinScale;
    private double _panStartX;
    private double _panStartY;
    private bool _isPinching;

    public ImageViewerOverlay()
    {
        InitializeComponent();
        ZoomHost.SizeChanged += OnZoomHostSizeChanged;
    }

    public bool IsOpen => Root.IsVisible;

    private void OnZoomHostSizeChanged(object sender, EventArgs e)
    {
        // Explicit clip: IsClippedToBounds alone has been unreliable on Android once the child is
        // scaled and translated, and the overflow read as the picture being drawn twice.
        if (ZoomHost.Width > 0 && ZoomHost.Height > 0)
        {
            ZoomHost.Clip = new Microsoft.Maui.Controls.Shapes.RectangleGeometry
            {
                Rect = new Rect(0, 0, ZoomHost.Width, ZoomHost.Height)
            };
        }
    }

    public void Show(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        _url = url;
        _title = title;
        _sourceAspect = 0;

        // The large variant is the biggest file MAL serves: the bare file name is a smaller
        // upload, so asking for it made the viewer look soft on a phone.
        var best = MalImageUrl.Normalize(url);
        FullImage.Source = new UriImageSource
        {
            Uri = new Uri(best),
            CachingEnabled = true,
            CacheValidity = TimeSpan.FromDays(3)
        };

        TitleLabel.Text = title ?? string.Empty;
        HideStatus();
        SetSaveLabel(false);
        SaveButton.Opacity = 1;
        ShareButton.Opacity = 1;
        ResetZoom();
        Root.IsVisible = true;

        // After the overlay is visible, so the platform view exists and its on-screen position can
        // be measured. Without that the bar gets the whole status bar inset on top of the page's
        // own safe area and ends up floating well below the top.
        Dispatcher.Dispatch(ApplyTopInset);

        var generation = ++_loadGeneration;
        _ = LoadSourceAspectAsync(best, generation);
    }

    /// <summary>
    ///     The window is edge to edge, so the bar needs to clear the status bar. But the page may
    ///     already start below it (MAUI applies the safe area), in which case adding the full inset
    ///     again pushed the buttons far from the top. Only the part of the inset that the overlay
    ///     does not already sit below is added.
    /// </summary>
    private void ApplyTopInset()
    {
#if ANDROID
        try
        {
            var density = DeviceDisplay.MainDisplayInfo.Density;
            var topPx = WindowInsetsHelper.Insets().Top;

            var location = new int[2];
            if (Root.Handler?.PlatformView is Android.Views.View native)
                native.GetLocationOnScreen(location);

            var extraPx = Math.Max(0, topPx - location[1]);
            TopBar.Padding = new Thickness(16, (extraPx / density) + 8, 16, 10);
        }
        catch { }
#endif
    }

    /// <summary>
    ///     Decodes just the header of the picture to learn its aspect, so panning can be clamped to
    ///     the real picture. Runs in the background; a failure simply leaves the host-aspect fallback.
    /// </summary>
    private async Task LoadSourceAspectAsync(string url, int generation)
    {
        try
        {
            var bytes = await ImageSaveService.FetchBytesAsync(url).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0 || generation != _loadGeneration)
                return;

            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            var info = codec?.Info;
            if (generation == _loadGeneration && info.HasValue &&
                info.Value.Width > 0 && info.Value.Height > 0)
                _sourceAspect = (double)info.Value.Width / info.Value.Height;
        }
        catch
        {
            // Not fatal: clamping falls back to the host aspect.
        }
    }

    public void Hide()
    {
        Root.IsVisible = false;
        FullImage.Source = null;
        HideStatus();
        ResetZoomButton.IsVisible = false;
        _url = null;
        _title = null;
        _sourceAspect = 0;
        _loadGeneration++;
    }

    // ---------------------------------------------------------------- zoom

    private void ResetZoom()
    {
        FullImage.Scale = MinScale;
        FullImage.TranslationX = 0;
        FullImage.TranslationY = 0;
        UpdateZoomChrome();
    }

    /// <summary>Shows the 1:1 reset chip only while the picture is actually zoomed.</summary>
    private void UpdateZoomChrome()
    {
        if (ResetZoomButton != null)
            ResetZoomButton.IsVisible = FullImage.Scale > MinScale + 0.05d;
    }

    /// <summary>
    ///     Half of the rendered picture, in host coordinates. With AspectFit and a centred image the
    ///     visible picture is letterboxed inside the host, so the pan bounds must come from the
    ///     picture, not from the host (otherwise a portrait cover can be dragged into empty space).
    /// </summary>
    private (double HalfW, double HalfH) RenderedHalfSize()
    {
        var hostW = ZoomHost.Width;
        var hostH = ZoomHost.Height;
        var scale = FullImage.Scale;

        if (hostW <= 0 || hostH <= 0)
            return (0, 0);

        var aspect = _sourceAspect > 0 ? _sourceAspect : hostW / hostH;

        double fitW, fitH;
        if (hostW / hostH > aspect)
        {
            fitH = hostH;
            fitW = fitH * aspect;
        }
        else
        {
            fitW = hostW;
            fitH = fitW / aspect;
        }

        return (fitW * scale / 2d, fitH * scale / 2d);
    }

    private void ClampTranslation()
    {
        if (FullImage.Scale <= MinScale + 0.01d)
        {
            FullImage.TranslationX = 0;
            FullImage.TranslationY = 0;
            return;
        }

        var (halfW, halfH) = RenderedHalfSize();
        var maxX = Math.Max(0d, halfW - ZoomHost.Width / 2d);
        var maxY = Math.Max(0d, halfH - ZoomHost.Height / 2d);

        FullImage.TranslationX = Math.Clamp(FullImage.TranslationX, -maxX, maxX);
        FullImage.TranslationY = Math.Clamp(FullImage.TranslationY, -maxY, maxY);
    }

    /// <summary>
    ///     Pinch scales around the centre of the picture. Deliberately no focal-point translation:
    ///     mixing an anchored translation with the pan recognizer (which also reports the two-finger
    ///     centroid on Android) moved the image twice per frame and looked like a duplicate. Users
    ///     zoom here and then drag with one finger.
    /// </summary>
    private void OnPinchUpdated(object sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                _isPinching = true;
                _pinchStartScale = FullImage.Scale;
                break;

            case GestureStatus.Running:
            {
                var target = Math.Clamp(_pinchStartScale * e.Scale, MinScale, MaxScale);
                FullImage.Scale = target;
                ClampTranslation();
                UpdateZoomChrome();
                break;
            }

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _isPinching = false;
                if (FullImage.Scale <= MinScale + 0.02d)
                    ResetZoom();
                else
                {
                    ClampTranslation();
                    UpdateZoomChrome();
                }
                break;
        }
    }

    private void OnPanUpdated(object sender, PanUpdatedEventArgs e)
    {
        // Ignore the pan while a pinch is in progress: both recognizers otherwise write the
        // translation on every move and the picture appears to double.
        if (_isPinching)
            return;

        if (FullImage.Scale <= MinScale + 0.01d)
            return;

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panStartX = FullImage.TranslationX;
                _panStartY = FullImage.TranslationY;
                break;

            case GestureStatus.Running:
                FullImage.TranslationX = _panStartX + e.TotalX;
                FullImage.TranslationY = _panStartY + e.TotalY;
                ClampTranslation();
                break;
        }
    }

    private void OnDoubleTapped(object sender, TappedEventArgs e)
    {
        if (FullImage.Scale > MinScale + 0.05d)
        {
            ResetZoom();
            return;
        }

        FullImage.Scale = 2d;
        ClampTranslation();
        UpdateZoomChrome();
    }

    private void OnResetZoomTapped(object sender, TappedEventArgs e) => ResetZoom();

    // ---------------------------------------------------------------- actions

    private void OnCloseTapped(object sender, TappedEventArgs e) => Hide();

    private void SetSaveLabel(bool saved)
    {
        SaveLabel.Text = saved ? "Saved" : "Save";
    }

    private async void OnSaveTapped(object sender, TappedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_url) || SaveButton.Opacity < 0.6)
            return; // already running

        SaveButton.Opacity = 0.5;
        SaveLabel.Text = "Saving…";
        ShowStatus("Saving…", StatusKind.Neutral, sticky: true);

        var path = await ImageSaveService.SaveAsync(_url, _title);

        SaveButton.Opacity = 1;
        SetSaveLabel(!string.IsNullOrEmpty(path));
        if (!string.IsNullOrEmpty(path))
            ShowStatus(path, StatusKind.Success);
        else
            ShowStatus("Couldn't save the image", StatusKind.Error);
    }

    private async void OnShareTapped(object sender, TappedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_url) || ShareButton.Opacity < 0.6)
            return; // already running

        ShareButton.Opacity = 0.5;
        ShowStatus("Preparing…", StatusKind.Neutral, sticky: true);

        try
        {
            var path = await ImageSaveService.DownloadToCacheAsync(_url, _title);
            if (!string.IsNullOrEmpty(path))
            {
                HideStatus();
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = _title ?? "Cover",
                    File = new ShareFile(path)
                });
            }
            else
            {
                ShowStatus("Couldn't share the image", StatusKind.Error);
            }
        }
        catch (Exception)
        {
            ShowStatus("Couldn't share the image", StatusKind.Error);
        }
        finally
        {
            ShareButton.Opacity = 1;
        }
    }

    // ---------------------------------------------------------------- status

    private enum StatusKind { Success, Error, Neutral }

    private void ShowStatus(string text, StatusKind kind, bool sticky = false)
    {
        _statusToken?.Cancel();
        _statusToken = new CancellationTokenSource();

        StatusLabel.Text = text;
        // Blue for everything but a failure: the request was for the popup to match the app's
        // primary action instead of showing a one off green/neutral pill.
        var accent = kind == StatusKind.Error
            ? Color.FromArgb("#FFE74C3C")
            : Color.FromArgb("#FF0066FF");
        StatusPill.BackgroundColor = accent;
        StatusPill.Stroke = new SolidColorBrush(accent);

        StatusPill.IsVisible = true;
        _ = FadeStatusAsync(sticky, _statusToken.Token);
    }

    private void HideStatus()
    {
        _statusToken?.Cancel();
        StatusPill.IsVisible = false;
        StatusPill.Opacity = 0;
    }

    private async Task FadeStatusAsync(bool sticky, CancellationToken token)
    {
        try
        {
            await StatusPill.FadeTo(1, 140, Easing.CubicOut);
            if (sticky)
                return;

            // Long enough to read a full path, which is the point of the success message.
            await Task.Delay(3800, token);
            if (token.IsCancellationRequested)
                return;

            await StatusPill.FadeTo(0, 220, Easing.CubicIn);
            if (!token.IsCancellationRequested)
                StatusPill.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            // Superseded by another status message.
        }
    }
}