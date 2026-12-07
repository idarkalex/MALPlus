using System.Collections.Concurrent;
using System.Globalization;
using MALPlus.Models.Enums;
using MALPlus.XShared.Utils;

namespace MALPlus.Converters;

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

    private static string CleanCacheKeyUrl(string url)
    {
        var idx = url.IndexOf("#_r=", StringComparison.Ordinal);
        return idx >= 0 ? url.Substring(0, idx) : url;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string url || string.IsNullOrWhiteSpace(url))
            return null;

        url = CleanCacheKeyUrl(url);

        if (url.StartsWith("res://", StringComparison.Ordinal))
            return ImageSource.FromResource(url.Substring(6), typeof(StringToImageSourceConverter).Assembly);

        if (LocalSources.TryGetValue(url, out var local))
            return local;

        // If the value is already a direct local file path (e.g. seeded studio icon), return it immediately.
        // Never call File.Exists on remote HTTP/HTTPS URLs.
        var isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!isHttp && File.Exists(url))
        {
            var direct = new FileImageSource { File = url };
            LocalSources.Set(url, direct);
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
            ExistingCacheFiles.TryAdd(path, 0);
            var cached = new FileImageSource { File = path };
            LocalSources.Set(url, cached);
            return cached;
        }

        // Start pulling the file down once per URL in the background (deduplicated with PrewarmUrlAsync).
        if (!InFlightDownloads.ContainsKey(url))
            _ = GetOrStartDownloadAsync(url, path);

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

    public static async Task PrewarmUrlAsync(string url)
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

        await GetOrStartDownloadAsync(url, path).ConfigureAwait(false);
    }

    private static Task GetOrStartDownloadAsync(string url, string path)
    {
        return InFlightDownloads.GetOrAdd(url, static (key, state) => DownloadAndCleanupAsync(key, state), path);
    }

    private static async Task DownloadAndCleanupAsync(string url, string path)
    {
        try
        {
            await DownloadToDiskAsync(url, path).ConfigureAwait(false);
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

    private static async Task DownloadToDiskAsync(string url, string path)
    {
        try
        {
            var downloadedNow = false;
            if (!File.Exists(path))
            {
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
                        var tmpPath = path + ".tmp";
                        await File.WriteAllBytesAsync(tmpPath, bytes).ConfigureAwait(false);
                        File.Move(tmpPath, path, overwrite: true);
                        ExistingCacheFiles.TryAdd(path, 0);
                        downloadedNow = true;
                    }
                }
                finally
                {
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
                : Color.FromArgb("#141D2B");
        }
        return onColor;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public class TabColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int currentTab && parameter is string tabParam && int.TryParse(tabParam, out int tabIndex))
        {
            return currentTab == tabIndex ? Color.FromArgb("#FF6B00") : Colors.White;
        }
        return Colors.White;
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

public class BoolTabColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool current && parameter is string param && bool.TryParse(param, out bool target))
        {
            return current == target ? "#FF6B00" : "#FFFFFF";
        }
        return "#FFFFFF";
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

public class RelationTypeToBadgeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is RelatedItemType rt)
        {
            return rt switch
            {
                RelatedItemType.Manga => "Manga",
                RelatedItemType.Anime => "",
                _ => ""
            };
        }
        if (value is string rel && !string.IsNullOrWhiteSpace(rel))
        {
            var lower = rel.ToLowerInvariant();
            return lower switch
            {
                "prequel" => "Prequel",
                "sequel" => "Sequel",
                "parent story" => "Parent Story",
                "side story" => "Side Story",
                "alternative version" => "Alternative Version",
                "alternative setting" => "Alternative Setting",
                "full story" => "Full Story",
                "summary" => "Summary",
                "other" => "Other",
                _ => rel
            };
        }
        return "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
