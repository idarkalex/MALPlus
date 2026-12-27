using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Adapters;
using MALPlus.Models.Enums;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Library;
using MALPlus.Models.Models.Misc;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Delegates;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.Utils.Managers;

namespace MALPlus.XShared.ViewModels.Details
{
    public partial class AnimeDetailsPageViewModel
    {
        private static string FormatAirCountdown(DateTime airDate, DateTime now)
            => AirTimeUtils.FormatAirCountdownWithSettings(airDate, now);

        public string LastAired { get; private set; } = "";

    /// <summary>
    ///     Header for the value below it, which is an episode number paired with its air date.
    ///     This used to read "EPISODE" because the older format was "EP 1180 - 27 Sep", which ran
    ///     into the episode stepper and made the label redundant with the value. It sits on the
    ///     same row as SCORE and STATUS, so there is no vertical collision to design around, and
    ///     naming what the pair IS is both shorter and clearer than naming half of it.
    /// </summary>
    public string LastAiredHeader => AnimeMode ? "LAST AIRED EP" : "LAST CHAPTER";

    /// <summary>
    /// Episode number and air date, "1180 Â· 27 Sep". Shorter than the old "EP 1180 - 27 Sep" on
    /// purpose: this sits next to the stepper and the old form overlapped it.
    /// </summary>
    public string LastAiredValue { get; private set; } = "";

        private void UpdateLastAired()
        {
            ApplyLastAired(null);
        }

        /// <summary>
        ///     Episode number for a row that arrived without one, worked out from how many chapters
        ///     are at or before its date. This used to be IndexOf + 1, which silently depended on the
        ///     list being oldest first: a running series is read newest first, so that would have
        ///     counted backwards and printed "Ep 1 of 11" for the episode that just went up.
        /// </summary>
        private int PositionalNumber(AnimeEpisode episode)
        {
            if (episode?.AiredDate == null)
                return 0;
            return Episodes.Count(e => e?.AiredDate != null && e.AiredDate.Value <= episode.AiredDate.Value);
        }

        /// <summary>
        ///     The authoritative version, and the reason the hero stopped showing plausible wrong
        ///     numbers. It used to be built from the newest episode in our own list, which for One
        ///     Piece was episode 1177 of a real 1180 because Tenrai's list has gaps; and it printed
        ///     that date as whatever UTC handed over, which is a day early for anything airing late
        ///     at night in Japan. AniList carries both the real number and a true instant, and the
        ///     instant is converted to JST before the date is written, because the Japanese
        ///     broadcast day is the only one that means anything to a reader of this app.
        /// </summary>
        private async Task UpdateLastAiredFromScheduleAsync()
        {
            if (!AniListScheduleClient.Enabled)
                return;
            try
            {
                var schedule = await AniListScheduleClient.GetScheduleAsync(MalId);
                var last = schedule?.LastAired(DateTime.UtcNow);
                if (last == null)
                    return;
                ApplyLastAired(last);
            }
            catch
            {
                // Fall back to whatever the episode list produced.
            }
        }

        private void ApplyLastAired(AniListEpisodeSlot authoritative)
        {
            if (authoritative != null)
            {
                LastAired = LastAiredValue =
                    $"{authoritative.Number} · {authoritative.AiringJstDate.ToString("d MMM", CultureInfo.InvariantCulture)}";
                RaisePropertyChanged(() => LastAired);
                RaisePropertyChanged(() => LastAiredValue);
                UpdateLastAiredInDetailsRows();
                return;
            }

            var nowSched = DateTime.UtcNow;
            DateTime? schedDate = null;
            int schedEp = 0;
            if (ResourceLocator.AiringInfoProvider.TryGetEntry(MalId, out var airEntry) && airEntry.Episodes != null && airEntry.Episodes.Count > 0)
            {
                var airedEntries = airEntry.Episodes
                    .Select(e => DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).UtcDateTime)
                    .Where(d => d <= nowSched)
                    .OrderBy(d => d)
                    .ToList();
                if (airedEntries.Count > 0)
                {
                    schedDate = airedEntries.Last();
                    schedEp = airEntry.Episodes.Count(e => DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).UtcDateTime <= nowSched);
                }
            }
            var lastEp = Episodes.Where(ep => ep.AiredDate.HasValue).OrderBy(ep => ep.AiredDate.Value).LastOrDefault();
            DateTime? epDate = lastEp?.AiredDate;
            int epNum = lastEp != null ? (lastEp.EpisodeId > 0 ? (int)lastEp.EpisodeId : PositionalNumber(lastEp)) : 0;
            if (schedDate.HasValue || epDate.HasValue)
            {
                DateTime chosenDate;
                int chosenEp;
                if (schedDate.HasValue && epDate.HasValue)
                {
                    if (schedDate.Value >= epDate.Value) { chosenDate = schedDate.Value; chosenEp = schedEp; }
                    else { chosenDate = epDate.Value; chosenEp = epNum; }
                }
                else if (schedDate.HasValue) { chosenDate = schedDate.Value; chosenEp = schedEp; }
                else { chosenDate = epDate.Value; chosenEp = epNum; }
                LastAired = LastAiredValue = $"{chosenEp} · {chosenDate.ToString("d MMM", CultureInfo.InvariantCulture)}";
                RaisePropertyChanged(() => LastAired);
                RaisePropertyChanged(() => LastAiredValue);
                UpdateLastAiredInDetailsRows();
                return;
            }
            var last = Episodes
                .Where(ep => ep.AiredDate.HasValue)
                .OrderBy(ep => ep.AiredDate.Value)
                .LastOrDefault();
            if (last != null)
            {
                var ep = last.EpisodeId > 0
                    ? last.EpisodeId
                    : PositionalNumber(last);
                LastAired = LastAiredValue = $"{ep} · {last.AiredDate.Value.ToString("d MMM", CultureInfo.InvariantCulture)}";
            }
            else if (!string.IsNullOrEmpty(EndDate) && EndDate != AnimeItemViewModel.InvalidStartEndDate && EndDate != "N/A")
            {
                if (DateTime.TryParse(EndDate, out var endDt))
                {
                    var epStr2 = AllEpisodes > 0 ? AllEpisodes.ToString() : "?";
                    LastAired = LastAiredValue = $"{epStr2} · {endDt.ToString("d MMM", CultureInfo.InvariantCulture)}";
                }
                else
                    LastAired = "";
            }
            else
            {
                LastAired = "";
            }
            RaisePropertyChanged(() => LastAired);
            RaisePropertyChanged(() => LastAiredValue);
            UpdateLastAiredInDetailsRows();
        }

        //Dates when show starts or ends airing
        public string StartDate { get; private set; }
        public string EndDate { get; private set; }

        public string GeneralRank { get; private set; }
        public string GeneralPopularity { get; private set; }
        public string GeneralStudios { get; private set; }
        public string GeneralFavorites { get; private set; }
        public string GeneralMembers { get; private set; }
        public string GeneralSeason { get; private set; }

        /// <summary>
        ///     The raw counts behind the formatted General* strings. The one line in the merged
        ///     Overview has to decide whether a number is worth printing at all, which means
        ///     comparing numbers, not reading "#N/A" back out of a string.
        /// </summary>
        private int _rankNumber;
        private int _popularityNumber;
        private int _membersNumber;
        private int _favoritesNumber;
    }
}
