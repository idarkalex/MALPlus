using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace MALPlus.Controls;

// Blurred hero background (v2 BlurredTransformation(25) parity).
// Downloads the poster once, bakes a blurred snapshot off-thread,
// then paints it cover-fit. Never throws: failures keep a dark placeholder.
public class BlurHeroView : SKCanvasView
{
    public static readonly BindableProperty ImageUrlProperty =
        BindableProperty.Create(nameof(ImageUrl), typeof(string), typeof(BlurHeroView), null,
            propertyChanged: (b, o, n) => ((BlurHeroView)b).OnUrlChanged((string)n));

    public string ImageUrl
    {
        get => (string)GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly object _cacheLock = new();
    private static readonly Dictionary<string, SKImage> _bakedCache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> _cacheOrder = new();
    private const int MaxBakedCacheEntries = 16;

    private CancellationTokenSource _cts;
    private SKImage _blurred;
    private bool _themeHooked;

    public BlurHeroView()
    {
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;
    }

    private void OnViewLoaded(object sender, EventArgs e)
    {
        if (!_themeHooked)
        {
            _themeHooked = true;
            MALPlus.Services.ThemeService.ThemeChanged += OnThemeChanged;
        }
    }

    private void OnViewUnloaded(object sender, EventArgs e)
    {
        if (_themeHooked)
        {
            _themeHooked = false;
            MALPlus.Services.ThemeService.ThemeChanged -= OnThemeChanged;
        }
        var oldCts = Interlocked.Exchange(ref _cts, null);
        if (oldCts != null)
        {
            try { oldCts.Cancel(); } catch { }
            oldCts.Dispose();
        }
    }

    private void OnThemeChanged()
    {
        MainThread.BeginInvokeOnMainThread(InvalidateSurface);
    }

    private static SKImage TryGetCached(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        lock (_cacheLock)
        {
            if (_bakedCache.TryGetValue(url, out var img))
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
        if (string.IsNullOrWhiteSpace(url) || image == null)
            return;
        lock (_cacheLock)
        {
            if (_bakedCache.ContainsKey(url))
            {
                _cacheOrder.Remove(url);
                _cacheOrder.AddLast(url);
                _bakedCache[url] = image;
                return;
            }

            _bakedCache[url] = image;
            _cacheOrder.AddLast(url);

            while (_cacheOrder.Count > MaxBakedCacheEntries && _cacheOrder.First != null)
            {
                var oldest = _cacheOrder.First.Value;
                _cacheOrder.RemoveFirst();
                _bakedCache.Remove(oldest);
            }
        }
    }

    private async void OnUrlChanged(string url)
    {
        var newCts = new CancellationTokenSource();
        var oldCts = Interlocked.Exchange(ref _cts, newCts);
        if (oldCts != null)
        {
            try { oldCts.Cancel(); } catch { }
            oldCts.Dispose();
        }
        var token = newCts.Token;
        if (string.IsNullOrWhiteSpace(url))
        {
            _blurred = null;
            InvalidateSurface();
            return;
        }

        var cached = TryGetCached(url);
        if (cached != null)
        {
            _blurred = cached;
            InvalidateSurface();
            return;
        }

        if (_blurred == null)
            InvalidateSurface();
        try
        {
            byte[] bytes = null;
            var sharedBannerPath = HeroSmartCrop.BannerBytesPath(url);
            if (File.Exists(sharedBannerPath))
            {
                try
                {
                    bytes = await File.ReadAllBytesAsync(sharedBannerPath, token).ConfigureAwait(false);
                }
                catch
                {
                    bytes = null;
                }
            }
            if (bytes == null)
            {
                var cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
                if (string.IsNullOrEmpty(cachedPath))
                {
                    await MALPlus.Converters.StringToImageSourceConverter.PrewarmPriorityUrlAsync(url).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        return;
                    cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
                }
                if (!string.IsNullOrEmpty(cachedPath))
                {
                    try
                    {
                        bytes = await File.ReadAllBytesAsync(cachedPath, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        bytes = null;
                    }
                }
            }
            if (bytes == null)
                bytes = await _http.GetByteArrayAsync(url, token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
                return;
            SKBitmap src = null;
            try
            {
                // Banners (the wide hero art) decode at 900px so the blurred
                // backdrop stays smooth across a desktop hero; posters are
                // only ~225px wide and decode at native size anyway.
                src = DecodeScaled(bytes, 900);
                if (src == null)
                    return;
                var baked = BakeBlurred(src);
                if (baked == null)
                    return;
                PutCached(url, baked);
                if (token.IsCancellationRequested)
                    return;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (token.IsCancellationRequested)
                        return;
                    _blurred = baked;
                    InvalidateSurface();
                });
            }
            finally
            {
                src?.Dispose();
            }
        }
        catch
        {
            // Keep dark placeholder.
        }
    }

    private static SKBitmap DecodeScaled(byte[] bytes, int targetWidth)
    {
        if (bytes == null || bytes.Length == 0)
            return null;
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

    private static SKImage BakeBlurred(SKBitmap src)
    {
        // Blur at a compact working resolution (~280px wide) and upscale smoothly at draw time:
        // visually indistinguishable for a soft backdrop while ~10x faster and much lighter on RAM.
        var bakedWidth = Math.Clamp(src.Width, 200, 300);
        var blurSigma = bakedWidth >= 260 ? 8f : 6f;
        const int pad = 24;
        var bakedHeight = Math.Max(1, (int)(bakedWidth * (float)src.Height / src.Width));
        using var padded = new SKBitmap(bakedWidth + pad * 2, bakedHeight + pad * 2);
        using (var padCanvas = new SKCanvas(padded))
        {
            padCanvas.DrawBitmap(src, new SKRect(0, 0, padded.Width, padded.Height));
            padCanvas.DrawBitmap(src, new SKRect(pad, pad, pad + bakedWidth, pad + bakedHeight));
        }

        using var blurredPadded = new SKBitmap(padded.Width, padded.Height);
        using (var blurCanvas = new SKCanvas(blurredPadded))
        using (var blurFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma))
        using (var paint = new SKPaint { ImageFilter = blurFilter, FilterQuality = SKFilterQuality.Medium })
        {
            blurCanvas.DrawBitmap(padded, new SKRect(0, 0, padded.Width, padded.Height), paint);
        }

        using var dst = new SKBitmap(bakedWidth, bakedHeight);
        using (var dstCanvas = new SKCanvas(dst))
        {
            dstCanvas.DrawBitmap(
                blurredPadded,
                new SKRect(pad, pad, pad + bakedWidth, pad + bakedHeight),
                new SKRect(0, 0, bakedWidth, bakedHeight));
        }
        return SKImage.FromBitmap(dst);
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var bg = MALPlus.Services.ThemeService.CurrentBackground;
        canvas.Clear(new SKColor(
            (byte)(bg.Red * 255),
            (byte)(bg.Green * 255),
            (byte)(bg.Blue * 255),
            (byte)(bg.Alpha * 255)));
        var img = _blurred;
        if (img == null)
            return;
        var dst = e.Info.Rect;
        if (dst.Width <= 0 || dst.Height <= 0)
            return;
        float scale = Math.Max((float)dst.Width / img.Width, (float)dst.Height / img.Height);
        float w = img.Width * scale;
        float h = img.Height * scale;
        // Medium filter quality: upscaling the blurred bake with the
        // default (nearest-ish on some backends) showed blocky steps.
        using var upscalePaint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
        canvas.DrawImage(img, new SKRect((dst.Width - w) / 2f, (dst.Height - h) / 2f,
            (dst.Width + w) / 2f, (dst.Height + h) / 2f), upscalePaint);
    }
}
