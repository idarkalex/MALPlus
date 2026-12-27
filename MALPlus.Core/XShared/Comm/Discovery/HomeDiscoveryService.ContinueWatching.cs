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
            var seenMalIds = new HashSet<int>();
            var watching = new List<(AnimeLibraryItemData Data, int Priority, bool HasNewEpisode, bool AiringToday, bool AllWatched, int LatestAired, string NextIn)>();

            foreach (var abs in animeLibrary)
            {
                if (abs?.EntryData is not AnimeLibraryItemData d || d.MalId <= 0)
                    continue;
                if (d.MyStatus != AnimeStatus.Watching && !d.IsRewatching)
                    continue;
                if (!seenMalIds.Add(d.MalId))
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
                var airingToday = CountsAsAiringToday(d.MalId, airing, today, d.MyEpisodes);

                // Caught up but still releasing: tell the reader when the next one lands
                // ("New EP in 4D") instead of leaving the card silent.
                var nextIn = airing?.NextAirUtc is DateTime nextUtc && nextUtc > nowUtc
                    ? AirTimeUtils.FormatAirCountdownWithSettings(nextUtc, nowUtc)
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

                var bestImg = MalImageUrl.Normalize(entry.Data.ImgUrl);
                rail.Items.Add(new DiscoveryItem
                {
                    Id = entry.Data.MalId,
                    Title = entry.Data.Title,
                    ImgUrl = bestImg,
                    LargeImgUrl = bestImg,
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
                if (!((d.MyStatus == AnimeStatus.Watching || d.IsRewatching) ||
                    (Settings.CalendarIncludePlanned && d.MyStatus == AnimeStatus.PlanToWatch)))
                    continue;
                ids.Add(d.MalId);
            }
            if (ids.Count == 0)
                return result;

            var cacheKey = $"library_airing_{CurrentCacheTag()}";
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
                if (!((d.MyStatus == AnimeStatus.Watching || d.IsRewatching) ||
                    (Settings.CalendarIncludePlanned && d.MyStatus == AnimeStatus.PlanToWatch)))
                    continue;
                ids.Add(d.MalId);
            }

            if (ids.Count == 0)
                return result;

            var tag = CurrentCacheTag();
            var cacheKey = $"library_airing_{tag}";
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

        /// <summary>
        ///     "Airing today" for the calendar bento / rail badge, in source order:
        ///     <para>1. Tenrai's seasonal schedule (already loaded and cached by the airing
        ///     provider) — its episode list includes episodes that aired earlier today,
        ///     which AniList's <i>next</i> episode cannot see. When the feed knows the
        ///     series, its answer is authoritative both ways (episode today or not).</para>
        ///     <para>2. AniList's declared next episode falling today.</para>
        ///     <para>3. Weekly inference (next minus seven days is today) only when the
        ///     Tenrai feed has no entry for the series yet.</para>
        ///     Counting only (2) undercounts badly: by the evening most of today's
        ///     episodes have already aired, so their next episode is a week away —
        ///     the bento showed 00/01 while four shows had aired that day.
        /// </summary>
        public static bool CountsAsAiringToday(int malId, LibraryAiringInfo info, DateTime todayLocal, int myEpisodes)
        {
            if (malId <= 0 || AiringOverrides.IsOverriddenAsNotAiring(malId))
                return false;

            var providerFound = false;
            var providerHasEntry = false;
            try
            {
                var provider = ResourceLocator.AiringInfoProvider;
                if (provider != null)
                    providerFound = provider.TryGetEpisodeOnLocalDay(malId, todayLocal, out _, out providerHasEntry);
            }
            catch { }

            if (info?.NextAirUtc is not DateTime nextUtc)
                return providerFound;

            var nextLocal = CalendarTimeZone.ToZone(nextUtc, CalendarTimeZone.Resolved);
            var prevLocal = CalendarTimeZone.ToZone(nextUtc.AddDays(-7), CalendarTimeZone.Resolved);

            bool counted;
            if (providerFound)
            {
                // Tenrai slot lands today. AniList guards the break week: with a
                // declared next episode, today counts only when that next episode
                // is today's slot (later today) or next week's same slot (today's
                // already aired). A next episode two weeks out means the slot was
                // skipped this week.
                counted = nextLocal.Date == todayLocal.Date ||
                          nextLocal.Date == todayLocal.Date.AddDays(7);
            }
            else
            {
                // No Tenrai episode/slot today (or no feed entry at all): AniList's
                // declared date is the evidence — today itself, or the previous
                // weekly episode having landed today.
                counted = nextLocal.Date == todayLocal.Date || prevLocal.Date == todayLocal.Date;
            }
            return counted;
        }
    }
}
