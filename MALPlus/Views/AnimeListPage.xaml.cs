using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(Mode), "mode")]
    [QueryProperty(nameof(Status), "status")]
    [QueryProperty(nameof(Type), "type")]
    [QueryProperty(nameof(Menu), "menu")]
    [QueryProperty(nameof(Reset), "reset")]
    [QueryProperty(nameof(RouteSeason), "season")]
    [QueryProperty(nameof(RouteYear), "year")]
    [QueryProperty(nameof(SourceUser), "user")]
public partial class AnimeListPage : ContentPage, ITabSwipeHost
{
    private string _rootRoute;
    internal BottomNavBar HostBottomNav { get; set; }
    internal Func<string> HostLocationProvider { get; set; }
    internal View HostedContent { get; set; }
    private BottomNavBar EffectiveBottomNav => HostBottomNav ?? BottomNav;

    internal void HandleHostAppearing() => OnAppearing();

    internal void HandleHostDisappearing() => OnDisappearing();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (HostedContent != null && !ReferenceEquals(HostedContent.BindingContext, BindingContext))
            HostedContent.BindingContext = BindingContext;
    }

    internal string RootRoute
    {
        get => _rootRoute;
        set
        {
            if (string.Equals(_rootRoute, value, StringComparison.OrdinalIgnoreCase))
                return;

            if (Vm != null)
                Vm.PreviewLibraryChanged -= OnPreviewLibraryChanged;

            _rootRoute = value;
            if (string.Equals(value, "manga", StringComparison.OrdinalIgnoreCase))
            {
                BindingContext = ViewModelLocator.MangaList;
                Vm.WorkMode = AnimeListWorkModes.Manga;
            }
            else if (string.Equals(value, "anime", StringComparison.OrdinalIgnoreCase))
            {
                BindingContext = ViewModelLocator.AnimeList;
                Vm.WorkMode = AnimeListWorkModes.Anime;
            }
            if (HostedContent != null)
                HostedContent.BindingContext = BindingContext;

            if (Vm != null)
            {
                Vm.DimensionsProvider = new MauiDimensionsProvider();
                Vm.PreviewLibraryChanged += OnPreviewLibraryChanged;
            }

            _watchedFirstItems = false;
            WatchFirstItems();
        }
    }

    internal void PreloadRootData()
    {
        if (string.IsNullOrEmpty(RootRoute) || _applied || HasPendingRootRouteFor(RootRoute))
            return;
        var isManga = string.Equals(RootRoute, "manga", StringComparison.OrdinalIgnoreCase);
        var mode = isManga ? (int)AnimeListWorkModes.Manga : (int)AnimeListWorkModes.Anime;
        var route = $"///{RootRoute}?mode={mode}&status=0";
        _lastShellRoute = route;
        ApplyRoute(route);
    }

    /// <summary>
    ///     Runs the poster grid's layout pass while the slot is still hidden, so the
    ///     span/template are already applied when the tab is first opened instead of
    ///     everything landing on that first visible frame.
    /// </summary>
    internal void WarmGridLayoutForPreload()
    {
        try { AnimeGrid?.InvalidateLayout(); }
        catch { }
    }

    /// <summary>
    ///     Puts keyboard focus back on the poster grid's platform view. A zoom
    ///     relayout rebuilds the row elements, which can strand focus on a
    ///     detached element — after that, routed key events (including the
    ///     next Ctrl+Plus/Minus) never reach the desktop input handler.
    /// </summary>
    public void RefocusPosterGrid()
    {
#if WINDOWS
        try { AnimeGrid?.FocusPlatformView(); }
        catch { }
#endif
    }
    public string SourceUser { get; set; }
    private string _appliedUser;

    private static string _pendingRootRoute;
    private static DateTime _pendingRootRouteAt;
    private string _rootResetSuppressedFor;
    private DateTime _rootResetSuppressedAt;

    private static bool HasPendingRootRouteFor(string rootRoute)
    {
        var pending = _pendingRootRoute;
        if (string.IsNullOrEmpty(pending) || string.IsNullOrEmpty(rootRoute))
            return false;
        if ((DateTime.UtcNow - _pendingRootRouteAt).TotalSeconds > 5)
            return false;
        return RouteTargetsRoot(pending, rootRoute);
    }

    internal static void SetPendingRootRoute(string route)
    {
        if (string.IsNullOrEmpty(route) || !route.Contains('?'))
            return;
        _pendingRootRoute = route;
        _pendingRootRouteAt = DateTime.UtcNow;
    }

    internal static void ClearPendingRootRoute(string route)
    {
        if (string.IsNullOrEmpty(route) ||
            string.Equals(_pendingRootRoute, route, StringComparison.Ordinal))
            _pendingRootRoute = null;
    }

    private static bool TryTakePendingRootRoute(string rootRoute, out string route)
    {
        route = null;
        var pending = _pendingRootRoute;
        if (string.IsNullOrEmpty(pending) || string.IsNullOrEmpty(rootRoute))
            return false;
        if ((DateTime.UtcNow - _pendingRootRouteAt).TotalSeconds > 5)
        {
            _pendingRootRoute = null;
            return false;
        }
        if (!RouteTargetsRoot(pending, rootRoute))
            return false;

        route = pending;
        _pendingRootRoute = null;
        return true;
    }

    private static bool RouteTargetsRoot(string route, string rootRoute)
    {
        var path = route.Split(new[] { '?' }, 2)[0];
        var segments = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 1 &&
               string.Equals(segments[0], rootRoute, StringComparison.OrdinalIgnoreCase);
    }

    private bool _applied;
    private int _appliedMode = -1;
    private int _appliedStatus = -1;
    private string _appliedType;
    private int _lastMode = -1;
    private int _lastStatus = -1;

    internal int CurrentWorkMode => _lastMode >= 0 ? _lastMode : (int)(Vm?.WorkMode ?? AnimeListWorkModes.Anime);
    private bool _navConnected;
    private long _appliedSettingsRevision;
    private double _lastAppearingGridWidth = -1d;
    /// <summary>
    ///     Set when this page pushes a details page, and consumed by the very next ApplyRoute.
    /// </summary>
    /// <remarks>
    ///     It means "this is the way back from a details page", which is the only navigation that has to
    ///     reopen the panel that was on screen rather than resolve afresh. Cleared by ApplyRoute itself,
    ///     so it can never outlive the navigation that set it.
    /// </remarks>
    private bool _returningFromDetails;
    private TopAnimeType _topType = TopAnimeType.General;
    private MangaTopType _mangaTopType = MangaTopType.All;
    private MangaAdaptedType _adaptedType = MangaAdaptedType.AiringNow;
    private int _rangeIndex = DefaultRangeIndex;

    /// <summary>
    ///     Which content tier the panel was last built under.
    /// </summary>
    /// <remarks>
    ///     Compared against the setting on every load so a change of setting can tell the difference
    ///     between "the reader reopened the panel" and "the panel is showing a different list now
    ///     because what the app is allowed to show changed underneath it". Only the second one resets
    ///     the scroll position.
    /// </remarks>
    private string _appliedContentTag = ContentFilter.CacheTag;
    private AnimeGenreSearch? _genreFilter;
    private AnimeStudios? _studioFilter;

    private const int DefaultStatusIndex = 0;
    private const int MaxStatusIndex = 5;

    /// <summary>
    ///     The band of MAL's ranking an unfiltered top list opens on, and the count of them.
    /// </summary>
    /// <remarks>
    ///     Taken from the query rather than written here, because the band size and the count are
    ///     decided by what the source will actually serve: two hundred and fifty ranks is five pages of
    ///     fifty, which is the biggest page it answers to.
    /// </remarks>
    private const int DefaultRangeIndex = 0;

    public string Mode { get; set; }
    public string Status { get; set; }
    public string Type { get; set; }
    public string Menu { get; set; }
    public string Reset { get; set; }

    /// <summary>
    ///     Seasonal only, and written by the Shell route rather than set from anywhere in the page.
    ///     Coming back from an anime re-enters through a route that names the season it wants;
    ///     arriving from the More menu names none, which is what lands on the current season.
    ///     Named RouteSeason rather than Season so it cannot shadow the Season enum used all over
    ///     this class.
    /// </summary>
    public string RouteSeason { get; set; }
    public string RouteYear { get; set; }

    private AnimeListViewModel Vm => (AnimeListViewModel)BindingContext;

    private bool _liveLibrary;
    private bool _liveBound;
    private IReadOnlyList<AnimeItemViewModel> _previewList;
    private int _previewVersion = -1;
    private bool _previewManga;
    private SortOptions? _customSortOption;
    private bool? _customSortDescending;

    private static bool IsModeForRoot(AnimeListWorkModes mode, string rootRoute)
    {
        if (string.IsNullOrEmpty(rootRoute))
            return true;
        var isManga = string.Equals(rootRoute, "manga", StringComparison.OrdinalIgnoreCase);
        if (isManga)
        {
            return mode == AnimeListWorkModes.Manga ||
                   mode == AnimeListWorkModes.TopManga ||
                   mode == AnimeListWorkModes.MangaAdapted;
        }
        else
        {
            return mode == AnimeListWorkModes.Anime ||
                   mode == AnimeListWorkModes.TopAnime ||
                   mode == AnimeListWorkModes.SeasonalAnime ||
                   mode == AnimeListWorkModes.AnimeByGenre ||
                   mode == AnimeListWorkModes.AnimeByStudio;
        }
    }

    /// <summary>
    ///     Which of the two root list pages is the one that owns the shared view model. Both pages
    ///     bind the same singleton, so a page that is not live must not paint the shared collection:
    ///     it would show the other tab's list (dragging Anime towards Manga showed anime on both).
    ///     A page that is not live paints its own mode's library instead, which is what the drag is
    ///     previewing and what a bare root switch leaves on screen.
    /// </summary>
    internal void SetLiveLibrary(bool live)
    {
        if (!string.IsNullOrEmpty(RootRoute))
        {
            _liveLibrary = true;
            TryBindLive();
            return;
        }

        if (live)
        {
            if (_liveLibrary && _liveBound)
                return;
            _liveLibrary = true;
            TryBindLive();
            return;
        }

        var wasLive = _liveLibrary || _liveBound;
        _liveLibrary = false;
        _liveBound = false;
        if (string.IsNullOrEmpty(RootRoute))
            return;

        var manga = string.Equals(RootRoute, "manga", StringComparison.OrdinalIgnoreCase);
        // Only skip ApplyPreview if we were ALREADY non-live and the preview is still up-to-date.
        // If we were live, our grid was bound to DisplayedItems, so we MUST unbind and apply our preview!
        if (!wasLive && _previewList != null && _previewManga == manga && _previewVersion == Vm?.LibraryVersion)
            return;

        ApplyPreview(manga);
    }

    /// <summary>
    ///     Takes over the shared collection, but only once it actually holds this page's mode. Until
    ///     then the preview stays on screen: binding the old rows and swapping them a moment later
    ///     was the grid repainting itself from scratch at the end of every swipe.
    /// </summary>
    private void TryBindLive()
    {
        if (Vm == null)
            return;

        if (HostedContent != null && !HostedContent.IsVisible)
            return;

        if (!IsModeForRoot(Vm.DisplayedMode, RootRoute))
            return;

        if (_liveBound && AnimeGrid.ItemsSource == Vm.DisplayedItems)
            return;

        _liveBound = true;
        _liveLibrary = true;
        Vm.EnsureDisplayedSynced();
        AnimeGrid.RemoveBinding(AnimePosterGrid.ItemsSourceProperty);
        AnimeGrid.SetBinding(AnimePosterGrid.ItemsSourceProperty,
            nameof(AnimeListViewModel.DisplayedItems));
#if DEBUG
        RecordSmokeEvent($"bindLive({Vm.DisplayedItems?.Count ?? 0})");
#endif
    }

    private void ApplyPreview(bool manga)
    {
        _liveBound = false;
        if (HostedContent != null && !HostedContent.IsVisible)
            return;
        var preview = Vm?.GetLibraryPreview(manga);
#if DEBUG
        RecordSmokeEvent($"preview({preview?.Count ?? 0})");
#endif
        _previewList = preview;
        _previewManga = manga;
        _previewVersion = Vm?.LibraryVersion ?? -1;
        AnimeGrid.RemoveBinding(AnimePosterGrid.ItemsSourceProperty);
        AnimeGrid.ItemsSource = preview;
        _lastMode = manga ? (int)AnimeListWorkModes.Manga : (int)AnimeListWorkModes.Anime;
        _lastStatus = DefaultStatusIndex;
        UpdateContextBars();
        if (preview == null || preview.Count == 0)
            Vm?.EnsurePreviewLibraryLoaded(manga);
    }

    private void OnPreviewLibraryChanged()
    {
        if (_liveLibrary || string.IsNullOrEmpty(RootRoute))
            return;

        ApplyPreview(string.Equals(RootRoute, "manga", StringComparison.OrdinalIgnoreCase));
    }

    // Tabs in display order; the value is the StatusSelectorSelectedIndex the shared VM expects:
    // 0=Watching, 1=Completed, 2=OnHold, 3=Dropped, 4=PlanToWatch, 5=All.
    private static readonly (string Label, int StatusSelectorIndex)[] AnimeStatusTabs = new[]
    {
        ("All", 5),
        ("Watching", 0),
        ("Completed", 1),
        ("On Hold", 2),
        ("Dropped", 3),
        ("Planned", 4),
    };

    private static readonly (string Label, int StatusSelectorIndex)[] MangaStatusTabs = new[]
    {
        ("All", 5),
        ("Reading", 0),
        ("Completed", 1),
        ("On Hold", 2),
        ("Dropped", 3),
        ("Planned", 4),
    };


    public AnimeListPage()
    {
        InitializeComponent();
        lock (_activeListPages)
        {
            _activeListPages.Add(new WeakReference<AnimeListPage>(this));
        }
        BindingContext = ViewModelLocator.AnimeList;
        // A panel dismissed by a tap leaves the back callback armed, and the next Back press would
        // then be eaten by a panel that is no longer on screen.
        PosterSheet.Closed += OnPosterSheetClosed;
        Vm.PreviewLibraryChanged += OnPreviewLibraryChanged;
        // MAUI's CollectionView virtualizes rendering, so we load the ENTIRE user list
        // into AnimeItems (negative dimensions => GetGridItemsToLoad returns int.MaxValue).
        // Otherwise UpdatePageSetup only ever exposes ~27 items and never drains the rest.
            Vm.DimensionsProvider = new MauiDimensionsProvider();
            WireInfiniteScroll();
            WatchFirstItems();
#if WINDOWS
            _panelFilterOpen = true;
            WireDesktopInspector();
#endif
        }

    private bool _watchedFirstItems;
    private System.ComponentModel.INotifyPropertyChanged _watchedVm;
    private System.ComponentModel.PropertyChangedEventHandler _watchedVmHandler;

    // The moment the grid has something in it is the moment the user stops looking at
    // an empty screen, so that is the one startup number worth having.
    private void WatchFirstItems()
    {
        if (_watchedFirstItems)
            return;

        if (_watchedVm != null && _watchedVmHandler != null)
        {
            _watchedVm.PropertyChanged -= _watchedVmHandler;
            _watchedVm = null;
            _watchedVmHandler = null;
        }

        if (Vm is not System.ComponentModel.INotifyPropertyChanged vm)
            return;

        _watchedFirstItems = true;
        _watchedVm = vm;
        _watchedVmHandler = (_, e) =>
        {
            if (e.PropertyName == nameof(AnimeListViewModel.DisplayedMode) ||
                e.PropertyName == nameof(AnimeListViewModel.DisplayedItems) ||
                e.PropertyName == null)
            {
                TryBindLive();
            }

            if (e.PropertyName != nameof(AnimeListViewModel.AnimeItems) &&
                e.PropertyName != nameof(AnimeListViewModel.Loading) &&
                e.PropertyName != null)
                return;

            var hasItems = (Vm?.AnimeItems?.Count ?? 0) > 0;
            var finishedEmpty = Vm != null && !Vm.Loading && Vm.AnimeItems != null;
            if (!hasItems && !finishedEmpty)
                return;

            // Only the active primary tab should release the startup splash.
            if (HostedContent == null || HostedContent.IsVisible)
            {
                StartupTrace.Mark("first-items-visible");
                StartupTrace.LogSummary();
                InitializationRoutines.MarkPrimaryTabReady();
            }
#if DEBUG
            RecordSmokeEvent($"firstItems({Vm?.AnimeItems?.Count ?? 0})");
#endif
        };
        _watchedVm.PropertyChanged += _watchedVmHandler;
    }

    protected override void OnAppearing()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { OnAppearingCore(); }
        finally
        {
            if (sw.ElapsedMilliseconds > 120)
                MALPlus.Services.AppLog.Warn("Perf", $"animelist-appearing sync={sw.ElapsedMilliseconds}ms root={RootRoute}");
        }
    }

    private void OnTopInsetChanged()
    {
        MainThread.BeginInvokeOnMainThread(ApplyTopSafeArea);
    }

    private void ApplyTopSafeArea()
    {
        if (PageRootGrid == null)
            return;
        var top = MALPlus.Services.WindowInsetsHelper.TopInsetDp();
        var padding = PageRootGrid.Padding;
        if (Math.Abs(padding.Top - top) > 0.1)
            PageRootGrid.Padding = new Thickness(padding.Left, top, padding.Right, padding.Bottom);
    }

    private void OnAppearingCore()
    {
        base.OnAppearing();
        // Top safe area is applied manually (see ApplyTopSafeArea): MAUI's own
        // Container pass lands a frame after this list is re-attached on a tab
        // switch, which showed as the whole page jumping up under the status bar.
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged += OnTopInsetChanged;
        ApplyTopSafeArea();
        AnimeGrid?.SetInteractionEnabled(true);
        if (QuickInspector != null)
            QuickInspector.InputTransparent = false;
        CloseStatusDropdown();
#if ANDROID
        SetupChildScrollCallback();
#endif
        if (!_navConnected && EffectiveBottomNav != null)
        {
            EffectiveBottomNav.SectionActivated += OnSectionActivated;
            EffectiveBottomNav.SectionChanging += OnSectionChanging;
            _navConnected = true;
        }

        // Only force a grid layout pass when something it depends on really
        // changed (first show, settings revision, or width). Reappearing
        // with the same width/settings previously paid a full applylayout
        // (measured up to ~550ms with an empty intermediate source) during
        // Shell navigation, freezing the previous page on screen.
        var settingsChangedForLayout = _appliedSettingsRevision != SettingsViewModelBase.SettingsRevision;
        var gridWidthNow = AnimeGrid?.Width ?? 0d;
        if (AnimeGrid != null &&
            (_lastAppearingGridWidth < 0 || settingsChangedForLayout ||
             Math.Abs(gridWidthNow - _lastAppearingGridWidth) > 1d))
        {
            _lastAppearingGridWidth = gridWidthNow;
            AnimeGrid.InvalidateLayout();
        }

        if (_liveLibrary && !_liveBound)
            TryBindLive();

        if (_appliedSettingsRevision != SettingsViewModelBase.SettingsRevision)
        {
            _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
            _previewList = null;
            _previewVersion = -1;
            _rootResetSuppressedFor = null;
            if (SettingsViewModelBase.ResetDataOnNextAppearance)
            {
                _applied = false;
                _appliedMode = -1;
                _appliedStatus = -1;
                _lastMode = -1;
                _lastStatus = -1;
            }
            else
            {
                // Settings changed: update sort mode and re-sort current view
                if (Settings.IndividualSortPerList && (_lastMode == (int)AnimeListWorkModes.Anime || _lastMode == (int)AnimeListWorkModes.Manga))
                {
                    var isManga = _lastMode == (int)AnimeListWorkModes.Manga;
                    var status = AnimeListViewModel.StatusFromIndex(_lastStatus);
                    if (Settings.TryGetPerListSort(isManga, status, out var opt, out var desc))
                    {
                        _customSortOption = opt;
                        _customSortDescending = desc;
                        if (Vm != null)
                        {
                            Vm.SortOption = opt;
                            Vm.SortDescending = desc;
                        }
                    }
                    else
                    {
                        _customSortOption = null;
                        _customSortDescending = null;
                        Vm?.SetSortOrder(null);
                    }
                }
                else
                {
                    _customSortOption = null;
                    _customSortDescending = null;
                    Vm?.SetSortOrder(null);
                }
                Vm?.RefreshList();
                SetLiveLibrary(true);
                TryBindLive();
            }
        }

        if (string.IsNullOrEmpty(RootRoute))
        {
            SetLiveLibrary(true);
            ApplyRoute(null);
            return;
        }

        var location = HostLocationProvider?.Invoke() ?? Shell.Current?.CurrentState?.Location?.OriginalString;
        if (_returningFromDetails)
        {
            ApplyRoute(null);
            return;
        }

        if (IsRootLocation(location, out var hasQuery))
        {
            if (hasQuery)
                ApplyRouteFromShell(location);
            else
                ApplyRootLocation(location);
            return;
        }

        if (string.IsNullOrEmpty(location))
            ApplyRoute(null);
    }





    private sealed class MauiDimensionsProvider : MALPlus.XShared.ViewModels.Interfaces.IDimensionsProvider
    {
        public double ActualWidth => DeviceDisplay.MainDisplayInfo.Width / DeviceDisplay.MainDisplayInfo.Density;
        public double ActualHeight => DeviceDisplay.MainDisplayInfo.Height / DeviceDisplay.MainDisplayInfo.Density;
    }
}
