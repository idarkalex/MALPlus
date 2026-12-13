using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Converters;
using MALPlus.XShared.Utils;
using SkiaSharp;

namespace MALPlus.Controls;

/// <summary>
///     Focal-point ("smart crop") resolver for the Discover hero banner.
///     The banner is shown cover-fit in a wide hero, so the centre crop can
///     cut the subject out. This finds the hero-aspect window with the most
///     visual mass (edge saliency with a soft centre prior) on a small
///     thumbnail and returns it as relative anchors for MAUI's
///     <c>Image.AnchorX/Y</c>. Everything runs on locally cached bytes off
///     the UI thread; results are cached in memory and on disk per MAL id,
///     so repeat views apply the anchor before the image fades in.
/// </summary>
public static class HeroSmartCrop
{
    private sealed class CachedFocalPoint
    {
        public float X { get; set; }
        public float Y { get; set; }
    }

    private static readonly ConcurrentDictionary<(int MalId, bool IsManga), (float X, float Y)> Memory =
        new();

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>
    ///     Shared on-disk location for downloaded banner bytes, used by both
    ///     HeroBannerView (painting) and this resolver (focal computation) so
    ///     a banner is only ever downloaded once.
    /// </summary>
    public static string BannerBytesPath(string url)
    {
        var hash = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url));
        return Path.Combine(FileSystem.CacheDirectory, "hero_banners",
            Convert.ToHexString(hash).ToLowerInvariant() + ".img");
    }

    /// <summary>Synchronous memory-cache lookup (for applying the anchor before the source is set).</summary>
    public static bool TryGetCached(int malId, bool isManga, out float x, out float y)
    {
        if (Memory.TryGetValue((malId, isManga), out var hit))
        {
            x = hit.X;
            y = hit.Y;
            return true;
        }
        x = 0.5f;
        y = 0.5f;
        return false;
    }

    /// <summary>
    ///     Resolves (and caches) the focal anchors for a banner URL. Reads the
    ///     bytes from the shared image cache (polling briefly while the loader
    ///     downloads them); returns null when nothing usable shows up, in
    ///     which case the caller keeps its default anchor.
    /// </summary>
    public static async Task<(float X, float Y)?> ResolveAsync(
        string url, int malId, bool isManga, double heroAspect, CancellationToken ct = default)
    {
        if (malId <= 0 || string.IsNullOrWhiteSpace(url))
            return null;

        if (TryGetCached(malId, isManga, out var cx, out var cy))
            return (cx, cy);

        var diskKey = $"hero_focal3_{malId}_{(isManga ? "m" : "a")}";
        try
        {
            var disk = await DataCache.RetrieveData<CachedFocalPoint>(diskKey, "HomeFeed", 30)
                .ConfigureAwait(false);
            if (disk != null)
            {
                Memory[(malId, isManga)] = (disk.X, disk.Y);
                return (disk.X, disk.Y);
            }
        }
        catch { }

        // Prefer bytes already on disk (shared image cache, or the banner
        // view's own download). Poll briefly while the display load is in
        // flight; after ~1s fall back to downloading once and sharing the
        // file so the view never fetches the same banner twice.
        byte[] bytes = null;
        var sharedPath = BannerBytesPath(url);
        for (var attempt = 0; attempt < 30 && !ct.IsCancellationRequested && bytes == null; attempt++)
        {
            var path = StringToImageSourceConverter.TryGetCachedFilePath(url);
            if (string.IsNullOrWhiteSpace(path) && File.Exists(sharedPath))
                path = sharedPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                try { bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false); }
                catch { bytes = null; }
            }
            if (bytes == null && attempt == 5)
            {
                try
                {
                    bytes = await _http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(sharedPath));
                        await File.WriteAllBytesAsync(sharedPath, bytes, ct).ConfigureAwait(false);
                    }
                    catch { }
                }
                catch { bytes = null; }
            }
            if (bytes == null)
                await Task.Delay(200, ct).ConfigureAwait(false);
        }
        if (bytes == null)
            return null;

        var computed = await Task.Run(() => Compute(bytes, heroAspect), ct).ConfigureAwait(false);
        if (computed != null)
        {
            Memory[(malId, isManga)] = computed.Value;
            _ = DataCache.SaveData(
                new CachedFocalPoint { X = computed.Value.X, Y = computed.Value.Y },
                diskKey, "HomeFeed");
        }
        return computed;
    }

    /// <summary>
    ///     Finds the hero-aspect window with the strongest edge-gated skin
    ///     saliency (warm + pale anime skin gated by local edge activity so
    ///     smooth sunset clouds/petals do not outscore characters), plus
    ///     channel contrast and a cut-penalty for large interior skin blobs.
    /// </summary>
    public static (float X, float Y)? Compute(byte[] bytes, double heroAspect)
    {
        if (bytes == null || bytes.Length == 0 || heroAspect <= 0)
            return null;

        using var bmp = DecodeScaled(bytes, 160);
        if (bmp == null || bmp.Width < 16 || bmp.Height < 16)
            return null;

        var w = bmp.Width;
        var h = bmp.Height;
        var n = w * h;
        var lum = new float[n];
        var warmSkin = new bool[n];
        var paleSkin = new bool[n];
        var chromaVar = new float[n];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = y * w + x;
                var c = bmp.GetPixel(x, y);
                float r = c.Red, g = c.Green, b = c.Blue;
                var yCh = 0.299f * r + 0.587f * g + 0.114f * b;
                lum[idx] = yCh;

                var mean = (r + g + b) / 3f;
                var dr = r - mean;
                var dg = g - mean;
                var db = b - mean;
                chromaVar[idx] = MathF.Sqrt((dr * dr + dg * dg + db * db) / 3f) * 0.4f;

                var cb = 128f - 0.168736f * r - 0.331264f * g + 0.5f * b;
                var cr = 128f + 0.5f * r - 0.418688f * g - 0.081312f * b;
                if (yCh > 75f && cb >= 84f && cb <= 128f && cr >= 132f && cr <= 168f && r > b)
                    warmSkin[idx] = true;
                else if (yCh > 155f && cb >= 115f && cb <= 133f && cr >= 129f && cr <= 136f && r >= g)
                    paleSkin[idx] = true;
            }
        }

        // Gradient magnitude + integral image for fast 7x7 local edge density.
        var grad = new float[n];
        var gradIntegral = new double[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            double rowSum = 0;
            for (var x = 0; x < w; x++)
            {
                var xm = Math.Max(0, x - 1);
                var xp = Math.Min(w - 1, x + 1);
                var ym = Math.Max(0, y - 1);
                var yp = Math.Min(h - 1, y + 1);
                var gVal = (x > 0 && x < w - 1 ? Math.Abs(lum[y * w + xp] - lum[y * w + xm]) : 0f)
                         + (y > 0 && y < h - 1 ? Math.Abs(lum[yp * w + x] - lum[ym * w + x]) : 0f);
                grad[y * w + x] = gVal;
                rowSum += gVal;
                gradIntegral[(y + 1) * (w + 1) + x + 1] = gradIntegral[y * (w + 1) + x + 1] + rowSum;
            }
        }

        double BoxSum(double[] ii, int x0, int y0, int x1, int y1) =>
            ii[y1 * (w + 1) + x1] - ii[y0 * (w + 1) + x1]
            - ii[y1 * (w + 1) + x0] + ii[y0 * (w + 1) + x0];

        // Edge-gated saliency integral image + gated skin mask for headguard blobs.
        var salIntegral = new double[(w + 1) * (h + 1)];
        var gatedSkin = new bool[n];
        const int radius = 3;
        for (var y = 0; y < h; y++)
        {
            var by0 = Math.Max(0, y - radius);
            var by1 = Math.Min(h, y + radius + 1);
            double rowSum = 0;
            for (var x = 0; x < w; x++)
            {
                var bx0 = Math.Max(0, x - radius);
                var bx1 = Math.Min(w, x + radius + 1);
                var areaLocal = (double)(by1 - by0) * (bx1 - bx0);
                var localGrad = (float)(BoxSum(gradIntegral, bx0, by0, bx1, by1) / areaLocal);
                var gate = Math.Clamp((localGrad - 10f) / 22f, 0f, 1f);

                var idx = y * w + x;
                var skinWeight = warmSkin[idx] ? 220f : paleSkin[idx] ? 140f : 0f;
                if (skinWeight > 0f && gate > 0.25f)
                    gatedSkin[idx] = true;

                var sal = grad[idx] * 1.4f + (chromaVar[idx] + skinWeight) * gate;
                rowSum += sal;
                salIntegral[(y + 1) * (w + 1) + x + 1] = salIntegral[y * (w + 1) + x + 1] + rowSum;
            }
        }

        var blobs = ExtractInteriorBlobs(gatedSkin, w, h, minArea: 60);

        int winW, winH;
        if (w / (double)h > heroAspect)
        {
            winH = h;
            winW = Math.Max(8, (int)Math.Round(h * heroAspect));
        }
        else
        {
            winW = w;
            winH = Math.Max(8, (int)Math.Round(w / heroAspect));
        }
        winW = Math.Min(winW, w);
        winH = Math.Min(winH, h);

        var bestScore = double.NegativeInfinity;
        var bestCx = 0.5;
        var bestCy = 0.5;
        var area = (double)winW * winH;
        for (var y0 = 0; y0 + winH <= h; y0 += 2)
        {
            for (var x0 = 0; x0 + winW <= w; x0 += 2)
            {
                var cx = (x0 + winW / 2.0) / w;
                var cy = (y0 + winH / 2.0) / h;
                var dx = cx - 0.5;
                var dy = cy - 0.42;
                var prior = Math.Exp(-(dx * dx + dy * dy) / (2 * 0.33 * 0.33));
                var score = BoxSum(salIntegral, x0, y0, x0 + winW, y0 + winH) / area * (0.52 + 0.48 * prior);

                for (var b = 0; b < blobs.Count; b++)
                {
                    var pts = blobs[b];
                    var inside = 0;
                    for (var p = 0; p < pts.Length; p++)
                    {
                        var px = pts[p] & 0xFFFF;
                        var py = pts[p] >> 16;
                        if (px >= x0 && px < x0 + winW && py >= y0 && py < y0 + winH)
                            inside++;
                    }
                    if (inside > 0 && inside < pts.Length)
                    {
                        var s = Math.Sin(Math.PI * inside / pts.Length);
                        score -= 140.0 * s * s;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestCx = cx;
                    bestCy = cy;
                }
            }
        }

        return (
            (float)Math.Clamp(bestCx, 0.08, 0.92),
            (float)Math.Clamp(bestCy, 0.08, 0.92));
    }

    private static List<int[]> ExtractInteriorBlobs(bool[] mask, int w, int h, int minArea)
    {
        var blobs = new List<int[]>();
        var seen = new bool[w * h];
        var queue = new Queue<int>();
        var pts = new List<int>();
        ReadOnlySpan<int> dx = [1, -1, 0, 0];
        ReadOnlySpan<int> dy = [0, 0, 1, -1];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var start = y * w + x;
                if (!mask[start] || seen[start])
                    continue;

                seen[start] = true;
                queue.Enqueue(start);
                pts.Clear();
                int minX = x, maxX = x, minY = y, maxY = y;

                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    var cx = cur % w;
                    var cy = cur / w;
                    pts.Add((cy << 16) | cx);
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    for (var d = 0; d < 4; d++)
                    {
                        var nx = cx + dx[d];
                        var ny = cy + dy[d];
                        if (nx < 0 || nx >= w || ny < 0 || ny >= h)
                            continue;
                        var nIdx = ny * w + nx;
                        if (mask[nIdx] && !seen[nIdx])
                        {
                            seen[nIdx] = true;
                            queue.Enqueue(nIdx);
                        }
                    }
                }

                if (pts.Count >= minArea && minX > 0 && minY > 0 && maxX < w - 1 && maxY < h - 1)
                    blobs.Add(pts.ToArray());
            }
        }

        return blobs;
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
}
