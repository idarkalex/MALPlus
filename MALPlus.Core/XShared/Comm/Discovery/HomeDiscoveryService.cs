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
    ///     Home recommendation engine for DiscoverHomePage:
    ///     - Instant local Continue Watching rail prioritized by airing today &amp; active progress
    ///     - Positive/negative taste profiling across genres, themes &amp; studios (anime-only exclusions)
    ///     - Daily-seeded rotation + pull-to-refresh rotation salt for Picked For You, Because you liked,
    ///       and a rotating Spotlight rail (secondary genre / studio rotation / seasonal / short formats)
    ///     - Cross-rail deduplication so titles don't repeat down the same home feed.
    /// </summary>
    public static partial class HomeDiscoveryService
    {
        private const string CacheFolder = "DiscoverHomeTest";
        // v8 stores DiscoveryItem.PrequelIds in every personalized rail. Older payloads cannot be
        // sequel-gated correctly, so they are discarded instead of being shown once more.
        private const string CacheVersion = "v10";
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

        public static Task LoadHomeFeedAsync(
            IReadOnlyList<AnimeItemAbstraction> animeLibrary,
            IReadOnlyList<AnimeItemAbstraction> mangaLibrary,
            bool forceRefresh,
            Action<HomeRail> onRailReady,
            Action<DiscoveryItem> onDailyMatchReady,
            Action<DiscoveryItem> onDailyGemReady,
            CancellationToken ct,
            Action<IReadOnlyList<DiscoveryItem>, CancellationToken> onPrewarmNextDayCandidates = null) =>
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

            // Start all disk cache probes immediately in parallel so Today's Pick emits FIRST.
            var dailyPickCacheKey = $"daily_pick_{tag}";
            var personalizedCacheKey = $"personalized_{dayKey}_{tag}";
            var personalizedLatestKey = $"personalized_latest_{tag}";
            var trendingCacheKey = $"rail_trending_{tag}";
            var spotlightCacheKey = $"rail_spotlight_{dayKey}_{tag}";
            var spotlightLatestKey = $"rail_spotlight_latest_{tag}";
            var risingCacheKey = $"rail_rising_{tag}";

            var cachedPickTask = !forceRefresh ? SafeRetrieveCacheAsync<DiscoveryItem>(dailyPickCacheKey) : Task.FromResult<HomeCacheEnvelope<DiscoveryItem>>(null);
            var cachedPersTask = SafeRetrieveCacheAsync<HomePersonalizedResult>(personalizedCacheKey);
            var cachedPersLatestTask = !forceRefresh ? SafeRetrieveCacheAsync<HomePersonalizedResult>(personalizedLatestKey) : Task.FromResult<HomeCacheEnvelope<HomePersonalizedResult>>(null);
            var cachedAiringTask = animeLibrary != null && animeLibrary.Count > 0
                ? TryGetCachedLibraryAiringInfoAsync(animeLibrary)
                : Task.FromResult(new Dictionary<int, LibraryAiringInfo>());
            var cachedTrendTask = !forceRefresh ? SafeRetrieveCacheAsync<HomeRail>(trendingCacheKey) : Task.FromResult<HomeCacheEnvelope<HomeRail>>(null);
            var cachedSpotTask = SafeRetrieveCacheAsync<HomeRail>(spotlightCacheKey);
            var cachedSpotLatestTask = !forceRefresh ? SafeRetrieveCacheAsync<HomeRail>(spotlightLatestKey) : Task.FromResult<HomeCacheEnvelope<HomeRail>>(null);
            var cachedRiseTask = !forceRefresh ? SafeRetrieveCacheAsync<HomeRail>(risingCacheKey) : Task.FromResult<HomeCacheEnvelope<HomeRail>>(null);

            bool emittedDailyPick = false;
            bool emittedProvisionalDailyPick = false;
            int emittedDailyPickId = 0;
            bool emittedPickedForYou = false;

            // 1. Fast-path Today's Pick FIRST (tiny single-item cache) before Continue Watching or other rails
            var lockedTodayId = TodayPickCache.GetLockedPickIdForToday();
            var cachedPickEnv = await cachedPickTask.ConfigureAwait(false);
            if (ct.IsCancellationRequested)
                return;
            if (lockedTodayId > 0 &&
                cachedPickEnv?.Payload != null &&
                cachedPickEnv.Payload.Id == lockedTodayId &&
                !quickExcludeSet.Contains(cachedPickEnv.Payload.Id) &&
                !sequelGate.IsBlocked(cachedPickEnv.Payload))
            {
                TryClaimShown(cachedPickEnv.Payload.Id);
                emittedDailyPick = true;
                emittedDailyPickId = cachedPickEnv.Payload.Id;
                await EmitDailyPickAsync(cachedPickEnv.Payload, onDailyMatchReady, ct, recordForToday: false).ConfigureAwait(false);
            }

            // 2. If not emitted via fast-path, resolve Today's Pick from personalized cache BEFORE Continue Watching
            await cachedPersTask.ConfigureAwait(false);
            if (ct.IsCancellationRequested)
                return;

            HomePersonalizedResult preloadedPersonalized = null;
            bool persStale = false;
            bool trendStale = false;
            bool spotStale = false;
            bool riseStale = false;

            var cachedPers = cachedPersTask.Result;
            var persFresh = cachedPers?.Payload != null && (DateTime.UtcNow - cachedPers.FetchedUtc).TotalHours < DailyRailTtlHours;
            if (!persFresh && !forceRefresh)
            {
                var latestPers = await cachedPersLatestTask.ConfigureAwait(false);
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
                    var hasLibrary = animeLibrary != null && animeLibrary.Count > 0;
                    if (!emittedDailyPick)
                    {
                        if (persFresh)
                        {
                            var pick = TodayPickCache.Select(cachedPers.Payload.ForYouItems)
                                       ?? (TodayPickCache.GetLockedPickIdForToday() > 0
                                           ? null
                                           : cachedPers.Payload.ForYouItems[0]);
                            if (pick != null)
                            {
                                TryClaimShown(pick.Id);
                                emittedDailyPick = true;
                                emittedDailyPickId = pick.Id;
                                await EmitDailyPickAsync(pick, onDailyMatchReady, ct).ConfigureAwait(false);
                            }
                        }
                        else if (hasLibrary)
                        {
                            // Day rollover with cached enriched pool: choose a genuinely NEW
                            // Today's Pick immediately (0 Tenrai wait, cooldown + sequelGate checked)
                            // and lock it for today. Its banner/focal were pre-warmed yesterday.
                            var fastPick = TrySelectFastTodayPickFromPool(
                                cachedPers.Payload.ForYouItems, quickExcludeSet, sequelGate);
                            if (fastPick != null)
                            {
                                TryClaimShown(fastPick.Id);
                                emittedDailyPick = true;
                                emittedDailyPickId = fastPick.Id;
                                await EmitDailyPickAsync(fastPick, onDailyMatchReady, ct, recordForToday: true).ConfigureAwait(false);
                            }
                        }
                        else if (persStale)
                        {
                            // Cold-start before library hydration: show a non-locked pick
                            // provisionally so the post-hydrate load can filter against the full library.
                            var provisionalPick = TodayPickCache.Select(cachedPers.Payload.ForYouItems)
                                                  ?? cachedPers.Payload.ForYouItems[0];
                            TryClaimShown(provisionalPick.Id);
                            emittedProvisionalDailyPick = true;
                            await EmitDailyPickAsync(provisionalPick, onDailyMatchReady, ct, recordForToday: false).ConfigureAwait(false);
                        }
                    }
                }
            }

            // 3. Continue Watching rail SECOND (seeded with cached airing info) + parallel live airing refresh
            var continueRail = new HomeRail { Id = "continue", Items = new List<DiscoveryItem>() };
            if (animeLibrary != null && animeLibrary.Count > 0)
            {
                var cachedAiring = await cachedAiringTask.ConfigureAwait(false);
                continueRail = BuildContinueWatchingRail(animeLibrary, cachedAiring.Count > 0 ? cachedAiring : null);
                if (continueRail.Items.Count > 0)
                    onRailReady?.Invoke(continueRail);
            }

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

            // 4. Emit Picked For You & Anchor rails from personalized cache
            if (preloadedPersonalized != null)
            {
                var forYouRailItems = DedupItems(preloadedPersonalized.ForYouItems, minCount: 6);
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

                // Stale anchor rails are not painted at rollover: today's rebuild
                // emits its own anchor rails below, and painting yesterday's here
                // would leave orphan rails behind (ApplyRail only replaces by Id).
                // If the rebuild cannot run, the stale anchors are emitted there.
                if (!persStale)
                {
                    int cachedAnchorOrder = 3;
                    foreach (var anchorRail in preloadedPersonalized.AnchorRails)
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

            // 5. Emit cached Daily Gem (folds into Rising rail below the fold)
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
                var latestSpot = await cachedSpotLatestTask.ConfigureAwait(false);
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

            // 3. Daily Gem network work is started lazily: it folds into the Rising
            //    rail, so it must never sit ahead of Today's Pick in the Tenrai queue.
            //    The fast cached path starts it below; the rebuild path starts it
            //    only after today's personalized picks have been emitted.
            var gemNeedsNetwork = cachedGem == null ||
                                  string.IsNullOrWhiteSpace(cachedGem.Synopsis) ||
                                  cachedGem.Year <= 0 ||
                                  cachedGem.AllEpisodes <= 0;

            Task<DiscoveryItem> gemTask = null;
            Task<DiscoveryItem> StartGemTask() =>
                gemTask ??= gemNeedsNetwork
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

            // Fast exit if we already have cached rails to paint immediately.
            // Any stale rail (including persStale on day rollover when Today's Pick was
            // already selected from the cached enriched pool) refreshes in background
            // AFTER the splash releases, never blocking first paint.
            var hasCachedRails = preloadedPersonalized != null &&
                                 preloadedTrending != null &&
                                 preloadedSpotlight != null &&
                                 preloadedRising != null;

            if (hasCachedRails && !forceRefresh && (emittedDailyPick || !persStale))
            {
                if (persStale || trendStale || spotStale || riseStale)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await BL.InitializationRoutines.AwaitPrimaryTabReadyAsync(4000).ConfigureAwait(false);
                            if (ct.IsCancellationRequested)
                                return;
                            var hasLib = animeLibrary != null && animeLibrary.Count > 0;
                            var prof = hasLib && (persStale || spotStale || riseStale)
                                ? await BuildOrLoadTasteProfileAsync(animeLibrary, mangaLibrary, false, ct).ConfigureAwait(false)
                                : null;
                            var excl = prof?.ExcludeIds != null ? new HashSet<int>(prof.ExcludeIds) : quickExcludeSet;
                            if (persStale && prof?.Anchors?.Count > 0 && !ct.IsCancellationRequested)
                            {
                                var rebuilt = await BuildOrLoadPersonalizedRailsAsync(prof, excl, sequelGate, forYouReady =>
                                {
                                    if (ct.IsCancellationRequested || forYouReady == null || forYouReady.Count == 0)
                                        return;
                                    if (!emittedDailyPick)
                                    {
                                        var pick = TodayPickCache.Select(forYouReady)
                                                   ?? (TodayPickCache.GetLockedPickIdForToday() > 0
                                                       ? null
                                                       : forYouReady[0]);
                                        if (pick != null)
                                        {
                                            emittedDailyPick = true;
                                            emittedDailyPickId = pick.Id;
                                            _ = EmitDailyPickAsync(pick, onDailyMatchReady, ct);
                                        }
                                    }
                                    var railItems = new List<DiscoveryItem>(forYouReady);
                                    ClearRailItemLabels(railItems);
                                    onRailReady?.Invoke(new HomeRail
                                    {
                                        Id = "foryou",
                                        Title = "Picked For You",
                                        Subtitle = null,
                                        AccentHex = "#A855F7",
                                        DisplayOrder = 1,
                                        Items = railItems
                                    });
                                }, ct, skipCacheRead: true).ConfigureAwait(false);

                                if (rebuilt?.ForYouItems?.Count > 0 && !ct.IsCancellationRequested)
                                {
                                    _ = PrewarmNextDayPickCandidatesAsync(
                                        rebuilt.ForYouItems, emittedDailyPickId, excl, sequelGate, onPrewarmNextDayCandidates, ct);
                                }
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
                else if (preloadedPersonalized?.ForYouItems?.Count > 0 && onPrewarmNextDayCandidates != null)
                {
                    _ = Task.Run(async () =>
                    {
                        await BL.InitializationRoutines.AwaitPrimaryTabReadyAsync(4000).ConfigureAwait(false);
                        if (!ct.IsCancellationRequested)
                        {
                            await PrewarmNextDayPickCandidatesAsync(
                                preloadedPersonalized.ForYouItems, emittedDailyPickId, quickExcludeSet, sequelGate, onPrewarmNextDayCandidates, ct).ConfigureAwait(false);
                        }
                    }, ct);
                }
                _ = StartGemTask();
                return;
            }

            // 4. Prioritize Taste Profile & Personalized picks if Today's Pick wasn't cached yet
            //    so TenraiClient's 300ms spacing isn't congested by lower rails first.
            UserTasteProfile profile = null;
            if (preloadedPersonalized == null || persStale || preloadedSpotlight == null || preloadedRising == null)
            {
                profile = await BuildOrLoadTasteProfileAsync(animeLibrary, mangaLibrary, forceRefresh, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return;
            }

            var excludeSet = profile?.ExcludeIds != null ? new HashSet<int>(profile.ExcludeIds) : quickExcludeSet;

            HomePersonalizedResult personalized = preloadedPersonalized;
            // A stale (yesterday) personalized payload painted instantly above is
            // provisional only: today's cache key always misses at rollover, so the
            // fresh result must still be built today. Previously the stale payload
            // short-circuited this block, the daily pick fell through to the trending
            // fallback, and that fallback waited behind the (also daily-new) Gem.
            bool needsPersonalizedRebuild = personalized == null || persStale;
            var emittedAnchorRailIds = new HashSet<string>();
            if (needsPersonalizedRebuild)
            {
                if (persStale)
                    emittedPickedForYou = false; // the fresh rail replaces the stale one (same Id)
                if (profile != null && profile.Anchors.Count > 0)
                {
                    var anchorRailOrders = new Dictionary<string, int>();
                    int nextAnchorOrder = 3;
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
                                var pick = TodayPickCache.Select(forYouReady)
                                           ?? (TodayPickCache.GetLockedPickIdForToday() > 0
                                               ? null
                                               : forYouReady[0]);
                                if (pick != null)
                                {
                                    emittedDailyPick = true;
                                    emittedDailyPickId = pick.Id;
                                    TryClaimShown(pick.Id);
                                    _ = EmitDailyPickAsync(pick, onDailyMatchReady, ct);
                                }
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
                        ct,
                        anchorRail =>
                        {
                            // Provisional anchor rails paint as soon as their pool is
                            // title-gate clean; the builder re-invokes this with the
                            // same rail after the relations filter lands. First
                            // emission deduplicates against everything already shown;
                            // later emissions are the builder's filtered list as-is.
                            if (ct.IsCancellationRequested || anchorRail?.Items == null || anchorRail.Items.Count == 0)
                                return;
                            if (emittedAnchorRailIds.Add(anchorRail.Id))
                            {
                                var items = DedupItems(anchorRail.Items, minCount: 4);
                                if (items.Count < 3)
                                    return;
                                anchorRailOrders[anchorRail.Id] = nextAnchorOrder++;
                                onRailReady?.Invoke(new HomeRail
                                {
                                    Id = anchorRail.Id,
                                    Title = anchorRail.Title,
                                    Subtitle = anchorRail.Subtitle,
                                    AccentHex = anchorRail.AccentHex,
                                    DisplayOrder = anchorRailOrders[anchorRail.Id],
                                    Items = items
                                });
                            }
                            else
                            {
                                onRailReady?.Invoke(new HomeRail
                                {
                                    Id = anchorRail.Id,
                                    Title = anchorRail.Title,
                                    Subtitle = anchorRail.Subtitle,
                                    AccentHex = anchorRail.AccentHex,
                                    DisplayOrder = anchorRailOrders.TryGetValue(anchorRail.Id, out var order) ? order : nextAnchorOrder++,
                                    Items = anchorRail.Items
                                });
                            }
                        },
                        skipCacheRead: true).ConfigureAwait(false);

                    if (personalized?.ForYouItems?.Count > 0 && !ct.IsCancellationRequested && onPrewarmNextDayCandidates != null)
                    {
                        _ = PrewarmNextDayPickCandidatesAsync(
                            personalized.ForYouItems, emittedDailyPickId, excludeSet, sequelGate, onPrewarmNextDayCandidates, ct);
                    }
                }
                else if (personalized == null)
                {
                    // No stale payload to fall back on and nothing to rebuild from.
                    personalized = new HomePersonalizedResult();
                }
                // else: stale payload kept (no anchors to rebuild from); the loop
                // below emits its anchor rails as the fallback.

                if (ct.IsCancellationRequested)
                    return;

                // If the fresh build produced no anchor rails, fall back to the
                // stale ones instead of leaving the feed without them. With no
                // library yet (cold start), skip them: the post-hydrate load
                // emits today's anchors, and painting yesterday's would orphan them.
                var anchorSource = personalized.AnchorRails;
                if ((anchorSource == null || anchorSource.Count == 0) && persStale && preloadedPersonalized != null &&
                    animeLibrary != null && animeLibrary.Count > 0)
                    anchorSource = preloadedPersonalized.AnchorRails;

                int anchorOrder = 3;
                // No library yet and no rebuild ran (the stale payload is kept):
                // leave anchor rails to the post-hydrate load instead of painting
                // yesterday's, which today's anchors would not replace by Id.
                bool keepStalePayload = ReferenceEquals(personalized, preloadedPersonalized);
                if (!(keepStalePayload && persStale && (animeLibrary == null || animeLibrary.Count == 0)))
                {
                    foreach (var anchorRail in anchorSource ?? new List<HomeRail>())
                    {
                        // Already painted (provisionally) by the builder callback above.
                        if (emittedAnchorRailIds.Contains(anchorRail.Id))
                            continue;
                        var items = DedupItems(anchorRail.Items, minCount: 4);
                        if (items.Count >= 3)
                        {
                            anchorRail.Items = items;
                            anchorRail.DisplayOrder = anchorOrder++;
                            onRailReady?.Invoke(anchorRail);
                        }
                    }
                }
            }

            if (ct.IsCancellationRequested)
                return;

            // The Daily Gem only folds into the Rising rail, so it starts now that
            // the pick is emitted and is awaited at the end of the load instead of
            // blocking the remaining rails (and the trending hero fallback).
            var gemTaskStarted = StartGemTask();

            // 5. Launch remaining non-cached rails in parallel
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

                    // A provisional stale pick already on screen stays until the
                    // fresh personalized build replaces it; emitting the trending
                    // fallback here only made the hero flip twice (and locked the
                    // trending item as today's pick).
                    if (!emittedDailyPick && !emittedProvisionalDailyPick)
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
            else if (!emittedDailyPick && !emittedProvisionalDailyPick && preloadedTrending.Items.Count > 0 && !ct.IsCancellationRequested)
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

            await gemTaskStarted.ConfigureAwait(false);
            await airingTask.ConfigureAwait(false);
        }, ct);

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

            t = YearTagRegex().Replace(t, "");
            t = PartSeasonRegex().Replace(t, "");
            t = OrdinalSeasonRegex().Replace(t, "");
            t = SuffixMarkerRegex().Replace(t, "");
            // Roman instalment markers ("Mushoku Tensei II", "Overlord IV") belong to the
            // instalment, not to the franchise name.
            t = RomanNumeralEndRegex().Replace(t, "");
            t = TrailingNumberRegex().Replace(t, "");
            return t.Trim().ToLowerInvariant();
        }

        [GeneratedRegex(@"\s*[\(\[]\s*(?:19|20)\d{2}\s*[\)\]]")]
        private static partial Regex YearTagRegex();

        [GeneratedRegex(@"\s+(?:part|season|s|cour)\s*\d+.*$", RegexOptions.IgnoreCase)]
        private static partial Regex PartSeasonRegex();

        [GeneratedRegex(@"\s+\d+(?:st|nd|rd|th)?\s+season.*$", RegexOptions.IgnoreCase)]
        private static partial Regex OrdinalSeasonRegex();

        [GeneratedRegex(@"\s+(?:2nd|3rd|4th|5th|6th|7th|8th|9th|10th|final|kanketsu).*$", RegexOptions.IgnoreCase)]
        private static partial Regex SuffixMarkerRegex();

        [GeneratedRegex(@"\s+(?:VIII|VII|III|II|IX|IV|VI|V|X)$", RegexOptions.IgnoreCase)]
        private static partial Regex RomanNumeralEndRegex();

        [GeneratedRegex(@"\s+\d+$")]
        private static partial Regex TrailingNumberRegex();
    }
}
