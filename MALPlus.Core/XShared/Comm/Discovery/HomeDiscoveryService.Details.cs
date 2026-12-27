using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Comm.Discovery
{
    public static partial class HomeDiscoveryService
    {
        private static async Task TryEnrichItemDetailsFromCacheOnlyAsync(DiscoveryItem item)
        {
            if (item == null || item.Id <= 0)
                return;

            try
            {
                var cachedSearch = await DataCache.RetrieveAnimeSearchResultsData(item.Id.ToString(CultureInfo.InvariantCulture), true).ConfigureAwait(false);
                if (cachedSearch != null && !string.IsNullOrWhiteSpace(cachedSearch.Synopsis))
                {
                    MergeFullMetadata(item, cachedSearch);
                    DiscoveryGemQuery.UpdateCachedGemMetadata(item);
                    return;
                }

                var metaKey = $"item_full_{item.Id}_{CacheVersion}";
                var cachedHome = await DataCache.RetrieveData<HomeCacheEnvelope<AnimeGeneralDetailsData>>(metaKey, CacheFolder, 1).ConfigureAwait(false);
                if (cachedHome?.Payload != null && (DateTime.UtcNow - cachedHome.FetchedUtc).TotalHours < DailyRailTtlHours)
                {
                    MergeFullMetadata(item, cachedHome.Payload);
                    DiscoveryGemQuery.UpdateCachedGemMetadata(item);
                }
            }
            catch { }
        }

        private static async Task TryEnrichItemDetailsAsync(DiscoveryItem item, CancellationToken ct)
        {
            if (item == null || item.Id <= 0 || ct.IsCancellationRequested)
                return;

            try
            {
                var cachedSearch = await DataCache.RetrieveAnimeSearchResultsData(item.Id.ToString(CultureInfo.InvariantCulture), true);
                if (cachedSearch != null && !string.IsNullOrWhiteSpace(cachedSearch.Synopsis))
                {
                    MergeFullMetadata(item, cachedSearch);
                    return;
                }

                var metaKey = $"item_full_{item.Id}_{CacheVersion}";
                var cachedHome = await DataCache.RetrieveData<HomeCacheEnvelope<AnimeGeneralDetailsData>>(metaKey, CacheFolder, 1);
                if (cachedHome?.Payload != null && (DateTime.UtcNow - cachedHome.FetchedUtc).TotalHours < DailyRailTtlHours)
                {
                    MergeFullMetadata(item, cachedHome.Payload);
                    return;
                }

                var fetched = await BatchFetchFullDetailsAsync(new List<int> { item.Id }, null);
                if (fetched.TryGetValue(item.Id, out var full) && full != null)
                {
                    MergeFullMetadata(item, full);
                    await DataCache.SaveData(new HomeCacheEnvelope<AnimeGeneralDetailsData>
                    {
                        FetchedUtc = DateTime.UtcNow,
                        Payload = full
                    }, metaKey, CacheFolder);
                }
            }
            catch { }
        }

        internal static async Task<Dictionary<int, AnimeGeneralDetailsData>> BatchFetchFullDetailsAsync(
            List<int> ids,
            Dictionary<string, int> studioIdMap)
        {
            var result = new Dictionary<int, AnimeGeneralDetailsData>();
            if (ids == null || ids.Count == 0)
                return result;

            var chunks = new List<List<int>>();
            for (int i = 0; i < ids.Count; i += 25)
                chunks.Add(ids.Skip(i).Take(25).ToList());

            // Chunk requests are independent full round trips; running them one by one made a
            // season-sized id list wait for every chunk in series. Bounded parallelism keeps
            // the pressure on Tenrai at the level the season enrichment gate already applies.
            using var gate = new SemaphoreSlim(4);
            var chunkResults = await Task.WhenAll(chunks.Select(async chunk =>
            {
                await gate.WaitAsync();
                try
                {
                    var localStudioIds = studioIdMap != null ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;
                    var parsed = await FetchFullDetailsChunkAsync(chunk, localStudioIds);
                    return (parsed, localStudioIds);
                }
                finally
                {
                    gate.Release();
                }
            }));

            foreach (var (chunkResult, localStudioIds) in chunkResults)
            {
                foreach (var (malId, parsed) in chunkResult)
                    result[malId] = parsed;
                if (studioIdMap != null && localStudioIds != null)
                {
                    foreach (var kv in localStudioIds)
                    {
                        if (!studioIdMap.ContainsKey(kv.Key))
                            studioIdMap[kv.Key] = kv.Value;
                    }
                }
            }

            return result;
        }

        private static async Task<Dictionary<int, AnimeGeneralDetailsData>> FetchFullDetailsChunkAsync(
            List<int> chunk,
            Dictionary<string, int> studioIdMap)
        {
            var result = new Dictionary<int, AnimeGeneralDetailsData>();
            var first = chunk[0];
            var others = chunk.Skip(1).ToList();
            var endpoint = others.Count > 0
                ? $"anime/{first}/full?include=relations&ids={string.Join(",", others)}"
                : $"anime/{first}/full?include=relations";

            try
            {
                using var doc = await TenraiClient.GetJsonDocumentAsync(endpoint);
                if (doc == null)
                    return result;
                var entries = new List<JsonElement>();
                if (doc.RootElement.TryGetProperty("data", out var dataEl))
                {
                    if (dataEl.ValueKind == JsonValueKind.Object)
                        entries.Add(dataEl);
                    else if (dataEl.ValueKind == JsonValueKind.Array)
                        entries.AddRange(dataEl.EnumerateArray());
                }
                if (doc.RootElement.TryGetProperty("included", out var incEl) && incEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var inc in incEl.EnumerateArray())
                        if (inc.ValueKind == JsonValueKind.Object)
                            entries.Add(inc);
                }

                foreach (var entry in entries)
                {
                    if (!entry.TryGetProperty("mal_id", out var idP) || idP.ValueKind != JsonValueKind.Number)
                        continue;
                    var malId = idP.GetInt32();
                    if (malId <= 0)
                        continue;

                    var studioNames = ReadNameArray(entry, "studios", studioIdMap);
                    var year = ReadEntryYear(entry);

                    var parsed = new AnimeGeneralDetailsData
                    {
                        MalId = malId,
                        Id = malId,
                        Title = entry.TryGetProperty("title", out var tP) && tP.ValueKind == JsonValueKind.String ? tP.GetString() : null,
                        Type = entry.TryGetProperty("type", out var tyP) && tyP.ValueKind == JsonValueKind.String ? tyP.GetString() : null,
                        Status = entry.TryGetProperty("status", out var stP) && stP.ValueKind == JsonValueKind.String ? stP.GetString() : null,
                        Synopsis = entry.TryGetProperty("synopsis", out var syP) && syP.ValueKind == JsonValueKind.String ? syP.GetString() : null,
                        AllEpisodes = entry.TryGetProperty("episodes", out var epP) && epP.ValueKind == JsonValueKind.Number ? epP.GetInt32() : 0,
                        GlobalScore = entry.TryGetProperty("score", out var scP) && scP.ValueKind == JsonValueKind.Number ? (float)scP.GetDouble() : 0f,
                        StartDate = year > 0 ? year.ToString(CultureInfo.InvariantCulture) : null,
                        Genres = ReadNameArray(entry, "genres", null),
                        Themes = ReadNameArray(entry, "themes", null),
                        Studios = studioNames,
                        PrequelIds = ReadPrequelIds(entry)
                    };
                    if (entry.TryGetProperty("images", out var imgs) && imgs.TryGetProperty("jpg", out var jpg))
                    {
                        var rawImg = jpg.TryGetProperty("large_image_url", out var lP) && lP.ValueKind == JsonValueKind.String
                            ? lP.GetString()
                            : (jpg.TryGetProperty("image_url", out var sP) && sP.ValueKind == JsonValueKind.String ? sP.GetString() : null);
                        parsed.ImgUrl = MalImageUrl.Normalize(rawImg);
                    }
                    result[malId] = parsed;
                }
            }
            catch { }

            return result;
        }

        private static List<string> ReadNameArray(JsonElement entry, string propName, Dictionary<string, int> idMap)
        {
            var list = new List<string>();
            if (!entry.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var el in arr.EnumerateArray())
            {
                if (el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                {
                    var val = n.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        list.Add(val);
                        if (idMap != null && el.TryGetProperty("mal_id", out var idEl) && idEl.ValueKind == JsonValueKind.Number)
                        {
                            var malId = idEl.GetInt32();
                            if (malId > 0 && !idMap.ContainsKey(val))
                                idMap[val] = malId;
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>
        ///     MAL ids Tenrai lists as this entry's prequels. Null when the payload has no
        ///     <c>relations</c> block at all (unknown), empty when it has one but no prequel.
        /// </summary>
        private static List<int> ReadPrequelIds(JsonElement entry)
        {
            if (!entry.TryGetProperty("relations", out var relations) ||
                relations.ValueKind != JsonValueKind.Array)
                return null;

            var ids = new List<int>();
            foreach (var relation in relations.EnumerateArray())
            {
                if (relation.ValueKind != JsonValueKind.Object)
                    continue;
                if (!relation.TryGetProperty("relation", out var relationProp) ||
                    relationProp.ValueKind != JsonValueKind.String)
                    continue;
                var relName = relationProp.GetString();
                // Require the direct prequel, and also treat "Full story" as a prerequisite so
                // summary/recap entries are never recommended before the main series.
                if (!string.Equals(relName, "Prequel", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(relName, "Full story", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!relation.TryGetProperty("entry", out var entryProp))
                    continue;

                if (entryProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var related in entryProp.EnumerateArray())
                        AddPrequelId(related, ids);
                }
                else
                {
                    AddPrequelId(entryProp, ids);
                }
            }

            return ids;
        }

        private static void AddPrequelId(JsonElement entry, List<int> ids)
        {
            if (entry.ValueKind != JsonValueKind.Object)
                return;
            if (!entry.TryGetProperty("type", out var typeProp) ||
                typeProp.ValueKind != JsonValueKind.String ||
                !string.Equals(typeProp.GetString(), "anime", StringComparison.OrdinalIgnoreCase))
                return;

            // Include TV, Movie, ONA and OVA (OVAs are often main instalments in franchises like
            // Gundam Unicorn -> Narrative or Legend of the Galactic Heroes). Exclude Special/Music/CM/PV.
            if (entry.TryGetProperty("media_type", out var mediaProp) &&
                mediaProp.ValueKind == JsonValueKind.String)
            {
                var mediaType = mediaProp.GetString();
                var isMain = string.Equals(mediaType, "TV", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mediaType, "Movie", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mediaType, "ONA", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mediaType, "OVA", StringComparison.OrdinalIgnoreCase);
                if (!isMain)
                    return;
            }

            if (!entry.TryGetProperty("mal_id", out var idProp) || idProp.ValueKind != JsonValueKind.Number)
                return;

            var id = idProp.GetInt32();
            if (id > 0 && !ids.Contains(id))
                ids.Add(id);
        }

        private static int ReadEntryYear(JsonElement entry)
        {
            if (entry.TryGetProperty("year", out var yr) && yr.ValueKind == JsonValueKind.Number)
            {
                var y = yr.GetInt32();
                if (y > 0)
                    return y;
            }
            if (entry.TryGetProperty("aired", out var aired) && aired.ValueKind == JsonValueKind.Object)
            {
                if (aired.TryGetProperty("prop", out var prop) && prop.ValueKind == JsonValueKind.Object &&
                    prop.TryGetProperty("from", out var fromObj) && fromObj.ValueKind == JsonValueKind.Object &&
                    fromObj.TryGetProperty("year", out var fy) && fy.ValueKind == JsonValueKind.Number)
                {
                    var y = fy.GetInt32();
                    if (y > 0)
                        return y;
                }
                if (aired.TryGetProperty("from", out var fs) && fs.ValueKind == JsonValueKind.String)
                {
                    var raw = fs.GetString();
                    if (!string.IsNullOrEmpty(raw) && raw.Length >= 4 && int.TryParse(raw.Substring(0, 4), out var y) && y > 0)
                        return y;
                }
            }
            return 0;
        }

        internal static void MergeFullMetadata(DiscoveryItem target, AnimeGeneralDetailsData full)
        {
            if (target == null || full == null)
                return;
            if (string.IsNullOrEmpty(target.Type) && !string.IsNullOrEmpty(full.Type))
                target.Type = full.Type;
            if (target.Score <= 0 && full.GlobalScore > 0)
                target.Score = full.GlobalScore;
            if (target.AllEpisodes <= 0 && full.AllEpisodes > 0)
                target.AllEpisodes = full.AllEpisodes;
            if (target.Year <= 0 && !string.IsNullOrWhiteSpace(full.StartDate) && int.TryParse(full.StartDate, out var y) && y > 0)
                target.Year = y;
            if (string.IsNullOrEmpty(target.Synopsis) && !string.IsNullOrEmpty(full.Synopsis))
                target.Synopsis = full.Synopsis;
            if (!string.IsNullOrEmpty(full.ImgUrl))
            {
                var bestImg = MalImageUrl.Normalize(full.ImgUrl);
                target.LargeImgUrl = bestImg;
                target.ImgUrl = bestImg;
            }
            if ((target.Genres == null || target.Genres.Count == 0) && full.Genres?.Count > 0)
                target.Genres = full.Genres;
            if ((target.Studios == null || target.Studios.Count == 0) && full.Studios?.Count > 0)
                target.Studios = full.Studios;
            if (target.PrequelIds == null && full.PrequelIds != null)
                target.PrequelIds = full.PrequelIds;
        }
    }
}
