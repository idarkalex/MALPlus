using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MALPlus.XShared.Utils
{
    public static partial class AnimeThemesHelper
    {
        private static readonly HttpClient Client = new HttpClient();

        /// <summary>
        ///     Where AnimeThemes maps a MAL id onto its own entries.
        /// </summary>
        /// <remarks>
        ///     GraphQL rather than REST, because the REST side has no filter for an external reference:
        ///     asking for one answers 422. This endpoint answers 200 with the slugs that share the MAL
        ///     id, and a MAL id can own more than one of them, which is why it returns a list.
        ///     <para>
        ///     No token is needed despite what the docs suggest: a plain POST with a JSON body works.
        /// </para>
        /// </remarks>
        private const string GraphQlEndpoint = "https://graphql.animethemes.moe/";

        private static readonly HttpClient GraphQlClient = new HttpClient();

        static AnimeThemesHelper()
        {
            Client.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            GraphQlClient.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }

        public static async Task<JsonDocument> ExecuteGraphQlAsync(string query)
        {
            try
            {
                var cleanQuery = query.Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
                var body = "{\"query\":\"" + cleanQuery + "\"}";
                using var cts = new CancellationTokenSource(RequestTimeout);
                var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                var response = await GraphQlClient.PostAsync(GraphQlEndpoint, content, cts.Token);
                if (!response.IsSuccessStatusCode)
                    return null;
                var json = await response.Content.ReadAsStringAsync();
                return JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                AppendThemeDebug($"GraphQL execution exception: {ex.Message}");
                return null;
            }
        }

        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(25);

        public class ThemeVideo
        {
            public string Type { get; set; }
            public int Sequence { get; set; }
            public string Url { get; set; }
            public string AnimeSlug { get; set; }
            public string SongTitle { get; set; }

            /// <summary>
            ///     The MAL id of the entry this theme belongs to, when the source knows it.
            /// </summary>
            /// <remarks>
            ///     Carried so a theme can be matched to the right row without anybody comparing names.
            ///     Zero means AnimeThemes held no reference for this entry, which happens for the
            ///     hand-built ones and means the theme cannot be placed on a card.
            /// </remarks>
            public int MalId { get; set; }

            /// <summary>
            ///     Episode coverage, as inclusive ranges. This is what the match keys on.
            /// </summary>
            /// <summary>
            ///     Size in bytes, as AnimeThemes reports it. Zero when unknown.
            /// </summary>
            /// <remarks>
            ///     Free: it arrives in the same document as the link, so picking the lightest of several
            ///     encodes costs nothing extra. One Piece's first opening exists three times, at 16.8, 30.4
            ///     and 50.2 MB, and the order the API returns them in has nothing to do with size, so
            ///     without this the biggest one is as likely to be played as the smallest.
            /// </remarks>
            public long Size { get; set; }

            /// <summary>
            ///     Resolution in vertical pixels (e.g. 720, 1080). 720p is preferred on mobile devices
            ///     to ensure smooth 24/30 FPS without CPU software-decoding frame drops.
            /// </summary>
            public int Resolution { get; set; }

            public List<EpisodeRange> Episodes { get; set; } = new List<EpisodeRange>();
        }

        public sealed class ThemeLookupResult
        {
            public List<ThemeVideo> Themes { get; set; } = new List<ThemeVideo>();
            public string Failure { get; set; }
        }

            /// <summary>
            ///     A class and not a ValueTuple on purpose: this list is round tripped through the
            ///     cache with plain System.Text.Json options, and a tuple serialises as an anonymous
            ///     Item1/Item2 blob that is easy to lose on the way back.
            /// </summary>
            public class EpisodeRange
            {
                public int From { get; set; }
                public int To { get; set; }

                public EpisodeRange()
                {
                }

                public EpisodeRange(int from, int to)
                {
                    From = from;
                    To = to;
                }
            }


        /// <summary>
        ///     Reads a URL with the source's own backoff, for a caller that wants the raw document.
        /// </summary>

        /// <summary>
        ///     The name of an anime AnimeThemes holds, from its slug.
        /// </summary>
        /// <remarks>
        ///     The random theme only carries the slug, and a slug is not a thing to show anybody. One
        ///     GraphQL request turns it into the name, which is then enough to reach MAL, which is the only side
        ///     of the arrangement with artwork to show.
        /// </remarks>
        public static async Task<string> GetAnimeNameAsync(string slug)
        {
            if (string.IsNullOrEmpty(slug))
                return null;
            try
            {
                var query = "{ anime(slug: \"" + slug.Replace("\"", "") + "\") { title { romaji english } } }";
                using var doc = await ExecuteGraphQlAsync(query);
                if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("anime", out var anime) || anime.ValueKind != JsonValueKind.Object)
                    return null;

                if (anime.TryGetProperty("title", out var titleObj) && titleObj.ValueKind == JsonValueKind.Object)
                {
                    if (titleObj.TryGetProperty("romaji", out var romajiProp) && romajiProp.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(romajiProp.GetString()))
                        return romajiProp.GetString();
                    if (titleObj.TryGetProperty("english", out var engProp) && engProp.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(engProp.GetString()))
                        return engProp.GetString();
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public class AnimeSlugMetadata
        {
            public string Name { get; set; }
            public int Year { get; set; }
            public string Synopsis { get; set; }
            public string MediaFormat { get; set; }
            public int MalId { get; set; }
        }

        public static async Task<AnimeSlugMetadata> GetAnimeMetadataBySlugAsync(string slug)
        {
            if (string.IsNullOrEmpty(slug))
                return null;
            try
            {
                var query = "{ anime(slug: \"" + slug.Replace("\"", "") + "\") { slug title { romaji english } year synopsis formatLocalized resources { nodes { site externalId } } } }";
                using var doc = await ExecuteGraphQlAsync(query);
                if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("anime", out var anime) || anime.ValueKind != JsonValueKind.Object)
                    return null;

                var meta = new AnimeSlugMetadata();
                if (anime.TryGetProperty("title", out var titleObj) && titleObj.ValueKind == JsonValueKind.Object)
                {
                    if (titleObj.TryGetProperty("romaji", out var romaji) && romaji.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(romaji.GetString()))
                        meta.Name = romaji.GetString();
                    else if (titleObj.TryGetProperty("english", out var eng) && eng.ValueKind == JsonValueKind.String)
                        meta.Name = eng.GetString();
                }
                if (anime.TryGetProperty("year", out var yProp) && yProp.ValueKind == JsonValueKind.Number)
                    meta.Year = yProp.GetInt32();
                if (anime.TryGetProperty("synopsis", out var synProp) && synProp.ValueKind == JsonValueKind.String)
                    meta.Synopsis = synProp.GetString();
                if (anime.TryGetProperty("formatLocalized", out var fmtProp) && fmtProp.ValueKind == JsonValueKind.String)
                    meta.MediaFormat = fmtProp.GetString();

                if (anime.TryGetProperty("resources", out var resObj) && resObj.ValueKind == JsonValueKind.Object &&
                    resObj.TryGetProperty("nodes", out var nodesArr) && nodesArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var node in nodesArr.EnumerateArray())
                    {
                        var site = node.TryGetProperty("site", out var siteProp) && siteProp.ValueKind == JsonValueKind.String
                            ? siteProp.GetString() : string.Empty;
                        if (string.Equals(site, "MAL", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(site, "MyAnimeList", StringComparison.OrdinalIgnoreCase))
                        {
                            if (node.TryGetProperty("externalId", out var idProp) && idProp.ValueKind == JsonValueKind.Number)
                            {
                                meta.MalId = idProp.GetInt32();
                                break;
                            }
                        }
                    }
                }

                return meta;
            }
            catch
            {
                return null;
            }
        }


        private static string Slugify(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            var sb = new System.Text.StringBuilder();
            foreach (var c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        ///     Cache file name for a resolved anime.
        ///
        ///     The v2 in the name is not cosmetic. v1 entries were written before ThemeVideo
        ///     carried episode coverage, so every one of them deserialises with an empty Episodes
        ///     list, and the episode first match then finds no overlap anywhere and silently falls
        ///     back to the fuzzy title score, which cannot match across languages. The result was
        ///     that the fix appeared to do nothing for up to seven days: the tab loaded a healthy
        ///     looking cache written by the old code. There is no in-place migration for this
        ///     cache, so the version lives in the filename and bumping it is how a new field
        ///     reaches an existing install.
        /// </summary>
        private static string ThemeCacheFile(string cacheKey)
        {
            return "animethemes_v2_" + CacheFileName(cacheKey);
        }

        /// <summary>
        ///     The cache file for one MAL entry's themes.
        /// </summary>
        /// <remarks>
        ///     Keyed on the id and not on a name, and that is the whole point: a name is what differs
        ///     between MAL and AnimeThemes, so a cache keyed on one of them answers a question that
        ///     was never asked. The version in the name is bumped from v2, so the entries written under
        ///     the old title keys are simply not read rather than served as though they were current.
        /// </remarks>
        private static string ThemeCacheFileForMalId(int malId)
        {
            // v5 because Resolution arrived in v5 to prefer 720p for smooth mobile playback.
            // A cached entry written before it deserialises with 0 resolution, which would skip 720p preference.
            return "animethemes_mal_" + malId + "_v5";
        }

        /// <summary>
        ///     Themes already resolved, by MAL id, for the life of the process.
        /// </summary>
        private static readonly Dictionary<int, List<ThemeVideo>> ThemesByMalId =
            new Dictionary<int, List<ThemeVideo>>();

        private static readonly Dictionary<int, DateTime> EmptyThemesUntil =
            new Dictionary<int, DateTime>();

        private static readonly TimeSpan EmptyThemeCooldown = TimeSpan.FromSeconds(60);

        private static string _lastGraphQlFailure;

        private static string CacheFileName(string key)
        {
            return Regex.Replace(key ?? "", @"[^a-z0-9]", "_");
        }

        /// <summary>
        /// Rejects fuzzy false positives: "Enen no Shouboutai..." must never match
        /// "ShingekiNoKyojinS3Part2" just because the search API returned it.
        /// </summary>
        private static bool SlugMatches(string videoSlug, string querySlug)
        {
            if (string.IsNullOrEmpty(videoSlug) || string.IsNullOrEmpty(querySlug))
                return true;
            if (videoSlug.Contains(querySlug) || querySlug.Contains(videoSlug))
                return true;
            var prefix = 0;
            var max = Math.Min(videoSlug.Length, querySlug.Length);
            while (prefix < max && videoSlug[prefix] == querySlug[prefix])
                prefix++;
            return prefix >= 6;
        }

        private static readonly Dictionary<string, List<ThemeVideo>> Cache =
            new Dictionary<string, List<ThemeVideo>>();

        private static readonly object DebugFileLock = new object();
        private static string _debugFilePath;

        private static void AppendThemeDebug(string line)
        {
            // The per-line File.AppendAllText used to ship enabled: 40-80 serialized
            // open/write/close syscalls under a process-wide lock on EVERY details open,
            // all for a file nobody reads. Keep it behind an explicit opt-in.
            if (!ThemeDebugEnabled || line == null)
                return;
            try
            {
                lock (DebugFileLock)
                {
                    if (_debugFilePath == null)
                    {
                        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        var dir = System.IO.Path.Combine(baseDir, "ThemeDebug");
                        System.IO.Directory.CreateDirectory(dir);
                        _debugFilePath = System.IO.Path.Combine(dir, "themes_debug.txt");
                    }
                    System.IO.File.AppendAllText(_debugFilePath,
                        $"[{DateTime.Now:HH:mm:ss.fff}] {line}{Environment.NewLine}");
                }
            }
            catch (Exception)
            {
            }
        }

        public static bool ThemeDebugEnabled { get; set; }

        /// <summary>
        ///     The themes of one MAL entry, and the only way anything in the app asks for them.
        /// </summary>
        /// <remarks>
        ///     Everything resolves by MAL id here, and that is deliberate. The name is not a reliable
        ///     key: AnimeThemes calls Psyren "PSYЯEN", with a Cyrillic letter, and a search by the name
        ///     MAL uses finds nothing at all. The id is the same on both sides and needs no interpreting.
        ///     <para>
        ///     One MAL id can own several AnimeThemes entries — JoJo's Steel Ball Run has one for
        ///     "Part 7" and a second for "2nd &amp; 3rd STAGE" — so every slug the id maps to is read and
        ///     the results are merged, with duplicates collapsed on slot, song and video.
        ///     </para>
        ///     <para>
        ///     Cached twice: in memory for the life of the process, and on disk under the id for seven
        ///     days. Keying the disk copy on the id rather than a name is what makes it mean the same
        ///     thing it did when it was written.
        ///     </para>
        /// </remarks>
        public static async Task<List<ThemeVideo>> GetThemesAsync(int malId)
        {
            return (await GetThemesDetailedAsync(malId)).Themes;
        }

        public static async Task<ThemeLookupResult> GetThemesDetailedAsync(int malId)
        {
            if (malId <= 0)
                return new ThemeLookupResult { Failure = "no_mal_id" };

            if (ThemesByMalId.TryGetValue(malId, out var remembered) && remembered.Count > 0)
                return new ThemeLookupResult { Themes = remembered };

            if (EmptyThemesUntil.TryGetValue(malId, out var emptyUntil) && DateTime.UtcNow < emptyUntil)
                return new ThemeLookupResult { Failure = "empty_recent" };

            var onDisk = await DataCache.RetrieveData<List<ThemeVideo>>(
                ThemeCacheFileForMalId(malId), "AnimeThemes", 7);
            if (onDisk != null && onDisk.Count > 0)
            {
                ThemesByMalId[malId] = onDisk;
                return new ThemeLookupResult { Themes = onDisk };
            }

            var merged = await FetchThemesFromGraphQlByMalIdAsync(malId);
            var failure = _lastGraphQlFailure;
            if (merged == null || merged.Count == 0)
            {
                var slugs = await GetSlugsByMalIdAsync(malId);
                if (slugs.Count == 0)
                {
                    RememberEmpty(malId);
                    return new ThemeLookupResult { Failure = failure ?? "empty" };
                }

                merged = new List<ThemeVideo>();
                if (slugs.Count == 1)
                {
                    merged = await FetchBySlugAsync(slugs[0]);
                }
                else
                {
                    var batches = await Task.WhenAll(slugs.Select(slug => FetchBySlugAsync(slug)));
                    foreach (var batch in batches)
                        if (batch != null)
                            merged.AddRange(batch);
                }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                merged = merged
                    .Where(theme => seen.Add(theme.Type + " " + theme.Sequence + "|" +
                                             (theme.SongTitle ?? "") + "|" + theme.Url))
                    .ToList();
            }

            if (merged == null || merged.Count == 0)
            {
                RememberEmpty(malId);
                return new ThemeLookupResult { Failure = failure ?? "empty" };
            }

            foreach (var theme in merged)
                theme.MalId = malId;

            ThemesByMalId[malId] = merged;
            try
            {
                await DataCache.SaveData(merged, ThemeCacheFileForMalId(malId), "AnimeThemes");
            }
            catch
            {
            }
            return new ThemeLookupResult { Themes = merged };
        }

        private static void RememberEmpty(int malId)
        {
            EmptyThemesUntil[malId] = DateTime.UtcNow.Add(EmptyThemeCooldown);
        }

        /// <summary>
        ///     Fills the id cache from themes somebody already read in one go, so the per-entry
        ///     resolution finds them without asking the source again.
        /// </summary>
        /// <remarks>
        ///     What makes the season tab cheap: it reads every entry of the season with its references
        ///     in a single request, so the rows afterwards hit the cache rather than each spending two
        ///     requests of their own. It goes through the same function the other callers use.
        /// </remarks>
        public static void PrimeThemesByMalId(IEnumerable<KeyValuePair<int, List<ThemeVideo>>> entries)
        {
            foreach (var pair in entries)
            {
                if (pair.Key <= 0 || pair.Value == null || pair.Value.Count == 0)
                    continue;
                ThemesByMalId[pair.Key] = pair.Value;
            }
        }

        /// <summary>
        ///     Fetches all themes and videos for a MAL entry directly via GraphQL in a single request.
        /// </summary>
        public static async Task<List<ThemeVideo>> FetchThemesFromGraphQlByMalIdAsync(int malId)
        {
            var result = new List<ThemeVideo>();
            _lastGraphQlFailure = null;
            if (malId <= 0)
            {
                _lastGraphQlFailure = "no_mal_id";
                return result;
            }

            try
            {
                var query = "{ findAnimeByExternalSite(site: MAL, id: " + malId + ") { slug animethemes { type sequence song { title { romaji native } } animethemeentries { episodes videos { nodes { basename link size resolution } } } } } }";
                var body = "{\"query\":\"" + query.Replace("\"", "\\\"") + "\"}";
                using var cts = new CancellationTokenSource(RequestTimeout);

                var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                var response = await GraphQlClient.PostAsync(GraphQlEndpoint, content, cts.Token);
                if (!response.IsSuccessStatusCode)
                {
                    _lastGraphQlFailure = $"http_{(int)response.StatusCode}";
                    return result;
                }

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("findAnimeByExternalSite", out var matches) ||
                    matches.ValueKind != JsonValueKind.Array)
                    return result;

                foreach (var animeMatch in matches.EnumerateArray())
                {
                    var slug = animeMatch.TryGetProperty("slug", out var sProp) && sProp.ValueKind == JsonValueKind.String
                        ? sProp.GetString() : string.Empty;

                    if (!animeMatch.TryGetProperty("animethemes", out var themesArr) || themesArr.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var themeObj in themesArr.EnumerateArray())
                    {
                        var type = themeObj.TryGetProperty("type", out var tProp) && tProp.ValueKind == JsonValueKind.String
                            ? tProp.GetString() : "OP";
                        var sequence = themeObj.TryGetProperty("sequence", out var seqProp) && seqProp.ValueKind == JsonValueKind.Number
                            ? seqProp.GetInt32() : 1;

                        string songTitle = null;
                        if (themeObj.TryGetProperty("song", out var songObj) && songObj.ValueKind == JsonValueKind.Object &&
                            songObj.TryGetProperty("title", out var titleObj) && titleObj.ValueKind == JsonValueKind.Object)
                        {
                            if (titleObj.TryGetProperty("romaji", out var romajiProp) && romajiProp.ValueKind == JsonValueKind.String)
                                songTitle = romajiProp.GetString();
                            else if (titleObj.TryGetProperty("native", out var nativeProp) && nativeProp.ValueKind == JsonValueKind.String)
                                songTitle = nativeProp.GetString();
                        }

                        if (!themeObj.TryGetProperty("animethemeentries", out var entriesArr) || entriesArr.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (var entryObj in entriesArr.EnumerateArray())
                        {
                            var epStr = entryObj.TryGetProperty("episodes", out var epProp) && epProp.ValueKind == JsonValueKind.String
                                ? epProp.GetString() : null;
                            var epRanges = ParseEpisodeRanges(epStr);

                            if (!entryObj.TryGetProperty("videos", out var videosObj) || videosObj.ValueKind != JsonValueKind.Object ||
                                !videosObj.TryGetProperty("nodes", out var nodesArr) || nodesArr.ValueKind != JsonValueKind.Array)
                                continue;

                            foreach (var node in nodesArr.EnumerateArray())
                            {
                                var link = node.TryGetProperty("link", out var linkProp) && linkProp.ValueKind == JsonValueKind.String
                                    ? linkProp.GetString() : null;
                                if (string.IsNullOrEmpty(link))
                                    continue;

                                long size = node.TryGetProperty("size", out var sizeProp) && sizeProp.ValueKind == JsonValueKind.Number
                                    ? sizeProp.GetInt64() : 0;

                                int resolution = node.TryGetProperty("resolution", out var resProp) && resProp.ValueKind == JsonValueKind.Number
                                    ? resProp.GetInt32() : 0;

                                result.Add(new ThemeVideo
                                {
                                    Type = type,
                                    Sequence = sequence,
                                    Url = link,
                                    AnimeSlug = slug,
                                    SongTitle = songTitle,
                                    MalId = malId,
                                    Size = size,
                                    Resolution = resolution,
                                    Episodes = epRanges
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _lastGraphQlFailure = $"exception:{ex.GetType().Name}";
                AppendThemeDebug($"GraphQL error for malId={malId}: {ex.Message}");
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return result
                .Where(theme => seen.Add(theme.Type + " " + theme.Sequence + "|" +
                                         (theme.SongTitle ?? "") + "|" + theme.Url))
                .ToList();
        }

        /// <summary>
        ///     The AnimeThemes slugs one MAL entry maps to, which can be more than one.
        /// </summary>
        public static async Task<List<string>> GetSlugsByMalIdAsync(int malId)
        {
            var slugs = new List<string>();
            if (malId <= 0)
                return slugs;

            try
            {
                var query =
                    "{ findAnimeByExternalSite(site: MAL, id: " + malId + ") { slug } }";
                var body = "{\"query\":\"" + query.Replace("\"", "\\\"") + "\"}";
                using var cts = new CancellationTokenSource(RequestTimeout);

                var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                var response = await GraphQlClient.PostAsync(GraphQlEndpoint, content, cts.Token);
                if (!response.IsSuccessStatusCode)
                    return slugs;

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("findAnimeByExternalSite", out var matches) ||
                    matches.ValueKind != JsonValueKind.Array)
                    return slugs;

                foreach (var match in matches.EnumerateArray())
                {
                    if (match.TryGetProperty("slug", out var slugProp) &&
                        slugProp.ValueKind == JsonValueKind.String)
                    {
                        var slug = slugProp.GetString();
                        if (!string.IsNullOrEmpty(slug))
                            slugs.Add(slug);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }

            return slugs;
        }

        /// <summary>
        ///     The themes of one AnimeThemes entry, read by its slug via GraphQL.
        /// </summary>
        public static async Task<List<ThemeVideo>> FetchBySlugAsync(string slug, int malId = 0)
        {
            var result = new List<ThemeVideo>();
            if (string.IsNullOrEmpty(slug))
                return result;

            try
            {
                var query = "{ anime(slug: \"" + slug.Replace("\"", "") + "\") { slug resources { nodes { site externalId } } animethemes { type sequence song { title { romaji native } } animethemeentries { episodes videos { nodes { basename link size } } } } } }";
                using var doc = await ExecuteGraphQlAsync(query);
                if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty("anime", out var anime) || anime.ValueKind != JsonValueKind.Object)
                    return result;

                if (malId <= 0 && anime.TryGetProperty("resources", out var resObj) && resObj.ValueKind == JsonValueKind.Object &&
                    resObj.TryGetProperty("nodes", out var nodesArr) && nodesArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var node in nodesArr.EnumerateArray())
                    {
                        var site = node.TryGetProperty("site", out var sProp) && sProp.ValueKind == JsonValueKind.String ? sProp.GetString() : "";
                        if (string.Equals(site, "MAL", StringComparison.OrdinalIgnoreCase) || string.Equals(site, "MyAnimeList", StringComparison.OrdinalIgnoreCase))
                        {
                            if (node.TryGetProperty("externalId", out var idProp) && idProp.ValueKind == JsonValueKind.Number)
                            {
                                malId = idProp.GetInt32();
                                break;
                            }
                        }
                    }
                }

                if (!anime.TryGetProperty("animethemes", out var themesArr) || themesArr.ValueKind != JsonValueKind.Array)
                    return result;

                foreach (var themeObj in themesArr.EnumerateArray())
                {
                    var type = themeObj.TryGetProperty("type", out var tProp) && tProp.ValueKind == JsonValueKind.String ? tProp.GetString() : "OP";
                    var sequence = themeObj.TryGetProperty("sequence", out var seqProp) && seqProp.ValueKind == JsonValueKind.Number ? seqProp.GetInt32() : 1;

                    string songTitle = null;
                    if (themeObj.TryGetProperty("song", out var songObj) && songObj.ValueKind == JsonValueKind.Object &&
                        songObj.TryGetProperty("title", out var titleObj) && titleObj.ValueKind == JsonValueKind.Object)
                    {
                        if (titleObj.TryGetProperty("romaji", out var rProp) && rProp.ValueKind == JsonValueKind.String)
                            songTitle = rProp.GetString();
                        else if (titleObj.TryGetProperty("native", out var nProp) && nProp.ValueKind == JsonValueKind.String)
                            songTitle = nProp.GetString();
                    }

                    if (!themeObj.TryGetProperty("animethemeentries", out var entriesArr) || entriesArr.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var entryObj in entriesArr.EnumerateArray())
                    {
                        var epStr = entryObj.TryGetProperty("episodes", out var epProp) && epProp.ValueKind == JsonValueKind.String ? epProp.GetString() : null;
                        var epRanges = ParseEpisodeRanges(epStr);

                        if (!entryObj.TryGetProperty("videos", out var vidObj) || vidObj.ValueKind != JsonValueKind.Object ||
                            !vidObj.TryGetProperty("nodes", out var vidNodes) || vidNodes.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (var vid in vidNodes.EnumerateArray())
                        {
                            var link = vid.TryGetProperty("link", out var lProp) && lProp.ValueKind == JsonValueKind.String ? lProp.GetString() : null;
                            if (string.IsNullOrEmpty(link))
                                continue;
                            long size = vid.TryGetProperty("size", out var szProp) && szProp.ValueKind == JsonValueKind.Number ? szProp.GetInt64() : 0;

                            result.Add(new ThemeVideo
                            {
                                Type = type,
                                Sequence = sequence,
                                Url = link,
                                AnimeSlug = slug,
                                SongTitle = songTitle,
                                MalId = malId,
                                Size = size,
                                Episodes = epRanges
                            });
                        }
                    }
                }
            }
            catch
            {
            }

            return result;
        }


        public static async Task<ThemeVideo> GetRandomThemeAsync()
        {
            var query = "{ animethemeShuffle(first: 1) { type sequence anime { slug title { romaji english } resources { nodes { site externalId } } } song { title { romaji native } } animethemeentries { episodes videos { nodes { basename link size resolution } } } } }";

            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var doc = await ExecuteGraphQlAsync(query);
                    if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) ||
                        !data.TryGetProperty("animethemeShuffle", out var shuffleArr) ||
                        shuffleArr.ValueKind != JsonValueKind.Array)
                    {
                        if (attempt >= 3) return null;
                        await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt));
                        continue;
                    }

                    var theme = shuffleArr.EnumerateArray().FirstOrDefault();
                    if (theme.ValueKind != JsonValueKind.Object)
                    {
                        if (attempt >= 3) return null;
                        await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt));
                        continue;
                    }

                    var type = theme.TryGetProperty("type", out var tProp) && tProp.ValueKind == JsonValueKind.String ? tProp.GetString() : "OP";
                    var sequence = theme.TryGetProperty("sequence", out var sProp) && sProp.ValueKind == JsonValueKind.Number ? sProp.GetInt32() : 1;

                    string slug = null;
                    var malId = 0;
                    if (theme.TryGetProperty("anime", out var animeObj) && animeObj.ValueKind == JsonValueKind.Object)
                    {
                        if (animeObj.TryGetProperty("slug", out var slugProp) && slugProp.ValueKind == JsonValueKind.String)
                            slug = slugProp.GetString();

                        if (animeObj.TryGetProperty("resources", out var resObj) && resObj.ValueKind == JsonValueKind.Object &&
                            resObj.TryGetProperty("nodes", out var nodesArr) && nodesArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var node in nodesArr.EnumerateArray())
                            {
                                var site = node.TryGetProperty("site", out var siteProp) && siteProp.ValueKind == JsonValueKind.String ? siteProp.GetString() : "";
                                if (string.Equals(site, "MAL", StringComparison.OrdinalIgnoreCase) || string.Equals(site, "MyAnimeList", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (node.TryGetProperty("externalId", out var idProp) && idProp.ValueKind == JsonValueKind.Number)
                                    {
                                        malId = idProp.GetInt32();
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    string songTitle = null;
                    if (theme.TryGetProperty("song", out var songObj) && songObj.ValueKind == JsonValueKind.Object &&
                        songObj.TryGetProperty("title", out var titleObj) && titleObj.ValueKind == JsonValueKind.Object)
                    {
                        if (titleObj.TryGetProperty("romaji", out var rProp) && rProp.ValueKind == JsonValueKind.String)
                            songTitle = rProp.GetString();
                        else if (titleObj.TryGetProperty("native", out var nProp) && nProp.ValueKind == JsonValueKind.String)
                            songTitle = nProp.GetString();
                    }

                    string link = null;
                    long size = 0;
                    int resolution = 0;
                    if (theme.TryGetProperty("animethemeentries", out var entriesArr) && entriesArr.ValueKind == JsonValueKind.Array)
                    {
                        var candidateVideos = new List<(string Link, long Size, int Res)>();
                        foreach (var entryObj in entriesArr.EnumerateArray())
                        {
                            if (entryObj.TryGetProperty("videos", out var vidObj) && vidObj.ValueKind == JsonValueKind.Object &&
                                vidObj.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var node in nodes.EnumerateArray())
                                {
                                    var l = node.TryGetProperty("link", out var lProp) && lProp.ValueKind == JsonValueKind.String ? lProp.GetString() : null;
                                    if (!string.IsNullOrEmpty(l))
                                    {
                                        long sz = node.TryGetProperty("size", out var szProp) && szProp.ValueKind == JsonValueKind.Number ? szProp.GetInt64() : 0;
                                        int res = node.TryGetProperty("resolution", out var rProp) && rProp.ValueKind == JsonValueKind.Number ? rProp.GetInt32() : 0;
                                        candidateVideos.Add((l, sz, res));
                                    }
                                }
                            }
                        }

                        if (candidateVideos.Count > 0)
                        {
                            // Prefer 720p for smooth mobile playback without software VP8 frame drops
                            var res720 = candidateVideos.Where(v => v.Res == 720).ToList();
                            var picked = res720.Count > 0
                                ? (res720.Where(v => v.Size > 0).OrderBy(v => v.Size).FirstOrDefault().Link != null
                                    ? res720.Where(v => v.Size > 0).OrderBy(v => v.Size).First()
                                    : res720[0])
                                : candidateVideos[0];
                            link = picked.Link;
                            size = picked.Size;
                            resolution = picked.Res;
                        }
                    }

                    if (string.IsNullOrEmpty(link))
                    {
                        if (attempt >= 3) return null;
                        await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt));
                        continue;
                    }

                    return new ThemeVideo
                    {
                        Type = type,
                        Sequence = sequence,
                        Url = link,
                        AnimeSlug = slug,
                        SongTitle = songTitle,
                        MalId = malId,
                        Size = size,
                        Resolution = resolution
                    };
                }
                catch
                {
                    if (attempt >= 3)
                        return null;
                    await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt));
                }
            }

            return null;
        }
    }
}