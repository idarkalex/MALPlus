#if DEBUG
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using MALPlus.Views;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.XShared.ViewModels.Main;

namespace MALPlus.Services;

/// <summary>
///     In-app Debug-only E2E smoke runner driven by <c>adb shell am broadcast</c>.
///     Measures navigation + data population timings and emits structured <c>MALPLUS_SMOKE</c> logs.
/// </summary>
public static class DebugSmokeRunner
{
    private const int DefaultTimeoutMs = 15000;
    private const int PollIntervalMs = 80;

    public static void Execute(string cmd, string arg, string seq)
    {
        Console.WriteLine($"MALPLUS smoke execute cmd={cmd} arg={arg} seq={seq}");
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var detail = await ExecuteCoreAsync(cmd ?? string.Empty, arg ?? string.Empty);
                sw.Stop();
                Log($"seq={seq} cmd={cmd} arg={arg} status=OK ms={sw.ElapsedMilliseconds} {detail}".Trim());
            }
            catch (Exception ex)
            {
                sw.Stop();
                Log($"seq={seq} cmd={cmd} arg={arg} status=FAIL ms={sw.ElapsedMilliseconds} error={Sanitize(ex.Message)}");
            }
        });
    }

    private static async Task<string> ExecuteCoreAsync(string cmd, string arg)
    {
        switch (cmd.ToLowerInvariant())
        {
            case "ping":
                return $"page={GetActivePage()?.GetType().Name ?? "null"}";

            case "themeforce":
            {
                var mode = (arg ?? string.Empty).Trim().ToLowerInvariant();
                ThemeVideoResolver.ForceYouTubeFallback = mode != "off";
                VideoWebViewHelper.ForceSearchFailure = mode == "searchfail";
                return $"themeforce={mode} youtube={ThemeVideoResolver.ForceYouTubeFallback} searchfail={VideoWebViewHelper.ForceSearchFailure}";
            }

            case "todaypicks":
            {
                var candidates = new List<DiscoveryItem>();
                candidates.AddRange(await DiscoveryTrendingQuery.GetAsync(25));
                candidates.AddRange(await DiscoveryRandomQuery.GetAsync(false, null, 0, 0, 25));

                var distinct = candidates
                    .Where(c => c != null && c.Id > 0)
                    .GroupBy(c => c.Id)
                    .Select(g => g.First())
                    .ToList();

                var count = int.TryParse(arg, out var parsed) ? parsed : 30;
                var picks = TodayPickCache.Simulate(distinct, count);
                var unique = picks.Select(p => p.Id).Distinct().Count();
                return $"picks={picks.Count} unique={unique} candidates={distinct.Count} ids=[{string.Join(",", picks.Select(p => p.Id))}]";
            }

            case "wait_ready":
            {
                await WaitUntilAsync(() => Shell.Current?.CurrentPage != null, DefaultTimeoutMs, "Shell not ready");
                var page = GetActivePage();
                var count = await WaitForPagePopulatedAsync(page, DefaultTimeoutMs);
                return $"page={page?.GetType().Name ?? "null"} items={count}";
            }

            case "nav_root":
            {
                var route = arg.Trim().ToLowerInvariant();
                if (Shell.Current?.CurrentPage is MainTabsPage tabs)
                {
                    await tabs.NavigateToRouteAsync($"///{route}");
                }
                else
                {
                    // Desktop (Windows) shell: routes are discover/anime/manga/more directly.
                    await Shell.Current.GoToAsync($"///{route}");
                }

                await WaitUntilAsync(() =>
                {
                    var p = GetActivePage();
                    if (route == "more") return p is MorePage;
                    if (route == "discover") return p is DiscoverHomePage;
                    if (p is AnimeListPage lp)
                        return string.Equals(lp.RootRoute, route, StringComparison.OrdinalIgnoreCase);
                    return false;
                }, DefaultTimeoutMs, $"Root '{route}' did not activate");

                var active = GetActivePage();
                var count = await WaitForPagePopulatedAsync(active, DefaultTimeoutMs);
                return $"page={active?.GetType().Name ?? "null"} items={count}";
            }

            case "list_status":
            {
                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                var prevRef = (listPage.BindingContext as AnimeListViewModel)?.DisplayedItems;
                var prevFirstId = (prevRef != null && prevRef.Count > 0) ? prevRef[0]?.Id : -1;

                var query = arg.Contains("=") ? arg : $"status={arg}";
                listPage.ApplyRouteFromShell($"///{listPage.RootRoute}?{query}");
                await Task.Delay(150);
                var count = await WaitForAnimeListPopulatedAsync(listPage, DefaultTimeoutMs, allowEmptyAfterDelay: true);
                var newFirstId = (listPage.BindingContext is AnimeListViewModel vm && vm.DisplayedItems?.Count > 0)
                    ? vm.DisplayedItems[0]?.Id
                    : -1;
                return $"query={query} items={count} changed={prevFirstId != newFirstId}";
            }

            case "open_first":
            {
                if (GetActivePage() is not AnimeListPage listPage || listPage.BindingContext is not AnimeListViewModel listVm)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                await WaitForAnimeListPopulatedAsync(listPage, DefaultTimeoutMs, allowEmptyAfterDelay: false);
                var first = listVm.DisplayedItems?.FirstOrDefault() ?? listVm.AnimeItems?.FirstOrDefault();
                if (first == null)
                    throw new InvalidOperationException("No items in list to open");

                first.NavigateDetails();
                await WaitUntilAsync(() => IsAnimeDetailsPage(Shell.Current?.CurrentPage), DefaultTimeoutMs, "AnimeDetailsPage did not open");
                var detailsPage = Shell.Current.CurrentPage;
                var vm = detailsPage.BindingContext as AnimeDetailsPageViewModel;

                await WaitUntilAsync(
                    () => vm != null && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    "AnimeDetailsPage did not finish loading");

                return $"id={first.Id} title={Sanitize(vm?.Title)}";
            }

            case "open_id":
            {
                if (GetActivePage() is not AnimeListPage listPage || listPage.BindingContext is not AnimeListViewModel listVm)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                var id = int.TryParse(arg, out var parsedId) ? parsedId : 0;
                var item = listVm.DisplayedItems?.FirstOrDefault(i => i.Id == id)
                    ?? listVm.AnimeItems?.FirstOrDefault(i => i.Id == id);
                if (item == null)
                    throw new InvalidOperationException($"Anime id {id} not in list (displayed={listVm.DisplayedItems?.Count}, total={listVm.AnimeItems?.Count})");

                item.NavigateDetails();
                await WaitUntilAsync(() => IsAnimeDetailsPage(Shell.Current?.CurrentPage), DefaultTimeoutMs, "AnimeDetailsPage did not open");
                var vm = Shell.Current.CurrentPage.BindingContext as AnimeDetailsPageViewModel;
                await WaitUntilAsync(
                    () => vm != null && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    "AnimeDetailsPage did not finish loading");
                return $"id={id} title={Sanitize(vm?.Title)}";
            }

            case "theme_set":
            {
                var idx = int.TryParse(arg, out var parsedTheme) ? parsedTheme : 0;
                idx = Math.Clamp(idx, 0, ThemeService.Palettes.Count - 1);
                Settings.AppTheme = idx;
                ThemeService.ApplyTheme();
                await Task.Delay(400);
                return $"theme={idx} name={ThemeService.Palettes[idx].Name}";
            }

            case "theme_next":
            {
                var count = ThemeService.Palettes.Count;
                Settings.AppTheme = (Settings.AppTheme + 1) % count;
                ThemeService.ApplyTheme();
                await Task.Delay(400);
                return $"theme={Settings.AppTheme} of {count}";
            }

            case "nav_push":
            {
                await Shell.Current.GoToAsync(arg);
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is not MainTabsPage, DefaultTimeoutMs, $"Route '{arg}' did not push");
                var page = Shell.Current.CurrentPage;
                var count = await WaitForPagePopulatedAsync(page, DefaultTimeoutMs);
                return $"page={page?.GetType().Name ?? "null"} items={count}";
            }

            case "discover_check":
            {
                var page = GetActivePage();
                var count = await WaitForPagePopulatedAsync(page, 3000);
                return $"page={page?.GetType().Name ?? "null"} items={count}";
            }

            case "discover_report":
            {
                if (GetActivePage() is not DiscoverHomePage discoverPage)
                    throw new InvalidOperationException($"Expected DiscoverHomePage, got {GetActivePage()?.GetType().Name ?? "null"}");
                return discoverPage.GetDiscoveryComponentsReport();
            }

            case "discover_refresh":
            {
                if (GetActivePage() is not DiscoverHomePage discoverPage)
                    throw new InvalidOperationException($"Expected DiscoverHomePage, got {GetActivePage()?.GetType().Name ?? "null"}");
                await discoverPage.TriggerSmokeRefreshAsync();
                return discoverPage.GetDiscoveryComponentsReport();
            }

            case "discover_rollover_sim":
            {
                var simulated = await HomeDiscoveryService.SimulatePersonalizedRolloverForDebugAsync();
                return $"simulated={simulated}";
            }

            case "list_report":
            {
                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");
                var vm = listPage.BindingContext as AnimeListViewModel;
                var displayed = vm?.DisplayedItems?.Count ?? 0;
                var total = vm?.AnimeItems?.Count ?? 0;
                var loading = GetBoolProp(vm, "Loading");
                return $"route={listPage.RootRoute} loading={loading} displayed={displayed} total={total}";
            }

            case "list_loadmore":
            {
                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");
                var vm = listPage.BindingContext as AnimeListViewModel;
                vm?.LoadMoreCommand?.Execute(null);
                await Task.Delay(2500);
                var count = await WaitForAnimeListPopulatedAsync(listPage, 8000, allowEmptyAfterDelay: true);
                return $"items={count} canLoadMore={vm?.CanLoadMore}";
            }

            case "list_scroll":
            {
                // Exercises the real scroll trigger (OnGridScrolled /
                // RemainingItemsThreshold) instead of calling LoadMore
                // directly: scrolls the inner CollectionView to its last
                // item and reports the count afterwards.
                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");
                var grid = listPage.FindByName<MALPlus.Controls.AnimePosterGrid>("AnimeGrid");
                if (grid?.Inner?.ItemsSource is System.Collections.ICollection coll && coll.Count > 0)
                {
                    grid.Inner.ScrollTo(coll.Count - 1, position: ScrollToPosition.End, animate: false);
                    await Task.Delay(600);
                }
                await Task.Delay(3000);
                var vm = listPage.BindingContext as AnimeListViewModel;
                return $"items={vm?.AnimeItems?.Count} displayed={vm?.DisplayedItems?.Count} canLoadMore={vm?.CanLoadMore} lastMapped={grid?.LastVisibleMappedItemIndex}";
            }

            case "open_trailer":
            {
                var page = GetActivePage();
                var m = page?.GetType().GetMethod("OnTrailerClicked",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (m == null)
                    throw new InvalidOperationException($"OnTrailerClicked not found on {page?.GetType().Name ?? "null"}");
                m.Invoke(page, new object[] { null, EventArgs.Empty });
                await Task.Delay(3000);
                return $"page={page.GetType().Name}";
            }

            case "open_more":
            {
                var page = GetActivePage();
                var m = page?.GetType().GetMethod("OnShowMoreRequested",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (m == null)
                    throw new InvalidOperationException($"OnShowMoreRequested not found on {page?.GetType().Name ?? "null"}");
                m.Invoke(page, null);
                await Task.Delay(1200);
                return $"page={page.GetType().Name}";
            }

            case "top_range":
            {
                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                listPage.ApplyRouteFromShell($"///{listPage.RootRoute}?range={arg}");
                await Task.Delay(150);
                var count = await WaitForAnimeListPopulatedAsync(listPage, DefaultTimeoutMs, allowEmptyAfterDelay: true);
                return $"range={arg} items={count}";
            }

            case "details_scroll":
            {
                if (!IsAnimeDetailsPage(GetActivePage()))
                    throw new InvalidOperationException($"Expected AnimeDetailsPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                var scroll = GetActivePage().FindByName<ScrollView>("PageScroll")
                    ?? GetActivePage().GetVisualTreeDescendants().OfType<ScrollView>().FirstOrDefault();
                if (scroll == null)
                    throw new InvalidOperationException("PageScroll not found");
                await scroll.ScrollToAsync(0, 600, false);
                await Task.Delay(500);
                return $"scrollY={scroll.ScrollY:0}";
            }

            case "details_tab":
            {
                if (!IsAnimeDetailsPage(GetActivePage()) ||
                    GetActivePage().BindingContext is not AnimeDetailsPageViewModel detailsVm)
                    throw new InvalidOperationException($"Expected AnimeDetailsPage, got {GetActivePage()?.GetType().Name ?? "null"}");

                var tab = int.TryParse(arg, out var parsedTab) ? parsedTab : 0;
                detailsVm.DetailsPivotSelectedIndex = tab;
                await Task.Delay(900);
                return $"tab={detailsVm.DetailsPivotSelectedIndex} page={GetActivePage().GetType().Name}";
            }

            case "search_query":
            {
                await Shell.Current.GoToAsync($"search?query={Uri.EscapeDataString(arg)}");
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is SearchPage, DefaultTimeoutMs, "SearchPage did not open");
                var page = (SearchPage)Shell.Current.CurrentPage;
                await Task.Delay(500);
                try
                {
                    await WaitUntilAsync(() => GetFirstCollectionCount(page.EverywhereVm) > 0, 8000, "Search results did not populate");
                }
                catch (TimeoutException)
                {
                    // Empty results are a valid answer for some queries; the command itself worked.
                }
                return $"query={Sanitize(arg)} items={GetFirstCollectionCount(page.EverywhereVm)}";
            }

            case "calendar_mode":
            {
                var modeArg = (arg ?? "mine").Trim().ToLowerInvariant();
                if (modeArg == "current")
                    modeArg = Settings.CalendarShowAllAiring ? "global" : "mine";
                if (modeArg != "mine" && modeArg != "global")
                    throw new ArgumentException($"Unknown calendar mode '{arg}' (expected mine/global/current)");
                var allAiring = modeArg == "global";

                var wasOpen = GetActivePage() is CalendarPage;
                CalendarPage calPage;
                if (wasOpen)
                {
                    calPage = (CalendarPage)GetActivePage();
                }
                else
                {
                    await Shell.Current.GoToAsync($"calendar?mode={modeArg}");
                    await WaitUntilAsync(() => Shell.Current?.CurrentPage is CalendarPage, DefaultTimeoutMs, "CalendarPage did not open");
                    calPage = (CalendarPage)Shell.Current.CurrentPage;
                }

                if (calPage.BindingContext is not CalendarPageViewModel vm)
                    throw new InvalidOperationException("CalendarPage has no CalendarPageViewModel");

                if (wasOpen)
                {
                    // Same entry point as the Broadcast/My Schedule chip on the page.
                    var setMode = calPage.GetType().GetMethod("SetCalendarMode", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (setMode == null)
                        throw new InvalidOperationException("CalendarPage.SetCalendarMode not found");
                    setMode.Invoke(calPage, new object[] { allAiring });
                }

                var snap = await WaitForCalendarReadyAsync(calPage, vm, allAiring, 60000);
                if (allAiring && snap.Total == 0)
                    throw new InvalidOperationException($"Global calendar built empty (days={snap.Days} summary={snap.Summary} error={Sanitize(snap.Error)})");
                return $"mode={modeArg} allAiring={allAiring} days={snap.Days} total={snap.Total} summary={snap.Summary} pivot={snap.Pivot} header={Sanitize(snap.Header)} pivotItems={snap.PivotItems} error={Sanitize(snap.Error)}";
            }

            case "calendar_day":
            {
                if (GetActivePage() is not CalendarPage calPage)
                    throw new InvalidOperationException($"Expected CalendarPage, got {GetActivePage()?.GetType().Name ?? "null"}");
                if (calPage.BindingContext is not CalendarPageViewModel vm)
                    throw new InvalidOperationException("CalendarPage has no CalendarPageViewModel");
                if (vm.CalendarData == null || vm.CalendarData.Count == 0)
                    throw new InvalidOperationException("Calendar has no day pages to switch to");

                var dayArg = (arg ?? string.Empty).Trim().ToLowerInvariant();
                int idx;
                if (dayArg == "summary")
                    idx = vm.CalendarData.Count - 1;
                else if (dayArg == "next")
                    idx = (vm.CalendarPivotIndex + 1) % vm.CalendarData.Count;
                else if (int.TryParse(dayArg, out var parsedIdx))
                    idx = parsedIdx;
                else
                    throw new ArgumentException($"Unknown calendar day '{arg}' (expected index/summary/next)");

                if (idx < 0 || idx >= vm.CalendarData.Count)
                    throw new ArgumentOutOfRangeException(nameof(arg), $"Day index {idx} out of range 0..{vm.CalendarData.Count - 1}");

                var from = vm.CalendarPivotIndex;
                vm.CalendarPivotIndex = idx;
                await WaitUntilAsync(() => CalendarDayGridSynced(calPage, vm), 8000, $"DayGrid did not sync to day index {idx}");
                await Task.Delay(250);
                var header = vm.CalendarData[idx].Header ?? string.Empty;
                var items = vm.CalendarData[idx].Items?.Count ?? 0;
                return $"allAiring={vm.CalendarBuiltForAllAiring} from={from} to={idx} header={Sanitize(header)} items={items} synced=true";
            }

            case "ytsearch":
            {
                // Underscores stand in for spaces: --es args lose grouping through adb shell.
                var query = (arg ?? string.Empty).Replace('_', ' ').Trim();
                if (string.IsNullOrWhiteSpace(query))
                    throw new ArgumentException("ytsearch needs a query (underscores for spaces)");

                var prevForce = VideoWebViewHelper.ForceSearchFailure;
                VideoWebViewHelper.ForceSearchFailure = false;
                string videoId;
                try
                {
                    videoId = await VideoWebViewHelper.SearchYouTubeVideoId(query);
                }
                finally
                {
                    VideoWebViewHelper.ForceSearchFailure = prevForce;
                }

                if (string.IsNullOrEmpty(videoId))
                    throw new InvalidOperationException($"No video id found for query '{Sanitize(query)}'");
                return $"query={Sanitize(query)} videoId={videoId}";
            }

            case "zoom":
            {
                var mode = (arg ?? string.Empty).Trim().ToLowerInvariant();
                if (mode == "up")
                    MALPlus.Controls.AnimePosterGrid.AdjustPosterZoom(1.15);
                else if (mode == "down")
                    MALPlus.Controls.AnimePosterGrid.AdjustPosterZoom(1d / 1.15d);
                else if (mode == "reset")
                    MALPlus.Controls.AnimePosterGrid.ResetPosterZoom();
                else if (mode.StartsWith("set:", StringComparison.Ordinal))
                    Settings.PosterGridZoom = double.Parse(mode.Substring(4), System.Globalization.CultureInfo.InvariantCulture);
                else
                    return $"zoom={Settings.PosterGridZoom:0.00}";
                // Debounced application lands ~120ms later; give it room.
                await Task.Delay(600);
                return $"zoom={Settings.PosterGridZoom:0.00}";
            }

            case "pop_check":
            {
                var stack = Shell.Current?.Navigation?.NavigationStack;
                var depth = stack?.Count ?? 0;
                var atRoot = Shell.Current?.CurrentPage is MainTabsPage;
                var active = GetActivePage();
                return $"atRoot={atRoot} page={active?.GetType().Name ?? "null"} stackDepth={depth}";
            }

            default:
                throw new ArgumentException($"Unknown smoke command '{cmd}'");
        }
    }

    // Windows routes animedetails to DesktopAnimeDetailsPage; accept both.
    private static bool IsAnimeDetailsPage(Page page) =>
        page != null && page.GetType().Name.Contains("AnimeDetailsPage");

    private static Page GetActivePage()
    {
        var current = Shell.Current?.CurrentPage;
        if (current is MainTabsPage tabs && tabs.ActivePage != null)
            return tabs.ActivePage;
        return current;
    }

    private static async Task<int> WaitForPagePopulatedAsync(Page page, int timeoutMs)
    {
        if (page == null)
            return 0;

        if (page is AnimeListPage listPage)
            return await WaitForAnimeListPopulatedAsync(listPage, timeoutMs, allowEmptyAfterDelay: false);

        if (page is MorePage)
            return 1;

        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            var bc = page.BindingContext;
            if (bc != null)
            {
                var loading = GetBoolProp(bc, "Loading") || GetBoolProp(bc, "LoadingGlobal") || GetBoolProp(bc, "IsBusy") || GetBoolProp(bc, "IsLoading");
                var count = GetFirstCollectionCount(bc);
                if (!loading && (count > 0 || Environment.TickCount64 > deadline - timeoutMs + 1200))
                    return count;
            }
            else if (Environment.TickCount64 > deadline - timeoutMs + 500)
            {
                return 1;
            }
            await Task.Delay(PollIntervalMs);
        }

        return GetFirstCollectionCount(page.BindingContext);
    }

    private static async Task<int> WaitForAnimeListPopulatedAsync(AnimeListPage listPage, int timeoutMs, bool allowEmptyAfterDelay)
    {
        var vm = listPage.BindingContext as AnimeListViewModel;
        var start = Environment.TickCount64;
        var deadline = start + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            var count = vm?.DisplayedItems?.Count ?? vm?.AnimeItems?.Count ?? 0;
            var loading = GetBoolProp(vm, "Loading");
            if (!loading && count > 0)
                return count;
            if (allowEmptyAfterDelay && !loading && Environment.TickCount64 - start > 1500)
                return count;
            await Task.Delay(PollIntervalMs);
        }

        var finalCount = vm?.DisplayedItems?.Count ?? vm?.AnimeItems?.Count ?? 0;
        if (finalCount == 0 && !allowEmptyAfterDelay)
            throw new TimeoutException("AnimeListPage remained empty");
        return finalCount;
    }

    private sealed class CalendarSnapshot
    {
        public bool Building;
        public bool Visible;
        public bool BuiltForExpected;
        public bool KeyMatches;
        public bool Synced;
        public int Days;
        public int Total;
        public int Summary;
        public int Pivot;
        public int PivotItems;
        public string Header = string.Empty;
        public string Error = string.Empty;
    }

    private static CalendarSnapshot SnapshotCalendar(CalendarPage page, CalendarPageViewModel vm, bool expectedAllAiring)
    {
        var snap = new CalendarSnapshot
        {
            Building = vm.CalendarBuildingVisibility,
            Visible = vm.CalendarVisibility,
            BuiltForExpected = vm.CalendarBuiltForAllAiring == expectedAllAiring,
            Error = vm.BuildError ?? string.Empty,
            Days = vm.CalendarData?.Count ?? 0
        };
        try
        {
            snap.KeyMatches = string.Equals(vm.CalendarBuiltKey, CalendarPageViewModel.CurrentSettingsKey(), StringComparison.Ordinal);
        }
        catch
        {
            snap.KeyMatches = false;
        }

        if (vm.CalendarData != null)
        {
            foreach (var p in vm.CalendarData)
            {
                if (p is CalendarSummaryPivotPage)
                    snap.Summary = p.Items?.Count ?? 0;
                else
                    snap.Total += p.Items?.Count ?? 0;
            }
        }

        if (snap.Days > 0)
        {
            var idx = vm.CalendarPivotIndex;
            if (idx < 0 || idx >= snap.Days)
                idx = 0;
            snap.Pivot = idx;
            snap.Header = vm.CalendarData[idx].Header ?? string.Empty;
            snap.PivotItems = vm.CalendarData[idx].Items?.Count ?? 0;
        }

        snap.Synced = CalendarDayGridSynced(page, vm);
        return snap;
    }

    private static bool CalendarDayGridSynced(CalendarPage page, CalendarPageViewModel vm)
    {
        try
        {
            if (page == null || vm?.CalendarData == null || vm.CalendarData.Count == 0)
                return false;
            var idx = vm.CalendarPivotIndex;
            if (idx < 0 || idx >= vm.CalendarData.Count)
                return false;
            var field = page.GetType().GetField("DayGrid", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            var grid = field?.GetValue(page);
            if (grid == null)
                return false;
            var source = grid.GetType().GetProperty("ItemsSource")?.GetValue(grid);
            return ReferenceEquals(source, vm.CalendarData[idx].Items);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<CalendarSnapshot> WaitForCalendarReadyAsync(CalendarPage page, CalendarPageViewModel vm, bool expectedAllAiring, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        long errorSince = -1;
        while (true)
        {
            var snap = SnapshotCalendar(page, vm, expectedAllAiring);
            var ready = !snap.Building && snap.Visible && snap.BuiltForExpected && snap.KeyMatches && snap.Days > 0 && snap.Synced;
            if (ready)
            {
                if (!string.IsNullOrWhiteSpace(snap.Error))
                    throw new InvalidOperationException($"Calendar build error: {Sanitize(snap.Error)} days={snap.Days} total={snap.Total}");
                return snap;
            }

            if (!snap.Building && !string.IsNullOrWhiteSpace(snap.Error))
            {
                if (errorSince < 0)
                    errorSince = Environment.TickCount64;
                else if (Environment.TickCount64 - errorSince > 1500)
                    throw new InvalidOperationException($"Calendar build error: {Sanitize(snap.Error)} days={snap.Days} total={snap.Total} synced={snap.Synced}");
            }
            else
            {
                errorSince = -1;
            }

            if (Environment.TickCount64 >= deadline)
                throw new TimeoutException($"Calendar ({(expectedAllAiring ? "global" : "mine")}) not ready building={snap.Building} visible={snap.Visible} builtForExpected={snap.BuiltForExpected} keyMatch={snap.KeyMatches} days={snap.Days} total={snap.Total} synced={snap.Synced} pivot={snap.Pivot} error={Sanitize(snap.Error)}");

            await Task.Delay(PollIntervalMs);
        }
    }

    private static bool GetBoolProp(object obj, string name)
    {
        if (obj == null) return false;
        var prop = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (prop?.PropertyType == typeof(bool))
            return (bool)(prop.GetValue(obj) ?? false);
        return false;
    }

    private static int GetFirstCollectionCount(object obj)
    {
        if (obj == null) return 0;
        var max = 0;
        foreach (var prop in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0) continue;
            if (typeof(ICollection).IsAssignableFrom(prop.PropertyType))
            {
                if (prop.GetValue(obj) is ICollection col && col.Count > max)
                    max = col.Count;
            }
        }
        return max;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs, string timeoutMessage)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return;
            await Task.Delay(PollIntervalMs);
        }
        throw new TimeoutException(timeoutMessage);
    }

    private static string Sanitize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return text.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'').Trim();
    }

    private static void Log(string message)
    {
#if ANDROID
        Android.Util.Log.Info("MALPLUS_SMOKE", message);
#else
        Console.WriteLine($"[MALPLUS_SMOKE] {message}");
        // Desktop has no console/logging pipe attached in normal launches;
        // mirror into the app log so file-driven runs are verifiable.
        AppLog.Info("Smoke", $"MALPLUS_SMOKE {message}");
#endif
    }
}
#endif
