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
/// </summary>
public partial class ImageViewerOverlay : ContentView
{
    private const double MaxScale = 4d;
    private const double MinScale = 1d;

    private string _url;
    private string _title;
    private double _sourceAspect;
    private int _loadGeneration;
    private CancellationTokenSource _statusToken;

#if !ANDROID
    private double _pinchStartScale = MinScale;
    private double _panStartX;
    private double _panStartY;
    private bool _isPinching;
#endif

    public ImageViewerOverlay()
    {
        InitializeComponent();
        ZoomHost.SizeChanged += OnZoomHostSizeChanged;

#if ANDROID
        ZoomHost.HandlerChanged += OnZoomHostHandlerChanged;
#else
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinchUpdated;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += OnDoubleTapped;
        ZoomHost.GestureRecognizers.Add(pinch);
        ZoomHost.GestureRecognizers.Add(pan);
        ZoomHost.GestureRecognizers.Add(doubleTap);
#endif
    }

    public bool IsOpen => Root.IsVisible;

    private void OnZoomHostSizeChanged(object sender, EventArgs e)
    {
#if !WINDOWS
        if (ZoomHost.Width > 0 && ZoomHost.Height > 0)
        {
            ZoomHost.Clip = new Microsoft.Maui.Controls.Shapes.RectangleGeometry
            {
                Rect = new Rect(0, 0, ZoomHost.Width, ZoomHost.Height)
            };
        }
#endif
    }

    public void Show(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        _url = url;
        _title = title;
        _sourceAspect = 0;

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
        IsVisible = true;
        Root.IsVisible = true;

        Dispatcher.Dispatch(ApplyTopInset);

        var generation = ++_loadGeneration;
        _ = LoadSourceAspectAsync(best, generation);
    }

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
        }
    }

    public void Hide()
    {
        Root.IsVisible = false;
        IsVisible = false;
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

    private void UpdateZoomChrome()
    {
        if (ResetZoomButton != null)
            ResetZoomButton.IsVisible = FullImage.Scale > MinScale + 0.05d;
    }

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

    private void ApplyFocalScale(double newScale, double focusXDip, double focusYDip, double deltaFocusXDip = 0, double deltaFocusYDip = 0)
    {
        var hostW = ZoomHost.Width;
        var hostH = ZoomHost.Height;
        if (hostW <= 0 || hostH <= 0)
            return;

        var oldScale = FullImage.Scale;
        var clampedScale = Math.Clamp(newScale, MinScale, MaxScale);
        if (oldScale <= 0)
            oldScale = MinScale;

        var ratio = clampedScale / oldScale;
        var dx = focusXDip - hostW / 2d;
        var dy = focusYDip - hostH / 2d;

        var tx = dx - (dx - FullImage.TranslationX) * ratio + deltaFocusXDip;
        var ty = dy - (dy - FullImage.TranslationY) * ratio + deltaFocusYDip;

        FullImage.Scale = clampedScale;
        FullImage.TranslationX = tx;
        FullImage.TranslationY = ty;

        if (clampedScale <= MinScale + 0.01d)
            ResetZoom();
        else
        {
            ClampTranslation();
            UpdateZoomChrome();
        }
    }

#if ANDROID
    private Android.Views.View _attachedHostView;
    private ViewerTouchListener _touchListener;

    private void OnZoomHostHandlerChanged(object sender, EventArgs e)
    {
        if (_attachedHostView != null)
        {
            _attachedHostView.SetOnTouchListener(null);
            _attachedHostView = null;
        }

        if (ZoomHost.Handler?.PlatformView is Android.Views.View nativeView)
        {
            _attachedHostView = nativeView;
            _touchListener ??= new ViewerTouchListener(this, nativeView.Context);
            nativeView.SetOnTouchListener(_touchListener);
        }
    }

    private sealed class ViewerTouchListener : Java.Lang.Object,
        Android.Views.View.IOnTouchListener,
        Android.Views.ScaleGestureDetector.IOnScaleGestureListener,
        Android.Views.GestureDetector.IOnDoubleTapListener,
        Android.Views.GestureDetector.IOnGestureListener
    {
        private readonly ImageViewerOverlay _owner;
        private readonly Android.Views.ScaleGestureDetector _scaleDetector;
        private readonly Android.Views.GestureDetector _gestureDetector;
        private int _activePointerId = Android.Views.MotionEvent.InvalidPointerId;
        private float _lastTouchX;
        private float _lastTouchY;
        private float _prevFocusX;
        private float _prevFocusY;

        public ViewerTouchListener(ImageViewerOverlay owner, Android.Content.Context context)
        {
            _owner = owner;
            _scaleDetector = new Android.Views.ScaleGestureDetector(context, this);
            _scaleDetector.QuickScaleEnabled = true;
            _gestureDetector = new Android.Views.GestureDetector(context, this);
            _gestureDetector.SetOnDoubleTapListener(this);
        }

        private static double Density => DeviceDisplay.MainDisplayInfo.Density > 0
            ? DeviceDisplay.MainDisplayInfo.Density
            : 1d;

        public bool OnTouch(Android.Views.View v, Android.Views.MotionEvent e)
        {
            if (e == null || !_owner.IsOpen)
                return false;

            // Ask parent containers (ScrollView/Shell) not to steal two-finger or zoomed pan gestures
            v?.Parent?.RequestDisallowInterceptTouchEvent(true);

            _scaleDetector.OnTouchEvent(e);
            _gestureDetector.OnTouchEvent(e);

            var action = e.ActionMasked;
            switch (action)
            {
                case Android.Views.MotionEventActions.Down:
                    _activePointerId = e.GetPointerId(0);
                    _lastTouchX = e.GetX(0);
                    _lastTouchY = e.GetY(0);
                    break;

                case Android.Views.MotionEventActions.Move:
                    if (!_scaleDetector.IsInProgress &&
                        _owner.FullImage.Scale > MinScale + 0.01d &&
                        _activePointerId != Android.Views.MotionEvent.InvalidPointerId)
                    {
                        var idx = e.FindPointerIndex(_activePointerId);
                        if (idx >= 0)
                        {
                            var x = e.GetX(idx);
                            var y = e.GetY(idx);
                            var d = Density;
                            _owner.FullImage.TranslationX += (x - _lastTouchX) / d;
                            _owner.FullImage.TranslationY += (y - _lastTouchY) / d;
                            _owner.ClampTranslation();
                            _lastTouchX = x;
                            _lastTouchY = y;
                        }
                    }
                    break;

                case Android.Views.MotionEventActions.PointerUp:
                {
                    var pointerIndex = e.ActionIndex;
                    var pointerId = e.GetPointerId(pointerIndex);
                    if (pointerId == _activePointerId)
                    {
                        var newIndex = pointerIndex == 0 ? 1 : 0;
                        if (newIndex < e.PointerCount)
                        {
                            _activePointerId = e.GetPointerId(newIndex);
                            _lastTouchX = e.GetX(newIndex);
                            _lastTouchY = e.GetY(newIndex);
                        }
                        else
                        {
                            _activePointerId = Android.Views.MotionEvent.InvalidPointerId;
                        }
                    }
                    break;
                }

                case Android.Views.MotionEventActions.Up:
                case Android.Views.MotionEventActions.Cancel:
                    _activePointerId = Android.Views.MotionEvent.InvalidPointerId;
                    if (_owner.FullImage.Scale <= MinScale + 0.02d)
                        _owner.ResetZoom();
                    break;
            }

            return true;
        }

        public bool OnScaleBegin(Android.Views.ScaleGestureDetector detector)
        {
            _prevFocusX = detector.FocusX;
            _prevFocusY = detector.FocusY;
            return true;
        }

        public bool OnScale(Android.Views.ScaleGestureDetector detector)
        {
            var factor = detector.ScaleFactor;
            if (float.IsNaN(factor) || float.IsInfinity(factor) || factor <= 0f)
                return false;

            var d = Density;
            var fx = detector.FocusX;
            var fy = detector.FocusY;
            var dfx = (fx - _prevFocusX) / d;
            var dfy = (fy - _prevFocusY) / d;

            _owner.ApplyFocalScale(
                _owner.FullImage.Scale * factor,
                fx / d,
                fy / d,
                dfx,
                dfy);

            _prevFocusX = fx;
            _prevFocusY = fy;
            return true;
        }

        public void OnScaleEnd(Android.Views.ScaleGestureDetector detector)
        {
            if (_owner.FullImage.Scale <= MinScale + 0.02d)
                _owner.ResetZoom();
            else
            {
                _owner.ClampTranslation();
                _owner.UpdateZoomChrome();
            }
        }

        public bool OnDoubleTap(Android.Views.MotionEvent e)
        {
            if (_owner.FullImage.Scale > MinScale + 0.05d)
            {
                _owner.ResetZoom();
            }
            else if (e != null)
            {
                var d = Density;
                _owner.ApplyFocalScale(2.5d, e.GetX() / d, e.GetY() / d);
            }
            return true;
        }

        public bool OnDoubleTapEvent(Android.Views.MotionEvent e) => false;
        public bool OnSingleTapConfirmed(Android.Views.MotionEvent e) => false;
        public bool OnDown(Android.Views.MotionEvent e) => true;
        public bool OnFling(Android.Views.MotionEvent e1, Android.Views.MotionEvent e2, float velocityX, float velocityY) => false;
        public void OnLongPress(Android.Views.MotionEvent e) { }
        public bool OnScroll(Android.Views.MotionEvent e1, Android.Views.MotionEvent e2, float distanceX, float distanceY) => false;
        public void OnShowPress(Android.Views.MotionEvent e) { }
        public bool OnSingleTapUp(Android.Views.MotionEvent e) => false;
    }
#else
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
                var fx = e.ScaleOrigin.X * ZoomHost.Width;
                var fy = e.ScaleOrigin.Y * ZoomHost.Height;
                ApplyFocalScale(target, fx, fy);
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
        if (_isPinching || FullImage.Scale <= MinScale + 0.01d)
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

        var pos = e.GetPosition(ZoomHost);
        var fx = pos?.X ?? ZoomHost.Width / 2d;
        var fy = pos?.Y ?? ZoomHost.Height / 2d;
        ApplyFocalScale(2.5d, fx, fy);
    }
#endif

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
            return;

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
            return;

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
            await StatusPill.FadeToAsync(1, 140, Easing.CubicOut);
            if (sticky)
                return;

            await Task.Delay(3800, token);
            if (token.IsCancellationRequested)
                return;

            await StatusPill.FadeToAsync(0, 220, Easing.CubicIn);
            if (!token.IsCancellationRequested)
                StatusPill.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
