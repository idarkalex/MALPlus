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
        #region UserData

        public static async Task SaveDataForUser(string user, IEnumerable<ILibraryData> data, AnimeListWorkModes mode)
        {
            if (!Settings.IsCachingEnabled)
                return;
            try
            {
                if (mode == AnimeListWorkModes.Anime)
                {
                    await DataCacheService.SaveData(
                        new Tuple<DateTime, IEnumerable<AnimeLibraryItemData>>(DateTime.UtcNow,
                            data.Select(item => item as AnimeLibraryItemData)),
                        $"anime_data_v2_{user.ToLower()}.json", "");
                }
                else
                {
                    await DataCacheService.SaveData(
                        new Tuple<DateTime, IEnumerable<MangaLibraryItemData>>(DateTime.UtcNow,
                            data.Select(item => item as MangaLibraryItemData)),
                        $"manga_data_v2_{user.ToLower()}.json", "");
                }
            }
            catch (Exception)
            {
                //
            }
        }

        /// <summary>
        ///     Always returns the cached library if present on disk (even when past
        ///     <see cref="Settings.CachePersitence" />), together with a flag indicating
        ///     whether a background network refresh is needed. Used on daily cold starts
        ///     so Discover renders immediately instead of blocking on a multi-page MAL fetch.
        /// </summary>
        public static async Task<(List<ILibraryData> Items, bool IsStale)> RetrieveLibraryWithStalenessAsync(
            string user, AnimeListWorkModes mode)
        {
            if (!Settings.IsCachingEnabled || string.IsNullOrWhiteSpace(user))
                return (null, true);
            try
            {
                if (mode == AnimeListWorkModes.Anime)
                {
                    var jsonObj = await DataCacheService
                        .RetrieveData<Tuple<DateTime, List<AnimeLibraryItemData>>>(
                            $"anime_data_v2_{user.ToLower()}.json", "", 0)
                        .ConfigureAwait(false);
                    if (jsonObj?.Item2 == null || jsonObj.Item2.Count == 0)
                        return (null, true);

                    var stale = !CheckForOldData(jsonObj.Item1);
                    if (!stale &&
                        (!jsonObj.Item2.Any(x => !string.IsNullOrEmpty(x.AirStartDate)) ||
                         !jsonObj.Item2.Any(x => x.Genres != null && x.Genres.Count > 0)))
                    {
                        stale = true;
                    }

                    var decoded = new List<ILibraryData>(jsonObj.Item2.Count);
                    foreach (var item in jsonObj.Item2)
                        decoded.Add(item);
                    return (decoded, stale);
                }
                else
                {
                    var jsonObj = await DataCacheService
                        .RetrieveData<Tuple<DateTime, List<MangaLibraryItemData>>>(
                            $"manga_data_v2_{user.ToLower()}.json", "", 0)
                        .ConfigureAwait(false);
                    if (jsonObj?.Item2 == null || jsonObj.Item2.Count == 0)
                        return (null, true);

                    var stale = !CheckForOldData(jsonObj.Item1);
                    var decoded = new List<ILibraryData>(jsonObj.Item2.Count);
                    foreach (var item in jsonObj.Item2)
                        decoded.Add(item);
                    return (decoded, stale);
                }
            }
            catch
            {
                return (null, true);
            }
        }

        public static async Task<List<ILibraryData>> RetrieveDataForUser(string user, AnimeListWorkModes mode,
            bool ignoreExpiration = false)
        {
            if (!Settings.IsCachingEnabled)
                return null;
            try
            {
                var decoded = new List<ILibraryData>();
                if (mode == AnimeListWorkModes.Anime)
                {
                    var jsonObj =
                        await
                            DataCacheService.RetrieveData<Tuple<DateTime, List<AnimeLibraryItemData>>>(
                                $"anime_data_v2_{user.ToLower()}.json",
                                "", 0);
                    if (jsonObj?.Item2 == null)
                        return null;
                    if (!ignoreExpiration && !CheckForOldData(jsonObj.Item1))
                    {
                        return null;
                    }
                    if (!ignoreExpiration && jsonObj.Item2.Count > 0 &&
                        (!jsonObj.Item2.Any(x => !string.IsNullOrEmpty(x.AirStartDate)) ||
                         !jsonObj.Item2.Any(x => x.Genres != null && x.Genres.Count > 0)))
                    {
                        // Cache is from an older schema without air start dates or genres: trigger a live refresh in background
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await new Comm.LibraryListQuery(user, mode).GetLibrary(true, silentOnFailure: true);
                            }
                            catch { }
                        });
                    }
                    decoded.AddRange(jsonObj.Item2.Select(item => item as ILibraryData));
                }
                else
                {
                    var jsonObj =
                        await
                            DataCacheService.RetrieveData<Tuple<DateTime, List<MangaLibraryItemData>>>(
                                $"manga_data_v2_{user.ToLower()}.json",
                                "", 0);
                    if (jsonObj?.Item2 == null)
                        return null;
                    if (!ignoreExpiration && !CheckForOldData(jsonObj.Item1))
                    {
                        return null;
                    }
                    decoded.AddRange(jsonObj.Item2.Select(item => item as ILibraryData));
                }

                return decoded;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool CheckForOldData(DateTime timestamp)
        {
            if (!ConnectionInfoProvider.HasInternetConnection)
                return true;

            var utcTimestamp = timestamp.Kind == DateTimeKind.Utc
                ? timestamp
                : timestamp.ToUniversalTime();
            var diff = DateTime.UtcNow.Subtract(utcTimestamp);
            var roamingUpdate = ApplicationDataService[RoamingDataTypes.LastLibraryUpdate] as long?;
            if (diff.TotalSeconds > Settings.CachePersitence ||
                (roamingUpdate != null && utcTimestamp < DateTime.FromBinary(roamingUpdate.Value).ToUniversalTime()))
                return false;
            return true;
        }

        #endregion

        #region SeasonData

        /// <summary>
        ///     Persists one season's rows.
        /// </summary>
        /// <remarks>
        ///     Awaited, where this was <c>async void</c> and nobody waited. The season cache is the
        ///     one that decides whether a season costs eight requests or none, so a write that had
        ///     not landed by the next read simply meant paying for the season again.
        /// </remarks>
        public static async Task SaveSeasonalData(List<SeasonalAnimeData> data, string tag)
        {
            try
            {
                await DataCacheService.SaveData(data, $"seasonal_data{tag}_v3.json", "");
            }
            catch (Exception)
            {
                // file replace exception?
            }
        }

        public static async Task<List<SeasonalAnimeData>> RetrieveSeasonalData(string tag)
        {
            try
            {
                return
                    await
                        DataCacheService.RetrieveData<List<SeasonalAnimeData>>(
                            $"seasonal_data{tag}_v3.json", "", 7);
            }
            catch (Exception)
            {
                //No file
            }
            return null;
        }

        /// <summary>
        ///     Reads a season's rows even when the entry has expired.
        /// </summary>
        /// <remarks>
        ///     For seasons that have already finished, where the contents cannot change: an old file
        ///     is not stale data there, it IS the data. Needed because the normal read returns nothing
        ///     once the seven days are up, which is what made a finished season disappear every week
        ///     and re-download in full on the next visit. An expiry of zero rather than a second read
        ///     of the file, so the deserialiser stays the one the normal path uses.
        /// </remarks>
        public static async Task<List<SeasonalAnimeData>> RetrieveSeasonalDataIgnoringExpiry(string tag)
        {
            try
            {
                return await DataCacheService.RetrieveData<List<SeasonalAnimeData>>(
                    $"seasonal_data{tag}_v3.json", "", 0);
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion
    }
}
