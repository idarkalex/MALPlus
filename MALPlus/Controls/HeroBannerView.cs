using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace MALPlus.Controls;

/// <summary>
///     Hero banner painted cover-fit with a focal-point crop window.
///     MAUI's <c>Image.AnchorX/Y</c> do not move the AspectFill crop (the
///     element itself fills the container), so the crop is done here in
///     Skia: the visible window is centred on (FocalX, FocalY), clamped to
///     the image bounds. Bitmaps are decoded once from the shared image
///     cache (or downloaded) and kept in a small LRU-style cache.
/// </summary>
public class HeroBannerView : SKCanvasView
{
    public static readonly BindableProperty ImageUrlProperty =
        BindableProperty.Create(nameof(ImageUrl), typeof(string), typeof(HeroBannerView), null,
            propertyChanged: (b, o, n) => ((HeroBannerView)b).OnUrlChanged((string)n));

    public static readonly BindableProperty FocalXProperty =
        BindableProperty.Create(nameof(FocalX), typeof(float), typeof(HeroBannerView), 0.5f,
            propertyChanged: (b, o, n) => ((HeroBannerView)b).InvalidateSurface());

    public static readonly BindableProperty FocalYProperty =
        BindableProperty.Create(nameof(FocalY), typeof(float), typeof(HeroBannerView), 0.35f,
            propertyChanged: (b, o, n) => ((HeroBannerView)b).InvalidateSurface());

    public string ImageUrl
    {
        get => (string)GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    public float FocalX
    {
        get => (float)GetValue(FocalXProperty);
        set => SetValue(FocalXProperty, value);
    }

    public float FocalY
    {
        get => (float)GetValue(FocalYProperty);
        set => SetValue(FocalYProperty, value);
    }

    public event Action FirstFramePainted;
    /// <summary>
    ///     Fired on the UI thread the instant a decoded SKImage AND its final focal point
    ///     are committed to the view (before OnPaintSurface). The splash gate listens to
    ///     this because KeepSplashPreDrawListener suppresses OnDraw/OnPaintSurface while
    ///     the splash is still up.
    /// </summary>
    public event Action ImageCommitted;

    private static readonly object _cacheLock = new();
    private static readonly Dictionary<string, SKImage> _cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> _cacheOrder = new();
    private const int MaxCachedImages = 8;

    private CancellationTokenSource _cts;
    private SKImage _image;
    private float _focalX = 0.5f;
    private float _focalY = 0.35f;
    private bool _hasPaintedFrame;
    private string _committedUrl;

    private static SKImage TryGetCached(string url)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(url, out var img))
            {
                _cacheOrder.Remove(url);
                _cacheOrder.AddLast(url);
                return img;
            }
        }
        return null;
    }

    private static void PutCached(string url, SKImage image)
    {
        lock (_cacheLock)
        {
            _cache[url] = image;
            _cacheOrder.Remove(url);
            _cacheOrder.AddLast(url);
            while (_cache.Count > MaxCachedImages && _cacheOrder.First != null)
            {
                var oldest = _cacheOrder.First.Value;
                _cacheOrder.RemoveFirst();
                // Do not call Dispose() here: an active HeroBannerView may still hold a
                // reference during an in-flight OnPaintSurface. GC reclaims it safely.
                _cache.Remove(oldest);
            }
        }
    }

    private static int GetTargetDecodeWidth()
    {
        try
        {
            var px = (int)Math.Round(DeviceDisplay.Current.MainDisplayInfo.Width);
            if (px > 0)
                return Math.Clamp(px, 600, 2560);
        }
        catch { }
        return 1440;
    }

    /// <summary>
    ///     Atomically loads banner bytes (via the shared single-flight store), resolves
    ///     its smart-crop focal point BEFORE painting, decodes the bitmap, and commits
    ///     image + focal crop in a single UI update so the hero never jumps after appearing.
    /// </summary>
    public async Task<bool> LoadAndCommitAsync(
        string url, int malId, bool isManga, double heroAspect, CancellationToken ct = default)
    {
        _cts?.Cancel();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _cts.Token;

        if (string.IsNullOrWhiteSpace(url))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _image = null;
                _committedUrl = null;
                InvalidateSurface();
            });
            return false;
        }

        // Fast path: decoded SKImage already in LRU AND focal point already known synchronously
        var cachedImg = TryGetCached(url);
        if (cachedImg != null && HeroSmartCrop.TryGetCached(malId, isManga, out var memFx, out var memFy))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (token.IsCancellationRequested)
                    return;
                _committedUrl = url;
                _focalX = memFx;
                _focalY = memFy;
                _image = cachedImg;
                SetValue(ImageUrlProperty, url);
                SetValue(FocalXProperty, memFx);
                SetValue(FocalYProperty, memFy);
                Opacity = 1;
                IsVisible = true;
                InvalidateSurface();
                ImageCommitted?.Invoke();
            });
            return true;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var bytes = await HeroSmartCrop.GetOrDownloadBannerBytesAsync(url, token).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0 || token.IsCancellationRequested)
                return false;

            // Compute/retrieve focal point from the SAME bytes BEFORE exposing the image.
            var focalTask = HeroSmartCrop.ResolveFromBytesAsync(bytes, malId, isManga, heroAspect, token);
            var targetWidth = GetTargetDecodeWidth();
            var decodeTask = Task.Run(() =>
            {
                var cached = TryGetCached(url);
                if (cached != null)
                    return cached;
                using var bmp = DecodeScaled(bytes, targetWidth);
                if (bmp == null)
                    return null;
                var img = SKImage.FromBitmap(bmp);
                PutCached(url, img);
                return TryGetCached(url) ?? img;
            }, token);

            await Task.WhenAll(focalTask, decodeTask).ConfigureAwait(false);
            if (token.IsCancellationRequested)
                return false;

            var image = decodeTask.Result;
            if (image == null)
                return false;

            var fx = focalTask.Result?.X ?? 0.5f;
            var fy = focalTask.Result?.Y ?? 0.35f;

            if (sw.ElapsedMilliseconds > 120)
                MALPlus.Services.AppLog.Warn("Perf", $"hero-prepare {sw.ElapsedMilliseconds}ms malId={malId} focal=({fx:0.00},{fy:0.00})");

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (token.IsCancellationRequested)
                    return;
                _committedUrl = url;
                _focalX = fx;
                _focalY = fy;
                _image = image;
                SetValue(ImageUrlProperty, url);
                SetValue(FocalXProperty, fx);
                SetValue(FocalYProperty, fy);
                Opacity = 1;
                IsVisible = true;
                InvalidateSurface();
                ImageCommitted?.Invoke();
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async void OnUrlChanged(string url)
    {
        // When LoadAndCommitAsync already drove this URL, skip duplicate async reload.
        if (!string.IsNullOrWhiteSpace(url) && string.Equals(url, _committedUrl, StringComparison.Ordinal) && _image != null)
            return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        if (string.IsNullOrWhiteSpace(url))
        {
            _image = null;
            _committedUrl = null;
            InvalidateSurface();
            return;
        }

        var cached = TryGetCached(url);
        if (cached != null)
        {
            _committedUrl = url;
            _image = cached;
            InvalidateSurface();
            return;
        }

        _image = null;
        InvalidateSurface();
        try
        {
            var bytes = await HeroSmartCrop.GetOrDownloadBannerBytesAsync(url, token).ConfigureAwait(false);
            if (bytes == null || token.IsCancellationRequested)
                return;

            var bmp = DecodeScaled(bytes, GetTargetDecodeWidth());
            if (bmp == null)
                return;
            using (bmp)
            {
                var image = SKImage.FromBitmap(bmp);
                PutCached(url, image);
                if (token.IsCancellationRequested)
                    return;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (token.IsCancellationRequested)
                        return;
                    _committedUrl = url;
                    _image = TryGetCached(url) ?? image;
                    InvalidateSurface();
                });
            }
        }
        catch
        {
            // Keep the backdrop visible; the blur view behind covers loads.
        }
    }

    // Same scaled-decode approach as BlurHeroView.DecodeScaled.
    private static SKBitmap DecodeScaled(byte[] bytes, int targetWidth)
    {
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec == null)
                return SKBitmap.Decode(bytes);

            var info = codec.Info;
            if (info.Width <= targetWidth || info.Width <= 0)
                return SKBitmap.Decode(codec);

            var scale = (float)targetWidth / info.Width;
            var scaledInfo = new SKImageInfo(
                Math.Max(1, targetWidth),
                Math.Max(1, (int)(info.Height * scale)),
                info.ColorType,
                info.AlphaType);
            var bmp = new SKBitmap(scaledInfo);
            var result = codec.GetPixels(scaledInfo, bmp.GetPixels());
            if (result == SKCodecResult.Success || result == SKCodecResult.IncompleteInput)
                return bmp;
            bmp.Dispose();
            return SKBitmap.Decode(bytes);
        }
        catch
        {
            return null;
        }
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var img = _image;
        if (img == null)
            return;

        var dst = e.Info.Rect;
        if (dst.Width <= 0 || dst.Height <= 0)
            return;

        // Cover-fit window: the largest hero-aspect rect inside the image,
        // centred on the focal point (clamped to the image bounds).
        var iw = (float)img.Width;
        var ih = (float)img.Height;
        var scale = Math.Max(dst.Width / iw, dst.Height / ih);
        var winW = dst.Width / scale;
        var winH = dst.Height / scale;
        var fx = _committedUrl != null ? _focalX : FocalX;
        var fy = _committedUrl != null ? _focalY : FocalY;
        var cx = Math.Clamp(fx * iw, winW / 2f, Math.Max(winW / 2f, iw - winW / 2f));
        var cy = Math.Clamp(fy * ih, winH / 2f, Math.Max(winH / 2f, ih - winH / 2f));
        var src = new SKRect(cx - winW / 2f, cy - winH / 2f, cx + winW / 2f, cy + winH / 2f);
        var sampling = scale > 1.01f
            ? new SKSamplingOptions(SKCubicResampler.Mitchell)
            : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        canvas.DrawImage(img, src, dst, sampling);

        if (!_hasPaintedFrame)
        {
            _hasPaintedFrame = true;
            MALPlus.Services.StartupTrace.TryMarkOnce("hero-banner-first-paint");
            FirstFramePainted?.Invoke();
        }
    }
}
