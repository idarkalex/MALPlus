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

public partial class AnimeListPage
{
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
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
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
            if (!_returningFromDetails)
            {
                _player?.Dispose();
                _player = null;
            }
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
        AnimeGrid.NativeScrolled += OnNativeGridScrolled;
        AnimeGrid.ItemTapped += OnGridItemTapped;
        AnimeGrid.ItemLongPressed += OnGridItemLongPressed;
#if ANDROID
        ListRefresh.HandlerChanged += OnRefreshOrGridHandlerChanged;
        _grid.HandlerChanged += OnRefreshOrGridHandlerChanged;
        SetupChildScrollCallback();
#endif
    }

#if ANDROID
    private void OnRefreshOrGridHandlerChanged(object sender, EventArgs e)
        => SetupChildScrollCallback();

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
    private long _lastScrollLogTick;

    private void OnNativeGridScrolled(int firstVisible, int lastVisible)
    {
        MALPlus.Services.UiWatchdog.Phase("list-scroll");
        CheckLoadMore(lastVisible);
    }

    private void OnGridScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        MALPlus.Services.UiWatchdog.Phase("list-scroll");
        var lastItemIndex = e.LastVisibleItemIndex >= 0
            ? (AnimeGrid?.MapVisibleIndexToItemIndex(e.LastVisibleItemIndex) ?? e.LastVisibleItemIndex)
            : (AnimeGrid?.LastVisibleMappedItemIndex ?? -1);
        CheckLoadMore(lastItemIndex, e.LastVisibleItemIndex);
    }

    private void CheckLoadMore(int lastItemIndex, int rawLast = -1)
    {
        try
        {
            if (Vm == null || lastItemIndex < 0)
                return;
            var items = Vm.DisplayedItems;
            if (items == null)
                return;
            var remaining = items.Count - lastItemIndex - 1;
            var now = Environment.TickCount64;
            if (now - _lastScrollLogTick > 1000)
            {
                _lastScrollLogTick = now;
                MALPlus.Services.AppLog.Info("AnimeList", $"scroll-gate count={items.Count} last={lastItemIndex} remaining={remaining} canLoadMore={Vm.CanLoadMore} rawLast={rawLast} mode={Vm.WorkMode}");
            }
            var threshold = (AnimeGrid?.DetailedListEnabled == true && Settings.PosterListLayoutMode >= 1) ? 12 : 36;
            if (remaining <= threshold && (Vm.CanLoadMore || Vm.HasQueuedItems))
                Vm.LoadMoreCommand?.Execute(null);
        }
        catch
        {
            // never let a scroll glitch break the grid
        }
    }

    private CollectionView _grid;
}
