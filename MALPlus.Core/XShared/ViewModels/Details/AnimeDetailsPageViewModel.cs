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
    public partial class AnimeDetailsPageViewModel : ViewModelBase
    {
        private readonly IClipboardProvider _clipboardProvider;
        private readonly ISystemControlsLauncherService _systemControlsLauncherService;
        private readonly IAnimeLibraryDataStorage _animeLibraryDataStorage;

        private readonly IAiringNotificationsAdapter _airingNotificationsAdapter;
        private string _timeTillNextAirCache;
        private AnimeItemViewModel _airItem;
        private System.ComponentModel.PropertyChangedEventHandler _airItemHandler;

        private void EnsureAirItemSubscription()
        {
            if (_animeItemReference is AnimeItemViewModel itemVm && !ReferenceEquals(_airItem, itemVm))
            {
                if (_airItem != null && _airItemHandler != null)
                    _airItem.PropertyChanged -= _airItemHandler;
                _airItem = itemVm;
                if (_airItemHandler == null)
                {
                    _airItemHandler = (sender, args) =>
                    {
                        if (args.PropertyName == nameof(AnimeItemViewModel.TimeTillNextAirCache) &&
                            sender is AnimeItemViewModel changedVm)
                        {
                            _timeTillNextAirCache = changedVm.TimeTillNextAirCache;
                            RaisePropertyChanged(() => TimeTillNextAir);
                        }
                        else if (args.PropertyName == nameof(AnimeItemViewModel.MyEpisodesBind) ||
                                 args.PropertyName == nameof(AnimeItemViewModel.MyEpisodesBindShort) ||
                                 args.PropertyName == nameof(AnimeItemViewModel.MyEpisodes) ||
                                 args.PropertyName == nameof(AnimeItemViewModel.MyEpisodesFocused) ||
                                 args.PropertyName == nameof(AnimeItemViewModel.MyStatus) ||
                                 args.PropertyName == nameof(AnimeItemViewModel.MyScore))
                        {
                            UpdateAnimeReferenceUiBindings(Id);
                        }
                    };
                }
                _airItem.PropertyChanged += _airItemHandler;
            }
        }

        //additional fields
        private int _allEpisodes;
        private int _allVolumes;
        private IAnimeData _animeItemReference; //our connection with everything
        public IAnimeData AnimeItemReference => _animeItemReference;

        public bool AnimeMode
        {
            get { return _animeMode; }
            set
            {
                _animeMode = value;
                RaisePropertyChanged(() => RewatchedLabel);
                RaisePropertyChanged(() => RewatchingLabel);
                RaisePropertyChanged(() => AnimeMode);
                // This page is reused across entries, and the header is read once when the tab is
                // built. Without the notification it kept the header of the previous entry, so
                // opening an anime after a manga left it reading CHAPTER.
                RaisePropertyChanged(() => LastAiredHeader);
            }
        }

        private AnimeStaffDataViewModels _animeStaffData;
        private float _globalScore;

        private int _id;
        //crucial fields
        private string _imgUrl;
        public bool _initialized;


        //loaded fields
        private bool _loadedDetails;
        private bool _loadedEpisodes;
        private bool _loadedRecomm;
        private bool _loadedRelated;
        private bool _loadedReviews;
        private bool _loadedCharacters;
        private bool _loadedVideos;
        public bool EpisodesLoaded => _loadedEpisodes;
        public bool DetailsLoaded => _loadedDetails;
        public bool DetailsRowsLoaded => LeftDetailsRow.Count > 0 || RightDetailsRow.Count > 0;
        public bool ReviewsLoaded => _loadedReviews;
        public bool RecommendationsLoaded => _loadedRecomm;
        public bool RelatedLoaded => _loadedRelated;
        public bool CharactersLoaded => _loadedCharacters;


        private List<FavouriteViewModel> _mangaCharacterData;

        public AnimeDetailsPageNavigationArgs PrevArgs { get; private set; }
        private List<string> _synonyms = new List<string>(); //used to increase ann's search reliability
        private bool _animeMode;
        private string _broadcast = "";

        public AnimeDetailsPageViewModel(IClipboardProvider clipboardProvider,
            ISystemControlsLauncherService systemControlsLauncherService, IAnimeLibraryDataStorage animeLibraryDataStorage, IAiringNotificationsAdapter airingNotificationsAdapter)
        {
            _clipboardProvider = clipboardProvider;
            _systemControlsLauncherService = systemControlsLauncherService;
            _animeLibraryDataStorage = animeLibraryDataStorage;
            _airingNotificationsAdapter = airingNotificationsAdapter;
            UpdateScoreFlyoutChoices();
        }

        public bool Initialized
        {
            get { return _initialized; }
            private set
            {
                _initialized = value;
                //OnInitialized?.Invoke(null, null);
            }
        }

        public string Title { get; set; }
        public string Type { get; private set; }
        public string Status { get; private set; }

        private int _pivotVersion;
        public int PivotVersion
        {
            get => _pivotVersion;
            private set
            {
                _pivotVersion = value;
                RaisePropertyChanged(() => PivotVersion);
            }
        }

        public string TimeTillNextAir
        {
            get
            {
                var heroMalIdPeek = (_animeItemReference as AnimeItemViewModel)?.ParentAbstraction?.MalId ?? Id;
                // The status test has to beat every branch below. A series that finished keeps a
                // persisted NextAirUtc written while it was still running, and formatting that
                // straight into the pill is how the hero showed a countdown for an entry that was
                // over months ago.
                if (DataCache.TryRetrieveDataForId(heroMalIdPeek, out var heroVdPeek) && !string.IsNullOrEmpty(heroVdPeek.LastKnownStatus) && !AirTimeUtils.IsCurrentlyAiringStatus(heroVdPeek.LastKnownStatus))
                {
                    if (!string.IsNullOrEmpty(_timeTillNextAirCache))
                    {
                        _timeTillNextAirCache = "";
                        RaisePropertyChanged(() => TimeTillNextAir);
                    }
                    return "";
                }
                if (!string.IsNullOrEmpty(_timeTillNextAirCache))
                {
                    if (_animeItemReference is AnimeItemViewModel hv && DataCache.TryRetrieveDataForId(heroMalIdPeek, out var hvVd) && hvVd.NextAirUtc.HasValue)
                    {
                        var expectedHero = FormatAirCountdown(hvVd.NextAirUtc.Value, DateTime.UtcNow);
                        if (_timeTillNextAirCache != expectedHero)
                        {
                            _timeTillNextAirCache = expectedHero;
                            RaisePropertyChanged(() => TimeTillNextAir);
                            return _timeTillNextAirCache;
                        }
                    }
                    return _timeTillNextAirCache;
                }

                var now = DateTime.UtcNow;
                string result = "";
                var malId = (_animeItemReference as AnimeItemViewModel)?.ParentAbstraction?.MalId ?? Id;
                if (_animeItemReference is AnimeItemViewModel syncVm && !string.IsNullOrEmpty(syncVm.TimeTillNextAirCache))
                {
                    result = syncVm.TimeTillNextAirCache;
                }
                else if (string.IsNullOrEmpty(result) &&
                    DataCache.TryRetrieveDataForId(malId, out var volatileData) &&
                    volatileData.NextAirUtc.HasValue &&
                    (volatileData.NextAirUtc.Value > now || AirTimeUtils.IsInAiringWindow(volatileData.NextAirUtc.Value, now)))
                {
                    result = FormatAirCountdown(volatileData.NextAirUtc.Value, now);
                }

                if (string.IsNullOrEmpty(result) &&
                    ResourceLocator.AiringInfoProvider != null &&
                    ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(malId, out DateTime airDate) &&
                    (airDate > now || AirTimeUtils.IsInAiringWindow(airDate, now)))
                {
                    result = FormatAirCountdown(airDate, now);
                }

                if (string.IsNullOrEmpty(result))
                {
                    // No second opinion any more. The hero used to fall back to the episode list
                    // and then to the weekly broadcast slot, sources the cards never consult, so
                    // the pill in the hero and the pill on the grid could disagree for the same
                    // anime. Everything now comes from AnimeItemViewModel.ResolveAirCountdown,
                    // which is also what the chips use.
                    var status = DataCache.TryRetrieveDataForId(malId, out var statusData)
                        ? statusData.LastKnownStatus
                        : Status;
                    result = AnimeItemViewModel.ResolveAirCountdown(malId, status);
                }

                _timeTillNextAirCache = result;

                if (_animeItemReference is AnimeItemViewModel itemVm)
                    itemVm.RefreshTimeTillNextAirInBackground();

                return result;
            }
        }

        private static string FormatAirCountdown(DateTime airDate, DateTime now)
            => AirTimeUtils.FormatAirCountdown(airDate, now);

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
        public string TrailerUrl { get; private set; }
        public bool HasTrailer => !string.IsNullOrEmpty(TrailerUrl);

        public string StartYear
        {
            get
            {
                if (StartDate == AnimeItemViewModel.InvalidStartEndDate || StartDate == "N/A" || string.IsNullOrEmpty(StartDate))
                    return null;
                return StartDate.Contains("-00-00")
                    ? StartDate.Substring(0, 4)
                    : StartDate.Substring(0, Math.Min(4, StartDate.Length));
            }
        }
        //Dates set by the user
        public string MyStartDate
            =>
            (_animeItemReference?.StartDate ?? AnimeItemViewModel.InvalidStartEndDate) == AnimeItemViewModel.InvalidStartEndDate
                ? "Not set"
                : _animeItemReference?.StartDate;

        public string MyEndDate
            => (_animeItemReference?.EndDate ?? AnimeItemViewModel.InvalidStartEndDate) == AnimeItemViewModel.InvalidStartEndDate ? "Not set" : _animeItemReference?.EndDate
            ;

        public AnimeStaffDataViewModels AnimeStaffData
        {
            get { return _animeStaffData; }
            set
            {
                _animeStaffData = value;
                RaisePropertyChanged(() => AnimeStaffData);
            }
        }

        /// <summary>
        /// A bit of magic... wrapping magic
        /// </summary>
        public class AnimeStaffDataViewModels
        {
            public List<AnimeCharacterStaffModelViewModel> AnimeCharacterPairs { get; set; }
            public List<FavouriteViewModel> AnimeStaff { get; set; }

            public class AnimeCharacterStaffModelViewModel
            {
                public FavouriteViewModel AnimeCharacter { get; set; }
                public FavouriteViewModel AnimeStaffPerson { get; set; }
                public List<FavouriteViewModel> VoiceActors { get; set; }

                public AnimeCharacterStaffModelViewModel(AnimeCharacterStaffModel data)
                {
                    AnimeCharacter = new FavouriteViewModel(data.AnimeCharacter);
                    AnimeStaffPerson = new FavouriteViewModel(data.AnimeStaffPerson);
                    VoiceActors = data.VoiceActors?.Select(actor => new FavouriteViewModel(actor)).ToList() ??
                                  new List<FavouriteViewModel>();
                }
            }

            public AnimeStaffDataViewModels(AnimeStaffData data)
            {
                AnimeCharacterPairs =
                    (data.AnimeCharacterPairs ?? new List<AnimeCharacterStaffModel>())
                    .Select(pair => new AnimeCharacterStaffModelViewModel(pair)).ToList();
                AnimeStaff = (data.AnimeStaff ?? new List<AnimeStaffPerson>())
                    .Select(person => new FavouriteViewModel(person)).ToList();
            }

        }

        public List<FavouriteViewModel> MangaCharacterData
        {
            get { return _mangaCharacterData; }
            set
            {
                _mangaCharacterData = value;
                RaisePropertyChanged(() => MangaCharacterData);
            }
        }

        public SmartObservableCollection<AnimeReviewData> Reviews { get; } = new SmartObservableCollection<AnimeReviewData>();

        public SmartObservableCollection<DirectRecommendationData> Recommendations { get; } =
            new SmartObservableCollection<DirectRecommendationData>();

        public SmartObservableCollection<RelatedAnimeData> RelatedAnime { get; } =
            new SmartObservableCollection<RelatedAnimeData>();

        public List<Tuple<string, string>> LeftDetailsRow { get; set; } =
            new List<Tuple<string, string>>();

        public List<Tuple<string, string>> RightDetailsRow { get; set; } =
            new List<Tuple<string, string>>();

        public ObservableCollection<string> LeftGenres { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> RightGenres { get; } = new ObservableCollection<string>();

        public ObservableCollection<Tuple<string, string>> Information { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public ObservableCollection<Tuple<string, string>> Stats { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public ObservableCollection<string> OPs { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> EDs { get; } = new ObservableCollection<string>();

        /// <summary>
        ///     One list for the merged Overview tab: the Information and Stats rows the scrape
        ///     produced, in a deliberate order, with everything the hero already shows removed.
        /// </summary>
        public ObservableCollection<Tuple<string, string>> DetailsRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public ObservableCollection<DetailChipViewModel> GenreChips { get; } =
            new ObservableCollection<DetailChipViewModel>();

        public ObservableCollection<DetailChipViewModel> StudioChips { get; } =
            new ObservableCollection<DetailChipViewModel>();

        public bool StudiosVisible => StudioChips.Count > 0;

        public string StudiosSectionTitle => AnimeMode ? "STUDIOS" : "AUTHORS";

        private List<AuthorInfo> _authorDetails = new List<AuthorInfo>();
        private bool _loadingMangaAuthors;
        private bool _mangaAuthorsLoaded;

        public ObservableCollection<MangaAuthorProfile> MangaAuthors { get; } =
            new ObservableCollection<MangaAuthorProfile>();

        public bool HasMangaAuthors => !AnimeMode && (_authorDetails.Count > 0 || MangaAuthors.Count > 0);

        public string StaffTabTitle =>
            AnimeMode ? "Staff" : (_authorDetails.Count == 1 ? "Author" : "Authors");

        public bool LoadingMangaAuthors
        {
            get => _loadingMangaAuthors;
            private set
            {
                if (_loadingMangaAuthors == value) return;
                _loadingMangaAuthors = value;
                RaisePropertyChanged(() => LoadingMangaAuthors);
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
            }
        }

        public bool MangaAuthorsLoaded => _mangaAuthorsLoaded;
        public bool MangaAuthorsEmptyVisible => !AnimeMode && !LoadingMangaAuthors && MangaAuthors.Count == 0;
        public bool MangaAuthorsContentVisible => !AnimeMode && !LoadingMangaAuthors && MangaAuthors.Count > 0;

        public class MangaAuthorProfile
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public string Role { get; set; }
            public bool HasRole => !string.IsNullOrWhiteSpace(Role);
            public string ImgUrl { get; set; }
            public string Bio { get; set; }
            public bool HasBio => !string.IsNullOrWhiteSpace(Bio);
            public List<AnimeLightEntry> Works { get; set; } = new List<AnimeLightEntry>();
            public bool HasWorks => Works.Count > 0;
        }

        public ObservableCollection<Tuple<string, string>> UserDateRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public bool UserDatesVisible => !AddAnimeVisibility && UserDateRows.Count > 0;

        public ObservableCollection<AnimeExternalLink> LinkChips { get; } =
            new ObservableCollection<AnimeExternalLink>();

        public ObservableCollection<Tuple<string, string>> AltTitleRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public string ProducersText { get; private set; } = "";
        public string StreamingText { get; private set; } = "";

        private const int MoreInfoCollapsedLines = 2;
        private const int MoreInfoCollapseThreshold = 80;
        private string _moreInfoText = "";
        private bool _moreInfoExpandedFlag;

        public string MoreInfoText
        {
            get => _moreInfoText;
            private set => _moreInfoText = value ?? "";
        }

        public string MoreInfoFullText => MoreInfoText;

        public bool MoreInfoVisible => !string.IsNullOrWhiteSpace(MoreInfoText);

        private static bool ShouldShowMoreInfoToggle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            if (text.Length > MoreInfoCollapseThreshold)
                return true;

            var lines = text.Split('\n');
            if (lines.Length > MoreInfoCollapsedLines)
                return true;

            int estimatedLines = 0;
            foreach (var line in lines)
            {
                estimatedLines += Math.Max(1, (int)Math.Ceiling(line.Length / 40.0));
                if (estimatedLines > MoreInfoCollapsedLines)
                    return true;
            }

            return false;
        }

        public bool MoreInfoHasMore => ShouldShowMoreInfoToggle(MoreInfoText);
        public bool MoreInfoExpanded => _moreInfoExpandedFlag;

        /// <summary>Two lines of note until the reader asks for the rest of it.</summary>
        public int MoreInfoMaxLines => MoreInfoExpanded ? int.MaxValue : MoreInfoCollapsedLines;
        public string MoreInfoToggleText => MoreInfoExpanded ? "Show less" : "Show more";
        public bool MoreInfoToggleVisible => MoreInfoHasMore;

        public void SetMoreInfoExpanded()
        {
            if (!MoreInfoHasMore)
                return;
            _moreInfoExpandedFlag = !_moreInfoExpandedFlag;
            RaisePropertyChanged(() => MoreInfoExpanded);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
        }
        public bool LinksVisible => LinkChips.Count > 0;
        public bool AltTitlesVisible => AltTitleRows.Count > 0;
        public bool ProducersVisible => !string.IsNullOrWhiteSpace(ProducersText);
        public bool GenresVisible => GenreChips.Count > 0;

        /// <summary>
        ///     The OP/ED tab hides itself entirely for manga and for entries with no themes, rather
        ///     than showing an empty tab. Both properties are raised whenever the lists are refilled.
        /// </summary>
        public bool OpEdVisible => AnimeMode && (OPs.Count > 0 || EDs.Count > 0);
        public bool OpsVisible => AnimeMode && OPs.Count > 0;
        public bool EdsVisible => AnimeMode && EDs.Count > 0;
        public bool OpEdEmptyVisible => AnimeMode && OPs.Count == 0 && EDs.Count == 0;

        /// <summary>
        ///     Rank, popularity, members and favourites. They used to be four cards at 18sp, which
        ///     is the most space on the page given to the least actionable numbers; four plain rows
        ///     say the same thing in a fraction of the space.
        /// </summary>
        public ObservableCollection<Tuple<string, string>> MalStatRows { get; } =
            new ObservableCollection<Tuple<string, string>>();

        public bool MalStatsVisible => MalStatRows.Count > 0;

private static string FormatCompact(int value)
        {
            if (value >= 1000000)
                return (value / 1000000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "M";
            if (value >= 1000)
                return (value / 1000d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "K";
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Recovers a number out of a scraped label such as "#1,204" or "1.2M". Used only for the
        ///     MAL stats rows when the structured payload had no value and the text scrape did.
        /// </summary>
        private static int ParseLeadingNumber(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return 0;
            var digits = new string(text.Where(c => char.IsDigit(c) || c == '.').ToArray());
            if (string.IsNullOrEmpty(digits) || !double.TryParse(digits, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                return 0;
            if (text.IndexOf('M') >= 0 || text.IndexOf('m') >= 0) return (int)(value * 1000000);
            if (text.IndexOf('K') >= 0 || text.IndexOf('k') >= 0) return (int)(value * 1000);
            return (int)value;
        }

        /// <summary>
        ///     The hero already prints the year, the episode count, the score, the status, the
        ///     media type and the next air countdown, so those never reach the tab. Premiered and
        ///     Aired are NOT in that list on purpose: the hero only has the start year, and the
        ///     season and the end date are things the hero does not say.
        /// </summary>
        private static readonly HashSet<string> HeroOwnedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Type", "Episodes", "Chapters", "Volumes", "Status", "Studios", "Studio",
            "Genre", "Genres", "Themes", "Theme", "Demographic", "Demographics", "Explicit Genres",
            "Alt. Titles", "Alternative", "Alternative Titles", "Synonyms", "Japanese", "English",
            "Score", "Rank", "Popularity", "Members", "Favorites", "Favourites",
            // Lives in the MAL section instead, next to the numbers it qualifies.
            "Scored by"
        };

        /// <summary>
        ///     The scrape and the structured payload call the same things different things. Both
        ///     reach this tab, so the label has to be canonicalised before the dedupe runs or the
        ///     same fact turns up twice under two names.
        /// </summary>
        private static string NormalizeRowLabel(string label)
        {
            switch (label.Trim())
            {
                case "Studios":
                case "Studio":
                    return "Studio";
                case "Producer":
                    return "Producers";
                case "Licensors":
                case "Licensor":
                    // Not its own row: an entry with no streaming list falls back to the licensors,
                    // and showing both would say the same thing twice.
                    return "";
                default:
                    return label.Trim();
            }
        }

        /// <summary>
        ///     Section order for the merged tab. Anything the scrape produced that is not named here
        ///     still gets shown, after the ones that are, in the order it arrived.
        /// </summary>
        private static readonly string[] DetailsRowOrder =
        {
            "Premiered", "Aired", "Published", "Duration", "Rating", "Broadcast", "Source",
            "Serialization", "Producers"
        };

        private void BuildDetailsRows(IEnumerable<Tuple<string, string>> information,
            IEnumerable<Tuple<string, string>> stats, string seasonFallback)
        {
            var rows = new List<Tuple<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string label, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var canonical = NormalizeRowLabel(label);
                if (string.IsNullOrEmpty(canonical)) return;
                if (HeroOwnedFields.Contains(canonical)) return;
                if (!seen.Add(canonical)) return;
                rows.Add(new Tuple<string, string>(canonical, value.Trim()));
            }

            var merged = new List<Tuple<string, string>>();
            merged.AddRange(information ?? Enumerable.Empty<Tuple<string, string>>());
            merged.AddRange(stats ?? Enumerable.Empty<Tuple<string, string>>());

            foreach (var label in DetailsRowOrder)
                foreach (var row in merged)
                    if (row.Item1.Equals(label, StringComparison.OrdinalIgnoreCase))
                        Add(row.Item1, row.Item2);

            bool hasPremiered = rows.Any(r => r.Item1.Equals("Premiered", StringComparison.OrdinalIgnoreCase));
            if (!hasPremiered && !string.IsNullOrWhiteSpace(seasonFallback))
            {
                seen.Add("Premiered");
                rows.Insert(0, new Tuple<string, string>("Premiered", seasonFallback.Trim()));
            }

            // Producers go here like everything else, and the Add helper drops them whenever
            // there is nothing to say. Studios/Authors already have their own chip section above,
            // and streaming/licensors are parsed but never shown.
            Add("Producers", ProducersText);

            foreach (var row in merged)
            {
                if (!AnimeMode && StudioChips.Count > 0 &&
                    (row.Item1.Equals("Author", StringComparison.OrdinalIgnoreCase) ||
                     row.Item1.Equals("Authors", StringComparison.OrdinalIgnoreCase)))
                    continue;
                Add(row.Item1, row.Item2);
            }

            bool hasAired = rows.Any(r => r.Item1.Equals("Aired", StringComparison.OrdinalIgnoreCase) ||
                                          r.Item1.Equals("Published", StringComparison.OrdinalIgnoreCase));
            if (!hasAired && !string.IsNullOrWhiteSpace(StartDate) && StartDate != "N/A" && StartDate != AnimeItemViewModel.InvalidStartEndDate)
            {
                var airedText = !string.IsNullOrWhiteSpace(EndDate) && EndDate != "N/A" && EndDate != AnimeItemViewModel.InvalidStartEndDate
                    ? $"{StartDate} to {EndDate}"
                    : $"{StartDate} to ?";
                rows.Add(new Tuple<string, string>(AnimeMode ? "Aired" : "Published", airedText));
            }

            DetailsRows.Clear();
            foreach (var row in rows)
                DetailsRows.Add(row);

            UpdateLastAiredInDetailsRows();
            UpdateUserDatesInDetailsRows();

            MalStatRows.Clear();
            if (_rankNumber > 0) MalStatRows.Add(new Tuple<string, string>("Rank", $"#{_rankNumber}"));
            if (_popularityNumber > 0) MalStatRows.Add(new Tuple<string, string>("Popularity", $"#{_popularityNumber}"));
            // Members and Favourites used to be printed compact ("188.2K") while the line next to
            // them printed the full scrape, so one block mixed precisions. Full numbers everywhere.
            if (_membersNumber > 0) MalStatRows.Add(new Tuple<string, string>("Members", _membersNumber.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            if (_favoritesNumber > 0) MalStatRows.Add(new Tuple<string, string>("Favorites", _favoritesNumber.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            var scoredBy = (stats ?? Enumerable.Empty<Tuple<string, string>>())
                .FirstOrDefault(r => r.Item1.Equals("Scored by", StringComparison.OrdinalIgnoreCase));
            if (scoredBy != null && !string.IsNullOrWhiteSpace(scoredBy.Item2))
                MalStatRows.Add(new Tuple<string, string>("Scored by", NormalizeCount(scoredBy.Item2)));
            RaisePropertyChanged(() => MalStatsVisible);
        }

        /// <summary>
        ///     The scrape can carry "26.189 users" ( MAL prints the group separator of the reader's
        ///     locale, and the app may also have been started in another one). Turn the count into
        ///     an invariant, grouped number, dropping the redundant "users" suffix: the row label
        ///     already says "Scored by".
        /// </summary>
        private static string NormalizeCount(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;
            var value = text.Trim();
            if (value.EndsWith(" users", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(0, value.Length - 6).Trim();
            // A plain count always round-trips under at least one of the two cultures.
            if (int.TryParse(value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.CurrentCulture, out var count) ||
                int.TryParse(value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out count))
                return count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return value;
        }

        private void UpdateLastAiredInDetailsRows()
        {
            var existing = DetailsRows.FirstOrDefault(r =>
                r.Item1.Equals("Last aired", StringComparison.OrdinalIgnoreCase) ||
                r.Item1.Equals("Last chapter", StringComparison.OrdinalIgnoreCase));
            if (existing != null)
                DetailsRows.Remove(existing);

            var isOngoing = !string.IsNullOrWhiteSpace(Status) &&
                (Status.IndexOf("Airing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 Status.IndexOf("Publishing", StringComparison.OrdinalIgnoreCase) >= 0);

            if (isOngoing && !string.IsNullOrWhiteSpace(LastAiredValue))
            {
                var label = AnimeMode ? "Last aired" : "Last chapter";
                var value = AnimeMode ? $"EP {LastAiredValue}" : $"Ch. {LastAiredValue}";
                DetailsRows.Insert(0, new Tuple<string, string>(label, value));
            }
        }

        public void UpdateUserDatesInDetailsRows()
        {
            UserDateRows.Clear();
            if (!AddAnimeVisibility)
            {
                if (!string.IsNullOrWhiteSpace(MyStartDate) && MyStartDate != "Not set")
                    UserDateRows.Add(new Tuple<string, string>(AnimeMode ? "Watched from" : "Read from", MyStartDate));
                if (!string.IsNullOrWhiteSpace(MyEndDate) && MyEndDate != "Not set")
                    UserDateRows.Add(new Tuple<string, string>(AnimeMode ? "Watched until" : "Read until", MyEndDate));
            }
            RaisePropertyChanged(() => UserDatesVisible);
        }

        private static string CleanMoreInfo(string moreInfo)
        {
            if (string.IsNullOrWhiteSpace(moreInfo))
                return "";
            // AniDB stamps its attribution on the block and it is never worth a line of our own.
            var text = Regex.Replace(moreInfo, @"\(Source:\s*[^)]+\)", "");
            text = Regex.Replace(text, @"\r\n?|\n", " ");
            text = Regex.Replace(text, @"\s{2,}", " ");
            return text.Trim();
        }

        private void FillGenreChips(AnimeGeneralDetailsData data)
        {
            GenreChips.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(IEnumerable<string> source)
            {
                foreach (var raw in source ?? Enumerable.Empty<string>())
                {
                    var value = Utils.Utilities.FirstCharToUpper(raw?.Trim() ?? "");
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    GenreChips.Add(new DetailChipViewModel(value, ResolveGenre(value)));
                }
            }

            Add(data.Themes);
            Add(data.Genres);
            Add(data.Demographics);
            Add(data.ExplicitGenres);
            FillStudioChips(data);
        }

        private void FillStudioChips(AnimeGeneralDetailsData data)
        {
            StudioChips.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (AnimeMode)
            {
                foreach (var raw in data.Studios ?? Enumerable.Empty<string>())
                {
                    var value = Utils.Utilities.FirstCharToUpper(raw?.Trim() ?? "");
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    StudioChips.Add(new DetailChipViewModel(value, studio: ResolveStudio(value)));
                }
            }
            else
            {
                foreach (var raw in data.Authors ?? Enumerable.Empty<string>())
                {
                    var value = raw?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(value) || !seen.Add(value))
                        continue;
                    StudioChips.Add(new DetailChipViewModel(value));
                }
            }
            RaisePropertyChanged(() => StudiosSectionTitle);
            RaisePropertyChanged(() => StudiosVisible);
        }

        /// <summary>
        ///     Both enums spell their members without spaces or punctuation while MAL writes them
        ///     with, so "Martial Arts" has to meet <c>MartialArts</c> and "Sci-Fi" has to meet
        ///     <c>SciFi</c>. Comparing with the non letters dropped makes that a lookup instead of a
        ///     table of aliases, and a name that matches nothing simply stays a plain chip.
        /// </summary>
        private static string Normalize(string value)
            => new string((value ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        /// <summary>
    ///     MAL renamed several genres without renaming their ids, and the enum kept the original
    ///     spellings, so five names that come back from the API have no entry to match on their own:
    ///     Avant Garde against AvanteGarde, Shoujo Ai against GirlsLove, Shounen Ai against
    ///     BoysLove, Thriller against Suspense, and Erotica which the enum calls Erotica under a
    ///     different member. Left out they were showing as untappable chips while the search page,
    ///     which lists the enum, offered them.
    /// </summary>
    private static readonly Dictionary<string, string> GenreAliases = new(StringComparer.Ordinal)
    {
        ["avantgarde"] = nameof(AnimeGenreSearch.AvanteGarde),
        ["shoujoai"] = nameof(AnimeGenreSearch.GirlsLove),
        ["shounenai"] = nameof(AnimeGenreSearch.BoysLove),
        ["thriller"] = nameof(AnimeGenreSearch.Suspense),
        ["gourmet"] = nameof(AnimeGenreSearch.Gourmet),
        ["awardwinning"] = nameof(AnimeGenreSearch.AwardWinning),
        ["worklife"] = nameof(AnimeGenreSearch.WorkLife),
    };

    private static readonly Dictionary<string, AnimeGenreSearch> GenresByName = BuildNameMap<AnimeGenreSearch>();

        private static readonly Dictionary<string, AnimeStudios> StudiosByName = BuildNameMap<AnimeStudios>();

        private static Dictionary<string, T> BuildNameMap<T>() where T : struct, Enum
        {
            var map = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var value in System.Enum.GetValues(typeof(T)).Cast<T>())
                map[Normalize(value.ToString())] = value;
            return map;
        }

        private static AnimeGenreSearch? ResolveGenre(string name)
        {
            var key = Normalize(name);
            if (GenresByName.TryGetValue(key, out var genre))
                return genre;
            // An alias is an api name, so it points at a member by name rather than being looked up
            // itself: both go through the same map afterwards, which also keeps an alias that has
            // gone stale from resolving to nothing rather than throwing.
            if (GenreAliases.TryGetValue(key, out var member) &&
                GenresByName.TryGetValue(Normalize(member), out var aliased))
                return aliased;
            return null;
        }

        private static AnimeStudios? ResolveStudio(string name)
            => StudiosByName.TryGetValue(Normalize(name), out var studio) ? studio : (AnimeStudios?)null;

        private void FillLinkChips(AnimeGeneralDetailsData data)
        {
            LinkChips.Clear();
            if (data.ExternalLinks == null)
                return;
            // Four is the number that still reads as a row of chips rather than a wall.
            foreach (var link in data.ExternalLinks.Where(l => l != null && !string.IsNullOrWhiteSpace(l.Url))
                         .Take(5))
            {
                LinkChips.Add(link);
            }
        }

        private void FillAltTitles(AnimeGeneralDetailsData data)
        {
            AltTitleRows.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(data.Title))
                seen.Add(data.Title.Trim());

            if (!string.IsNullOrWhiteSpace(data.TitleJapanese))
            {
                var jp = data.TitleJapanese.Trim();
                if (seen.Add(jp))
                    AltTitleRows.Add(new Tuple<string, string>("Japanese", jp));
            }
            if (!string.IsNullOrWhiteSpace(data.TitleEnglish))
            {
                var en = data.TitleEnglish.Trim();
                if (seen.Add(en))
                    AltTitleRows.Add(new Tuple<string, string>("English", en));
            }
            foreach (var synonym in data.Synonyms ?? new List<string>())
            {
                var cleaned = Regex.Replace(synonym, @" ?\(.*?\)", string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length <= 2 || !seen.Add(cleaned))
                    continue;
                AltTitleRows.Add(new Tuple<string, string>("Also", cleaned));
            }
        }

        /// <summary>AnimeThemes results for the current entry, filled in by the OP/ED pre-cache.</summary>
        public List<AnimeThemesHelper.ThemeVideo> OpEdThemes { get; set; } = new List<AnimeThemesHelper.ThemeVideo>();

        public SmartObservableCollection<AnimeEpisode> Episodes { get; } = new SmartObservableCollection<AnimeEpisode>();

        public ObservableCollection<AnimeVideoData> AvailableVideos { get;  } = new ObservableCollection<AnimeVideoData>();

        public static List<string> ScoreFlyoutChoices { get; set; }

        public int Id
        {
            get { return _id; }
            set
            {
                _id = value;
                if (value <= 0)
                    PrevArgs = null;
            }
        }

        public int MalId { get; set; }

        public int AllEpisodes
        {
            get { return _allEpisodes > 0 ? _allEpisodes : (_animeItemReference?.AllEpisodes ?? 0); }
            set
            {
                _allEpisodes = value;
                RaisePropertyChanged(() => AllEpisodes);
                RaisePropertyChanged(() => AllEpisodesBind);
                RaisePropertyChanged(() => HeroEpisodesChipBind);
                RaisePropertyChanged(() => ShowHeroEpisodesChip);
                RaisePropertyChanged(() => MyEpisodesBind);
                RaisePropertyChanged(() => MyEpisodesStepperBind);
                RaisePropertyChanged(() => HeroProgressFraction);
                RaisePropertyChanged(() => IsHeroProgressVisible);
            }
        }

        public int AllVolumes
        {
            get { return _animeItemReference?.AllVolumes ?? _allVolumes; }
            private set { _allVolumes = value; }
        }

        public DirectRecommendationData CurrentRecommendationsSelectedItem { get; set; }

        public async Task InitAsync(AnimeDetailsPageNavigationArgs param, bool fakeDelay = true)
        {
            await _initGate.WaitAsync();
            try
            {
                await InitAsyncCore(param, fakeDelay);
            }
            finally
            {
                _initGate.Release();
            }
        }

        private async Task InitAsyncCore(AnimeDetailsPageNavigationArgs param, bool fakeDelay = true)
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            Initialized = false;
            LoadingGlobal = false;
            //wait for UI
            if (fakeDelay)
                await Task.Delay(5);
            ViewModelLocator.GeneralMain.IsCurrentStatusSelectable = true;


            //details reset - only for a DIFFERENT entry; back-nav to the same entry keeps loaded data
            var sameEntry = Id > 0 && Id == param.Id && AnimeMode == param.AnimeMode;
            if (!sameEntry)
            {
                _loadedDetails = _loadedEpisodes = _loadedReviews = _loadedRecomm = _loadedRelated = _loadedVideos = _loadedCharacters = false;
                DetailsAvailable = false;
                DetailedDataVisibility = false;
                NoRecommDataNoticeVisibility = false;
                LastAired = "";
                _timeTillNextAirCache = "";
                Synopsis = "";
                Type = "";
                Status = "";
                StartDate = "N/A";
                EndDate = "N/A";
                GeneralRank = "";
                GeneralPopularity = "";
                GeneralStudios = "";
                GeneralFavorites = "";
                GeneralMembers = "";
                GeneralSeason = "";
                TrailerUrl = "";
                _rankNumber = 0;
                _popularityNumber = 0;
                _membersNumber = 0;
                _favoritesNumber = 0;
                ProducersText = "";
                StreamingText = "";
                MoreInfoText = "";
                _moreInfoExpandedFlag = false;
                GenreChips.Clear();
                StudioChips.Clear();
                LinkChips.Clear();
                AltTitleRows.Clear();
                DetailsRows.Clear();
                UserDateRows.Clear();
                MalStatRows.Clear();
                _authorDetails = new List<AuthorInfo>();
                _mangaAuthorsLoaded = false;
                _loadingMangaAuthors = false;
                MangaAuthors.Clear();
                RaisePropertyChanged(() => HasMangaAuthors);
                RaisePropertyChanged(() => StaffTabTitle);
                RaisePropertyChanged(() => LoadingMangaAuthors);
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
                RaisePropertyChanged(() => UserDatesVisible);
                RaisePropertyChanged(() => StudiosSectionTitle);
                _imgUrl = "";
                _detailImage = "";
                _broadcast = "";
                _synonyms.Clear();
                Episodes.Clear();
                Recommendations.ReplaceRange(Array.Empty<DirectRecommendationData>());
                RelatedAnime.Clear();
                DetailsPivotSelectedIndex = 0;
                RaisePropertyChanged(() => LastAired);
                RaisePropertyChanged(() => LastAiredValue);
                RaisePropertyChanged(() => Synopsis);
                RaisePropertyChanged(() => Type);
                RaisePropertyChanged(() => ShowHeroEpisodesChip);
                RaisePropertyChanged(() => HeroEpisodesChipBind);
                RaisePropertyChanged(() => Status);
                RaisePropertyChanged(() => StartDate);
                RaisePropertyChanged(() => EndDate);
                RaisePropertyChanged(() => GeneralRank);
                RaisePropertyChanged(() => GeneralPopularity);
                RaisePropertyChanged(() => GeneralStudios);
                RaisePropertyChanged(() => GeneralFavorites);
                RaisePropertyChanged(() => GeneralMembers);
RaisePropertyChanged(() => GeneralSeason);
            RaisePropertyChanged(() => ProducersText);
            RaisePropertyChanged(() => ProducersVisible);
            RaisePropertyChanged(() => StreamingText);
            RaisePropertyChanged(() => MoreInfoText);
            RaisePropertyChanged(() => MoreInfoFullText);
            RaisePropertyChanged(() => MoreInfoExpanded);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
            RaisePropertyChanged(() => MoreInfoToggleVisible);
            RaisePropertyChanged(() => MoreInfoVisible);
            RaisePropertyChanged(() => MoreInfoHasMore);
            RaisePropertyChanged(() => LinksVisible);
            RaisePropertyChanged(() => AltTitlesVisible);
            RaisePropertyChanged(() => GenresVisible);
            // HasTrailer is what the button binds to, not TrailerUrl, so announcing TrailerUrl
            // alone leaves IsVisible stuck at whatever it evaluated to when the page attached.
            RaisePropertyChanged(() => HasTrailer);
            RaisePropertyChanged(() => TrailerUrl);
            RaisePropertyChanged(() => DetailImage);
            }
            var t1Reset = t0.ElapsedMilliseconds;

            var heroSyncBefore = _timeTillNextAirCache;
            //basic init assignment
            _animeItemReference = param.AnimeItem;
            if (_animeItemReference is AnimeItemViewModel immediateAuth && immediateAuth.Auth)
            {
                MyDetailsVisibility = true;
                AddAnimeVisibility = false;
                PopulateStartEndDates();
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
                RaisePropertyChanged(() => MyStatusBind);
                RaisePropertyChanged(() => MyEpisodesBind);
                RaisePropertyChanged(() => MyEpisodesStepperBind);
                RaisePropertyChanged(() => MyStartDate);
                RaisePropertyChanged(() => MyEndDate);
                RaisePropertyChanged(() => RewatchCount);
                RaisePropertyChanged(() => IsRewatching);
                UpdateUserDatesInDetailsRows();
            }
            // Pre-populate hero from grid item for instant visual feedback (like v2)
            if (param.AnimeItem is AnimeItemViewModel heroVm && !string.IsNullOrEmpty(heroVm.ImgUrl))
            {
                _imgUrl = MalImageUrl.Normalize(heroVm.ImgUrl);
                DetailImage = _imgUrl;
                RaisePropertyChanged(() => DetailImage);
                RaisePropertyChanged(() => Title);
            }
            EnsureAirItemSubscription();
            // force sync from itemVm (already seeded from provider/episodes) instead of computing stale fallback
            if (_animeItemReference is AnimeItemViewModel itemVm)
            {
                _timeTillNextAirCache = itemVm.TimeTillNextAirCache;
            }
            RaisePropertyChanged(() => TimeTillNextAir);
            AnimeMode = param.AnimeMode;
            Id = param.Id;
            Title = param.Title;
            if (Settings.SelectedApiType == ApiType.Mal)
                MalId = Id;
            else
                MalId = -1; //we will find this thing later

            //is manga stuff visibile
            if (AnimeMode)
            {
                MyVolumesVisibility = false;
                HiddenPivotItemIndex = -1;
            }
            else
            {
                MyVolumesVisibility = true;
                HiddenPivotItemIndex = 1;
            }
            //Add/Rem
            IsRemoveAnimeButtonEnabled = false;
            IsAddAnimeButtonEnabled = false;
            //favs
            IsFavourite = FavouritesManager.IsFavourite(AnimeMode ? FavouriteType.Anime : FavouriteType.Manga,
                Id.ToString());
            //staff - only wipe for a DIFFERENT entry; back-nav to the same entry keeps
            //the already-loaded data so the Characters/Staff tabs don't go blank.
            if (!sameEntry)
            {
                CharactersGridVisibility = MangaCharacterGridVisibility = false;
                LoadCharactersButtonVisibility = true;
                AnimeStaffData = null;
                MangaCharacterData = null;
            }
            //so there will be no floting start/end dates
            MyDetailsVisibility = false;
            StartDateValid = false;
            EndDateValid = false;

            if (AnimeMode)
            {
                Status1Label = "Watching";
                Status5Label = "Plan to watch";
                WatchedEpsLabel = "EPISODES";
                UpdateEpsUpperLabel = "EPISODES";
                if (_animeItemReference is AnimeItemViewModel vm)
                {
                    if (!vm.Auth || !vm.Airing || vm.AllEpisodes <= 0)
                    {
                        AiringNotificationsButtonVisibility = AreAirNotificationsEnabled = false;
                    }
                    else
                    {
                        AiringNotificationsButtonVisibility = true;
                        AreAirNotificationsEnabled = _airingNotificationsAdapter.AreNotificationRegistered(Id.ToString());
                    }
                }
                else
                    AiringNotificationsButtonVisibility = AreAirNotificationsEnabled = false;
            }
            else
            {
                Status1Label = "Reading";
                Status5Label = "Plan to read";
                WatchedEpsLabel = "Read\nchapters";
                UpdateEpsUpperLabel = "Read\nchapters";
                LoadCharactersButtonVisibility = false;
                AiringNotificationsButtonVisibility = false;
            }

            if (_animeItemReference == null || _animeItemReference is AnimeSearchItemViewModel ||
                (_animeItemReference is AnimeItemViewModel && !(_animeItemReference as AnimeItemViewModel).Auth))
                //if we are from search or from unauthenticated item let's look for proper abstraction
            {
                var possibleRef =
                    await ViewModelLocator.AnimeList.TryRetrieveAuthenticatedAnimeItem(param.Id, AnimeMode);
                if (possibleRef == null) // else we don't have this item
                {
                    AddAnimeVisibility = true;
                    MyDetailsVisibility = false;
                }
                else
                    _animeItemReference = possibleRef;
                EnsureAirItemSubscription();
            } // else we already have it
            var t2AuthRef = t0.ElapsedMilliseconds;

            if ((_animeItemReference as AnimeItemViewModel)?.Auth ?? false)
            {
                //we have item on the list , so there's valid data here
                MyDetailsVisibility = true;
                AddAnimeVisibility = false;
                IsRemoveAnimeButtonEnabled = true;
                IsAddAnimeButtonEnabled = false;
                PopulateStartEndDates();
                //tags
                if (Settings.SelectedApiType == ApiType.Mal)
                {
                    var tags = string.IsNullOrEmpty(_animeItemReference.Notes)
                        ? new List<string>()
                        : _animeItemReference.Notes.Contains(",")
                            ? _animeItemReference.Notes.Split(new[] {','}, StringSplitOptions.RemoveEmptyEntries)
                                .ToList()
                            : new List<string> {_animeItemReference.Notes};
                    var collection = new ObservableCollection<string>(tags);
                    MyTags = collection;
                }
                UpdateAnimeReferenceUiBindings(param.Id);
            }
            else
            {
                IsRemoveAnimeButtonEnabled = false;
                IsAddAnimeButtonEnabled = true;
                MyTags = new ObservableCollection<string>();
                RaisePropertyChanged(() => MyScoreBind);
                RaisePropertyChanged(() => IsMyScoreSet);
            }

            switch (param.Source)
            {
                case PageIndex.PageSearch:
                case PageIndex.PageMangaSearch:
                    await FetchData(false, param.Source, !sameEntry);
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageAnimeList:
                case PageIndex.PageMangaList:
                case PageIndex.PageProfile:
                case PageIndex.PageHistory:
                case PageIndex.PageArticles:
                case PageIndex.PageForumIndex:
                case PageIndex.PageStaffDetails:
                case PageIndex.PageCharacterDetails:
                case PageIndex.PageCalendar:
                case PageIndex.PagePopularVideos:
                case PageIndex.PageListComparison:
                case PageIndex.PageClubDetails:
                case PageIndex.PageSearchEverywhere:
                case PageIndex.PageDiscover:
                    await FetchData(false, param.Source, !sameEntry);
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    if (ViewModelLocator.Mobile || (!ViewModelLocator.Mobile && param.Source != PageIndex.PageProfile && param.Source != PageIndex.PageClubDetails))
                        ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageAnimeDetails:
                    await FetchData(false, param.Source, clearEnrichment: !sameEntry);
                    if (param.RegisterBackNav) //we are already going back
                    {
                        ViewModelLocator.NavMgr.RegisterBackNav(param.PrevPageSetup as AnimeDetailsPageNavigationArgs);
                    }
                    break;
                case PageIndex.PageRecomendations:
                    if (param.AnimeElement != null)
                    {
                        ExtractData(param.AnimeElement, !sameEntry);
                    }
                    else
                    {
                        await FetchData(false, param.Source, clearEnrichment: !sameEntry);
                    }

                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    ViewModelLocator.NavMgr.RegisterBackNav(param.Source, param.PrevPageSetup);
                    break;
                case PageIndex.PageNotificationHub:
                case PageIndex.PageFeeds:
                    if (PrevArgs != null)
                        ViewModelLocator.NavMgr.RegisterBackNav(PrevArgs);
                    await FetchData(false, param.Source, !sameEntry);
                    break;
            }

            PrevArgs = param;
            PrevArgs.RegisterBackNav = false;
            PrevArgs.Source = PageIndex.PageAnimeDetails;

            Initialized = true;

            var totalMs = t0.ElapsedMilliseconds;
            if (t1Reset > 80 || t2AuthRef - t1Reset > 80 || totalMs - t2AuthRef > 80)
                CoreLog.Warn("Perf", $"details-init-vm reset={t1Reset}ms authRef={t2AuthRef - t1Reset}ms fetch={totalMs - t2AuthRef}ms total={totalMs}ms id={Id}");
        }

        private void OpenMalPage()
        {
            if (Settings.SelectedApiType == ApiType.Mal)
            {
                _systemControlsLauncherService.LaunchUri(
                    new Uri($"https://myanimelist.net/{(AnimeMode ? "anime" : "manga")}/{Id}"));
            }
            else
            {
                _systemControlsLauncherService.LaunchUri(
                    new Uri($"https://hummingbird.me/{(AnimeMode ? "anime" : "manga")}/{Id}"));
            }
        }

        private async void NavigateDetails(IDetailsPageArgs args)
        {
            if (Settings.SelectedApiType == ApiType.Hummingbird)
                //recoms and review have mal id so we have to walk around thid
            {

            }
            ViewModelLocator.GeneralMain
                .Navigate(PageIndex.PageAnimeDetails,
                    new AnimeDetailsPageNavigationArgs(args.Id, args.Title, null, null,
                            new AnimeDetailsPageNavigationArgs(Id, Title, null, _animeItemReference)
                            {
                                Source = PageIndex.PageAnimeDetails,
                                RegisterBackNav = false,
                                AnimeMode = AnimeMode,
                                SourceTabIndex = DetailsPivotSelectedIndex
                            })
                        {
                            Source = PageIndex.PageAnimeDetails,
                            AnimeMode = args.Type == RelatedItemType.Anime,
                            SourceTabIndex = DetailsPivotSelectedIndex
                        });
        }

        /// <summary>
        ///     Launches update of all UI bound variables.
        /// </summary>
        /// <param name="callerId">Anime item id that calls this thing.</param>
        public void UpdateAnimeReferenceUiBindings(int callerId)
        {
            if (callerId != Id)
                return;

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();

            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => MyVolumesBind);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyScore);
            RaisePropertyChanged(() => MyScoreBind);
            RaisePropertyChanged(() => IsMyScoreSet);
            RaisePropertyChanged(() => MyStartDate);
            RaisePropertyChanged(() => MyEndDate);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => IsRewatchingButtonVisibility);
        }


        public void UpdateScoreFlyoutChoices()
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
                    "1 - Appalling"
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
                    "0.5 - Appalling"
                };
        }



        #region ChangeStuff

        #region IncrementDecrementRelay

        public bool IsIncrementButtonEnabled
        {
            get
            {
                if (AddAnimeVisibility)
                    return Credentials.Authenticated;
                if (!Credentials.Authenticated)
                    return false;
                if (AllEpisodes != 0 && MyEpisodes >= AllEpisodes)
                    return false;
                return true;
            }
        }

        public bool IsDecrementButtonEnabled
        {
            get
            {
                if (AddAnimeVisibility)
                    return false;
                if (!Credentials.Authenticated)
                    return false;
                if (MyEpisodes <= 0)
                    return false;
                return true;
            }
        }

        private ICommand _incrementEpsCommand;
        private ICommand _decrementEpsCommand;

        /// <summary>
        ///     The stepper's plus, held in a field rather than built on each read.
        /// </summary>
        /// <remarks>
        ///     RelayCommand keeps what it runs in a WeakAction, so a command built in a property getter and
        ///     handed straight to the platform holds nothing: the collector takes the delegate and Execute
        ///     becomes a silent no-op that still answers CanExecute true. The binding asks for the command
        ///     whenever it re-evaluates, so this used to work and then stop, with nothing logged and
        ///     nothing visibly wrong. That is why the plus and the minus sometimes did nothing at all.
        /// </remarks>
        public ICommand IncrementEpsCommand => _incrementEpsCommand ?? (_incrementEpsCommand =
            new RelayCommand(async () =>
            {
                // Off the list, the plus is the way in. The pill used to turn into a "start watching"
                // button in that state, so counting an episode meant leaving the stepper, and an entry
                // with a progress of one could not be made from the page that shows the progress.
                if (AddAnimeVisibility && !await AddAnimeAsync())
                    return;

                if (IsRewatching && AllEpisodes != 0 && MyEpisodes + 1 >= AllEpisodes)
                {
                    await CompleteRewatchAsync();
                    return;
                }

                (_animeItemReference as AnimeItemViewModel)?.IncrementWatchedCommand.Execute(null);
                UpdateAnimeReferenceUiBindings(Id);
            }));

        public ICommand DecrementEpsCommand => _decrementEpsCommand ?? (_decrementEpsCommand =
            new RelayCommand(() =>
            {
                (_animeItemReference as AnimeItemViewModel)?.DecrementWatchedCommand.Execute(null);
                UpdateAnimeReferenceUiBindings(Id);
            }));

        #endregion

        private Query GetAppropriateUpdateQuery(int? rewatchCount = null)
        {
            try
            {
                if (AnimeItemReference is AnimeItemViewModel vm)
                    vm.ParentAbstraction.LastWatched = DateTime.Now;

                if (rewatchCount == null)
                {
                    if (AnimeMode)
                        return new AnimeUpdateQuery(_animeItemReference);
                    return new MangaUpdateQuery(_animeItemReference);
                }
                else
                {
                    if (AnimeMode)
                        return new AnimeUpdateQuery(_animeItemReference, rewatchCount.Value);
                    return new MangaUpdateQuery(_animeItemReference, rewatchCount.Value);
                }
            }
            catch (Exception)
            {
                ResourceLocator.DispatcherAdapter.Run(() => ResourceLocator.SnackbarProvider.ShowText("Failed to update the entry."));
                return null;
            }
        }

        private async void LaunchUpdate()
        {
            LoadingUpdate = true;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
        }

        public async void ChangeStatus(AnimeStatus status)
        {
            LoadingUpdate = true;
            var prevStatus = MyStatus;
            MyStatus = status;

            if (Settings.SetStartDateOnWatching && MyStatus == AnimeStatus.Watching &&
                (Settings.OverrideValidStartEndDate || !StartDateValid))
            {
                _startDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StartDateValid = true;
                RaisePropertyChanged(() => StartDateTimeOffset);
                RaisePropertyChanged(() => MyStartDate);
            }
            else if (Settings.SetEndDateOnDropped && MyStatus == AnimeStatus.Dropped &&
                     (Settings.OverrideValidStartEndDate || !EndDateValid))
            {
                _endDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                EndDateValid = true;
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
            }
            else if (Settings.SetEndDateOnCompleted && MyStatus == AnimeStatus.Completed &&
                     (Settings.OverrideValidStartEndDate || !EndDateValid))
            {
                if (prevStatus == AnimeStatus.PlanToWatch) //we have just insta completed the series
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate =
                        DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;
                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                }
                _endDateTimeOffset = DateTimeOffset.Now;
                _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                EndDateValid = true;
                RaisePropertyChanged(() => EndDateTimeOffset);
                RaisePropertyChanged(() => MyEndDate);
            }

            //in case of series having one episode
            if (AllEpisodes == 1 && prevStatus == AnimeStatus.PlanToWatch && MyStatus == AnimeStatus.Completed)
                if (Settings.SetStartDateOnWatching &&
                    (Settings.OverrideValidStartEndDate || _animeItemReference.StartDate == AnimeItemViewModel.InvalidStartEndDate))
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate =
                        DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;
                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                }

            if (_animeItemReference.IsRewatching)
            {
                if (status == AnimeStatus.Completed)
                {
                    var newCount = RewatchCount + 1;
                    _animeItemReference.RewatchingCount = newCount;
                    if (!EndDateValid || Settings.OverrideValidStartEndDate)
                    {
                        _endDateTimeOffset = DateTimeOffset.Now;
                        _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        EndDateValid = true;
                        RaisePropertyChanged(() => EndDateTimeOffset);
                        RaisePropertyChanged(() => MyEndDate);
                        UpdateUserDatesInDetailsRows();
                    }
                    var label = AnimeMode ? "Rewatch" : "Reread";
                    ResourceLocator.DispatcherAdapter.Run(() =>
                        ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {newCount}."));
                    RaisePropertyChanged(() => RewatchCount);
                }
                if (_animeItemReference.AllEpisodes != 0)
                    MyEpisodes = _animeItemReference.AllEpisodes;
                _animeItemReference.IsRewatching = false;
                RaisePropertyChanged(() => IsRewatching);
                RaisePropertyChanged(() => MyStatusBind);
            }

            var response = await GetAppropriateUpdateQuery(_animeItemReference?.RewatchingCount).GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyStatus = prevStatus;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    Id = Id,
                    IsAnime = AnimeMode,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyStatus == AnimeStatus.Completed && AllEpisodes > 0 ? AllEpisodes : MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }

            if (_animeItemReference is AnimeItemViewModel vm)
            {
                if (MyStatus == AnimeStatus.Completed && MyEpisodes != AllEpisodes && AllEpisodes != 0)
                {
                    vm.PromptForWatchedEpsChange(AnimeMode ? AllEpisodes : (Settings.MangaFocusVolumes ? AllVolumes : AllEpisodes));
                    RaisePropertyChanged(() => MyEpisodesBind);
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                }

                if (MyStatus == AnimeStatus.Completed && Math.Abs(MyScore) < .0001 && Settings.DisplayScoreDialogAfterCompletion)
                {
                    vm.PromptForScoreChange();
                }
            }

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);
            LoadingUpdate = false;
        }

        private async void ChangeScore(float score)
        {
            LoadingUpdate = true;
            var prevScore = MyScore;
            if (Settings.SelectedApiType == ApiType.Hummingbird)
            {
                MyScore = score/2;
                if (MyScore == prevScore)
                    MyScore = 0;
            }
            else
            {
                MyScore = score;
            }

            var response = await GetAppropriateUpdateQuery().GetRequestResponse();
            if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                MyScore = prevScore;
            else
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeScoreChanged, new AnimeShareDiff
                {
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int) MyScore,
                    Id = Id,
                    IsAnime = AnimeMode,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }
            LoadingUpdate = false;
        }

        private async void ChangeNotes()
        {
            LoadingUpdate = true;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
        }

        /// <summary>
        ///     Saves the free text note to MAL.
        /// </summary>
        /// <remarks>
        ///     Separate from <see cref="ChangeNotes" /> because <c>Notes</c> is the tag list, and the
        ///     two are separate fields on MAL's own edit form.
        /// </remarks>
        public async Task ChangeCommentAsync(string value)
        {
            if (_animeItemReference == null)
                return;

            LoadingUpdate = true;
            // Set on the item, not only here: the poster card binds HasNote and the list behind the
            // details page has to redraw its icons without being reopened.
            _animeItemReference.Comment = value ?? "";
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
            RaisePropertyChanged(() => Comment);
            RaisePropertyChanged(() => HasComment);
        }

        /// <summary>MAL's free text note for this entry, empty when there is none.</summary>
        public string Comment => _animeItemReference?.Comment ?? "";

        /// <summary>Bound by the poster card. True once the entry carries a note.</summary>
        public bool HasComment => !string.IsNullOrWhiteSpace(Comment);

        /// <summary>
        ///     The tags as the single comma joined field MAL stores them in.
        /// </summary>
        public string TagsText => _animeItemReference?.Notes ?? "";

        /// <summary>
        ///     Saves the whole tag list in one go.
        /// </summary>
        /// <remarks>
        ///     The per tag commands already existed and still do, but editing the field the way MAL
        ///     shows it is one write rather than a remove plus an append for every word typed.
        /// </remarks>
        public async Task ChangeTagsAsync(string value)
        {
            if (_animeItemReference == null)
                return;

            var cleaned = string.Join(",",
                (value ?? "")
                    .Split(',')
                    .Select(t => t.Trim())
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase));

            LoadingUpdate = true;
            _animeItemReference.Notes = cleaned;
            await GetAppropriateUpdateQuery().GetRequestResponse();
            LoadingUpdate = false;
            RaisePropertyChanged(() => TagsText);
            RaisePropertyChanged(() => HasTags);
        }

        /// <summary>Bound by the poster card. True once the entry carries at least one tag.</summary>
        public bool HasTags => !string.IsNullOrWhiteSpace(_animeItemReference?.Notes);

        public int RewatchCount => _animeItemReference?.RewatchingCount ?? 0;

        private async void ChangeRewatching(bool state)
        {
            LoadingUpdate = true;
            IsRewatchingButtonEnabled = false;

            if (_animeItemReference != null)
            {
                _animeItemReference.IsRewatching = state;
            }

            if (state)
            {
                if (_animeItemReference != null)
                    _animeItemReference.MyEpisodes = 0;
            }
            else if (_animeItemReference != null && _animeItemReference.AllEpisodes != 0)
            {
                _animeItemReference.MyEpisodes = _animeItemReference.AllEpisodes;
            }
            await GetAppropriateUpdateQuery().GetRequestResponse();
            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            if (IsRewatching)
            {
                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.StartedRewatching, new AnimeShareDiff
                {
                    Id = Id,
                    IsAnime = AnimeMode,
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
            }

            IsRewatchingButtonEnabled = true;
            LoadingUpdate = false;
        }

        /// <summary>
        ///     Sets the rewatch, or reread, count from the options panel.
        ///     <para>
        ///     Public because the overflow menu offers it as a submenu. The work itself was already
        ///     here and private, reachable only from a stepper nobody had rebuilt.
        ///     </para>
        /// </summary>
        public Task<bool> SetRewatchCountAsync(int count)
        {
            return ChangeRewatchingCountAsync(count);
        }

        public void SetRewatchCount(int count)
        {
            _ = ChangeRewatchingCountAsync(count);
        }

        private void ChangeRewatchingCount(int count)
        {
            _ = ChangeRewatchingCountAsync(count);
        }

        private async Task<bool> ChangeRewatchingCountAsync(int count)
        {
            var query = GetAppropriateUpdateQuery(count);

            if(query == null)
                return false;
            LoadingUpdate = true;
            var response = await query.GetRequestResponse();
            LoadingUpdate = false;

            if (response == "Updated")
            {
                if (_animeItemReference != null)
                {
                    _animeItemReference.RewatchingCount = count;
                }
                RaisePropertyChanged(() => RewatchCount);

                ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.ChangedRewatchingCount, new AnimeShareDiff
                {
                    Id = Id,
                    IsAnime = AnimeMode,
                    Title = Title,
                    NewStatus = MyStatus,
                    NewScore = (int)MyScore,
                    RewatchCount = count,
                    ImageUrl = _imgUrl,
                    Type = Type,
                    NewEpisodes = MyEpisodes,
                    TotalEpisodes = AllEpisodes,
                    GlobalScore = GlobalScore,
                    SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                });
                return true;
            }
            return false;
        }

        public async Task StartRewatchingAsync(bool updateDates)
        {
            LoadingUpdate = true;
            IsRewatchingButtonEnabled = false;

            if (_animeItemReference != null)
            {
                _animeItemReference.IsRewatching = true;
                _animeItemReference.MyEpisodes = 0;

                if (updateDates)
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.StartDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    StartDateValid = true;

                    _endDateTimeOffset = DateTimeOffset.MinValue;
                    _animeItemReference.EndDate = "";
                    EndDateValid = false;

                    RaisePropertyChanged(() => StartDateTimeOffset);
                    RaisePropertyChanged(() => EndDateTimeOffset);
                    RaisePropertyChanged(() => MyStartDate);
                    RaisePropertyChanged(() => MyEndDate);
                    UpdateUserDatesInDetailsRows();
                }
            }

            await GetAppropriateUpdateQuery().GetRequestResponse();

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);

            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.StartedRewatching, new AnimeShareDiff
            {
                Id = Id,
                IsAnime = AnimeMode,
                Title = Title,
                NewStatus = MyStatus,
                NewScore = (int)MyScore,
                ImageUrl = _imgUrl,
                Type = Type,
                NewEpisodes = MyEpisodes,
                TotalEpisodes = AllEpisodes,
                GlobalScore = GlobalScore,
                SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
            });

            IsRewatchingButtonEnabled = true;
            LoadingUpdate = false;
        }

        public async Task CompleteRewatchAsync()
        {
            LoadingUpdate = true;
            var newCount = RewatchCount + 1;

            if (_animeItemReference != null)
            {
                _animeItemReference.RewatchingCount = newCount;
                _animeItemReference.IsRewatching = false;
                if (AllEpisodes != 0)
                    _animeItemReference.MyEpisodes = AllEpisodes;
                _animeItemReference.MyStatus = AnimeStatus.Completed;

                if (!EndDateValid || Settings.OverrideValidStartEndDate)
                {
                    _endDateTimeOffset = DateTimeOffset.Now;
                    _animeItemReference.EndDate = DateTimeOffset.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    EndDateValid = true;

                    RaisePropertyChanged(() => EndDateTimeOffset);
                    RaisePropertyChanged(() => MyEndDate);
                    UpdateUserDatesInDetailsRows();
                }
            }

            await GetAppropriateUpdateQuery(newCount).GetRequestResponse();

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);

            RaisePropertyChanged(() => RewatchCount);
            RaisePropertyChanged(() => IsRewatching);
            RaisePropertyChanged(() => MyStatus);
            RaisePropertyChanged(() => MyStatusBind);
            RaisePropertyChanged(() => MyEpisodes);
            RaisePropertyChanged(() => MyEpisodesBind);
            RaisePropertyChanged(() => MyEpisodesStepperBind);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            var label = AnimeMode ? "Rewatch" : "Reread";
            ResourceLocator.DispatcherAdapter.Run(() =>
                ResourceLocator.SnackbarProvider.ShowText($"{label} completed! {label} count set to {newCount}."));

            ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeStatusChanged, new AnimeShareDiff
            {
                Title = Title,
                NewStatus = AnimeStatus.Completed,
                NewScore = (int)MyScore,
                Id = Id,
                IsAnime = AnimeMode,
                RewatchCount = newCount,
                ImageUrl = _imgUrl,
                Type = Type,
                NewEpisodes = AllEpisodes > 0 ? AllEpisodes : MyEpisodes,
                TotalEpisodes = AllEpisodes,
                GlobalScore = GlobalScore,
                SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
            });

            LoadingUpdate = false;
        }

        private async void ChangeWatchedEps() //change from input
        {
            LoadingUpdate = true;
            int eps;
            if (!int.TryParse(WatchedEpsInput, out eps))
            {
                WatchedEpsInputNoticeVisibility = true;
                LoadingUpdate = false;
                return;
            }
            if (eps >= 0 && (AllEpisodes == 0 || eps <= AllEpisodes))
            {
                WatchedEpsInputNoticeVisibility = false;
                var prevEps = MyEpisodes;
                MyEpisodes = eps;
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyEpisodes = prevEps;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyEpisodes,
                        TotalEpisodes = AllEpisodes,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = AnimeMode,
                        ImageUrl = _imgUrl,
                        Type = Type,
                        GlobalScore = GlobalScore,
                        SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                    });
                }

                if (_animeItemReference is AnimeItemViewModel reference)
                {
                    // Same rule as the stepper: completing the series outranks being moved to
                    // watching, and a one episode series used to be excluded from the watching
                    // question by the AllEpisodes > 1 test, so it fell through to the completed one
                    // only when it was already the case. Completion is now decided first and asked
                    // once, whichever state the entry was in.
                    var completedNow = AllEpisodes != 0 && MyEpisodes == AllEpisodes;
                    if (completedNow)
                    {
                        if (IsRewatching)
                        {
                            await CompleteRewatchAsync();
                        }
                        else
                        {
                            reference.PromptForStatusChange(AnimeStatus.Completed);
                            RaisePropertyChanged(() => MyStatusBind);
                        }
                    }
                    else if (prevEps == 0 && MyEpisodes != AllEpisodes &&
                             (MyStatus == AnimeStatus.PlanToWatch || MyStatus == AnimeStatus.Dropped ||
                              (!Settings.DontAskToMoveOnHoldEntries && MyStatus == AnimeStatus.OnHold)))
                    {
                        reference.PromptForStatusChange(AnimeStatus.Watching);
                        RaisePropertyChanged(() => MyStatusBind);
                    }
                    if (Settings.SelectedApiType == ApiType.Hummingbird)
                        reference.ParentAbstraction.LastWatched = DateTime.Now;
                }
                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }

            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            UpdateAnimeReferenceUiBindings(Id);
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IsDecrementButtonEnabled);

            LoadingUpdate = false;
        }

        private async void ChangeReadVolumes()
        {
            LoadingUpdate = true;
            int vol;
            if (!int.TryParse(ReadVolumesInput, out vol))
            {
                WatchedEpsInputNoticeVisibility = true;
                LoadingUpdate = false;
                return;
            }
            if (vol >= 0 && (AllVolumes == 0 || vol <= AllVolumes))
            {
                WatchedEpsInputNoticeVisibility = false;
                var prevVol = MyVolumes;
                MyVolumes = vol;
                var response = await GetAppropriateUpdateQuery().GetRequestResponse();
                if (response != "Updated" && Settings.SelectedApiType == ApiType.Mal)
                    MyVolumes = prevVol;
                else
                {
                    ResourceLocator.ShareManager.EnqueueEvent(ShareEvent.AnimeEpisodesChanged, new AnimeShareDiff
                    {
                        Title = Title,
                        NewEpisodes = MyVolumes,
                        TotalEpisodes = AllVolumes,
                        NewScore = (int)MyScore,
                        Id = Id,
                        IsAnime = false,
                        IsVolumes = true,
                        ImageUrl = _imgUrl,
                        Type = Type,
                        GlobalScore = GlobalScore,
                        SeasonTag = !string.IsNullOrWhiteSpace(GeneralSeason) ? GeneralSeason : StartYear
                    });
                }

                WatchedEpsInput = "";
            }
            else
            {
                WatchedEpsInputNoticeVisibility = true;
            }
            LoadingUpdate = false;
        }

        #endregion

        #region Add/Remove

        private async void AddAnime()
        {
            await AddAnimeAsync();
        }

        /// <summary>
        ///     Puts the entry on the list and answers whether it worked.
        /// </summary>
        /// <remarks>
        ///     Public so a caller can wait for it. <see cref="AddAnimeCommand" /> is async void, and
        ///     anything that has to happen after the entry exists has to be able to happen after the
        ///     entry really is there: the add finishes by pushing its own update built from
        ///     <c>Settings.DefaultStatusAfterAdding</c>, so a status set alongside it is overwritten.
        /// </remarks>
        public async Task<bool> AddToListAsync()
        {
            if (!AddAnimeVisibility)
                return true;
            return await AddAnimeAsync();
        }

        /// <summary>
        ///     Puts the entry on the list, and says whether it worked.
        /// </summary>
        /// <remarks>
        ///     A Task because the stepper's plus needs it: off the list, counting an episode is the
        ///     thing that puts the entry on, so it has to be able to wait for the add to land before
        ///     it increments anything. The old wrapper could not be waited on and incrementing through
        ///     it counted into an entry that did not exist yet.
        /// </remarks>
        private async Task<bool> AddAnimeAsync()
        {
            LoadingUpdate = true;
            IsAddAnimeButtonEnabled = false;
            var response = AnimeMode
                ? await new AnimeAddQuery(Id.ToString()).GetRequestResponse()
                : await new MangaAddQuery(Id.ToString()).GetRequestResponse();
            LoadingUpdate = false;
            IsAddAnimeButtonEnabled = true;
            if (Settings.SelectedApiType == ApiType.Mal && !response.Contains("Created") && AnimeMode)
                return false;
            AddAnimeVisibility = false;
            AnimeType typeA;
            MangaType typeM;
            var type = 0;
            try
            {
                if (AnimeMode)
                {
                    Enum.TryParse(Type, out typeA);
                    type = (int) typeA;
                }
                else
                {
                    Enum.TryParse(Type.Replace("-", ""), out typeM);
                    type = (int) typeM;
                }
            }
            catch (Exception)
            {
                //who knows what MAL has thrown at us...
            }


            var startDate = AnimeItemViewModel.InvalidStartEndDate;
            if (Settings.SetStartDateOnListAdd)
            {
                startDate = DateTimeOffset.Now.ToString("yyyy-MM-dd");
                _startDateTimeOffset = DateTimeOffset.Now; //update without mal-update
                RaisePropertyChanged(() => StartDateTimeOffset);
            }
            var animeItem = AnimeMode
                ? new AnimeItemAbstraction(true, new AnimeLibraryItemData
                {
                    Title = Title,
                    ImgUrl = _imgUrl,
                    Type = type,
                    Id = Id,
                    AllEpisodes = AllEpisodes,
                    MalId = MalId,
                    GlobalScore = _globalScore,
                    MyStatus = Settings.DefaultStatusAfterAdding,
                    MyEpisodes = 0,
                    MyScore = 0,
                    MyStartDate = startDate,
                    MyEndDate = AnimeItemViewModel.InvalidStartEndDate
                })
                : new AnimeItemAbstraction(true, new MangaLibraryItemData
                {
                    Title = Title,
                    ImgUrl = _imgUrl,
                    Type = type,
                    Id = Id,
                    AllEpisodes = AllEpisodes,
                    MalId = MalId,
                    GlobalScore = _globalScore,
                    MyStatus = Settings.DefaultStatusAfterAdding,
                    MyEpisodes = 0,
                    MyScore = 0,
                    MyStartDate = startDate,
                    MyEndDate = AnimeItemViewModel.InvalidStartEndDate,
                    AllVolumes = AllVolumes,
                    MyVolumes = MyVolumes
                });
            _animeItemReference = animeItem.ViewModel;
            EnsureAirItemSubscription();

            MyScore = 0;
            MyStatus = Settings.DefaultStatusAfterAdding;
            MyEpisodes = 0;
            GlobalScore = _globalScore;
            var itemVm = _animeItemReference as AnimeItemViewModel;
            if (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) && itemVm != null)
                itemVm.Airing = true;
            ResourceLocator.AnimeLibraryDataStorage.AddAnimeEntry(animeItem);
            MyDetailsVisibility = true;
            PopulateStartEndDates();
            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            // The new item has never run the visibility pass, so its plus is still dead and the
            // stepper stays a counter with nothing to change it. Run it before the notifications,
            // because they only re-read the flags the pass sets.
            (_animeItemReference as AnimeItemViewModel)?.AdjustIncrementButtonsVisibility();
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);

            if(AnimeMode)
                await new AnimeUpdateQuery(_animeItemReference).GetRequestResponse();
            else
                await new MangaUpdateQuery(_animeItemReference).GetRequestResponse();

            return true;
        }

        public void CurrentAnimeHasBeenAddedToList(IAnimeData reference)
        {
            _animeItemReference = reference;
            EnsureAirItemSubscription();
            MyDetailsVisibility = true;
            AddAnimeVisibility = false;
            RaisePropertyChanged(() => IsIncrementButtonEnabled);
            RaisePropertyChanged(() => IncrementEpsCommand);
            RaisePropertyChanged(() => DecrementEpsCommand);
        }

        private void RemoveAnime()
        {
            if (_animeItemReference == null)
                return;
            ResourceLocator.MessageDialogProvider.ShowMessageDialogWithInput(
                "Are you sure about deleting this entry from your list?", "You are about to remove this entry!",
                "I'm sure", "Cancel",
                async () =>
                {
                    LoadingUpdate = true;
                    IsRemoveAnimeButtonEnabled = false;

                    var response = AnimeMode
                        ? await new AnimeRemoveQuery(Id.ToString()).GetRequestResponse()
                        : await new MangaRemoveQuery(Id.ToString()).GetRequestResponse();

                    LoadingUpdate = false;
                    IsRemoveAnimeButtonEnabled = true;

                    // The counters, the score, the note and the tags are all entry state, and leaving
                    // them behind is what made the hero keep saying "Plan to watch" with a stale episode
                    // count next to it: AddAnimeVisibility turned the word over, but nothing below it
                    // was cleared. Reached the same way an entry that was never added starts.
                    var item = _animeItemReference as AnimeItemViewModel;
                    if (item != null)
                    {
                        item.MyEpisodes = 0;
                        item.MyScore = 0;
                        item.Comment = string.Empty;
                        item.Notes = string.Empty;
                        item.ParentAbstraction.LastWatched = DateTime.MinValue;
                    }

                    _animeLibraryDataStorage.RemoveAnimeEntry(
                        item?.ParentAbstraction);

                    item?.SetAuthStatus(false, true);
                    AddAnimeVisibility = true;
                    IsAddAnimeButtonEnabled = true;
                    MyDetailsVisibility = false;

                    // Everything the hero and the cards bind, told in one go. Each of these is computed
                    // from the state just cleared, and a computed property that nothing notifies keeps
                    // painting the value it had until the cell happens to be recycled.
                    RaisePropertyChanged(() => MyEpisodes);
                    RaisePropertyChanged(() => MyEpisodesBind);
                    RaisePropertyChanged(() => MyEpisodesStepperBind);
                    RaisePropertyChanged(() => MyScore);
                    RaisePropertyChanged(() => MyScoreBind);
                    RaisePropertyChanged(() => IsMyScoreSet);
                    RaisePropertyChanged(() => Comment);
                    RaisePropertyChanged(() => HasComment);
                    RaisePropertyChanged(() => TagsText);
                    RaisePropertyChanged(() => HasTags);
                    UpdateAnimeReferenceUiBindings(Id);
                });
        }

        #endregion

        #region FetchAndPopulate

        private void PopulateData(bool clearEnrichment = true)
        {
            if (clearEnrichment)
            {
                Reviews.Clear();
                Recommendations.ReplaceRange(Array.Empty<DirectRecommendationData>());
                RelatedAnime.Clear();
            }

            var model = _animeItemReference as AnimeItemViewModel;
            if (model != null && AnimeMode)
            {
                var day = -1;
                try
                {
                    day = StartDate != AnimeItemViewModel.InvalidStartEndDate &&
                          (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) ||
                           string.Equals(Status, "Not yet aired", StringComparison.CurrentCultureIgnoreCase))
                        ? (int) DateTime.Parse(StartDate).DayOfWeek + 1
                        : -1;
                }
                catch (Exception)
                {
                    day = -1;
                }

                DataCache.RegisterVolatileData(Id, new VolatileDataCache
                {
                    DayOfAiring = day,
                    GlobalScore = GlobalScore,
                    AirStartDate = StartDate == AnimeItemViewModel.InvalidStartEndDate ? null : StartDate
                });
                if (model != null)
                    model.Airing = day != -1;
                if (model.ParentAbstraction.TryRetrieveVolatileData())
                    model.UpdateVolatileDataBindings();

                var timeTillNextAir = TimeTillNextAir;
                if (!string.IsNullOrEmpty(timeTillNextAir))
                {
                    DataCache.UpdateVolatileDataWithTimeTillNextAir(MalId, timeTillNextAir);
                }
            }

            LeftDetailsRow = new List<Tuple<string, string>>();
            RightDetailsRow = new List<Tuple<string, string>>();
            var item = _animeItemReference as AnimeItemViewModel;
            if (AnimeMode || item == null)
            {
                LeftDetailsRow.Add(new Tuple<string, string>(AnimeMode ? "Episodes" : "Chapters",
                    AllEpisodes == 0 ? "?" : AllEpisodes.ToString()));
            }
            else
            {
                LeftDetailsRow.Add(new Tuple<string, string>(Settings.MangaFocusVolumes ? "Volumes" : "Chapters",
                    item.AllEpisodesFocused == 0 ? "?" : item.AllEpisodesFocused.ToString()));
            }

            LeftDetailsRow.Add(new Tuple<string, string>("Score", GlobalScore == 0 ? "N/A" : GlobalScore.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)));
            LeftDetailsRow.Add(new Tuple<string, string>("Start",
                StartDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(StartDate)
                    ? "?"
                    : StartDate.Contains("-00-00")
                        ? StartDate.Substring(0, 4)
                        : StartDate));
            RightDetailsRow.Add(new Tuple<string, string>("Type", Type));
            if (string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase) && ResourceLocator.AiringInfoProvider.TryGetCurrentEpisode(Id,out int ep))
            {
                RightDetailsRow.Add(new Tuple<string, string>("Status", $"{Status}\nCurrent ep. {ep}"));
            }
            else
                RightDetailsRow.Add(new Tuple<string, string>("Status", Status));
            RightDetailsRow.Add(new Tuple<string, string>("End",
                EndDate == AnimeItemViewModel.InvalidStartEndDate || string.IsNullOrEmpty(EndDate)
                    ? "?"
                    : EndDate.Contains("-00-00")
                        ? EndDate.Substring(0, 4)
                        : EndDate));

            RaisePropertyChanged(() => LeftDetailsRow);
            RaisePropertyChanged(() => RightDetailsRow);
            RaisePropertyChanged(() => StartYear);
            ViewModelLocator.GeneralMain.CurrentOffStatus = Title;

            DetailImage = _imgUrl;
            LoadingGlobal = false;

            _ = PreloadTabsInOrderAsync();

            //Launch UI updates without triggering inner update logic -> nothng to update
            UpdateAnimeReferenceUiBindings(Id);
        }

        private void PopulateStartEndDates()
        {
            try
            {
                var s = _animeItemReference?.StartDate;
                if (!string.IsNullOrEmpty(s) && s != AnimeItemViewModel.InvalidStartEndDate)
                {
                    if (s.EndsWith("-00-00") && int.TryParse(s.Substring(0, 4), out var yr))
                        _startDateTimeOffset = new DateTimeOffset(yr, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    else if (s.EndsWith("-00") && DateTime.TryParse(s.Substring(0, 7) + "-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ym))
                        _startDateTimeOffset = ym;
                    else
                        _startDateTimeOffset = DateTimeOffset.Parse(s);
                    StartDateValid = true;
                }
                else
                {
                    _startDateTimeOffset = DateTimeOffset.Now;
                    StartDateValid = false;
                }
            }
            catch (Exception)
            {
                _startDateTimeOffset = DateTimeOffset.Now;
                StartDateValid = false;
            }
            try
            {
                var e = _animeItemReference?.EndDate;
                if (!string.IsNullOrEmpty(e) && e != AnimeItemViewModel.InvalidStartEndDate)
                {
                    if (e.EndsWith("-00-00") && int.TryParse(e.Substring(0, 4), out var yr))
                        _endDateTimeOffset = new DateTimeOffset(yr, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    else if (e.EndsWith("-00") && DateTime.TryParse(e.Substring(0, 7) + "-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ym))
                        _endDateTimeOffset = ym;
                    else
                        _endDateTimeOffset = DateTimeOffset.Parse(e);
                    EndDateValid = true;
                }
                else
                {
                    _endDateTimeOffset = DateTimeOffset.Now;
                    EndDateValid = false;
                }
            }
            catch (Exception)
            {
                _endDateTimeOffset = DateTimeOffset.Now;
                EndDateValid = false;
            }

            RaisePropertyChanged(() => StartDateTimeOffset);
            RaisePropertyChanged(() => EndDateTimeOffset);
            RaisePropertyChanged(() => MyStartDate);
            RaisePropertyChanged(() => MyEndDate);
            UpdateUserDatesInDetailsRows();
        }

        /// <summary>
///     Whether a status string means the entry will not change again. Covers both vocabularies:
///     anime says "Finished Airing", manga says "Finished Publishing", and older cache entries
///     still carry the raw snake_case or the pre-MapStatus "Finished".
/// </summary>
        private static bool IsFinishedStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return false;
            return status.StartsWith("Finished", StringComparison.CurrentCultureIgnoreCase) ||
                   status.Equals("Finished", StringComparison.CurrentCultureIgnoreCase);
        }

        private void ExtractData(AnimeGeneralDetailsData data, bool clearEnrichment = true)
        {
            var swx = System.Diagnostics.Stopwatch.StartNew();
            Title = _animeItemReference?.Title ?? data.Title;
            Type = NormalizeMediaType(data.Type);
            Status = data.Status;
            Synopsis = StripSynopsisCredit(data.Synopsis);
            StartDate = data.StartDate;
            EndDate = data.EndDate;
            GlobalScore = data.GlobalScore;
            GeneralRank = data.Rank > 0 ? $"#{data.Rank:N0}" : "";
            GeneralPopularity = data.Popularity > 0 ? $"#{data.Popularity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}" : "";
            GeneralStudios = data.Studios != null && data.Studios.Any() ? string.Join(", ", data.Studios) : "";
            GeneralFavorites = data.FavoritesCount > 0 ? data.FavoritesCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";
            GeneralMembers = data.MembersCount > 0 ? data.MembersCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "";
            GeneralSeason = string.IsNullOrWhiteSpace(data.Season) ? "" : data.Season;
            TrailerUrl = data.TrailerUrl;
            _rankNumber = data.Rank;
            _popularityNumber = data.Popularity;
            _membersNumber = data.MembersCount;
            _favoritesNumber = data.FavoritesCount;
            ProducersText = data.Producers != null && data.Producers.Any()
                ? string.Join(", ", data.Producers)
                : "";
            // Tenrai's streaming list is AniDB's and is not resolved per region, so it is labelled
            // for what it is rather than sold as "where to watch".
            StreamingText = data.Streaming != null && data.Streaming.Any()
                ? string.Join(", ", data.Streaming)
                : string.Join(", ", data.Licensors ?? new List<string>());
            MoreInfoText = CleanMoreInfo(data.MoreInfo);
            _moreInfoExpandedFlag = false;
            // The text itself, not just the visibility: announcing only the flags is what left the
            // NOTE panel visible but blank.
            RaisePropertyChanged(() => MoreInfoText);
            RaisePropertyChanged(() => MoreInfoFullText);
            var fieldsMs = swx.ElapsedMilliseconds;
            _authorDetails = data.AuthorDetails != null && data.AuthorDetails.Count > 0
                ? data.AuthorDetails
                : (data.Authors ?? new List<string>())
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Select(n => new AuthorInfo { Id = 0, Name = n.Trim() })
                    .ToList();
            RaisePropertyChanged(() => HasMangaAuthors);
            RaisePropertyChanged(() => StaffTabTitle);
            FillGenreChips(data);
            FillLinkChips(data);
            FillAltTitles(data);
            // These four sections are shown through a computed flag, and the flag was being
            // announced further up, BEFORE the collections were filled. A bool property only
            // re-reads the view model when somebody says so, so every one of them stayed false
            // with content sitting in the collection behind it and the section never appeared.
            RaisePropertyChanged(() => GenresVisible);
            RaisePropertyChanged(() => StudiosVisible);
            RaisePropertyChanged(() => LinksVisible);
            RaisePropertyChanged(() => AltTitlesVisible);
            RaisePropertyChanged(() => MoreInfoVisible);
            RaisePropertyChanged(() => MoreInfoHasMore);
            RaisePropertyChanged(() => MoreInfoToggleVisible);
            RaisePropertyChanged(() => MoreInfoMaxLines);
            RaisePropertyChanged(() => MoreInfoToggleText);
            RaisePropertyChanged(() => ProducersVisible);
            _imgUrl = MalImageUrl.Normalize((_animeItemReference as AnimeItemViewModel)?.ImgUrl ?? data.ImgUrl);
            if (Settings.SelectedApiType == ApiType.Hummingbird)
                MalId = data.MalId;

            _broadcast = data.Broadcast ?? "";

            RaisePropertyChanged(() => Type);
            RaisePropertyChanged(() => ShowHeroEpisodesChip);
            RaisePropertyChanged(() => HeroEpisodesChipBind);
            RaisePropertyChanged(() => StartYear);
            RaisePropertyChanged(() => Status);
            RaisePropertyChanged(() => Title);
            RaisePropertyChanged(() => GeneralRank);
            RaisePropertyChanged(() => GeneralPopularity);
            RaisePropertyChanged(() => GeneralStudios);
            RaisePropertyChanged(() => GeneralFavorites);
            RaisePropertyChanged(() => GeneralMembers);
            RaisePropertyChanged(() => GeneralSeason);
            var chipsMs = swx.ElapsedMilliseconds - fieldsMs;

            _synonyms = data.Synonyms;
            _synonyms = _synonyms.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            for (var i = 0; i < _synonyms.Count; i++)
                _synonyms[i] = Regex.Replace(_synonyms[i], @" ?\(.*?\)", string.Empty);
            var synMs = swx.ElapsedMilliseconds - fieldsMs - chipsMs;
            //removes string from brackets (sthsth) lol ->  lol
            AllEpisodes = data.AllEpisodes;
            if (!AnimeMode)
            {
                AllVolumes = data.AllVolumes;
                var vm = _animeItemReference as AnimeItemViewModel;
                if (vm != null)
                {
                    vm.UpdateChapterData(data.AllEpisodes);
                }
            }



            var populateSw = System.Diagnostics.Stopwatch.StartNew();
            PopulateData(clearEnrichment);
            var populateMs = populateSw.ElapsedMilliseconds;
            var totalMs = swx.ElapsedMilliseconds;
            if (totalMs > 80)
                CoreLog.Warn("Perf", $"details-extract fields={fieldsMs}ms chips={chipsMs}ms synon={synMs}ms populate={populateMs}ms total={totalMs}ms id={Id}");
        }

        private async Task FetchData(bool force = false, PageIndex? sourcePage = null, bool clearEnrichment = true)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            LoadingGlobal = true;
            try
            {
                var data =
                    await
                        new AnimeGeneralDetailsQuery().GetAnimeDetails(force, Id.ToString(), Title, AnimeMode,
                            sourcePage != null
                                ? sourcePage == PageIndex.PageCharacterDetails ||
                                  sourcePage == PageIndex.PageStaffDetails
                                    ? (ApiType?) ApiType.Mal
                                    : null
                                : null);
                var queryMs = sw.ElapsedMilliseconds;
                ExtractData(data, clearEnrichment);
                var extractMs = sw.ElapsedMilliseconds - queryMs;
                if (queryMs > 80 || extractMs > 80)
                    CoreLog.Warn("Perf", $"details-fetch query={queryMs}ms extract={extractMs}ms id={Id}");
            }
            catch (Exception)
            {

                LoadingGlobal = false;
                // no internet?
            }

        }

        public async Task RefreshDataAsync()
        {
            await FetchData(true);
            await LoadDetails(true);
            try { await LoadEpisodes(true); } catch { }
            try { await LoadRecommendations(true); } catch { }
            try { await LoadRelatedAnime(true); } catch { }
            try { await LoadReviews(true); } catch { }
            if (_loadedCharacters)
                try { await LoadCharacters(true); } catch { }

            // Pulling to refresh has to reach the airing data too. It used to reload the
            // description, the cast and the reviews while the countdown and the last aired
            // timestamp kept answering from their stored value, so a refresh appeared to change
            // a page that then went back to quoting a stale episode.
            await RefreshAiringAsync();
        }

        /// <summary>
        ///     Re-reads the declared airing data for this entry, ignoring whatever is stored.
        /// </summary>
        private async Task RefreshAiringAsync()
        {
            try
            {
                if (MalId > 0)
                    await MALPlus.XShared.Comm.Anime.AniListScheduleClient.InvalidateAsync(MalId);

                // Resolve the countdown again, ignoring what is stored, and publish it: the hero subscribes
                // to the property rather than reading the broadcast slot on its own.
                var nextAir = await MALPlus.XShared.BL.AiringDatumRepository.GetNextAirUtcAsync(MalId, true);
                MALPlus.XShared.Utils.DataCache.UpdateVolatileDataWithNextAir(MalId, nextAir);
                RaisePropertyChanged(() => TimeTillNextAir);

                // The hero reads its schedule from AniList directly, so ask again rather than
                // waiting for the stored copy to expire on its own.
                await UpdateLastAiredFromScheduleAsync();
            }
            catch (Exception)
            {
                // Airing is an enhancement: a failure here must not fail the whole refresh.
            }
        }

        public async void RefreshData()
        {
            await RefreshDataAsync();
        }

        public event EmptyEventHander OnDetailsLoaded;
        public event Action<string> RequestVideoPlayback;

        public void PlayVideoInApp(string url)
        {
            if (!string.IsNullOrEmpty(url))
                RequestVideoPlayback?.Invoke(url);
        }

        public event Action<string> RequestWebNavigation;

        public void OpenWebPageInApp(string url)
        {
            if (!string.IsNullOrEmpty(url))
                RequestWebNavigation?.Invoke(url);
        }

        public Task LoadDetails(bool force = false)
        {
            if (_loadedDetails && !force)
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadDetails), async () =>
            {
                LoadingDetails = true;
                try
                {
                    if (await LoadDetailsCoreAsync(force))
                        ++PivotVersion;
                }
                finally
                {
                    LoadingDetails = false;
                }
            });
        }

        private readonly Dictionary<string, Task> _inFlightTabLoads = new Dictionary<string, Task>();

        // Serializes InitAsync: the VM is a singleton shared by every details page instance,
        // so two rapid navigations used to interleave reset/fetch and leave the visible page
        // in the reset (empty) state of the losing init.
        private readonly SemaphoreSlim _initGate = new SemaphoreSlim(1, 1);

        /// <summary>
        ///     Runs a tab loader at most once at a time. The open-time preload and the
        ///     fragment's TabSelected can ask for the same tab; the second caller has to
        ///     AWAIT the running load, not return early, otherwise it reads
        ///     <c>XxxLoaded == false</c> and never refreshes its bindings.
        /// </summary>
        private async Task RunTabLoadOnce(string key, Func<Task> body)
        {
            // Key by task name, current entry ID and mode so tasks from different anime never collide or hijack each other
            var fullKey = $"{key}_{MalId}_{AnimeMode}";
            Task running;
            lock (_inFlightTabLoads)
            {
                if (_inFlightTabLoads.TryGetValue(fullKey, out var existing) && !existing.IsCompleted)
                {
                    running = existing;
                }
                else
                {
                    running = body();
                    _inFlightTabLoads[fullKey] = running;
                }
            }

            try
            {
                await running;
            }
            finally
            {
                lock (_inFlightTabLoads)
                {
                    if (_inFlightTabLoads.TryGetValue(fullKey, out var current) && ReferenceEquals(current, running))
                        _inFlightTabLoads.Remove(fullKey);
                }
            }
        }

        /// <summary>
        ///     Waits for MalId to be resolved before a network tab runs. Init leaves it at -1
        ///     ("we will find this thing later") and the real id only lands with the details
        ///     payload, so a tab asked for too early would query with a bogus id.
        /// </summary>
        private async Task<bool> WaitForMalIdAsync(int entryId)
        {
            for (var i = 0; i < 40; i++)
            {
                if (Id != entryId) return false;
                if (MalId > 0) return true;
                await Task.Delay(100);
            }
            return MalId > 0;
        }

        private static long _lastUserScrollTicks;

        /// <summary>
        ///     Called from the page's scroll handler. The tab warm-up reads it to stay out of the
        ///     way while the reader is actually dragging the list: that is precisely when the ANR
        ///     reported the main thread missing MotionEvent MOVE, and a warm-up step landing on
        ///     the same moment adds a parse and a batch of property notifications to a thread that
        ///     already has work queued.
        /// </summary>
        public void NotifyUserScrolled()
        {
            _lastUserScrollTicks = Environment.TickCount64;
        }

        private static async Task WaitForScrollIdleAsync()
        {
            // 700ms without a scroll event counts as idle.
            while (Environment.TickCount64 - _lastUserScrollTicks < 700)
                await Task.Delay(150);
        }

        /// <summary>
        ///     Puts just the newest page of episodes on screen. The full walk of a long-runner is
        ///     twelve requests and tens of megabytes of JSON, and the Episodes tab asks for the
        ///     full list itself the moment it is opened. Doing it during the open is what made
        ///     every visit to a long-running title allocate ~30MB before the reader had touched
        ///     anything, and that churn is what ended in the gen2 collection that froze the UI.
        ///     The hero's countdown and the first rows come from this page, so the tab is never
        ///     empty while the rest is still on the network.
        /// </summary>
        private async Task PreloadEpisodesHeadAsync()
        {
            if (!AnimeMode)
                return;
            var currentAnimeId = MalId;
            if (currentAnimeId <= 0)
                return;
            var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
            if (!isAiring)
                return;
            try
            {
                var head = await new AnimeEpisodesQuery().GetLastEpisodesWithScheduleAsync(currentAnimeId);
                if (head == null || head.Count == 0 || MalId != currentAnimeId)
                    return;
                foreach (var ep in head)
                    ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                PublishEpisodes(head);
            }
            catch
            {
                // the tab fetches the list on tap regardless
            }
        }

        /// <summary>
        ///     Warms the tabs in the order the user actually reaches them, but only once the
        ///     entry has settled: Details and the newest episode page are immediate, the heavy
        ///     poster/review tabs wait a few seconds so a visitor who is just passing through
        ///     never pays for them. The page loads any tab on tap in the meantime.
        /// </summary>
        private async Task PreloadTabsInOrderAsync()
        {
            var entryId = Id;
            var entryAnimeMode = AnimeMode;

            //MalId is deliberately NOT part of this guard. Init sets it to -1 and the real value
            //only arrives with the details payload, so comparing it here aborted the whole chain
            //right after the first tab: the tabs then only ever loaded when tapped, because the
            //page's TabSelected path has no such guard.
            bool StillCurrent() => Id == entryId && AnimeMode == entryAnimeMode;

            //Details belongs to the immediate open (first tab the user expects to be there on
            //arrival) but its scrape is the slowest call on the page. It is started FIRST and
            //NOT awaited before the chain moves on: serialising every other tab behind it is
            //what left them all cold until they were tapped.
            var detailsLoad = LoadDetails();

            // Let the entry settle before warming anything else. Bouncing between titles (which
            // is exactly when the app used to freeze) started the whole chain for every entry
            // the user passed through. Details still starts immediately above; the rest is
            // skipped if the reader has already moved on.
            await Task.Delay(1500);
            if (!StillCurrent())
            {
                try { await detailsLoad; } catch { }
                return;
            }

            // Only the newest episode page: see PreloadEpisodesHeadAsync.
            if (AnimeMode && await WaitForMalIdAsync(entryId))
            {
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                {
                    try { await detailsLoad; } catch { }
                    return;
                }
                try { await PreloadEpisodesHeadAsync(); }
                catch { }
            }

            // The remaining tabs are a reader's convenience, not a browsing cost. A visitor who
            // is still here after a few seconds gets them warm; one who is already scrolling or
            // has moved on never pays for them. The page loads any of them on tap in the
            // meantime, which is the path that used to be broken and is now guarded by
            // RunTabLoadOnce.
            await Task.Delay(4000);
            if (!StillCurrent())
            {
                try { await detailsLoad; } catch { }
                return;
            }

            var steps = new Func<Task>[]
                         {
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadReviews(); },
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadRecommendations(); },
                             async () => { if (AnimeMode && await WaitForMalIdAsync(entryId)) await LoadRelatedAnime(); },
                             async () => { if (await WaitForMalIdAsync(entryId)) await LoadCharacters(); }
                         };

            //The remembered tab goes FIRST, and the rest keep the canonical order. Rotating the
            //whole chain used to push Episodes and Reviews behind the slow poster grids, which is
            //precisely the "the tabs only load when I tap them" behaviour. Tab 0 is General
            //(already on screen), tab 1 is Episodes and tab 2 is Details (both handled above),
            //so tab N maps to step N-3.
            var preferred = -1;
            try { preferred = Settings.DetailsLastTab - 3; }
            catch { }
            if (preferred < 0 || preferred >= steps.Length)
                preferred = -1;

            if (preferred >= 0)
            {
                await Task.Delay(1);
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                {
                    try { await detailsLoad; } catch { }
                    return;
                }
                try
                {
                    await steps[preferred]();
                }
                catch (Exception)
                {
                }
            }

            for (var i = 0; i < steps.Length; i++)
            {
                if (i == preferred)
                    continue;
                var step = steps[i];

                // hand the UI thread and CPU back between tabs so the entry stays interactive
                await Task.Delay(400);
                await WaitForScrollIdleAsync();
                if (!StillCurrent())
                    break;
                try
                {
                    await step();
                }
                catch (Exception)
                {
                    // a tab that fails to warm up is still loadable on tap
                }

                if (!StillCurrent())
                    break;
            }

            try { await detailsLoad; }
            catch { }
        }

        private async Task<bool> LoadDetailsCoreAsync(bool force)
        {
            var leftGenres = new List<string>();
            var rightGenres = new List<string>();
            var information = new List<Tuple<string, string>>();
            var stats = new List<Tuple<string, string>>();
            var openings = new List<string>();
            var endings = new List<string>();
            var studiosBackfill = "";
            var seasonBackfill = "";
            var rankBackfill = "";
            var popularityBackfill = "";
            var membersBackfill = "";
            var favoritesBackfill = "";
            var hasBroadcast = false;
            ExactAiringTimeData airingTime = null;
            var requestId = Id;
            var requestMalId = MalId;
            var requestAnimeMode = AnimeMode;
// Manga statuses come through as "Finished Publishing" (was a bare "Finished" before MapStatus
// learned the manga vocabulary), so an equality test against "Finished" never matched and every
// finished manga was treated as still airing: 1-day TTL re-fetches and no permanent cache entry.
var isAiring = !IsFinishedStatus(Status);
            var data = await new AnimeDetailsMalQuery(requestMalId, requestAnimeMode).GetDetails(force, isAiring);
            if (data == null || requestId != Id || requestMalId != MalId || requestAnimeMode != AnimeMode)
                return false;

            try
            {
                var i = 1;
                foreach (var genre in data.Information.FirstOrDefault(s => s.StartsWith("Genres:"))?.Substring(7).Split(',') ?? Enumerable.Empty<string>())
                {
                    if (i % 2 == 0)
                        leftGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    else
                        rightGenres.Add(Utils.Utilities.FirstCharToUpper(genre));
                    i++;
                }
            }
            catch
            {

            }

            try
            {
                if (Id == 5680 || Id == 7791 || Id == 9617)
                {
                    var musicIndex = leftGenres.FindIndex(genre => genre.Trim() == "Music");
                    if (musicIndex >= 0)
                        leftGenres[musicIndex] = "Certainly NOT Music Anime...";
                    else
                    {
                        musicIndex = rightGenres.FindIndex(genre => genre.Trim() == "Music");
                        if (musicIndex >= 0)
                            rightGenres[musicIndex] = "Certainly NOT Music Anime...";
                    }
                }
            }
            catch
            {

            }

            foreach (var info in data.Information)
            {
                try
                {
                    var infoString = info;
                    if (info.StartsWith("Genres:"))
                        continue;
                    infoString = infoString.Replace(", add some", "");
                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Broadcast" && value != "Unknown")
                    {
                        hasBroadcast = true;
                        airingTime = data.ExtractAiringTime();
                    }

// Only what the hero genuinely already prints is dropped. Aired and Premiered used to be
                    // filtered out here too, on the grounds that the hero has the year; but the hero
                    // says neither the season nor when the run ended, so the merged tab needs both
                    // and they were arriving as nothing.
                    var duplicated = label == "Type" || label == "Episodes" || label == "Status" || label == "Studios";
                    if (label == "Studios" && string.IsNullOrEmpty(GeneralStudios))
                        studiosBackfill = value;
                    if (label == "Premiered" && string.IsNullOrEmpty(GeneralSeason))
                        seasonBackfill = value;
                    if (!duplicated)
                        information.Add(new Tuple<string, string>(label, value));
                }
                catch (Exception)
                {

                }

            }
            if(_synonyms?.Any() ?? false)
                information.Add(new Tuple<string, string>("Alt. Titles", string.Join("\n", _synonyms)));

            foreach (var statistic in data.Statistics)
            {
                try
                {
                    var scoredByMatch = Regex.Match(statistic, @"\(scored by\s+([^)]+)\)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var infoString = statistic;
                    var pos = infoString.IndexOf("1 indicates", StringComparison.Ordinal);
                    if (pos != -1)
                        continue;
                    pos = infoString.IndexOf("2 based", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();
                    pos = infoString.IndexOf("(scored", StringComparison.Ordinal);
                    if (pos != -1)
                        infoString = infoString.Substring(0, pos).TrimEnd();

                    var parts = infoString.Split(':', 2);
                    if (parts.Length <= 1)
                        continue;

                    var label = parts[0].Trim();
                    var value = parts[1].Trim();
                    if (label == "Rank" && string.IsNullOrEmpty(GeneralRank))
                        rankBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Popularity" && string.IsNullOrEmpty(GeneralPopularity))
                        popularityBackfill = value.StartsWith("#") ? value : $"#{value}";
                    if (label == "Members" && string.IsNullOrEmpty(GeneralMembers))
                        membersBackfill = value;
                    if (label == "Favorites" && string.IsNullOrEmpty(GeneralFavorites))
                        favoritesBackfill = value;
                    if (label == "Score")
                    {
                        if (scoredByMatch.Success && !string.IsNullOrWhiteSpace(scoredByMatch.Groups[1].Value))
                            stats.Add(new Tuple<string, string>("Scored by", scoredByMatch.Groups[1].Value.Trim()));
                        continue;
                    }
                    if (label == "Rank" || label == "Popularity" || label == "Members" || label == "Favorites")
                        continue;
                    if (!string.IsNullOrWhiteSpace(value))
                        stats.Add(new Tuple<string, string>(label, value));
                }
                catch
                {

                }

            }

            openings.AddRange(data.Openings.Where(op => !string.IsNullOrWhiteSpace(op)));
            endings.AddRange(data.Endings.Where(ed => !string.IsNullOrWhiteSpace(ed)));

            if (hasBroadcast && _animeItemReference is AnimeItemViewModel vm)
            {
                if (airingTime != null)
                {
                    if (!DataCache.TryRetrieveDataForId(Id, out _))
                        DataCache.RegisterVolatileData(Id, new VolatileDataCache());
                    DataCache.UpdateVolatileDataWithExactDate(Id, airingTime);
                    vm.ParentAbstraction.ExactAiringTime = airingTime;
                }
                else
                    DataCache.RegisterVolatileDataAiringTimeFetchFailure(Id);
            }

            LeftGenres.Clear();
            foreach (var genre in leftGenres)
                LeftGenres.Add(genre);
            RightGenres.Clear();
            foreach (var genre in rightGenres)
                RightGenres.Add(genre);
            Information.Clear();
            foreach (var item in information)
                Information.Add(item);
            Stats.Clear();
            foreach (var item in stats)
                Stats.Add(item);
            OPs.Clear();
            foreach (var opening in openings)
                OPs.Add(opening);
            EDs.Clear();
            foreach (var ending in endings)
                EDs.Add(ending);
            RaisePropertyChanged(() => OpEdVisible);
            RaisePropertyChanged(() => OpsVisible);
            RaisePropertyChanged(() => EdsVisible);
RaisePropertyChanged(() => OpEdEmptyVisible);
                // These three are answered off GeneralStudios and the two new production strings, and
                // all three can still be filled by the scrape backfills that run AFTER the block which
                // first announced them. Asking again here is what stops PRODUCTION from rendering as
                // an empty box under a heading.
RaisePropertyChanged(() => ProducersVisible);
              // The trailer button binds IsVisible to HasTrailer, so that is the name the view has
              // to hear. Announcing TrailerUrl does nothing for it: a computed bool only re-reads
              // when its own name comes through, which is the same trap already fixed for the
              // section flags just above. Without this the button only ever appears on the second
              // entry opened in a session, because by then the singleton already held a trailer
              // from the first one and the binding evaluated true when the page attached.
              RaisePropertyChanged(() => HasTrailer);
                    RaisePropertyChanged(() => MalStatsVisible);
                OpEdThemes = new List<AnimeThemesHelper.ThemeVideo>();

            if (string.IsNullOrEmpty(GeneralStudios) && !string.IsNullOrEmpty(studiosBackfill))
                GeneralStudios = studiosBackfill;
            if (string.IsNullOrEmpty(GeneralSeason) && !string.IsNullOrEmpty(seasonBackfill))
                GeneralSeason = seasonBackfill;
            if (string.IsNullOrEmpty(GeneralRank) && !string.IsNullOrEmpty(rankBackfill))
                GeneralRank = rankBackfill;
            if (string.IsNullOrEmpty(GeneralPopularity) && !string.IsNullOrEmpty(popularityBackfill))
                GeneralPopularity = popularityBackfill;
            if (string.IsNullOrEmpty(GeneralMembers) && !string.IsNullOrEmpty(membersBackfill))
                GeneralMembers = membersBackfill;
            if (string.IsNullOrEmpty(GeneralFavorites) && !string.IsNullOrEmpty(favoritesBackfill))
                GeneralFavorites = favoritesBackfill;

            // The scrape can only offer these as text, so the numeric fields the compact rows need
            // are recovered from the backfill when the structured payload had nothing.
            if (_rankNumber <= 0) _rankNumber = ParseLeadingNumber(rankBackfill);
            if (_popularityNumber <= 0) _popularityNumber = ParseLeadingNumber(popularityBackfill);
            if (_membersNumber <= 0) _membersNumber = ParseLeadingNumber(membersBackfill);
            if (_favoritesNumber <= 0) _favoritesNumber = ParseLeadingNumber(favoritesBackfill);

            BuildDetailsRows(information, stats, GeneralSeason);

            _loadedDetails = true;
            DetailedDataVisibility = true;
            DetailsAvailable = true;
            RaisePropertyChanged(() => GeneralStudios);
            RaisePropertyChanged(() => GeneralSeason);
            RaisePropertyChanged(() => GeneralRank);
            RaisePropertyChanged(() => GeneralPopularity);
            RaisePropertyChanged(() => GeneralMembers);
            RaisePropertyChanged(() => GeneralFavorites);
            RaisePropertyChanged(() => AnimeMode);
            OnDetailsLoaded?.Invoke();

            if ((openings.Count > 0 || endings.Count > 0) && !string.IsNullOrEmpty(Title))
            {
                var atId = Id;
                var atAnime = AnimeMode;
                _ = Task.Run(async () =>
                {
                    // By MAL id, not by name. A name is what the two sources disagree about: AnimeThemes
                    // calls Psyren "PSYЯEN", with a Cyrillic letter, so a search by the name this app
                    // uses finds nothing at all and the tab had no video for it. The id is the same
                    // number on both sides.
                    var themes = await AnimeThemesHelper.GetThemesAsync(atId);
                    System.Diagnostics.Debug.WriteLine(
                        $"MALPlus Themes preload id={atId} themes={themes?.Count ?? 0}");
                    // Keep the result: tapping an OP/ED needs it to match against, and the
                    // in-memory AnimeThemes cache dies with the process.
                    OpEdThemes = themes;
                });
            }
            return true;
        }

        /// <summary>
        ///     Puts a partial episode list on screen while the full one is still being fetched.
        ///     The tab stops showing a bare loading panel as soon as there is anything to read.
        /// </summary>
        private void PublishEpisodes(List<AnimeEpisode> source)
        {
            if (source == null || source.Count == 0)
                return;

            // Newest first, exactly like the full list this is replaced by: the point of showing a
            // partial list early is that the episode just aired is already the top row.
            var ordered = source
                .OrderByDescending(ep => ep.AiredDate ?? DateTime.MinValue)
                .ThenByDescending(ep => ep.EpisodeId)
                .ToList();

            foreach (var ep in ordered)
            {
                ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
            }

            Episodes.ReplaceRange(ordered);

            RaisePropertyChanged(() => Episodes);
            RaisePropertyChanged(() => EpisodesLoaded);
            // The hero's LAST AIRED used to be refreshed only after the FULL episode list
            // landed, so for a twelve page series it waited for all twelve requests before
            // showing anything. This callback is the newest page, which is exactly what the
            // hero needs, so the countdown now appears with the first batch.
            UpdateLastAired();
            if (AnimeMode && !string.IsNullOrWhiteSpace(Status) &&
                Status.IndexOf("Airing", StringComparison.OrdinalIgnoreCase) >= 0)
                _ = UpdateLastAiredFromScheduleAsync();
        }

        private int _estimatedTotalEpisodes;
        public int EstimatedTotalEpisodes
        {
            get => _estimatedTotalEpisodes;
            private set
            {
                if (_estimatedTotalEpisodes == value) return;
                _estimatedTotalEpisodes = value;
                RaisePropertyChanged(() => EstimatedTotalEpisodes);
            }
        }

        public Task LoadEpisodes(bool force = false)
        {
            if (!AnimeMode) return Task.CompletedTask;
            if (_loadedEpisodes && !force && Episodes.Count > 0) return Task.CompletedTask;
            var currentAnimeId = MalId;
            return RunTabLoadOnce(nameof(LoadEpisodes), async () =>
            {
                EstimatedTotalEpisodes = 0;
                LoadingEpisodes = true;
                try
                {
                    var isAiring = string.Equals(Status, "Currently Airing", StringComparison.CurrentCultureIgnoreCase);
                    var cached = force ? null : await DataCache.RetrieveAnimeEpisodes(currentAnimeId, isAiring);
                    List<AnimeEpisode> episodes = null;

                    if (cached != null && cached.Count > 0)
                    {
                        EstimatedTotalEpisodes = (int)cached.Max(e => e.EpisodeId);
                        foreach (var ep in cached)
                            ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                        PublishEpisodes(cached);
                        LoadingEpisodes = false;
                    }

                    // The forum thread index is an enrichment for airing series where newest episodes
                    // might lack topic links. It runs in the background and does NOT block the UI.
                    Task<Dictionary<int, string>> forumTask = isAiring ? Task.Run(async () =>
                    {
                        try
                        {
                            return await new AnimeEpisodeForumQuery(currentAnimeId, true).GetEpisodeTopicsAsync();
                        }
                        catch
                        {
                            return null;
                        }
                    }) : null;

                    if (!isAiring && cached != null && cached.Count > 0)
                    {
                        episodes = cached;
                    }
                    else
                    {
                        var query = new AnimeEpisodesQuery();
                        episodes = await query.GetEpisodesPrioritizedAsync(
                            currentAnimeId,
                            MyEpisodes,
                            isAiring,
                            force,
                            onFirstPageReady: (firstPage, estimatedTotal) =>
                            {
                                if (MalId != currentAnimeId || firstPage == null || firstPage.Count == 0)
                                    return;
                                EstimatedTotalEpisodes = estimatedTotal;
                                foreach (var ep in firstPage)
                                    ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                                PublishEpisodes(firstPage);
                                LoadingEpisodes = false;
                            });

                        if ((episodes == null || episodes.Count == 0) && isAiring)
                            episodes = await query.GetEpisodesWithScheduleAsync(currentAnimeId, force);
                        if ((episodes == null || episodes.Count == 0) && cached != null && cached.Count > 0)
                            episodes = cached;
                    }
                    var fromStale = false;

                    // serve the expired cache when the network failed, rather than a blank tab
                    // (never re-save it: resaving would reset the timestamp and break the daily refetch)
                    if (episodes == null || episodes.Count == 0)
                    {
                        var stale = await DataCache.RetrieveAnimeEpisodesStale(currentAnimeId);
                        if (stale != null && stale.Count > 0)
                        {
                            episodes = stale;
                            fromStale = true;
                        }
                    }

                    // Guard: discard if the user navigated to another anime while this fetch was in progress
                    if (MalId != currentAnimeId)
                        return;

                    if (episodes == null || episodes.Count == 0)
                    {
                        if (Episodes.Count > 0)
                        {
                            UpdateLastAired();
                            RaisePropertyChanged(() => TimeTillNextAir);
                        }
                        return;
                    }

                    if (!fromStale && !ReferenceEquals(episodes, cached))
                        await DataCache.SaveAnimeEpisodes(currentAnimeId, episodes);

                    // Guard: verify we are still on the same anime before updating the observable collection
                    if (MalId != currentAnimeId)
                        return;

                    // Only chapters that are known to have aired are listed.
                    var display = episodes;

                    // A running series is read from the newest downwards, which is the whole point of
                    // watching one: the episode that just went up has to be the first row. The query
                    // hands every list over oldest first, so the reversal belongs here, and only for a
                    // series still airing. Finished ones stay in reading order.
                    if (isAiring)
                    {
                        display = display
                            .OrderByDescending(ep => ep.AiredDate ?? DateTime.MinValue)
                            .ThenByDescending(ep => ep.EpisodeId)
                            .ToList();
                    }

                    foreach (var ep in display)
                        ep.IsWatched = ep.EpisodeId > 0 && ep.EpisodeId <= MyEpisodes;
                    Episodes.ReplaceRange(display);
                    _loadedEpisodes = true;
                    UpdateLastAired();
                    if (isAiring)
                        await UpdateLastAiredFromScheduleAsync();
                    RaisePropertyChanged(() => TimeTillNextAir);

                    // Immediately dismiss the loading state so episodes show without delay
                    LoadingEpisodes = false;

                    // Forum thread links are patched in background without blocking the UI
                    if (forumTask != null)
                    {
                        var loadedFor = currentAnimeId;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var topics = await forumTask;
                                if (topics != null && topics.Count > 0 && MalId == loadedFor)
                                {
                                    foreach (var ep in Episodes)
                                    {
                                        if (ep.EpisodeId > 0 && topics.TryGetValue((int)ep.EpisodeId, out var topic))
                                            ep.ForumUrl = topic;
                                    }
                                }
                            }
                            catch { }
                        });
                    }

                    if (_animeItemReference is AnimeItemViewModel itemVm && MalId == currentAnimeId)
                    {
                        DateTime? nextAirUnified = null;
                        MALPlus.XShared.BL.AiringInfoProvider.AiringData sched = null;
                        if (ResourceLocator.AiringInfoProvider != null &&
                            ResourceLocator.AiringInfoProvider.TryGetDeclaredNextAirDate(currentAnimeId, out var declared) &&
                            (declared > DateTime.UtcNow || AirTimeUtils.IsInAiringWindow(declared, DateTime.UtcNow)))
                        {
                            nextAirUnified = declared;
                        }
                        else if (ResourceLocator.AiringInfoProvider != null &&
                                 ResourceLocator.AiringInfoProvider.TryGetEntry(currentAnimeId, out sched) && sched.Episodes != null && sched.Episodes.Count > 0)
                        {
                            var schedEps = sched.Episodes.Select(e => DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).UtcDateTime).Where(d => d <= DateTime.UtcNow).OrderBy(d => d).ToList();
                            if (schedEps.Count > 0)
                            {
                                var pseudo = schedEps.Select(d => new MALPlus.Models.Models.Anime.AnimeEpisode { AiredDate = d }).ToList();
                                nextAirUnified = AirTimeUtils.ComputeNextAirFromEpisodes(pseudo, DateTime.UtcNow);
                            }
                        }
                        if (!nextAirUnified.HasValue && Episodes.Count > 0)
                            nextAirUnified = AirTimeUtils.ComputeNextAirFromEpisodes(Episodes, DateTime.UtcNow);
                        if (nextAirUnified.HasValue)
                            itemVm.SetNextAirCache(nextAirUnified);
                        else if (Episodes.Count == 0 && (sched == null || sched.Episodes == null || sched.Episodes.Count == 0))
                        {
                            DataCache.UpdateVolatileDataWithNextAir(currentAnimeId, null);
                            itemVm.TimeTillNextAirCache = "";
                        }
                        else
                            itemVm.RefreshTimeTillNextAirInBackground();
                    }
                }
                catch (Exception)
                {
                }
                finally
                {
                    if (MalId == currentAnimeId)
                        LoadingEpisodes = false;
                }
            });
        }

        public Task LoadReviews(bool force = false)
        {
            if (_loadedReviews && !force && Reviews.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadReviews), async () =>
            {
                LoadingReviews = true;
                try
                {
                    Reviews.Clear();
                    var revs = new List<AnimeReviewData>();
                    await Task.Run(async () => revs = await new AnimeReviewsQuery(MalId, AnimeMode).GetAnimeReviews(force));
                    if (revs == null)
                    {
                        NoReviewsDataNoticeVisibility = true;
                        return;
                    }

                    _loadedReviews = true;
                    Reviews.ReplaceRange(revs);
                    NoReviewsDataNoticeVisibility = Reviews.Count <= 0;
                }
                catch (Exception)
                {
                }
                finally
                {
                    LoadingReviews = false;
                }
            });
        }

        /// <summary>
        ///     Ceiling on the Related grid. The query does not cap anything: Tenrai returns the relation
        ///     groups flattened, 94 for One Piece, and the dedupe by (type, id) keeps all of them
        ///     because no pair repeats. This used to be 30, which silently threw away everything past
        ///     the first page and with it most of Other, Side Story and Summary. The page shows a
        ///     chunk at a time and grows through the more button up to its own cap of 100, so this only
        ///     has to stay at or above that rather than try to be the limiter.
        /// </summary>
        private const int MaxRelatedEntries = 100;

        private string ComputeAirCountdown(int id)
        {
            if (id <= 0)
                return "";
            try
            {
                var status = DataCache.TryRetrieveDataForId(id, out var volatileData)
                    ? volatileData.LastKnownStatus
                    : null;
                return AnimeItemViewModel.ResolveAirCountdown(id, status);
            }
            catch (Exception)
            {
                // best-effort countdown
                return "";
            }
        }

        public Task LoadRecommendations(bool force = false)
        {
            if (_loadedRecomm && !force && Recommendations.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadRecommendations), async () =>
            {
                LoadingRecommendations = true;
                NoRecommDataNoticeVisibility = false;
                try
                {
                    var hadData = Recommendations.Any();
                    var recomm = new List<DirectRecommendationData>();
                    var fetch = Task.Run(
                        async () =>
                            recomm =
                                await new AnimeDirectRecommendationsQuery(MalId, AnimeMode)
                                    .GetDirectRecommendations(force));
                    // Hard bound: never let a hanging MAL/Tenrai network call leave the spinner stuck forever.
                    var done = await Task.WhenAny(fetch, Task.Delay(TimeSpan.FromSeconds(15)));
                    if (done != fetch)
                    {
                        NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                        return;
                    }

                    await fetch;
                    if (recomm == null)
                    {
                        NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                        return;
                    }

                    if (recomm.Count > 30)
                        recomm = recomm.Take(30).ToList();

                    if (recomm.Count == 0 && hadData && !force)
                    {
                        _loadedRecomm = true;
                        NoRecommDataNoticeVisibility = false;
                        return;
                    }

                    // Pre-index library items once for O(1) matching instead of O(N*M) linear scans
                    var animeLib = _animeLibraryDataStorage?.AllLoadedAuthAnimeItems;
                    Dictionary<int, AnimeItemAbstraction> animeLookup = null;
                    if (animeLib != null)
                    {
                        animeLookup = new Dictionary<int, AnimeItemAbstraction>(animeLib.Count * 2);
                        foreach (var a in animeLib)
                        {
                            if (!a.RepresentsAnime) continue;
                            if (a.MalId > 0) animeLookup[a.MalId] = a;
                            if (a.Id > 0) animeLookup[a.Id] = a;
                        }
                    }
                    var mangaLib = _animeLibraryDataStorage?.AllLoadedAuthMangaItems;
                    Dictionary<int, AnimeItemAbstraction> mangaLookup = null;
                    if (mangaLib != null)
                    {
                        mangaLookup = new Dictionary<int, AnimeItemAbstraction>(mangaLib.Count * 2);
                        foreach (var m in mangaLib)
                        {
                            if (m.RepresentsAnime) continue;
                            if (m.MalId > 0) mangaLookup[m.MalId] = m;
                            if (m.Id > 0) mangaLookup[m.Id] = m;
                        }
                    }

                    foreach (var item in recomm)
                    {
                        item.AirDayTillBind = ComputeAirCountdown(item.Id);
                        var isAnimeItem = item.Type == RelatedItemType.Anime || (item.Type != RelatedItemType.Manga && AnimeMode);
                        AnimeItemAbstraction libraryMatch = null;
                        if (isAnimeItem)
                            animeLookup?.TryGetValue(item.Id, out libraryMatch);
                        else
                            mangaLookup?.TryGetValue(item.Id, out libraryMatch);

                        var libraryViewModel = libraryMatch?.ViewModel;
                        item.IsOnMyList = libraryMatch != null;
                        item.MyEpisodesForBadge = libraryMatch?.MyEpisodes ?? 0;
                        item.MyStatusForBadge = item.IsOnMyList
                            ? libraryViewModel?.MyStatusBindShort
                            : string.Empty;

                        if (libraryViewModel != null)
                        {
                            if (string.IsNullOrEmpty(item.ScoreTag) && !string.IsNullOrEmpty(libraryViewModel.CardScore))
                                item.ScoreTag = libraryViewModel.CardScore;
                            if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(libraryViewModel.SeasonTag))
                                item.SeasonTag = libraryViewModel.SeasonTag;
                            if (!string.IsNullOrEmpty(libraryViewModel.BottomAirTag))
                                item.BottomAirTag = libraryViewModel.BottomAirTag;
                        }
                        else
                        {
                            if (DataCache.TryRetrieveDataForId(item.Id, out var vd))
                            {
                                if (string.IsNullOrEmpty(item.ScoreTag) && vd.GlobalScore > 0)
                                    item.ScoreTag = vd.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

                                if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(vd.AirStartDate))
                                {
                                    var s = Utils.Utilities.SeasonToCapitalLetterWithYear(vd.AirStartDate);
                                    if (!string.IsNullOrEmpty(s) && s != "N/A")
                                        item.SeasonTag = s;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(item.BottomAirTag))
                        {
                            var air = AnimeItemViewModel.ResolveAirCountdown(item.Id, null);
                            item.BottomAirTag = !string.IsNullOrEmpty(air) ? air : item.AirDayTillBind;
                        }
                    }

                    Recommendations.ReplaceRange(recomm);
                    _loadedRecomm = true;
                    NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                }
                catch (Exception)
                {
                    NoRecommDataNoticeVisibility = Recommendations.Count <= 0;
                }
                finally
                {
                    LoadingRecommendations = false;
                }
            });
        }

        public Task LoadRelatedAnime(bool force = false)
        {
            if (_loadedRelated && !force && RelatedAnime.Any())
                return Task.CompletedTask;
            return RunTabLoadOnce(nameof(LoadRelatedAnime), async () =>
            {
                LoadingRelated = true;
                try
                {
                    RelatedAnime.Clear();
                    var related = new List<RelatedAnimeData>();
                    await Task.Run(async () => related = await new AnimeRelatedQuery(MalId, AnimeMode).GetRelatedAnime(force));
                    if (related == null)
                    {
                        NoRelatedDataNoticeVisibility = true;
                        return;
                    }

                    // A long-runner returns a huge related list and every entry is an image cell.
                    // Binding all of them the moment the tab becomes visible blocked the main
                    // thread for over five seconds and the system killed the app with an ANR
                    // ("Input dispatching timed out", 269 slow frame callbacks). The grid
                    // virtualises, but the first batch still has to be measured and decoded, so
                    // the list itself has to be bounded.
                    if (related.Count > MaxRelatedEntries)
                        related = related.Take(MaxRelatedEntries).ToList();

                    // Pre-index library items once for O(1) matching
                    var animeLib = _animeLibraryDataStorage?.AllLoadedAuthAnimeItems;
                    Dictionary<int, AnimeItemAbstraction> animeLookup = null;
                    if (animeLib != null)
                    {
                        animeLookup = new Dictionary<int, AnimeItemAbstraction>(animeLib.Count * 2);
                        foreach (var a in animeLib)
                        {
                            if (!a.RepresentsAnime) continue;
                            if (a.MalId > 0) animeLookup[a.MalId] = a;
                            if (a.Id > 0) animeLookup[a.Id] = a;
                        }
                    }
                    var mangaLib = _animeLibraryDataStorage?.AllLoadedAuthMangaItems;
                    Dictionary<int, AnimeItemAbstraction> mangaLookup = null;
                    if (mangaLib != null)
                    {
                        mangaLookup = new Dictionary<int, AnimeItemAbstraction>(mangaLib.Count * 2);
                        foreach (var m in mangaLib)
                        {
                            if (m.RepresentsAnime) continue;
                            if (m.MalId > 0) mangaLookup[m.MalId] = m;
                            if (m.Id > 0) mangaLookup[m.Id] = m;
                        }
                    }

                    _loadedRelated = true;
                    foreach (var item in related)
                    {
                        item.AirDayTillBind = ComputeAirCountdown(item.Id);
                        var isAnimeItem = item.Type == RelatedItemType.Anime || (item.Type != RelatedItemType.Manga && AnimeMode);
                        AnimeItemAbstraction libraryMatch = null;
                        if (isAnimeItem)
                            animeLookup?.TryGetValue(item.Id, out libraryMatch);
                        else
                            mangaLookup?.TryGetValue(item.Id, out libraryMatch);

                        var libraryViewModel = libraryMatch?.ViewModel;
                        item.IsOnMyList = libraryMatch != null;
                        item.MyEpisodesForBadge = libraryMatch?.MyEpisodes ?? 0;
                        item.MyStatusForBadge = item.IsOnMyList
                            ? libraryViewModel?.MyStatusBindShort
                            : string.Empty;

                        if (libraryViewModel != null)
                        {
                            if (string.IsNullOrEmpty(item.MediaType) && !string.IsNullOrEmpty(libraryViewModel.TypeTag))
                                item.MediaType = libraryViewModel.TypeTag;
                            if (string.IsNullOrEmpty(item.ScoreTag) && !string.IsNullOrEmpty(libraryViewModel.CardScore))
                                item.ScoreTag = libraryViewModel.CardScore;
                            if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(libraryViewModel.SeasonTag))
                                item.SeasonTag = libraryViewModel.SeasonTag;
                            if (!string.IsNullOrEmpty(libraryViewModel.BottomAirTag))
                                item.BottomAirTag = libraryViewModel.BottomAirTag;
                        }
                        else
                        {
                            if (DataCache.TryRetrieveDataForId(item.Id, out var vd))
                            {
                                if (string.IsNullOrEmpty(item.ScoreTag) && vd.GlobalScore > 0)
                                    item.ScoreTag = vd.GlobalScore.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

                                if (string.IsNullOrEmpty(item.SeasonTag) && !string.IsNullOrEmpty(vd.AirStartDate))
                                {
                                    var s = Utils.Utilities.SeasonToCapitalLetterWithYear(vd.AirStartDate);
                                    if (!string.IsNullOrEmpty(s) && s != "N/A")
                                        item.SeasonTag = s;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(item.BottomAirTag))
                        {
                            var air = AnimeItemViewModel.ResolveAirCountdown(item.Id, null);
                            item.BottomAirTag = !string.IsNullOrEmpty(air) ? air : item.AirDayTillBind;
                        }
                    }

                    RelatedAnime.ReplaceRange(related);
                    NoRelatedDataNoticeVisibility = RelatedAnime.Count <= 0;
                }
                catch (Exception)
                {
                }
                finally
                {
                    LoadingRelated = false;
                }
            });
        }


        public async Task LoadMangaAuthorsAsync(bool force = false)
        {
            if (AnimeMode || (_mangaAuthorsLoaded && !force))
                return;

            var entryId = Id;
            var authors = _authorDetails.Where(a => a.Id > 0).ToList();
            if (authors.Count == 0)
            {
                try
                {
                    var fresh = await new AnimeGeneralDetailsQuery().GetAnimeDetails(true, entryId.ToString(), Title, false);
                    if (Id != entryId)
                        return;
                    if (fresh?.AuthorDetails != null && fresh.AuthorDetails.Count > 0)
                    {
                        _authorDetails = fresh.AuthorDetails;
                        RaisePropertyChanged(() => StaffTabTitle);
                        RaisePropertyChanged(() => HasMangaAuthors);
                        authors = _authorDetails.Where(a => a.Id > 0).ToList();
                    }
                }
                catch { }
            }
            if (authors.Count == 0)
            {
                _mangaAuthorsLoaded = true;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
                return;
            }

            LoadingMangaAuthors = true;
            try
            {
                var results = new List<MangaAuthorProfile>();
                foreach (var author in authors)
                {
                    MALPlus.Models.Models.ScrappedDetails.StaffDetailsData staffData = null;
                    try
                    {
                        staffData = await new MALPlus.XShared.Comm.Details.StaffDetailsQuery(author.Id)
                            .GetStaffDetails(force);
                    }
                    catch { }

                    if (Id != entryId)
                        return;

                    var bio = staffData?.Details != null && staffData.Details.Count > 0
                        ? string.Join("\n\n", staffData.Details.Where(d => !string.IsNullOrWhiteSpace(d)))
                        : "";
                    if (!string.IsNullOrWhiteSpace(bio))
                        bio = Regex.Replace(bio, @"\s+\n", "\n").Trim();

                    var works = (staffData?.StaffPositions ?? new List<AnimeLightEntry>())
                        .Where(w => w != null && w.Id > 0)
                        .GroupBy(w => (w.Id, w.IsAnime))
                        .Select(g => g.First())
                        .Take(12)
                        .ToList();

                    results.Add(new MangaAuthorProfile
                    {
                        Id = author.Id,
                        Name = !string.IsNullOrWhiteSpace(staffData?.Name) ? staffData.Name : author.Name,
                        Role = author.Role,
                        ImgUrl = staffData?.ImgUrl ?? "",
                        Bio = bio,
                        Works = works
                    });
                }

                if (Id != entryId)
                    return;

                MangaAuthors.Clear();
                foreach (var item in results)
                    MangaAuthors.Add(item);
                _mangaAuthorsLoaded = true;
            }
            finally
            {
                LoadingMangaAuthors = false;
                RaisePropertyChanged(() => MangaAuthorsEmptyVisible);
                RaisePropertyChanged(() => MangaAuthorsContentVisible);
            }
        }

        public async Task LoadCharacters(bool force = false)
        {
            bool alreadyLoaded = AnimeMode
                ? (_loadedCharacters && !force && MalId > 0 && AnimeStaffData != null)
                : (_loadedCharacters && !force && MalId > 0 && MangaCharacterData != null);
            if (alreadyLoaded)
                return;

            try
            {
                LoadingCharactersVisibility = true;
                LoadCharactersButtonVisibility = false;

                if (AnimeMode)
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetCharStaffData(force);
                    if (data == null)
                    {
                        return;
                    }
                    AnimeStaffData = new AnimeStaffDataViewModels(data);
                    MangaCharacterData = null;
                    _loadedCharacters = true;
                    var pairCount = AnimeStaffData?.AnimeCharacterPairs?.Count ?? 0;
                    var staffCount = AnimeStaffData?.AnimeStaff?.Count ?? 0;
                    CharactersGridVisibility = true;
                }
                else
                {
                    var data = await new AnimeCharactersStaffQuery(MalId, AnimeMode).GetMangaCharStaffData(force);
                    if (data == null)
                    {
                        return;
                    }
                    MangaCharacterData = data.AnimeCharacterPairs
                        .Select(p => new FavouriteViewModel(p.AnimeCharacter))
                        .ToList();
                    AnimeStaffData = null;
                    _loadedCharacters = true;
                    MangaCharacterGridVisibility = true;
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                LoadingCharactersVisibility = false;
                LoadCharactersButtonVisibility = false;
            }
        }


        public async Task<List<AnimeVideoData>> GetPromotionalVideosAsync(bool force = false)
        {
            if (AvailableVideos.Count > 0 && !force)
                return AvailableVideos.ToList();

            LoadingVideosVisibility = true;
            try
            {
                var videos = await new AnimeVideosQuery(Id).GetVideos(force);
                AvailableVideos.Clear();
                if (videos != null && videos.Count > 0)
                {
                    foreach (var animeVideoData in videos)
                    {
                        AvailableVideos.Add(animeVideoData);
                    }

                    _loadedVideos = true;
                    NoVideosNoticeVisibility = false;
                    return videos;
                }

                _loadedVideos = true;
                NoVideosNoticeVisibility = true;
                return new List<AnimeVideoData>();
            }
            catch (Exception ex)
            {
                CoreLog.Warn("AnimeDetails", $"Failed to load promotional videos: {ex.Message}");
                return new List<AnimeVideoData>();
            }
            finally
            {
                LoadingVideosVisibility = false;
            }
        }

        private async void LoadVideos(bool force = false)
        {
            if (LoadingVideosVisibility || (_loadedVideos && !force))
                return;
            await GetPromotionalVideosAsync(force);
        }

        #endregion

        public async Task OpenVideo(AnimeVideoData data)
        {
            try
            {
                var handler = RequestVideoPlayback;
                if (handler != null)
                    handler(data.YtLink);
                else
                    ResourceLocator.SystemControlsLauncherService.LaunchUri(new Uri(data.YtLink));
            }
            catch (Exception)
            {
                ResourceLocator.MessageDialogProvider.ShowMessageDialog("Something went wrong with loading this video, probably google has messed again with their api again... yay!","Unable to load youtube video!");
            }
        }



        private static string NormalizeMediaType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return type;

            var parts = type.Replace('_', ' ').Trim().Split(' ');
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0 && char.IsLower(parts[i][0]))
                    parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }

        private static string StripSynopsisCredit(string synopsis)
        {
            if (string.IsNullOrEmpty(synopsis)) return synopsis;
            return Regex.Replace(synopsis, @"[\[\(]?\s*Written by MAL[ _]Rewrite\s*[\]\)]?",
                string.Empty, RegexOptions.IgnoreCase).TrimEnd();
        }

        private static DateTime? ComputeNextAirFromEpisodes(IEnumerable<AnimeEpisode> episodes, DateTime nowUtc)
            => AirTimeUtils.ComputeNextAirFromEpisodes(episodes, nowUtc);

        private static DateTime? ComputeNextAirDate(string broadcast, DateTime nowUtc)
            => AirTimeUtils.ComputeNextAirDate(broadcast, nowUtc);

        #region MALPlus MAUI commands

        /// <summary>Pull-to-refresh equivalent in MAUI: re-fetch all data (force=true).</summary>
        public RelayCommand RefreshCommand => _refreshCommand
            ?? (_refreshCommand = new RelayCommand(async () =>
            {
                if (LoadingGlobal) return;
                try { RefreshData(); }
                catch (Exception ex) { CoreLog.Warn("AnimeDetails", "MALPLUS RefreshCommand failed: " + ex.Message); }
            }));
        private RelayCommand _refreshCommand;

        /// <summary>Open trailer in the MAUI in-app WebView overlay.</summary>
        public RelayCommand OpenTrailerCommand => _openTrailerCommand
            ?? (_openTrailerCommand = new RelayCommand(() =>
            {
                if (string.IsNullOrEmpty(TrailerUrl)) return;
                PlayVideoInApp(TrailerUrl);
            }));
        private RelayCommand _openTrailerCommand;

        /// <summary>More menu (â‹®) â€” opens a quick-action sheet mirroring v2's AnimeDetailsPageMoreFlyoutBuilder.
        /// The XAML code-behind (AnimeDetailsPage.xaml.cs) hooks this to the options sheet
        /// by subscribing to ShowMoreRequested; this command just fires the event.</summary>
        public event Action ShowMoreRequested;

        public RelayCommand ShowMoreCommand => _showMoreCommand
            ?? (_showMoreCommand = new RelayCommand(() =>
            {
                try { ShowMoreRequested?.Invoke(); }
                catch (Exception ex) { CoreLog.Warn("AnimeDetails", "MALPLUS ShowMore failed: " + ex.Message); }
            }));
        private RelayCommand _showMoreCommand;

        #endregion
    }
}


