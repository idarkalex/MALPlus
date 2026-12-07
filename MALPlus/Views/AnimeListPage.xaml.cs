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
            TryBindLive();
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

    // The moment the grid has something in it is the moment the user stops looking at
    // an empty screen, so that is the one startup number worth having.
    private void WatchFirstItems()
    {
        if (_watchedFirstItems || Vm is not System.ComponentModel.INotifyPropertyChanged vm)
            return;

        _watchedFirstItems = true;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AnimeListViewModel.DisplayedMode) ||
                e.PropertyName == nameof(AnimeListViewModel.DisplayedItems) ||
                e.PropertyName == null)
            {
                TryBindLive();
            }

            if (e.PropertyName != nameof(AnimeListViewModel.AnimeItems) && e.PropertyName != null)
                return;

            if ((Vm.AnimeItems?.Count ?? 0) <= 0)
                return;

            StartupTrace.Mark("first-items-visible");
            StartupTrace.LogSummary();
            InitializationRoutines.MarkPrimaryTabReady();
#if DEBUG
            RecordSmokeEvent($"firstItems({Vm.AnimeItems?.Count ?? 0})");
#endif
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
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

        AnimeGrid?.InvalidateLayout();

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


    private void OnRefreshButtonClicked(object sender, EventArgs e)
    {
        try
        {
            if (Vm != null)
                Vm.Loading = true;
            OnRefreshing(this, EventArgs.Empty);
        }
        catch { }
    }

    private async void OnRefreshing(object sender, EventArgs e)
    {
        try
        {
            if (Vm == null)
            {
                ListRefresh.IsRefreshing = false;
                return;
            }

            // Always arm refresh when user manually initiates a pull-to-refresh

            // Make sure this page is marked live and connected
            SetLiveLibrary(true);
            _liveBound = false;
            TryBindLive();

            var loadMore = _grid?.RemainingItemsThresholdReachedCommand;
            if (_grid != null)
                _grid.RemainingItemsThresholdReachedCommand = null;
            try
            {
                await Vm.RefreshListAsync();
            }
            finally
            {
                if (_grid != null && loadMore != null)
                    _grid.RemainingItemsThresholdReachedCommand = loadMore;
                else if (_grid != null)
                    _grid.RemainingItemsThresholdReachedCommand = Vm?.LoadMoreCommand;
            }

            TryBindLive();
            if ((Vm.DisplayedItems?.Count ?? 0) == 0 && (Vm.AnimeItems?.Count ?? 0) > 0)
            {
                Vm.PanelFilter = "";
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS refresh failed: " + ex.Message);
        }
        finally
        {
            // Both flags, not just the view one. Loading is only cleared by UpdatePageSetup, and
            // a list that already had items never goes through the empty branch that used to
            // lower it as a backstop.
            try
            {
                ListRefresh.IsRefreshing = false;
                if (Vm != null)
                    Vm.Loading = false;
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimeList", "MALPLUS refresh cleanup failed: " + ex.Message);
            }
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CloseStatusDropdown();
        CloseQuickInspector();
        CloseTrailerOverlay();
        PosterSheet?.Dismiss();
        // The panel's back callback is armed for as long as the reader is ON the list. Without
        // releasing it here it kept answering while a details page was in front, and back from a
        // details page was spent leaving the subpanel instead of coming back to it: the press ran
        // GoToMainPageAsync, which lands on the main list, so Seasonal (or Top anime, Top manga,
        // Adapted, a genre or studio panel) reopened as the plain library instead of itself.
        // OnAppearing runs ApplyRoute, which re-arms it, so the panel still leaves for the main page
        // on its own back press.
        DisarmPanelBack();
        // MAUI re-applies query attributes on re-navigation but never clears a [QueryProperty] that the
        // new route omits, which would leak the previous work mode into this page. Dropped here rather
        // than only inside ApplyRoute, because the shell re-applies them as the section comes back into
        // view: leaving them set meant the next visit to the Anime tab inherited the mode of the last
        // one, so opening a Seasonal panel and then tapping Anime reopened it filtered by the season
        // instead of showing the library.
        Mode = null;
        Status = null;
        Type = null;
        Menu = null;
        Reset = null;
        _rootResetSuppressedFor = null;
        if (string.IsNullOrEmpty(RootRoute))
        {
            _applied = false;
            SetLiveLibrary(false);
        }
        RestoreTabAfterFilterPush();
        if (_navConnected && EffectiveBottomNav != null)
        {
            EffectiveBottomNav.SectionActivated -= OnSectionActivated;
            EffectiveBottomNav.SectionChanging -= OnSectionChanging;
            _navConnected = false;
        }

        var modalOpen = Shell.Current?.Navigation?.ModalStack?.Count > 0;
        if (!_returningFromDetails && !modalOpen)
        {
            ClosePanelFilter();
        }
    }


    /// <summary>
    ///     Infinite scroll is a list-level feature, so it is wired on the grid's inner collection
    ///     instead of being re-declared as XAML on every poster grid in the app.
    /// </summary>
    private void WireInfiniteScroll()
    {
#if WINDOWS
        if (ListRefresh?.Parent is Grid hostGrid && ListRefresh.Content is View gridContent)
        {
            ListRefresh.Content = null;
            var idx = hostGrid.Children.IndexOf(ListRefresh);
            hostGrid.Children.Remove(ListRefresh);
            Grid.SetRow(gridContent, 2);
            if (idx >= 0 && idx <= hostGrid.Children.Count)
                hostGrid.Children.Insert(idx, gridContent);
            else
                hostGrid.Children.Add(gridContent);
        }
#endif
        _grid = AnimeGrid.Inner;
        _grid.SelectionMode = SelectionMode.None;
        _grid.RemainingItemsThreshold = 4;
        _grid.RemainingItemsThresholdReachedCommand = Vm?.LoadMoreCommand;
        // The threshold command alone is not enough. On a CollectionView that is live-repopulated
        // while the user is sitting at the bottom, RemainingItemsThresholdReached fires once for the
        // whole session and never re-arms, so LoadMore ran a single time and the list stopped at
        // whatever had been fetched by then (observed: three pages, with the counter stuck at
        // queued=0 page=1). Listening to the scroll putsthe trigger back where the scroll is.
        _grid.Scrolled += OnGridScrolled;
        AnimeGrid.ItemTapped += OnGridItemTapped;
        AnimeGrid.ItemLongPressed += OnGridItemLongPressed;
#if ANDROID
        SetupChildScrollCallback();
#endif
    }

#if ANDROID
    private void SetupChildScrollCallback()
    {
        try
        {
            if (ListRefresh?.Handler?.PlatformView is AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout srl &&
                AnimeGrid?.Inner?.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
            {
                srl.SetOnChildScrollUpCallback(new ChildScrollUpCallback(rv));
            }
        }
        catch { }
    }

    private sealed class ChildScrollUpCallback : Java.Lang.Object, AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout.IOnChildScrollUpCallback
    {
        private readonly AndroidX.RecyclerView.Widget.RecyclerView _rv;
        public ChildScrollUpCallback(AndroidX.RecyclerView.Widget.RecyclerView rv) => _rv = rv;
        public bool CanChildScrollUp(AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout parent, Android.Views.View child)
            => _rv != null && _rv.CanScrollVertically(-1);
    }
#endif

    /// <summary>
    ///     Asks for the next page while there is still something to look at.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The margin used to be six rows, which is roughly one screen, so the request only went out
    ///     once the user was already standing on the last row. By then the wait was in full view: the
    ///     page could not be had until it had its turn behind a 300 ms gate and a round trip, and the
    ///     list sat there while it happened. That is the "it loads twenty five at a time and sometimes
    ///     stops" report.
    ///     </para>
    ///     <para>
    ///     Three screens instead. The fetch now runs under the scroll rather than in front of it, so
    ///     by the time the user reaches the end there is already another page waiting to be drawn.
    ///     The gate inside <c>LoadMore</c> is what keeps this from running away: a fetch already in
    ///     flight ignores the command until it lands, so however many scroll events arrive the list
    ///     only ever has one request outstanding.
    ///     </para>
    /// </remarks>
    private void OnGridScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        try
        {
            if (e.LastVisibleItemIndex < 0 || Vm == null)
                return;
            var items = Vm.DisplayedItems;
            if (items == null)
                return;
            var lastItemIndex = AnimeGrid?.MapVisibleIndexToItemIndex(e.LastVisibleItemIndex) ?? e.LastVisibleItemIndex;
            if (items.Count - lastItemIndex - 1 <= 18 && Vm.CanLoadMore)
                Vm.LoadMoreCommand?.Execute(null);
        }
        catch
        {
            // never let a scroll glitch break the grid
        }
    }

    private CollectionView _grid;

    private bool IsCurrentModeManga()
    {
        var wm = (AnimeListWorkModes)_lastMode;
        return wm == AnimeListWorkModes.Manga ||
               wm == AnimeListWorkModes.TopManga ||
               wm == AnimeListWorkModes.MangaAdapted;
    }

    internal void CloseQuickInspector()
    {
#if WINDOWS
        QuickInspector?.CollapseDrawer();
        if (QuickInspectorCol != null && QuickInspectorCol.Width.Value != 0)
            QuickInspectorCol.Width = new GridLength(0);
#endif
    }

    internal bool CloseQuickInspectorIfOpen()
    {
#if WINDOWS
        if (QuickInspector != null && QuickInspector.IsVisible)
        {
            CloseQuickInspector();
            return true;
        }
#endif
        return false;
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (direction == 0)
            return false;
        if (_lastMode != (int)AnimeListWorkModes.Anime && _lastMode != (int)AnimeListWorkModes.Manga)
            return false;
        if ((StatusDropdownOverlay?.IsVisible ?? false) || (PosterSheet?.IsVisible ?? false))
            return false;

        var order = new[] { 0, 1, 2, 3, 4, 5 };
        var pos = Array.IndexOf(order, _lastStatus);
        if (pos < 0)
            pos = 0;
        var next = pos + (direction > 0 ? 1 : -1);
        if (next < 0 || next >= order.Length)
            return false;

        OnStatusTabClicked(order[next]);
        return true;
    }

    private WebView _trailerWebView;
    private VideoOverlayController _player;

    private VideoOverlayController EnsureTrailerPlayer()
    {
        _player ??= new VideoOverlayController(
            () => _trailerWebView ??= CreateTrailerWebView(),
            TrailerOverlay, TrailerOverlayControls,
            onWebViewClosed: wv =>
            {
                TrailerOverlay.Remove(wv);
                wv.Handler?.DisconnectHandler();
                if (_trailerWebView == wv)
                    _trailerWebView = null;
            });
        return _player;
    }

    private WebView CreateTrailerWebView()
    {
        var webView = new WebView
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Black
        };
        Grid.SetRow(webView, 1);
#if WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(webView);
#endif
        TrailerOverlay.Add(webView);
        return webView;
    }

    private void ShowTrailerOverlay(string url)
    {
        if (TrailerOverlay == null || string.IsNullOrWhiteSpace(url))
            return;
        var player = EnsureTrailerPlayer();
        player.Attach();
        player.Play(url);
    }

    internal bool CloseTrailerOverlayIfOpen() =>
        _player != null && TrailerOverlay?.IsVisible == true && _player.HandleBack();

    private void CloseTrailerOverlay() => _player?.Stop();

    private void OnCloseTrailerOverlayTapped(object sender, TappedEventArgs e) => _player?.Close();

    private void WireDesktopInspector()
    {
        if (QuickInspector == null)
            return;

        QuickInspector.OpenDetailsRequested += async (_, vm) => await NavigateToDetailsAsync(vm);
        QuickInspector.ShareRequested += (_, vm) =>
        {
            var rows = BuildPosterShareRows(PosterSheet, vm, IsCurrentModeManga());
            PosterSheet.OpenCompact(rows);
        };
        QuickInspector.MoreOptionsRequested += (_, vm) => OnGridItemLongPressed(this, vm);
        QuickInspector.TrailerRequested += (_, url) => ShowTrailerOverlay(url);
        QuickInspector.ClosedRequested += (_, _) => CloseQuickInspector();
    }

    private void RebuildDesktopStatusPills(bool manga)
    {
        if (DesktopStatusPills == null)
            return;

        DesktopStatusPills.Children.Clear();
        // Put the active watching/reading flow first, then Completed, On Hold, Dropped, Planned, All.
        var order = new[] { 0, 1, 2, 3, 4, 5 };
        var tabs = manga ? MangaStatusTabs : AnimeStatusTabs;
        foreach (var statusIndex in order)
        {
            var tab = tabs.FirstOrDefault(t => t.StatusSelectorIndex == statusIndex);
            var label = string.IsNullOrEmpty(tab.Label) ? "Watching" : tab.Label;
            var active = _lastStatus == statusIndex;
            var captured = statusIndex;

            var pill = new Border
            {
                StrokeThickness = active ? 0 : 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(8) },
                Padding = new Thickness(11, 0),
                HeightRequest = 30,
                VerticalOptions = LayoutOptions.Center,
                Content = new Label
                {
                    Text = label,
                    FontFamily = "InterSemiBold",
                    FontSize = 12,
                    TextColor = active
                        ? Colors.White
                        : (Application.Current?.Resources["TabChipInactiveText"] as Color ?? Color.FromArgb("#8FA8C0")),
                    VerticalOptions = LayoutOptions.Center
                }
            };
            pill.SetDynamicResource(Border.BackgroundColorProperty, active ? "EmAccent" : "TabChipInactiveBg");
            pill.SetDynamicResource(Border.StrokeProperty, "EmBorderBrush");
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => OnStatusTabClicked(captured);
            pill.GestureRecognizers.Add(tap);
            DesktopStatusPills.Children.Add(pill);
        }
    }

    private async void OnGridItemTapped(object sender, object item)
    {
        if (_navigatingToDetails || item is not AnimeItemViewModel viewModel)
            return;

#if WINDOWS
        if (QuickInspector != null &&
            (!QuickInspector.IsVisible || QuickInspector.CurrentItem?.Id != viewModel.Id))
        {
            QuickInspector.ShowItem(viewModel, IsCurrentModeManga());
            return;
        }
#endif
        await NavigateToDetailsAsync(viewModel);
    }

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is AnimeItemViewModel item)
            {
                AnimeGrid.Inner.SelectedItem = null;
                await NavigateToDetailsAsync(item);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS selection nav failed: " + ex.Message);
        }
    }

    private async Task NavigateToDetailsAsync(AnimeItemViewModel item)
    {
        if (_navigatingToDetails)
            return;
        _navigatingToDetails = true;
        try
        {
            var wm = (AnimeListWorkModes)_lastMode;
            var manga = wm == AnimeListWorkModes.Manga || wm == AnimeListWorkModes.TopManga || wm == AnimeListWorkModes.MangaAdapted;
            var titleQs = Uri.EscapeDataString(item.Title ?? string.Empty);
            var source = wm == AnimeListWorkModes.Manga
                ? PageIndex.PageMangaList
                : PageIndex.PageAnimeList;
            var detailsArgs = new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, item,
                BuildArgs(_lastMode, _lastStatus))
            {
                Source = source,
                AnimeMode = !manga
            };
            var route = manga
                ? $"animedetails?id={item.Id}&title={titleQs}&manga=true"
                : $"animedetails?id={item.Id}&title={titleQs}";

            // Declared rather than inferred. Coming back from this page is the one navigation that has
            // to reopen the panel it left, and it cannot be worked out afterwards: MAUI re-applies the
            // [QueryProperty] values when the shell pops, so by the time this page appears its Mode
            // holds whatever the shell last had, which for a panel opened off More is the plain
            // library's own value rather than the panel's. The log showed mode=1 going out and mode=0
            // coming back with _appliedMode still sitting on 1, so the fallback never got a look in.
            _returningFromDetails = true;
            _detailsReturnMode = _lastMode;
            _detailsReturnManga = manga;
            _detailsReturnStatus = _lastStatus >= 0 ? _lastStatus : _appliedStatus;

            _panelBackArmed = false;
            MainActivity.DisarmMenuBackCallback();
            AnimeGrid?.SetInteractionEnabled(false);
            if (QuickInspector != null)
                QuickInspector.InputTransparent = true;

            if (!await MauiDetailsNavigationHandoff.NavigateAsync(route, detailsArgs))
            {
                AnimeGrid?.SetInteractionEnabled(true);
                if (QuickInspector != null)
                    QuickInspector.InputTransparent = false;
            }
        }
        catch (Exception ex)
        {
            AnimeGrid?.SetInteractionEnabled(true);
            if (QuickInspector != null)
                QuickInspector.InputTransparent = false;
            AppLog.Warn("AnimeList", "MALPLUS selection nav failed: " + ex.Message);
        }
        finally
        {
            _navigatingToDetails = false;
        }
    }

    private int _detailsReturnMode = -1;
    private bool _detailsReturnManga;
    private int _detailsReturnStatus = -1;

    /// <summary>
    ///     The way back from a details page this list opened: straight to this list, in the state it was
    ///     showing.
    /// </summary>
    private void ReturnFromDetailsAsync()
    {
        MainActivity.DisarmMenuBackCallback();
        _detailsReturnMode = -1;
        _detailsReturnManga = false;
        _detailsReturnStatus = -1;
        _ = MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                var nav = Shell.Current?.Navigation;
                if (nav != null && nav.NavigationStack != null && nav.NavigationStack.Count > 1)
                {
                    await nav.PopAsync();
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimeList", "MALPLUS return from details failed: " + ex.GetType().Name);
            }
        });
    }

    private sealed class MauiDimensionsProvider : MALPlus.XShared.ViewModels.Interfaces.IDimensionsProvider
    {
        public double ActualWidth => DeviceDisplay.MainDisplayInfo.Width / DeviceDisplay.MainDisplayInfo.Density;
        public double ActualHeight => DeviceDisplay.MainDisplayInfo.Height / DeviceDisplay.MainDisplayInfo.Density;
    }
}
