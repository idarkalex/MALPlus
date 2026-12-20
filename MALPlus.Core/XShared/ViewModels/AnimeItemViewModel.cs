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
    public enum AnimeItemDisplayContext
    {
        Index,
        AirDay,
    }

    public partial class AnimeItemViewModel : ViewModelBase, IAnimeData, IAnimeListItem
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
                 RaisePropertyChanged(() => HasTagsOrNote);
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
                 RaisePropertyChanged(() => HasTagsOrNote);
             }
         }

        /// <summary>True when the entry carries at least one tag. Bound by the poster card.</summary>
        public bool HasTags => !string.IsNullOrWhiteSpace(Notes);

        /// <summary>True when the entry carries a note. Bound by the poster card.</summary>
        public bool HasNote => !string.IsNullOrWhiteSpace(Comment);

        /// <summary>True when the entry carries either tags or a note. Bound by the detailed list card.</summary>
        public bool HasTagsOrNote => HasTags || HasNote;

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




        public string AirDayTillBind
        {
            get
            {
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


        public string MyScoreBindShort
            => MyScore == 0 ? "N/A" : $"{MyScore}/{(Settings.SelectedApiType == ApiType.Mal ? "10" : "5")}";

        // Detailed-list score chip follows PosterScoreDisplay like the grid
        // tag does (0=Community, 1=Personal, 2=Hidden, 3=Both), so the mode
        // is choosable in both layouts instead of being forced to "both".
        public bool HasMyScore => MyScore > 0 &&
                                  (Settings.PosterScoreDisplay == 1 || Settings.PosterScoreDisplay == 3);
        public bool HasGlobalScore => GlobalScore > 0 &&
                                      (Settings.PosterScoreDisplay == 0 || Settings.PosterScoreDisplay == 3);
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
            if (!AllowDetailsNavigation || (Settings.SelectedApiType == ApiType.Hummingbird && !ParentAbstraction.RepresentsAnime) || (ViewModelLocator.GeneralMain.CurrentMainPage == PageIndex.PageAnimeDetails && ViewModelLocator.AnimeDetails.Id == Id))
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
