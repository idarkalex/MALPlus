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
    private CancellationTokenSource _cts;
    private SKBitmap _blurred;

    private async void OnUrlChanged(string url)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var old = _blurred;
        _blurred = null;
        old?.Dispose();
        InvalidateSurface();
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            byte[] bytes = null;
            var cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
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
            if (bytes == null)
                bytes = await _http.GetByteArrayAsync(url, token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
                return;
            SKBitmap src = null;
            try
            {
                src = SKBitmap.Decode(bytes);
                if (src == null)
                    return;
                var baked = BakeBlurred(src);
                if (token.IsCancellationRequested)
                {
                    baked?.Dispose();
                    return;
                }
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        baked?.Dispose();
                        return;
                    }
                    var prev = _blurred;
                    _blurred = baked;
                    prev?.Dispose();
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

    private static SKBitmap BakeBlurred(SKBitmap src)
    {
        const int bakedWidth = 400;
        const int pad = 64;
        var bakedHeight = Math.Max(1, (int)(bakedWidth * (float)src.Height / src.Width));
        using var padded = new SKBitmap(bakedWidth + pad * 2, bakedHeight + pad * 2);
        using (var padCanvas = new SKCanvas(padded))
        {
            // Draw source across the entire padded canvas first so outer pixels bleed with
            // matching colors instead of transparent black, then draw crisp centered source.
            padCanvas.DrawBitmap(src, new SKRect(0, 0, padded.Width, padded.Height));
            padCanvas.DrawBitmap(src, new SKRect(pad, pad, pad + bakedWidth, pad + bakedHeight));
        }

        using var blurredPadded = new SKBitmap(padded.Width, padded.Height);
        using (var blurCanvas = new SKCanvas(blurredPadded))
        using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(25, 25) })
        {
            blurCanvas.DrawBitmap(padded, new SKRect(0, 0, padded.Width, padded.Height), paint);
        }

        var dst = new SKBitmap(bakedWidth, bakedHeight);
        using var dstCanvas = new SKCanvas(dst);
        dstCanvas.DrawBitmap(
            blurredPadded,
            new SKRect(pad, pad, pad + bakedWidth, pad + bakedHeight),
            new SKRect(0, 0, bakedWidth, bakedHeight));
        return dst;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(new SKColor(0x05, 0x15, 0x22));
        var bmp = _blurred;
        if (bmp == null)
            return;
        var dst = e.Info.Rect;
        if (dst.Width <= 0 || dst.Height <= 0)
            return;
        float scale = Math.Max((float)dst.Width / bmp.Width, (float)dst.Height / bmp.Height);
        float w = bmp.Width * scale;
        float h = bmp.Height * scale;
        canvas.DrawBitmap(bmp, new SKRect((dst.Width - w) / 2f, (dst.Height - h) / 2f,
            (dst.Width + w) / 2f, (dst.Height + h) / 2f));
    }
}
