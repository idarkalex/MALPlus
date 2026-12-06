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
    public sealed class HomeRail
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string AccentHex { get; set; } = "#0066FF";
        public int DisplayOrder { get; set; }
        public bool IsFromLibrary { get; set; }
        public List<DiscoveryItem> Items { get; set; } = new List<DiscoveryItem>();
    }

    public sealed class GenreAffinityEntry
    {
        public int GenreId { get; set; }
        public string Name { get; set; }
        public double Weight { get; set; }
        public int PositiveHits { get; set; }
        public int NegativeHits { get; set; }
    }

    public sealed class StudioAffinityEntry
    {
        public int StudioId { get; set; }
        public string Name { get; set; }
        public double Weight { get; set; }
        public int PositiveHits { get; set; }
    }

    public sealed class UserTasteProfile
    {
        public DateTime GeneratedUtc { get; set; }
        public string UserKey { get; set; } = "anon";
        public bool HasLibrary { get; set; }
        public long ExcludeFingerprint { get; set; }
        public List<RecommendationAnchor> Anchors { get; set; } = new List<RecommendationAnchor>();
        public Dictionary<int, string> AnchorPrimaryGenres { get; set; } = new Dictionary<int, string>();
        public Dictionary<string, double> GenreWeights { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> ThemeWeights { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> StudioWeights { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> StudioIds { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<GenreAffinityEntry> TopGenres { get; set; } = new List<GenreAffinityEntry>();
        public List<StudioAffinityEntry> TopStudios { get; set; } = new List<StudioAffinityEntry>();
        public List<int> AvoidGenreIds { get; set; } = new List<int>();
        public string TopStudio { get; set; }
        public List<int> ExcludeIds { get; set; } = new List<int>();
    }

    internal sealed class HomeCacheEnvelope<T>
    {
        public DateTime FetchedUtc { get; set; }
        public T Payload { get; set; }
    }

    internal sealed class HomePersonalizedResult
    {
        public List<DiscoveryItem> ForYouItems { get; set; } = new List<DiscoveryItem>();
        public List<HomeRail> AnchorRails { get; set; } = new List<HomeRail>();
    }

    /// <summary>
    ///     Home recommendation engine for DiscoverHomeTestPage:
    ///     - Instant local Continue Watching rail prioritized by airing today &amp; active progress
    ///     - Positive/negative taste profiling across genres, themes &amp; studios (anime-only exclusions)
    ///     - Daily-seeded rotation + pull-to-refresh rotation salt for Picked For You, Because you liked,
    ///       and a rotating Spotlight rail (secondary genre / studio rotation / seasonal / short formats)
    ///     - Cross-rail deduplication so titles don't repeat down the same home feed.
    /// </summary>
    public static class HomeDiscoveryService
    {
        private const string CacheFolder = "DiscoverHomeTest";
        // v8 stores DiscoveryItem.PrequelIds in every personalized rail. Older payloads cannot be
        // sequel-gated correctly, so they are discarded instead of being shown once more.
        private const string CacheVersion = "v9";
        // Bumped when the catalog rails change their server-side filters, so cached rails built
        // without the new exclusions are discarded instead of being served once more.
        private const string RailFilterTag = "tex2";
        private const string CatalogTypeExclude = "type_exclude=music,cm,pv";
        private const string CatalogStatusExclude = "status_exclude=not_yet_aired";
        private const double ProfileTtlHours = 72.0;
        private const double RailTtlHours = 6.0;
        private const double DailyRailTtlHours = 24.0;
        private const int MaxTenraiExcludeIds = 1000;
        private static readonly TimeSpan AiringScheduleTtl = TimeSpan.FromHours(6);
        private static readonly DateTime MinValidLastWatchedUtc = new DateTime(2005, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static readonly Dictionary<string, AnimeGenreSearch> GenreLookup = BuildGenreLookup();

        private static Dictionary<string, AnimeGenreSearch> BuildGenreLookup()
        {
            var map = new Dictionary<string, AnimeGenreSearch>(StringComparer.OrdinalIgnoreCase);
            foreach (AnimeGenreSearch val in Enum.GetValues(typeof(AnimeGenreSearch)))
            {
                var raw = val.ToString();
                map[raw] = val;
                var spaced = Regex.Replace(raw, "(?<!^)([A-Z])", " $1");
                map[spaced] = val;
            }
            map["Sci-Fi"] = AnimeGenreSearch.SciFi;
            map["Slice of Life"] = AnimeGenreSearch.SliceOfLife;
            map["Avant Garde"] = AnimeGenreSearch.AvanteGarde;
            map["Award Winning"] = AnimeGenreSearch.AwardWinning;
            map["Girls Love"] = AnimeGenreSearch.GirlsLove;
            map["Boys Love"] = AnimeGenreSearch.BoysLove;
            map["Martial Arts"] = AnimeGenreSearch.MartialArts;
            map["Super Power"] = AnimeGenreSearch.SuperPower;
            map["Work Life"] = AnimeGenreSearch.WorkLife;
            return map;
        }

        private static string CurrentDayKey() =>
            DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string CurrentCacheTag()
        {
            var user = string.IsNullOrWhiteSpace(Credentials.UserName)
                ? "anon"
                : Regex.Replace(Credentials.UserName.Trim().ToLowerInvariant(), @"[^a-z0-9_\-]", "_");
            return $"{user}_cf{(int)Settings.ContentFilter}_{CacheVersion}_{RailFilterTag}";
        }

        private static int ComputeDailySeed(string tag)
        {
            unchecked
            {
                var text = $"{CurrentDayKey()}_{tag}";
                int hash = 17;
                foreach (var ch in text)
                    hash = hash * 31 + ch;
                return hash;
            }
        }

        /// <summary>
        ///     Builds the local Continue Watching rail immediately from in-memory library data.
        ///     Priority is "has an unwatched episode", then "airs today", then in-progress by
        ///     recency, and finally everything already watched so finished shows do not crowd
        ///     the top of the rail.
        /// </summary>
        public static HomeRail BuildContinueWatchingRail(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyDictionary<int, LibraryAiringInfo> airingInfo = null)
        {
            var rail = new HomeRail
            {
                Id = "continue",
                Title = "Continue Watching",
                Subtitle = null,
                AccentHex = "#0066FF",
                DisplayOrder = 0,
                IsFromLibrary = true
            };

            if (animeLibrary == null || animeLibrary.Count == 0)
                return rail;

            var nowUtc = DateTime.UtcNow;
            var today = CalendarTimeZone.ToZone(nowUtc, CalendarTimeZone.Resolved).Date;
            var watching = new List<(AnimeLibraryItemData Data, int Priority, bool HasNewEpisode, bool AiringToday, bool AllWatched, int LatestAired, string NextIn)>();

            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;
                if (d.MyStatus != AnimeStatus.Watching && !d.IsRewatching)
                    continue;

                LibraryAiringInfo airing = null;
                airingInfo?.TryGetValue(d.MalId, out airing);

                var nextEpisode = airing?.NextEpisodeNumber;
                var latestAired = nextEpisode.HasValue && nextEpisode.Value > 0
                    ? nextEpisode.Value - 1
                    : 0;

                var allWatched = d.AllEpisodes > 0 && d.MyEpisodes >= d.AllEpisodes;

                // Only a series that is still releasing can have a new episode. A finished show
                // with episodes left to watch is backlog, not news, and flagging those was what
                // put a badge on every card.
                var hasNewEpisode = !allWatched && airing != null && latestAired > d.MyEpisodes;
                var airingToday = IsAiringOnLocalDay(airing, today);

                // Caught up but still releasing: tell the reader when the next one lands
                // ("New EP in 4D") instead of leaving the card silent.
                var nextIn = airing?.NextAirUtc is DateTime nextUtc && nextUtc > nowUtc
                    ? AirTimeUtils.FormatAirCountdown(nextUtc, nowUtc)
                    : null;

                var priority = allWatched ? 3 : hasNewEpisode ? 0 : airing != null ? 1 : 2;
                watching.Add((d, priority, hasNewEpisode, airingToday, allWatched, latestAired, nextIn));
            }

            foreach (var entry in watching
                .OrderBy(x => x.Priority)
                .ThenByDescending(x => x.Data.LastWatched >= MinValidLastWatchedUtc ? x.Data.LastWatched.Ticks : 0L)
                .ThenByDescending(x => x.Data.MyEpisodes > 0 ? 1 : 0)
                .ThenByDescending(x => x.Data.AllEpisodes > 0 ? (double)x.Data.MyEpisodes / x.Data.AllEpisodes : 0.0)
                .ThenByDescending(x => x.Data.MyScore)
                .ThenByDescending(x => x.Data.GlobalScore)
                .ThenByDescending(x => x.Data.MyEpisodes)
                .Take(20))
            {
                var badge = entry.AllWatched ? "All watched"
                    : entry.HasNewEpisode ? $"New EP {entry.LatestAired}"
                    : entry.AiringToday ? "Airing today"
                    : !string.IsNullOrEmpty(entry.NextIn) ? $"New EP in {entry.NextIn}"
                    : null;

                rail.Items.Add(new DiscoveryItem
                {
                    Id = entry.Data.MalId,
                    Title = entry.Data.Title,
                    ImgUrl = entry.Data.ImgUrl,
                    LargeImgUrl = entry.Data.ImgUrl,
                    Score = entry.Data.GlobalScore > 0 ? Math.Round(entry.Data.GlobalScore, 2) : 0,
                    AllEpisodes = entry.Data.AllEpisodes,
                    IsManga = false,
                    ReasonBadge = badge,
                    Subtitle = null
                });
            }

            return rail;
        }

        /// <summary>
        ///     Cheap comparison so the silent airing refresh only re-renders when an id order or a
        ///     badge actually changed, not on every feed load.
        /// </summary>
        private static bool ContinueRailChanged(HomeRail before, HomeRail after)
        {
            if (before == null || after == null)
                return false;
            if (before.Items.Count != after.Items.Count)
                return true;

            for (var i = 0; i < before.Items.Count; i++)
            {
                if (before.Items[i].Id != after.Items[i].Id ||
                    !string.Equals(before.Items[i].ReasonBadge, after.Items[i].ReasonBadge, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public sealed class LibraryAiringInfo
        {
            public int MalId { get; set; }
            public DateTime? NextAirUtc { get; set; }
            public int? NextEpisodeNumber { get; set; }
        }

        /// <summary>
        ///     Real next-episode dates for the shows the user is currently watching, from AniList.
        ///     A weekly broadcast slot is not a release date: it says when the slot exists, not
        ///     whether an episode lands in it. Reading it as a release is what flagged a show on a
        ///     month-long break as "Airing today" just because today matched its old slot.
        /// </summary>
        public static async Task<Dictionary<int, LibraryAiringInfo>> TryGetCachedLibraryAiringInfoAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary)
        {
            var result = new Dictionary<int, LibraryAiringInfo>();
            if (animeLibrary == null || animeLibrary.Count == 0)
                return result;

            var ids = new HashSet<int>();
            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;
                if (d.MyStatus != AnimeStatus.Watching && !d.IsRewatching)
                    continue;
                ids.Add(d.MalId);
            }
            if (ids.Count == 0)
                return result;

            var cacheKey = $"library_airing_{CurrentDayKey()}_{CurrentCacheTag()}";
            try
            {
                var cached = await DataCache.RetrieveData<HomeCacheEnvelope<List<LibraryAiringInfo>>>(cacheKey, CacheFolder, 1).ConfigureAwait(false);
                if (cached?.Payload != null && DateTime.UtcNow - cached.FetchedUtc < AiringScheduleTtl)
                {
                    foreach (var entry in cached.Payload)
                    {
                        if (entry != null && ids.Contains(entry.MalId))
                            result[entry.MalId] = entry;
                    }
                }
            }
            catch { }

            return result;
        }

        public static async Task<Dictionary<int, LibraryAiringInfo>> TryGetLibraryAiringInfoAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            CancellationToken ct)
        {
            var result = new Dictionary<int, LibraryAiringInfo>();
            if (animeLibrary == null || animeLibrary.Count == 0)
                return result;

            var ids = new HashSet<int>();
            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;
                if (d.MyStatus != AnimeStatus.Watching && !d.IsRewatching)
                    continue;
                ids.Add(d.MalId);
            }

            if (ids.Count == 0)
                return result;

            var tag = CurrentCacheTag();
            var cacheKey = $"library_airing_{CurrentDayKey()}_{tag}";
            try
            {
                var cached = await DataCache.RetrieveData<HomeCacheEnvelope<List<LibraryAiringInfo>>>(cacheKey, CacheFolder, 1);
                if (cached?.Payload != null && DateTime.UtcNow - cached.FetchedUtc < AiringScheduleTtl)
                {
                    foreach (var entry in cached.Payload)
                    {
                        if (entry != null && ids.Contains(entry.MalId))
                            result[entry.MalId] = entry;
                    }
                    return result;
                }
            }
            catch { }

            if (ct.IsCancellationRequested)
                return result;

            try
            {
                var next = await AniListAiringQuery.GetNextAiringInfoAsync(ids).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return result;

                foreach (var pair in next)
                {
                    result[pair.Key] = new LibraryAiringInfo
                    {
                        MalId = pair.Key,
                        NextAirUtc = pair.Value.NextAirUtc,
                        NextEpisodeNumber = pair.Value.NextEpisodeNumber
                    };
                }

                if (result.Count > 0)
                {
                    await DataCache.SaveData(new HomeCacheEnvelope<List<LibraryAiringInfo>>
                    {
                        FetchedUtc = DateTime.UtcNow,
                        Payload = result.Values.ToList()
                    }, cacheKey, CacheFolder).ConfigureAwait(false);
                }
            }
            catch { }

            return result;
        }

        /// <summary>
        ///     True when the declared next episode lands on the user's local calendar day.
        /// </summary>
        public static bool IsAiringOnLocalDay(LibraryAiringInfo info, DateTime localDay)
        {
            if (info?.NextAirUtc is not DateTime nextUtc)
                return false;
            return CalendarTimeZone.ToZone(nextUtc, CalendarTimeZone.Resolved).Date == localDay.Date;
        }

        public static async Task<bool> HasFreshDailyPickAsync()
        {
            var cacheKey = $"personalized_{CurrentDayKey()}_{CurrentCacheTag()}";
            var cached = await SafeRetrieveCacheAsync<HomePersonalizedResult>(cacheKey).ConfigureAwait(false);
            return cached?.Payload?.ForYouItems != null &&
                   cached.Payload.ForYouItems.Count > 0 &&
                   (DateTime.UtcNow - cached.FetchedUtc).TotalHours < DailyRailTtlHours;
        }

        public static Task WarmFeedCacheAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyList<AnimeItemAbstraction> mangaLibrary,
            CancellationToken ct = default) =>
            LoadHomeFeedAsync(
                animeLibrary,
                mangaLibrary,
                forceRefresh: false,
                onRailReady: null,
                onDailyMatchReady: null,
                onDailyGemReady: null,
                ct: ct);

        private static async Task EmitDailyPickAsync(
            DiscoveryItem pick,
            Action<DiscoveryItem> onDailyMatchReady,
            CancellationToken ct)
        {
            if (pick == null || onDailyMatchReady == null || ct.IsCancellationRequested)
                return;

            TodayPickCache.Record(pick.Id);
            if (string.IsNullOrWhiteSpace(pick.BannerUrl))
            {
                try
                {
                    pick.BannerUrl = await AniListAiringQuery.TryGetCachedBannerImageUrlAsync(pick.Id, pick.IsManga).ConfigureAwait(false);
                }
                catch { }
            }
            if (!ct.IsCancellationRequested)
                onDailyMatchReady.Invoke(pick);
        }

        public static Task LoadHomeFeedAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyList<AnimeItemAbstraction> mangaLibrary,
            bool forceRefresh,
            Action<HomeRail> onRailReady,
            Action<DiscoveryItem> onDailyMatchReady,
            Action<DiscoveryItem> onDailyGemReady,
            CancellationToken ct) =>
            Task.Run(async () =>
        {
            var tag = CurrentCacheTag();
            var dayKey = CurrentDayKey();

            // Build quick in-memory anime library exclusion set at 0ms for instant cache validation
            var quickExcludeSet = new HashSet<int>();
            if (animeLibrary != null)
            {
                foreach (var a in animeLibrary)
                    if (a != null && a.MalId > 0)
                        quickExcludeSet.Add(a.MalId);
            }

            // Built from the live library, not from the cached taste profile: progress can move
            // without the profile invalidating. Every rail, including the cached personal ones,
            // goes through this gate before it reaches the page.
            var sequelGate = DiscoverySequelGate.FromLibrary(animeLibrary);

            var shownIdsLock = new object();
            var shownIds = new HashSet<int>();

            bool TryClaimShown(int id)
            {
                if (id <= 0)
                    return false;
                lock (shownIdsLock)
                    return shownIds.Add(id);
            }

            List<DiscoveryItem> DedupItems(List<DiscoveryItem> source, int minCount)
            {
                if (source == null || source.Count == 0)
                    return new List<DiscoveryItem>();
                lock (shownIdsLock)
                    return DeduplicateKeepFallback(source, shownIds, minCount, markShown: true);
            }

            // Start all disk cache probes immediately in parallel so Today's Pick & For You emit ASAP.
            var personalizedCacheKey = $"personalized_{dayKey}_{tag}";
            var personalizedLatestKey = $"personalized_latest_{tag}";
            var trendingCacheKey = $"rail_trending_{tag}";
            var spotlightCacheKey = $"rail_spotlight_{dayKey}_{tag}";
            var spotlightLatestKey = $"rail_spotlight_latest_{tag}";
            var risingCacheKey = $"rail_rising_{tag}";

            var cachedPersTask = SafeRetrieveCacheAsync<HomePersonalizedResult>(personalizedCacheKey);
            var cachedTrendTask = !forceRefresh ? SafeRetrieveCacheAsync<HomeRail>(trendingCacheKey) : Task.FromResult<HomeCacheEnvelope<HomeRail>>(null);
            var cachedSpotTask = SafeRetrieveCacheAsync<HomeRail>(spotlightCacheKey);
            var cachedRiseTask = !forceRefresh ? SafeRetrieveCacheAsync<HomeRail>(risingCacheKey) : Task.FromResult<HomeCacheEnvelope<HomeRail>>(null);

            // 1. Instant local Continue Watching rail seeded with cached airing info so it doesn't reorder later
            var continueRail = new HomeRail { Id = "continue", Items = new List<DiscoveryItem>() };
            if (animeLibrary != null && animeLibrary.Count > 0)
            {
                var cachedAiring = await TryGetCachedLibraryAiringInfoAsync(animeLibrary).ConfigureAwait(false);
                continueRail = BuildContinueWatchingRail(animeLibrary, cachedAiring.Count > 0 ? cachedAiring : null);
                if (continueRail.Items.Count > 0)
                    onRailReady?.Invoke(continueRail);
            }

            // 2. Emit cached Daily Gem immediately
            var cachedGem = DiscoveryGemQuery.GetCachedGem();
            if (cachedGem != null)
            {
                if (string.IsNullOrWhiteSpace(cachedGem.Synopsis) || cachedGem.Year <= 0 || cachedGem.AllEpisodes <= 0)
                    await TryEnrichItemDetailsFromCacheOnlyAsync(cachedGem).ConfigureAwait(false);

                if (!sequelGate.IsBlocked(cachedGem))
                {
                    TryClaimShown(cachedGem.Id);
                    onDailyGemReady?.Invoke(cachedGem);
                }
            }

            // 3. Emit Today's Pick & Picked For You as soon as personalized cache is ready (without waiting for Trending/Spotlight/Rising)
            await cachedPersTask.ConfigureAwait(false);
            if (ct.IsCancellationRequested)
                return;

            HomePersonalizedResult preloadedPersonalized = null;
            bool persStale = false;
            bool trendStale = false;
            bool spotStale = false;
            bool riseStale = false;
            bool emittedDailyPick = false;
            bool emittedPickedForYou = false;

            var cachedPers = cachedPersTask.Result;
            var persFresh = cachedPers?.Payload != null && (DateTime.UtcNow - cachedPers.FetchedUtc).TotalHours < DailyRailTtlHours;
            if (!persFresh && !forceRefresh)
            {
                var latestPers = await SafeRetrieveCacheAsync<HomePersonalizedResult>(personalizedLatestKey).ConfigureAwait(false);
                if (latestPers?.Payload != null && latestPers.Payload.ForYouItems?.Count > 0)
                {
                    cachedPers = latestPers;
                    persStale = true;
                }
            }
            if (cachedPers?.Payload != null && (persFresh || persStale))
            {
                FilterOutLibrary(cachedPers.Payload.ForYouItems, quickExcludeSet);
                sequelGate.Filter(cachedPers.Payload.ForYouItems);
                foreach (var r in cachedPers.Payload.AnchorRails)
                {
                    FilterOutLibrary(r.Items, quickExcludeSet);
                    sequelGate.Filter(r.Items);
                }

                if (cachedPers.Payload.ForYouItems.Count > 0)
                {
                    preloadedPersonalized = cachedPers.Payload;
                    if (persFresh)
                    {
                        var pick = TodayPickCache.Select(cachedPers.Payload.ForYouItems)
                                   ?? cachedPers.Payload.ForYouItems[0];
                        TryClaimShown(pick.Id);
                        emittedDailyPick = true;
                        await EmitDailyPickAsync(pick, onDailyMatchReady, ct).ConfigureAwait(false);
                    }

                    var forYouRailItems = DedupItems(cachedPers.Payload.ForYouItems, minCount: 6);
                    if (forYouRailItems.Count > 0)
                    {
                        ClearRailItemLabels(forYouRailItems);
                        emittedPickedForYou = true;
                        onRailReady?.Invoke(new HomeRail
                        {
                            Id = "foryou",
                            Title = "Picked For You",
                            Subtitle = null,
                            AccentHex = "#A855F7",
                            DisplayOrder = 1,
                            Items = forYouRailItems
                        });
                    }

                    int cachedAnchorOrder = 3;
                    foreach (var anchorRail in cachedPers.Payload.AnchorRails)
                    {
                        var items = DedupItems(anchorRail.Items, minCount: 4);
                        if (items.Count >= 3)
                        {
                            anchorRail.Items = items;
                            anchorRail.DisplayOrder = cachedAnchorOrder++;
                            onRailReady?.Invoke(anchorRail);
                        }
                    }
                }
            }

            HomeRail preloadedTrending = null;
            var cachedTrend = await cachedTrendTask.ConfigureAwait(false);
            if (cachedTrend?.Payload != null && !forceRefresh)
            {
                if ((DateTime.UtcNow - cachedTrend.FetchedUtc).TotalHours >= RailTtlHours)
                    trendStale = true;
                FilterOutLibrary(cachedTrend.Payload.Items, quickExcludeSet);
                sequelGate.Filter(cachedTrend.Payload.Items);
                if (cachedTrend.Payload.Items.Count > 0)
                {
                    preloadedTrending = cachedTrend.Payload;
                    preloadedTrending.Items = DedupItems(preloadedTrending.Items, minCount: 6);
                    if (preloadedTrending.Items.Count > 0)
                    {
                        preloadedTrending.DisplayOrder = 5;
                        onRailReady?.Invoke(preloadedTrending);
                    }
                }
            }

            HomeRail preloadedSpotlight = null;
            var cachedSpot = await cachedSpotTask.ConfigureAwait(false);
            var spotFresh = cachedSpot?.Payload != null && (DateTime.UtcNow - cachedSpot.FetchedUtc).TotalHours < DailyRailTtlHours;
            if (!spotFresh && !forceRefresh)
            {
                var latestSpot = await SafeRetrieveCacheAsync<HomeRail>(spotlightLatestKey).ConfigureAwait(false);
                if (latestSpot?.Payload?.Items?.Count > 0)
                {
                    cachedSpot = latestSpot;
                    spotStale = true;
                }
            }
            if (cachedSpot?.Payload != null && (spotFresh || spotStale))
            {
                FilterOutLibrary(cachedSpot.Payload.Items, quickExcludeSet);
                sequelGate.Filter(cachedSpot.Payload.Items);
                if (cachedSpot.Payload.Items.Count > 0)
                {
                    preloadedSpotlight = cachedSpot.Payload;
                    preloadedSpotlight.Items = DedupItems(preloadedSpotlight.Items, minCount: 6);
                    if (preloadedSpotlight.Items.Count > 0)
                    {
                        preloadedSpotlight.DisplayOrder = 6;
                        onRailReady?.Invoke(preloadedSpotlight);
                    }
                }
            }

            HomeRail preloadedRising = null;
            var cachedRise = await cachedRiseTask.ConfigureAwait(false);
            if (cachedRise?.Payload != null && !forceRefresh)
            {
                if ((DateTime.UtcNow - cachedRise.FetchedUtc).TotalHours >= RailTtlHours)
                    riseStale = true;
                FilterOutLibrary(cachedRise.Payload.Items, quickExcludeSet);
                sequelGate.Filter(cachedRise.Payload.Items);
                if (cachedRise.Payload.Items.Count > 0)
                {
                    preloadedRising = cachedRise.Payload;
                    preloadedRising.Items = DedupItems(preloadedRising.Items, minCount: 6);
                    if (preloadedRising.Items.Count > 0)
                    {
                        preloadedRising.DisplayOrder = 2;
                        onRailReady?.Invoke(preloadedRising);
                    }
                }
            }

            // 3. Ensure Daily Gem is enriched if still missing synopsis (before queueing lower-priority network calls)
            var gemNeedsNetwork = cachedGem == null ||
                                  string.IsNullOrWhiteSpace(cachedGem.Synopsis) ||
                                  cachedGem.Year <= 0 ||
                                  cachedGem.AllEpisodes <= 0;

            var gemTask = gemNeedsNetwork
                ? Task.Run(async () =>
                {
                    try
                    {
                        var gem = cachedGem ?? await DiscoveryGemQuery.GetAsync(quickExcludeSet, sequelGate).ConfigureAwait(false);
                        if (gem == null || ct.IsCancellationRequested)
                            return null;

                        var hadSynopsis = !string.IsNullOrWhiteSpace(gem.Synopsis);
                        if (!hadSynopsis || gem.Year <= 0 || gem.AllEpisodes <= 0)
                        {
                            await TryEnrichItemDetailsAsync(gem, ct).ConfigureAwait(false);
                            DiscoveryGemQuery.UpdateCachedGemMetadata(gem);
                        }

                        if (gem.PrequelIds == null && !ct.IsCancellationRequested)
                            await sequelGate.PrepareAsync(new[] { gem }, ct).ConfigureAwait(false);

                        // A gem that is a later season still has to pass the same prerequisite.
                        if (sequelGate.IsBlocked(gem))
                            return null;

                        TryClaimShown(gem.Id);
                        if (!ct.IsCancellationRequested && (cachedGem == null || !hadSynopsis))
                            onDailyGemReady?.Invoke(gem);
                        return gem;
                    }
                    catch
                    {
                        return cachedGem;
                    }
                }, ct)
                : Task.FromResult(cachedGem);

            // Fast exit if EVERYTHING needed is already cached & enriched
            var allRailsCached = preloadedPersonalized != null &&
                                 !persStale &&
                                 preloadedTrending != null &&
                                 preloadedSpotlight != null &&
                                 preloadedRising != null;

            if (allRailsCached && !forceRefresh)
            {
                // Still refresh the real airing badges silently without delaying initial render
                if (continueRail?.Items?.Count > 0)
                {
                    _ = Task.Run(async () =>
                    {
                        var airing = await TryGetLibraryAiringInfoAsync(animeLibrary, ct).ConfigureAwait(false);
                        if (airing.Count > 0 && !ct.IsCancellationRequested)
                        {
                            var updated = BuildContinueWatchingRail(animeLibrary, airing);
                            if (ContinueRailChanged(continueRail, updated))
                                onRailReady?.Invoke(updated);
                        }
                    }, ct);
                }

                await gemTask.ConfigureAwait(false);
                if ((persStale || trendStale || spotStale || riseStale) && !ct.IsCancellationRequested)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await BL.InitializationRoutines.AwaitPrimaryTabReadyAsync(2500).ConfigureAwait(false);
                            if (ct.IsCancellationRequested)
                                return;
                            var hasLib = animeLibrary != null && animeLibrary.Count > 0;
                            var prof = hasLib && (persStale || spotStale || riseStale)
                                ? await BuildOrLoadTasteProfileAsync(animeLibrary, mangaLibrary, false, ct).ConfigureAwait(false)
                                : null;
                            var excl = prof?.ExcludeIds != null ? new HashSet<int>(prof.ExcludeIds) : quickExcludeSet;
                            if (persStale && prof?.Anchors?.Count > 0 && !ct.IsCancellationRequested)
                            {
                                await BuildOrLoadPersonalizedRailsAsync(prof, excl, sequelGate, forYouReady =>
                                {
                                    if (ct.IsCancellationRequested || forYouReady == null || forYouReady.Count == 0)
                                        return;
                                    var pick = TodayPickCache.Select(forYouReady) ?? forYouReady[0];
                                    _ = EmitDailyPickAsync(pick, onDailyMatchReady, ct);
                                }, ct).ConfigureAwait(false);
                            }
                            if (trendStale && !ct.IsCancellationRequested)
                                await BuildOrLoadTrendingRailAsync(excl, sequelGate, true, ct).ConfigureAwait(false);
                            if (spotStale && prof != null && !ct.IsCancellationRequested)
                                await BuildOrLoadRotatingSpotlightRailAsync(prof, excl, sequelGate, ct).ConfigureAwait(false);
                            if (riseStale && prof != null && !ct.IsCancellationRequested)
                                await BuildOrLoadRisingGemsRailAsync(prof, excl, sequelGate, true, ct).ConfigureAwait(false);
                        }
                        catch { }
                    }, ct);
                }
                return;
            }

            // 4. Prioritize Taste Profile & Personalized picks if Today's Pick wasn't cached yet
            //    so TenraiClient's 300ms spacing isn't congested by lower rails first.
            UserTasteProfile profile = null;
            if (preloadedPersonalized == null || preloadedSpotlight == null || preloadedRising == null)
            {
                profile = await BuildOrLoadTasteProfileAsync(animeLibrary, mangaLibrary, forceRefresh, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return;
            }

            var excludeSet = profile?.ExcludeIds != null ? new HashSet<int>(profile.ExcludeIds) : quickExcludeSet;

            HomePersonalizedResult personalized = preloadedPersonalized;
            if (personalized == null)
            {
                if (profile != null && profile.Anchors.Count > 0)
                {
                    personalized = await BuildOrLoadPersonalizedRailsAsync(
                        profile,
                        excludeSet,
                        sequelGate,
                        forYouReady =>
                        {
                            if (ct.IsCancellationRequested || forYouReady == null || forYouReady.Count == 0)
                                return;
                            if (!emittedDailyPick)
                            {
                                emittedDailyPick = true;
                                var pick = TodayPickCache.Select(forYouReady) ?? forYouReady[0];
                                TryClaimShown(pick.Id);
                                _ = EmitDailyPickAsync(pick, onDailyMatchReady, ct);
                            }
                            if (!emittedPickedForYou)
                            {
                                var railItems = DedupItems(forYouReady, minCount: 6);
                                if (railItems.Count > 0)
                                {
                                    ClearRailItemLabels(railItems);
                                    emittedPickedForYou = true;
                                    onRailReady?.Invoke(new HomeRail
                                    {
                                        Id = "foryou",
                                        Title = "Picked For You",
                                        Subtitle = null,
                                        AccentHex = "#A855F7",
                                        DisplayOrder = 1,
                                        Items = railItems
                                    });
                                }
                            }
                        },
                        ct).ConfigureAwait(false);
                }
                else
                {
                    personalized = new HomePersonalizedResult();
                }

                if (ct.IsCancellationRequested)
                    return;

                int anchorOrder = 3;
                foreach (var anchorRail in personalized.AnchorRails)
                {
                    var items = DedupItems(anchorRail.Items, minCount: 4);
                    if (items.Count >= 3)
                    {
                        anchorRail.Items = items;
                        anchorRail.DisplayOrder = anchorOrder++;
                        onRailReady?.Invoke(anchorRail);
                    }
                }
            }

            // Wait for Daily Gem before crowding TenraiClient if gem wasn't cached yet
            await gemTask.ConfigureAwait(false);
            if (ct.IsCancellationRequested)
                return;

            // 5. Launch remaining non-cached rails + Airing Today in parallel
            var airingTask = continueRail?.Items?.Count > 0
                ? Task.Run(async () =>
                {
                    var airing = await TryGetLibraryAiringInfoAsync(animeLibrary, ct).ConfigureAwait(false);
                    if (airing.Count > 0 && !ct.IsCancellationRequested)
                    {
                        var updated = BuildContinueWatchingRail(animeLibrary, airing);
                        if (ContinueRailChanged(continueRail, updated))
                            onRailReady?.Invoke(updated);
                    }
                }, ct)
                : Task.CompletedTask;

            var trendingTask = preloadedTrending != null
                ? Task.FromResult(preloadedTrending)
                : BuildOrLoadTrendingRailAsync(excludeSet, sequelGate, forceRefresh, ct);

            var spotlightTask = preloadedSpotlight != null
                ? Task.FromResult(preloadedSpotlight)
                : BuildOrLoadRotatingSpotlightRailAsync(profile ?? new UserTasteProfile { ExcludeIds = excludeSet.ToList() }, excludeSet, sequelGate, ct);

            var risingTask = preloadedRising != null
                ? Task.FromResult(preloadedRising)
                : BuildOrLoadRisingGemsRailAsync(profile ?? new UserTasteProfile { ExcludeIds = excludeSet.ToList() }, excludeSet, sequelGate, forceRefresh, ct);

            if (preloadedTrending == null)
            {
                var trendingRail = await trendingTask.ConfigureAwait(false);
                if (!ct.IsCancellationRequested && trendingRail != null && trendingRail.Items.Count > 0)
                {
                    sequelGate.Filter(trendingRail.Items);

                    if (!emittedDailyPick)
                    {
                        emittedDailyPick = await TryEmitTrendingFallbackDailyPickAsync(
                            trendingRail.Items, sequelGate, TryClaimShown, onDailyMatchReady, ct).ConfigureAwait(false);
                    }

                    trendingRail.Items = DedupItems(trendingRail.Items, minCount: 6);
                    if (trendingRail.Items.Count > 0)
                    {
                        trendingRail.DisplayOrder = 5;
                        onRailReady?.Invoke(trendingRail);
                    }
                }
            }
            else if (!emittedDailyPick && preloadedTrending.Items.Count > 0 && !ct.IsCancellationRequested)
            {
                emittedDailyPick = await TryEmitTrendingFallbackDailyPickAsync(
                    preloadedTrending.Items, sequelGate, TryClaimShown, onDailyMatchReady, ct).ConfigureAwait(false);
            }

            if (preloadedSpotlight == null)
            {
                var spotlightRail = await spotlightTask.ConfigureAwait(false);
                if (!ct.IsCancellationRequested && spotlightRail != null && spotlightRail.Items.Count > 0)
                {
                    sequelGate.Filter(spotlightRail.Items);
                    spotlightRail.Items = DedupItems(spotlightRail.Items, minCount: 6);
                    if (spotlightRail.Items.Count > 0)
                    {
                        spotlightRail.DisplayOrder = 6;
                        onRailReady?.Invoke(spotlightRail);
                    }
                }
            }

            if (preloadedRising == null)
            {
                var risingRail = await risingTask.ConfigureAwait(false);
                if (!ct.IsCancellationRequested && risingRail != null && risingRail.Items.Count > 0)
                {
                    sequelGate.Filter(risingRail.Items);
                    risingRail.Items = DedupItems(risingRail.Items, minCount: 6);
                    if (risingRail.Items.Count > 0)
                    {
                        risingRail.DisplayOrder = 2;
                        onRailReady?.Invoke(risingRail);
                    }
                }
            }

            await airingTask.ConfigureAwait(false);
        }, ct);

        private static async Task<bool> TryEmitTrendingFallbackDailyPickAsync(
            List<DiscoveryItem> items,
            DiscoverySequelGate sequelGate,
            Func<int, bool> tryClaimShown,
            Action<DiscoveryItem> onDailyMatchReady,
            CancellationToken ct)
        {
            if (items == null || items.Count == 0 || ct.IsCancellationRequested)
                return false;

            var lockedId = TodayPickCache.GetLockedPickIdForToday();
            var ordered = lockedId > 0
                ? items.OrderByDescending(i => i.Id == lockedId).ToList()
                : items.ToList();

            foreach (var candidate in ordered)
            {
                await TryEnrichItemDetailsAsync(candidate, ct).ConfigureAwait(false);
                if (sequelGate.IsBlocked(candidate))
                {
                    items.Remove(candidate);
                    continue;
                }
                if (candidate.Id != lockedId && TodayPickCache.IsOnCooldown(candidate.Id))
                    continue;

                candidate.ReasonBadge = "TODAY'S TOP";
                tryClaimShown?.Invoke(candidate.Id);
                await EmitDailyPickAsync(candidate, onDailyMatchReady, ct).ConfigureAwait(false);
                return true;
            }

            return false;
        }

        private static async Task<HomeCacheEnvelope<T>> SafeRetrieveCacheAsync<T>(string cacheKey)
        {
            try
            {
                return await DataCache.RetrieveData<HomeCacheEnvelope<T>>(cacheKey, CacheFolder, 1).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }

        private static void ClearRailItemLabels(List<DiscoveryItem> items)
        {
            if (items == null)
                return;
            foreach (var item in items)
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }
        }

        private static List<DiscoveryItem> DeduplicateKeepFallback(
            List<DiscoveryItem> source,
            HashSet<int> shownIds,
            int minCount,
            bool markShown)
        {
            if (source == null || source.Count == 0)
                return new List<DiscoveryItem>();

            var unique = source.Where(i => !shownIds.Contains(i.Id)).ToList();
            var result = unique.Count >= minCount ? unique : new List<DiscoveryItem>(source);

            if (markShown)
            {
                foreach (var item in result)
                    shownIds.Add(item.Id);
            }
            return result;
        }

        public static async Task<UserTasteProfile> BuildOrLoadTasteProfileAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyList<AnimeItemAbstraction> mangaLibrary,
            bool forceRefresh,
            CancellationToken ct)
        {
            var tag = CurrentCacheTag();
            var cacheKey = $"taste_profile_{tag}";

            var seenAnimeIds = new List<int>();
            var plannedAnimeIds = new List<int>();
            var seenSet = new HashSet<int>();

            if (animeLibrary != null)
            {
                foreach (var a in animeLibrary)
                {
                    if (a == null || a.MalId <= 0 || !seenSet.Add(a.MalId))
                        continue;

                    if (a.EntryData is AnimeLibraryItemData d && d.MyStatus == AnimeStatus.PlanToWatch)
                        plannedAnimeIds.Add(a.MalId);
                    else
                        seenAnimeIds.Add(a.MalId);
                }
            }

            var orderedExcludeIds = new List<int>(seenAnimeIds.Count + plannedAnimeIds.Count);
            orderedExcludeIds.AddRange(seenAnimeIds);
            orderedExcludeIds.AddRange(plannedAnimeIds);
            var excludeFingerprint = ComputeIdFingerprint(seenSet);

            if (!forceRefresh)
            {
                try
                {
                    var cached = await DataCache.RetrieveData<HomeCacheEnvelope<UserTasteProfile>>(cacheKey, CacheFolder, 1);
                    if (cached?.Payload != null &&
                        (DateTime.UtcNow - cached.FetchedUtc).TotalHours < ProfileTtlHours &&
                        cached.Payload.ExcludeIds?.Count == orderedExcludeIds.Count &&
                        cached.Payload.ExcludeFingerprint == excludeFingerprint)
                    {
                        return cached.Payload;
                    }
                }
                catch { }
            }

            var profile = new UserTasteProfile
            {
                GeneratedUtc = DateTime.UtcNow,
                UserKey = tag,
                HasLibrary = animeLibrary != null && animeLibrary.Count > 0,
                ExcludeFingerprint = excludeFingerprint,
                ExcludeIds = orderedExcludeIds
            };

            if (!profile.HasLibrary)
                return profile;

            var scoredSamples = new List<(int MalId, string Title, int Score, double TasteWeight, double AnchorWeight, DateTime LastWatched)>();

            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;

                if (d.MyStatus == AnimeStatus.PlanToWatch)
                    continue;

                if (d.MyStatus == AnimeStatus.Dropped || (d.MyScore > 0 && d.MyScore <= 5))
                {
                    double negWeight = d.MyScore > 0 && d.MyScore <= 4 ? -2.5 : -1.5;
                    scoredSamples.Add((d.MalId, d.Title ?? abs.Title, (int)d.MyScore, negWeight, 0, d.LastWatched));
                    continue;
                }

                double tasteWeight = 0;
                double anchorWeight = 0;

                if (d.MyScore >= 9)
                {
                    tasteWeight = 3.0;
                    anchorWeight = d.MyScore * 3.2;
                }
                else if (d.MyScore >= 8)
                {
                    tasteWeight = 2.2;
                    anchorWeight = d.MyScore * 2.8;
                }
                else if (d.MyScore >= 6)
                {
                    tasteWeight = 0.8;
                    anchorWeight = d.MyScore * 1.6;
                }
                else if (d.IsRewatching || d.MyStatus == AnimeStatus.Completed)
                {
                    tasteWeight = 1.6;
                    anchorWeight = 20;
                }
                else if (d.MyStatus == AnimeStatus.Watching && d.MyEpisodes >= 2)
                {
                    tasteWeight = 1.1;
                    // A show barely started says very little about taste, so the anchor weight
                    // grows with how much of it was actually seen instead of a flat 15.
                    var progress = d.AllEpisodes > 0
                        ? Math.Min(1.0, (double)d.MyEpisodes / d.AllEpisodes)
                        : 0.35;
                    anchorWeight = 9 + (6 * progress);
                }

                if (anchorWeight > 0 &&
                    d.LastWatched >= MinValidLastWatchedUtc &&
                    d.LastWatched > DateTime.UtcNow.AddDays(-60) &&
                    (d.MyStatus != AnimeStatus.Watching ||
                     d.AllEpisodes <= 0 ||
                     d.MyEpisodes >= Math.Max(4, d.AllEpisodes * 0.25)))
                    anchorWeight += 4;

                if (tasteWeight != 0 || anchorWeight > 0)
                    scoredSamples.Add((d.MalId, d.Title ?? abs.Title, (int)d.MyScore, tasteWeight, anchorWeight, d.LastWatched));
            }

            var byFranchise = new Dictionary<string, RecommendationAnchor>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in scoredSamples.Where(x => x.AnchorWeight > 0))
            {
                var key = GetFranchiseKey(s.Title);
                if (string.IsNullOrEmpty(key))
                    key = s.MalId.ToString(CultureInfo.InvariantCulture);
                if (!byFranchise.TryGetValue(key, out var existing) || s.AnchorWeight > existing.Weight)
                {
                    byFranchise[key] = new RecommendationAnchor
                    {
                        MalId = s.MalId,
                        Title = s.Title,
                        Score = s.Score,
                        Weight = (int)Math.Round(s.AnchorWeight)
                    };
                }
            }
            profile.Anchors = byFranchise.Values
                .OrderByDescending(a => a.Weight)
                .Take(24)
                .ToList();

            var sampleSet = scoredSamples
                .Where(x => x.TasteWeight > 0)
                .OrderByDescending(x => x.TasteWeight)
                .ThenByDescending(x => x.LastWatched)
                .Take(24)
                .Concat(scoredSamples
                    .Where(x => x.TasteWeight < 0)
                    .OrderBy(x => x.TasteWeight)
                    .Take(15))
                .ToList();

            var detailsById = new Dictionary<int, AnimeGeneralDetailsData>();
            var studioIdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var missingIds = new List<int>();

            var cacheReads = sampleSet.Select(async sample =>
            {
                try
                {
                    var cached = await DataCache.RetrieveAnimeSearchResultsData(sample.MalId.ToString(CultureInfo.InvariantCulture), true).ConfigureAwait(false);
                    return (sample.MalId, cached);
                }
                catch
                {
                    return (sample.MalId, (AnimeGeneralDetailsData)null);
                }
            }).ToList();

            foreach (var (malId, cached) in await Task.WhenAll(cacheReads).ConfigureAwait(false))
            {
                if (cached != null && ((cached.Genres?.Count ?? 0) > 0 || (cached.Studios?.Count ?? 0) > 0))
                    detailsById[malId] = cached;
                else
                    missingIds.Add(malId);
            }

            for (int i = 0; i < missingIds.Count && !ct.IsCancellationRequested; i += 25)
            {
                var chunk = missingIds.Skip(i).Take(25).ToList();
                var fetched = await BatchFetchFullDetailsAsync(chunk, studioIdMap);
                foreach (var kv in fetched)
                    detailsById[kv.Key] = kv.Value;
            }

            var genrePosCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var genreNegCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var studioPosCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var sample in sampleSet)
            {
                if (!detailsById.TryGetValue(sample.MalId, out var details) || details == null)
                    continue;

                if (details.Genres != null && details.Genres.Count > 0)
                {
                    if (sample.TasteWeight > 0 && !profile.AnchorPrimaryGenres.ContainsKey(sample.MalId))
                        profile.AnchorPrimaryGenres[sample.MalId] = details.Genres[0];

                    foreach (var g in details.Genres)
                    {
                        if (string.IsNullOrWhiteSpace(g))
                            continue;
                        profile.GenreWeights[g] = (profile.GenreWeights.TryGetValue(g, out var cur) ? cur : 0) + sample.TasteWeight;
                        if (sample.TasteWeight > 0)
                            genrePosCounts[g] = (genrePosCounts.TryGetValue(g, out var pc) ? pc : 0) + 1;
                        else
                            genreNegCounts[g] = (genreNegCounts.TryGetValue(g, out var nc) ? nc : 0) + 1;
                    }
                }

                if (details.Themes != null)
                {
                    foreach (var t in details.Themes)
                    {
                        if (string.IsNullOrWhiteSpace(t))
                            continue;
                        profile.ThemeWeights[t] = (profile.ThemeWeights.TryGetValue(t, out var cur) ? cur : 0) + sample.TasteWeight;
                    }
                }

                if (details.Studios != null)
                {
                    foreach (var st in details.Studios)
                    {
                        if (string.IsNullOrWhiteSpace(st))
                            continue;
                        profile.StudioWeights[st] = (profile.StudioWeights.TryGetValue(st, out var cur) ? cur : 0) + sample.TasteWeight;
                        if (sample.TasteWeight > 0)
                            studioPosCounts[st] = (studioPosCounts.TryGetValue(st, out var spc) ? spc : 0) + 1;
                    }
                }
            }

            foreach (var kv in studioIdMap)
                profile.StudioIds[kv.Key] = kv.Value;

            foreach (var kv in profile.GenreWeights.OrderByDescending(k => k.Value))
            {
                if (!GenreLookup.TryGetValue(kv.Key.Trim(), out var enumVal))
                    continue;
                if (!ContentFilter.AllowsGenre(enumVal))
                    continue;

                var pos = genrePosCounts.TryGetValue(kv.Key, out var pc) ? pc : 0;
                var neg = genreNegCounts.TryGetValue(kv.Key, out var nc) ? nc : 0;

                if (kv.Value > 1.5 && profile.TopGenres.Count < 4)
                {
                    profile.TopGenres.Add(new GenreAffinityEntry
                    {
                        GenreId = (int)enumVal,
                        Name = kv.Key,
                        Weight = kv.Value,
                        PositiveHits = pos,
                        NegativeHits = neg
                    });
                }
                else if (kv.Value <= -2.5 && neg >= 2 && pos <= 1 && profile.AvoidGenreIds.Count < 4)
                {
                    profile.AvoidGenreIds.Add((int)enumVal);
                }
            }

            foreach (var kv in profile.StudioWeights.Where(k => k.Value >= 2.0).OrderByDescending(k => k.Value))
            {
                profile.StudioIds.TryGetValue(kv.Key, out var studioId);
                if (studioId <= 0)
                    continue;

                profile.TopStudios.Add(new StudioAffinityEntry
                {
                    StudioId = studioId,
                    Name = kv.Key,
                    Weight = kv.Value,
                    PositiveHits = studioPosCounts.TryGetValue(kv.Key, out var spc) ? spc : 0
                });

                if (profile.TopStudios.Count >= 6)
                    break;
            }

            profile.TopStudio = profile.StudioWeights
                .Where(k => k.Value >= 4.0)
                .OrderByDescending(k => k.Value)
                .Select(k => k.Key)
                .FirstOrDefault();

            try
            {
                await DataCache.SaveData(new HomeCacheEnvelope<UserTasteProfile>
                {
                    FetchedUtc = DateTime.UtcNow,
                    Payload = profile
                }, cacheKey, CacheFolder);
            }
            catch { }

            return profile;
        }

        private static async Task<HomePersonalizedResult> BuildOrLoadPersonalizedRailsAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            Action<List<DiscoveryItem>> onForYouReady,
            CancellationToken ct)
        {
            var tag = CurrentCacheTag();
            var dayKey = CurrentDayKey();
            var cacheKey = $"personalized_{dayKey}_{tag}";
            sequelGate ??= DiscoverySequelGate.Empty;

            // Daily-locked picks stay unchanged across manual pull-to-refresh and roll over once at 0:00 local time
            try
            {
                var cached = await DataCache.RetrieveData<HomeCacheEnvelope<HomePersonalizedResult>>(cacheKey, CacheFolder, 1);
                if (cached?.Payload != null && (DateTime.UtcNow - cached.FetchedUtc).TotalHours < DailyRailTtlHours)
                {
                    FilterOutLibrary(cached.Payload.ForYouItems, excludeIds);
                    sequelGate.Filter(cached.Payload.ForYouItems);
                    foreach (var r in cached.Payload.AnchorRails)
                    {
                        FilterOutLibrary(r.Items, excludeIds);
                        sequelGate.Filter(r.Items);
                    }
                    onForYouReady?.Invoke(cached.Payload.ForYouItems);
                    return cached.Payload;
                }
            }
            catch { }

            var res = new HomePersonalizedResult();
            var anchors = profile.Anchors ?? new List<RecommendationAnchor>();
            if (anchors.Count == 0)
                return res;

            var dayRng = new Random(ComputeDailySeed(tag));

            // Pick 5 anchors across distinct primary genres so Picked For You isn't locked onto 1-2 genres
            var chosenAnchors = SelectDiverseDailyAnchors(anchors, profile.AnchorPrimaryGenres, dayRng, count: 5);

            var perAnchorPools = new Dictionary<int, (RecommendationAnchor Anchor, List<(DiscoveryItem Item, int Votes)> Pool)>();
            var merged = new Dictionary<int, (DiscoveryItem Item, double RawScore, List<RecommendationAnchor> HitAnchors)>();

            // Query all 5 anchors concurrently (TenraiClient spaces departures automatically)
            var anchorTasks = chosenAnchors.Select(async anchor =>
            {
                if (ct.IsCancellationRequested)
                    return (Anchor: anchor, Recs: (Dictionary<int, (DiscoveryItem Item, int Votes)>)null);
                var recs = await ReadAnchorRecommendationsAsync(anchor.MalId);
                return (Anchor: anchor, Recs: recs);
            }).ToList();

            var anchorResults = await Task.WhenAll(anchorTasks);
            foreach (var result in anchorResults)
            {
                var anchor = result.Anchor;
                var recs = result.Recs;
                if (recs == null || recs.Count == 0)
                    continue;

                var list = new List<(DiscoveryItem Item, int Votes)>();
                foreach (var pair in recs)
                {
                    var item = pair.Value.Item;
                    var votes = Math.Max(1, pair.Value.Votes);
                    if (excludeIds.Contains(item.Id) || string.IsNullOrEmpty(item.ImgUrl) || string.IsNullOrEmpty(item.Title))
                        continue;
                    if (IsNonWatchableCandidate(item))
                        continue;
                    // Cheap title pass first: it keeps obvious later seasons out of the candidate
                    // pool before the batch enrichment spends a slot on them. Relations refine it
                    // once the full payload arrives.
                    if (sequelGate.IsBlocked(item))
                        continue;

                    list.Add((item, votes));
                    var contrib = Math.Log10(votes + 1.0) * (anchor.Weight / 10.0) * 6.0;
                    if (merged.TryGetValue(item.Id, out var existing))
                    {
                        if (!existing.HitAnchors.Any(a => a.MalId == anchor.MalId))
                            existing.HitAnchors.Add(anchor);
                        merged[item.Id] = (existing.Item, existing.RawScore + contrib, existing.HitAnchors);
                    }
                    else
                    {
                        merged[item.Id] = (item, contrib, new List<RecommendationAnchor> { anchor });
                    }
                }

                perAnchorPools[anchor.MalId] = (anchor, list.OrderByDescending(x => x.Votes).ToList());
            }

            if (merged.Count == 0)
                return res;

            // Take top 25 so enrichment finishes in ONE single batch request instead of 2
            var candidatePool = merged.Values
                .OrderByDescending(x => x.HitAnchors.Count)
                .ThenByDescending(x => x.RawScore)
                .Take(25)
                .ToList();

            var enrichMap = await BatchFetchFullDetailsAsync(candidatePool.Select(c => c.Item.Id).ToList(), null);

            var anchorFranchiseKeys = new HashSet<string>(
                chosenAnchors.Select(a => GetFranchiseKey(a.Title)).Where(k => !string.IsNullOrEmpty(k)),
                StringComparer.OrdinalIgnoreCase);

            var scored = new List<(DiscoveryItem Item, double FinalScore)>();
            foreach (var entry in candidatePool)
            {
                var item = entry.Item;
                var fKey = GetFranchiseKey(item.Title);
                if (!string.IsNullOrEmpty(fKey) && anchorFranchiseKeys.Contains(fKey))
                    continue;

                if (enrichMap.TryGetValue(item.Id, out var full) && full != null)
                    MergeFullMetadata(item, full);

                if (IsNonWatchableCandidate(item))
                    continue;

                // Now that the full payload may have supplied PrequelIds, check the exact
                // predecessor rather than only the title marker.
                if (sequelGate.IsBlocked(item))
                    continue;

                double score = entry.RawScore;
                if (entry.HitAnchors.Count > 1)
                    score += (entry.HitAnchors.Count - 1) * 14.0;
                if (item.Score > 0)
                    score += item.Score * 2.2;

                var (affinity, _) = ComputeProfileAffinity(profile, item, enrichMap.TryGetValue(item.Id, out var f2) ? f2 : null);
                score += affinity;

                if (affinity <= -4.5 && entry.HitAnchors.Count == 1)
                    continue;

                item.ReasonBadge = null;
                item.Subtitle = null;

                scored.Add((item, score));
            }

            // Two-pass diversity selection: cap any single primary genre at 5 items in Picked For You
            const int maxPerPrimaryGenre = 5;
            var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var seenFranchises = new HashSet<string>(anchorFranchiseKeys, StringComparer.OrdinalIgnoreCase);
            var addedIds = new HashSet<int>();
            var ranked = scored.OrderByDescending(x => x.FinalScore).ToList();

            foreach (var pair in ranked)
            {
                var fk = GetFranchiseKey(pair.Item.Title);
                if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                    continue;

                var primaryGenre = pair.Item.Genres?.FirstOrDefault();
                if (!string.IsNullOrEmpty(primaryGenre) &&
                    genreCounts.TryGetValue(primaryGenre, out var cnt) && cnt >= maxPerPrimaryGenre)
                    continue;

                if (!string.IsNullOrEmpty(fk))
                    seenFranchises.Add(fk);
                if (!string.IsNullOrEmpty(primaryGenre))
                    genreCounts[primaryGenre] = (genreCounts.TryGetValue(primaryGenre, out var cur) ? cur : 0) + 1;

                res.ForYouItems.Add(pair.Item);
                addedIds.Add(pair.Item.Id);
                if (res.ForYouItems.Count >= 20)
                    break;
            }

            if (res.ForYouItems.Count < 16)
            {
                foreach (var pair in ranked)
                {
                    if (addedIds.Contains(pair.Item.Id))
                        continue;
                    var fk = GetFranchiseKey(pair.Item.Title);
                    if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                        continue;
                    if (!string.IsNullOrEmpty(fk))
                        seenFranchises.Add(fk);

                    res.ForYouItems.Add(pair.Item);
                    addedIds.Add(pair.Item.Id);
                    if (res.ForYouItems.Count >= 20)
                        break;
                }
            }

            // Publish Today's Pick & Picked For You immediately without waiting for anchor rail details
            onForYouReady?.Invoke(res.ForYouItems);

            // Build up to 2 dedicated "Because you liked <Show>" rails, rotating daily across anchors
            var heroUsedIds = new HashSet<int>(res.ForYouItems.Take(5).Select(x => x.Id));
            var anchorRailCandidates = chosenAnchors.OrderBy(_ => dayRng.Next()).ToList();
            var usedAnchorGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int anchorRailsAdded = 0;

            // Prefer anchors from different genres between Rail 1 and Rail 2
            for (int pass = 0; pass < 2 && anchorRailsAdded < 2; pass++)
            {
                foreach (var anchor in anchorRailCandidates)
                {
                    if (anchorRailsAdded >= 2)
                        break;
                    if (res.AnchorRails.Any(r => r.Id == $"anchor_{anchor.MalId}"))
                        continue;
                    if (!perAnchorPools.TryGetValue(anchor.MalId, out var ap) || ap.Pool.Count < 3)
                        continue;

                    // The first candidates may not have been part of the 25 enriched for Picked
                    // For You. Fetch their relations before the rail is built so the gate can
                    // judge the exact prequel instead of only the title marker.
                    if (!ct.IsCancellationRequested)
                        await sequelGate.PrepareAsync(
                            ap.Pool.Take(24).Select(x => x.Item).ToList(), ct);

                    var anchorGenre = profile.AnchorPrimaryGenres != null &&
                                      profile.AnchorPrimaryGenres.TryGetValue(anchor.MalId, out var ag)
                        ? ag
                        : null;
                    if (pass == 0 && !string.IsNullOrEmpty(anchorGenre) && usedAnchorGenres.Contains(anchorGenre))
                        continue;

                    var railItems = new List<DiscoveryItem>();
                    var missingRailIds = new List<int>();

                    foreach (var cand in ap.Pool)
                    {
                        if (heroUsedIds.Contains(cand.Item.Id) && railItems.Count < 3)
                            continue;
                        if (sequelGate.IsBlocked(cand.Item))
                            continue;
                        var fk = GetFranchiseKey(cand.Item.Title);
                        // One shared franchise set across Picked For You and every anchor rail, so a
                        // franchise can never reappear in a later rail just because the rail reset
                        // its own local set.
                        if (!string.IsNullOrEmpty(fk) && seenFranchises.Contains(fk))
                            continue;
                        if (!string.IsNullOrEmpty(fk))
                            seenFranchises.Add(fk);

                        var clone = CloneItem(cand.Item);
                        if (enrichMap.TryGetValue(clone.Id, out var full) && full != null)
                            MergeFullMetadata(clone, full);
                        else
                            missingRailIds.Add(clone.Id);

                        clone.ReasonBadge = null;
                        clone.Subtitle = null;
                        railItems.Add(clone);
                        if (railItems.Count >= 18)
                            break;
                    }

                    if (missingRailIds.Count > 0 && !ct.IsCancellationRequested)
                    {
                        var extra = await BatchFetchFullDetailsAsync(missingRailIds.Take(20).ToList(), null);
                        foreach (var ri in railItems)
                        {
                            if (extra.TryGetValue(ri.Id, out var f) && f != null)
                                MergeFullMetadata(ri, f);
                        }
                    }

                    // A relation that only arrived with the second batch can still turn an
                    // accepted candidate into a blocked sequel.
                    sequelGate.Filter(railItems);

                    if (railItems.Count >= 3)
                    {
                        if (!string.IsNullOrEmpty(anchorGenre))
                            usedAnchorGenres.Add(anchorGenre);
                        res.AnchorRails.Add(new HomeRail
                        {
                            Id = $"anchor_{anchor.MalId}",
                            Title = $"Because you liked {anchor.Title}",
                            Subtitle = null,
                            AccentHex = anchorRailsAdded == 0 ? "#EC4899" : "#06B6D4",
                            Items = railItems
                        });
                        anchorRailsAdded++;
                    }
                }
            }

            try
            {
                var envelope = new HomeCacheEnvelope<HomePersonalizedResult>
                {
                    FetchedUtc = DateTime.UtcNow,
                    Payload = res
                };
                await DataCache.SaveData(envelope, cacheKey, CacheFolder);
                await DataCache.SaveData(envelope, $"personalized_latest_{tag}", CacheFolder);
            }
            catch { }

            return res;
        }

        private static List<RecommendationAnchor> SelectDiverseDailyAnchors(
            List<RecommendationAnchor> anchors,
            Dictionary<int, string> primaryGenres,
            Random dayRng,
            int count)
        {
            // Weighted daily shuffle of the whole anchor set. A hard "weight >= maxWeight - 4"
            // tier kept locking the rail onto the same two or three heavy hitters every day;
            // weighting instead lets lower anchors rotate in without turning the rail random.
            var orderedPool = WeightedShuffle(anchors, dayRng);

            var chosen = new List<RecommendationAnchor>();
            var chosenIds = new HashSet<int>();
            var usedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // First pass: one anchor per primary genre, so the two "Because you liked" rails
            // and Picked For You are not all about the same genre.
            foreach (var a in orderedPool)
            {
                if (chosen.Count >= count)
                    break;
                var genre = primaryGenres != null && primaryGenres.TryGetValue(a.MalId, out var g) ? g : null;
                if (!string.IsNullOrEmpty(genre) && usedGenres.Contains(genre))
                    continue;
                chosen.Add(a);
                chosenIds.Add(a.MalId);
                if (!string.IsNullOrEmpty(genre))
                    usedGenres.Add(genre);
            }

            // Second pass: fill the remaining slots without the genre constraint.
            foreach (var a in orderedPool)
            {
                if (chosen.Count >= count)
                    break;
                if (chosenIds.Add(a.MalId))
                    chosen.Add(a);
            }

            return chosen;
        }

        /// <summary>
        ///     Efraimidis–Spirakis weighted shuffle: every anchor can be drawn, heavier ones
        ///     more often, and the same daily seed produces the same order for the whole day.
        /// </summary>
        private static List<RecommendationAnchor> WeightedShuffle(List<RecommendationAnchor> anchors, Random rng)
        {
            if (anchors == null || anchors.Count == 0)
                return new List<RecommendationAnchor>();

            var minWeight = anchors.Min(a => a.Weight);
            var offset = minWeight <= 0 ? 1.0 - minWeight : 1.0;

            return anchors
                .Select(a =>
                {
                    var weight = Math.Max(0.6, a.Weight + offset);
                    var key = Math.Pow(rng.NextDouble(), 1.0 / weight);
                    return (Anchor: a, Key: key);
                })
                .OrderByDescending(x => x.Key)
                .Select(x => x.Anchor)
                .ToList();
        }

        private static string BuildAnchorCardSubtitle(DiscoveryItem item, int votes)
        {
            if (item.Genres != null && item.Genres.Count > 0)
            {
                return item.Score > 0
                    ? $"{item.Genres[0]} · {item.Score:0.0}"
                    : string.Join(" · ", item.Genres.Take(2));
            }
            if (item.Score > 0)
                return $"{item.Score:0.0}{(item.Year > 0 ? " · " + item.Year : "")}";
            return votes > 0 ? $"{votes} community picks" : "Recommended";
        }

        private static async Task<HomeRail> BuildOrLoadTrendingRailAsync(
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            bool forceRefresh,
            CancellationToken ct)
        {
            sequelGate ??= DiscoverySequelGate.Empty;
            var tag = CurrentCacheTag();
            var cacheKey = $"rail_trending_{tag}";
            if (!forceRefresh)
            {
                try
                {
                    var cached = await DataCache.RetrieveData<HomeCacheEnvelope<HomeRail>>(cacheKey, CacheFolder, 1);
                    if (cached?.Payload != null && (DateTime.UtcNow - cached.FetchedUtc).TotalHours < RailTtlHours)
                    {
                        FilterOutLibrary(cached.Payload.Items, excludeIds);
                        if (cached.Payload.Items.Count > 0)
                            return cached.Payload;
                    }
                }
                catch { }
            }

            var rawItems = await DiscoveryTrendingQuery.GetAsync(25);
            var filtered = new List<DiscoveryItem>();
            if (!ct.IsCancellationRequested && rawItems.Count > 0)
            {
                foreach (var item in rawItems)
                {
                    if (excludeIds.Contains(item.Id))
                        continue;
                    item.ReasonBadge = null;
                    item.Subtitle = null;
                    filtered.Add(item);
                }

                await sequelGate.PrepareAsync(filtered, ct).ConfigureAwait(false);
                sequelGate.Filter(filtered);
                if (filtered.Count > 20)
                    filtered = filtered.Take(20).ToList();
            }

            var rail = new HomeRail
            {
                Id = "trending",
                Title = "Trending This Week",
                Subtitle = null,
                AccentHex = "#F59E0B",
                Items = filtered
            };

            if (filtered.Count > 0)
            {
                try
                {
                    await DataCache.SaveData(new HomeCacheEnvelope<HomeRail> { FetchedUtc = DateTime.UtcNow, Payload = rail }, cacheKey, CacheFolder);
                }
                catch { }
            }
            return rail;
        }

        /// <summary>
        ///     Rotates once daily at 0:00 local time across 4 discovery lenses so this rail never locks
        ///     forever onto a single genre or a single studio:
        ///     0: Secondary Favorite Genre (skips TopGenres[0] so it doesn't duplicate Picked For You)
        ///     1: Rotating Liked Studio (cycles through TopStudios, never locked onto #1 studio)
        ///     2: New This Season (untracked seasonal standouts)
        ///     3: Short Series / Movies spotlight.
        /// </summary>
        private static async Task<HomeRail> BuildOrLoadRotatingSpotlightRailAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            CancellationToken ct)
        {
            sequelGate ??= DiscoverySequelGate.Empty;
            var tag = CurrentCacheTag();
            var dayKey = CurrentDayKey();
            var cacheKey = $"rail_spotlight_{dayKey}_{tag}";
            // Daily-locked spotlight stays consistent across pull-to-refresh and rolls over at 0:00 local time
            try
            {
                var cached = await DataCache.RetrieveData<HomeCacheEnvelope<HomeRail>>(cacheKey, CacheFolder, 1);
                if (cached?.Payload != null && (DateTime.UtcNow - cached.FetchedUtc).TotalHours < DailyRailTtlHours)
                {
                    FilterOutLibrary(cached.Payload.Items, excludeIds);
                    if (cached.Payload.Items.Count > 0)
                        return cached.Payload;
                }
            }
            catch { }

            var cycleIndex = Math.Abs(ComputeDailySeed(tag));
            HomeRail rail = null;

            for (int attempt = 0; attempt < 4 && !ct.IsCancellationRequested; attempt++)
            {
                var mode = (cycleIndex + attempt) % 4;
                rail = mode switch
                {
                    0 => await TryBuildSecondaryGenreRailAsync(profile, excludeIds, cycleIndex, ct),
                    1 => await TryBuildStudioSpotlightRailAsync(profile, excludeIds, cycleIndex, ct),
                    2 => await TryBuildSeasonSpotlightRailAsync(excludeIds, ct),
                    _ => await TryBuildFormatSpotlightRailAsync(profile, excludeIds, cycleIndex, ct)
                };

                if (rail?.Items != null && rail.Items.Count > 0)
                {
                    await sequelGate.PrepareAsync(rail.Items, ct).ConfigureAwait(false);
                    sequelGate.Filter(rail.Items);
                }

                if (rail != null && rail.Items.Count >= 4)
                    break;
            }

            if (rail != null && rail.Items.Count > 0)
            {
                try
                {
                    var envelope = new HomeCacheEnvelope<HomeRail> { FetchedUtc = DateTime.UtcNow, Payload = rail };
                    await DataCache.SaveData(envelope, cacheKey, CacheFolder);
                    await DataCache.SaveData(envelope, $"rail_spotlight_latest_{tag}", CacheFolder);
                }
                catch { }
            }
            return rail;
        }

        private static async Task<HomeRail> TryBuildSecondaryGenreRailAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            int cycleIndex,
            CancellationToken ct)
        {
            var secondaryGenres = profile.TopGenres != null && profile.TopGenres.Count > 1
                ? profile.TopGenres.Skip(1).ToList()
                : (profile.TopGenres ?? new List<GenreAffinityEntry>());

            GenreAffinityEntry picked = secondaryGenres.Count > 0
                ? secondaryGenres[cycleIndex % secondaryGenres.Count]
                : null;

            var genreId = picked?.GenreId ?? (int)AnimeGenreSearch.SciFi;
            var genreName = picked?.Name ?? "Sci-Fi";

            var queryParts = new List<string>
            {
                $"anime?genres={genreId}",
                "min_score=7.4",
                "min_scored_by=8000",
                "order_by=score",
                "sort=desc",
                "limit=25"
            };
            AppendExcludeParams(queryParts, profile, genreId);
            AppendCatalogExclusions(queryParts);

            var items = await FetchCatalogItemsAsync(string.Join("&", queryParts), excludeIds, item =>
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }, maxItems: 20, ct);

            return new HomeRail
            {
                Id = "spotlight",
                Title = picked != null ? $"Top {genreName} You Haven't Seen" : "Critically Acclaimed Sci-Fi",
                Subtitle = null,
                AccentHex = "#10B981",
                Items = items
            };
        }

        private static async Task<HomeRail> TryBuildStudioSpotlightRailAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            int cycleIndex,
            CancellationToken ct)
        {
            if (profile.TopStudios == null || profile.TopStudios.Count == 0)
                return null;

            // Rotate across ALL positive studios (e.g. Bones, Madhouse, Kyoto Animation, MAPPA...), never locked on #1
            var studio = profile.TopStudios[cycleIndex % profile.TopStudios.Count];
            if (studio.StudioId <= 0)
                return null;

            var queryParts = new List<string>
            {
                $"anime?producers={studio.StudioId}",
                "min_score=7.3",
                "min_scored_by=5000",
                "order_by=score",
                "sort=desc",
                "limit=25"
            };
            AppendExcludeParams(queryParts, profile, skipGenreId: null);
            AppendCatalogExclusions(queryParts);

            var items = await FetchCatalogItemsAsync(string.Join("&", queryParts), excludeIds, item =>
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }, maxItems: 20, ct);

            return new HomeRail
            {
                Id = "spotlight",
                Title = $"Studio Spotlight: {studio.Name}",
                Subtitle = null,
                AccentHex = "#10B981",
                Items = items
            };
        }

        private static async Task<HomeRail> TryBuildSeasonSpotlightRailAsync(
            HashSet<int> excludeIds,
            CancellationToken ct)
        {
            var queryParts = new List<string>
            {
                "order_by=score",
                "sort=desc",
                "limit=25"
            };
            AppendCatalogExclusions(queryParts);

            var items = await FetchCatalogItemsAsync(
                "seasons/now?" + string.Join("&", queryParts),
                excludeIds,
                item =>
                {
                    item.ReasonBadge = null;
                    item.Subtitle = null;
                },
                maxItems: 20,
                ct);

            return new HomeRail
            {
                Id = "spotlight",
                Title = "New This Season",
                Subtitle = null,
                AccentHex = "#10B981",
                Items = items
            };
        }

        private static async Task<HomeRail> TryBuildFormatSpotlightRailAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            int cycleIndex,
            CancellationToken ct)
        {
            bool movies = (cycleIndex / 4) % 2 == 1;
            var queryParts = new List<string>
            {
                movies ? "anime?type=movie" : "anime?type=tv",
                movies ? "min_score=7.8" : "min_score=7.7",
                "min_scored_by=6000",
                "order_by=score",
                "sort=desc",
                movies ? "limit=25" : "limit=40"
            };
            AppendExcludeParams(queryParts, profile, skipGenreId: null);
            AppendCatalogExclusions(queryParts);

            var fetched = await FetchCatalogItemsAsync(string.Join("&", queryParts), excludeIds, item =>
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }, maxItems: 40, ct);

            var items = movies
                ? fetched.Take(20).ToList()
                : fetched.Where(i => i.AllEpisodes is > 0 and <= 13).Take(20).ToList();

            return new HomeRail
            {
                Id = "spotlight",
                Title = movies ? "Acclaimed Anime Movies" : "Short Series to Binge (≤ 13 eps)",
                Subtitle = null,
                AccentHex = "#10B981",
                Items = items
            };
        }

        private static async Task<HomeRail> BuildOrLoadRisingGemsRailAsync(
            UserTasteProfile profile,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            bool forceRefresh,
            CancellationToken ct)
        {
            sequelGate ??= DiscoverySequelGate.Empty;
            var tag = CurrentCacheTag();
            var cacheKey = $"rail_rising_{tag}";
            if (!forceRefresh)
            {
                try
                {
                    var cached = await DataCache.RetrieveData<HomeCacheEnvelope<HomeRail>>(cacheKey, CacheFolder, 1);
                    if (cached?.Payload != null && (DateTime.UtcNow - cached.FetchedUtc).TotalHours < RailTtlHours)
                    {
                        FilterOutLibrary(cached.Payload.Items, excludeIds);
                        return cached.Payload;
                    }
                }
                catch { }
            }

            var queryParts = new List<string>
            {
                "anime?order_by=score_change_30d",
                "sort=desc",
                "min_score=7.5",
                "min_scored_by=3000",
                "limit=25"
            };
            AppendExcludeParams(queryParts, profile, skipGenreId: null);
            AppendCatalogExclusions(queryParts, includeStatusExclude: false);

            var rawMomentum = await FetchCatalogItemsAsync(string.Join("&", queryParts), excludeIds, item =>
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }, maxItems: 25, ct);

            var underseen = rawMomentum
                .Where(i => i.Members <= 0 || i.Members <= 250_000)
                .Take(20)
                .ToList();

            var items = underseen.Count >= 5 ? underseen : rawMomentum.Take(20).ToList();

            if (items.Count < 4 && !ct.IsCancellationRequested)
            {
                var fallbackParts = new List<string>
                {
                    "anime?min_score=7.7",
                    "min_scored_by=3000",
                    "order_by=score",
                    "sort=desc",
                    "limit=25"
                };
                AppendExcludeParams(fallbackParts, profile, skipGenreId: null);
                AppendCatalogExclusions(fallbackParts, includeStatusExclude: false);
                var fallback = await FetchCatalogItemsAsync(string.Join("&", fallbackParts), excludeIds, item =>
                {
                    item.ReasonBadge = null;
                    item.Subtitle = null;
                }, maxItems: 25, ct);

                var hiddenFallback = fallback.Where(i => i.Members <= 0 || i.Members <= 180_000).Take(20).ToList();
                items = hiddenFallback.Count > 0 ? hiddenFallback : fallback.Take(20).ToList();
            }

            if (items.Count > 0 && !ct.IsCancellationRequested)
            {
                await sequelGate.PrepareAsync(items, ct).ConfigureAwait(false);
                sequelGate.Filter(items);
            }

            var rail = new HomeRail
            {
                Id = "rising",
                Title = "Rising Gems & Momentum",
                Subtitle = null,
                AccentHex = "#F43F5E",
                Items = items
            };

            if (items.Count > 0)
            {
                try
                {
                    await DataCache.SaveData(new HomeCacheEnvelope<HomeRail> { FetchedUtc = DateTime.UtcNow, Payload = rail }, cacheKey, CacheFolder);
                }
                catch { }
            }
            return rail;
        }

        private static void AppendCatalogExclusions(List<string> queryParts, bool includeStatusExclude = true)
        {
            // Music clips, commercials and PVs are not series: asking for them only spends pages
            // that the client then throws away. Not-yet-aired entries do not belong in a rail of
            // things the reader can watch now, but Rising Gems opts out of that half because it is
            // meant to surface new seasons before they have a long score history.
            queryParts.Add(CatalogTypeExclude);
            if (includeStatusExclude)
                queryParts.Add(CatalogStatusExclude);
        }

        private static void AppendExcludeParams(List<string> queryParts, UserTasteProfile profile, int? skipGenreId)
        {
            if (profile.AvoidGenreIds != null && profile.AvoidGenreIds.Count > 0)
            {
                var filteredAvoid = skipGenreId.HasValue
                    ? profile.AvoidGenreIds.Where(id => id != skipGenreId.Value).ToList()
                    : profile.AvoidGenreIds;
                if (filteredAvoid.Count > 0)
                    queryParts.Add("genres_exclude=" + string.Join(",", filteredAvoid));
            }
            if (profile.ExcludeIds != null && profile.ExcludeIds.Count > 0)
                queryParts.Add("exclude_ids=" + string.Join(",", profile.ExcludeIds.Take(MaxTenraiExcludeIds)));
        }

        /// <summary>
        ///     Catalog pages are 25 rows, so a single page leaves a rail starved once the library
        ///     and recently-shown ids are removed.
        /// </summary>
        private const int MaxCatalogPages = 4;

        private static async Task<List<DiscoveryItem>> FetchCatalogItemsAsync(
            string rawEndpoint,
            HashSet<int> excludeIds,
            Action<DiscoveryItem> configureItem,
            int maxItems,
            CancellationToken ct)
        {
            var items = new List<DiscoveryItem>();
            var seen = new HashSet<int>();

            for (var page = 1; page <= MaxCatalogPages; page++)
            {
                if (page > 1 && items.Count >= maxItems)
                    break;
                if (ct.IsCancellationRequested)
                    break;

                var rows = await FetchCatalogPageAsync(
                    page == 1 ? rawEndpoint : AppendQueryParam(rawEndpoint, "page", page),
                    excludeIds,
                    configureItem,
                    maxItems,
                    items,
                    seen);

                // An empty page means the catalog has no more rows; a page that was fully
                // filtered is still worth advancing past.
                if (rows == 0)
                    break;
            }

            // Still too short: the score/member floors are the only thing left to relax, and
            // only here, so the "acclaimed" character survives the normal path.
            if (items.Count < 6 && !ct.IsCancellationRequested)
            {
                var relaxed = RelaxMinScoredBy(rawEndpoint);
                if (!string.Equals(relaxed, rawEndpoint, StringComparison.Ordinal))
                {
                    for (var page = 1; page <= 2 && items.Count < maxItems; page++)
                    {
                        var rows = await FetchCatalogPageAsync(
                            page == 1 ? relaxed : AppendQueryParam(relaxed, "page", page),
                            excludeIds,
                            configureItem,
                            maxItems,
                            items,
                            seen);
                        if (rows == 0)
                            break;
                    }
                }
            }

            return items;
        }

        private static async Task<int> FetchCatalogPageAsync(
            string endpoint,
            HashSet<int> excludeIds,
            Action<DiscoveryItem> configureItem,
            int maxItems,
            List<DiscoveryItem> items,
            HashSet<int> seen)
        {
            var rows = 0;
            try
            {
                var raw = await TenraiClient.GetRawJsonAsync(ContentFilter.Query(endpoint));
                if (string.IsNullOrEmpty(raw))
                    return 0;

                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return 0;

                foreach (var entry in data.EnumerateArray())
                {
                    rows++;
                    var item = DiscoveryRandomQuery.ParseCatalogEntry(entry, false);
                    if (item == null || excludeIds.Contains(item.Id) || !seen.Add(item.Id))
                        continue;

                    configureItem?.Invoke(item);
                    items.Add(item);

                    if (items.Count >= maxItems)
                        break;
                }
            }
            catch { }

            return rows;
        }

        private static string AppendQueryParam(string endpoint, string name, int value)
        {
            if (string.IsNullOrEmpty(endpoint))
                return endpoint;
            var separator = endpoint.Contains("?") ? "&" : "?";
            return endpoint + separator + name + "=" + value.ToString(CultureInfo.InvariantCulture);
        }

        private static string RelaxMinScoredBy(string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint))
                return endpoint;

            var match = Regex.Match(endpoint, @"min_scored_by=(\d+)");
            if (!match.Success)
                return endpoint;

            var current = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var relaxed = Math.Max(1000, current / 4);
            return endpoint.Substring(0, match.Index) +
                   "min_scored_by=" + relaxed.ToString(CultureInfo.InvariantCulture) +
                   endpoint.Substring(match.Index + match.Length);
        }

        private static (double Score, string MatchedStudio) ComputeProfileAffinity(
            UserTasteProfile profile,
            DiscoveryItem item,
            AnimeGeneralDetailsData full)
        {
            if (profile == null)
                return (0, null);

            double sum = 0;
            var genres = full?.Genres ?? item.Genres;
            if (genres != null)
            {
                foreach (var g in genres)
                {
                    if (profile.GenreWeights.TryGetValue(g, out var w))
                        sum += Math.Max(-4.0, Math.Min(6.0, w * 0.45));
                }
            }

            if (full?.Themes != null)
            {
                foreach (var t in full.Themes)
                {
                    if (profile.ThemeWeights.TryGetValue(t, out var w))
                        sum += Math.Max(-3.0, Math.Min(4.0, w * 0.35));
                }
            }

            string bestStudio = null;
            double bestStudioBoost = 0;
            var studios = full?.Studios ?? item.Studios;
            if (studios != null)
            {
                foreach (var s in studios)
                {
                    if (profile.StudioWeights.TryGetValue(s, out var w) && w > 0)
                    {
                        var boost = Math.Min(6.0, w * 0.55);
                        sum += boost;
                        if (boost > bestStudioBoost)
                        {
                            bestStudioBoost = boost;
                            bestStudio = s;
                        }
                    }
                }
            }

            return (sum, bestStudioBoost >= 2.0 ? bestStudio : null);
        }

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

            for (int i = 0; i < ids.Count; i += 25)
            {
                var chunk = ids.Skip(i).Take(25).ToList();
                var first = chunk[0];
                var others = chunk.Skip(1).ToList();
                var endpoint = others.Count > 0
                    ? $"anime/{first}/full?include=relations&ids={string.Join(",", others)}"
                    : $"anime/{first}/full?include=relations";

                try
                {
                    var raw = await TenraiClient.GetRawJsonAsync(endpoint);
                    if (string.IsNullOrEmpty(raw))
                        continue;

                    using var doc = JsonDocument.Parse(raw);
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
                            parsed.ImgUrl = jpg.TryGetProperty("large_image_url", out var lP) && lP.ValueKind == JsonValueKind.String
                                ? lP.GetString()
                                : (jpg.TryGetProperty("image_url", out var sP) && sP.ValueKind == JsonValueKind.String ? sP.GetString() : null);
                        }
                        result[malId] = parsed;
                    }
                }
                catch { }
            }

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

        private static void MergeFullMetadata(DiscoveryItem target, AnimeGeneralDetailsData full)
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
                target.LargeImgUrl = full.ImgUrl;
            if ((target.Genres == null || target.Genres.Count == 0) && full.Genres?.Count > 0)
                target.Genres = full.Genres;
            if ((target.Studios == null || target.Studios.Count == 0) && full.Studios?.Count > 0)
                target.Studios = full.Studios;
            if (target.PrequelIds == null && full.PrequelIds != null)
                target.PrequelIds = full.PrequelIds;
        }

        private static async Task<Dictionary<int, (DiscoveryItem Item, int Votes)>> ReadAnchorRecommendationsAsync(int malId)
        {
            try
            {
                var raw = await TenraiClient.GetRawJsonAsync($"anime/{malId}/recommendations");
                if (string.IsNullOrEmpty(raw))
                    return null;

                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return null;

                var result = new Dictionary<int, (DiscoveryItem, int)>();
                foreach (var entry in data.EnumerateArray())
                {
                    try
                    {
                        if (!entry.TryGetProperty("entry", out var inner))
                            continue;
                        var item = DiscoveryRandomQuery.ParseCatalogEntry(inner, false);
                        if (item == null)
                            continue;
                        var votes = entry.TryGetProperty("votes", out var v) && v.ValueKind == JsonValueKind.Number
                            ? v.GetInt32()
                            : 0;
                        result[item.Id] = (item, votes);
                    }
                    catch { }
                }
                return result;
            }
            catch
            {
                return null;
            }
        }

        private static long ComputeIdFingerprint(IEnumerable<int> ids)
        {
            unchecked
            {
                long hash = 1469598103934665603L;
                foreach (var id in ids.OrderBy(x => x))
                {
                    hash ^= (uint)id;
                    hash *= 1099511628211L;
                }
                return hash;
            }
        }

        private static bool IsNonWatchableCandidate(DiscoveryItem item)
        {
            if (item == null)
                return true;
            if (!string.IsNullOrEmpty(item.Type))
            {
                var t = item.Type.Trim();
                if (t.Equals("Music", StringComparison.OrdinalIgnoreCase) ||
                    t.Equals("CM", StringComparison.OrdinalIgnoreCase) ||
                    t.Equals("PV", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (!string.IsNullOrEmpty(item.Status) &&
                item.Status.Equals("Not yet aired", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private static void FilterOutLibrary(List<DiscoveryItem> items, HashSet<int> excludeIds)
        {
            if (items == null || excludeIds == null || excludeIds.Count == 0)
                return;
            items.RemoveAll(i => excludeIds.Contains(i.Id));
        }

        private static DiscoveryItem CloneItem(DiscoveryItem src) => new DiscoveryItem
        {
            Id = src.Id,
            Title = src.Title,
            ImgUrl = src.ImgUrl,
            LargeImgUrl = src.LargeImgUrl,
            Synopsis = src.Synopsis,
            Genres = src.Genres != null ? new List<string>(src.Genres) : null,
            Studios = src.Studios != null ? new List<string>(src.Studios) : null,
            Type = src.Type,
            Subtitle = src.Subtitle,
            IsManga = src.IsManga,
            PopularityRank = src.PopularityRank,
            Score = src.Score,
            Members = src.Members,
            Year = src.Year,
            AllEpisodes = src.AllEpisodes,
            DurationMinutes = src.DurationMinutes,
            AirStartDate = src.AirStartDate,
            Status = src.Status,
            ThemeUrl = src.ThemeUrl,
            ReasonBadge = src.ReasonBadge,
            PrequelIds = src.PrequelIds != null ? new List<int>(src.PrequelIds) : null
        };

        /// <summary>
        ///     Normalizes titles to a clean franchise base key, collapsing sequels and their
        ///     markers. Used both for cross-rail deduplication and as the fallback key when an
        ///     entry has no relations payload.
        /// </summary>
        internal static string GetFranchiseKey(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return string.Empty;

            var t = title;
            var colonIdx = t.IndexOf(':');
            if (colonIdx > 0)
                t = t.Substring(0, colonIdx);

            var dashIdx = t.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 0)
                t = t.Substring(0, dashIdx);

            t = Regex.Replace(t, @"\s*[\(\[]\s*(?:19|20)\d{2}\s*[\)\]]", "");
            t = Regex.Replace(t, @"(?i)\s+(?:part|season|s|cour)\s*\d+.*$", "");
            t = Regex.Replace(t, @"(?i)\s+\d+(?:st|nd|rd|th)?\s+season.*$", "");
            t = Regex.Replace(t, @"(?i)\s+(?:2nd|3rd|4th|5th|6th|7th|8th|9th|10th|final|kanketsu).*$", "");
            // Roman instalment markers ("Mushoku Tensei II", "Overlord IV") belong to the
            // instalment, not to the franchise name.
            t = Regex.Replace(t, @"\s+(?:VIII|VII|III|II|IX|IV|VI|V|X)$", "",
                RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+\d+$", "");
            return t.Trim().ToLowerInvariant();
        }
    }
}
