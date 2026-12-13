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

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly object _cacheLock = new();
    private static readonly Dictionary<string, SKImage> _cache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> _cacheOrder = new();
    private const int MaxCachedImages = 8;

    private CancellationTokenSource _cts;
    private SKImage _image;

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
                if (_cache.TryGetValue(oldest, out var evicted))
                {
                    _cache.Remove(oldest);
                    evicted.Dispose();
                }
            }
        }
    }

    private async void OnUrlChanged(string url)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        if (string.IsNullOrWhiteSpace(url))
        {
            _image = null;
            InvalidateSurface();
            return;
        }

        var cached = TryGetCached(url);
        if (cached != null)
        {
            _image = cached;
            InvalidateSurface();
            return;
        }

        _image = null;
        InvalidateSurface();
        try
        {
            byte[] bytes = null;
            var cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
            if (!string.IsNullOrEmpty(cachedPath))
            {
                try { bytes = await File.ReadAllBytesAsync(cachedPath, token).ConfigureAwait(false); }
                catch { bytes = null; }
            }
            var sharedPath = HeroSmartCrop.BannerBytesPath(url);
            if (bytes == null && File.Exists(sharedPath))
            {
                try { bytes = await File.ReadAllBytesAsync(sharedPath, token).ConfigureAwait(false); }
                catch { bytes = null; }
            }
            if (bytes == null)
            {
                bytes = await _http.GetByteArrayAsync(url, token).ConfigureAwait(false);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(sharedPath));
                    await File.WriteAllBytesAsync(sharedPath, bytes, token).ConfigureAwait(false);
                }
                catch { }
            }
            if (token.IsCancellationRequested)
                return;

            var bmp = DecodeScaled(bytes, 1200);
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
        var cx = Math.Clamp(FocalX * iw, winW / 2f, Math.Max(winW / 2f, iw - winW / 2f));
        var cy = Math.Clamp(FocalY * ih, winH / 2f, Math.Max(winH / 2f, ih - winH / 2f));
        var src = new SKRect(cx - winW / 2f, cy - winH / 2f, cx + winW / 2f, cy + winH / 2f);
        canvas.DrawImage(img, src, dst);
    }
}
