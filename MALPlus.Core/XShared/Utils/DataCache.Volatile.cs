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
        #region VolatileData

        // This was a plain Dictionary while the airing-countdown fan-out wrote to it
        // from background threads and bound getters read it from the UI thread on every
        // traversal. Concurrent read+write on a Dictionary can corrupt its buckets and
        // spin, which is what the ~1s UI-thread stalls with no matching app work were.
        private static readonly ConcurrentDictionary<int, VolatileDataCache> _volatileDataCache =
            new ConcurrentDictionary<int, VolatileDataCache>();

        private static System.Threading.CancellationTokenSource _volatileSaveCts;
        private static readonly object _volatileSaveLock = new object();

        private static async Task LoadVolatileData()
        {
            try
            {
                // Schema is part of the file name, so a build that changes what it stores stops
                // reading the previous build's table at once. Without it a corrected write is
                // invisible for the whole TTL, and every old entry is a lie the app keeps
                // repeating with total confidence.
                var loaded = await DataCacheService.RetrieveData<Dictionary<int, VolatileDataCache>>(
                    "volatile_data_v2.json", "", 0).ConfigureAwait(false);
                if (loaded == null)
                    return;
                foreach (var kvp in loaded)
                    _volatileDataCache.TryAdd(kvp.Key, kvp.Value);
            }
            catch (Exception)
            {
            }
        }

        private static void ScheduleSaveVolatileData()
        {
            System.Threading.CancellationToken token;
            lock (_volatileSaveLock)
            {
                _volatileSaveCts?.Cancel();
                _volatileSaveCts?.Dispose();
                _volatileSaveCts = new System.Threading.CancellationTokenSource();
                token = _volatileSaveCts.Token;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(2000, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                        await SaveVolatileData().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                }
            }, token);
        }

        public static async Task SaveVolatileData()
        {
            try
            {
                await DataCacheService.SaveData(
                    _volatileDataCache.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
                    "volatile_data_v2.json", "");
            }
            catch (Exception)
            {
                //ignored
            }
        }

        private static readonly object _volatileLock = new object();

        public static void RegisterVolatileData(int id, VolatileDataCache data)
        {
            if (data == null)
                return;
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                {
                    //We don't want to lose data here , only anime from seasonal contains genres data.
                    if (data.Genres != null && data.Genres.Count > 0)
                        existing.Genres = data.Genres;
                    if (data.DayOfAiring > 0)
                        existing.DayOfAiring = data.DayOfAiring;
                    if (data.GlobalScore > 0)
                        existing.GlobalScore = data.GlobalScore;
                    if (!string.IsNullOrEmpty(data.AirStartDate))
                        existing.AirStartDate = data.AirStartDate;
                    existing.NextAirFetchedAtUtc = existing.NextAirFetchedAtUtc ?? DateTime.UtcNow;
                }
                else
                {
                    _volatileDataCache[id] = data;
                }

                if (_volatileDataCache.Count > 2000)
                {
                    var toRemove = _volatileDataCache
                        .OrderBy(kv => kv.Value?.NextAirFetchedAtUtc ?? DateTime.MinValue)
                        .Take(_volatileDataCache.Count - 2000)
                        .Select(kv => kv.Key)
                        .ToList();
                    foreach (var key in toRemove)
                        _volatileDataCache.TryRemove(key, out _);
                }
            }
            ScheduleSaveVolatileData();
        }

        public static void UpdateVolatileDataWithExactDate(int id, ExactAiringTimeData data)
        {
            bool changed = false;
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                {
                    existing.ExactAiringTime = data;
                    existing.LastFailedAiringTimeFetchAttempt = null;
                    changed = true;
                }
            }
            if (changed)
                ScheduleSaveVolatileData();
        }

        public static void UpdateVolatileDataAirDay(int id, int day)
        {
            bool changed = false;
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                {
                    existing.DayOfAiring = day;
                    changed = true;
                }
            }
            if (changed)
                ScheduleSaveVolatileData();
        }

        public static void UpdateVolatileDataWithTimeTillNextAir(int id, string timeTillNextAir)
        {
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                    existing.TimeTillNextAir = timeTillNextAir;
                else
                    _volatileDataCache[id] = new VolatileDataCache { TimeTillNextAir = timeTillNextAir };
            }
        }

        public static void UpdateVolatileDataWithNextAir(int id, DateTime? nextAirUtc)
        {
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                {
                    existing.NextAirUtc = nextAirUtc;
                    existing.NextAirFetchedAtUtc = DateTime.UtcNow;
                    if (!nextAirUtc.HasValue)
                        existing.TimeTillNextAir = "";
                }
                else
                {
                    _volatileDataCache[id] = new VolatileDataCache
                    {
                        NextAirUtc = nextAirUtc,
                        NextAirFetchedAtUtc = DateTime.UtcNow
                    };
                }
            }
            ScheduleSaveVolatileData();
        }

        public static void UpdateVolatileData(int id, string status = null, string airStartDate = null, float? globalScore = null)
        {
            lock (_volatileLock)
            {
                if (!_volatileDataCache.TryGetValue(id, out var entry))
                {
                    entry = new VolatileDataCache();
                    _volatileDataCache[id] = entry;
                }
                if (!string.IsNullOrEmpty(status))
                {
                    entry.LastKnownStatus = status;
                    if (!AirTimeUtils.IsCurrentlyAiringStatus(status))
                    {
                        entry.NextAirUtc = null;
                        entry.NextAirFetchedAtUtc = null;
                        entry.TimeTillNextAir = "";
                    }
                }
                if (!string.IsNullOrEmpty(airStartDate))
                    entry.AirStartDate = airStartDate;
                if (globalScore.HasValue && globalScore.Value > 0)
                    entry.GlobalScore = globalScore.Value;
            }
            ScheduleSaveVolatileData();
        }

        public static void UpdateVolatileStatus(int id, string status)
        {
            lock (_volatileLock)
            {
                if (!_volatileDataCache.TryGetValue(id, out var entry))
                {
                    entry = new VolatileDataCache();
                    _volatileDataCache[id] = entry;
                }
                entry.LastKnownStatus = status;
                if (!string.IsNullOrEmpty(status) && !AirTimeUtils.IsCurrentlyAiringStatus(status))
                {
                    entry.NextAirUtc = null;
                    entry.NextAirFetchedAtUtc = null;
                    entry.TimeTillNextAir = "";
                }
            }
            ScheduleSaveVolatileData();
        }

        public static void RegisterVolatileDataAiringTimeFetchFailure(int id)
        {
            lock (_volatileLock)
            {
                if (_volatileDataCache.TryGetValue(id, out var existing))
                    existing.LastFailedAiringTimeFetchAttempt = DateTime.UtcNow;
            }
        }

        public static bool TryRetrieveDataForId(int id, out VolatileDataCache data)
        {
            try
            {
                return _volatileDataCache.TryGetValue(id, out data);
            }
            catch (Exception)
            {
                data = null;
                return false;
            }
        }

        #endregion
    }
}
