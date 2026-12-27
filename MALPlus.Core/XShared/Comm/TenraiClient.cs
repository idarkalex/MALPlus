using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm
{
    public static class TenraiClient
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        /// <summary>
        ///     How many requests may be in flight at once.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This used to be a semaphore of ONE, on the assumption that every endpoint is a single
        ///     request. Paginated ones are not: a season is eight or nine requests, and one permit plus
        ///     the spacing below turned that into a queue. Measured on a device against a source that
        ///     answers a page in about 300ms, Spring 2026 took 18 seconds because each page waited on
        ///     the clock behind the one before it.
        ///     </para>
        ///     <para>
        ///     Three is enough to overlap a season's pages without looking like a flood: the spacing
        ///     below is still enforced between them, so the source sees at most one request every
        ///     RequestSpacingMs even while several are queued behind it.
        ///     </para>
        /// </remarks>
        /// <remarks>
        ///     <para>
        ///     Measured against the live source (2026-10-08), this is the value that matters, not the
        ///     concurrency: at 150 ms apart the source answered 429 twice in twelve requests, at
        ///     300 ms it answered 429 zero times, and 500 ms was clean but wasted half the time.
        ///     </para>
        ///     <para>
        ///     Tenrai is NOT unlimited, whatever the announcement says. Twenty requests fired back to
        ///     back came back twelve times with 429. Concurrency is therefore what it is because
        ///     parallel requests are what earn the 429, and the spacing below is what keeps the
        ///     client under the line.
        ///     </para>
        /// </remarks>
        private static readonly SemaphoreSlim RateLimiter = new SemaphoreSlim(3, 3);
        private static DateTime _lastRequest = DateTime.MinValue;

        /// <summary>
        ///     Minimum gap between two requests leaving the client.
        /// </summary>
        /// <remarks>
        ///     Three hundred milliseconds, measured rather than guessed: it is the gap at which the
        ///     source stopped answering 429. It was 120 ms, which is a request every hundred and twenty
        ///     milliseconds, about eight a second, and that is precisely what the source refuses.
        /// </remarks>
        private const int RequestSpacingMs = 300;

        /// <summary>
        ///     How many times one request is retried before the panel gives up on it.
        /// </summary>
        /// <remarks>
        ///     Two, and the delays are one and two seconds. It used to be four attempts with a two
        ///     seconds base, so a throttled page waited 2 + 4 + 8 = fourteen seconds before the list
        ///     reported anything, and that wait is the twenty second freeze the panel showed. A page
        ///     that cannot be had is better served by the rows already on screen than by holding the
        ///     whole panel hostage while it is retried.
        /// </remarks>
        private const int MaxAttempts = 2;

        private static readonly string[] BaseUrls =
        {
            "https://api.tenrai.org/v1"
        };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>
        ///     One parsed payload, kept alive by the cache and shared by every reader.
        /// </summary>
        /// <remarks>
        ///     The document is deliberately NOT disposed when the entry is evicted or replaced.
        ///     Every JsonElement handed out holds a reference to its parent document, so a caller
        ///     that is still reading one keeps the buffer alive on its own; disposing here would
        ///     turn those elements into ObjectDisposedException. Dropping the cache reference is
        ///     enough: once the last element goes, the document and its buffer are collected.
        /// </remarks>
        private sealed class CachedPayload
        {
            public JsonDocument Document;
            public DateTime FetchedAt;
            public long Stamp;
            public int SizeBytes;
        }

        private sealed class CachedPage
        {
            public JsonDocument Document;
            public bool HasNext;
            public int LastVisiblePage;
            public DateTime FetchedAt;
            public long Stamp;
            public int SizeBytes;
        }

        // Unbounded caches were the ANR: every title ever opened kept its characters, staff,
        // episodes and recommendations (a full JsonDocument each) for the life of the process,
        // which walked the managed heap into the hundreds of megabytes and turned every gen2
        // collection into a multi-second stall. These caps are entry AND byte based because one
        // long-runner's cast list is not the same size as a twelve-episode season.
        private const int DataCacheMaxEntries = 24;
        private const long DataCacheMaxBytes = 32L * 1024 * 1024;
        private const int PaginatedCacheMaxEntries = 12;
        private const long PaginatedCacheMaxBytes = 16L * 1024 * 1024;

        private static readonly Dictionary<string, CachedPayload> _dataCache = new();
        private static readonly Queue<(string key, long stamp)> _dataCacheOrder = new();
        private static long _dataCacheStamp;
        private static long _dataCacheBytes;

        private static readonly Dictionary<string, CachedPage> _paginatedCache = new();
        private static readonly Queue<(string key, long stamp)> _paginatedCacheOrder = new();
        private static long _paginatedCacheStamp;
        private static long _paginatedCacheBytes;

        private static readonly ConcurrentDictionary<string, Task<JsonElement>> _inFlight = new();
        private static readonly object _cacheLock = new object();
        private const int DataCacheTtlMinutes = 30;
        private const int PaginatedCacheTtlMinutes = 5;

        static TenraiClient()
        {
            Client.DefaultRequestHeaders.Add("User-Agent", "MalPlus/3.0");
        }

        /// <summary>
        ///     A cached payload, shared instead of cloned. Returns false when there is nothing fresh
        ///     to serve; the caller then fetches and stores.
        /// </summary>
        private static bool TryGetCachedData(string endpoint, out JsonElement data)
        {
            lock (_cacheLock)
            {
                if (_dataCache.TryGetValue(endpoint, out var cached))
                {
                    if (DateTime.UtcNow - cached.FetchedAt < TimeSpan.FromMinutes(DataCacheTtlMinutes))
                    {
                        TouchDataLocked(endpoint, cached);
                        data = cached.Document.RootElement.GetProperty("data");
                        return true;
                    }

                    RemoveDataLocked(endpoint, cached);
                }
            }

            data = default;
            return false;
        }

        private static void TouchDataLocked(string endpoint, CachedPayload entry)
        {
            entry.Stamp = ++_dataCacheStamp;
            _dataCacheOrder.Enqueue((endpoint, entry.Stamp));

            // Touches enqueue an entry per read, so the order queue would outgrow the cache it
            // orders. Rebuilding it from the live entries keeps it proportional to the cap.
            if (_dataCacheOrder.Count > DataCacheMaxEntries * 8)
            {
                _dataCacheOrder.Clear();
                foreach (var pair in _dataCache.OrderBy(p => p.Value.Stamp))
                    _dataCacheOrder.Enqueue((pair.Key, pair.Value.Stamp));
            }
        }

        private static void StoreDataLocked(string endpoint, JsonDocument document, int sizeBytes)
        {
            if (_dataCache.TryGetValue(endpoint, out var previous))
                RemoveDataLocked(endpoint, previous);

            var entry = new CachedPayload
            {
                Document = document,
                FetchedAt = DateTime.UtcNow,
                Stamp = ++_dataCacheStamp,
                SizeBytes = sizeBytes
            };

            _dataCache[endpoint] = entry;
            _dataCacheOrder.Enqueue((endpoint, entry.Stamp));
            _dataCacheBytes += sizeBytes;
            TrimDataCacheLocked();
        }

        private static void RemoveDataLocked(string endpoint, CachedPayload entry)
        {
            _dataCache.Remove(endpoint);
            _dataCacheBytes -= entry.SizeBytes;
            if (_dataCacheBytes < 0)
                _dataCacheBytes = 0;
        }

        private static void TrimDataCacheLocked()
        {
            while (_dataCache.Count > DataCacheMaxEntries || _dataCacheBytes > DataCacheMaxBytes)
            {
                if (!_dataCacheOrder.TryDequeue(out var oldest))
                {
                    // Nothing left to evict but the dictionary still says otherwise: drop the
                    // least recently used entry directly rather than spinning.
                    if (_dataCache.Count == 0)
                        break;
                    var victim = _dataCache.OrderBy(p => p.Value.Stamp).First();
                    RemoveDataLocked(victim.Key, victim.Value);
                    continue;
                }

                if (!_dataCache.TryGetValue(oldest.key, out var current) || current.Stamp != oldest.stamp)
                    continue;

                RemoveDataLocked(oldest.key, current);
            }
        }

        private static bool TryGetCachedPage(string endpoint, out List<JsonElement> items, out bool hasNext, out int lastVisiblePage)
        {
            lock (_cacheLock)
            {
                if (_paginatedCache.TryGetValue(endpoint, out var cached))
                {
                    if (DateTime.UtcNow - cached.FetchedAt < TimeSpan.FromMinutes(PaginatedCacheTtlMinutes))
                    {
                        TouchPageLocked(endpoint, cached);
                        items = MaterializeItems(cached.Document);
                        hasNext = cached.HasNext;
                        lastVisiblePage = cached.LastVisiblePage;
                        return true;
                    }

                    RemovePageLocked(endpoint, cached);
                }
            }

            items = null;
            hasNext = false;
            lastVisiblePage = 1;
            return false;
        }

        private static void TouchPageLocked(string endpoint, CachedPage entry)
        {
            entry.Stamp = ++_paginatedCacheStamp;
            _paginatedCacheOrder.Enqueue((endpoint, entry.Stamp));

            if (_paginatedCacheOrder.Count > PaginatedCacheMaxEntries * 8)
            {
                _paginatedCacheOrder.Clear();
                foreach (var pair in _paginatedCache.OrderBy(p => p.Value.Stamp))
                    _paginatedCacheOrder.Enqueue((pair.Key, pair.Value.Stamp));
            }
        }

        private static void StorePageLocked(string endpoint, JsonDocument document, bool hasNext, int lastVisiblePage, int sizeBytes)
        {
            if (_paginatedCache.TryGetValue(endpoint, out var previous))
                RemovePageLocked(endpoint, previous);

            var entry = new CachedPage
            {
                Document = document,
                HasNext = hasNext,
                LastVisiblePage = lastVisiblePage,
                FetchedAt = DateTime.UtcNow,
                Stamp = ++_paginatedCacheStamp,
                SizeBytes = sizeBytes
            };

            _paginatedCache[endpoint] = entry;
            _paginatedCacheOrder.Enqueue((endpoint, entry.Stamp));
            _paginatedCacheBytes += sizeBytes;
            TrimPaginatedCacheLocked();
        }

        private static void RemovePageLocked(string endpoint, CachedPage entry)
        {
            _paginatedCache.Remove(endpoint);
            _paginatedCacheBytes -= entry.SizeBytes;
            if (_paginatedCacheBytes < 0)
                _paginatedCacheBytes = 0;
        }

        private static void TrimPaginatedCacheLocked()
        {
            while (_paginatedCache.Count > PaginatedCacheMaxEntries ||
                   _paginatedCacheBytes > PaginatedCacheMaxBytes)
            {
                if (!_paginatedCacheOrder.TryDequeue(out var oldest))
                {
                    if (_paginatedCache.Count == 0)
                        break;
                    var victim = _paginatedCache.OrderBy(p => p.Value.Stamp).First();
                    RemovePageLocked(victim.Key, victim.Value);
                    continue;
                }

                if (!_paginatedCache.TryGetValue(oldest.key, out var current) || current.Stamp != oldest.stamp)
                    continue;

                RemovePageLocked(oldest.key, current);
            }
        }

        private static List<JsonElement> MaterializeItems(JsonDocument document)
        {
            var items = new List<JsonElement>();
            if (document.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                    items.Add(item);
            }

            return items;
        }

        private static string PreviewPayload(JsonElement root)
        {
            var raw = root.GetRawText();
            return raw.Length <= 160 ? raw : raw.Substring(0, 160);
        }

        private static Task<string> GetStringAsync(string endpoint)
        {
            return GetStringAsync(endpoint, CancellationToken.None);
        }

        private static readonly SemaphoreSlim _spacingGate = new SemaphoreSlim(1, 1);

        /// <summary>
        ///     Leaves at most one request per <see cref="RequestSpacingMs" />.
        /// </summary>
        /// <remarks>
        ///     Separate from the concurrency permit on purpose. The permit bounds how much is in
        ///     flight; this bounds how fast they are issued, and it has to be a second lock, otherwise
        ///     three permits would each read the same "time since last request" and all three would
        ///     decide they were first.
        /// </remarks>
        private static async Task ThrottleAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                await _spacingGate.WaitAsync(cancellationToken);
                try
                {
                    var wait = RequestSpacingMs - (DateTime.UtcNow - _lastRequest).TotalMilliseconds;
                    if (wait > 0)
                        await Task.Delay((int)wait, cancellationToken);
                    _lastRequest = DateTime.UtcNow;
                    return;
                }
                finally
                {
                    _spacingGate.Release();
                }
            }
        }

        private static async Task<string> GetStringCoreAsync(string url, CancellationToken cancellationToken = default)
        {
            using var response = await SendWithRetriesAsync(url, cancellationToken);
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }

        /// <summary>
        ///     Parses straight off the response stream instead of materializing the whole body as a
        ///     string first. A season of episodes is megabytes of JSON, and the string copy landed on
        ///     the large object heap only to be thrown away a moment later; the document parser reads
        ///     the UTF-8 bytes as they arrive and keeps a single pooled buffer.
        /// </summary>
        private static async Task<(JsonDocument Document, int SizeBytes)> ParseDocumentCoreAsync(
            string url, CancellationToken cancellationToken = default)
        {
            using var response = await SendWithRetriesAsync(url, cancellationToken);
            var declaredSize = response.Content.Headers.ContentLength;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            // Content-Length is the compressed size when the server gzips, which is fine: the caps
            // are a ballpark guard against a handful of huge payloads, not an exact accounting.
            var size = declaredSize.HasValue && declaredSize.Value > 0
                ? (int)System.Math.Min(declaredSize.Value, int.MaxValue)
                : 32 * 1024;
            return (document, size);
        }

        /// <summary>
        ///     Issues a request and applies the retry/backoff policy, handing back the live response.
        ///     The caller owns it and must dispose it.
        /// </summary>
        private static async Task<HttpResponseMessage> SendWithRetriesAsync(string url, CancellationToken cancellationToken)
        {
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HttpResponseMessage response;
                await RateLimiter.WaitAsync(cancellationToken);
                try
                {
                    // The gap is taken under the permit, so with several permits in flight two
                    // requests could still leave together. A second gate outside it is what keeps the
                    // promise to the source: at most one request leaves per RequestSpacingMs, however
                    // many are waiting to go.
                    await ThrottleAsync(cancellationToken);

                    // ResponseHeadersRead: the body is consumed by the caller (as a string or
                    // straight into the JSON parser) instead of being buffered twice.
                    response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (HttpRequestException)
                {
                    if (attempt >= MaxAttempts)
                        throw;
                    await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken);
                    continue;
                }
                finally
                {
                    RateLimiter.Release();
                }

                var status = (int)response.StatusCode;

                if (status == 429)
                {
                    // Capped hard, and it was not fifteen seconds for no reason. A throttled
                    // response used to park the panel for up to fourteen seconds of backoff,
                    // which read as the app hanging rather than as a refused page. The header
                    // is still honoured, but only up to two seconds; past that the caller is
                    // better served by whatever it already has than by a silent wait.
                    var retryAfterSeconds = response.Headers.RetryAfter?.Delta?.TotalSeconds;
                    var delay = System.Math.Min(retryAfterSeconds ?? 1.0 * attempt, 2.0);
                    response.Dispose();
                    if (attempt < MaxAttempts)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken);
                        continue;
                    }

                    throw new HttpRequestException("Tenrai rate limit exceeded (429).");
                }

                if (status >= 500)
                {
                    response.Dispose();
                    if (attempt < MaxAttempts)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken);
                        continue;
                    }

                    throw new HttpRequestException($"Tenrai server error {status}.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    var failedStatus = status;
                    response.Dispose();
                    throw new HttpRequestException($"Tenrai request failed: {failedStatus}");
                }

                return response;
            }

            throw new HttpRequestException("Unexpected retry exhaustion.");
        }

        public static Task<string> GetRawJsonAsync(string endpoint)
        {
            return GetStringAsync(endpoint);
        }

        public static Task<string> GetRawJsonAsync(string endpoint, CancellationToken cancellationToken)
        {
            return GetStringAsync(endpoint, cancellationToken);
        }

        /// <summary>
        ///     Parses a payload straight from the response stream, without first materializing the
        ///     whole body as a string. The caller owns the returned document and must dispose it.
        ///     Use this instead of <see cref="GetRawJsonAsync"/> plus JsonDocument.Parse: a batch
        ///     endpoint can be several megabytes, and the intermediate string was a large-object
        ///     heap allocation that existed only to be thrown away.
        /// </summary>
        public static async Task<JsonDocument> GetJsonDocumentAsync(string endpoint)
        {
            var (document, _) = await GetDocumentWithMirrorsAsync(endpoint, CancellationToken.None);
            return document;
        }

        public static async Task<JsonElement> GetDataAsync(string endpoint)
        {
            return await GetDataSingleFlightAsync(endpoint, null);
        }

        public static async Task<JsonElement> GetDataAsync(string endpoint, TimeSpan timeout)
        {
            return await GetDataSingleFlightAsync(endpoint, timeout);
        }

        /// <summary>
        /// Same contract as <see cref="GetDataAsync"/> but for endpoints whose "data" is an
        /// array (/recommendations, /characters, /staff). GetDataAsync rejects arrays on
        /// purpose so it can apply its truncated-payload guard, which meant every array
        /// endpoint silently threw and fell through to the HTML scraper.
        /// </summary>
        public static Task<JsonElement> GetDataArrayAsync(string endpoint)
        {
            return GetDataArraySingleFlightAsync(endpoint);
        }

        private static async Task<JsonElement> GetDataArraySingleFlightAsync(string endpoint)
        {
            while (true)
            {
                if (TryGetCachedData(endpoint, out var cached))
                    return cached;

                if (_inFlight.TryGetValue(endpoint, out var existing))
                    return await existing;

                var task = GetDataArrayCoreAsync(endpoint);
                if (_inFlight.TryAdd(endpoint, task))
                {
                    try
                    {
                        return await task;
                    }
                    finally
                    {
                        _inFlight.TryRemove(endpoint, out _);
                    }
                }
            }
        }

        private static async Task<JsonElement> GetDataArrayCoreAsync(string endpoint)
        {
            var (doc, size) = await GetDocumentWithMirrorsAsync(endpoint, CancellationToken.None);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                root.TryGetProperty("status", out _) ||
                root.TryGetProperty("error", out _))
            {
                var preview = PreviewPayload(root);
                doc.Dispose();
                throw new InvalidOperationException(
                    $"Tenrai returned no data for '{endpoint}': {preview}");
            }

            if (!root.TryGetProperty("data", out var result) ||
                result.ValueKind != JsonValueKind.Array ||
                result.GetArrayLength() == 0)
            {
                doc.Dispose();
                throw new InvalidOperationException($"Tenrai payload looks empty for '{endpoint}'");
            }

            // The document stays owned by the cache and is shared, not cloned: a clone copies the
            // whole payload, and at a dozen endpoints per details open that was the per-navigation
            // garbage that fed the collection pauses.
            lock (_cacheLock) StoreDataLocked(endpoint, doc, size);
            return doc.RootElement.GetProperty("data");
        }

        private static async Task<JsonElement> GetDataSingleFlightAsync(string endpoint, TimeSpan? timeout)
        {
            while (true)
            {
                if (TryGetCachedData(endpoint, out var cached))
                    return cached;

                if (_inFlight.TryGetValue(endpoint, out var existing))
                    return await existing;

                var task = GetDataCoreAsync(endpoint, timeout);
                if (_inFlight.TryAdd(endpoint, task))
                {
                    try
                    {
                        return await task;
                    }
                    finally
                    {
                        _inFlight.TryRemove(endpoint, out _);
                    }
                }
            }
        }

        private static async Task<JsonElement> GetDataCoreAsync(string endpoint, TimeSpan? timeout)
        {
            JsonDocument doc;
            int size;

            if (timeout.HasValue)
            {
                // Parse off the stream under a cancellation deadline rather than letting HttpClient
                // buffer a whole string first. Same bound, one less multi-megabyte copy.
                using var deadline = new CancellationTokenSource(timeout.Value);
                (doc, size) = await GetDocumentWithMirrorsAsync(endpoint, deadline.Token);
            }
            else
            {
                (doc, size) = await GetDocumentWithMirrorsAsync(endpoint, CancellationToken.None);
            }

            var root = doc.RootElement;

            // Tenrai answers failures with an error envelope instead of a data object. Caching one
            // of those (or a truncated body) poisons every reader for the whole TTL, which showed up
            // as character/staff pages randomly missing their about text and credit lists.
            if (root.ValueKind != JsonValueKind.Object ||
                root.TryGetProperty("status", out _) ||
                root.TryGetProperty("error", out _))
            {
                var preview = PreviewPayload(root);
                doc.Dispose();
                throw new InvalidOperationException(
                    $"Tenrai returned no data for '{endpoint}': {preview}");
            }

            if (!root.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object ||
                CountProperties(data) < 3)
            {
                doc.Dispose();
                throw new InvalidOperationException($"Tenrai payload looks truncated for '{endpoint}'");
            }

            lock (_cacheLock) StoreDataLocked(endpoint, doc, size);
            return doc.RootElement.GetProperty("data");
        }

        private static int CountProperties(JsonElement element)
        {
            var count = 0;
            foreach (var _ in element.EnumerateObject())
                if (++count >= 3)
                    break;
            return count;
        }

        private static async Task<string> GetStringAsync(string endpoint, CancellationToken cancellationToken)
        {
            Exception lastError = null;
            foreach (var baseUrl in BaseUrls)
            {
                try
                {
                    return await GetStringCoreAsync($"{baseUrl}/{endpoint}", cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (HttpRequestException e)
                {
                    lastError = e;
                }
                catch (TaskCanceledException e)
                {
                    lastError = e;
                }
            }

            throw lastError ?? new HttpRequestException("All Tenrai mirrors failed.");
        }

        private static async Task<(JsonDocument Document, int SizeBytes)> GetDocumentWithMirrorsAsync(
            string endpoint, CancellationToken cancellationToken)
        {
            Exception lastError = null;
            foreach (var baseUrl in BaseUrls)
            {
                try
                {
                    return await ParseDocumentCoreAsync($"{baseUrl}/{endpoint}", cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (HttpRequestException e)
                {
                    lastError = e;
                }
                catch (TaskCanceledException e)
                {
                    lastError = e;
                }
            }

            throw lastError ?? new HttpRequestException("All Tenrai mirrors failed.");
        }

        public static async Task<(List<JsonElement> Items, bool HasNextPage)> GetPaginatedAsync(string endpoint, CancellationToken cancellationToken = default)
        {
            var (items, hasNext, _) = await GetPaginatedWithLastPageAsync(endpoint, cancellationToken);
            return (items, hasNext);
        }

        public static async Task<(List<JsonElement> Items, bool HasNextPage, int LastVisiblePage)> GetPaginatedWithLastPageAsync(string endpoint, CancellationToken cancellationToken = default)
        {
            if (TryGetCachedPage(endpoint, out var cachedItems, out var cachedHasNext, out var cachedLastPage))
                return (cachedItems, cachedHasNext, cachedLastPage);

            var (doc, size) = await GetDocumentWithMirrorsAsync(endpoint, cancellationToken);
            var root = doc.RootElement;

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                var preview = PreviewPayload(root);
                doc.Dispose();
                throw new InvalidOperationException($"Tenrai returned no data for '{endpoint}': {preview}");
            }

            var hasNext = false;
            var lastVisiblePage = 1;
            if (root.TryGetProperty("pagination", out var pagination))
            {
                if (pagination.TryGetProperty("has_next_page", out var hasNextValue) &&
                    hasNextValue.ValueKind == JsonValueKind.True)
                    hasNext = true;
                if (pagination.TryGetProperty("last_visible_page", out var lastPageValue) &&
                    lastPageValue.ValueKind == JsonValueKind.Number)
                    lastVisiblePage = Math.Max(1, lastPageValue.GetInt32());
            }

            var items = MaterializeItems(doc);
            lock (_cacheLock) StorePageLocked(endpoint, doc, hasNext, lastVisiblePage, size);
            return (items, hasNext, lastVisiblePage);
        }

        public static async Task<List<JsonElement>> GetAllPagesAsync(Func<int, string> endpointForPage, int maxPages = 10)
        {
            var allItems = new List<JsonElement>();
            for (int page = 1; page <= maxPages; page++)
            {
                var (items, hasNext) = await GetPaginatedAsync(endpointForPage(page));
                allItems.AddRange(items);
                if (!hasNext) break;
            }
            return allItems;
        }

        /// <summary>
        ///     Every page of a paginated endpoint, fetched in parallel once the first one has said how
        ///     many there are.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The sequential loop this replaces cost one round trip PER PAGE, which for a busy season
        ///     meant eight or nine of them in a row while the grid waited: measured 27 seconds for
        ///     Spring 2026. It also multiplied badly, because a page that failed walked the mirror list
        ///     one timeout at a time, so one bad mirror cost every page the full budget instead of one.
        ///     </para>
        ///     <para>
        ///     The first page is still fetched on its own, because it is what says whether there is a
        ///     second page at all. The rest go out together and in page order, so the result is
        ///     identical to reading them in sequence.
        ///     </para>
        /// </remarks>
        public static async Task<List<JsonElement>> GetAllPagesParallelAsync(
            Func<int, string> endpointForPage, int firstPage, int lastPage, CancellationToken cancellationToken = default)
        {
            if (lastPage <= firstPage)
                return new List<JsonElement>();

            var remaining = new List<Task<List<JsonElement>>>();
            for (var page = firstPage; page <= lastPage; page++)
            {
                var captured = page;
                remaining.Add(GetPageOrEmptyAsync(endpointForPage(captured), cancellationToken));
            }

            var fetched = await Task.WhenAll(remaining);

            var all = new List<JsonElement>();
            foreach (var page in fetched)
                all.AddRange(page);
            return all;
        }

        /// <summary>
        ///     A page, or nothing.
        /// </summary>
        /// <remarks>
        ///     Never throws. A page that fails has to cost that page and nothing else: the caller
        ///     fetched the first page separately and would otherwise throw away a season it had
        ///     already paid for, because one page out of eight timed out. The page holes up instead,
        ///     which is a visibly short list rather than an empty screen.
        /// </remarks>
        private static async Task<List<JsonElement>> GetPageOrEmptyAsync(string endpoint, CancellationToken cancellationToken)
        {
            try
            {
                var (items, _) = await GetPaginatedAsync(endpoint, cancellationToken);
                return items;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                CoreLog.Warn("TenraiClient", "MALPLUS Tenrai page failed for " + endpoint + ": " + ex.GetType().Name);
                return new List<JsonElement>();
            }
        }
    }
}
