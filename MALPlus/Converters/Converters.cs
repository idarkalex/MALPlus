using System.Collections.Concurrent;
using System.Globalization;
using MALPlus.Models.Enums;
using MALPlus.XShared.Utils;

namespace MALPlus.Converters;

public static class FullResFileImageSource
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FileImageSource, object> Markers = new();
    private static readonly object MarkerValue = new();

    public static FileImageSource Create(string file)
    {
        var source = new FileImageSource { File = file };
        Markers.AddOrUpdate(source, MarkerValue);
        return source;
    }

    public static bool IsFullRes(IFileImageSource source) =>
        source is FileImageSource fis && Markers.TryGetValue(fis, out _);
}

public class StringToImageSourceConverter : IValueConverter
{
    // Every poster, avatar and thumbnail in the app goes through here, and a binding
    // is re-evaluated on every traversal and every cell recycle. Returning a NEW
    // UriImageSource each time made the image loader treat every re-evaluation as a
    // new source, so the same handful of posters were re-decoded over and over during
    // a single navigation. One shared instance per URL removes that entirely.
    private static readonly LruCache<UriImageSource> Sources = new(800);

    // Poster variant already on disk, so the decoded copy does not have to survive the view.
    private static readonly LruCache<FileImageSource> LocalSources = new(800);
    private static readonly LruCache<FileImageSource> FullLocalSources = new(64);
    private static readonly LruCache<ImageSource> CompactSources = new(256);
    private static readonly ConcurrentDictionary<string, Task> InFlightDownloads = new(StringComparer.Ordinal);
    private static readonly LruCache<string> UrlToPath = new(1500);
    private static readonly ConcurrentDictionary<string, byte> ExistingCacheFiles = new(StringComparer.OrdinalIgnoreCase);
    private static volatile bool _cacheIndexReady;
    private static int _cacheIndexStarted;
    private static readonly Lazy<string> CacheDir = new(() => FileSystem.CacheDirectory);

    static StringToImageSourceConverter()
    {
        EnsureCacheIndexStarted();
    }

    private static void EnsureCacheIndexStarted()
    {
        if (Interlocked.CompareExchange(ref _cacheIndexStarted, 1, 0) != 0)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                var dir = CacheDir.Value;
                if (Directory.Exists(dir))
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "*.img"))
                        ExistingCacheFiles.TryAdd(file, 0);
                }
            }
            catch
            {
            }
            finally
            {
                _cacheIndexReady = true;
            }
        });
    }

    /// <summary>
    ///     Bounded least-recently-used map for the image-source caches. The previous behaviour
    ///     cleared the whole dictionary once it passed 800 entries, so one long scroll threw
    ///     away every poster still on screen and the next screens re-decoded all of them.
    ///     Evicting only the coldest entries keeps the working set (the visible rail/grid) resident.
    /// </summary>
    private sealed class LruCache<TValue>
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, TValue>>> _index;
        private readonly LinkedList<KeyValuePair<string, TValue>> _order = new();
        private readonly int _capacity;

        public LruCache(int capacity)
        {
            _capacity = capacity;
            _index = new Dictionary<string, LinkedListNode<KeyValuePair<string, TValue>>>(StringComparer.Ordinal);
        }

        public int Count
        {
            get { lock (_lock) return _index.Count; }
        }

        public bool TryGetValue(string key, out TValue value)
        {
            lock (_lock)
            {
                if (_index.TryGetValue(key, out var node))
                {
                    TouchLocked(node);
                    value = node.Value.Value;
                    return true;
                }
                value = default;
                return false;
            }
        }

        public bool ContainsKey(string key)
        {
            lock (_lock) return _index.ContainsKey(key);
        }

        public TValue GetOrAdd(string key, Func<string, TValue> factory)
        {
            lock (_lock)
            {
                if (_index.TryGetValue(key, out var existing))
                {
                    TouchLocked(existing);
                    return existing.Value.Value;
                }
                var created = factory(key);
                AddLocked(key, created);
                return created;
            }
        }

        public void Set(string key, TValue value)
        {
            lock (_lock)
            {
                if (_index.TryGetValue(key, out var existing))
                {
                    existing.Value = new KeyValuePair<string, TValue>(key, value);
                    TouchLocked(existing);
                    return;
                }
                AddLocked(key, value);
            }
        }

        private void TouchLocked(LinkedListNode<KeyValuePair<string, TValue>> node)
        {
            _order.Remove(node);
            _order.AddFirst(node);
        }

        private void AddLocked(string key, TValue value)
        {
            var node = _order.AddFirst(new KeyValuePair<string, TValue>(key, value));
            _index[key] = node;
            while (_index.Count > _capacity)
            {
                var last = _order.Last;
                _order.RemoveLast();
                _index.Remove(last.Value.Key);
            }
        }
    }

    public static event Action<string> ImageDownloaded;

    internal static string StripCacheBuster(string url)
    {
        var idx = url.IndexOf("#_r=", StringComparison.Ordinal);
        return idx >= 0 ? url.Substring(0, idx) : url;
    }

    private static string CleanCacheKeyUrl(string url) => StripCacheBuster(url);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string url || string.IsNullOrWhiteSpace(url))
            return null;

        url = CleanCacheKeyUrl(url);
        var paramStr = parameter as string;
        var wantFull = string.Equals(paramStr, "full", StringComparison.OrdinalIgnoreCase);
        var wantCompact = string.Equals(paramStr, "compact", StringComparison.OrdinalIgnoreCase);

        if (url.StartsWith("res://", StringComparison.Ordinal))
            return ImageSource.FromResource(url.Substring(6), typeof(StringToImageSourceConverter).Assembly);

#if ANDROID
        if (wantCompact)
            return GetOrCreateCompactSource(url);
#endif

        var sourceCache = wantFull ? FullLocalSources : LocalSources;
        if (sourceCache.TryGetValue(url, out var local))
            return local;

        // If the value is already a direct local file path (e.g. seeded studio icon), return it immediately.
        // Never call File.Exists on remote HTTP/HTTPS URLs.
        var isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!isHttp && File.Exists(url))
        {
            var direct = wantFull
                ? FullResFileImageSource.Create(url)
                : new FileImageSource { File = url };
            sourceCache.Set(url, direct);
            return direct;
        }

        // With a stable cache name the file can already be on disk from a previous
        // session (or evicted from the 800-entry LocalSources LRU), so serve it immediately
        // instead of going back to the network.
        var path = UrlToPath.GetOrAdd(url, static u => Path.Combine(CacheDir.Value, CacheFileFor(u)));
        var existsOnDisk = _cacheIndexReady
            ? ExistingCacheFiles.ContainsKey(path)
            : ExistingCacheFiles.ContainsKey(path) || File.Exists(path);
        if (existsOnDisk)
        {
#if ANDROID
            DownsampleOversizedFileIfNeeded(path);
            if (url.Contains("club", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length > 400_000)
                MALPlus.Services.AppLog.Warn("ImgGuard", $"file-hit {Path.GetFileName(path)} full={wantFull} len={new FileInfo(path).Length} url={url}");
#endif
            ExistingCacheFiles.TryAdd(path, 0);
            var cached = wantFull
                ? FullResFileImageSource.Create(path)
                : new FileImageSource { File = path };
            sourceCache.Set(url, cached);
            return cached;
        }

        // Start pulling the file down once per URL in the background (deduplicated with PrewarmUrlAsync).
        if (!InFlightDownloads.ContainsKey(url))
            _ = GetOrStartDownloadAsync(url, path, bypassGate: wantFull);

#if ANDROID
        // On Android, NEVER return a raw UriImageSource: Glide/ImageView bypasses our
        // downsampling and crashes RecordingCanvas when a user-uploaded image decodes >100 MB.
        MALPlus.Services.AppLog.Warn("ImgGuard", $"stream-hit full={wantFull} param={paramStr ?? "null"} url={url}");
        return new StreamImageSource
        {
            Stream = async cancellationToken =>
            {
                try
                {
                    if (!File.Exists(path))
                        await GetOrStartDownloadAsync(url, path, bypassGate: wantFull).ConfigureAwait(false);
                    if (File.Exists(path))
                    {
                        DownsampleOversizedFileIfNeeded(path);
                        ExistingCacheFiles.TryAdd(path, 0);
                        sourceCache.Set(url, wantFull
                            ? FullResFileImageSource.Create(path)
                            : new FileImageSource { File = path });
                        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                        return new MemoryStream(bytes, writable: false);
                    }
                }
                catch
                {
                }
                return Stream.Null;
            }
        };
#else
#if WINDOWS
        if (url.Contains("animenewsnetwork.com", StringComparison.OrdinalIgnoreCase))
            return null;
#endif
        return Sources.GetOrAdd(url, static key => new UriImageSource
        {
            Uri = new Uri(key),
            // Bitmaps used to be cached for 30 days with no size cap, so a details page that
            // warms Related/Recommendations/Characters/Staff held ~380MB of decoded artwork
            // (measured, all of it in GL mtrack) and got the process killed. The files stay
            // cached on disk; only the decoded copy is released with the view.
            CachingEnabled = false
        });
#endif
    }

    private static readonly HttpClient _downloadClient = CreateDownloadClient();

    private static HttpClient CreateDownloadClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip |
                                     System.Net.DecompressionMethods.Deflate |
                                     System.Net.DecompressionMethods.Brotli
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
        return client;
    }

    // A details page warms Related/Recommendations/Characters/Staff at once, which is
    // dozens of posters. Fetching them all at full speed saturated the connection and
    // left the hero poster's own request queued behind them for seconds.
    private static readonly SemaphoreSlim _downloadGate = new(4);

    // string.GetHashCode() is randomized per process in .NET, so the cache file got a
    // different name on every launch and the disk cache never hit again. SHA1 is stable.
    private static string CacheFileFor(string url)
    {
        var hash = System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url));
        return System.Convert.ToHexString(hash).ToLowerInvariant() + ".img";
    }

    public static string TryGetCachedFilePath(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        url = CleanCacheKeyUrl(url);
        var path = UrlToPath.GetOrAdd(url, static u => Path.Combine(CacheDir.Value, CacheFileFor(u)));
        if (ExistingCacheFiles.ContainsKey(path) || File.Exists(path))
        {
            ExistingCacheFiles.TryAdd(path, 0);
            return path;
        }
        return null;
    }

    public static Task PrewarmUrlAsync(string url) => PrewarmUrlCoreAsync(url, bypassGate: false);

    public static Task PrewarmPriorityUrlAsync(string url) => PrewarmUrlCoreAsync(url, bypassGate: true);

    private static async Task PrewarmUrlCoreAsync(string url, bool bypassGate)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        url = CleanCacheKeyUrl(url);
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return;
        if (LocalSources.ContainsKey(url))
            return;

        var path = UrlToPath.GetOrAdd(url, static u => Path.Combine(CacheDir.Value, CacheFileFor(u)));
        if (ExistingCacheFiles.ContainsKey(path) || File.Exists(path))
        {
            ExistingCacheFiles.TryAdd(path, 0);
            LocalSources.Set(url, new FileImageSource { File = path });
            return;
        }

        await GetOrStartDownloadAsync(url, path, bypassGate).ConfigureAwait(false);
    }

    private static Task GetOrStartDownloadAsync(string url, string path, bool bypassGate = false)
    {
        return InFlightDownloads.GetOrAdd(url, static (key, state) => DownloadAndCleanupAsync(key, state.Path, state.BypassGate), (Path: path, BypassGate: bypassGate));
    }

    private static async Task DownloadAndCleanupAsync(string url, string path, bool bypassGate)
    {
        try
        {
            await DownloadToDiskAsync(url, path, bypassGate).ConfigureAwait(false);
        }
        finally
        {
            InFlightDownloads.TryRemove(url, out _);
        }
    }

    private static bool LooksLikeHtml(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 6)
            return true;
        int i = 0;
        while (i < bytes.Length && i < 32 && (bytes[i] == ' ' || bytes[i] == '\t' || bytes[i] == '\r' || bytes[i] == '\n'))
            i++;
        return i < bytes.Length && bytes[i] == '<';
    }

    private static async Task DownloadToDiskAsync(string url, string path, bool bypassGate)
    {
        try
        {
            var downloadedNow = false;
            if (!File.Exists(path))
            {
                if (!bypassGate)
                    await _downloadGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (!File.Exists(path))
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, url);
                        if (url.Contains("animenewsnetwork.com", StringComparison.OrdinalIgnoreCase))
                            req.Headers.Referrer = new Uri("https://www.animenewsnetwork.com/");
                        using var resp = await _downloadClient.SendAsync(req).ConfigureAwait(false);
                        if (!resp.IsSuccessStatusCode)
                            return;
                        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                        if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                            return;
                        var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (bytes == null || bytes.Length == 0 || LooksLikeHtml(bytes))
                            return;
#if ANDROID
                        bytes = DownsampleOversizedBytesIfNeeded(bytes);
                        if (bytes == null || bytes.Length == 0)
                            return;
#endif
                        var tmpPath = path + ".tmp";
                        await File.WriteAllBytesAsync(tmpPath, bytes).ConfigureAwait(false);
                        File.Move(tmpPath, path, overwrite: true);
                        ExistingCacheFiles.TryAdd(path, 0);
                        downloadedNow = true;
                    }
                }
                finally
                {
                    if (!bypassGate)
                        _downloadGate.Release();
                }
            }
            if (File.Exists(path))
            {
                ExistingCacheFiles.TryAdd(path, 0);
                LocalSources.Set(url, new FileImageSource { File = path });
                if (downloadedNow && ImageDownloaded != null)
                {
                    var handler = ImageDownloaded;
                    MainThread.BeginInvokeOnMainThread(() => handler.Invoke(url));
                }
            }
        }
        catch
        {
            // an image that will not download just keeps using the remote source
        }
    }

#if ANDROID
    private static ImageSource GetOrCreateCompactSource(string url)
    {
        if (CompactSources.TryGetValue(url, out var cachedCompact))
            return cachedCompact;

        var isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!isHttp)
            return File.Exists(url) ? new FileImageSource { File = url } : null;

        var compactPath = Path.Combine(CacheDir.Value, CacheFileFor(url).Replace(".img", "_c.img", StringComparison.Ordinal));
        if (File.Exists(compactPath))
        {
            if (new FileInfo(compactPath).Length > 0)
            {
                var localCompact = new FileImageSource { File = compactPath };
                CompactSources.Set(url, localCompact);
                return localCompact;
            }
            try { File.Delete(compactPath); } catch { }
        }

        // Never return a raw UriImageSource for user-uploaded club images: Android's
        // RecordingCanvas crashes if an 8K+ image bypasses downsampling. StreamImageSource
        // guarantees aggressive compression before the bitmap ever reaches ImageView.
        var streamSource = new StreamImageSource
        {
            Stream = async cancellationToken =>
            {
                try
                {
                    if (!File.Exists(compactPath))
                        await DownloadCompactToDiskAsync(url, compactPath, cancellationToken).ConfigureAwait(false);
                    if (File.Exists(compactPath))
                    {
                        CompactSources.Set(url, new FileImageSource { File = compactPath });
                        var bytes = await File.ReadAllBytesAsync(compactPath, cancellationToken).ConfigureAwait(false);
                        return new MemoryStream(bytes, writable: false);
                    }
                }
                catch
                {
                }
                return Stream.Null;
            }
        };
        CompactSources.Set(url, streamSource);
        return streamSource;
    }

    private static async Task DownloadCompactToDiskAsync(string url, string path, CancellationToken ct)
    {
        await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(path))
                return;
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (url.Contains("animenewsnetwork.com", StringComparison.OrdinalIgnoreCase))
                req.Headers.Referrer = new Uri("https://www.animenewsnetwork.com/");
            using var resp = await _downloadClient.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return;
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                return;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0 || LooksLikeHtml(bytes))
                return;
#if ANDROID
            bytes = CompressCompactBytes(bytes, maxEdge: 720, quality: 65);
            if (bytes == null || bytes.Length == 0)
                return;
#endif
            var tmpPath = path + ".tmp";
            await File.WriteAllBytesAsync(tmpPath, bytes, ct).ConfigureAwait(false);
            File.Move(tmpPath, path, overwrite: true);
            MALPlus.Services.AppLog.Info("ImgGuard", $"compact-saved {Path.GetFileName(path)} bytes={bytes.Length} url={url}");
        }
        finally
        {
            _downloadGate.Release();
        }
    }

#if ANDROID
    private static byte[] CompressCompactBytes(byte[] bytes, int maxEdge, int quality)
    {
        try
        {
            var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
            Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
                return null;

            if (bounds.OutWidth > 1500 || bounds.OutHeight > 1500)
                MALPlus.Services.AppLog.Warn("ImgGuard", $"compact-in {bounds.OutWidth}x{bounds.OutHeight} bytes={bytes.Length}");

            var sample = 1;
            while ((bounds.OutWidth / sample) > maxEdge * 2 || (bounds.OutHeight / sample) > maxEdge * 2)
                sample *= 2;

            var decodeOpts = new Android.Graphics.BitmapFactory.Options
            {
                InSampleSize = sample,
                InPreferredConfig = Android.Graphics.Bitmap.Config.Rgb565
            };
            using var decoded = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, decodeOpts);
            if (decoded == null)
                return null;

            Android.Graphics.Bitmap toCompress = decoded;
            Android.Graphics.Bitmap scaled = null;
            try
            {
                var longest = Math.Max(decoded.Width, decoded.Height);
                if (longest > maxEdge)
                {
                    var ratio = (double)maxEdge / longest;
                    var tw = Math.Max(1, (int)Math.Round(decoded.Width * ratio));
                    var th = Math.Max(1, (int)Math.Round(decoded.Height * ratio));
                    scaled = Android.Graphics.Bitmap.CreateScaledBitmap(decoded, tw, th, true);
                    if (scaled != null)
                        toCompress = scaled;
                }
                using var ms = new MemoryStream();
                if (toCompress.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg, quality, ms))
                    return ms.ToArray();
            }
            finally
            {
                if (scaled != null && !ReferenceEquals(scaled, decoded))
                    scaled.Dispose();
            }
        }
        catch { }
        return null;
    }
#endif

    // Android's RecordingCanvas throws a fatal RuntimeException when drawing a
    // bitmap larger than ~100 MB (e.g. an 8K user-uploaded club/forum image).
    // Keep every cached bitmap comfortably below that limit.
    private const long MaxDecodedBitmapBytes = 32L * 1024 * 1024;
    private const int MaxDecodedEdgePx = 2560;
    private const long DownsampleCheckMinFileBytes = 0L;
    private static readonly ConcurrentDictionary<string, byte> CheckedSafeFiles = new(StringComparer.OrdinalIgnoreCase);

    private static int ComputeSafeSampleSize(int width, int height)
    {
        var sample = 1;
        while ((width / sample) > MaxDecodedEdgePx ||
               (height / sample) > MaxDecodedEdgePx ||
               ((long)(width / sample) * (height / sample) * 4L) > MaxDecodedBitmapBytes)
        {
            sample *= 2;
        }
        return sample;
    }

    private static byte[] DownsampleOversizedBytesIfNeeded(byte[] bytes)
    {
        try
        {
            if (bytes == null || bytes.Length < 100_000)
                return bytes;

            var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
            Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
                return bytes;

            var sample = ComputeSafeSampleSize(bounds.OutWidth, bounds.OutHeight);
            if (sample <= 1)
                return bytes;

            MALPlus.Services.AppLog.Warn("ImgGuard", $"downsample-in {bounds.OutWidth}x{bounds.OutHeight} sample={sample} bytes={bytes.Length}");

            var decodeOpts = new Android.Graphics.BitmapFactory.Options
            {
                InSampleSize = sample,
                InPreferredConfig = Android.Graphics.Bitmap.Config.Argb8888
            };
            using var bmp = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, decodeOpts);
            if (bmp == null)
                return null;

            using var ms = new MemoryStream();
            if (bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg, 93, ms))
                return ms.ToArray();
            return null;
        }
        catch { }
        return null;
    }

    private static void DownsampleOversizedFileIfNeeded(string path)
    {
        if (CheckedSafeFiles.ContainsKey(path))
            return;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return;
            if (info.Length < DownsampleCheckMinFileBytes)
            {
                CheckedSafeFiles.TryAdd(path, 0);
                return;
            }

            var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
            Android.Graphics.BitmapFactory.DecodeFile(path, bounds);
            if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
            {
                CheckedSafeFiles.TryAdd(path, 0);
                return;
            }

            var sample = ComputeSafeSampleSize(bounds.OutWidth, bounds.OutHeight);
            if (sample <= 1)
            {
                CheckedSafeFiles.TryAdd(path, 0);
                return;
            }

            MALPlus.Services.AppLog.Warn("ImgGuard", $"downsample-file {Path.GetFileName(path)} {bounds.OutWidth}x{bounds.OutHeight} sample={sample}");
            var decodeOpts = new Android.Graphics.BitmapFactory.Options
            {
                InSampleSize = sample,
                InPreferredConfig = Android.Graphics.Bitmap.Config.Argb8888
            };
            using var bmp = Android.Graphics.BitmapFactory.DecodeFile(path, decodeOpts);
            if (bmp != null)
            {
                var tmpPath = path + ".safe.tmp";
                using (var fs = File.Create(tmpPath))
                    bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg, 93, fs);
                File.Move(tmpPath, path, overwrite: true);
            }
            CheckedSafeFiles.TryAdd(path, 0);
        }
        catch { }
    }
#endif

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
///     Picks between two colours with a bool, so a chip can look tappable without a second template.
///     The parameter is the colour to use when the value is true.
/// </summary>
public class BoolToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var on = value is bool b && b;
        if (!on) return Colors.Transparent;
        var onColor = parameter as string;
        if (string.Equals(onColor, "TabChipInactiveBg", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(onColor) || onColor == "#14293D")
        {
            return Application.Current?.Resources.TryGetValue("TabChipInactiveBg", out var val) == true && val is Color c
                ? c
                : MALPlus.Services.ThemeService.CurrentChipBg;
        }
        try
        {
            return Color.FromArgb(onColor);
        }
        catch
        {
            return MALPlus.Services.ThemeService.CurrentChipBg;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string s)
            {
                if (parameter is string param && param == "nonempty")
                    return !string.IsNullOrWhiteSpace(s);
                if (parameter is string param3 && param3 == "longtext")
                    return s.Length > 200;
                if (parameter is string param4 && param4 == "spoiler")
                    return s.Contains("spoiler", StringComparison.OrdinalIgnoreCase) || s.Contains("spoil", StringComparison.OrdinalIgnoreCase);
                if (parameter is string param5 && param5 == "voice")
                    return s.Contains("voice", StringComparison.OrdinalIgnoreCase) || s.Contains("seiyuu", StringComparison.OrdinalIgnoreCase) || s.Contains("voice actor", StringComparison.OrdinalIgnoreCase) || s.Contains("seiyu", StringComparison.OrdinalIgnoreCase);
                return !string.IsNullOrEmpty(s);
            }
            if (parameter is string paramHasItems && paramHasItems == "hasitems")
            {
                if (value is int itemCount)
                    return itemCount > 0;
                if (value is System.Collections.ICollection col)
                    return col.Count > 0;
                if (value is System.Collections.IEnumerable list)
                {
                    foreach (var _ in list)
                        return true;
                }
                return false;
            }
            if (value is bool b)
            {
                if (parameter is string param3 && param3 == "invert")
                    return !b;
                return b;
            }
            if (value is int count)
            {
                return count != 0;
            }
            if (value is System.Enum en)
            {
                // RelatedItemType.Anime=0 (default) → hidden; Manga/Unknown (nonzero) → visible
                return System.Convert.ToInt32(en) != 0;
            }
            if (value == null)
            {
                // A null object still has to honour "invert", otherwise both the
                // visible and the inverted binding resolve to false and the page
                // renders completely blank.
                return parameter is string nullParam && nullParam == "invert";
            }
            if (parameter is string objParam)
            {
                if (objParam == "invert")
                    return false;
                if (objParam == "nonempty")
                    return true;
            }
            return true;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

public class IntEqualityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int current && parameter is string param && int.TryParse(param, out int target))
            return current == target;
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class HtmlSourceConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string html && !string.IsNullOrWhiteSpace(html))
        {
            return new HtmlWebViewSource { Html = html };
        }
        return new HtmlWebViewSource { Html = "" };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class AiringStatusVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return AirTimeUtils.IsCurrentlyAiringStatus(value as string);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class MultiAndConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        return values.All(v => v is bool b && b);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class MultiOrConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        return values.Any(v => v is bool b && b);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
