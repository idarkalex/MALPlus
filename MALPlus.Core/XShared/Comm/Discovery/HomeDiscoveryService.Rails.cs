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
                "limit=25"
            };
            if (!movies)
            {
                queryParts.Add("unknown_episodes=false");
                queryParts.Add("max_episodes=13");
            }
            AppendExcludeParams(queryParts, profile, skipGenreId: null);
            AppendCatalogExclusions(queryParts);

            var fetched = await FetchCatalogItemsAsync(string.Join("&", queryParts), excludeIds, item =>
            {
                item.ReasonBadge = null;
                item.Subtitle = null;
            }, maxItems: 25, ct);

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
    }
}
