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


