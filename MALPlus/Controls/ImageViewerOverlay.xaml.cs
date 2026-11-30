using System;
using MALPlus.Services;
using MALPlus.XShared.Utils;

namespace MALPlus.Controls;

/// <summary>
///     Full screen cover viewer: the best quality cover MAL has, with save and share.
///     Dropped into a details page and driven with <see cref="Show" /> / <see cref="Hide" />.
///     Pinch zooms (1x-4x), drag moves around while zoomed, double tap resets.
/// </summary>
public partial class ImageViewerOverlay : ContentView
{
    private const double MaxScale = 4d;

    private string _url;
    private string _title;
    private double _pinchStartScale = 1d;
    private double _panStartX;
    private double _panStartY;

    public ImageViewerOverlay()
    {
        InitializeComponent();
    }

    public bool IsOpen => Root.IsVisible;

    public void Show(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        _url = url;
        _title = title;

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
        StatusLabel.IsVisible = false;
        SaveButton.IsEnabled = true;
        ShareButton.IsEnabled = true;
        ApplyTopInset();
        ResetZoom();
        Root.IsVisible = true;
    }

    /// <summary>
    ///     The window is edge to edge, so without this the bar (and its buttons) sits under the
    ///     status bar: visible, but not touchable.
    /// </summary>
    private void ApplyTopInset()
    {
#if ANDROID
        try
        {
            var density = DeviceDisplay.MainDisplayInfo.Density;
            var topPx = MALPlus.Services.WindowInsetsHelper.Insets().Top;
            TopBar.Padding = new Thickness(16, (topPx / density) + 12, 16, 12);
        }
        catch { }
#endif
    }

    public void Hide()
    {
        Root.IsVisible = false;
        FullImage.Source = null;
        StatusLabel.IsVisible = false;
        _url = null;
        _title = null;
    }

    private void ResetZoom()
    {
        FullImage.Scale = 1d;
        FullImage.TranslationX = 0d;
        FullImage.TranslationY = 0d;
    }

    private void ClampTranslation()
    {
        // Keep the zoomed picture inside the host: without this a pan can push it
        // completely out of sight and there is no way back except the double tap.
        var maxX = Math.Max(0d, (ZoomHost.Width * FullImage.Scale - ZoomHost.Width) / 2d);
        var maxY = Math.Max(0d, (ZoomHost.Height * FullImage.Scale - ZoomHost.Height) / 2d);
        FullImage.TranslationX = Math.Clamp(FullImage.TranslationX, -maxX, maxX);
        FullImage.TranslationY = Math.Clamp(FullImage.TranslationY, -maxY, maxY);
    }

    private void OnPinchUpdated(object sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                _pinchStartScale = FullImage.Scale;
                break;
            case GestureStatus.Running:
                FullImage.Scale = Math.Clamp(_pinchStartScale * e.Scale, 1d, MaxScale);
                ClampTranslation();
                break;
            case GestureStatus.Completed:
                if (FullImage.Scale <= 1.05d)
                    ResetZoom();
                break;
        }
    }

    private void OnPanUpdated(object sender, PanUpdatedEventArgs e)
    {
        if (FullImage.Scale <= 1.05d)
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
        if (FullImage.Scale > 1.05d)
            ResetZoom();
        else
        {
            FullImage.Scale = 2d;
            ClampTranslation();
        }
    }

    private void OnCloseTapped(object sender, TappedEventArgs e) => Hide();

    private async void OnSaveTapped(object sender, TappedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_url))
            return;

        SaveButton.IsEnabled = false;
        StatusLabel.Text = "Saving…";
        StatusLabel.IsVisible = true;

        var saved = await ImageSaveService.SaveAsync(_url, _title);

        StatusLabel.Text = saved ? "Saved to Pictures" : "Couldn't save the image";
        SaveButton.IsEnabled = true;
    }

    private async void OnShareTapped(object sender, TappedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_url))
            return;

        ShareButton.IsEnabled = false;
        StatusLabel.Text = "Preparing…";
        StatusLabel.IsVisible = true;

        try
        {
            var path = await ImageSaveService.DownloadToCacheAsync(_url, _title);
            if (!string.IsNullOrEmpty(path))
                await Share.Default.RequestAsync(new ShareFileRequest { File = new ShareFile(path) });
            else
                StatusLabel.Text = "Couldn't share the image";
        }
        catch (Exception)
        {
            StatusLabel.Text = "Couldn't share the image";
        }
        finally
        {
            ShareButton.IsEnabled = true;
        }
    }
}