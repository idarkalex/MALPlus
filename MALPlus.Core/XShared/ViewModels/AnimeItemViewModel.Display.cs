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
        public async Task UpdateAirDateDisplay()
        {
            var brush = AirDayBrush;
            RaisePropertyChanged(() => AirDayTillBind);
            RaisePropertyChanged(() => BottomAirTag);
            var hasCountdown = !string.IsNullOrEmpty(TimeTillNextAirCache);
            if (hasCountdown)
            {
                var malId = ParentAbstraction?.MalId ?? Id;
                if (DataCache.TryRetrieveDataForId(malId, out var vd) && vd.NextAirUtc.HasValue)
                {
                    if (!string.IsNullOrEmpty(vd.LastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(vd.LastKnownStatus))
                    {
                        DataCache.UpdateVolatileDataWithNextAir(malId, null);
                        TimeTillNextAirCache = "";
                    }
                    else if (AirTimeUtils.NeedsRefresh(vd.NextAirUtc, vd.NextAirFetchedAtUtc, DateTime.UtcNow))
                        RefreshTimeTillNextAirInBackground();
                }
                else
                    RefreshTimeTillNextAirInBackground();
                return;
            }
            if ((Airing || brush == true))
                RefreshTimeTillNextAirInBackground();
        }

        public void RefreshTimeTillNextAirInBackground(bool force = false)
        {
            if (_airFetchInFlight && !force)
                return;

            var malId = ParentAbstraction?.MalId ?? Id;
            if (!force && DataCache.TryRetrieveDataForId(malId, out var cached))
            {
                if (!AirTimeUtils.NeedsRefresh(cached.NextAirUtc, cached.NextAirFetchedAtUtc, DateTime.UtcNow))
                    return;
                if (cached.LastFailedAiringTimeFetchAttempt.HasValue &&
                    DateTime.UtcNow - cached.LastFailedAiringTimeFetchAttempt.Value < TimeSpan.FromMinutes(5))
                    return;
            }

            _airFetchInFlight = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await AirFetchGate.WaitAsync();
                    try
                    {
                        var nextAir = await GetTimeTillNextAirAsync(force);
                        ResourceLocator.DispatcherAdapter.Run(() => ApplyNextAir(nextAir));
                    }
                    finally
                    {
                        AirFetchGate.Release();
                    }
                }
                catch
                {
                }
                finally
                {
                    _airFetchInFlight = false;
                }
            });
        }

        private void ApplyNextAir(DateTime? nextAirUtc)
        {
            var now = DateTime.UtcNow;
            var malId = ParentAbstraction?.MalId ?? Id;
            if (nextAirUtc.HasValue &&
                (nextAirUtc.Value > now || AirTimeUtils.IsInAiringWindow(nextAirUtc.Value, now)))
            {
                DataCache.UpdateVolatileDataWithNextAir(malId, nextAirUtc.Value);
                TimeTillNextAirCache = AirTimeUtils.FormatAirCountdownWithSettings(nextAirUtc.Value, now);
            }
            else
            {
                DataCache.RegisterVolatileDataAiringTimeFetchFailure(malId);
                TimeTillNextAirCache = "";
            }
            RaisePropertyChanged(() => BottomAirTag);
            RaisePropertyChanged(() => DetailedAirTag);
            RaisePropertyChanged(() => DetailedEpisodesTag);
            RaisePropertyChanged(() => DetailedCountdownTag);
        }

        public void SetNextAirCache(DateTime? nextAirUtc)
        {
            ApplyNextAir(nextAirUtc);
            RaisePropertyChanged(() => BottomAirTag);
            RaisePropertyChanged(() => DetailedAirTag);
            RaisePropertyChanged(() => DetailedEpisodesTag);
            RaisePropertyChanged(() => DetailedCountdownTag);
        }

        private string ResolveSeasonDisplay()
        {
            if (!string.IsNullOrEmpty(ParentAbstraction?.AirStartDate))
            {
                var s = Utils.Utilities.SeasonToCapitalLetterWithYear(ParentAbstraction.AirStartDate);
                if (!string.IsNullOrEmpty(s) && s != "N/A")
                    return s;
            }

            if (ParentAbstraction?.EntryData is AnimeLibraryItemData libData && !string.IsNullOrEmpty(libData.AirStartDate))
            {
                var s = Utils.Utilities.SeasonToCapitalLetterWithYear(libData.AirStartDate);
                if (!string.IsNullOrEmpty(s) && s != "N/A")
                    return s;
            }

            if (DataCache.TryRetrieveDataForId(Id, out var volatileData) && !string.IsNullOrEmpty(volatileData?.AirStartDate))
            {
                var s = Utils.Utilities.SeasonToCapitalLetterWithYear(volatileData.AirStartDate);
                if (!string.IsNullOrEmpty(s) && s != "N/A")
                    return s;
            }

            if (ResourceLocator.AiringInfoProvider != null &&
                ResourceLocator.AiringInfoProvider.TryGetEntry(Id, out var airing) &&
                airing?.Episodes != null && airing.Episodes.Count > 0)
            {
                BL.AiringInfoProvider.Episode firstEp = null;
                for (int i = 0; i < airing.Episodes.Count; i++)
                {
                    var ep = airing.Episodes[i];
                    if (ep != null && ep.Timestamp > 0 && (firstEp == null || ep.EpisodeNumber < firstEp.EpisodeNumber))
                        firstEp = ep;
                }
                if (firstEp != null && firstEp.Timestamp > 0)
                {
                    var dt = DateTimeOffset.FromUnixTimeSeconds(firstEp.Timestamp).UtcDateTime;
                    var s = Utils.Utilities.SeasonToCapitalLetterWithYear(dt.ToString("yyyy-MM-dd"));
                    if (!string.IsNullOrEmpty(s) && s != "N/A")
                    {
                        if (ParentAbstraction != null)
                            ParentAbstraction.AirStartDate = dt.ToString("yyyy-MM-dd");
                        return s;
                    }
                }
            }

            return null;
        }

        public string PureType
            => ParentAbstraction.Type == 0
                ? ""
                : ParentAbstraction.RepresentsAnime
                    ? ((AnimeType) ParentAbstraction.Type).ToString()
                    : ((MangaType) ParentAbstraction.Type).ToString();

        /// <summary>
        ///     Short format label for the blue badge on posters (grid, search,
        ///     recommendations, related). Unlike <see cref="Type" /> it carries no
        ///     season or episode count, and the enum names are spelled the way MAL
        ///     writes them.
        /// </summary>
        public string TypeTag => !Settings.ShowFormatTag ? "" : FormatTypeLabel(poster: true);

        /// <summary>
        ///     Format label for Detailed List rows. Follows the same visibility
        ///     setting as the grid's format chip, so toggling it in Visual Setup
        ///     (or Settings) affects both layouts identically.
        /// </summary>
        public string DetailedFormatTag => !Settings.ShowFormatTag ? "" : FormatTypeLabel();

        private string FormatTypeLabel(bool poster = false)
        {
            if (ParentAbstraction.Type == 0)
                return "";
            if (ParentAbstraction.RepresentsAnime)
            {
                return (AnimeType)ParentAbstraction.Type switch
                {
                    AnimeType.TV => "TV",
                    AnimeType.OVA => "OVA",
                    AnimeType.Movie => "Movie",
                    AnimeType.Special => "Special",
                    AnimeType.ONA => "ONA",
                    AnimeType.Music => "Music",
                    _ => ""
                };
            }

            return (MangaType)ParentAbstraction.Type switch
            {
                MangaType.Manga => "Manga",
                MangaType.Novel => "Novel",
                MangaType.LightNovel => poster ? "LN" : "Light Novel",
                MangaType.OneShot => "One-Shot",
                MangaType.Manhwa => "Manhwa",
                MangaType.Manhua => "Manhua",
                MangaType.Doujinshi => "Doujin",
                _ => ""
            };
        }

        /// <summary>
        ///     Bottom-right broadcast badge (e.g. "EP 8/12 · 1D", "EP 1122/? · Airing", or "1D").
        ///     Combines aired episode count and/or broadcast countdown based on user settings.
        /// </summary>
        public string BottomAirTag => BuildAirTag(Settings.ShowAiredEpisodes, Settings.ShowAiringCountdown);

        /// <summary>
        ///     Broadcast badge for Detailed List rows. Follows the same aired /
        ///     countdown visibility settings as the grid's bottom air tag, so
        ///     the Visual Setup toggles activate it in both layouts.
        /// </summary>
        public string DetailedAirTag => BuildAirTag(Settings.ShowAiredEpisodes, Settings.ShowAiringCountdown);

        /// <summary>
        ///     Standalone aired episodes chip for Detailed List rows (e.g. "EP 8/12").
        /// </summary>
        public string DetailedEpisodesTag => BuildAirTag(Settings.ShowAiredEpisodes, showCountdown: false);

        /// <summary>
        ///     Standalone countdown chip for Detailed List rows (e.g. "1D 5H 30M" or "Airing").
        /// </summary>
        public string DetailedCountdownTag => BuildAirTag(showEps: false, Settings.ShowAiringCountdown);

        private string BuildAirTag(bool showEps, bool showCountdown)
        {
            if (ParentAbstraction != null && !ParentAbstraction.RepresentsAnime)
                return string.Empty;

            if (!Airing && string.IsNullOrEmpty(AirDayTillBind))
                return string.Empty;

            if (!showEps && !showCountdown)
                return string.Empty;

            var malId = ParentAbstraction?.MalId ?? Id;

            string epText = null;
            if (showEps)
            {
                if (ResourceLocator.AiringInfoProvider.TryGetCurrentEpisode(malId, out var currentEp,
                    CalendarTimeZone.ToZone(DateTime.UtcNow, CalendarTimeZone.Resolved).Date) && currentEp > 0)
                {
                    var total = AllEpisodes;
                    epText = total > 0 ? $"EP {currentEp}/{total}" : $"EP {currentEp}/?";
                }
            }

            string countdownText = null;
            if (showCountdown)
            {
                var rawCountdown = AirDayTillBind;
                if (!string.IsNullOrWhiteSpace(rawCountdown))
                {
                    var trimmed = rawCountdown.Trim();
                    if (string.Equals(trimmed, "Airing now", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(trimmed, "Airing", StringComparison.OrdinalIgnoreCase))
                    {
                        countdownText = "Airing";
                    }
                    else
                    {
                        countdownText = trimmed;
                    }
                }
            }

            if (!string.IsNullOrEmpty(epText) && !string.IsNullOrEmpty(countdownText))
                return $"{epText} · {countdownText}";
            if (!string.IsNullOrEmpty(epText))
                return epText;
            if (!string.IsNullOrEmpty(countdownText))
                return countdownText;

            return string.Empty;
        }

        /// <summary>
        ///     Marks the card as belonging to a ranked list, and refreshes the chip.
        /// </summary>
        public void EnableRank()
        {
            if (ShowRank)
                return;
            ShowRank = true;
            RaisePropertyChanged(() => ShowRank);
            RaisePropertyChanged(() => RankBind);
        }

        public void DisableRank()
        {
            if (!ShowRank)
                return;
            ShowRank = false;
            RaisePropertyChanged(() => ShowRank);
            RaisePropertyChanged(() => RankBind);
        }

        public void ResetTitleCache()
        {
            _titleResolved = false;
            _resolvedTitle = null;
        }

        public void RefreshEnglishTitle()
        {
            ResetTitleCache();
            RaisePropertyChanged(nameof(Title));
        }

        public void RefreshCardDisplayProperties(bool refreshTitle = true)
        {
            if (refreshTitle)
            {
                ResetTitleCache();
                RaisePropertyChanged(nameof(Title));
            }
            RaisePropertyChanged(nameof(TypeTag));
            RaisePropertyChanged(nameof(DetailedFormatTag));
            RaisePropertyChanged(nameof(BottomAirTag));
            RaisePropertyChanged(nameof(DetailedAirTag));
            RaisePropertyChanged(nameof(DetailedEpisodesTag));
            RaisePropertyChanged(nameof(DetailedCountdownTag));
            RaisePropertyChanged(nameof(Type));
            RaisePropertyChanged(nameof(CardScore));
            RaisePropertyChanged(nameof(GlobalScoreBind));
            RaisePropertyChanged(nameof(HasGlobalScore));
            RaisePropertyChanged(nameof(HasMyScore));
            RaisePropertyChanged(nameof(HasBothScores));
            RaisePropertyChanged(nameof(HasAnyScore));
            RaisePropertyChanged(nameof(SeasonTag));
            RaisePropertyChanged(nameof(LibraryBadgeAccent));
            RaisePropertyChanged(nameof(LibraryBadgeAccentColor));
            RaisePropertyChanged(nameof(LibraryBadgeMain));
            RaisePropertyChanged(nameof(AirDayTillBind));
            RaisePropertyChanged(nameof(HasTags));
            RaisePropertyChanged(nameof(HasNote));
            RaisePropertyChanged(nameof(HasTagsOrNote));
            RaisePropertyChanged(nameof(ShowEntryIndicators));
        }

        /// <summary>
        ///     3rd poster chip for release season (e.g. 'Fall 24'), rendered beneath score when enabled.
        /// </summary>
        private float ResolveShareGlobalScore()
        {
            if (GlobalScore > 0)
                return GlobalScore;
            return DataCache.TryRetrieveDataForId(Id, out var vd) && vd.GlobalScore > 0
                ? vd.GlobalScore
                : 0f;
        }

        private string ResolveShareSeasonTag()
        {
            if (!string.IsNullOrEmpty(SeasonTag))
                return SeasonTag;
            return ParentAbstraction.RepresentsAnime ? (ResolveSeasonDisplay() ?? string.Empty) : string.Empty;
        }
    }
}
