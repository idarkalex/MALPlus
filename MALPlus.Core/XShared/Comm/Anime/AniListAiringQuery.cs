using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Anime
{
    /// <summary>
    ///     Real next-airing dates from AniList.
    ///     <para>
    ///     MyAnimeList itself does not publish a next episode date: for One Piece it answers
    ///     <c>next_episode: null</c> while still reporting <c>currently_airing</c>, and its own page
    ///     only carries the weekly broadcast slot, which is a statement about when a slot is, not
    ///     about whether a chapter comes out in it. Extrapolating from that slot is how a countdown
    ///     ends up inventing a chapter that was never announced, and how a series that changed its
    ///     broadcast day keeps counting down to the old one.
    ///     </para>
    ///     <para>
    ///     AniList's <c>nextAiringEpisode</c> is the closest thing to a real schedule that is
    ///     publicly documented, and it is the same data the reference app ends up showing.
    ///     </para>
    /// </summary>
    public static class AniListAiringQuery
    {
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        /// <summary>
        ///     AniList refuses outright anything without a browser User-Agent, and answers a plain
        ///     400 that does not say which half of the request was wrong.
        /// </summary>
        private const string ChromeUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/120.0.0.0 Safari/537.36";

        /// <summary>
        ///     Bounds how many batches can be in flight together, so several callers do not pile onto
        ///     AniList at the same instant. The request budget itself is shared with the schedule
        ///     client: AniList counts the two together, so a limit kept in one of them is no limit at
        ///     all, and the API answered 429 while each client still thought it had room.
        /// </summary>
        private static readonly SemaphoreSlim RequestGate = new(4, 4);

        /// <summary>Last failure, so a caller can log why a list came back empty.</summary>
        public static string LastError { get; private set; } = "";

        private static readonly ConcurrentDictionary<(int MalId, bool IsManga), string> BannerCache = new();

        public sealed class CachedHeroBanner
        {
            public string Url { get; set; }
        }

        /// <summary>
        ///     Resolves a horizontal banner image URL for a MAL ID (memory + persistent disk cache).
        ///     Queries AniList directly without waiting behind background poster airing batches,
        ///     falling back to Kitsu coverImage when AniList has none.
        /// </summary>
        public static async Task<string> TryGetCachedBannerImageUrlAsync(int malId, bool isManga = false)
        {
            if (malId <= 0)
                return null;
            var key = (malId, isManga);
            if (BannerCache.TryGetValue(key, out var cached))
                return string.IsNullOrEmpty(cached) ? null : cached;
            var diskKey = $"hero_banner_{malId}_{(isManga ? "m" : "a")}";
            try
            {
                var disk = await DataCache.RetrieveData<CachedHeroBanner>(diskKey, "HomeFeed", 7).ConfigureAwait(false);
                if (disk != null)
                {
                    BannerCache[key] = disk.Url ?? string.Empty;
                    return string.IsNullOrEmpty(disk.Url) ? null : disk.Url;
                }
            }
            catch { }
            return null;
        }

        public static async Task<string> GetBannerImageUrlAsync(int malId, bool isManga = false, CancellationToken ct = default)
        {
            if (malId <= 0)
                return null;

            var key = (malId, isManga);
            if (BannerCache.TryGetValue(key, out var cached))
                return string.IsNullOrEmpty(cached) ? null : cached;

            var diskKey = $"hero_banner_{malId}_{(isManga ? "m" : "a")}";
            try
            {
                var disk = await DataCache.RetrieveData<CachedHeroBanner>(diskKey, "HomeFeed", 7).ConfigureAwait(false);
                if (disk != null)
                {
                    BannerCache[key] = disk.Url ?? string.Empty;
                    return string.IsNullOrEmpty(disk.Url) ? null : disk.Url;
                }
            }
            catch
            {
            }

            string resolved = null;
            bool aniListAnswered = false;

            try
            {
                var mediaType = isManga ? "MANGA" : "ANIME";
                var body = "{\"query\":\"query($id:Int,$type:MediaType){Media(idMal:$id,type:$type){bannerImage}}\",\"variables\":{\"id\":" +
                           malId + ",\"type\":\"" + mediaType + "\"}}";
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://graphql.anilist.co")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");

                using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    aniListAnswered = true;
                    var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var data) &&
                        data.TryGetProperty("Media", out var media) &&
                        media.ValueKind == JsonValueKind.Object &&
                        media.TryGetProperty("bannerImage", out var bannerProp) &&
                        bannerProp.ValueKind == JsonValueKind.String)
                    {
                        resolved = bannerProp.GetString();
                    }
                }
            }
            catch
            {
            }

            if (string.IsNullOrWhiteSpace(resolved) && !ct.IsCancellationRequested)
            {
                resolved = await TryGetKitsuBannerAsync(malId, isManga, ct).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                BannerCache[key] = resolved;
                _ = DataCache.SaveData(new CachedHeroBanner { Url = resolved }, diskKey, "HomeFeed");
                return resolved;
            }

            if (aniListAnswered)
            {
                BannerCache[key] = string.Empty;
                _ = DataCache.SaveData(new CachedHeroBanner { Url = string.Empty }, diskKey, "HomeFeed");
            }

            return null;
        }

        /// <summary>
        ///     Resolves banner URLs for several MAL IDs in a single aliased AniList GraphQL
        ///     request, skipping entries already present in memory or persistent disk cache.
        ///     Used to pre-warm tomorrow's top pick candidates in idle background.
        /// </summary>
        public static async Task<Dictionary<(int MalId, bool IsManga), string>> GetBannerImageUrlsBatchAsync(
            IReadOnlyList<(int MalId, bool IsManga)> items,
            CancellationToken ct = default)
        {
            var result = new Dictionary<(int MalId, bool IsManga), string>();
            if (items == null || items.Count == 0)
                return result;

            var missing = new List<(int MalId, bool IsManga)>();
            foreach (var key in items.Distinct())
            {
                if (key.MalId <= 0)
                    continue;
                if (BannerCache.TryGetValue(key, out var mem))
                {
                    if (!string.IsNullOrEmpty(mem))
                        result[key] = mem;
                    continue;
                }
                var cached = await TryGetCachedBannerImageUrlAsync(key.MalId, key.IsManga).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(cached))
                {
                    result[key] = cached;
                    continue;
                }
                if (!BannerCache.ContainsKey(key))
                    missing.Add(key);
            }

            if (missing.Count == 0 || ct.IsCancellationRequested)
                return result;

            try
            {
                var sb = new StringBuilder();
                sb.Append("query{");
                for (var i = 0; i < missing.Count; i++)
                {
                    var (malId, isManga) = missing[i];
                    var mediaType = isManga ? "MANGA" : "ANIME";
                    sb.Append($"m{i}:Media(idMal:{malId},type:{mediaType}){{bannerImage}}");
                }
                sb.Append('}');

                var body = "{\"query\":\"" + sb + "\"}";
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://graphql.anilist.co")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");

                using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                    {
                        for (var i = 0; i < missing.Count; i++)
                        {
                            var key = missing[i];
                            var diskKey = $"hero_banner_{key.MalId}_{(key.IsManga ? "m" : "a")}";
                            string resolved = null;
                            if (data.TryGetProperty($"m{i}", out var media) &&
                                media.ValueKind == JsonValueKind.Object &&
                                media.TryGetProperty("bannerImage", out var bp) &&
                                bp.ValueKind == JsonValueKind.String)
                            {
                                resolved = bp.GetString();
                            }

                            if (!string.IsNullOrWhiteSpace(resolved))
                            {
                                BannerCache[key] = resolved;
                                result[key] = resolved;
                                _ = DataCache.SaveData(new CachedHeroBanner { Url = resolved }, diskKey, "HomeFeed");
                            }
                            else
                            {
                                // Fallback to Kitsu individually only when AniList lacks a banner.
                                var kitsu = !ct.IsCancellationRequested
                                    ? await TryGetKitsuBannerAsync(key.MalId, key.IsManga, ct).ConfigureAwait(false)
                                    : null;
                                var stored = kitsu ?? string.Empty;
                                BannerCache[key] = stored;
                                _ = DataCache.SaveData(new CachedHeroBanner { Url = stored }, diskKey, "HomeFeed");
                                if (!string.IsNullOrWhiteSpace(kitsu))
                                    result[key] = kitsu;
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        private static async Task<string> TryGetKitsuBannerAsync(int malId, bool isManga, CancellationToken ct)
        {
            try
            {
                var site = isManga ? "myanimelist/manga" : "myanimelist/anime";
                var kind = isManga ? "manga" : "anime";
                var url = $"https://kitsu.io/api/edge/mappings?filter[externalSite]={site}&filter[externalId]={malId}&include=item&fields[{kind}]=coverImage";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.api+json");
                request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);

                using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return null;

                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("included", out var included) ||
                    included.ValueKind != JsonValueKind.Array)
                    return null;

                foreach (var item in included.EnumerateArray())
                {
                    if (!item.TryGetProperty("attributes", out var attrs) ||
                        !attrs.TryGetProperty("coverImage", out var cover) ||
                        cover.ValueKind != JsonValueKind.Object)
                        continue;

                    if (cover.TryGetProperty("original", out var orig) && orig.ValueKind == JsonValueKind.String)
                    {
                        var s = orig.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) return s;
                    }
                    if (cover.TryGetProperty("large", out var large) && large.ValueKind == JsonValueKind.String)
                    {
                        var s = large.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) return s;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private sealed class Entry
        {
            public int MalId { get; init; }
            public DateTime? NextAirUtc { get; init; }
            public int? NextEpisodeNumber { get; init; }
            public string Status { get; init; }
        }

        public sealed class NextAirInfo
        {
            public DateTime NextAirUtc { get; init; }
            public int? NextEpisodeNumber { get; init; }
        }

        public static async Task<Dictionary<int, NextAirInfo>> GetNextAiringInfoAsync(IEnumerable<int> malIds)
        {
            var result = new Dictionary<int, NextAirInfo>();
            var ids = malIds?.Where(id => id > 0).Distinct().ToList();
            if (ids == null || ids.Count == 0)
                return result;

            LastError = "";
            foreach (var entry in await FetchBatchAsync(ids.ToArray()))
            {
                if (entry.NextAirUtc.HasValue)
                {
                    result[entry.MalId] = new NextAirInfo
                    {
                        NextAirUtc = entry.NextAirUtc.Value,
                        NextEpisodeNumber = entry.NextEpisodeNumber
                    };
                }
            }

            return result;
        }

        /// <summary>
        ///     Next airing dates for the given MyAnimeList ids, keyed by id. A series with no
        ///     declared next episode is simply absent from the result: "nothing scheduled" is not
        ///     the same as "airing at the weekly slot", and treating it as such is what this exists
        ///     to stop.
        /// </summary>
        public static async Task<Dictionary<int, DateTime>> GetNextAiringAsync(IEnumerable<int> malIds)
        {
            var info = await GetNextAiringInfoAsync(malIds);
            return info.ToDictionary(k => k.Key, v => v.Value.NextAirUtc);
        }

        /// <summary>
        ///     Status alongside the date, for the gate that decides whether a countdown belongs on
        ///     screen at all. An entry that AniList has finished still carries a stale next episode
        ///     for a while.
        /// </summary>
        public static async Task<Dictionary<int, string>> GetStatusAsync(IEnumerable<int> malIds)
        {
            var result = new Dictionary<int, string>();
            var ids = malIds?.Where(id => id > 0).Distinct().ToList();
            if (ids == null || ids.Count == 0)
                return result;

            // Not requireDate: "is this finished" is exactly the question asked about a series that
            // has no announced episode, so filtering those out here answered nothing but silence.
            foreach (var entry in await FetchBatchAsync(ids.ToArray(), requireDate: false))
            {
                if (!string.IsNullOrEmpty(entry.Status))
                    result[entry.MalId] = entry.Status;
            }
            return result;
        }

        /// <summary>
        ///     AniList silently caps a page at fifty records, so a bigger batch answers with an
        ///     arbitrary fifty of the ids and nothing says the rest were dropped. The calendar asks
        ///     about a whole season at once, which is exactly the case that lost every date it did
        ///     not happen to fit.
        /// </summary>
        private const int MaxIdsPerRequest = 50;

        /// <summary>
        ///     A whole batch is spent in requests of at most fifty ids, sent together rather than
        ///     one after another: on a slow network the batch then costs one round trip instead of
        ///     one per chunk, and the gate and the shared budget still pace how many leave at once.
        ///     Everything that arrives is merged, and a chunk that fails adds nothing.
        /// </summary>
        private static async Task<List<Entry>> FetchBatchAsync(int[] malIds, bool requireDate = true)
        {
            var output = new List<Entry>();
            var seen = new HashSet<int>();
            var chunks = malIds.Chunk(MaxIdsPerRequest)
                .Select(chunk => FetchChunkAsync(chunk.ToArray(), requireDate));
            var results = await Task.WhenAll(chunks);
            foreach (var chunk in results)
            {
                foreach (var entry in chunk)
                {
                    if (seen.Add(entry.MalId))
                        output.Add(entry);
                }
            }

            return output;
        }

        /// <summary>
        ///     One request for a chunk of series, gated so several chunks can be in flight without
        ///     walking into the request budget.
        /// </summary>
        private static async Task<List<Entry>> FetchChunkAsync(int[] malIds, bool requireDate)
        {
            var output = new List<Entry>();
            try
            {
                await RequestGate.WaitAsync();
                try
                {
                    await AniListRateLimiter.WaitAsync();
                    using var request = new HttpRequestMessage(HttpMethod.Post, "https://graphql.anilist.co")
                    {
                        Content = new StringContent(BuildBody(malIds), Encoding.UTF8, "application/json")
                    };
                    request.Headers.TryAddWithoutValidation("User-Agent", ChromeUserAgent);
                    request.Headers.TryAddWithoutValidation("Accept", "application/json");

                    using var response = await Client.SendAsync(request);
                    if (!response.IsSuccessStatusCode)
                    {
                        LastError = "HTTP " + (int)response.StatusCode;
                        return output;
                    }

                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("errors", out var errors) &&
                        errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                    {
                        LastError = errors[0].ToString();
                        LastError = LastError.Length > 200 ? LastError.Substring(0, 200) : LastError;
                        return output;
                    }

                    if (!doc.RootElement.TryGetProperty("data", out var data) ||
                        !data.TryGetProperty("Page", out var page) ||
                        !page.TryGetProperty("media", out var media) ||
                        media.ValueKind != JsonValueKind.Array)
                        return output;

                    // One MAL id can carry several AniList records, and the finished ones answer with
                    // no schedule. JoJo's Steel Ball Run is the case that mattered: its first stage
                    // came back bare and its second stage carried the episode, and keeping the
                    // first read as a series with no announced episode. A record without a date says
                    // nothing, so it is dropped when requireDate is true; when requireDate is false
                    // (status lookup), prefer RELEASING or a record with a schedule over FINISHED.
                    var byMalId = new Dictionary<int, Entry>();
                    foreach (var item in media.EnumerateArray())
                    {
                        var parsed = ParseEntry(item);
                        if (parsed == null)
                            continue;
                        if (requireDate && !parsed.NextAirUtc.HasValue)
                            continue;

                        if (!byMalId.TryGetValue(parsed.MalId, out var existing))
                        {
                            byMalId[parsed.MalId] = parsed;
                            continue;
                        }

                        var parsedReleasing = string.Equals(parsed.Status, "RELEASING", StringComparison.OrdinalIgnoreCase);
                        var existingReleasing = string.Equals(existing.Status, "RELEASING", StringComparison.OrdinalIgnoreCase);
                        if ((parsedReleasing && !existingReleasing) ||
                            (parsedReleasing == existingReleasing && parsed.NextAirUtc.HasValue && !existing.NextAirUtc.HasValue))
                        {
                            byMalId[parsed.MalId] = parsed;
                        }
                    }
                    output.AddRange(byMalId.Values);
                }
                finally
                {
                    RequestGate.Release();
                }
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name;
            }

            return output;
        }

        private static Entry ParseEntry(JsonElement media)
        {
            if (!media.TryGetProperty("idMal", out var idMal) ||
                idMal.ValueKind != JsonValueKind.Number)
                return null;

            var id = idMal.GetInt32();
            if (id <= 0)
                return null;

            var status = media.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
                ? st.GetString()
                : null;

            DateTime? next = null;
            int? episode = null;
            if (media.TryGetProperty("nextAiringEpisode", out var nae) &&
                nae.ValueKind == JsonValueKind.Object)
            {
                if (nae.TryGetProperty("airingAt", out var at) && at.ValueKind == JsonValueKind.Number)
                    next = DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()).UtcDateTime;
                if (nae.TryGetProperty("episode", out var ep) && ep.ValueKind == JsonValueKind.Number)
                    episode = ep.GetInt32();
            }

            return new Entry { MalId = id, NextAirUtc = next, NextEpisodeNumber = episode, Status = status };
        }

/// <summary>
        ///     Builds one GraphQL document asking for many series at once.
        ///     <para>
        ///     The ids go in as a single idMal_in list, and the answer is filtered above rather than
        ///     here. AniList answers the same request with one record per entry, and a series split
        ///     into stages gets one record per stage, so the caller has to keep the record that
        ///     carries the schedule instead of trusting whichever came back first.
        ///     </para>
        ///     <para>
        ///     Four openings here: the operation, Page, media and nextAiringEpisode, closed in that
        ///     order. One brace short answers a bare "Syntax Error: Expected Name, found EOF" with a
        ///     column and no explanation, and every series then looks like it has no announced
        ///     episode at all.
        ///     </para>
        /// </summary>
        private static string BuildBody(int[] malIds)
        {
            const string query =
                "query($ids:[Int],$perPage:Int)" +
                "{Page(perPage:$perPage)" +
                "{media(idMal_in:$ids,type:ANIME)" +
                "{idMal id status nextAiringEpisode{episode airingAt}}}}";

            var ids = string.Join(",", malIds);
            return "{\"query\":\"" + query + "\",\"variables\":{\"ids\":[" + ids +
                   "],\"perPage\":" + MaxIdsPerRequest + "}}";
        }
    }
}
