using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using GalaSoft.MvvmLight;
using GalaSoft.MvvmLight.Command;
using GalaSoft.MvvmLight.Ioc;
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
    public enum AnimeItemDisplayContext
    {
        Index,
        AirDay,
    }

    public class AnimeItemViewModel : ViewModelBase, IAnimeData, IAnimeListItem
    {
        static AnimeItemViewModel()
        {
            UpdateScoreFlyoutChoices();
        }

        public event EventHandler<int> ChangedScore;
        public event EventHandler<int> ChangedWatched;
        public event EventHandler<bool> ChangedAuth;

        public const string InvalidStartEndDate = "0000-00-00";
        public static double MaxWidth { get; set; }
        public static List<string> ScoreFlyoutChoices { get; set; }

        public AnimeItemAbstraction ParentAbstraction { get; }
        private bool _seasonalState;

        public int Id { get; private set; }
        private string _imgUrl;
        public string ImgUrl
        {
            get => _imgUrl;
            set
            {
                if (_imgUrl != value)
                {
                    _imgUrl = value;
                    RaisePropertyChanged(() => ImgUrl);
                }
            }
        }

        public void SetImageUrl(string url)
        {
            if (!string.IsNullOrEmpty(url) && _imgUrl != url)
            {
                ImgUrl = url;
            }
        }

        public string Subtitle { get; set; }

        public bool AllowDetailsNavigation { private get; set; } = true; //Disabled when draggig grid item

        #region Constructors

        private AnimeItemViewModel(string img, int id, AnimeItemAbstraction parent)
        {
            ParentAbstraction = parent;
            ImgUrl = img;
            Id = id;
            if (!ParentAbstraction.RepresentsAnime)
            {
                UpdateEpsUpperLabel = Settings.MangaFocusVolumes ? "Read volumes" : "Read chapters";
                Status1Label = "Reading";
                Status5Label = "Plan to read";
            }
        }

        public AnimeItemViewModel(bool auth, string name, string img, int id, int allEps,AnimeItemAbstraction parent, bool setEpsAuth = false) : this(img, id, parent)
            //We are loading an item that IS on the list
        {
            //Assign fields
            Id = id;
            _allEpisodes = allEps;
            Auth = auth;
            AllowItemManipulation = auth;
            //Assign properties
            Title = name;
            ShowMoreVisibility = false;
            //We are not seasonal so it's already on list
            AddToListVisibility = false;
            SetAuthStatus(auth, setEpsAuth);
            AdjustIncrementButtonsVisibility();
            //There may be additional data available
            GlobalScore = ParentAbstraction.GlobalScore;
            Airing = ParentAbstraction.AirDay >= 0;

            // No countdown is seeded here. This used to read the weekly broadcast slot straight
            // from the airing provider and write it as the countdown, bypassing the decision the
            // repository makes: a series can have a slot every week and no announced chapter, and
            // then it counts down to a position nobody scheduled. AiringDatumRepository is the only
            // thing allowed to turn a slot into a countdown, and it does it through the persisted
            // value rather than by writing a field from a constructor.
        }

        //manga
        public AnimeItemViewModel(bool auth, string name, string img, int id, int allEps,
            AnimeItemAbstraction parent, bool setEpsAuth, int allVolumes)
            : this(auth, name, img, id, allEps, parent, setEpsAuth)
        {
            if (Settings.MangaFocusVolumes)
            {
                _allEpisodes = allVolumes; //invert this
                _allVolumes = allEps;
            }
            else
            {
                _allVolumes = allVolumes; //else standard
            }
        }

        public AnimeItemViewModel(SeasonalAnimeData data,
            AnimeItemAbstraction parent) : this(data.ImgUrl, data.Id, parent)
            //We are loading an item that is seasonal/top (optionally linked to a user library entry)
        {
            var hasLibraryEntry = parent.EntryData != null;
            _seasonalState = !hasLibraryEntry;
            AllowItemManipulation = hasLibraryEntry && parent.Auth;
            Title = data.Title;
            if (!hasLibraryEntry)
            {
                MyScore = 0;
                MyStatus = AnimeStatus.AllOrAiring;
            }
            GlobalScore = data.Score > 0 ? data.Score : parent.GlobalScore;
            int.TryParse(data.Episodes, out _allEpisodes);
            if (_allEpisodes == 0 && hasLibraryEntry)
                _allEpisodes = parent.AllEpisodes;
            _allVolumes = parent.AllVolumes;
            if (!ParentAbstraction.RepresentsAnime && Settings.MangaFocusVolumes)
            {
                _allEpisodes = parent.AllVolumes;
                _allVolumes = parent.AllEpisodes;
            }
            Airing = ParentAbstraction.AirDay >= 0;
            SetAuthStatus(hasLibraryEntry && parent.Auth, true);
            AdjustIncrementButtonsVisibility();
            ShowMoreVisibility = false;

            // No countdown is seeded here. This used to read the weekly broadcast slot straight
            // from the airing provider and write it as the countdown, bypassing the decision the
            // repository makes: a series can have a slot every week and no announced chapter, and
            // then it counts down to a position nobody scheduled. AiringDatumRepository is the only
            // thing allowed to turn a slot into a countdown, and it does it through the persisted
            // value rather than by writing a field from a constructor.
        }

        #endregion

        #region PropertyPairs

         private int _allEpisodes;
         private int _allVolumes;
         public int AllEpisodes => ParentAbstraction.AllEpisodes;
         public int AllVolumes => ParentAbstraction.AllVolumes;
         public int AllEpisodesFocused => _allEpisodes;
         public int AllVolumesFocused => _allVolumes;

        public string Notes
         {
             get { return ParentAbstraction.Notes; }
             set
             {
                 ParentAbstraction.Notes = value.Trim(',');
                 RaisePropertyChanged(() => Notes);
                 RaisePropertyChanged(() => TagsControlVisibility);
                 // HasTags is a computed property that a poster binds to, so it needs telling in
                 // its own right. Notifying only the source is what leaves a recycled card showing
                 // the tag icon of whatever entry used to occupy it.
                 RaisePropertyChanged(() => HasTags);
             }
         }

        /// <summary>
        ///     MAL's free text note. <see cref="Notes" /> is the tag list, not this.
        /// </summary>
        public string Comment
         {
             get { return ParentAbstraction.Comment; }
             set
             {
                 ParentAbstraction.Comment = value;
                 RaisePropertyChanged(() => Comment);
                 RaisePropertyChanged(() => HasNote);
             }
         }

        /// <summary>True when the entry carries at least one tag. Bound by the poster card.</summary>
        public bool HasTags => !string.IsNullOrWhiteSpace(Notes);

        /// <summary>True when the entry carries a note. Bound by the poster card.</summary>
        public bool HasNote => !string.IsNullOrWhiteSpace(Comment);

        /// <summary>True when tag/note indicators should be shown (only for authenticated anime library items).</summary>
        public bool ShowEntryIndicators => ParentAbstraction?.RepresentsAnime == true && Auth;

        public bool IsRewatching
        {
            get { return ParentAbstraction.IsRewatching; }
            set
            {
                ParentAbstraction.IsRewatching = value;
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => MyStatusBindShort);
            }
        }

        public string AlaternateTitle
        {
            get { return ParentAbstraction.AlternateTitle; }
        }

        public string EndDate
        {
            get { return ParentAbstraction.MyEndDate; }
            set { ParentAbstraction.MyEndDate = value; }
        }

        public string StartDate
        {
            get { return ParentAbstraction.MyStartDate; }
            set { ParentAbstraction.MyStartDate = value; }
        }

        public AnimePriority Priority
        {
            get { return ParentAbstraction.Priority; }
            set
            {
                ParentAbstraction.Priority = value;
                RaisePropertyChanged();
            }
        }

        public int RewatchingCount
        {
            get => ParentAbstraction?.RewatchingCount ?? 0;
            set
            {
                if (ParentAbstraction != null)
                    ParentAbstraction.RewatchingCount = value;
                RaisePropertyChanged();
            }
        }

        public string TopLeftInfoBind
            =>
                AnimeItemDisplayContext == AnimeItemDisplayContext.Index
                    ? ParentAbstraction?.Index.ToString()
                    : Utils.Utilities.DayToString((DayOfWeek) (ParentAbstraction.AirDay - 1));

        public bool? AirDayBrush
        {
            get
            {
                var malId = ParentAbstraction?.MalId ?? Id;
                var nowUtc = DateTime.UtcNow;
                if (ResourceLocator.AiringInfoProvider.TryGetNextAirDate(malId, nowUtc, out DateTime airingDate))
                {
                    var diff = airingDate - nowUtc;
                    return diff.TotalDays > 7;
                }
                else
                    return true;
            }
        }

        private AnimeItemDisplayContext _animeItemDisplayContext;

        public AnimeItemDisplayContext AnimeItemDisplayContext
        {
            get { return _animeItemDisplayContext; }
            set
            {
                if(value == _animeItemDisplayContext)
                    return;

                _animeItemDisplayContext = value;
                RaisePropertyChanged(() => TopLeftInfoBind);
            }
        }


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
            if (string.IsNullOrEmpty(_airDayTillBind) && (Airing || brush == true))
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
                TimeTillNextAirCache = AirTimeUtils.FormatAirCountdown(nextAirUtc.Value, now);
            }
            else
            {
                DataCache.RegisterVolatileDataAiringTimeFetchFailure(malId);
                TimeTillNextAirCache = "";
            }
            RaisePropertyChanged(() => BottomAirTag);
            RaisePropertyChanged(() => DetailedAirTag);
        }

        public void SetNextAirCache(DateTime? nextAirUtc)
        {
            ApplyNextAir(nextAirUtc);
            RaisePropertyChanged(() => BottomAirTag);
            RaisePropertyChanged(() => DetailedAirTag);
        }

        private string _airDayTillBind;

        public string AirDayTillBind
        {
            get
            {
                if (!string.IsNullOrEmpty(_airDayTillBind))
                    return _airDayTillBind;
                return TimeTillNextAirCache;
            }
        }

        private bool _airing;
        public bool Airing
        {
            get { return _airing; }
            set
            {
                if (ParentAbstraction.TryRetrieveVolatileData())
                {
                    RaisePropertyChanged(() => TopLeftInfoBind);
                }
                _airing = value;
                RaisePropertyChanged(() => Airing);
                RaisePropertyChanged(() => BottomAirTag);
                RaisePropertyChanged(() => DetailedAirTag);
            }
        }

        private bool? _isFavouriteVisibility;

        public bool IsFavouriteVisibility
        {
            get
            {
                return Settings.SelectedApiType != ApiType.Hummingbird && (bool)(_isFavouriteVisibility ??
                                                                                 (_isFavouriteVisibility =
                                                                                     FavouritesManager.IsFavourite(
                                                                                         ParentAbstraction.RepresentsAnime ? FavouriteType.Anime : FavouriteType.Manga,
                                                                                         Id.ToString())));
            }
            set
            {
                _isFavouriteVisibility = value;
                RaisePropertyChanged(() => IsFavouriteVisibility);
            }
        }


        public bool TitleMargin
            => string.IsNullOrEmpty(TopLeftInfoBind);


        private bool _auth;

        public bool Auth
        {
            get { return _auth; }
            private set
            {
                _auth = value;
                RaisePropertyChanged(() => Auth);
                ChangedAuth?.Invoke(this,value);
            }
        }

        public string Type
        {
            get
            {
                var airedEpisodes = "";
                if (ParentAbstraction.RepresentsAnime &&
                    ResourceLocator.AiringInfoProvider.TryGetCurrentEpisode(Id, out var eps,
                        CalendarTimeZone.ToZone(DateTime.UtcNow, CalendarTimeZone.Resolved).Date))
                {
                    airedEpisodes = $" {eps}/{(AllEpisodes <= 0 ? "?" : AllEpisodes.ToString())}";
                }


                return (!Settings.DisplaySeasonWithType || string.IsNullOrEmpty(ParentAbstraction.AirStartDate)
                           ? ""
                           : Utils.Utilities.SeasonToCapitalLetterWithYear(ParentAbstraction.AirStartDate) + " ") +
                       (ParentAbstraction.Type == 0
                           ? ""
                           : ParentAbstraction.RepresentsAnime
                               ? ((AnimeType) ParentAbstraction.Type).ToString()
                               : ((MangaType) ParentAbstraction.Type).ToString()) + airedEpisodes;
            }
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
        public string TypeTag => !Settings.ShowFormatTag ? "" : FormatTypeLabel();

        /// <summary>
        ///     Format label for Detailed List rows regardless of Grid chip visibility settings.
        /// </summary>
        public string DetailedFormatTag => FormatTypeLabel();

        private string FormatTypeLabel()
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
                MangaType.LightNovel => "Light Novel",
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
        ///     Broadcast badge for Detailed List rows regardless of Grid chip visibility settings.
        /// </summary>
        public string DetailedAirTag => BuildAirTag(true, true);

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


        public string MyStatusBind => Utils.Utilities.StatusToString((int)MyStatus, !ParentAbstraction.RepresentsAnime,ParentAbstraction.IsRewatching);
        public string MyStatusBindShort => Utils.Utilities.StatusToShortString((int)MyStatus, !ParentAbstraction.RepresentsAnime,ParentAbstraction.IsRewatching);

        /// <summary>
        ///     AnimeStatus has no zero member, so anything outside the listed values is an entry the
        ///     user does not follow (the synthesized season entries the calendar builds land here).
        /// </summary>
        public bool IsOnMyList
        {
            get
            {
                var status = (int)ParentAbstraction.MyStatus;
                return status is (int)AnimeStatus.Watching or (int)AnimeStatus.Completed
                    or (int)AnimeStatus.OnHold or (int)AnimeStatus.Dropped
                    or (int)AnimeStatus.PlanToWatch;
            }
        }

        /// <summary>
        ///     The "status" half of a card badge, blank for entries the user does not follow: those
        ///     carry no status and the raw value would render as the meaningless "N/A".
        /// </summary>
        public string LibraryBadgeAccent
            => AnimeCardBadge.Status(IsOnMyList, () => MyStatusBindShort);

        public string LibraryBadgeAccentColor
            => AnimeCardBadge.StatusColor(IsOnMyList, (int)MyStatus, ParentAbstraction.IsRewatching);

        /// <summary>
        ///     The "episodes watched" half of a card badge, blank for entries the user does not
        ///     follow, where it would render as the meaningless "0/?".
        /// </summary>
        /// <remarks>
        ///     Off the list the total on its own is said instead, which is what a poster can honestly
        ///     show about an entry nobody has started. That rule is written once, in
        ///     <see cref="AnimeCardBadge" />, because the recommendation row and the poster cell have
        ///     to agree.
        /// </remarks>
        public string LibraryBadgeMain
            => AnimeCardBadge.Episodes(IsOnMyList, MyEpisodesFocused, AllEpisodesFocused);

        /// <summary>
        ///     The episode half of the calendar's counter pill.
        /// </summary>
        /// <remarks>
        ///     A calendar card is about when something airs, so an entry the user does not follow
        ///     shows the countdown alone: the watched/total pair says nothing about a series nobody
        ///     has started, and its total on its own reads as a second countdown. The user's own
        ///     entries keep the full badge: status, progress and the countdown.
        /// </remarks>
        public string CalendarBadgeMain
            => IsOnMyList ? LibraryBadgeMain : string.Empty;

        public AnimeStatus MyStatus
        {
            get { return ParentAbstraction.MyStatus; }
            set
            {
                if (ParentAbstraction.MyStatus == value)
                    return;
                ParentAbstraction.MyStatus = value;
                AdjustIncrementButtonsVisibility();
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => MyStatusBindShort);
                RaisePropertyChanged(() => MyStatus);
                // The card badge is bound to the derived names, not to MyStatusBind: raising only the
                // ones above left every poster on screen showing the old status until it was recycled.
                RaisePropertyChanged(() => LibraryBadgeAccent);
                RaisePropertyChanged(() => LibraryBadgeAccentColor);
                RaisePropertyChanged(() => LibraryBadgeMain);
                RaisePropertyChanged(() => CalendarBadgeMain);
                RaisePropertyChanged(() => CardScore);
            }
        }

        public string MyScoreBind
            => MyScore == 0 ? "Unranked" : $"{MyScore}/{(Settings.SelectedApiType == ApiType.Mal ? "10" : "5")}";

        /// <summary>
        ///     Position in a ranked list, as "#20". Empty everywhere else.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Read off the abstraction's own Index rather than off the list, because the abstraction is
        ///     what survives a page change: Top paginates, and each page is numbered from its own
        ///     offset, so the row already knows where it sits in the whole ranking.
        ///     </para>
        ///     <para>
        ///     Gated on a flag instead of asking the shared list view model which panel is showing.
        ///     That view model is a singleton and answering "is this Top" from inside a cell would tie
        ///     every poster's content to whatever panel happens to be mounted, so a card reused in the
        ///     library would still claim a rank. The flag is set when the row is created for a ranked
        ///     list and travels with the card.
        ///     </para>
        /// </remarks>
        public string RankBind
        {
            get
            {
                if (!ShowRank || ParentAbstraction == null || ParentAbstraction.Index <= 0)
                    return "";

                var workMode = ViewModelLocator.AnimeList?.WorkMode;
                if (workMode == AnimeListWorkModes.TopAnime || workMode == AnimeListWorkModes.TopManga)
                    return "#" + ParentAbstraction.Index;

                var mangaWorkMode = ViewModelLocator.MangaList?.WorkMode;
                if (mangaWorkMode == AnimeListWorkModes.TopAnime || mangaWorkMode == AnimeListWorkModes.TopManga)
                    return "#" + ParentAbstraction.Index;

                return "";
            }
        }

        /// <summary>
        ///     Whether this card belongs to a ranked panel. Set once, by the code that builds the row.
        /// </summary>
        public bool ShowRank { get; private set; }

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

        public string MyScoreBindShort
            => MyScore == 0 ? "N/A" : $"{MyScore}/{(Settings.SelectedApiType == ApiType.Mal ? "10" : "5")}";

        public bool HasMyScore => MyScore > 0;
        public bool HasGlobalScore => GlobalScore > 0;
        public bool HasBothScores => HasGlobalScore && HasMyScore;
        public bool HasAnyScore => HasGlobalScore || HasMyScore;

        public float MyScore
        {
            get { return ParentAbstraction.MyScore; }
            set
            {
                if (ParentAbstraction.MyScore == value)
                    return;
                ParentAbstraction.MyScore = value;
                AdjustIncrementButtonsVisibility();
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => MyScoreBindShort);
                RaisePropertyChanged(() => HasMyScore);
                RaisePropertyChanged(() => HasBothScores);
                RaisePropertyChanged(() => HasAnyScore);
                RaisePropertyChanged(() => MyScore);
                RaisePropertyChanged(() => CardScore);
                RaisePropertyChanged(() => CardPersonalScore);
                ChangedScore?.Invoke(this,(int)value);
            }
        }

        public string MyEpisodesBind
        {
            get
            {
                if (_seasonalState)
                    return
                        $"{(AllEpisodesFocused == 0 ? "?" : AllEpisodesFocused.ToString())} {(ParentAbstraction.RepresentsAnime ? "Episodes" : "Volumes")}";

                return Auth || MyEpisodes != 0
                    ? $"{(ParentAbstraction.RepresentsAnime ? "Watched" : "Read")} : " +
                      $"{MyEpisodesFocused}/{(AllEpisodesFocused == 0 ? "?" : AllEpisodesFocused.ToString())}"
                    : $"{(AllEpisodesFocused == 0 ? "?" : AllEpisodesFocused.ToString())} {(ParentAbstraction.RepresentsAnime ? "Episodes" : $"{(Settings.MangaFocusVolumes ? "Volumes" : "Chapters")}")}";
            }
        }

        public string MyEpisodesBindShort => $"{MyEpisodesFocused}/{(AllEpisodesFocused == 0 ? "?" : AllEpisodesFocused.ToString())}";

        public int MyEpisodes
        {
            get { return ParentAbstraction.MyEpisodes; }
            set
            {
                if (ParentAbstraction.MyEpisodes == value)
                    return;
                ParentAbstraction.MyEpisodes = value;
                RaisePropertyChanged(() => MyEpisodesBind);
                RaisePropertyChanged(() => MyEpisodesBindShort);
                RaisePropertyChanged(() => LibraryBadgeMain);
                RaisePropertyChanged(() => CalendarBadgeMain);
                AdjustIncrementButtonsVisibility();
                ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);
                ChangedWatched?.Invoke(this,value);
            }
        }

        /// <summary>
        /// Features inverted values (chapter/vols) which reflects focus setting.
        /// </summary>
        public int MyEpisodesFocused
        {
            get { return !ParentAbstraction.RepresentsAnime && Settings.MangaFocusVolumes ? ParentAbstraction.MyVolumes : ParentAbstraction.MyEpisodes; }
            set
            {
                if (!ParentAbstraction.RepresentsAnime && Settings.MangaFocusVolumes)
                {
                    if (ParentAbstraction.MyVolumes == value)
                        return;
                    ParentAbstraction.MyVolumes = value;
                }
                else
                {
                    if (ParentAbstraction.MyEpisodes == value)
                        return;
                    ParentAbstraction.MyEpisodes = value;
                }
                RaisePropertyChanged(() => MyEpisodesBind);
                RaisePropertyChanged(() => MyEpisodesBindShort);
                // Same reason as the status setter: the poster's badge binds the derived name.
                RaisePropertyChanged(() => LibraryBadgeMain);
                RaisePropertyChanged(() => CalendarBadgeMain);
                AdjustIncrementButtonsVisibility();
                ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);
            }
        }

        public string MyVolumesBind
            =>
                Auth || MyEpisodes != 0
                    ? "Read : " + $"{MyVolumes}/{(AllVolumes == 0 ? "?" : AllVolumes.ToString())}"
                    : $"{(AllVolumes == 0 ? "?" : AllVolumes.ToString())} Volumes";

        public int MyVolumes
        {
            get { return ParentAbstraction.MyVolumes; }
            set
            {
                if (ParentAbstraction.MyVolumes == value)
                    return;
                ParentAbstraction.MyVolumes = value;
                RaisePropertyChanged(() => MyVolumesBind);
            }
        }

        private string _updateEpsUpperLabel = "Watched episodes";

        public string UpdateEpsUpperLabel
        {
            get { return _updateEpsUpperLabel; }
            set
            {
                _updateEpsUpperLabel = value;
                RaisePropertyChanged(() => UpdateEpsUpperLabel);
            }
        }

        private string _status1Label = "Watching";

        public string Status1Label
        {
            get { return _status1Label; }
            set
            {
                _status1Label = value;
                RaisePropertyChanged(() => Status1Label);
            }
        }

        private string _status5Label = "Plan to watch";

        public string Status5Label
        {
            get { return _status5Label; }
            set
            {
                _status5Label = value;
                RaisePropertyChanged(() => Status5Label);
            }
        }

private string _title;

        /// <summary>
        ///     What the card shows for a title once "prefer English" has been taken into account.
        /// </summary>
        /// <remarks>
        ///     Not the field itself. The setting used to be applied while the library was being fetched,
        ///     so a list served from cache kept whatever titles it was written with, and turning the
        ///     setting on changed nothing until something else re-read the whole list.
        ///     <para>
        ///     Resolved once per card rather than on every bind. A poster's Title is read many times while
        ///     it scrolls, and looking the entry up on each read was enough to make the grid stutter even
        ///     though the lookup itself is cheap. The result is kept, and dropped whenever the setting
        ///     changes, which is the only thing that can make it wrong.
        ///     </para>
        /// </remarks>
        private string _resolvedTitle;
        private bool _titleResolved;

        public string Title
        {
            get
            {
                if (!Settings.PreferEnglishTitles)
                {
                    _titleResolved = false;
                    _resolvedTitle = null;

                    if (!string.IsNullOrEmpty(ParentAbstraction?.AlternateTitle) &&
                        ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(Id, ParentAbstraction.RepresentsAnime, out var eng) &&
                        string.Equals(_title, eng, StringComparison.OrdinalIgnoreCase))
                    {
                        return ParentAbstraction.AlternateTitle;
                    }
                    return _title;
                }

                if (_titleResolved)
                    return _resolvedTitle ?? _title;

                _titleResolved = true;
                _resolvedTitle = null;

                try
                {
                    if (Id > 0 && ParentAbstraction != null &&
                        ResourceLocator.EnglishTitlesProvider.TryGetEnglishTitleForSeries(
                            Id, ParentAbstraction.RepresentsAnime, out var english) &&
                        !string.IsNullOrWhiteSpace(english))
                    {
                        _resolvedTitle = english;
                    }
                }
                catch
                {
                    // A memo that could not be filled must not take the card down with it.
                }

                return _resolvedTitle ?? _title;
            }
            set
            {
                _title = value;
                RaisePropertyChanged(() => Title);
            }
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
            RaisePropertyChanged(nameof(BottomAirTag));
            RaisePropertyChanged(nameof(DetailedAirTag));
            RaisePropertyChanged(nameof(Type));
            RaisePropertyChanged(nameof(CardScore));
            RaisePropertyChanged(nameof(GlobalScoreBind));
            RaisePropertyChanged(nameof(SeasonTag));
            RaisePropertyChanged(nameof(LibraryBadgeAccent));
            RaisePropertyChanged(nameof(LibraryBadgeAccentColor));
            RaisePropertyChanged(nameof(LibraryBadgeMain));
            RaisePropertyChanged(nameof(AirDayTillBind));
            RaisePropertyChanged(nameof(HasTags));
            RaisePropertyChanged(nameof(HasNote));
            RaisePropertyChanged(nameof(ShowEntryIndicators));
        }

        public string GlobalScoreBind
            => GlobalScore > 0 ? GlobalScore.ToString("N2") : "";

        /// <summary>
        /// Mean score as the blue tag under the type.
        /// <para>
        /// This was gated to the top charts only, because the library list shares this card and
        /// there the counter pill already carries the user's status and episode count. But the tag
        /// is on the opposite side, under the type, so both fit without crowding anything, and
        /// limiting it made the same card look different from view to view. Shown whenever a score
        /// is known.
        /// </para>
        /// <para>
        /// The gate used to be the volatile cache, which the library never has until an entry has
        /// been opened, so the library filled in piecemeal as you visited things while every other
        /// view showed a score from the first paint. The library payload now carries the mean and
        /// the abstraction seeds it, so the cache is not the condition any more: one rule for every
        /// source, and the same card everywhere.
        /// </para>
        /// </summary>
        public string CardScore
        {
            get
            {
                switch (Settings.PosterScoreDisplay)
                {
                    case 1: // Personal score only
                    case 2: // Hidden
                        return "";
                    case 3: // Both (Community + Personal)
                    case 0: // Community mean score
                    default:
                        return GlobalScoreBind;
                }
            }
        }

        public string CardPersonalScore
        {
            get
            {
                switch (Settings.PosterScoreDisplay)
                {
                    case 1: // Personal score only
                    case 3: // Both (Community + Personal)
                        return MyScore > 0 ? $"{MyScore:0.#}" : "";
                    default:
                        return "";
                }
            }
        }

        public float GlobalScore
        {
            get { return ParentAbstraction.GlobalScore; }
            set
            {
                if (value == 0)
                    return;
                ParentAbstraction.GlobalScore = value;
                RaisePropertyChanged(() => GlobalScoreBind);
                RaisePropertyChanged(() => HasGlobalScore);
                RaisePropertyChanged(() => HasBothScores);
                RaisePropertyChanged(() => HasAnyScore);
                // CardScore is what the poster's blue tag binds to; without this the mean kept the
                // value it had when the cell was first bound.
                RaisePropertyChanged(() => CardScore);
            }
        }

        private bool _updateButtonsEnableState;

        public bool UpdateButtonsEnableState
        {
            get { return _updateButtonsEnableState; }
            set
            {
                _updateButtonsEnableState = value;
                RaisePropertyChanged(() => UpdateButtonsEnableState);
            }
        }

        public bool TagsControlVisibility => !string.IsNullOrEmpty(Notes);

        private bool _addToListVisibility;

        public bool AddToListVisibility
        {
            get { return Settings.SelectedApiType == ApiType.Mal && _addToListVisibility; }
            set
            {
                _addToListVisibility = value;
                RaisePropertyChanged(() => AddToListVisibility);
            }
        }

        private bool _incrementEpsVisibility;

        public bool IncrementEpsVisibility
        {
            get { return _incrementEpsVisibility; }
            set
            {
                _incrementEpsVisibility = value;
                RaisePropertyChanged(() => IncrementEpsVisibility);
            }
        }

        private bool _decrementEpsVisibility;

        public bool DecrementEpsVisibility
        {
            get { return _decrementEpsVisibility; }
            set
            {
                _decrementEpsVisibility = value;
                RaisePropertyChanged(() => DecrementEpsVisibility);
            }
        }

        private bool _showMoreVisiblity;

        public bool ShowMoreVisibility
        {
            get { return _showMoreVisiblity; }
            set
            {
                _showMoreVisiblity = value;
                RaisePropertyChanged(() => ShowMoreVisibility);
            }
        }

        private bool _updateButtonsVisibility = true;

        public bool UpdateButtonsVisibility
        {
            get { return _updateButtonsVisibility; }
            set
            {
                _updateButtonsVisibility = value;
                RaisePropertyChanged(() => UpdateButtonsVisibility);
            }
        }

        private string _watchedEpsInput;

        public string WatchedEpsInput
        {
            get { return _watchedEpsInput; }
            set
            {
                _watchedEpsInput = value;
                RaisePropertyChanged(() => WatchedEpsInput);
            }
        }

        private bool _watchedEpsInputNoticeVisibility = false;

        public bool WatchedEpsInputNoticeVisibility
        {
            get { return _watchedEpsInputNoticeVisibility; }
            set
            {
                _watchedEpsInputNoticeVisibility = value;
                RaisePropertyChanged(() => WatchedEpsInputNoticeVisibility);
            }
        }

        private bool _allowItemManipulation;

        public bool AllowItemManipulation
        {
            get { return _allowItemManipulation; }
            set
            {
                _allowItemManipulation = value;
                RaisePropertyChanged(() => AllowItemManipulation);
            }
        }

        private bool _loadingUpdate = false;

        public bool LoadingUpdate
        {
            get { return _loadingUpdate; }
            set
            {
                _loadingUpdate = value;
                RaisePropertyChanged(() => LoadingUpdate);
            }
        }

        private ICommand _onFlyoutEpsKeyDown;

        public ICommand OnFlyoutEpsKeyDown => _onFlyoutEpsKeyDown ?? (_onFlyoutEpsKeyDown = new RelayCommand(ChangeWatchedEps));

        private ICommand _changeStatusCommand;

        public ICommand ChangeStatusCommand => _changeStatusCommand ?? (_changeStatusCommand = new RelayCommand<string>(ChangeStatus));

        private ICommand _changeScoreCommand;

        public ICommand ChangeScoreCommand => _changeScoreCommand ?? (_changeScoreCommand = new RelayCommand<object>(ChangeScore));

        private ICommand _changeWatchedCommand;

        public ICommand ChangeWatchedCommand => _changeWatchedCommand ?? (_changeWatchedCommand = new RelayCommand(ChangeWatchedEps));

        private ICommand _incrementWatchedCommand;

        public ICommand IncrementWatchedCommand => _incrementWatchedCommand ?? (_incrementWatchedCommand = new RelayCommand(
                                                       IncrementWatchedEp));

        private ICommand _decrementWatchedCommand;

        public ICommand DecrementWatchedCommand => _decrementWatchedCommand ?? (_decrementWatchedCommand = new RelayCommand(
                                                       DecrementWatchedEp));
        private ICommand _addAnimeCommand;

        public ICommand AddAnimeCommand => _addAnimeCommand ?? (_addAnimeCommand = new RelayCommand(AddThisToMyList));

        private ICommand _pinTileCustomCommand;

        public ICommand PinTileCustomCommand
        {
            get
            {
                return _pinTileCustomCommand ??
                       (_pinTileCustomCommand =
                           new RelayCommand(() =>
                           {
                               try
                               {
                                   SimpleIoc.Default.GetInstance<IPinTileService>().Load(this);
                               }
                               catch (Exception)
                               {
                                   //not windows
                               }
                           }));
            }
        }

        private ICommand _copyLinkToClipboardCommand;

        public ICommand CopyLinkToClipboardCommand
        {
            get
            {
                return _copyLinkToClipboardCommand ??
                       (_copyLinkToClipboardCommand = new RelayCommand(() =>
                       {
                           if (Settings.SelectedApiType == ApiType.Mal)
                           {
                               ResourceLocator.ClipboardProvider.SetText(
                                   $"https://myanimelist.net/{(ParentAbstraction.RepresentsAnime ? "anime" : "manga")}/{Id}");
                           }
                           else
                           {
                               ResourceLocator.ClipboardProvider.SetText(
                                   $"https://hummingbird.me/{(ParentAbstraction.RepresentsAnime ? "anime" : "manga")}/{Id}");
                           }
                       }));
            }
        }

        private ICommand _copyTitleToClipboardCommand;

        public ICommand CopyTitleToClipboardCommand
        {
            get
            {
                return _copyTitleToClipboardCommand ??
                       (_copyTitleToClipboardCommand = new RelayCommand(() =>
                       {
                           ResourceLocator.ClipboardProvider.SetText(Title);
                       }));
            }
        }

        private ICommand _openInMALCommand;

        public ICommand OpenInMALCommand
        {
            get
            {
                return _openInMALCommand ??
                       (_openInMALCommand = new RelayCommand(() =>
                       {
                           if (Settings.SelectedApiType == ApiType.Mal)
                           {
                               ResourceLocator.SystemControlsLauncherService.LaunchUri(
                                       new Uri(
                                           $"https://myanimelist.net/{(ParentAbstraction.RepresentsAnime ? "anime" : "manga")}/{Id}"));
                           }
                           else
                           {
                               ResourceLocator.SystemControlsLauncherService.LaunchUri(
                                   new Uri(
                                       $"https://hummingbird.me/{(ParentAbstraction.RepresentsAnime ? "anime" : "manga")}/{Id}"));
                           }
                       }));
            }
        }

        private ICommand _navigateDetailsCommand;

        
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

        public string SeasonTag
        {
            get
            {
                if (!Settings.DisplaySeasonWithType || !ParentAbstraction.RepresentsAnime)
                    return "";

                return ResolveSeasonDisplay() ?? "";
            }
        }

        public ICommand NavigateDetailsCommand
        {
            get
            {
                return _navigateDetailsCommand ?? (_navigateDetailsCommand = new RelayCommand(() => NavigateDetails()));
            }
        }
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
                return AirTimeUtils.FormatAirCountdown(vd.NextAirUtc.Value, now);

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
                    var expected = AirTimeUtils.FormatAirCountdown(vdCheck.NextAirUtc.Value, nowPeek);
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
                        _timeTillNextAirCache = AirTimeUtils.FormatAirCountdown(volatileData.NextAirUtc.Value, now);
                    }
                }
                else if (ResourceLocator.AiringInfoProvider != null &&
                         ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(malId, out var declared) &&
                         (declared > now || AirTimeUtils.IsInAiringWindow(declared, now)))
                {
                    _timeTillNextAirCache = AirTimeUtils.FormatAirCountdown(declared, now);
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
                }
            }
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

        #endregion

        #region Utils/Helpers

        //Pinned with custom link

        public void SetAuthStatus(bool auth, bool eps = false)
        {
            Auth = auth;
            if (auth)
            {
                AddToListVisibility = false;
                UpdateButtonsVisibility = true;
                UpdateButtonsEnableState = true;
            }
            else
            {
                AddToListVisibility = _seasonalState && Credentials.Authenticated
                    ? true
                    : false;
                UpdateButtonsEnableState = false;

                if (eps)
                {
                    RaisePropertyChanged(() => MyEpisodesBind);
                    UpdateButtonsVisibility = false;
                }
            }
            AdjustIncrementButtonsVisibility();
        }


        public void UpdateChapterData(int allEpisodes)
        {
            if (Settings.MangaFocusVolumes)
            {
                _allVolumes = allEpisodes;
            }
            else
            {
                _allEpisodes = allEpisodes;
            }

        }

        public void AdjustIncrementButtonsVisibility()
        {
            if (!Auth || !Credentials.Authenticated)
            {
                IncrementEpsVisibility = false;
                DecrementEpsVisibility = false;
                return;
            }

            if (MyEpisodes == _allEpisodes && _allEpisodes != 0)
            {
                IncrementEpsVisibility = false;
                DecrementEpsVisibility = true;
            }
            else if (MyEpisodes == 0)
            {
                IncrementEpsVisibility = true;
                DecrementEpsVisibility = false;
            }
            else
            {
                IncrementEpsVisibility = true;
                DecrementEpsVisibility = true;
            }
        }

        public void UpdateVolatileDataBindings()
        {
            RaisePropertyChanged(() => TopLeftInfoBind);
            RaisePropertyChanged(() => GlobalScoreBind);
            RaisePropertyChanged(() => Type);
            RaisePropertyChanged(() => PureType);
        }

        public async void NavigateDetails(PageIndex? sourceOverride = null, object argsOverride = null)
        {
            if (!AllowDetailsNavigation || (Settings.SelectedApiType == ApiType.Hummingbird && !ParentAbstraction.RepresentsAnime) || ViewModelLocator.AnimeDetails.Id == Id)
                return;
            var id = Id;
            if (_seasonalState && Settings.SelectedApiType == ApiType.Hummingbird) //id switch
            {

            }
            var navArgs = new AnimeDetailsPageNavigationArgs(id, Title, null, this,
                argsOverride ?? ViewModelLocator.GeneralMain.GetCurrentListOrderParams())
            {
                Source =
                    sourceOverride ??
                    (ParentAbstraction.RepresentsAnime ? PageIndex.PageAnimeList : PageIndex.PageMangaList),
                AnimeMode = ParentAbstraction.RepresentsAnime
            };
            if (sourceOverride != null)
                navArgs.Source = sourceOverride.Value;
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeDetails, navArgs);
        }

        #endregion

        #region AnimeUpdate

        private Query GetAppropriateUpdateQuery(int? rewatched = null)
        {
            ParentAbstraction.LastWatched = DateTime.Now;
            if (ParentAbstraction.RepresentsAnime)
                return rewatched.HasValue ? new AnimeUpdateQuery(this, rewatched.Value) : new AnimeUpdateQuery(this);
            return rewatched.HasValue ? new MangaUpdateQuery(this, rewatched.Value) : new MangaUpdateQuery(this);
        }

        #region Watched

        private bool _incrementing;
        private bool _decrementing;
        private async void IncrementWatchedEp()
        {
            if(_incrementing || IncrementEpsVisibility == false || (AllEpisodesFocused != 0 && MyEpisodesFocused == AllEpisodesFocused))
                return;
            _incrementing = true;
            LoadingUpdate = true;
            var askedStatus = false;
            if (MyStatus ==  AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold))
            {
                // Finishing the series outranks being moved to watching, and it is the only thing asked
                // when this tap is the one that completes it. The two were separate decisions before and
                // a series of one episode got neither: the question about watching was skipped precisely
                // on the tap that would have completed it, and the completion prompt was gated behind
                // there being more than one episode, which is never true of a film or an ONA.
                var willComplete = AllEpisodesFocused != 0 && MyEpisodesFocused + 1 == AllEpisodesFocused;
                askedStatus = true;
                if (willComplete)
                    PromptForStatusChange(AnimeStatus.Completed);
                else
                    PromptForStatusChange(AnimeStatus.Watching);
            }

            MyEpisodesFocused++;
            AdjustIncrementButtonsVisibility();
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
            {
                MyEpisodes--; // Shouldn't occur really , but hey shouldn't and MAL api goes along very well.
                AdjustIncrementButtonsVisibility();
            }
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewEpisodes = MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }

            ParentAbstraction.LastWatched = DateTime.Now;

            // The prompt above already handled the completion for an entry that was off to be watched or
            // dropped, and it asked it before the count changed so it could read the tap correctly.
            // This is the other case: the entry was already following and this tap finished it.
            if (!askedStatus && MyEpisodesFocused == AllEpisodesFocused && AllEpisodesFocused != 0)
                PromptForStatusChange( AnimeStatus.Completed);

            AdjustIncrementButtonsVisibility();
            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            LoadingUpdate = false;
            _incrementing = false;
        }

        private async void DecrementWatchedEp()
        {
            if (_decrementing || DecrementEpsVisibility == false || MyEpisodesFocused == 0)
                return;
            _decrementing = true;
            LoadingUpdate = true;
            MyEpisodesFocused--;
            AdjustIncrementButtonsVisibility();
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
            {
                MyEpisodesFocused++;
                AdjustIncrementButtonsVisibility();
            }
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }

            AdjustIncrementButtonsVisibility();
            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            _decrementing = false;
            LoadingUpdate = false;
        }




        public async void ChangeWatchedEps()
        {
            int watched;
            if (!int.TryParse(WatchedEpsInput, out watched))
            {
                WatchedEpsInputNoticeVisibility = true;
                return;
            }
            if (watched >= 0 && (_allEpisodes == 0 || watched <= _allEpisodes))
            {
                LoadingUpdate = true;
                WatchedEpsInputNoticeVisibility = false;
                var prevWatched = MyEpisodesFocused;

                var trigCompleted = true;
                if (MyStatus == AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                    (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold))
                {
                    if (MyEpisodesFocused + watched != AllEpisodesFocused || AllEpisodesFocused == 0) //avoid double status change when show is going to be completed immediatelly
                    {
                        trigCompleted = AllEpisodes > 1;
                        PromptForStatusChange(AllEpisodes == 1 ? AnimeStatus.Completed : AnimeStatus.Watching);
                    }
                }

                MyEpisodesFocused = watched;
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                Console.WriteLine($"MALPLUS ChangeWatchedEps id={Id} watched={watched} total={_allEpisodes} input='{WatchedEpsInput}' response={response} api={Settings.SelectedApiType}");
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyEpisodesFocused = prevWatched;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyEpisodesFocused,
                        TotalEpisodes = AllEpisodesFocused,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = ParentAbstraction.RepresentsAnime,
                        IsVolumes = Settings.MangaFocusVolumes,
                        ImageUrl = MalImageUrl.Normalize(ImgUrl),
                        Type = Type,
                        SeasonTag = ResolveShareSeasonTag(),
                        GlobalScore = ResolveShareGlobalScore()
                    });
                }
                AdjustIncrementButtonsVisibility();
                ParentAbstraction.LastWatched = DateTime.Now;

                if (trigCompleted && MyEpisodesFocused == AllEpisodesFocused && AllEpisodesFocused != 0)
                    PromptForStatusChange(AnimeStatus.Completed);

                LoadingUpdate = false;
                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }
        }

        #endregion

        private void ChangeStatus(string status)
        {
            ChangeStatus((AnimeStatus)Utils.Utilities.StatusToInt(status));
        }


        public async void ChangePriority(AnimePriority priority)
        {
            //await ResourceLocator.MessageDialogProvider.ShowMessageDialogAsync(
            //    "Sorry, but the current MAL api is bugged and does not allow to change priority.", "Error");
            //return; //TODO Change when api is fixed

            LoadingUpdate = true;

            var myPrevPriority = Priority;

            Priority = priority;

            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                Priority = myPrevPriority;

            LoadingUpdate = false;
        }

        public async void ChangeStatus(AnimeStatus status)
        {
            LoadingUpdate = true;
            var myPrevStatus = MyStatus;
            MyStatus = status;
            var stat =  status;
            if (Settings.SetStartDateOnWatching && stat == AnimeStatus.Watching &&
                (Settings.OverrideValidStartEndDate || ParentAbstraction.MyStartDate == AnimeItemViewModel.InvalidStartEndDate))
                StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            else if (Settings.SetEndDateOnDropped && stat == AnimeStatus.Dropped &&
                     (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate))
                EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            else if (Settings.SetEndDateOnCompleted &&  stat == AnimeStatus.Completed &&
                     (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(ParentAbstraction.MyEndDate)))
                EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");

            //in case of series having one episode
            if(AllEpisodes == 1 && myPrevStatus == AnimeStatus.PlanToWatch && stat == AnimeStatus.Completed)
                if(Settings.SetStartDateOnWatching && (Settings.OverrideValidStartEndDate || ParentAbstraction.MyStartDate == "0000-00-00"))
                    StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");

            if (IsRewatching)
            {
                if (stat == AnimeStatus.Completed)
                {
                    RewatchingCount++;
                    var label = ParentAbstraction.RepresentsAnime ? "Rewatch" : "Reread";
                    ResourceLocator.DispatcherAdapter.Run(() =>
                        ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {RewatchingCount}."));
                }
                if (AllEpisodes != 0 && stat == AnimeStatus.Completed)
                    MyEpisodes = AllEpisodes;
                IsRewatching = false;
            }

            ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);

            var response = await GetAppropriateUpdateQuery(RewatchingCount).GetRequestResponse();
            Console.WriteLine($"MALPLUS ChangeStatus id={Id} status={MyStatus} prev={myPrevStatus} response={response} api={Settings.SelectedApiType}");
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyStatus = myPrevStatus;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    NewEpisodes = MyStatus == AnimeStatus.Completed && AllEpisodesFocused > 0 ? AllEpisodesFocused : MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }
            if (MyStatus == AnimeStatus.Completed && _allEpisodes != 0)
                 PromptForWatchedEpsChange(_allEpisodes);

            if (Settings.DisplayScoreDialogAfterCompletion && MyStatus == AnimeStatus.Completed && Math.Abs(MyScore) < .001)
                PromptForScoreChange();

            LoadingUpdate = false;
        }

        public async void ChangeScore(object score)
        {
            LoadingUpdate = true;
            var myPrevScore = MyScore;
            if (Settings.SelectedApiType == ApiType.Hummingbird)
            {
                MyScore = (float) Convert.ToDouble(score as string)/2;
                if (MyScore == myPrevScore)
                    MyScore = 0;
            }
            else
            {
                MyScore = Convert.ToInt32(score as string);
            }
            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            Console.WriteLine($"MALPLUS ChangeScore id={Id} score={MyScore} prev={myPrevScore} response={response} api={Settings.SelectedApiType}");
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyScore = myPrevScore;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeScoreChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = ParentAbstraction.RepresentsAnime,
                    IsVolumes = Settings.MangaFocusVolumes,
                    ImageUrl = MalImageUrl.Normalize(ImgUrl),
                    Type = Type,
                    NewEpisodes = MyEpisodesFocused,
                    TotalEpisodes = AllEpisodesFocused,
                    SeasonTag = ResolveShareSeasonTag(),
                    GlobalScore = ResolveShareGlobalScore()
                });
            }
            LoadingUpdate = false;
        }

        public async Task ChangeCommentAsync(string value)
        {
            var prev = Comment;
            Comment = value ?? "";
            LoadingUpdate = true;
            try
            {
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                {
                    Comment = prev;
                }
                else
                {
                    ViewModelLocator.AnimeDetails?.UpdateAnimeReferenceUiBindings(Id);
                }
            }
            catch (Exception ex)
            {
                Comment = prev;
                Console.WriteLine($"MALPLUS ChangeCommentAsync failed for {Id}: {ex.Message}");
            }
            finally
            {
                LoadingUpdate = false;
            }
        }

        public async Task ChangeTagsAsync(string value)
        {
            var prev = Notes;
            var cleaned = string.Join(",",
                (value ?? "")
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Trim())
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase));
            Notes = cleaned;
            LoadingUpdate = true;
            try
            {
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                {
                    Notes = prev;
                }
                else
                {
                    ViewModelLocator.AnimeDetails?.UpdateAnimeReferenceUiBindings(Id);
                }
            }
            catch (Exception ex)
            {
                Notes = prev;
                Console.WriteLine($"MALPLUS ChangeTagsAsync failed for {Id}: {ex.Message}");
            }
            finally
            {
                LoadingUpdate = false;
            }
        }

        private async void AddThisToMyList()
        {
            LoadingUpdate = true;
            var response =
                ParentAbstraction.RepresentsAnime
                    ? await new AnimeAddQuery(Id.ToString()).GetRequestResponse()
                    : await new MangaAddQuery(Id.ToString()).GetRequestResponse();
            LoadingUpdate = false;
            if (Settings.SelectedApiType == ApiType.Mal && !response.Contains("Created"))
                return;
            var startDate = "0000-00-00";
            if (Settings.SetStartDateOnListAdd)
                startDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            var animeItem = ParentAbstraction.RepresentsAnime
               ? new AnimeLibraryItemData
               {
                   Title = Title,
                   ImgUrl = ImgUrl,
                   Type = ParentAbstraction.Type,
                   Id = Id,
                   AllEpisodes = AllEpisodes,
                   MalId = ParentAbstraction.MalId,
                   MyStatus = Settings.DefaultStatusAfterAdding,
                   MyEpisodes = 0,
                   MyScore = 0,
                   MyStartDate = startDate,
                   MyEndDate = AnimeItemViewModel.InvalidStartEndDate
               }
               : new MangaLibraryItemData
               {
                   Title = Title,
                   ImgUrl = ImgUrl,
                   Type = ParentAbstraction.Type,
                   Id = Id,
                   AllEpisodes = AllEpisodes,
                   MalId = ParentAbstraction.MalId,
                   MyStatus = Settings.DefaultStatusAfterAdding,
                   MyEpisodes = 0,
                   MyScore = 0,
                   MyStartDate = startDate,
                   MyEndDate = AnimeItemViewModel.InvalidStartEndDate,
                   AllVolumes = AllVolumes,
                   MyVolumes = MyVolumes
               };
            ParentAbstraction.EntryData = animeItem;
            _seasonalState = false;

            MyScore = 0;
            MyStatus = Settings.DefaultStatusAfterAdding;
            MyEpisodes = 0;
            if (Settings.SetStartDateOnListAdd)
                ParentAbstraction.MyStartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
            if (ParentAbstraction.RepresentsAnime)
                MyVolumes = 0;

            AllowItemManipulation = true;
            AddToListVisibility = false;
            ResourceLocator.AnimeLibraryDataStorage.AddAnimeEntry(ParentAbstraction);
            await Task.Delay(10);
            RaisePropertyChanged(() => MyStatusBindShort);
            RaisePropertyChanged(() => MyStatusBind);
            UpdateButtonsVisibility = true;
            SetAuthStatus(true);
            if (ViewModelLocator.AnimeDetails.Id == Id)
                ViewModelLocator.AnimeDetails.CurrentAnimeHasBeenAddedToList(this);

            if(ParentAbstraction.RepresentsAnime)
                await new AnimeUpdateQuery(this).GetRequestResponse();
            else
                await new MangaUpdateQuery(this).GetRequestResponse();
        }

        /// <summary>
        ///     Applies a Top or Seasonal payload to a card that already exists.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This runs when the card is REUSED, which is the whole point of the reuse: the card
        ///     already carries the user's progress, score and notes, and throwing that away to rebuild
        ///     it is what Seasonal had to give up to get correct data. The cost of reusing is that
        ///     anything this does not touch keeps its old value, so everything the incoming payload
        ///     actually carries has to be written here.
        ///     </para>
        ///     <para>
        ///     It only refreshed the score. Title, poster and episode count came from whichever list
        ///     created the view, so an anime that appears in two lists kept the first one's title and
        ///     image, and the grid showed the wrong poster under a title that no longer matched. The
        ///     user's own fields (MyScore, MyStatus, MyEpisodes, Notes) are deliberately not written:
        ///     those are theirs, not the panel's.
        ///     </para>
        /// </remarks>
        public void UpdateWithSeasonData(SeasonalAnimeData data, bool updateScore)
        {
            if (updateScore)
                GlobalScore = data.Score;

            // From the payload, so a card that arrives through a different list shows that list's own
            // data. Title and image only, when they actually differ, so a bind is not raised per cell on
            // a list where nothing moved.
            if (!string.IsNullOrWhiteSpace(data.Title) && data.Title != Title)
                Title = data.Title;
            if (!string.IsNullOrWhiteSpace(data.ImgUrl) && data.ImgUrl != ImgUrl)
                ImgUrl = data.ImgUrl;

            // Episode count lives on the abstraction, which is what the card reads through, and it is
            // the number the new list arrived with rather than the one the old list had.
            if (int.TryParse(data.Episodes, out var episodes) &&
                episodes != ParentAbstraction.AllEpisodes)
            {
                ParentAbstraction.SetEpisodesForPanel(episodes);
                RaisePropertyChanged(() => AllEpisodes);
                RaisePropertyChanged(() => AllEpisodesFocused);
            }

            if (!Auth)
            {
                UpdateButtonsVisibility = false;
                _seasonalState = true;
            }
            RaisePropertyChanged(() => MyEpisodesBind);
        }
        #endregion

        #region Prompts

        public void PromptForStatusChange(AnimeStatus to)
        {
            try
            {
                if (MyStatus != AnimeStatus.Completed || !IsRewatching)
                    if (MyStatus == to)
                            return;
                if (!Settings.StatusPromptEnable)
                {
                    if(!Settings.StatusPromptProceedOnDisabled)
                        return;

                    ChangeStatus(to);
                    return;
                }
                // The old sheet asked "would you like to change current status?" over a "From / To" table, which
                // made the reader work out the question before answering it. The status being moved to is
                // already the only variable in the sentence, so it is the whole question now, and the
                // two answers sit on one row where they read as the two sides of it.
                var target = Utils.Utilities.StatusToString((int)to, !ParentAbstraction.RepresentsAnime);
                ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput(
                        "",
                        $"Change status to {target.ToLowerInvariant()}?","Yes","No", async () =>
                        {
                            if (to == AnimeStatus.Completed && IsRewatching)
                            {
                                IsRewatching = false;
                                RewatchingCount++;
                                if (AllEpisodes != 0)
                                {
                                    MyEpisodes = AllEpisodes;
                                }
                                MyStatus = AnimeStatus.Completed;
                                if (Settings.SetEndDateOnCompleted && (Settings.OverrideValidStartEndDate || ParentAbstraction.MyEndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(ParentAbstraction.MyEndDate)))
                                {
                                    EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
                                }
                                await GetAppropriateUpdateQuery(RewatchingCount).GetRequestResponse();

                                var label = ParentAbstraction.RepresentsAnime ? "Rewatch" : "Reread";
                                ResourceLocator.DispatcherAdapter.Run(() =>
                                    ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {RewatchingCount}."));

                                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                                {
                                    Title = Title,
                                    NewStatus = AnimeStatus.Completed,
                                    NewEpisodes = MyEpisodes,
                                    TotalEpisodes = AllEpisodes,
                                    NewScore = (int)MyScore,
                                    RewatchCount = RewatchingCount,
                                    Id = Id,
                                    IsAnime = ParentAbstraction.RepresentsAnime,
                                    IsVolumes = Settings.MangaFocusVolumes,
                                    ImageUrl = ImgUrl,
                                    Type = Type,
                                    SeasonTag = ResolveShareSeasonTag(),
                                    GlobalScore = ResolveShareGlobalScore()
                                });

                                AdjustIncrementButtonsVisibility();
                                ViewModelLocator.AnimeDetails.UpdateAnimeReferenceUiBindings(Id);
                            }
                            else
                                ChangeStatus(to);
                        });
            }
            catch (Exception)
            {
                //TODO access denied excpetion? we can try that
            }

        }

        public void PromptForWatchedEpsChange(int to)
        {
            try
            {
                if (MyEpisodesFocused == to)
                    return;
                Action updateAction = async () =>
                {
                    var myPrevEps = MyEpisodesFocused;
                    MyEpisodesFocused = to;
                    var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                    if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                        MyEpisodesFocused = myPrevEps;

                    AdjustIncrementButtonsVisibility();
                };
                if (!Settings.WatchedEpsPromptEnable)
                {
                    if (!Settings.WatchedEpsPromptProceedOnDisabled)
                        return;

                    updateAction.Invoke();
                    return;
                }
                ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput($"From : {MyEpisodesFocused}\nTo : {to}",
                    $"Would you like to change {(ParentAbstraction.RepresentsAnime ? "EPISODES" : $"{"read " +(Settings.MangaFocusVolumes ? "volumes" : "chapters")}") } value?", "Yes", "No", updateAction);
            }
            catch (Exception)
            {

            }

        }

        public void PromptForScoreChange()
        {
            ResourceLocator.DialogsProvider.ShowScoreDialog(this);
        }

        #endregion

        public void MangaFocusChanged(bool focusManga)
        {
            if (focusManga)
            {
                _allEpisodes = ParentAbstraction.AllVolumes; //invert this
                _allVolumes = ParentAbstraction.AllEpisodes;
            }
            else
            {
                _allEpisodes = ParentAbstraction.AllEpisodes; //else standard
                _allVolumes = ParentAbstraction.AllVolumes;
            }
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesBindShort);
            UpdateEpsUpperLabel = focusManga ? "Read volumes" : "Read chapters";
        }

        public static void UpdateScoreFlyoutChoices()
        {
            ScoreFlyoutChoices = Settings.SelectedApiType == ApiType.Mal
                ? new List<string>
                {
                    "10 - Masterpiece",
                    "9 - Great",
                    "8 - Very Good",
                    "7 - Good",
                    "6 - Fine",
                    "5 - Average",
                    "4 - Bad",
                    "3 - Very Bad",
                    "2 - Horrible",
                    "1 - Appaling"
                }
                : new List<string>
                {
                    "5 - Masterpiece",
                    "4.5 - Great",
                    "4 - Very Good",
                    "3.5 - Good",
                    "3 - Fine",
                    "2.5 - Average",
                    "2 - Bad",
                    "1.5 - Very Bad",
                    "1 - Horrible",
                    "0.5 - Appaling"
                };
        }
    }
}
