using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.MalSpecific;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.Utils
{
    public static partial class DataCache
    {
        #region Reviews

        public static async void SaveAnimeReviews(int id, List<AnimeReviewData> data, bool anime)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await DataCacheService.SaveData(data, $"reviews_{id}.json", anime ? "AnimeDetails" : "MangaDetails");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<AnimeReviewData>> RetrieveReviewsData(int animeId, bool anime)
        {
            try
            {
                return
                    await
                        DataCacheService.RetrieveData<List<AnimeReviewData>>($"reviews_{animeId}.json",
                            anime ? "AnimeDetails" : "MangaDetails", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region DirectRecommendations

        public static async Task SaveDirectRecommendationsData(int id, List<DirectRecommendationData> data,
            bool anime)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await DataCacheService.SaveData(data, $"direct_recommendations_v2_{id}.json",
                        anime ? "AnimeDetails" : "MangaDetails");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<DirectRecommendationData>> RetrieveDirectRecommendationData(int id,
            bool anime)
        {
            try
            {
                return await DataCacheService.RetrieveData<List<DirectRecommendationData>>(
                    $"direct_recommendations_v2_{id}.json", anime ? "AnimeDetails" : "MangaDetails", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region RelatedAnime

        public static async Task SaveRelatedAnimeData(int id, List<RelatedAnimeData> data, bool anime)
        {
            try
            {
                await Task.Run(async () =>
                {

                    await
                        DataCacheService.SaveData(data, $"related_anime_v4_{id}.json",
                            anime ? "AnimeDetails" : "MangaDetails");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<RelatedAnimeData>> RetrieveRelatedAnimeData(int animeId, bool anime)
        {
            try
            {
                return
                    await
                        DataCacheService.RetrieveData<List<RelatedAnimeData>>($"related_anime_v4_{animeId}.json",
                            anime ? "AnimeDetails" : "MangaDetails", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

#region AnimeSerachResults

    /// <summary>
    ///     How long a Finished Airing entry stays cached. It used to be passed as 0, which
    ///     <see cref="RetrieveData{T}" /> reads as "never expires", so a finished title was frozen
    ///     for the life of the install: its rank, popularity, members and favourites never moved
    ///     again, and no schema change could ever reach it. Sixty days costs one request per
    ///     finished entry every couple of months and lets both drift and new fields settle in.
    /// </summary>
    private const int FinishedDetailsTtlDays = 60;

    /// <summary>
    ///     Airing schedules are cached on disk too, not just in memory, because AniList is rate
    ///     limited to 30 requests a minute and every launch would otherwise re-ask for the same
    ///     posters. Six hours is well inside how often a broadcast day changes, and the countdown
    ///     itself re-reads the persisted value continuously, so a stale schedule costs nothing in
    ///     accuracy: it just means the next refresh is up to six hours away.
    /// </summary>
    private const int AiringScheduleTtlHours = 6;

    /// <summary>
    ///     Wraps the schedule with the moment it was fetched. The cache store's own expiry works in
    ///     whole days and this wants hours, so the age travels with the payload instead of relying
    ///     on a file timestamp that the platform layer owns.
    /// </summary>
    private class CachedAiringSchedule
    {
        public AniListSchedule Schedule { get; set; }
        public DateTime FetchedAtUtc { get; set; }
    }

    /// <summary>
    ///     Forgets the stored schedule so the next read asks rather than answering from disk.
    /// </summary>
    public static async Task ClearAiringSchedule(int id)
    {
        try
        {
            // Overwriting with an unreadable entry is the same as forgetting it here:
            // RetrieveAiringSchedule reads an empty or unparsable body as "nothing stored" and
            // goes to the network, so there is no need for a delete the cache interface does not
            // have.
            await DataCacheService.SaveData("{}", "anilist_schedule_v2_" + id + ".json", "AiringSchedule");
        }
        catch (Exception)
        {
        }
    }

    public static async Task SaveAiringSchedule(int id, AniListSchedule schedule)    {
        if (schedule == null)
            return;
        try
        {
            // Schema is part of the file name: a build that changes how the record is picked up stops
            // reading the previous build's answer at once, instead of repeating a wrong schedule for
            // as long as the TTL lasts.
            var json = System.Text.Json.JsonSerializer.Serialize(new CachedAiringSchedule
            {
                Schedule = schedule,
                FetchedAtUtc = DateTime.UtcNow
            });
            await DataCacheService.SaveData(json, $"anilist_schedule_v2_{id}.json", "AiringSchedule");
        }
        catch (Exception)
        {
        }
    }

public static async Task<AniListSchedule> RetrieveAiringSchedule(int id)
        {
        try
        {
            var json = await DataCacheService.RetrieveData<string>($"anilist_schedule_v2_{id}.json",
                "AiringSchedule", 0);
            if (string.IsNullOrEmpty(json))
                return null;
            var cached = System.Text.Json.JsonSerializer.Deserialize<CachedAiringSchedule>(json);
            if (cached?.Schedule == null)
                return null;
            if ((DateTime.UtcNow - cached.FetchedAtUtc).TotalHours > AiringScheduleTtlHours)
                return null;
            return cached.Schedule;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task SaveAnimeSearchResultsData(string id, AnimeGeneralDetailsData data, bool anime)
    {
        try
        {
            await Task.Run(async () =>
            {
                await
                    DataCacheService.SaveData(data, $"mal_details_v5_{id}.json",
                        anime ? "AnimeDetails" : "MangaDetails");
            });
        }
        catch (Exception)
        {
            //magic
        }
    }

        public static async Task SaveAnimeSearchResultsDataFinal(string id, AnimeGeneralDetailsData data, bool anime)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await
                        DataCacheService.SaveData(data, $"mal_details_final_{id}.json",
                            anime ? "AnimeDetails" : "MangaDetails");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task SaveGeneralDetailsByStatus(string id, AnimeGeneralDetailsData data, bool anime)
        {
// Manga is never "Airing": the API says "Finished Publishing"/"Publishing"/"On Hiatus"/"Discontinued",
// so comparing against the anime-only string sent every manga to the 14-day key. That looked fine
// until an entry was cached while publishing and then finished: the permanent final file was never
// written and every later open re-fetched. It also made the finished TTL unreachable for manga.
var finished = !string.IsNullOrEmpty(data.Status) &&
                        data.Status.StartsWith("Finished", StringComparison.CurrentCultureIgnoreCase);
            if (finished)
            await SaveAnimeSearchResultsDataFinal(id, data, anime);
            else
                await SaveAnimeSearchResultsData(id, data, anime);
        }

        public static async Task<AnimeGeneralDetailsData> RetrieveAnimeSearchResultsData(string animeId, bool anime)
        {
            try
            {
                var folder = anime ? "AnimeDetails" : "MangaDetails";
                var final =
                    await DataCacheService.RetrieveData<AnimeGeneralDetailsData>(
                        $"mal_details_final_{animeId}.json", folder, FinishedDetailsTtlDays);
                if (final != null)
                    return final;
                return await DataCacheService.RetrieveData<AnimeGeneralDetailsData>(
                    $"mal_details_v5_{animeId}.json", folder, 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        /// <summary>
        ///     Last resort when the network is gone. It has to try the finished file too, not just
        ///     the airing one: a finished entry is only ever written to mal_details_final_, so with
        ///     a finite TTL on that file an expired finished entry would otherwise find no stale
        ///     copy at all and the details page would come up empty while offline.
        /// </summary>
        public static async Task<AnimeGeneralDetailsData> RetrieveAnimeSearchResultsDataStale(string animeId, bool anime)
        {
            try
            {
                var folder = anime ? "AnimeDetails" : "MangaDetails";
                var final = await DataCacheService.RetrieveData<AnimeGeneralDetailsData>(
                    $"mal_details_final_{animeId}.json", folder, 0);
                if (final != null)
                    return final;
                return await DataCacheService.RetrieveData<AnimeGeneralDetailsData>(
                    $"mal_details_v5_{animeId}.json", folder, 0);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion
    }
}
