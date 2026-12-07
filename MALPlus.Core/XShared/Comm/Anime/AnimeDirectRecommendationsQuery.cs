using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimeDirectRecommendationsQuery : Query
    {
        private static int BackgroundId;
        private static int BeginBackgroundId() => Interlocked.Increment(ref BackgroundId);
        private static readonly SemaphoreSlim MetadataEnrichmentGate = new SemaphoreSlim(1);
        private static readonly ConcurrentDictionary<string, Task> BackgroundEnrichment = new();
        private static readonly TimeSpan EnrichmentTimeout = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan BackgroundEnrichmentTimeout = TimeSpan.FromSeconds(90);
        private static readonly TimeSpan MetadataRequestTimeout = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan DescriptionRequestTimeout = TimeSpan.FromSeconds(4);

        /// <summary>
        ///     Pause between enrichment rows.
        /// </summary>
        /// <remarks>
        ///     Tenrai answers 429 when the request rate crosses its limit, and its client answers one
        ///     by retrying internally: it waits up to two seconds and tries again, up to a few
        ///     attempts. The timeout this query hands it used to be three seconds, which cut that
        ///     ladder off mid-way and turned every throttled row into a thrown 429. Six seconds is
        ///     long enough for the client's own backoff to finish the job, and the gap here keeps a
        ///     thirty row list from walking into the limit all by itself.
        /// </remarks>
        private static readonly TimeSpan EnrichmentItemDelay = TimeSpan.FromMilliseconds(300);

        /// <summary>How long to sit still when the source is throttling before asking again.</summary>
        private static readonly TimeSpan ThrottlePause = TimeSpan.FromSeconds(8);

        /// <summary>
        /// Every recommendation past the first <see cref="MetadataEnrichmentBudget"/> needs its own
        /// Tenrai round trip (the MAL scraper carries neither the format nor the episode count), and
        /// TenraiClient serialises globally at ~500ms per request.
        /// <para>
        /// The gate is one deep and the loop awaits each item on its own, deliberately: enriching in
        /// parallel is what used to blow the <see cref="EnrichmentTimeout"/> and blank the tab, and
        /// the cost of being polite is that the last items arrive later. Both stop at the budget.
        /// </para>
        /// </summary>
        private const int MaxReturnedItems = 30;
        private const int MetadataEnrichmentBudget = 30;
        private readonly int _animeId;
        private readonly bool _animeMode;

        public AnimeDirectRecommendationsQuery(int id, bool anime = true)
        {
            Request =
                new Uri(
                    $"https://myanimelist.net/{(anime ? "anime" : "manga")}/{id}/whatever/userrecs");
            _animeId = id;
            _animeMode = anime;
        }

        public async Task<List<DirectRecommendationData>> GetDirectRecommendations(bool force = false)
        {
            var output = force
                ? new List<DirectRecommendationData>()
                : await DataCache.RetrieveDirectRecommendationData(_animeId, _animeMode) ??
                  new List<DirectRecommendationData>();
            // A cached list is not a finished list. This used to hand the cache straight back, which
            // is why a list saved before the enrichment existed came back with no format and no
            // episode count and kept coming back that way: nothing between here and the return
            // ever filled the blanks, and the cache TTL is not short. So the cached list is enriched
            // on the way out too, and re-saved so the badges only ever have to be earned once.
            if (output.Count != 0)
            {
                if (output.Count > MaxReturnedItems)
                    output = output.Take(MaxReturnedItems).ToList();

                using var cachedCancellation = new CancellationTokenSource(EnrichmentTimeout);
                var completed = false;
                try
                {
                    await PopulateMetadataAsync(output, cachedCancellation.Token);
                    completed = true;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                }
                await DataCache.SaveDirectRecommendationsData(_animeId, output, _animeMode);
                CoreLog.Info("AnimeDirectRecommendations", $"RecQuery anime={_animeId} cache yielded n={output.Count} type={output.Count(x => !string.IsNullOrEmpty(x.MediaType))} eps={output.Count(x => x.AllEpisodes > 0)}");
                if (!completed)
                    StartBackgroundEnrichment(output);
                return output;
            }

            // The MAL userrecs page is the only source that carries the recommendation
            // comment (the review text the card shows), so it leads. Tenrai only fills
            // the metadata the scraper cannot see.
            output = await FetchDescriptionsFromMalAsync(CancellationToken.None);
            if (output != null && output.Count > 0)
            {
                using var cancellation = new CancellationTokenSource(EnrichmentTimeout);
                var completed = false;
                try
                {
                    await PopulateMetadataAsync(output, cancellation.Token);
                    completed = true;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                }
                await DataCache.SaveDirectRecommendationsData(_animeId, output, _animeMode);
                // Only a pass that was cut short has anything left to do. Re-running a
                // completed pass asked Tenrai for the same rows a second time and threw
                // the answer away, which was most of this tab's allocation on a cold open.
                if (!completed)
                    StartBackgroundEnrichment(output);
                return output;
            }

            output = await FetchFromTenraiAsync();
            if (output != null && output.Count > 0)
            {
                try
                {
                    await EnrichRecommendationsAsync(output);
                }
                catch (Exception)
                {
                }
                await DataCache.SaveDirectRecommendationsData(_animeId, output, _animeMode);
            }
            return output ?? new List<DirectRecommendationData>();
        }

        private async Task<List<DirectRecommendationData>> FetchFromTenraiAsync()
        {
            try
            {
                var endpoint = _animeMode ? $"anime/{_animeId}/recommendations" : $"manga/{_animeId}/recommendations";
                var data = await TenraiClient.GetDataArrayAsync(endpoint);
                if (data.ValueKind != JsonValueKind.Array)
                    return null;

                var output = new List<DirectRecommendationData>();
                foreach (var item in data.EnumerateArray())
                {
                    try
                    {
                        var current = new DirectRecommendationData();
                        if (!item.TryGetProperty("entry", out var entry) || entry.ValueKind != JsonValueKind.Object)
                            continue;

                        var malId = entry.TryGetProperty("mal_id", out var idProp) && idProp.ValueKind == JsonValueKind.Number
                            ? idProp.GetInt32()
                            : 0;
                        if (malId <= 0)
                            continue;
                        current.Id = malId;
                        current.Title = WebUtility.HtmlDecode(
                            entry.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String
                                ? titleProp.GetString()
                                : "");

                        var entryUrl = entry.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String
                            ? urlProp.GetString()
                            : "";
                        if (entryUrl.Contains("/manga/"))
                            current.Type = RelatedItemType.Manga;
                        else if (entryUrl.Contains("/anime/"))
                            current.Type = RelatedItemType.Anime;
                        else
                            current.Type = _animeMode ? RelatedItemType.Anime : RelatedItemType.Manga;

                        var rawType = GetString(entry, "media_type");
                        if (string.IsNullOrEmpty(rawType))
                            rawType = GetString(entry, "type");
                        if (!string.IsNullOrEmpty(rawType))
                            current.MediaType = NormalizeMediaType(rawType);
                        else
                            current.MediaType = current.Type == RelatedItemType.Manga ? "Manga" : "TV";

                        if (entry.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Object &&
                            images.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == JsonValueKind.Object &&
                            jpg.TryGetProperty("image_url", out var imgUrl) && imgUrl.ValueKind == JsonValueKind.String)
                            current.ImageUrl = MalImageUrl.Normalize(imgUrl.GetString());

                        output.Add(current);
                    }
                    catch (Exception)
                    {
                        // skip malformed recommendation
                    }
                }
                output = output.Take(MaxReturnedItems).ToList();
                return output.Count > 0 ? output : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        ///     Keeps filling the blanks long after the tab is already on screen.
        /// </summary>
        /// <remarks>
        ///     Tenrai serialises globally at roughly half a second a call, so the eight seconds
        ///     <see cref="EnrichmentTimeout" /> allows is about sixteen rows and the rest of the list
        ///     arrived with no format and no count, which is what left the badges blank from roughly
        ///     the twentieth card onwards no matter how long the tab was left open. Blocking the tab
        ///     longer instead just moves the wait somewhere more visible.
        ///     <para>
        ///         So the tab shows what the scraper gave it immediately, and this keeps going in the
        ///         background. Each row raises its own property changed as its half lands, which is
        ///         what makes the chip and the counter fill in on the card already on screen, and the
        ///         list is re-saved as it goes so the work is paid for once.
        ///     </para>
        /// </remarks>
        private void StartBackgroundEnrichment(List<DirectRecommendationData> output)
        {
            if (output.All(item => item.Id > 0 &&
                                   !string.IsNullOrEmpty(item.MediaType) &&
                                   item.AllEpisodes > 0 &&
                                   !string.IsNullOrEmpty(item.ScoreTag)))
                return;

            var key = $"{_animeId}|{_animeMode}|{BeginBackgroundId()}";
            BackgroundEnrichment.GetOrAdd(key, _ => EnrichInBackgroundAsync(output, key));
        }

        private async Task EnrichInBackgroundAsync(List<DirectRecommendationData> output, string key)
        {
            try
            {
                using var cancellation = new CancellationTokenSource(BackgroundEnrichmentTimeout);
                await PopulateMetadataAsync(output, cancellation.Token);
                await DataCache.SaveDirectRecommendationsData(_animeId, output, _animeMode);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeDirectRecommendations", $"MALPLUS RecBg failed: {ex.GetType().Name} - {ex.Message}");
            }
            finally
            {
                BackgroundEnrichment.TryRemove(key, out _);
            }
        }

        private async Task EnrichRecommendationsAsync(List<DirectRecommendationData> output)
        {
            if (output == null || output.Count == 0)
                return;

            using var cancellation = new CancellationTokenSource(EnrichmentTimeout);
            try
            {
                var work = Task.WhenAll(
                    EnrichDescriptionsAsync(output, cancellation.Token),
                    PopulateMetadataAsync(output, cancellation.Token));
                var completed = await Task.WhenAny(work, Task.Delay(EnrichmentTimeout));
                if (completed == work)
                    await work;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
        }

        private async Task EnrichDescriptionsAsync(List<DirectRecommendationData> output,
            CancellationToken cancellationToken)
        {
            try
            {
                var scraped = await FetchDescriptionsFromMalAsync(cancellationToken);
                if (scraped == null || scraped.Count == 0)
                    return;
                cancellationToken.ThrowIfCancellationRequested();
                var byKey = scraped.Where(r => r.Id > 0)
                    .GroupBy(r => (r.Type, r.Id))
                    .ToDictionary(g => g.Key, g => g.First().Description);
                var byId = scraped.Where(r => r.Id > 0)
                    .GroupBy(r => r.Id)
                    .ToDictionary(g => g.Key, g => g.First().Description);
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var item in output)
                {
                    if (!byKey.TryGetValue((item.Type, item.Id), out var description))
                        byId.TryGetValue(item.Id, out description);
                    if (!string.IsNullOrEmpty(description))
                        item.Description = description;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
        }

        private async Task PopulateMetadataAsync(List<DirectRecommendationData> output,
            CancellationToken cancellationToken)
        {
            if (output == null || output.Count == 0)
                return;

            // 1. Volatile cache only. It is a dictionary lookup. The per-item file cache used to be
            // consulted here for all thirty rows, which meant thirty file reads plus thirty JSON
            // deserializations on EVERY details open: ~9MB of garbage and ~400ms of CPU just to
            // avoid one batched request that already covers every one of them. The file cache is
            // still the offline fallback below, but only for what the batch could not fill.
            var stillMissing = new List<DirectRecommendationData>();
            foreach (var item in output)
            {
                if (item.Id <= 0)
                    continue;

                // Check volatile memory cache first (instant)
                if (DataCache.TryRetrieveDataForId(item.Id, out var vd))
                {
                    if (string.IsNullOrEmpty(item.ScoreTag) && vd.GlobalScore > 0)
                        item.ScoreTag = vd.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(vd.AirStartDate))
                    {
                        var s = Utils.Utilities.SeasonToCapitalLetterWithYear(vd.AirStartDate);
                        if (!string.IsNullOrEmpty(s) && s != "N/A")
                            item.SeasonTag = s;
                    }
                }

                if (!item.HasSpecificMediaType || item.AllEpisodes == 0 || string.IsNullOrEmpty(item.ScoreTag))
                    stillMissing.Add(item);
            }

            if (stillMissing.Count == 0)
                return;

            // 2. Batch request via Tenrai /full?ids=... (up to 25 items per request)
            await MetadataEnrichmentGate.WaitAsync(cancellationToken);
            try
            {
                foreach (var group in stillMissing.GroupBy(item => item.Type == RelatedItemType.Manga ? false : _animeMode))
                {
                    var isAnime = group.Key;
                    var mediaPrefix = isAnime ? "anime" : "manga";
                    var items = group.ToList();

                    for (var i = 0; i < items.Count; i += 25)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var chunk = items.Skip(i).Take(25).ToList();
                        var first = chunk[0];
                        var others = chunk.Skip(1).Select(x => x.Id).ToList();

                        var endpoint = others.Count > 0
                            ? $"{mediaPrefix}/{first.Id}/full?ids={string.Join(",", others)}"
                            : $"{mediaPrefix}/{first.Id}/full";

                        try
                        {
                            using var doc = await TenraiClient.GetJsonDocumentAsync(endpoint);
                            var entries = new List<JsonElement>();

                            if (doc.RootElement.TryGetProperty("data", out var dataEl))
                            {
                                if (dataEl.ValueKind == JsonValueKind.Object)
                                    entries.Add(dataEl);
                                else if (dataEl.ValueKind == JsonValueKind.Array)
                                    entries.AddRange(dataEl.EnumerateArray());
                            }

                            if (doc.RootElement.TryGetProperty("included", out var includedArr) && includedArr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var inc in includedArr.EnumerateArray())
                                    if (inc.ValueKind == JsonValueKind.Object)
                                        entries.Add(inc);
                            }

                            foreach (var entry in entries)
                            {
                                var malId = ReadInt(entry, "mal_id");
                                if (malId <= 0)
                                    malId = ReadInt(entry, "id");
                                if (malId <= 0)
                                    continue;

                                var targetItem = chunk.FirstOrDefault(x => x.Id == malId);
                                if (targetItem == null)
                                    continue;

                                var rawType = GetString(entry, "type");
                                if (string.IsNullOrEmpty(rawType))
                                    rawType = GetString(entry, "media_type");

                                if (!string.IsNullOrEmpty(rawType))
                                    targetItem.MediaType = NormalizeMediaType(rawType);

                                if (targetItem.AllEpisodes == 0)
                                {
                                    var eps = isAnime
                                        ? ReadInt(entry, "episodes")
                                        : ReadInt(entry, "chapters");
                                    if (eps <= 0)
                                    {
                                        eps = isAnime
                                            ? ReadInt(entry, "num_episodes")
                                            : ReadInt(entry, "num_chapters");
                                    }
                                    if (eps > 0)
                                        targetItem.AllEpisodes = eps;
                                }

                                double? entryScore = null;
                                if (entry.TryGetProperty("score", out var sc) && sc.ValueKind == JsonValueKind.Number)
                                {
                                    var score = sc.GetDouble();
                                    if (score > 0)
                                    {
                                        entryScore = score;
                                        if (string.IsNullOrEmpty(targetItem.ScoreTag))
                                            targetItem.ScoreTag = score.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                                    }
                                }

                                var dateProp = isAnime ? "aired" : "published";
                                string airStartDate = null;
                                if (entry.TryGetProperty(dateProp, out var dObj) && dObj.ValueKind == JsonValueKind.Object &&
                                    dObj.TryGetProperty("from", out var fStr) && fStr.ValueKind == JsonValueKind.String)
                                {
                                    airStartDate = fStr.GetString();
                                    if (string.IsNullOrEmpty(targetItem.SeasonTag) && !string.IsNullOrEmpty(airStartDate))
                                    {
                                        var s = Utils.Utilities.SeasonToCapitalLetterWithYear(airStartDate);
                                        if (!string.IsNullOrEmpty(s) && s != "N/A")
                                            targetItem.SeasonTag = s;
                                    }
                                }

                                string status = entry.TryGetProperty("status", out var stEl) && stEl.ValueKind == JsonValueKind.String
                                    ? stEl.GetString()
                                    : null;

                                if (!string.IsNullOrEmpty(status) || !string.IsNullOrEmpty(airStartDate) || entryScore > 0)
                                {
                                    DataCache.UpdateVolatileData(targetItem.Id, status: status, airStartDate: airStartDate, globalScore: (float?)entryScore);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            CoreLog.Warn("AnimeDirectRecommendations", $"MALPLUS RecEnrich batch failed: {ex.GetType().Name} - {ex.Message}");
                        }
                    }
                }

                // Offline / partial fallback: only rows the batch could not fill get a per-item file
                // read. On the happy path this loop finds nothing and costs nothing.
                foreach (var item in stillMissing)
                {
                    if (item.HasSpecificMediaType && item.AllEpisodes > 0 && !string.IsNullOrEmpty(item.ScoreTag))
                        continue;

                    try
                    {
                        var animeMode = item.Type == RelatedItemType.Manga ? false : _animeMode;
                        var cached = await DataCache.RetrieveAnimeSearchResultsData(item.Id.ToString(), animeMode);
                        if (cached == null)
                            continue;

                        if (!item.HasSpecificMediaType && !string.IsNullOrEmpty(cached.Type))
                            item.MediaType = NormalizeMediaType(cached.Type);
                        if (item.AllEpisodes == 0 && cached.AllEpisodes > 0)
                            item.AllEpisodes = cached.AllEpisodes;
                        if (string.IsNullOrEmpty(item.ScoreTag) && cached.GlobalScore > 0)
                            item.ScoreTag = cached.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                        if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(cached.StartDate))
                        {
                            var s = Utils.Utilities.SeasonToCapitalLetterWithYear(cached.StartDate);
                            if (!string.IsNullOrEmpty(s) && s != "N/A")
                                item.SeasonTag = s;
                        }
                    }
                    catch (Exception)
                    {
                        // A cache miss is not an error.
                    }
                }
            }
            finally
            {
                MetadataEnrichmentGate.Release();
            }
        }

        private async Task PopulateMetadataAsync(DirectRecommendationData item,
            CancellationToken cancellationToken)
        {
            await MetadataEnrichmentGate.WaitAsync(cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var animeMode = item.Type == RelatedItemType.Manga ? false : _animeMode;
                var cached = await DataCache.RetrieveAnimeSearchResultsData(item.Id.ToString(), animeMode);
                cancellationToken.ThrowIfCancellationRequested();

                if (cached != null)
                {
                    if (string.IsNullOrEmpty(item.MediaType) && !string.IsNullOrEmpty(cached.Type))
                        item.MediaType = NormalizeMediaType(cached.Type);
                    if (item.AllEpisodes == 0 && cached.AllEpisodes > 0)
                        item.AllEpisodes = cached.AllEpisodes;

                    // Only skip the round trip once the entry itself is whole. Asking the cache whether it
                    // knew anything at all was the bug: a search cache that carried the format but
                    // no episode count, or the reverse, ended the enrichment with the other half
                    // still blank. What matters is what the card now has, not what the cache had.
                    if (!string.IsNullOrEmpty(item.MediaType) && item.AllEpisodes > 0)
                        return;
                }

                var endpoint = animeMode ? $"anime/{item.Id}/full" : $"manga/{item.Id}/full";
                var data = await TenraiClient.GetDataAsync(endpoint, MetadataRequestTimeout);
                cancellationToken.ThrowIfCancellationRequested();
                if (data.ValueKind != JsonValueKind.Object)
                    return;

                if (string.IsNullOrEmpty(item.MediaType))
                    item.MediaType = NormalizeMediaType(GetString(data, "type"));

                // A manga counts chapters, in its own field, so the two halves are not one key.
                // These are the same names the details query reads out of this very payload,
                // AnimeGeneralDetailsQuery: "episodes" and "chapters". An earlier guess of
                // "total_episodes" matched nothing in the response and left every badge empty.
                if (item.AllEpisodes == 0)
                    item.AllEpisodes = animeMode
                        ? ReadInt(data, "episodes")
                        : ReadInt(data, "chapters");

                if (string.IsNullOrEmpty(item.MediaType) && item.AllEpisodes == 0)
                    CoreLog.Warn("AnimeDirectRecommendations", $"RecEnrich id={item.Id} '{item.Title}' EMPTY type+eps from tenrai/{endpoint}");
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeDirectRecommendations", $"MALPLUS RecEnrich id={item.Id} '{item.Title}' FAILED {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                MetadataEnrichmentGate.Release();
            }
        }

        /// <summary>
        ///     Reads a whole number that may be missing, null, or not a number at all, as 0.
        /// </summary>
        private static int ReadInt(JsonElement element, string name)
            => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number
                ? prop.GetInt32()
                : 0;

        private async Task<List<DirectRecommendationData>> FetchDescriptionsFromMalAsync(
            CancellationToken cancellationToken)
        {
            var output = new List<DirectRecommendationData>();
            string raw;
            try
            {
                using var timeout = new CancellationTokenSource(DescriptionRequestTimeout);
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken, timeout.Token);
                using var response = await _client.GetAsync(Request, cancellation.Token);
                if (!response.IsSuccessStatusCode)
                    return output;
                raw = await response.Content.ReadAsStringAsync(cancellation.Token);
            }
            catch (Exception)
            {
                return output;
            }

            if (string.IsNullOrEmpty(raw))
                return output;

            var doc = new HtmlDocument();
            doc.LoadHtml(raw);
            try
            {
                var recommNodes = doc.DocumentNode.Descendants("div")
                    .Where(
                        node =>
                            node.Attributes.Contains("class") &&
                            node.Attributes["class"].Value ==
                            "borderClass").Take(Settings.RecommsToPull).Take(MaxReturnedItems);

                foreach (var recommNode in recommNodes)
                {
                    try
                    {
                        var current = new DirectRecommendationData();

                        var tds = recommNode.Descendants("td").Take(2).ToList();
                        if (tds.Count < 2)
                            continue;

                        var imgNode = tds[0].Descendants("img").FirstOrDefault();
                        if (imgNode != null && imgNode.Attributes.Contains("data-src"))
                        {
                            var img = imgNode.Attributes["data-src"].Value;
                            if (!img.Contains("questionmark"))
                            {
                                img = Regex.Replace(img, @"\/r\/\d+x\d+", "");
                                var qPos = img.IndexOf('?');
                                if (qPos > 0) img = img.Substring(0, qPos);
                                current.ImageUrl = img;
                            }
                        }

                        var descDiv = tds[1].Descendants("div").FirstOrDefault(
                            node =>
                                node.Attributes.Contains("class") &&
                                node.Attributes["class"].Value == "borderClass bgColor1");
                        if (descDiv != null)
                        {
                            var innerDiv = descDiv.Descendants("div").FirstOrDefault();
                            var rawDesc = innerDiv != null ? innerDiv.InnerText : descDiv.InnerText;
                            var cleanDesc = WebUtility.HtmlDecode(rawDesc ?? "").Trim().Replace("&nbsp", "").Replace("read more", "").Trim();
                            current.Description = cleanDesc;
                        }

                        var titleNode = tds[1].Descendants("a").FirstOrDefault(a =>
                            a.Attributes["href"] != null &&
                            (a.Attributes["href"].Value.Contains("/anime/") || a.Attributes["href"].Value.Contains("/manga/")));
                        if (titleNode == null)
                            continue;

                        var strongNode = titleNode.Descendants("strong").FirstOrDefault();
                        current.Title = WebUtility.HtmlDecode(strongNode != null ? strongNode.InnerText.Trim() : titleNode.InnerText.Trim());

                        var href = titleNode.Attributes["href"].Value;
                        var match = Regex.Match(href, @"/(anime|manga)/(\d+)");
                        if (match.Success)
                        {
                            var typeStr = match.Groups[1].Value;
                            current.Id = int.Parse(match.Groups[2].Value);
                            current.Type = typeStr == "anime" ? RelatedItemType.Anime : RelatedItemType.Manga;
                        }
                        else
                        {
                            current.Type = _animeMode ? RelatedItemType.Anime : RelatedItemType.Manga;
                        }

                        current.MediaType = current.Type == RelatedItemType.Manga || !_animeMode ? "Manga" : "TV";
                        output.Add(current);
                    }
                    catch (Exception)
                    {
                        //who knows...raw html is scary
                    }
                }
            }
            catch (Exception)
            {
                //something we wrong
            }

            return output;
        }

        private static string GetString(JsonElement element, string property)
        {
            return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : "";
        }

        private static string NormalizeMediaType(string type)
        {
            if (string.IsNullOrWhiteSpace(type))
                return type;
            var clean = type.Trim().ToLowerInvariant();
            return clean switch
            {
                "tv" => "TV",
                "tv_special" => "TV Special",
                "movie" => "Movie",
                "ova" => "OVA",
                "ona" => "ONA",
                "special" => "Special",
                "music" => "Music",
                "cm" => "Commercial",
                "pv" => "PV",
                "manga" => "Manga",
                "novel" => "Novel",
                "light_novel" => "Light Novel",
                "lightnovel" => "Light Novel",
                "one_shot" => "One-shot",
                "oneshot" => "One-shot",
                "doujinshi" => "Doujinshi",
                "doujin" => "Doujinshi",
                "manhwa" => "Manhwa",
                "manhua" => "Manhua",
                _ => char.ToUpperInvariant(clean[0]) + clean.Substring(1)
            };
        }

    }
}
