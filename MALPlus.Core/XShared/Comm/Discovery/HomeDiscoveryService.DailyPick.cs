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

#if DEBUG
        /// <summary>
        ///     Debug-only rollover simulation for the smoke runner: ages today's
        ///     personalized cache envelope past the daily TTL so the next cold
        ///     Discover load takes the stale-latest path a real 0:00 rollover hits.
        ///     The fresh build rewrites the envelope, so no state is left behind.
        /// </summary>
        public static async Task<bool> SimulatePersonalizedRolloverForDebugAsync()
        {
            var tag = CurrentCacheTag();
            var cacheKey = $"personalized_{CurrentDayKey()}_{tag}";
            var envelope = await SafeRetrieveCacheAsync<HomePersonalizedResult>(cacheKey).ConfigureAwait(false);
            if (envelope?.Payload == null)
                return false;

            await DataCache.SaveData(envelope, $"personalized_latest_{tag}", CacheFolder).ConfigureAwait(false);
            await DataCache.SaveData(new HomeCacheEnvelope<HomePersonalizedResult>
            {
                FetchedUtc = DateTime.UtcNow.AddDays(-2),
                Payload = envelope.Payload
            }, cacheKey, CacheFolder).ConfigureAwait(false);
            return true;
        }
#endif

        /// <summary>
        ///     Selects Today's Pick immediately from an existing enriched pool (e.g. yesterday's
        ///     personalized list) while enforcing the live library exclusion set, sequel gate,
        ///     and 30-day cooldown. Guarantees a genuinely new pick on day rollover without
        ///     waiting for a full 5-anchor Tenrai rebuild.
        /// </summary>
        internal static List<DiscoveryItem> FilterEligiblePickCandidates(
            IReadOnlyList<DiscoveryItem> pool,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate)
        {
            var eligible = new List<DiscoveryItem>();
            if (pool == null || pool.Count == 0)
                return eligible;

            foreach (var item in pool)
            {
                if (item == null || item.Id <= 0)
                    continue;
                if (excludeIds != null && excludeIds.Contains(item.Id))
                    continue;
                if (sequelGate != null && sequelGate.IsBlocked(item))
                    continue;
                if (IsNonWatchableCandidate(item))
                    continue;
                eligible.Add(item);
            }
            return eligible;
        }

        internal static DiscoveryItem TrySelectFastTodayPickFromPool(
            IReadOnlyList<DiscoveryItem> pool,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            string user = null)
        {
            var eligible = FilterEligiblePickCandidates(pool, excludeIds, sequelGate);
            if (eligible.Count == 0)
                return null;

            return user != null ? TodayPickCache.Select(eligible, user: user) : TodayPickCache.Select(eligible);
        }

        /// <summary>
        ///     Pre-resolves banner URLs (in 1 batched AniList GraphQL request) for tomorrow's
        ///     top 3 eligible pick candidates and invokes <paramref name="onBannerBytesPrewarm" />
        ///     so the UI layer can download banner bytes and cache their focal crop off-path.
        /// </summary>
        public static async Task PrewarmNextDayPickCandidatesAsync(
            IReadOnlyList<DiscoveryItem> pool,
            int todaysPickId,
            HashSet<int> excludeIds,
            DiscoverySequelGate sequelGate,
            Action<IReadOnlyList<DiscoveryItem>, CancellationToken> onBannerBytesPrewarm,
            CancellationToken ct = default)
        {
            if (pool == null || pool.Count == 0 || ct.IsCancellationRequested)
                return;

            var candidates = new List<DiscoveryItem>(3);
            var seen = new HashSet<int>();
            foreach (var item in pool)
            {
                if (item == null || item.Id <= 0 || item.Id == todaysPickId || !seen.Add(item.Id))
                    continue;
                if (excludeIds != null && excludeIds.Contains(item.Id))
                    continue;
                if (sequelGate != null && sequelGate.IsBlocked(item))
                    continue;
                if (IsNonWatchableCandidate(item))
                    continue;
                if (TodayPickCache.IsOnCooldown(item.Id))
                    continue;
                candidates.Add(item);
                if (candidates.Count >= 3)
                    break;
            }

            if (candidates.Count == 0 || ct.IsCancellationRequested)
                return;

            var keys = candidates.Select(c => (c.Id, c.IsManga)).ToList();
            var banners = await AniListAiringQuery.GetBannerImageUrlsBatchAsync(keys, ct).ConfigureAwait(false);
            foreach (var c in candidates)
            {
                if (banners.TryGetValue((c.Id, c.IsManga), out var url) && !string.IsNullOrWhiteSpace(url))
                    c.BannerUrl = url;
            }

            if (!ct.IsCancellationRequested && onBannerBytesPrewarm != null)
                onBannerBytesPrewarm(candidates, ct);
        }

        private static async Task EmitDailyPickAsync(
            DiscoveryItem pick,
            Action<DiscoveryItem> onDailyMatchReady,
            CancellationToken ct,
            bool recordForToday = true)
        {
            if (pick == null || onDailyMatchReady == null || ct.IsCancellationRequested)
                return;

            // Provisional picks (yesterday's stale personalized list shown instantly at
            // rollover) must not lock themselves in as today's pick: the fresh build
            // replaces them and records the definitive choice.
            if (recordForToday)
                TodayPickCache.Record(pick.Id);
            if (string.IsNullOrWhiteSpace(pick.BannerUrl))
            {
                try
                {
                    pick.BannerUrl = await AniListAiringQuery.TryGetCachedBannerImageUrlAsync(pick.Id, pick.IsManga).ConfigureAwait(false);
                }
                catch { }
            }
            if (recordForToday)
            {
                _ = DataCache.SaveData(new HomeCacheEnvelope<DiscoveryItem>
                {
                    FetchedUtc = DateTime.UtcNow,
                    Payload = pick
                }, $"daily_pick_{CurrentCacheTag()}", CacheFolder);
            }
            if (!ct.IsCancellationRequested)
                onDailyMatchReady.Invoke(pick);
        }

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
            // A lock for today that is not among the candidates must not be
            // replaced mid-day (Record would overwrite the lock), but the
            // hero must not stay empty either: emit the first eligible
            // candidate as a provisional pick (recordForToday: false) so a
            // later definitive emit can still replace it with the locked id.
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
                await EmitDailyPickAsync(
                    candidate, onDailyMatchReady, ct,
                    recordForToday: lockedId <= 0 || candidate.Id == lockedId).ConfigureAwait(false);
                return true;
            }

            return false;
        }
    }
}
