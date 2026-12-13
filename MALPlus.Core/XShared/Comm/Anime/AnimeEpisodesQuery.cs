using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Models.Models.Anime;
using AnimeEpisode = MALPlus.Models.Models.Anime.AnimeEpisode;

namespace MALPlus.XShared.Comm.Anime
{
    public class AnimeEpisodesQuery : Query
    {
        private readonly Dictionary<int, (List<AnimeEpisode> data, DateTime fetchedAt, int lastPage)> _cache = new Dictionary<int, (List<AnimeEpisode>, DateTime, int)>();
        private readonly Dictionary<(int animeId, long episodeId), (List<AnimeEpisodeHistoryEntry> data, DateTime fetchedAt)> _historyCache = new Dictionary<(int, long), (List<AnimeEpisodeHistoryEntry>, DateTime)>();
        private readonly Dictionary<(int animeId, long episodeId), (EpisodeCreditsResult data, DateTime fetchedAt)> _creditsCache = new Dictionary<(int, long), (EpisodeCreditsResult, DateTime)>();
        private static bool IsAiringForTtl(int animeId)
        {
            if (MALPlus.XShared.Utils.DataCache.TryRetrieveDataForId(animeId, out var vd) && !string.IsNullOrEmpty(vd.LastKnownStatus))
                return MALPlus.XShared.Utils.AirTimeUtils.IsCurrentlyAiringStatus(vd.LastKnownStatus);
            return false;
        }

        /// <param name="onFirstBatch">
        ///     Invoked with the first page as soon as it lands, while the remaining pages are
        ///     still being fetched. A long-runner has a dozen pages, so waiting for all of them
        ///     meant the tab stayed empty for seconds; this lets the caller show the newest
        ///     episodes immediately and fill the rest in as it arrives.
        /// </param>
        public async Task<List<AnimeEpisode>> GetEpisodes(int animeId, bool force = false,
            CancellationToken cancellationToken = default, Action<List<AnimeEpisode>> onFirstBatch = null)
        {
            if (!force && _cache.TryGetValue(animeId, out var cachedFull))
            {
                var ttl = IsAiringForTtl(animeId) ? TimeSpan.FromHours(1) : TimeSpan.FromDays(7);
                if (DateTime.UtcNow - cachedFull.fetchedAt < ttl)
                    return cachedFull.data;
            }

            try
            {
                var result = new List<AnimeEpisode>();
                int page = 1;
                int attempt = 0;
                const int MaxPages = 60;

                while (page <= MaxPages)
                {
                    try
                    {
                        var (items, hasNext) = await TenraiClient.GetPaginatedAsync($"anime/{animeId}/episodes?page={page}", cancellationToken);
                        foreach (var ep in items)
                        {
                            result.Add(ParseEpisode(ep));
                        }

                        // A page that succeeded clears the budget: the retries are for a page that
                        // cannot be had, not for the whole walk.
                        attempt = 0;

                        if (!hasNext)
                            break;

                        if (onFirstBatch != null && result.Count > 0)
                        {
                            try { onFirstBatch(result.ToList()); }
                            catch { }
                            onFirstBatch = null;
                        }

                        page++;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // The counter used to be declared INSIDE this loop, so it reset on every
                        // failure and a single unavailable page retried forever, once a second,
                        // leaving the Episodes tab loading until the app was killed.
                        attempt++;
                        if (attempt >= 3)
                            break;
                        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    }
                }

                if (result.Count > 0)
                    _cache[animeId] = (result, DateTime.UtcNow, page);
                return result;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        ///     Fetches the episode page containing <paramref name="targetEpisode"/> (or the newest/first
        ///     page when 0) in a single request so the UI can render all range headers and the active
        ///     100-episode slice immediately, then fetches the remaining pages in the background.
        /// </summary>
        public async Task<List<AnimeEpisode>> GetEpisodesPrioritizedAsync(
            int animeId,
            int targetEpisode,
            bool isAiring,
            bool force = false,
            CancellationToken cancellationToken = default,
            Action<List<AnimeEpisode>, int> onFirstPageReady = null)
        {
            if (!force && _cache.TryGetValue(animeId, out var cachedFull))
            {
                var ttl = IsAiringForTtl(animeId) ? TimeSpan.FromHours(1) : TimeSpan.FromDays(7);
                if (DateTime.UtcNow - cachedFull.fetchedAt < ttl)
                {
                    var maxCached = cachedFull.data.Count > 0 ? (int)cachedFull.data.Max(e => e.EpisodeId) : 0;
                    onFirstPageReady?.Invoke(cachedFull.data, maxCached);
                    return cachedFull.data;
                }
            }

            try
            {
                const int pageSize = 100;
                const int maxPages = 60;
                var useDescFirst = targetEpisode <= 0 && isAiring;
                var targetPage = targetEpisode > 0 ? Math.Min(maxPages, ((targetEpisode - 1) / pageSize) + 1) : 1;

                var firstEndpoint = useDescFirst
                    ? $"anime/{animeId}/episodes?sort=desc&page=1"
                    : $"anime/{animeId}/episodes?page={targetPage}";

                var (firstRaw, _, lastVisiblePage) =
                    await TenraiClient.GetPaginatedWithLastPageAsync(firstEndpoint, cancellationToken);

                // If targetEpisode was beyond Tenrai's last page, fall back to the newest page
                if ((firstRaw == null || firstRaw.Count == 0) && !useDescFirst && targetPage > 1)
                {
                    useDescFirst = true;
                    firstEndpoint = $"anime/{animeId}/episodes?sort=desc&page=1";
                    (firstRaw, _, lastVisiblePage) =
                        await TenraiClient.GetPaginatedWithLastPageAsync(firstEndpoint, cancellationToken);
                }

                var firstItems = (firstRaw ?? new List<JsonElement>()).Select(ParseEpisode).ToList();
                var totalPages = Math.Min(maxPages, Math.Max(1, lastVisiblePage));

                var maxFromFirst = firstItems.Count > 0 ? (int)firstItems.Max(e => e.EpisodeId) : 0;
                var estimatedTotal = useDescFirst
                    ? Math.Max(maxFromFirst, totalPages * pageSize)
                    : Math.Max(maxFromFirst, totalPages > 1 ? totalPages * pageSize : firstItems.Count);

                if (firstItems.Count > 0)
                {
                    try { onFirstPageReady?.Invoke(firstItems.OrderBy(e => e.EpisodeId).ToList(), estimatedTotal); }
                    catch { }
                }

                if (totalPages <= 1)
                {
                    var single = firstItems.OrderBy(e => e.EpisodeId).ToList();
                    if (single.Count > 0)
                        _cache[animeId] = (single, DateTime.UtcNow, 1);
                    return single;
                }

                // Collect all pages, skipping the page we already fetched
                var byId = new Dictionary<long, AnimeEpisode>();
                foreach (var ep in firstItems)
                    byId[ep.EpisodeId] = ep;

                var alreadyFetchedPage = useDescFirst ? totalPages : targetPage;
                var attempt = 0;

                for (var page = 1; page <= totalPages; page++)
                {
                    if (page == alreadyFetchedPage)
                        continue;

                    try
                    {
                        var (items, hasNext) = await TenraiClient.GetPaginatedAsync(
                            $"anime/{animeId}/episodes?page={page}",
                            cancellationToken);

                        foreach (var raw in items)
                        {
                            var ep = ParseEpisode(raw);
                            byId[ep.EpisodeId] = ep;
                        }

                        attempt = 0;
                        if (!hasNext && page >= totalPages)
                            break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        attempt++;
                        if (attempt >= 3)
                            break;
                        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    }
                }

                var all = byId.Values.OrderBy(e => e.EpisodeId).ToList();
                if (all.Count > 0)
                    _cache[animeId] = (all, DateTime.UtcNow, totalPages);
                return all;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Efficiently fetches only the most recent page of episodes (the ones with the
        /// latest airdates) so airing cadence/staleness can be computed without pulling
        /// the whole episode list for long-running series.
        /// </summary>
        public async Task<List<AnimeEpisode>> GetLastEpisodesAsync(int animeId)
        {
            if (_cache.TryGetValue(animeId, out var cached) && cached.data != null)
            {
                    var ttl = IsAiringForTtl(animeId) ? TimeSpan.FromHours(1) : TimeSpan.FromDays(7);
                if (DateTime.UtcNow - cached.fetchedAt < ttl)
                    return cached.data;
            }

            try
            {
                // Tenrai's ?sort=desc parameter returns the newest episodes on page 1 directly,
                // saving a roundtrip that previously queried page 1 for last_visible_page
                // and then fetched page N.
                var (items, _) = await TenraiClient.GetPaginatedAsync($"anime/{animeId}/episodes?sort=desc&page=1");

                var result = new List<AnimeEpisode>();
                if (items != null)
                {
                    foreach (var ep in items)
                    {
                        result.Add(ParseEpisode(ep));
                    }
                }

                _cache[animeId] = (result, DateTime.UtcNow, 1);
                return result;
            }
            catch
            {
                return null;
            }
        }

        private static AnimeEpisode ParseEpisode(JsonElement ep) => new AnimeEpisode
        {
            EpisodeId = GetInt(ep, "mal_id"),
            Filler = GetBool(ep, "filler"),
            ForumUrl = GetString(ep, "forum_url"),
            Recap = GetBool(ep, "recap"),
            Title = GetString(ep, "title"),
            TitleJapanese = GetString(ep, "title_japanese"),
            TitleRomanji = GetString(ep, "title_romanji"),
            VideoUrl = GetString(ep, "url"),
            AiredDate = GetDateTime(ep, "aired"),
            Score = GetNullableDouble(ep, "score"),
            Replies = GetNullableInt(ep, "replies"),
            Synopsis = GetString(ep, "synopsis")
        };

        /// <summary>
        ///     Fetches historical statistics (score, replies, and periodic 1-5 vote distributions)
        ///     for a single episode from Tenrai.
        /// </summary>
        public async Task<List<AnimeEpisodeHistoryEntry>> GetEpisodeHistoryAsync(
            int animeId,
            long episodeId,
            CancellationToken cancellationToken = default)
        {
            if (animeId <= 0 || episodeId <= 0)
                return new List<AnimeEpisodeHistoryEntry>();

            var key = (animeId, episodeId);
            if (_historyCache.TryGetValue(key, out var cached) &&
                DateTime.UtcNow - cached.fetchedAt < TimeSpan.FromHours(1))
            {
                return cached.data;
            }

            try
            {
                var (items, _) = await TenraiClient.GetPaginatedAsync(
                    $"anime/{animeId}/episodes/{episodeId}/history?page=1",
                    cancellationToken);

                var entries = new List<AnimeEpisodeHistoryEntry>();
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        var entry = new AnimeEpisodeHistoryEntry
                        {
                            Date = GetString(item, "date"),
                            Score = GetNullableDouble(item, "score"),
                            Replies = GetNullableInt(item, "replies")
                        };

                        if (item.TryGetProperty("votes", out var votesEl) &&
                            votesEl.ValueKind == JsonValueKind.Object)
                        {
                            var dist = new AnimeEpisodeVoteDistribution
                            {
                                Total = GetInt(votesEl, "total")
                            };

                            if (votesEl.TryGetProperty("scores", out var scoresEl) &&
                                scoresEl.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var bucket in scoresEl.EnumerateArray())
                                {
                                    dist.Scores.Add(new AnimeEpisodeVoteBucket
                                    {
                                        Score = GetInt(bucket, "score"),
                                        Votes = GetInt(bucket, "votes"),
                                        Percentage = GetNullableDouble(bucket, "percentage") ?? 0
                                    });
                                }
                            }

                            entry.Votes = dist;
                        }

                        entries.Add(entry);
                    }
                }

                _historyCache[key] = (entries, DateTime.UtcNow);
                return entries;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return new List<AnimeEpisodeHistoryEntry>();
            }
        }

        /// <summary>
        ///     Fetches episode-specific featured characters and staff credits from Tenrai
        ///     via <c>/anime/{id}/episodes/{episode_id}?include=characters,staff</c>.
        /// </summary>
        public async Task<EpisodeCreditsResult> GetEpisodeCreditsAsync(
            int animeId,
            long episodeId,
            CancellationToken cancellationToken = default)
        {
            if (animeId <= 0 || episodeId <= 0)
                return new EpisodeCreditsResult();

            var key = (animeId, episodeId);
            if (_creditsCache.TryGetValue(key, out var cached) &&
                DateTime.UtcNow - cached.fetchedAt < TimeSpan.FromDays(7))
            {
                return cached.data;
            }

            try
            {
                var data = await TenraiClient.GetDataAsync(
                    $"anime/{animeId}/episodes/{episodeId}?include=characters,staff");
                cancellationToken.ThrowIfCancellationRequested();

                var result = ParseEpisodeCredits(data);
                _creditsCache[key] = (result, DateTime.UtcNow);
                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return new EpisodeCreditsResult();
            }
        }

        internal static EpisodeCreditsResult ParseEpisodeCredits(JsonElement data)
        {
            var result = new EpisodeCreditsResult();
            if (data.ValueKind != JsonValueKind.Object)
                return result;

            if (data.TryGetProperty("characters", out var charsEl) && charsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in charsEl.EnumerateArray())
                {
                    if (!entry.TryGetProperty("character", out var charObj) || charObj.ValueKind != JsonValueKind.Object)
                        continue;

                    var name = GetString(charObj, "name");
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    string vaName = null;
                    if (entry.TryGetProperty("voice_actors", out var vasEl) && vasEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var va in vasEl.EnumerateArray())
                        {
                            var lang = GetString(va, "language");
                            if (va.TryGetProperty("person", out var personObj) && personObj.ValueKind == JsonValueKind.Object)
                            {
                                var candidate = GetString(personObj, "name");
                                if (string.Equals(lang, "Japanese", StringComparison.OrdinalIgnoreCase))
                                {
                                    vaName = candidate;
                                    break;
                                }
                                if (string.IsNullOrEmpty(vaName))
                                    vaName = candidate;
                            }
                        }
                    }

                    result.Characters.Add(new EpisodeCharacterCredit
                    {
                        MalId = GetInt(charObj, "mal_id"),
                        Name = name,
                        ImageUrl = ExtractImageUrl(charObj),
                        Role = GetString(entry, "role"),
                        VoiceActorName = vaName
                    });
                }
            }

            if (data.TryGetProperty("staff", out var staffEl) && staffEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in staffEl.EnumerateArray())
                {
                    if (!entry.TryGetProperty("person", out var personObj) || personObj.ValueKind != JsonValueKind.Object)
                        continue;

                    var name = GetString(personObj, "name");
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    var positions = new List<string>();
                    if (entry.TryGetProperty("positions", out var posEl) && posEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var pos in posEl.EnumerateArray())
                        {
                            if (pos.ValueKind == JsonValueKind.String)
                            {
                                var text = pos.GetString();
                                if (!string.IsNullOrWhiteSpace(text))
                                    positions.Add(text);
                            }
                        }
                    }

                    result.Staff.Add(new EpisodeStaffCredit
                    {
                        MalId = GetInt(personObj, "mal_id"),
                        Name = name,
                        ImageUrl = ExtractImageUrl(personObj),
                        Positions = positions
                    });
                }
            }

            return result;
        }

        private static string ExtractImageUrl(JsonElement container)
        {
            if (!container.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Object)
                return null;
            if (images.TryGetProperty("webp", out var webp) && webp.ValueKind == JsonValueKind.Object)
            {
                var url = GetString(webp, "image_url");
                if (!string.IsNullOrEmpty(url))
                    return url;
            }
            if (images.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == JsonValueKind.Object)
            {
                var url = GetString(jpg, "image_url");
                if (!string.IsNullOrEmpty(url))
                    return url;
            }
            return null;
        }

        private static string GetString(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "";

        private static int GetInt(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

        private static int? GetNullableInt(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;

        private static double? GetNullableDouble(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;

        private static bool GetBool(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.True;

        private static DateTime? GetDateTime(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String)
            {
                if (DateTime.TryParse(p.GetString(), out var result))
                    return result;
            }
            return null;
        }

        /// <summary>
        ///     The episode list, with AniList supplying the skeleton when it has a schedule.
        ///
        ///     WHY. Tenrai's list is incomplete rather than wrong: the numbers it carries ARE the
        ///     real MyAnimeList episode numbers (its rows 1173, 1174 and 1177 for One Piece line
        ///     up with AniList's numbers AND dates exactly), but the list has gaps. One Piece is
        ///     missing 1175, 1176, 1178, 1179 and 1180, which is why "last aired" stalled at 1177
        ///     while the real episode was 1180. For five of six currently airing titles Tenrai
        ///     returns an EMPTY episode array with HTTP 200, including ones AniList marks
        ///     RELEASING. For finished titles Tenrai is complete and correct, which is why it is
        ///     still the fallback and still the title source.
        ///
        ///     AniList cannot replace it because its schedule has no title field at all, so this is
        ///     a merge and not a swap: AniList decides how many episodes there are and when each
        ///     one aired, Tenrai decides what they are called. Episodes Tenrai does not know about
        ///     still appear, without a title.
        ///
        ///     Dates. Tenrai's `aired` is the JST broadcast date stored as midnight UTC, so its
        ///     DATE PART IS ALREADY the Japanese calendar day and must not be shifted. AniList's
        ///     airingAt is a true UTC instant, so it has to be taken to JST before its date is used,
        ///     otherwise an episode airing Monday 00:00 in Tokyo reads as Sunday. Mushoku Tensei
        ///     III episode 14 is the reference case: AniList says 2026-09-27 UTC, the broadcast
        ///     date in Tokyo is 2026-09-28, and Tenrai already says 2026-09-28.
        /// </summary>
        public async Task<List<AnimeEpisode>> GetEpisodesWithScheduleAsync(int animeId, bool force = false,
            CancellationToken cancellationToken = default, Action<List<AnimeEpisode>> onFirstBatch = null,
            IReadOnlyDictionary<int, string> episodeForumTopics = null,
            Action<List<AnimeEpisode>> onTenraiBatch = null)
        {
            var tenrai = await GetEpisodes(animeId, force, cancellationToken, onFirstBatch);
            // The AniList schedule is an improvement, not a prerequisite. On a cold cache it queues
            // behind the rate limiter for tens of seconds, and the rows we already hold are correct,
            // only less precise. Handing them over now is the difference between a tab that paints in
            // under a tenth of a second and one that sits empty for most of a minute; the merge below
            // replaces them with the dated ones when it finally lands.
            if (onTenraiBatch != null && tenrai != null && tenrai.Count > 0)
            {
                try { onTenraiBatch(tenrai); }
                catch { }
            }
            if (!AniListScheduleClient.Enabled)
                return tenrai;

            var schedule = await AniListScheduleClient.GetScheduleAsync(animeId);
            if (schedule == null || !schedule.HasSchedule)
                return tenrai;

            var now = DateTime.UtcNow;
            var aired = schedule.Slots.Where(s => s.AiringUtc <= now).OrderBy(s => s.Number).ToList();
            if (aired.Count == 0)
                return tenrai;

            // Tenrai rows keyed by their number, which is already the real episode number, so the
            // join is exact. The date index is the fallback for the rare entry where the two
            // sources disagree by one episode number but agree on the day.
            var byNumber = new Dictionary<long, AnimeEpisode>();
            var byJstDate = new Dictionary<DateTime, AnimeEpisode>();
            foreach (var episode in tenrai ?? new List<AnimeEpisode>())
            {
                if (episode == null)
                    continue;
                if (episode.EpisodeId > 0)
                    byNumber[episode.EpisodeId] = episode;
                if (episode.AiredDate.HasValue)
                {
                    var key = episode.AiredDate.Value.Date;
                    byJstDate[key] = episode;
                }
            }

            var merged = new List<AnimeEpisode>(aired.Count);
            foreach (var slot in aired)
            {
                if (!byNumber.TryGetValue(slot.Number, out var episode))
                    byJstDate.TryGetValue(slot.AiringJstDate, out episode);

                // The forum thread comes from the same numeric key, so nothing here is guessed. The
                // thread index is scraped from the series' own MAL forum and is keyed by MAL's
                // episode number, exactly like the titles are: MAL opens a thread when an episode
                // airs, so the newest episodes are covered. Verified against One Piece, where
                // episode 1180 (topicid 2280701) and 1179 (2279909) are both present while Tenrai
                // has neither episode at all. No title matching and no name inference involved.
                string forumUrl = null;
                if (episodeForumTopics != null)
                    episodeForumTopics.TryGetValue(slot.Number, out forumUrl);

                merged.Add(new AnimeEpisode
                {
                    EpisodeId = slot.Number,
                    AiredDate = slot.AiringJstDate,
                    Title = FallbackTitle(episode?.Title, slot.Number),
                    TitleJapanese = episode?.TitleJapanese,
                    TitleRomanji = episode?.TitleRomanji,
                    Filler = episode?.Filler ?? false,
                    Recap = episode?.Recap ?? false,
                    VideoUrl = episode?.VideoUrl,
                    ForumUrl = forumUrl ?? episode?.ForumUrl,
                    Score = episode?.Score,
                    Replies = episode?.Replies,
                    Synopsis = episode?.Synopsis
                });
            }

            // Rows Tenrai has that AniList does not cover: an entry can carry older seasons or a
            // cour AniList has dropped. They stay, ordered by date, so nothing is ever hidden.
            var covered = new HashSet<long>(merged.Select(e => e.EpisodeId));
            foreach (var episode in tenrai ?? new List<AnimeEpisode>())
            {
                if (episode == null || covered.Contains(episode.EpisodeId))
                    continue;
                merged.Add(episode);
            }

            return merged
                .OrderBy(e => e.AiredDate ?? DateTime.MaxValue)
                .ThenBy(e => e.EpisodeId)
                .ToList();
        }

        /// <summary>
        ///     The newest page only, with the same AniList skeleton applied. Used for the
        ///     long-runner fast path where walking every page would be the slow part.
        /// </summary>
        public async Task<List<AnimeEpisode>> GetLastEpisodesWithScheduleAsync(int animeId)
        {
            var tail = await GetLastEpisodesAsync(animeId);
            if (!AniListScheduleClient.Enabled)
                return tail;

            var schedule = await AniListScheduleClient.GetScheduleAsync(animeId);
            if (schedule == null || !schedule.HasSchedule)
                return tail;

            var last = schedule.LastAired(DateTime.UtcNow);
            if (last == null)
                return tail;

            var byNumber = (tail ?? new List<AnimeEpisode>())
                .Where(e => e != null)
                .GroupBy(e => e.EpisodeId)
                .ToDictionary(g => g.Key, g => g.First());

            var minTailId = byNumber.Count > 0 ? byNumber.Keys.Min() : Math.Max(1, last.Number - 99);
            var now = DateTime.UtcNow;
            var merged = new List<AnimeEpisode>();

            foreach (var slot in schedule.Slots
                .Where(s => s.AiringUtc <= now && s.Number >= minTailId)
                .OrderBy(s => s.Number))
            {
                byNumber.TryGetValue(slot.Number, out var episode);
                merged.Add(new AnimeEpisode
                {
                    EpisodeId = slot.Number,
                    AiredDate = slot.AiringJstDate,
                    Title = FallbackTitle(episode?.Title, slot.Number),
                    TitleJapanese = episode?.TitleJapanese,
                    TitleRomanji = episode?.TitleRomanji,
                    Filler = episode?.Filler ?? false,
                    Recap = episode?.Recap ?? false,
                    VideoUrl = episode?.VideoUrl,
                    ForumUrl = episode?.ForumUrl,
                    Score = episode?.Score,
                    Replies = episode?.Replies,
                    Synopsis = episode?.Synopsis
                });
            }

            var covered = new HashSet<long>(merged.Select(e => e.EpisodeId));
            foreach (var ep in tail ?? new List<AnimeEpisode>())
            {
                if (ep != null && !covered.Contains(ep.EpisodeId))
                    merged.Add(ep);
            }

            return merged.Count > 0
                ? merged.OrderBy(e => e.EpisodeId).ToList()
                : tail;
        }

        /// <summary>
        ///     Episodes that are on the schedule but that no title source has a name for yet, which
        ///     is every episode between what Tenrai last stored and now, are still listed. A blank
        ///     title cell reads as a broken row rather than as an episode whose name has not been
        ///     written yet, so the number stands in for the name.
        /// </summary>
        private static string FallbackTitle(string title, int number)
        {
            return string.IsNullOrWhiteSpace(title) ? "Episode " + number : title;
        }
    }
}
