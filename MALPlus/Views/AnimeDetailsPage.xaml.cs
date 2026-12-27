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
    // Id a reroll is about to load: distinguishes the intentional new MalId
    // from the stale route id Shell reapplies after a modal pops.
    private int _pendingRandomId;
    private bool IsRandomMode => string.Equals(RandomMode, "true", StringComparison.OrdinalIgnoreCase);


    private AnimeDetailsPageViewModel Vm => BindingContext as AnimeDetailsPageViewModel;

    public AnimeDetailsPage()
    {
        try
        {
            InitializeComponent();
            AttachPullToRefresh();
            _player = new VideoOverlayController(EnsureVideoWebView, VideoOverlay, OverlayControls, FallbackNotice,
                onWebViewClosed: wv =>
                {
                    if (_videoWebView != null)
                    {
#if ANDROID
                        _videoWebView.HandlerChanged -= OnVideoWebViewHandlerChanged;
#endif
                        VideoOverlay.Remove(_videoWebView);
                        _videoWebView.Handler?.DisconnectHandler();
                        _videoWebView = null;
                    }
                });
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
            if (HeroCompactTitle != null)
                HeroCompactTitle.SizeChanged += OnCompactHeroContentSizeChanged;
            if (HeroCompactChips != null)
                HeroCompactChips.SizeChanged += OnCompactHeroContentSizeChanged;
            if (HeroCompactBottom != null)
                HeroCompactBottom.SizeChanged += OnCompactHeroContentSizeChanged;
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
            if (_videoWebView != null)
                _videoWebView.HandlerChanged -= OnVideoWebViewHandlerChanged;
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

            if (vm.AnimeMode && TryResolveNextAirUtc(vm.Id, out var nextAirUtc))
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Add to calendar", "icon_calendar",
                    action: () => _ = ExportAnimeToCalendarAsync(vm, nextAirUtc)));
            }

            if (ResourceLocator.PinTileService?.IsSupported == true)
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Pin to home screen", "icon_go",
                    action: () => _ = PinAnimeShortcutAsync(vm)));
            }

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

    private static bool TryResolveNextAirUtc(int malId, out DateTime airUtc)
    {
        var airing = ResourceLocator.AiringInfoProvider;
        if (airing.TryGetDeclaredNextAirDate(malId, out airUtc))
            return true;
        if (airing.TryGetNextAirDate(malId, DateTime.Today, out var localDate))
        {
            airUtc = DateTime.SpecifyKind(localDate, DateTimeKind.Local).ToUniversalTime();
            return true;
        }
        airUtc = default;
        return false;
    }

    private async Task ExportAnimeToCalendarAsync(AnimeDetailsPageViewModel vm, DateTime startUtc)
    {
        try
        {
            DetailsSheet.Dismiss();
            var exporter = ResourceLocator.CalendarExportProvider;
            if (exporter == null) return;

            ResourceLocator.AiringInfoProvider.TryGetCurrentEpisode(vm.Id, out var ep, startUtc.ToLocalTime());
            var epLabel = ep > 0 ? $" (Ep {ep})" : string.Empty;
            await exporter.ExportToCalendarAsync(new MALPlus.Adapters.CalendarExportEvent
            {
                MalId = vm.Id,
                Title = $"{vm.Title}{epLabel}",
                Description = $"MAL+ broadcast schedule for {vm.Title}",
                StartUtc = startUtc,
                EndUtc = startUtc.AddMinutes(25),
                IsWeekly = true
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "ExportAnimeToCalendarAsync failed: " + ex.Message);
        }
    }

    private async Task PinAnimeShortcutAsync(AnimeDetailsPageViewModel vm)
    {
        try
        {
            DetailsSheet.Dismiss();
            var pin = ResourceLocator.PinTileService;
            if (pin == null) return;
            await pin.PinAnimeAsync(vm.Id, vm.Title, vm.DetailImage, !vm.AnimeMode);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "PinAnimeShortcutAsync failed: " + ex.Message);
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

        private Color _cachedAccentColor;
        private SolidColorBrush _cachedAccentBrush;
        private static readonly SolidColorBrush InactiveBgBrush = new(MALPlus.Controls.TabChipHelper.InactiveBackground);
        private static readonly SolidColorBrush InactiveBorderBrush = new(MALPlus.Controls.TabChipHelper.InactiveBorder);

        private SolidColorBrush AccentBrush
        {
            get
            {
                var current = Services.ThemeService.CurrentAccent;
                if (_cachedAccentBrush == null || _cachedAccentColor != current)
                {
                    _cachedAccentColor = current;
                    _cachedAccentBrush = new SolidColorBrush(current);
                }
                return _cachedAccentBrush;
            }
        }

        public Brush BackgroundBrush => IsSelected ? AccentBrush : InactiveBgBrush;
        public Brush StrokeBrush => IsSelected ? AccentBrush : InactiveBorderBrush;
        public Color BackgroundColor => IsSelected ? Services.ThemeService.CurrentAccent : MALPlus.Controls.TabChipHelper.InactiveBackground;
        public Color StrokeColor => IsSelected ? Services.ThemeService.CurrentAccent : MALPlus.Controls.TabChipHelper.InactiveBorder;
        public Color TextColor => IsSelected ? Colors.White : MALPlus.Controls.TabChipHelper.InactiveText;

        /// <summary>
        ///     Re-raises the brush/color properties after a theme change: they
        ///     read the current accent live, but nothing notified the bound
        ///     chips, so the selected range pill kept the previous palette.
        /// </summary>
        public void NotifyThemeChanged()
        {
            OnPropertyChanged(nameof(BackgroundBrush));
            OnPropertyChanged(nameof(StrokeBrush));
            OnPropertyChanged(nameof(BackgroundColor));
            OnPropertyChanged(nameof(StrokeColor));
            OnPropertyChanged(nameof(TextColor));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
