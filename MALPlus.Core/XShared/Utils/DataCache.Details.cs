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
        #region AnimeDetailsData

        public static async void SaveAnimeDetails(int id, AnimeDetailsData data, bool anime = true)
        {
            try
            {

                await Task.Run(async () =>
                {
                    await
                        DataCacheService.SaveData(data, $"{data.Source}_{id}.json",
                            anime ? "AnimeDetails" : "MangaDetails");
                });
            }
            catch (Exception)
            {
                //probably failed to create folder #windowsmagic
            }
        }

        public static async Task<AnimeDetailsData> RetrieveAnimeGeneralDetailsData(int id, DataSource source,
            bool anime = true)
        {
            try
            {
                var final = await DataCacheService.RetrieveData<AnimeDetailsData>($"{source}_final_{id}.json",
                    anime ? "AnimeDetails" : "MangaDetails", 0);
                if (final != null)
                    return final;
                return await DataCacheService.RetrieveData<AnimeDetailsData>($"{source}_{id}.json",
                    anime ? "AnimeDetails" : "MangaDetails", 1);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region Episodes

        public static async Task SaveAnimeEpisodes(int id, List<AnimeEpisode> data)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await DataCacheService.SaveData(data, $"episodes_{id}.json", "AnimeDetails");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<AnimeEpisode>> RetrieveAnimeEpisodes(int id, bool airing)
        {
            try
            {
                var data = await DataCacheService.RetrieveData<List<AnimeEpisode>>($"episodes_{id}.json", "AnimeDetails",
                    airing ? 1 : 0);
                return IsValidEpisodeCache(data) ? data : null;
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        public static async Task<List<AnimeEpisode>> RetrieveAnimeEpisodesStale(int id)
        {
            try
            {
                var data = await DataCacheService.RetrieveData<List<AnimeEpisode>>($"episodes_{id}.json", "AnimeDetails", 0);
                return IsValidEpisodeCache(data) ? data : null;
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        // Legacy caches serialized with PascalCase (EpisodeId/Title/AiredDate) deserialize as
        // EpisodeId == 0 under [JsonPropertyName("episode_id")]; treat them as a miss so the
        // entry refetches and rewrites the file in the current schema.
        internal static bool IsValidEpisodeCache(List<AnimeEpisode> data)
            => data != null && data.Count > 0 && data.Any(e => e != null && e.EpisodeId > 0);

        #endregion

        #region DetailsScrapped

        private static string ScrappedDetailsFolder(bool anime) =>
            anime ? "anime_details_scrapped" : "manga_details_scrapped";

        public static async void SaveAnimeDetailsScrappedByStatus(int id, AnimeScrappedDetails data, bool airing, bool anime = true)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await DataCacheService.SaveData(data, airing ? $"{id}.json" : $"{id}_final.json",
                        ScrappedDetailsFolder(anime));
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<AnimeScrappedDetails> RetrieveAnimeDetailsScrapped(int id, bool airing, bool anime = true)
        {
            try
            {
                var folder = ScrappedDetailsFolder(anime);
                var final = await DataCacheService.RetrieveData<AnimeScrappedDetails>($"{id}_final.json",
                    folder, 0);
                if (final != null)
                    return final;
                return await DataCacheService.RetrieveData<AnimeScrappedDetails>($"{id}.json",
                    folder, airing ? 1 : 0);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        public static async Task<AnimeScrappedDetails> RetrieveAnimeDetailsScrappedStale(int id, bool anime = true)
        {
            try
            {
                return await DataCacheService.RetrieveData<AnimeScrappedDetails>($"{id}.json",
                    ScrappedDetailsFolder(anime), 0);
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
