using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    public class AiringInfoProvider : IAiringInfoProvider
    {
        private const string UpdateStorakeKey = "AiringInfoProviderLastUpdateDate";
        //v2: the stored episode timestamps used to be written through a local-time conversion,
        //so every cached entry carried a date shifted by the device UTC offset. New name drops them.
        private const string CacheFileName = "airing_data_v2.json";

        private readonly IDataCache _dataCache;
        private readonly IApplicationDataService _applicationDataService;

        private List<AiringData> _airingData;
        private Task _initTask;
        private List<AiringData> AiringShows
        {
            get { return _airingData; }
            set
            {
                _airingData = value;
                _lookupDictionary =
                    new NullDictionary<int, AiringData>(
                        value.ToDictionary(data => data.MalId, data => data));
            }
        }

        private NullDictionary<int, AiringData> _lookupDictionary;

        public AiringInfoProvider(IDataCache dataCache,
            IApplicationDataService applicationDataService )
        {
            _dataCache = dataCache;
            _applicationDataService = applicationDataService;
        }

        private const string MandatoryRefreshKey = "AiringMandatoryLastRefresh";
        private const string ScheduleTimeZoneKey = "AiringScheduleTimeZone";
        private bool _networkRefreshedOnce;

        public Task Init(bool cacheOnly, bool force = false)
        {
            if (force)
            {
                _airingData = null;
                _initTask = null;
            }
            if (_airingData != null && (cacheOnly || _networkRefreshedOnce))
                return Task.CompletedTask;
            //dedupe: let concurrent callers (startup + calendar) share one in-flight fetch
            if (_initTask != null && (cacheOnly || _networkRefreshedOnce))
                return _initTask;
            _initTask = InitCore(cacheOnly, force);
            return _initTask;
        }

        private async Task InitCore(bool cacheOnly, bool force = false)
        {
            if(!force && _airingData != null)
                return;

            // The declared next air dates are read from disk before anything else so a cold start
            // can show a countdown without waiting on the network.
            if (_nextAirFetchedAtUtc == DateTime.MinValue)
                await LoadDeclaredNextAirCacheAsync();

            List<AiringData> data = null;
            try
            {
                data = await _dataCache.RetrieveData<List<AiringData>>(CacheFileName, null, 0);
            }
            catch (Exception)
            {
                data = null;
            }

            var currentZone = CalendarTimeZone.ResolveIanaId();
            var cachedZone = _applicationDataService[ScheduleTimeZoneKey] as string;
            var zoneChanged = !string.Equals(cachedZone, currentZone, StringComparison.Ordinal);

            var lastUpdate = _applicationDataService[UpdateStorakeKey];
            var fresh = !force && !zoneChanged && lastUpdate != null &&
                        DateTime.Now - DateTime.FromBinary((long) lastUpdate) < TimeSpan.FromHours(8);

            //self-heal: a cache persisted from the legacy feed only carries mal_id+episodes
            //(no titles/images). Treat it as stale so we try to re-fetch the full schedules data.
            var oldSchema = data != null && data.Any() && data.All(x => string.IsNullOrEmpty(x.Title));
            var needsScores = data != null && data.Any() && data.All(x => x.Score <= 0);

            if (data != null && data.Any() && fresh && !oldSchema && !needsScores)
            {
                ApplyData(data, startNetworkWarm: !cacheOnly);
                if (!cacheOnly)
                    _networkRefreshedOnce = true;
                return;
            }

            // Stale cache: publish it NOW (stale-not-blank) so the calendar and the countdowns
            // have ids, titles and images within milliseconds. Holding `_airingData` null for the
            // whole refetch below is what made the first calendar open of the day wait out the
            // network bound before it could build anything.
            if (data != null && data.Any() && !oldSchema)
                ApplyData(data, startNetworkWarm: !cacheOnly);

            try
            {
                if (!cacheOnly)
                {
                    _networkRefreshedOnce = true;
                    var schedulesTask = new AnimeSchedulesQuery().GetScheduleAsync();
                    var completed = await Task.WhenAny(schedulesTask, Task.Delay(15000));
                    if (completed == schedulesTask)
                    {
                        var schedulesData = await schedulesTask;
                        if (schedulesData != null && schedulesData.Any())
                        {
                            data = schedulesData;
                            _applicationDataService[UpdateStorakeKey] = DateTime.Now.ToBinary();
                            _applicationDataService[ScheduleTimeZoneKey] = currentZone;
                            try { _applicationDataService["AiringMandatoryLastRefresh"] = DateTime.UtcNow.ToString("O"); } catch { }
                            try { await _dataCache.SaveData(data, CacheFileName, null); } catch (Exception) { }
                        }
                    }
                    // timeout or empty/failed refetch -> keep the stale cache we read above
                }
            }
            catch (Exception)
            {
                // network/refetch failure -> keep whatever cache we already read (stale-not-blank)
            }

            if (data == null || !data.Any())
            {
                AiringShows = new List<AiringData>();
                InitializationSuccess = false;
                return;
            }

            ApplyData(data, startNetworkWarm: !cacheOnly);
            if (!cacheOnly)
                _networkRefreshedOnce = true;
            try { AiringsUpdated?.Invoke(); } catch { }
        }

        private void ApplyData(List<AiringData> data, bool startNetworkWarm = true)
        {
            foreach (var airingData in data)
            {
                if (airingData.Episodes != null)
                    airingData.Episodes = airingData.Episodes.OrderBy(episode => episode.Timestamp).ToList();
            }
            AiringShows = data.GroupBy(x => x.MalId).Select(g => g.First()).ToList();
            InitializationSuccess = true;
            if (startNetworkWarm)
                WarmDeclaredNextAirsInBackground();
        }

        #region Real next air dates

        private const string NextAirCacheFile = "anilist_next_air_v1.json";
        private const string NextAirEpisodesCacheFile = "anilist_next_air_episodes_v1.json";
        private const string NextAirUpdatedKey = "AiringInfoProviderNextAirLastUpdate";

        /// <summary>
        ///     malId -> the next episode date AniList declares, in UTC.
        ///     <para>
        ///     A series that AniList has no next episode for is simply absent. That absence is the
        ///     answer, not a gap to be filled from the weekly slot: MyAnimeList reports a slot for
        ///     every airing series and no next episode at all, and treating the slot as a schedule
        ///     is what produced countdowns for chapters nobody had announced.
        ///     </para>
        /// </summary>
        private Dictionary<int, DateTime> _nextAirByMalId = new();
        private Dictionary<int, int> _nextAirEpisodeByMalId = new();
        private readonly object _nextAirMapLock = new();
        private DateTime _nextAirFetchedAtUtc = DateTime.MinValue;
        private readonly SemaphoreSlim _nextAirGate = new(1, 1);

        /// <summary>
        ///     Records that a series is wanted and makes sure a fetch happens for it, batching every
        ///     request that arrives in the same moment into one call.
        ///     <para>
        ///     Every countdown in the app asks for its own series, and a screen asks for a dozen at
        ///     once. Fetching per ask is both wasteful and, past a handful of series, refused
        ///     outright: AniList starts answering 429 well before a season's worth is done, and a
        ///     refusal is indistinguishable from a series with no announced episode, so the entries
        ///     that lost the race quietly fell back to a cadence nobody had announced. Waiting a
        ///     moment before going out is what turns a screenful of simultaneous asks into one
        ///     request, and it is why this lives here rather than in each screen.
        ///     </para>
        /// </summary>
        public Task RequestDeclaredNextAir(int malId)
        {
            if (malId <= 0)
                return Task.CompletedTask;

            lock (_nextAirPendingLock)
            {
                if (_nextAirKnown(malId))
                    return Task.CompletedTask;

                if (_nextAirWaiters.TryGetValue(malId, out var existing))
                    return existing.Task;

                var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _nextAirWaiters[malId] = waiter;
                _nextAirPending.Add(malId);

                if (!_nextAirFlushScheduled)
                {
                    _nextAirFlushScheduled = true;
                    _ = FlushPendingDeclaredAirsAsync();
                }

                // Bounded so a refused or hanging request cannot hold a card's resolution open. The
                // per series fallbacks take over from here.
                return WaitBoundedAsync(waiter.Task);
            }
        }

        private static async Task WaitBoundedAsync(Task inner)
        {
            var finished = await Task.WhenAny(inner, Task.Delay(TimeSpan.FromSeconds(12)));
            if (finished != inner)
                _ = inner.ContinueWith(_ => { }, TaskScheduler.Default);
        }

        private readonly HashSet<int> _nextAirPending = new HashSet<int>();
        private readonly object _nextAirPendingLock = new();
        private bool _nextAirFlushScheduled;

        /// <summary>
        ///     How long to let a screen's requests pile up before spending them. Long enough that a
        ///     grid binding and a page load coalesce, short enough that a single card still gets its
        ///     date while the user is still looking at it.
        /// </summary>
        private static readonly TimeSpan PendingFlushDelay = TimeSpan.FromMilliseconds(250);

        private bool _nextAirKnown(int malId)
        {
            lock (_nextAirMapLock)
            {
                if (!_nextAirEpisodeByMalId.ContainsKey(malId))
                    return false;

                // A date that has already passed is not an answer: the episode aired, and the series'
                // next one is a different date nobody has fetched yet.
                if (_nextAirByMalId.TryGetValue(malId, out var known) && known > DateTime.UtcNow)
                    return true;

                // A series asked about inside the window already counts as answered, even when the
                // answer was "nothing scheduled". Otherwise it would be re-asked on every bind.
                return _nextAirFetchedAtUtc > DateTime.MinValue &&
                       DateTime.UtcNow - _nextAirFetchedAtUtc < TimeSpan.FromHours(8) &&
                       _nextAirAsked.Contains(malId);
            }
        }

        private readonly HashSet<int> _nextAirAsked = new HashSet<int>();

        private async Task FlushPendingDeclaredAirsAsync()
        {
            try
            {
                await Task.Delay(PendingFlushDelay);

                List<int> batch;
                List<TaskCompletionSource<bool>> waiters;
                lock (_nextAirPendingLock)
                {
                    if (_nextAirPending.Count == 0)
                        return;
                    batch = _nextAirPending.ToList();
                    waiters = batch.Select(id => _nextAirWaiters.TryGetValue(id, out var w) ? w : null)
                                   .Where(w => w != null).ToList();
                    _nextAirPending.Clear();
                    foreach (var id in batch)
                        _nextAirWaiters.Remove(id);
                    _nextAirFlushScheduled = false;
                }

                await RefreshDeclaredNextAirAsync(batch);

                // Released only once the request is over, so a caller that reads the table right
                // after this sees its own series rather than whichever ones happened to land first.
                foreach (var waiter in waiters)
                    waiter.TrySetResult(true);
            }
            catch (Exception)
            {
                List<TaskCompletionSource<bool>> waiters;
                lock (_nextAirPendingLock)
                {
                    waiters = _nextAirWaiters.Values.ToList();
                    _nextAirPending.Clear();
                    _nextAirWaiters.Clear();
                    _nextAirFlushScheduled = false;
                }

                foreach (var waiter in waiters)
                    waiter.TrySetResult(false);
            }
        }

        private readonly Dictionary<int, TaskCompletionSource<bool>> _nextAirWaiters = new();

        /// <summary>
        ///     The declared next air date for a series, or null when there is none to believe.
        /// </summary>
        public bool TryGetDeclaredNextAirDate(int malId, out DateTime dateUtc)
        {
            lock (_nextAirMapLock)
                return _nextAirByMalId.TryGetValue(malId, out dateUtc);
        }

        /// <summary>
        ///     Fetches the declared next air dates for the given series and returns how many dates
        ///     were learned.
        ///     <para>
        ///     The window is a cache for what has been answered, not a wall in front of the service.
        ///     A series holding a date still ahead, and a series already asked about inside the
        ///     window, are both skipped; anything else, including one whose date has passed, goes
        ///     out. Sharing one timestamp across every caller used to mean the first one paid and
        ///     the rest were told "not yet" against an empty table, and every series on screen then
        ///     looked like it had no announced episode.
        ///     </para>
        /// </summary>
        public async Task<int> RefreshDeclaredNextAirAsync(IEnumerable<int> malIds, bool force = false)
        {
            var ids = malIds?.Where(id => id > 0).Distinct().ToList();
            if (ids == null || ids.Count == 0)
                return 0;

            var now = DateTime.UtcNow;

            // Answered before the gate is taken: when the table already holds the answer, waiting
            // behind a fetch in flight only to answer "nothing to do" is what put a whole warm-up's
            // latency in front of the calendar. The answer is re-checked under the gate below, so a
            // race between callers cannot fetch the same series twice.
            if (!HasWanted(ids, force, now))
                return 0;

            await _nextAirGate.WaitAsync();
            try
            {
                var window = TimeSpan.FromHours(8);
                bool withinWindow;
                List<int> wanted;
                lock (_nextAirMapLock)
                {
                    withinWindow = _nextAirFetchedAtUtc > DateTime.MinValue &&
                                   now - _nextAirFetchedAtUtc < window;
                    wanted = ids
                        .Where(id => !_nextAirByMalId.TryGetValue(id, out var known) || known <= now || !_nextAirEpisodeByMalId.ContainsKey(id))
                        .Where(id => force || !withinWindow || !_nextAirAsked.Contains(id) || !_nextAirEpisodeByMalId.ContainsKey(id))
                        .ToList();
                    foreach (var id in ids)
                        _nextAirAsked.Add(id);
                }

                if (wanted.Count == 0)
                    return 0;

                var fetched = await AniListAiringQuery.GetNextAiringInfoAsync(wanted);
                if (fetched == null || fetched.Count == 0)
                    return 0;

                lock (_nextAirMapLock)
                {
                    foreach (var pair in fetched)
                    {
                        // A batched request can answer the same series twice, once with a schedule
                        // and once without, and the bare one can come back first: AniList returned
                        // JoJo's two entries that way, and keeping the first left the series looking
                        // like it had no announced episode. The query drops those on the way in;
                        // this is the belt to that pair of braces.
                        _nextAirByMalId[pair.Key] = pair.Value.NextAirUtc;
                        if (pair.Value.NextEpisodeNumber.HasValue)
                            _nextAirEpisodeByMalId[pair.Key] = pair.Value.NextEpisodeNumber.Value;
                        else
                            _nextAirEpisodeByMalId[pair.Key] = 0;
                    }

                    // A passed date is dropped rather than kept: it is not a schedule any more, and
                    // keeping it makes the entry look answered forever instead of asked again.
                    foreach (var id in ids)
                    {
                        if (_nextAirByMalId.TryGetValue(id, out var stale) && stale <= now)
                        {
                            _nextAirByMalId.Remove(id);
                            _nextAirEpisodeByMalId.Remove(id);
                        }
                    }

                    // For any wanted ID not returned by AniList, mark it as checked (0) so we don't spam AniList
                    foreach (var id in wanted)
                    {
                        if (!_nextAirEpisodeByMalId.ContainsKey(id))
                            _nextAirEpisodeByMalId[id] = 0;
                    }
                }

                _nextAirFetchedAtUtc = now;
                try { _applicationDataService[NextAirUpdatedKey] = now.ToBinary(); } catch { }
                try
                {
                    Dictionary<int, DateTime> snapshot;
                    Dictionary<int, int> epSnapshot;
                    lock (_nextAirMapLock)
                    {
                        snapshot = new Dictionary<int, DateTime>(_nextAirByMalId);
                        epSnapshot = new Dictionary<int, int>(_nextAirEpisodeByMalId);
                    }
                    await _dataCache.SaveData(snapshot, NextAirCacheFile, null);
                    await _dataCache.SaveData(epSnapshot, NextAirEpisodesCacheFile, null);
                }
                catch { }

                if (fetched.Count > 0)
                {
                    NotifyUpdated();
                    SettingsViewModelBase.RefreshAllLoadedCards(refreshTitles: false);
                }

                return fetched.Count;
            }
            catch (Exception)
            {
                // AniList unreachable: keep the dates already known.
                return 0;
            }
            finally
            {
                _nextAirGate.Release();
            }
        }

        /// <summary>
        ///     Read-only check of whether any of the series still have no answer, using the same
        ///     rules as the wanted list inside the refresh.
        /// </summary>
        private bool HasWanted(List<int> ids, bool force, DateTime now)
        {
            lock (_nextAirMapLock)
            {
                var withinWindow = _nextAirFetchedAtUtc > DateTime.MinValue &&
                                   now - _nextAirFetchedAtUtc < TimeSpan.FromHours(8);
                foreach (var id in ids)
                {
                    if (_nextAirByMalId.TryGetValue(id, out var known) && known > now && _nextAirEpisodeByMalId.ContainsKey(id))
                        continue;
                    if (!force && withinWindow && _nextAirAsked.Contains(id) && _nextAirEpisodeByMalId.ContainsKey(id))
                        continue;
                    return true;
                }

                return false;
            }
        }

        private int _declaredWarmStarted;

        /// <summary>
        ///     Fetches the declared dates for the whole schedule once per process, off the caller's
        ///     path. The calendar decides what is on a day from this table, and paying for a season's
        ///     worth of chunks on the calendar's own open is what made it slow; by the time the
        ///     screen is opened the table is usually already filled.
        /// </summary>
        private void WarmDeclaredNextAirsInBackground()
        {
            if (Interlocked.Exchange(ref _declaredWarmStarted, 1) == 1)
                return;
            _ = Task.Run(async () =>
            {
                try
                {
                    var ids = GetAllAiringIds().ToList();
                    if (ids.Count > 0)
                        await RefreshDeclaredNextAirAsync(ids);
                }
                catch (Exception)
                {
                    // The calendar asks again on its own open.
                }
            });
        }

        /// <summary>
        ///     Reads the cached dates so a cold start can show a countdown before the network is
        ///     touched.
        /// </summary>
        private async Task LoadDeclaredNextAirCacheAsync()
        {
            try
            {
                var raw = _applicationDataService[NextAirUpdatedKey];
                if (raw != null)
                    _nextAirFetchedAtUtc = DateTime.FromBinary(Convert.ToInt64(raw));

                var datesTask = _dataCache.RetrieveData<Dictionary<int, DateTime>>(NextAirCacheFile, null, 0);
                var episodesTask = _dataCache.RetrieveData<Dictionary<int, int>>(NextAirEpisodesCacheFile, null, 0);
                await Task.WhenAll(datesTask, episodesTask);
                var cached = await datesTask;
                if (cached != null && cached.Count > 0)
                {
                    lock (_nextAirMapLock)
                    {
                        foreach (var pair in cached)
                            _nextAirByMalId[pair.Key] = pair.Value;
                    }
                }

                var cachedEps = await episodesTask;
                if (cachedEps != null && cachedEps.Count > 0)
                {
                    lock (_nextAirMapLock)
                    {
                        foreach (var pair in cachedEps)
                        {
                            if (pair.Value > 0)
                                _nextAirEpisodeByMalId[pair.Key] = pair.Value;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // No cache, or one written by a build that stored it differently.
            }
        }

        #endregion

        /// <summary>
        ///     Preview-only: registers a synthetic next-episode number for a
        ///     fictive MAL id so a sample card can render its aired-episode
        ///     badge (Visual Setup's detailed-list preview). The id must be
        ///     outside the real MAL range and the registration removed when
        ///     the preview goes away (UnregisterPreviewNextEpisode).
        /// </summary>
        public void RegisterPreviewNextEpisode(int malId, int nextEpisodeNumber)
        {
            lock (_nextAirMapLock)
            {
                _nextAirEpisodeByMalId[malId] = nextEpisodeNumber;
            }
        }

        public void UnregisterPreviewNextEpisode(int malId)
        {
            lock (_nextAirMapLock)
            {
                _nextAirEpisodeByMalId.Remove(malId);
            }
        }

        /// <summary>Returns the next upcoming episode number (1-based) when known.</summary>
        public bool TryGetNextEpisodeNumber(int id, out int episode)
        {
            episode = 0;
            lock (_nextAirMapLock)
            {
                if (_nextAirEpisodeByMalId.TryGetValue(id, out var nextEp) && nextEp > 0)
                {
                    episode = nextEp;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetCurrentEpisode(int id, out int episode, DateTime? forDay = null)
        {
            episode = 0;
            lock (_nextAirMapLock)
            {
                if (_nextAirEpisodeByMalId.TryGetValue(id, out var nextEp) && nextEp > 0)
                {
                    var airedEp = nextEp - 1;
                    if (airedEp <= 0)
                        return false;
                    episode = airedEp;
                    return true;
                }
            }

            if (_lookupDictionary == null) return false;
            var currentTimestamp = Utilities.ConvertToUnixTimestamp(DateTime.UtcNow);
            var data = _lookupDictionary[id];
            if (data == null)
                return false;

            try
            {
                if (forDay == null)
                {
                    episode = GetCurrentEpisode(data,currentTimestamp);
                }
                else
                {
                    var todaysMatch =
                        data.Episodes.FirstOrDefault(ep => CalendarTimeZone.ToZoneDayOfYear(
                                                               Utilities.ConvertFromUnixTimestamp(ep.Timestamp),
                                                               CalendarTimeZone.Resolved) == forDay.Value.DayOfYear);
                    if (todaysMatch != null)
                        episode = todaysMatch.EpisodeNumber;
                    else
                        episode = GetCurrentEpisode(data, currentTimestamp);

                }

                if (episode <= 0)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }
            return true;
        }

        public bool TryGetLastEpisode(int id, out int ep)
        {
            if (_lookupDictionary == null) { ep = 0; return false; }
            var data = _lookupDictionary[id];
            if (data?.Episodes == null || !data.Episodes.Any())
            {
                ep = 0;
                return false;
            }

            ep = data.Episodes.Max(episode => episode.EpisodeNumber);

            return true;
        }

        private int GetCurrentEpisode(AiringData data, int currentTimestamp)
        {
            var next = data.Episodes.FirstOrDefault(ep => ep.Timestamp >= currentTimestamp);
            if (next != null)
                return next.EpisodeNumber - 1;

            if (data.Episodes.Last().Timestamp < currentTimestamp)
            {
                return data.Episodes.Last().EpisodeNumber;
            }

            return 0;
        }

        public bool TryGetEpisodeOnLocalDay(int malId, DateTime localDay, out DateTime dateUtc, out bool hasEntry)
        {
            dateUtc = DateTime.MinValue;
            hasEntry = false;
            try
            {
                if (_lookupDictionary == null)
                    return false;
                var data = _lookupDictionary[malId];
                if (data == null)
                    return false;
                hasEntry = true;

                // Legacy feeds carried dated episodes; honour them when present.
                if (data.Episodes != null && data.Episodes.Count > 0)
                {
                    var match = data.Episodes.FirstOrDefault(ep =>
                        CalendarTimeZone.ToZone(Utilities.ConvertFromUnixTimestamp(ep.Timestamp),
                            CalendarTimeZone.Resolved).Date == localDay.Date);
                    if (match != null)
                    {
                        dateUtc = Utilities.ConvertFromUnixTimestamp(match.Timestamp);
                        return true;
                    }
                }

                // Current feed: no dated episodes, only the weekly slot in the
                // calendar zone (the feed is fetched with time_zone=resolved).
                // BroadcastDay is stored as a Monday-based index cast to
                // DayOfWeek (Monday=0 in AnimeSchedulesQuery.DayNames), so the
                // real weekday is one step up from the stored enum value.
                if (data.BroadcastDay.HasValue && data.BroadcastTime.HasValue)
                {
                    var slotWeekday = (DayOfWeek)(((int)data.BroadcastDay.Value + 1) % 7);
                    if (slotWeekday == localDay.DayOfWeek)
                    {
                        var localInstant = DateTime.SpecifyKind(localDay.Date.Add(data.BroadcastTime.Value), DateTimeKind.Unspecified);
                        dateUtc = TimeZoneInfo.ConvertTimeToUtc(localInstant, CalendarTimeZone.Resolved);
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public bool TryGetNextAirDate(int id, DateTime forDay, out DateTime date)
        {
            date = DateTime.MinValue;
            try
            {
                // Where the real next episode lands, not where the weekly slot would.
                // Checked first so series not present in MAL's static schedule still resolve their verified date.
                if (TryGetDeclaredNextAirDate(id, out var declared) &&
                    (declared > DateTime.UtcNow || AirTimeUtils.IsInAiringWindow(declared, DateTime.UtcNow)))
                {
                    date = declared;
                    return true;
                }
            }
            catch { }

            if (_lookupDictionary == null) return false;

            var data = _lookupDictionary[id];
            if (data == null)
                return false;

            try
            {
                if (data.Episodes == null || data.Episodes.Count == 0)
                    return false;

                var todaysMatch =
                    data.Episodes.FirstOrDefault(ep => CalendarTimeZone.ToZoneDayOfYear(
                                                           Utilities.ConvertFromUnixTimestamp(ep.Timestamp),
                                                           CalendarTimeZone.Resolved) == forDay.DayOfYear);
                if (todaysMatch != null)
                    date = Utilities.ConvertFromUnixTimestamp(todaysMatch.Timestamp);
                else
                {
                    var currentTimestamp = Utilities.ConvertToUnixTimestamp(DateTime.UtcNow);
                    var next = data.Episodes.FirstOrDefault(ep => ep.Timestamp >= currentTimestamp);
                    if (next != null)
                        date = Utilities.ConvertFromUnixTimestamp(next.Timestamp);
                    else if (data.Episodes.Last().Timestamp < currentTimestamp)
                    {
                        date = Utilities.ConvertFromUnixTimestamp(data.Episodes.Last().Timestamp);
                    }

                }
                if (date == DateTime.MinValue)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        public bool TryGetAiringDay(int id, out DayOfWeek day)
        {
            day = DayOfWeek.Monday;
            if (_lookupDictionary == null) return false;
            var data = _lookupDictionary[id];
            if (data == null)
                return false;

            // The weekday comes from the real next episode when there is one, because that is the
            // day it will actually air; the weekly slot is only a fallback for a series whose date
            // nobody has published. A slot read as gospel is how a series that moved its broadcast
            // day kept being filed under the old one.
            if (TryGetDeclaredNextAirDate(id, out var declared))
            {
                day = CalendarTimeZone.ToZoneDay(declared, CalendarTimeZone.Resolved);
                return true;
            }

            if (data.BroadcastDay.HasValue)
            {
                // BroadcastDay is stored as Monday=0..Sunday=6 (AnimeSchedulesQuery.DayNames);
                // shift to System.DayOfWeek (Sunday=0..Saturday=6) to match TryGetEpisodeOnLocalDay.
                day = (DayOfWeek)(((int)data.BroadcastDay.Value + 1) % 7);
                return true;
            }

            if (data.Episodes == null || !data.Episodes.Any())
                return false;

            //MAL publishes the broadcast slot in JST, but the weekday an entry is filed under has
            //to be the one the viewer is actually on, so this follows the chosen calendar zone.
            day = CalendarTimeZone.ToZoneDay(
                Utilities.ConvertFromUnixTimestamp(data.Episodes[0].Timestamp), CalendarTimeZone.Resolved);

            return true;
        }

        public IEnumerable<int> GetAllAiringIds()
        {
            if (_airingData == null)
                yield break;
            foreach (var data in _airingData)
            {
                if (data != null)
                    yield return data.MalId;
            }
        }

        public bool HasAiringEntry(int id)
        {
            if (_lookupDictionary == null) return false;
            return _lookupDictionary.ContainsKey(id);
        }

        public bool TryGetEntry(int id, out AiringData entry)
        {
            if (_lookupDictionary == null) { entry = null; return false; }
            entry = _lookupDictionary[id];
            return entry != null;
        }

        public bool InitializationSuccess { get; set; }
        public event Action AiringsUpdated;
        public void NotifyUpdated() => AiringsUpdated?.Invoke();


        public class Episode
        {
            public int Timestamp { get; set; }
            public int EpisodeNumber { get; set; }
        }


        public class AiringData
        {
            public int MalId { get; set; }
            public float Score { get; set; }
            public List<Episode> Episodes { get; set; }
            public string Title { get; set; }
            public string ImgUrl { get; set; }
            public int Type { get; set; }
            public int AllEpisodes { get; set; }

            /// <summary>
            ///     The weekly broadcast slot, when the schedule endpoint publishes one.
            ///     <para>
            ///     Not marked with JsonProperty: it is filled in by the query that reads the schedule
            ///     endpoint, and it is never serialised into the cached table, so an entry restored
            ///     from disk keeps whatever the query set when it was fetched.
            ///     </para>
            ///     <para>
            ///     This is a position in the week, not a date. It used to be rolled forward into a
            ///     fabricated list of episodes, which is what gave a series a countdown to a chapter
            ///     nobody had announced; it now only answers what weekday the series is associated
            ///     with.
            /// </para>
            public DayOfWeek? BroadcastDay { get; set; }
            public TimeSpan? BroadcastTime { get; set; }
        }

        class NullDictionary<TKey, TVal> : Dictionary<TKey, TVal>
        {
            public NullDictionary()
            {

            }

            public NullDictionary(Dictionary<TKey,TVal> source)
            {
                foreach (var val in source)
                {
                    Add(val.Key,val.Value);
                }
            }

            public new TVal this[TKey key]
            {
                get
                {
                    if(ContainsKey(key))
                        return base[key];
                    return default(TVal);
                }
                set => base[key] = value;
            }
        }
    }
}
