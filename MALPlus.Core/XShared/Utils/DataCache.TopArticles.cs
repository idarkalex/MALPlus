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
        #region TopAnime

        /// <summary>
        ///     Persists one of the Top anime lists.
        /// </summary>
        /// <remarks>
        ///     Returns a Task and is awaited by the caller, which it previously was not: this was
        ///     <c>async void</c>, so the write raced every read. Switching subcategories quickly could
        ///     land the write for the list you left AFTER the write for the one you are on, and the
        ///     file would hold the wrong list under the right name. The in-memory cache then handed
        ///     that out for the rest of the session.
        /// </remarks>
        public static async Task SaveTopAnimeData(List<TopAnimeData> data, TopAnimeType type, int rangeIndex = -1)
        {
            try
            {
                // v4 suffix bump: the cache used to store each row's local tab position in its
                // Index, which is wrong now that the chip reads the global rank. Old files get a
                // fresh name, so they are ignored automatically instead of poisoning every chip.
                // The range lands in the name because a range IS a different answer to the same
                // question: without it every range would overwrite the last one read.
                await DataCacheService.SaveData(data, TopAnimeFileName(type, rangeIndex), "");
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<TopAnimeData>> RetrieveTopAnimeData(TopAnimeType type, int rangeIndex = -1)
        {
            try
            {
                // See SaveTopAnimeData for why this moved off v2: position-in-tab was not the
                // global ranking, and old files with that baked in are invisible now.
                return await DataCacheService.RetrieveData<List<TopAnimeData>>(TopAnimeFileName(type, rangeIndex), "", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        private static string TopAnimeFileName(TopAnimeType type, int rangeIndex) =>
            rangeIndex >= 0
                ? $"top_{type}_r{rangeIndex}_{Comm.ContentFilter.CacheTag}_v4.json"
                : $"top_{type}_{Comm.ContentFilter.CacheTag}_v5.json";

        private static string TopMangaFileName(MangaTopType type, int rangeIndex) =>
            rangeIndex >= 0
                ? $"topmanga_{type}_r{rangeIndex}_{Comm.ContentFilter.CacheTag}_v5.json"
                : $"topmanga_{type}_{Comm.ContentFilter.CacheTag}_v6.json";

        /// <summary>
        ///     Persists one of the Top manga lists. Awaited for the same reason as the anime one: a
        ///     fire and forget write lands whenever it lands.
        /// </summary>
        public static async Task SaveTopMangaData(List<TopAnimeData> data, MangaTopType type, int rangeIndex = -1)
        {
            try
            {
                // Same global-rank semantics change as Top anime: bumped off the file name that was
                // saved under the old, local-tab-position meaning.
                await DataCacheService.SaveData(data, TopMangaFileName(type, rangeIndex), "");
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<TopAnimeData>> RetrieveTopMangaData(MangaTopType type, int rangeIndex = -1)
        {
            try
            {
                return await DataCacheService.RetrieveData<List<TopAnimeData>>(TopMangaFileName(type, rangeIndex), "", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        /// <summary>
        ///     Persists the Adapted to anime list. Awaited for the same reason as the Top ones.
        /// </summary>
        public static async Task SaveAdaptedToAnimeData(List<TopAnimeData> data, MangaAdaptedType type)
        {
            try
            {
                await DataCacheService.SaveData(data, $"adapted_{type}_data.json", "");
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<TopAnimeData>> RetrieveAdaptedToAnimeData(MangaAdaptedType type)
        {
            try
            {
                return await DataCacheService.RetrieveData<List<TopAnimeData>>($"adapted_{type}_data.json", "", 14);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region MalToHum

        public static async Task SaveHumMalIdDictionary()
        {
            try
            {
                //await DataCacheService.SaveData(AnimeDetailsHummingbirdQuery.MalToHumId, "mal_to_hum.json", "");
            }
            catch (Exception)
            {
                //ignored
            }
        }

        public static async void RetrieveHumMalIdDictionary()
        {
            var result = new Dictionary<int, int>();
            try
            {
                result = await DataCacheService.RetrieveData<Dictionary<int, int>>("mal_to_hum.json", "", 0);
            }
            catch (Exception)
            {
                result = new Dictionary<int, int>();
            }
            //AnimeDetailsHummingbirdQuery.MalToHumId = result ?? new Dictionary<int, int>();
        }

        #endregion

        #region ProfileData

        public static async void SaveProfileData(string user, ProfileData data)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await DataCacheService.SaveData(data, $"mal_profile_details_{user}.json", "ProfileData");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<ProfileData> RetrieveProfileData(string user)
        {
            try
            {
                return
                    await
                        DataCacheService.RetrieveData<ProfileData>($"mal_profile_details_{user}.json", "ProfileData", 1);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region ArticlesIndex

        public static async void SaveArticleIndexData(ArticlePageWorkMode mode, List<MalNewsUnitModel> data)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await
                        DataCacheService.SaveData(data,
                            mode == ArticlePageWorkMode.Articles ? "mal_article_index_v2.json" : "mal_news_index_v2.json",
                            "Articles");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<List<MalNewsUnitModel>> RetrieveArticleIndexData(ArticlePageWorkMode mode)
        {
            try
            {
                return await DataCacheService.RetrieveData<List<MalNewsUnitModel>>(mode == ArticlePageWorkMode.Articles
                    ? "mal_article_index_v2.json"
                    : "mal_news_index_v2.json", "Articles", 1);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        #endregion

        #region ArticlesContent

        public static async void SaveArticleContentData(string title, string htmlData, MalNewsType type)
        {
            try
            {
                await Task.Run(async () =>
                {
                    await
                        DataCacheService.SaveData(htmlData,
                            $"mal_{(type == MalNewsType.Article ? "article" : "news")}_html_{title}.json", "Articles");
                });
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task<string> RetrieveArticleContentData(string title, MalNewsType type)
        {
            try
            {
                return
                    await
                        DataCacheService.RetrieveData<string>(
                            $"mal_{(type == MalNewsType.Article ? "article" : "news")}_html_{title}.json", "Articles", 7);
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
