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

//Okay it's big copy paste... feel free to laugh

namespace MALPlus.XShared.Utils
{
    /// <summary>
    ///     Contains stuff like GlobalScore and air date
    /// </summary>
    public class VolatileDataCache
    {
        public float GlobalScore { get; set; }
        public int DayOfAiring { get; set; }
        public ExactAiringTimeData ExactAiringTime { get; set; }
        public DateTime? LastFailedAiringTimeFetchAttempt { get; set; }
        public List<string> Genres { get; set; }
        public string AirStartDate { get; set; }
        public string TimeTillNextAir { get; set; }
        public DateTime? NextAirUtc { get; set; }
        public DateTime? NextAirFetchedAtUtc { get; set; }
        public string LastKnownStatus { get; set; }
    }

    public static partial class DataCache
    {
        private static readonly IDataCache DataCacheService;
        private static readonly IApplicationDataService ApplicationDataService;
        private static readonly IConnectionInfoProvider ConnectionInfoProvider;

        static DataCache()
        {
            DataCacheService = ResourceLocator.DataCacheService;
            ApplicationDataService = ResourceLocator.ApplicationDataService;
            ConnectionInfoProvider = ResourceLocator.ConnectionInfoProvider;
            LoadVolatileData();
            RetrieveHumMalIdDictionary();
        }

        public static async Task ClearApiRelatedCache()
        {
			await DataCacheService.ClearApiRelatedCache();
            _volatileDataCache.Clear();
        }

        public static async Task ClearAnimeListData()
        {
            await DataCacheService.ClearAnimeListData();
        }

        public static async Task SaveDataRoaming<T>(T data, string filename)
        {
            try
            {
                await DataCacheService.SaveDataRoaming(data, filename);
            }
            catch (Exception)
            {
                //magic
            }
        }

        public static async Task SaveData<T>(T data, string filename, string targetFolder)
        {
            await DataCacheService.SaveData(data, filename,targetFolder);
        }

        public static async Task<T> RetrieveData<T>(string filename, string originFolder, int expiration)
        {
            return await DataCacheService.RetrieveData<T>(filename, originFolder, expiration);
        }

        public static async Task<T> RetrieveDataRoaming<T>(string filename,int expiration)
        {
            try
            {
                return await DataCacheService.RetrieveDataRoaming<T>(filename, expiration);
            }
            catch (Exception)
            {
                //No file
            }
            return default(T);
        }





    }
}

