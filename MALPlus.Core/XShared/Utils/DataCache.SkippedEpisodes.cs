using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MALPlus.XShared.Utils
{
    public static partial class DataCache
    {
        private const string SkippedEpisodesFile = "skipped_episodes.json";
        private static readonly object SkippedEpisodesLock = new object();
        private static Dictionary<int, HashSet<long>> _skippedEpisodesCache;
        private static int _skippedEpisodesLoaded;

        public static async Task EnsureSkippedEpisodesLoadedAsync()
        {
            if (Volatile.Read(ref _skippedEpisodesLoaded) == 1)
                return;

            Dictionary<int, HashSet<long>> loaded = null;
            try
            {
                loaded = await DataCacheService.RetrieveDataRoaming<Dictionary<int, HashSet<long>>>(SkippedEpisodesFile, 0);
            }
            catch
            {
                // Ignore missing or corrupt local file; start empty.
            }

            lock (SkippedEpisodesLock)
            {
                if (_skippedEpisodesCache == null)
                    _skippedEpisodesCache = loaded ?? new Dictionary<int, HashSet<long>>();
                Volatile.Write(ref _skippedEpisodesLoaded, 1);
            }
        }

        public static bool IsEpisodeSkipped(int animeId, long episodeId)
        {
            if (animeId <= 0 || episodeId <= 0)
                return false;

            lock (SkippedEpisodesLock)
            {
                return _skippedEpisodesCache != null &&
                       _skippedEpisodesCache.TryGetValue(animeId, out var set) &&
                       set.Contains(episodeId);
            }
        }

        public static bool ToggleEpisodeSkipped(int animeId, long episodeId)
        {
            if (animeId <= 0 || episodeId <= 0)
                return false;

            bool isSkippedNow;
            Dictionary<int, HashSet<long>> snapshot;

            lock (SkippedEpisodesLock)
            {
                if (_skippedEpisodesCache == null)
                    _skippedEpisodesCache = new Dictionary<int, HashSet<long>>();

                if (!_skippedEpisodesCache.TryGetValue(animeId, out var set))
                {
                    set = new HashSet<long>();
                    _skippedEpisodesCache[animeId] = set;
                }

                if (set.Contains(episodeId))
                {
                    set.Remove(episodeId);
                    isSkippedNow = false;
                    if (set.Count == 0)
                        _skippedEpisodesCache.Remove(animeId);
                }
                else
                {
                    set.Add(episodeId);
                    isSkippedNow = true;
                }

                snapshot = new Dictionary<int, HashSet<long>>(_skippedEpisodesCache.Count);
                foreach (var kv in _skippedEpisodesCache)
                    snapshot[kv.Key] = new HashSet<long>(kv.Value);
                Volatile.Write(ref _skippedEpisodesLoaded, 1);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await DataCacheService.SaveDataRoaming(snapshot, SkippedEpisodesFile);
                }
                catch
                {
                    // Ignore persistence failures; in-memory state stays intact for this session.
                }
            });

            return isSkippedNow;
        }

        /// <summary>Deep copy of the marked-episodes map, for backup export.</summary>
        public static Dictionary<int, List<long>> GetSkippedEpisodesSnapshot()
        {
            lock (SkippedEpisodesLock)
            {
                if (_skippedEpisodesCache == null)
                    return new Dictionary<int, List<long>>();
                return _skippedEpisodesCache.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            }
        }

        /// <summary>Replaces the marked-episodes map (backup import) and persists it.</summary>
        public static void ReplaceSkippedEpisodes(Dictionary<int, List<long>> data)
        {
            Dictionary<int, HashSet<long>> snapshot;
            lock (SkippedEpisodesLock)
            {
                _skippedEpisodesCache = data == null
                    ? new Dictionary<int, HashSet<long>>()
                    : data.ToDictionary(kv => kv.Key, kv => new HashSet<long>(kv.Value.Where(id => id > 0)));
                Volatile.Write(ref _skippedEpisodesLoaded, 1);
                snapshot = new Dictionary<int, HashSet<long>>(_skippedEpisodesCache.Count);
                foreach (var kv in _skippedEpisodesCache)
                    snapshot[kv.Key] = new HashSet<long>(kv.Value);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await DataCacheService.SaveDataRoaming(snapshot, SkippedEpisodesFile);
                }
                catch { }
            });
        }
    }
}
