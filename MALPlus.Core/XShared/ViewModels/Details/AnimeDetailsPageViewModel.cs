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
            ISystemControlsLauncherService systemControlsLauncherService, IAnimeLibraryDataStorage animeLibraryDataStorage)
        {
            _clipboardProvider = clipboardProvider;
            _systemControlsLauncherService = systemControlsLauncherService;
            _animeLibraryDataStorage = animeLibraryDataStorage;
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

        private int _timeTillNextAirCacheForId;

        public string TimeTillNextAir
        {
            get
            {
                var heroMalIdPeek = (_animeItemReference as AnimeItemViewModel)?.ParentAbstraction?.MalId ?? Id;
                if (_timeTillNextAirCacheForId != heroMalIdPeek)
                {
                    _timeTillNextAirCache = "";
                    _timeTillNextAirCacheForId = heroMalIdPeek;
                }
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


    }
}


