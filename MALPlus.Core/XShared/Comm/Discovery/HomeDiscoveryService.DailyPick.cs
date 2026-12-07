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
    }
}
