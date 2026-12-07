using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(MalId), "id")]
[QueryProperty(nameof(AnimeTitle), "title")]
[QueryProperty(nameof(InitialIsManga), "manga")]
[QueryProperty(nameof(InitialTabIndex), "tab")]
[QueryProperty(nameof(RandomMode), "random")]
public partial class AnimeDetailsPage : ContentPage, ISwipePreviewHost
{
    //First paint shows five rows; the rest is already in the VM and gets appended as the user
    //scrolls. The number is deliberately small: a long-runner has well over a thousand episodes
    //and painting forty of them on the tap is what made the tab feel like it hung.
    private const int ProgressiveChunkSize = 10;
    private const int EpisodeChunkSize = 100;
    private const int EpisodeRangeSize = 100;
    private const int RecommendationChunkSize = 10;
    private const long ProgressiveAppendCooldownMs = 400;
    private const double ProgressiveAppendScrollDelta = 180;
    private long _lastProgressiveAppendTimestamp;
    private double _lastProgressiveAppendScrollY = double.NaN;
    //Characters, staff and related were the three tabs that still froze on first paint. Their
    //CollectionViews sit inside the page ScrollView with a HeightRequest sized to the whole list,
    //so the viewport is as tall as the data (sixty character rows is 6480px) and MAUI realises
    //every row in one layout pass: sixty portraits plus sixty seiyuu avatars, all decoded on the
    //UI thread. Measured 3000ms frames at p95 on a cold open. Growing them from the page scroll is
    //not an option, the scroll threshold says nothing about where these lists are, and an earlier
    //attempt at it appended forty rows per frame and was reverted. So the height is bounded and
    //the rest is reached with the Show more button instead.
    private const int ImageTabChunkSize = 12;
    private int _charactersShown = ImageTabChunkSize;
    private int _mangaCharactersShown = ImageTabChunkSize;
    private int _staffShown = ImageTabChunkSize;
    private int _relatedShown = ImageTabChunkSize;
    /// <summary>
    ///     Related is shown in full. It used to be capped, first at twelve rows and then at forty,
    ///     and both were guesses rather than measurements: One Piece has thirty relations and a
    ///     handful of other franchises have more, so the tab looked permanently cut for them. A
    ///     hundred is a safety net rather than a limit, since nothing real comes close; past it
    ///     the Show N more button takes over, and the scroll driven growth keeps working so the
    ///     list never ends in a dead end.
    /// </summary>
    private const int RelatedShowCap = 100;


    private const uint TabTransitionLength = 110;
    private const uint SwipeSettleLength = 120;
    private bool _swipeTabBusy;
    private int _swipePreviewIndex = -1;
    private int _swipePreviewDirection;
    private double _swipePreviewDx;
    private bool _swipePreviewAnimating;
    private bool _swipePreviewClipped;

    /// <summary>
    /// Height of one character/staff row: PanelStyle padding 10 top and bottom, the 88px
    /// image, and the 4px margin above and below the 100px row. Every row is built to this
    /// height so the virtualised lists get an exact HeightRequest instead of a guess.
    /// </summary>
    private const double CharacterRowHeight = 108;

    private bool _initialized;
    private int _initializedId;
    private bool _initializedAnimeMode;
    private int _entryVersion;
    private string _charStaffSignature;
#if DEBUG
    private long _lastCharStaffBindMs;
    internal long LastCharStaffBindMsForSmoke => _lastCharStaffBindMs;
#endif
    private bool _isAppearing;
    private int _lastTabIndex = -1;
    private bool _episodesLoaded;
    private bool _reviewsLoaded;
    private bool _charactersLoaded;
    private bool _recommendationsLoaded;
    private bool _relatedLoaded;
    private readonly HashSet<(int Tab, int Version)> _loadingTabs = new();
    private AnimeDetailsPageViewModel _subscribedVm;
    private int _headerSpacerRetry;
    private int _heroInsetRetry;
    private double _headerPanLastY;
    private bool _headerPanActive;
    private double _lastViewportWidth = -1;
    private double _lastViewportHeight = -1;
    private string _generalError = string.Empty;
    private string _detailsError = string.Empty;
    private string _episodesError = string.Empty;
    private string _reviewsError = string.Empty;
    private string _recommendationsError = string.Empty;
    private string _relatedError = string.Empty;
    private string _charactersError = string.Empty;
    private string _staffError = string.Empty;
#if ANDROID
    private bool _videoHandlerSubscribed;
#endif
    private WebView _videoWebView;
    private VideoOverlayController _player;

    private string _malId;
    public string MalId
    {
        get => _malId;
        set
        {
            _malId = value;
            EnsureInitialized();
        }
    }
    public string AnimeTitle { get; set; }
    public string InitialIsManga { get; set; }
    public int InitialTabIndex { get; set; }
    public string RandomMode { get; set; }
    private bool _randomBusy;
    private bool IsRandomMode => string.Equals(RandomMode, "true", StringComparison.OrdinalIgnoreCase);

    public SmartObservableCollection<AnimeEpisode> DisplayedEpisodes { get; } = new();
    public ObservableCollection<AnimeReviewData> DisplayedReviews { get; } = new();
    public ObservableCollection<DirectRecommendationData> DisplayedRecommendations { get; } = new();
    public ObservableCollection<AnimeCharacterCard> DisplayedCharacters { get; } = new();
    public ObservableCollection<MangaCharacterCard> DisplayedMangaCharacters { get; } = new();
    public ObservableCollection<StaffCard> DisplayedStaff { get; } = new();
    public ObservableCollection<RelatedAnimeData> DisplayedRelated { get; } = new();

    public string GeneralErrorText => EmptyStateText(_generalError, "Unable to load general details.");
    public bool GeneralErrorVisible => !string.IsNullOrWhiteSpace(_generalError);
    public bool GeneralLoadingVisible => Vm?.LoadingGlobal == true;
    public bool GeneralContentVisible => Vm != null && !Vm.LoadingGlobal && !GeneralErrorVisible;
    public bool GeneralSynopsisEmptyVisible => GeneralContentVisible && string.IsNullOrWhiteSpace(Vm.Synopsis);

    public string DetailsErrorText => EmptyStateText(_detailsError, "Unable to load details.");
    public bool DetailsErrorVisible => !string.IsNullOrWhiteSpace(_detailsError);
    public bool DetailsEmptyVisible => Vm != null && !Vm.LoadingDetails && !DetailsErrorVisible && !HasDetailsContent();
    public bool DetailsContentVisible => Vm != null && !Vm.LoadingDetails && !DetailsErrorVisible && HasDetailsContent();

    public string EpisodesErrorText => EmptyStateText(_episodesError, "Unable to load episodes.");
    public bool EpisodesErrorVisible => !string.IsNullOrWhiteSpace(_episodesError);
    public bool EpisodesLoadingVisible => Vm != null && Vm.LoadingEpisodes && !EpisodesErrorVisible && Vm.Episodes.Count == 0;
    public bool EpisodesEmptyVisible => Vm != null && !Vm.LoadingEpisodes && !EpisodesErrorVisible && Vm.Episodes.Count == 0;
    public bool EpisodesContentVisible => Vm != null && !EpisodesErrorVisible && Vm.Episodes.Count > 0;
    public bool HasFillerEpisodes => Vm?.Episodes?.Any(e => e.Filler) == true;
    public string FilterFillerButtonText => _hideFiller ? "Show filler" : "Hide filler";
    public bool HideFiller
    {
        get => _hideFiller;
        set
        {
            if (_hideFiller == value) return;
            _hideFiller = value;
            OnPropertyChanged(nameof(HideFiller));
            OnPropertyChanged(nameof(FilterFillerButtonText));
            RefreshDisplayedEpisodes(true);
            NotifyStateProperties();
        }
    }

    public string ReviewsErrorText => EmptyStateText(_reviewsError, "Unable to load reviews.");
    public bool ReviewsErrorVisible => !string.IsNullOrWhiteSpace(_reviewsError);
    public bool ReviewsEmptyVisible => Vm != null && !Vm.LoadingReviews && !ReviewsErrorVisible && Vm.Reviews.Count == 0;
    public bool ReviewsContentVisible => Vm != null && !ReviewsErrorVisible && Vm.Reviews.Count > 0;

    public string RecommendationsErrorText => EmptyStateText(_recommendationsError, "Unable to load recommendations.");
    public bool RecommendationsErrorVisible => !string.IsNullOrWhiteSpace(_recommendationsError);
    public bool RecommendationsEmptyVisible => Vm != null && !Vm.LoadingRecommendations && !RecommendationsErrorVisible && Vm.Recommendations.Count == 0;
    public bool RecommendationsContentVisible => Vm != null && !RecommendationsErrorVisible && Vm.Recommendations.Count > 0;

    public string RelatedErrorText => EmptyStateText(_relatedError, "Unable to load related titles.");
    public bool RelatedErrorVisible => !string.IsNullOrWhiteSpace(_relatedError);
    public bool RelatedEmptyVisible => Vm != null && !Vm.LoadingRelated && !RelatedErrorVisible && Vm.RelatedAnime.Count == 0;
    public bool RelatedContentVisible => Vm != null && !RelatedErrorVisible && Vm.RelatedAnime.Count > 0;

    /// <summary>
    /// Related normally shows everything, so this is only a guard for a pathological list.
    /// The old growth path relied on the page reaching its bottom, which a short grid never
    /// does, and there was no visible control at all, so it just looked cut.
    /// </summary>
    public int RelatedRemainingCount =>
        Vm == null ? 0 : Math.Max(0, Vm.RelatedAnime.Count - DisplayedRelated.Count);

    public bool RelatedMoreVisible => DisplayedRelated.Count >= RelatedShowCap && RelatedRemainingCount > 0;

    public string RelatedMoreText => $"Show {RelatedRemainingCount} more";

    private double _relatedCardWidth = 130d;
    public double RelatedCardWidth
    {
        get => _relatedCardWidth;
        private set
        {
            if (Math.Abs(_relatedCardWidth - value) < 0.5) return;
            _relatedCardWidth = value;
            OnPropertyChanged(nameof(RelatedCardWidth));
        }
    }

    private double _relatedCardHeight = 195d;
    public double RelatedCardHeight
    {
        get => _relatedCardHeight;
        private set
        {
            if (Math.Abs(_relatedCardHeight - value) < 0.5) return;
            _relatedCardHeight = value;
            OnPropertyChanged(nameof(RelatedCardHeight));
        }
    }

    private Microsoft.Maui.Layouts.FlexBasis _relatedCardBasis = new Microsoft.Maui.Layouts.FlexBasis(130f, false);
    public Microsoft.Maui.Layouts.FlexBasis RelatedCardBasis
    {
        get => _relatedCardBasis;
        private set
        {
            _relatedCardBasis = value;
            OnPropertyChanged(nameof(RelatedCardBasis));
        }
    }

    private Thickness _relatedCardMargin = new Thickness(0);
    public Thickness RelatedCardMargin
    {
        get => _relatedCardMargin;
        private set
        {
            if (_relatedCardMargin == value) return;
            _relatedCardMargin = value;
            OnPropertyChanged(nameof(RelatedCardMargin));
        }
    }

    private Thickness _relatedPanelPadding = new Thickness(0, 0, 0, 32);
    public Thickness RelatedPanelPadding
    {
        get => _relatedPanelPadding;
        private set
        {
            if (_relatedPanelPadding == value) return;
            _relatedPanelPadding = value;
            OnPropertyChanged(nameof(RelatedPanelPadding));
        }
    }

    public void UpdateRelatedCardDimensions(double viewportWidth)
    {
        if (viewportWidth <= 0) return;
        var gap = Math.Max(0d, MALPlus.XShared.Utils.Settings.PosterGridSpacingDp);
        var outerPad = gap > 0d ? gap * 2d : 0d;
        var marginPerCard = gap;
        var availableWidth = Math.Max(0, viewportWidth - outerPad);
        const double targetCardWidth = 135d;

        int span;
        if (availableWidth < 500d)
        {
            span = 3;
        }
        else
        {
            var calculated = (int)Math.Round(availableWidth / targetCardWidth);
            span = Math.Max(3, calculated);
        }

        var cardSlotWidth = availableWidth / span;
        var cardWidth = Math.Max(60d, Math.Floor(cardSlotWidth - marginPerCard));
        var titleFooter = MALPlus.XShared.Utils.Settings.PosterTitleBelow
            ? MALPlus.Controls.AnimePosterCard.GetTitleFooterHeight(cardWidth)
            : 0d;
        var cardHeight = Math.Round(cardWidth * 1.5d) + titleFooter;

        RelatedCardWidth = cardWidth;
        RelatedCardHeight = cardHeight;
        RelatedCardBasis = new Microsoft.Maui.Layouts.FlexBasis((float)cardSlotWidth, isRelative: false);
        RelatedCardMargin = gap > 0d ? new Thickness(gap / 2d) : new Thickness(0);
        RelatedPanelPadding = gap > 0d ? new Thickness(gap, gap, gap, 32) : new Thickness(0, 0, 0, 32);
    }

    private void OnPosterGridSpacingChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var w = PageScroll?.Width > 0 ? PageScroll.Width : Width;
            if (w > 0)
                UpdateRelatedCardDimensions(w);
        });
    }

    public string CharactersErrorText => EmptyStateText(_charactersError, "Unable to load characters.");
    public bool CharactersErrorVisible => !string.IsNullOrWhiteSpace(_charactersError);
    public bool CharactersEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility && !CharactersErrorVisible &&
        (Vm.AnimeMode ? Vm.AnimeStaffData?.AnimeCharacterPairs?.Count > 0 : Vm.MangaCharacterData?.Count > 0) == false;
    public bool CharactersContentVisible => Vm != null && !Vm.LoadingCharactersVisibility && !CharactersErrorVisible &&
        (Vm.AnimeMode ? Vm.AnimeStaffData?.AnimeCharacterPairs?.Count > 0 : Vm.MangaCharacterData?.Count > 0) == true;

    public string StaffErrorText => EmptyStateText(_staffError, "Unable to load staff.");
    public bool StaffErrorVisible => !string.IsNullOrWhiteSpace(_staffError);
    public bool StaffEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility && !StaffErrorVisible && (Vm.AnimeStaffData?.AnimeStaff?.Count ?? 0) == 0;
    public bool StaffContentVisible => Vm != null && !Vm.LoadingCharactersVisibility && !StaffErrorVisible && (Vm.AnimeStaffData?.AnimeStaff?.Count ?? 0) > 0;

    /// <summary>
    /// A CollectionView living inside the page's own ScrollView has to be told how tall it
    /// is or it collapses. The rows are a fixed height by design, so the total is exact.
    /// </summary>
    public double CharactersListHeight => CharacterRowHeight * DisplayedCharacters.Count;

    public double MangaCharactersListHeight => CharacterRowHeight * DisplayedMangaCharacters.Count;

    /// <summary>
    ///     Row count times row height, where the rows are three across. The grid lives inside the
    ///     page ScrollView, so without an explicit height it collapses to nothing.
    /// </summary>
    public double StaffListHeight
    {
        get
        {
            var rows = (DisplayedStaff.Count + StaffColumns - 1) / StaffColumns;
            return rows * StaffRowHeight;
        }
    }

    /// <summary>Three across, matching the Span on the staff grid in the XAML.</summary>
    private const int StaffColumns = 3;

    /// <summary>
    ///     The tallest the staff card can get: 96 image + name + two role lines + three 5dp gaps +
    ///     the card's own padding and margin. Measured, not guessed, and it has to cover the two
    ///     role lines case because a fixed row height clips whatever does not fit.
    /// </summary>
    /// <remarks>
    ///     It was 156, which is 19 short of the above: every entry with two role lines had its
    ///     second one cut off. Reducing it further would only hide more.
    /// </remarks>
    private const double StaffRowHeight = 176;

    private double _tabListHeight = 520;
    private bool _tabListHeightSet;

    /// <summary>
    /// Bounded viewport for the character and staff lists. Sizing these to their content
    /// (row height times count) is what stopped them virtualising: the viewport then IS the
    /// list, so MAUI realises every row at once. A shorter box than the content is the whole
    /// trick - the CollectionView recycles, only the visible rows exist, and the memory stays
    /// flat no matter how far the user scrolls. It also means these two lists no longer grow
    /// by chunks, so the scroll driven append in AppendNextProgressiveChunk is not used for
    /// them; the list scrolls itself.
    /// </summary>
    public double TabListHeight
    {
        get => _tabListHeight;
        private set
        {
            if (value <= 0 || Math.Abs(value - _tabListHeight) < 0.5)
                return;
            _tabListHeight = value;
            OnPropertyChanged(nameof(TabListHeight));
        }
    }

    private void UpdateTabListHeight()
    {
        if (PageScroll == null)
            return;
        var viewport = PageScroll.Height;
        if (viewport <= 0 || double.IsNaN(viewport))
            return;
        // Big enough to be worth scrolling, small enough to leave the page something to scroll
        // for the hero. The floor keeps a short list from becoming a two row window.
        const double floor = 320;
        const double heroRoom = 120;
        const double minimumUsable = 160;

        var preferred = viewport * 0.72;
        var ceiling = viewport - heroRoom;

        // On a short viewport the floor and the room left for the hero collide, and
        // Math.Clamp throws Argument_MinMaxValue as soon as min > max. The page has to fit
        // first, so on those viewports the floor is dropped instead of the viewport.
        TabListHeight = ceiling > floor
            ? Math.Clamp(preferred, floor, ceiling)
            : Math.Max(minimumUsable, Math.Min(preferred, ceiling));
        _tabListHeightSet = true;
    }

    private AnimeDetailsPageViewModel Vm => BindingContext as AnimeDetailsPageViewModel;

    public AnimeDetailsPage()
    {
        try
        {
            InitializeComponent();
            _player = new VideoOverlayController(EnsureVideoWebView, VideoOverlay, OverlayControls, FallbackNotice);
#if WINDOWS
            if (DesktopBackButton != null)
                DesktopBackButton.IsVisible = true;
            if (PageScroll != null)
                PageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Always;
            if (HeroPanBox != null)
                HeroPanBox.InputTransparent = true;
            if (HeaderFlow != null)
            {
                void AttachWheel()
                {
                    if (HeaderFlow.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement headerElement)
                    {
                        headerElement.PointerWheelChanged -= OnHeaderPointerWheelChanged;
                        headerElement.PointerWheelChanged += OnHeaderPointerWheelChanged;
                    }
                }
                AttachWheel();
                HeaderFlow.Loaded += (s, e) => AttachWheel();
                HeaderFlow.HandlerChanged += (s, e) => AttachWheel();
            }
#endif
            // Set here rather than as a <BindableLayout.ItemsLayout> property element in the XAML:
            // on this RC the compiler rejects that form with MAUIX2002.
            BindingContext = ViewModelLocator.AnimeDetails;
            DetailsSheet.Closed += OnDetailsSheetClosed;
            ApplyTabActiveState();
            UpdateHeroMetaLayout();
        }
        catch (Exception)
        {
            throw;
        }
    }

    private void AttachSubscriptions()
    {
        DetachVmSubscriptions();
        if (BindingContext is AnimeDetailsPageViewModel vm)
        {
            _subscribedVm = vm;
            vm.ShowMoreRequested += OnShowMoreRequested;
            vm.PropertyChanged += OnVmPropertyChanged;
            vm.Episodes.CollectionChanged += OnEpisodesSourceChanged;
            vm.Reviews.CollectionChanged += OnReviewsSourceChanged;
            vm.LeftGenres.CollectionChanged += OnDetailsSourceChanged;
            vm.RightGenres.CollectionChanged += OnDetailsSourceChanged;
            vm.Information.CollectionChanged += OnDetailsSourceChanged;
            vm.Stats.CollectionChanged += OnDetailsSourceChanged;
            vm.OPs.CollectionChanged += OnDetailsSourceChanged;
            vm.EDs.CollectionChanged += OnDetailsSourceChanged;
            vm.Recommendations.CollectionChanged += OnRecommendationsSourceChanged;
            vm.RelatedAnime.CollectionChanged += OnRelatedSourceChanged;
            vm.RequestVideoPlayback += ShowVideoOverlay;
        }
#if ANDROID
        if (!_videoHandlerSubscribed)
        {
            _videoHandlerSubscribed = true;
        }
#endif
    }

    private void DetachSubscriptions()
    {
        DetachVmSubscriptions();
#if ANDROID
        if (_videoHandlerSubscribed)
        {
            if (VideoWebView != null)
                VideoWebView.HandlerChanged -= OnVideoWebViewHandlerChanged;
            _videoHandlerSubscribed = false;
        }
#endif
    }

    private void DetachVmSubscriptions()
    {
        if (_subscribedVm == null)
            return;
        _subscribedVm.ShowMoreRequested -= OnShowMoreRequested;
        _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
        _subscribedVm.Episodes.CollectionChanged -= OnEpisodesSourceChanged;
        _subscribedVm.Reviews.CollectionChanged -= OnReviewsSourceChanged;
        _subscribedVm.LeftGenres.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.RightGenres.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Information.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Stats.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.OPs.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.EDs.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Recommendations.CollectionChanged -= OnRecommendationsSourceChanged;
        _subscribedVm.RelatedAnime.CollectionChanged -= OnRelatedSourceChanged;
        _subscribedVm.RequestVideoPlayback -= ShowVideoOverlay;
        _subscribedVm = null;
    }

#if ANDROID
    private void OnVideoWebViewHandlerChanged(object sender, EventArgs e)
    {
        try
        {
            var platformView = VideoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (platformView == null)
                return;
            VideoWebViewHelper.ConfigurePlatformView(platformView);
            VideoWebViewHelper.Resume(platformView);
        }
        catch { }
    }

    private static void SetSystemBars(bool video)
    {
        try
        {
            var window = Platform.CurrentActivity?.Window;
            if (window == null)
                return;
            window.SetStatusBarColor(video
                ? global::Android.Graphics.Color.Black
                : global::Android.Graphics.Color.Transparent);
            window.SetNavigationBarColor(global::Android.Graphics.Color.Black);
        }
        catch { }
    }
#else
    private static void SetSystemBars(bool video) { }
#endif

    /// <summary>
    ///     The overflow menu, as the shared options sheet rather than a native action sheet.
    ///     <para>
    ///     It is the original's nine options in the original's order. The sheet it used to be was three
    ///     of them, and one of those three opened a URL hardcoded to /anime/, which is not a page on
    ///     MAL for a manga. OpenInMalCommand already knows the difference.
    ///     </para>
    /// </summary>
    private void OnShowMoreRequested()
    {
        try
        {
            var vm = Vm;
            if (vm == null)
                return;

            var onList = !vm.AddAnimeVisibility;
            var rows = new List<MALPlus.Controls.OptionsSheetItem>();

            // Every redesign variant reuses C's hero, which already has the trailer button and the
            // share chip in the top-right menu, so the share entry lives here and the trailer is not
            // offered twice.
            if (HeroLayout.Enabled)
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Share", "icon_share",
                    submenu: sheet => OpenShareMenuSubmenu(sheet, vm)));
            }

            rows.Add(new MALPlus.Controls.OptionsSheetItem("Forum board", "icon_forum",
                action: () => OpenForumBoard(vm)));

            if (vm.AnimeMode)
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Promotional videos", "icon_video",
                    submenu: sheet => OpenPromotionalVideosSubmenu(sheet, vm)));

            // Only offered while the entry can actually be rewatching, same as the original.
            if (vm.IsRewatchingButtonVisibility)
            {
                var rewatchLabel = vm.IsRewatching
                    ? (vm.AnimeMode ? "Stop rewatching" : "Stop rereading")
                    : (vm.AnimeMode ? "Start rewatching" : "Start rereading");

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    rewatchLabel, "icon_history",
                    action: () =>
                    {
                        if (!vm.IsRewatching)
                        {
                            DetailsSheet.OpenConfirm(
                                vm.AnimeMode ? "Start rewatching?" : "Start rereading?",
                                vm.AnimeMode
                                    ? "This will set status to Rewatching and reset watched episodes to 0.\n\nDo you want to set your start date to today and clear the finish date?"
                                    : "This will set status to Rereading and reset read chapters to 0.\n\nDo you want to set your start reading date to today and clear the finish reading date?",
                                "Update dates",
                                "Keep original dates",
                                destructive: false,
                                onConfirm: async () =>
                                {
                                    await vm.StartRewatchingAsync(updateDates: true);
                                },
                                onCancel: async () =>
                                {
                                    await vm.StartRewatchingAsync(updateDates: false);
                                });
                        }
                        else
                        {
                            vm.IsRewatching = false;
                            DetailsSheet.Dismiss();
                        }
                    },
                    value: vm.IsRewatching ? "Active" : null));
            }

            if (onList)
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Set rewatch count" : "Set reread count", "icon_episodes",
                    submenu: sheet => OpenRewatchSubmenu(sheet, vm),
                    value: vm.RewatchCount > 0 ? vm.RewatchCount.ToString() : "None"));

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Start date" : "Start reading date", "icon_history",
                    submenu: sheet => OpenStartDateSubmenu(sheet, vm),
                    value: vm.MyStartDate));

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Finish date" : "Finish reading date", "icon_history",
                    submenu: sheet => OpenEndDateSubmenu(sheet, vm),
                    value: vm.MyEndDate));

                // The two fields at the bottom of MAL's own edit form. Only offered while the entry
                // is on the list, because my_list_status does not exist for anything else and both
                // of them are written to it.
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Note", "icon_note",
                    action: () => EditNote(vm)));
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Tags", "icon_tag",
                    action: () => EditTags(vm)));
            }

            rows.Add(new MALPlus.Controls.OptionsSheetItem("Open in browser", "icon_search",
                vm.OpenInMalCommand));

            if (onList)
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Remove from my list", "icon_list",
                    vm.RemoveAnimeCommand, destructive: true));

            DetailsSheet.Open("More", vm.Title, rows);
            MainActivity.ArmMenuBackCallback(() => DetailsSheet.Dismiss());
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnShowMoreRequested failed: " + ex.GetType().Name);
        }
    }










    public class EpisodeRangeItem : INotifyPropertyChanged
    {
        public int StartEpisode { get; set; }
        public int EndEpisode { get; set; }
        public string DisplayText => $"{StartEpisode} - {EndEpisode}";

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(StrokeBrush));
                OnPropertyChanged(nameof(TextColor));
                OnPropertyChanged(nameof(BackgroundColor));
                OnPropertyChanged(nameof(StrokeColor));
            }
        }

        public Brush BackgroundBrush => IsSelected ? new SolidColorBrush(Services.ThemeService.CurrentAccent) : new SolidColorBrush(MALPlus.Controls.TabChipHelper.InactiveBackground);
        public Brush StrokeBrush => IsSelected ? new SolidColorBrush(Services.ThemeService.CurrentAccent) : new SolidColorBrush(MALPlus.Controls.TabChipHelper.InactiveBorder);
        public Color BackgroundColor => IsSelected ? Services.ThemeService.CurrentAccent : MALPlus.Controls.TabChipHelper.InactiveBackground;
        public Color StrokeColor => IsSelected ? Services.ThemeService.CurrentAccent : MALPlus.Controls.TabChipHelper.InactiveBorder;
        public Color TextColor => IsSelected ? Colors.White : MALPlus.Controls.TabChipHelper.InactiveText;

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
