using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels
{
    public partial class AnimeItemViewModel
    {
        private string _timeTillNextAirCache;
        private bool _airFetchInFlight;
        /// <summary>
        ///     How many countdown lookups may be in flight at once.
        ///     Four was set when a fetch per rebind was flooding the API, but that flood had two
        ///     other causes that are now fixed on their own: every rebind used to start a new
        ///     lookup for the same entry, and a failure used to be retried immediately. Both are
        ///     gone, guarded by <see cref="_airFetchInFlight" /> and by the five minute failure
        ///     backoff below. With those in place the gate was only buying queueing, not safety,
        ///     and the queue is what the user sees: a countdown that takes ten seconds to appear
        ///     on the last rows of a grid is a request waiting behind a global semaphore, not a
        ///     slow request. Eight keeps a burst bounded while letting a screenful of posters
        ///     resolve in about the time of one request instead of four.
        /// </summary>
        private static readonly SemaphoreSlim AirFetchGate = new SemaphoreSlim(8);
        /// <summary>
        ///     The single source of truth for a countdown pill.
        ///     The grid, the details hero and the related/recommendation chips all resolve through
        ///     this, because they used to be three separate cascades: the hero also considered the
        ///     episode list and the weekly broadcast slot, so it could show a date the cards never
        ///     would, and the chip copy skipped the airing status gate.
        ///     Deliberately reads only the persisted NextAirUtc and the schedule, both of which
        ///     AiringDatumRepository owns. Returns "" when nothing trustworthy is known.
        /// </summary>
        public static string ResolveAirCountdown(int malId, string lastKnownStatus)
        {
            if (malId <= 0)
                return "";
            if (!string.IsNullOrEmpty(lastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(lastKnownStatus))
                return "";

            var now = DateTime.UtcNow;
            if (DataCache.TryRetrieveDataForId(malId, out var vd) && vd.NextAirUtc.HasValue &&
                (vd.NextAirUtc.Value > now || AirTimeUtils.IsInAiringWindow(vd.NextAirUtc.Value, now)))
                return AirTimeUtils.FormatAirCountdownWithSettings(vd.NextAirUtc.Value, now);

            // Same rule as the grid: no fallback to the weekly broadcast slot. The repository owns
            // the decision, and it withholds a date when a series has no announced episode. Reading
            // the slot here as a second opinion put a countdown back on a series the repository had
            // just cleared.
            return "";
        }

        public string TimeTillNextAirCache
        {
            get
            {
                var malIdPeek = ParentAbstraction?.MalId ?? Id;
                if (DataCache.TryRetrieveDataForId(malIdPeek, out var vdPeek) && !string.IsNullOrEmpty(vdPeek.LastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(vdPeek.LastKnownStatus))
                {
                    if (!string.IsNullOrEmpty(_timeTillNextAirCache))
                    {
                        _timeTillNextAirCache = "";
                        RaisePropertyChanged(() => TimeTillNextAirCache);
                        RaisePropertyChanged(() => AirDayTillBind);
                    }
                    return "";
                }
                var nowPeek = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(_timeTillNextAirCache) && DataCache.TryRetrieveDataForId(malIdPeek, out var vdCheck) && vdCheck.NextAirUtc.HasValue)
                {
                    var expected = AirTimeUtils.FormatAirCountdownWithSettings(vdCheck.NextAirUtc.Value, nowPeek);
                    if (_timeTillNextAirCache != expected)
                    {
                        _timeTillNextAirCache = expected;
                        return _timeTillNextAirCache;
                    }
                    return _timeTillNextAirCache;
                }
                if (!string.IsNullOrEmpty(_timeTillNextAirCache) && !DataCache.TryRetrieveDataForId(malIdPeek, out _))
                    return _timeTillNextAirCache;

                var now = DateTime.UtcNow;
                var malId = ParentAbstraction?.MalId ?? Id;
                if (DataCache.TryRetrieveDataForId(malId, out var volatileData) &&
                    volatileData.NextAirUtc.HasValue &&
                    (volatileData.NextAirUtc.Value > now || AirTimeUtils.IsInAiringWindow(volatileData.NextAirUtc.Value, now)))
                {
                    if (!string.IsNullOrEmpty(volatileData.LastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(volatileData.LastKnownStatus))
                    {
                        _timeTillNextAirCache = "";
                    }
                    else
                    {
                        _timeTillNextAirCache = AirTimeUtils.FormatAirCountdownWithSettings(volatileData.NextAirUtc.Value, now);
                    }
                }
                else if (ResourceLocator.AiringInfoProvider != null &&
                         ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(malId, out var declared) &&
                         (declared > now || AirTimeUtils.IsInAiringWindow(declared, now)))
                {
                    _timeTillNextAirCache = AirTimeUtils.FormatAirCountdownWithSettings(declared, now);
                }

                return _timeTillNextAirCache ?? "";
            }
            set
            {
                if (_timeTillNextAirCache != value)
                {
                    _timeTillNextAirCache = value;
                    if (!string.IsNullOrEmpty(value))
                        DataCache.UpdateVolatileDataWithTimeTillNextAir(ParentAbstraction?.MalId ?? Id, value);
                    RaisePropertyChanged(() => TimeTillNextAirCache);
                    RaisePropertyChanged(() => AirDayTillBind);
                    RaisePropertyChanged(() => BottomAirTag);
                    RaisePropertyChanged(() => DetailedAirTag);
                    RaisePropertyChanged(() => DetailedEpisodesTag);
                    RaisePropertyChanged(() => DetailedCountdownTag);
                }
            }
        }
        /// <summary>
        ///     Recomputes the cached countdown text against the current system clock
        ///     without making any network call. Raises PropertyChanged only when the
        ///     visible string actually changes (e.g. "1D 45M" -> "1D 44M").
        /// </summary>
        public bool RefreshCountdownFromClock()
        {
            var malId = ParentAbstraction?.MalId ?? Id;
            var now = DateTime.UtcNow;
            string expected = null;

            if (DataCache.TryRetrieveDataForId(malId, out var vd))
            {
                if (!string.IsNullOrEmpty(vd.LastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(vd.LastKnownStatus))
                {
                    expected = "";
                }
                else if (vd.NextAirUtc.HasValue)
                {
                    expected = (vd.NextAirUtc.Value > now || AirTimeUtils.IsInAiringWindow(vd.NextAirUtc.Value, now))
                        ? AirTimeUtils.FormatAirCountdownWithSettings(vd.NextAirUtc.Value, now)
                        : "";
                }
            }
            else if (ResourceLocator.AiringInfoProvider != null &&
                     ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(malId, out var declared))
            {
                expected = (declared > now || AirTimeUtils.IsInAiringWindow(declared, now))
                    ? AirTimeUtils.FormatAirCountdownWithSettings(declared, now)
                    : "";
            }

            if (expected == null || string.Equals(_timeTillNextAirCache ?? "", expected, StringComparison.Ordinal))
                return false;

            _timeTillNextAirCache = expected;
            RaisePropertyChanged(() => TimeTillNextAirCache);
            RaisePropertyChanged(() => AirDayTillBind);
            RaisePropertyChanged(() => BottomAirTag);
            RaisePropertyChanged(() => DetailedAirTag);
            RaisePropertyChanged(() => DetailedEpisodesTag);
            RaisePropertyChanged(() => DetailedCountdownTag);
            return true;
        }

        public async Task<DateTime?> GetTimeTillNextAirAsync(bool force = false)
        {
            var malIdLog = ParentAbstraction?.MalId ?? Id;
            var res = await MALPlus.XShared.BL.AiringDatumRepository.GetNextAirUtcAsync(malIdLog, force);
            return res;
        }

        private async Task<bool> IsCurrentlyAiringAsync()
        {
            try
            {
                var malId = ParentAbstraction?.MalId ?? Id;
                var data = await DataCache.RetrieveAnimeSearchResultsDataStale(malId.ToString(), true);
                if (data == null || string.IsNullOrEmpty(data.Status))
                    data = await new AnimeGeneralDetailsQuery().GetAnimeDetails(false, malId.ToString(), "", true);

                if (data == null)
                    return false;

                if (!string.IsNullOrEmpty(data.Status))
                    DataCache.UpdateVolatileStatus(malId, data.Status);

                return AirTimeUtils.IsCurrentlyAiringStatus(data.Status);
            }
            catch
            {
                return false;
            }
        }

        private async Task<DateTime?> GetEpisodesStalenessFallbackAsync()
        {
            try
            {
                var malId = ParentAbstraction?.MalId ?? Id;
                var episodes = await DataCache.RetrieveAnimeEpisodesStale(malId);
                if (episodes == null || episodes.Count == 0)
                    episodes = await new AnimeEpisodesQuery().GetLastEpisodesAsync(malId);

                if (episodes == null || episodes.Count == 0)
                    return null;

                return AirTimeUtils.ComputeNextAirFromEpisodes(episodes, DateTime.UtcNow);
            }
            catch
            {
            }
            return null;
        }

        private async Task<DateTime?> GetBroadcastFallbackAsync()
        {
            try
            {
                var malId = ParentAbstraction?.MalId ?? Id;
                var data = await DataCache.RetrieveAnimeSearchResultsDataStale(malId.ToString(), true);
                if (data == null || string.IsNullOrEmpty(data.Broadcast))
                    data = await new AnimeGeneralDetailsQuery().GetAnimeDetails(false, malId.ToString(), "", true);

                if (data?.Broadcast == null)
                    return null;
                if (!string.IsNullOrEmpty(data.Status))
                    DataCache.UpdateVolatileStatus(malId, data.Status);
                if (!string.Equals(data.Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase))
                    return null;

                return AirTimeUtils.ComputeNextAirDate(data.Broadcast, DateTime.UtcNow, true);
            }
            catch
            {
            }
            return null;
        }
    }
}
