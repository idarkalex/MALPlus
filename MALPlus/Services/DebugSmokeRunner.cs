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
    private static (int ListMode, bool TitleBelow, int SpacingDp, int GridCols, double Zoom, int Hero)? _savedLayout;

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
                // Dismiss any startup sheet (e.g. What's New) covering MainTabsPage.
                if (Shell.Current?.CurrentPage is OptionsSheetPage)
                {
                    await Shell.Current.GoToAsync("..");
                    await Task.Delay(250);
                }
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

                var query = arg.Contains("=") ? arg.Replace(',', ';') : $"status={arg}";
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
                    () => vm != null && vm.Id == first.Id && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    "AnimeDetailsPage did not finish loading");
                await Task.Delay(350);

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
                    () => vm != null && vm.Id == id && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    "AnimeDetailsPage did not finish loading");
                await Task.Delay(350);
                return $"id={id} title={Sanitize(vm?.Title)}";
            }

            case "open_details":
            {
                int id = 5114;
                string title = "Fullmetal Alchemist: Brotherhood";
                bool isAnime = true;
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    foreach (var pair in arg.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = pair.Split('=', 2);
                        if (kv.Length != 2) continue;
                        var k = kv[0].Trim().ToLowerInvariant();
                        var v = kv[1].Trim();
                        if (k == "id" && int.TryParse(v, out var pid)) id = pid;
                        else if (k == "title") title = v.Replace('_', ' ');
                        else if (k == "anime" && bool.TryParse(v, out var pa)) isAnime = pa;
                    }
                }

                ViewModelLocator.GeneralMain.Navigate(
                    MALPlus.Models.Enums.PageIndex.PageAnimeDetails,
                    new MALPlus.XShared.NavArgs.AnimeDetailsPageNavigationArgs(id, title, null, null) { AnimeMode = isAnime });
                await WaitUntilAsync(() => IsAnimeDetailsPage(Shell.Current?.CurrentPage), DefaultTimeoutMs, "AnimeDetailsPage did not open");
                var vm = Shell.Current.CurrentPage.BindingContext as AnimeDetailsPageViewModel;
                await WaitUntilAsync(
                    () => vm != null && vm.Id == id && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    $"Details id={id} did not finish loading");
                await Task.Delay(400);
                return $"id={id} anime={isAnime} title={Sanitize(vm?.Title)}";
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
#if ANDROID
                if (grid?.Inner?.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv &&
                    rv.GetAdapter() is { ItemCount: > 0 } nativeAdapter)
                {
                    rv.ScrollToPosition(nativeAdapter.ItemCount - 1);
                    await Task.Delay(600);
                }
                else
#endif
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
                // Let the tab-change handler kick off async loading before checking flags.
                await Task.Delay(250);

                var loadingProp = tab switch
                {
                    1 => nameof(AnimeDetailsPageViewModel.LoadingEpisodes),
                    2 => nameof(AnimeDetailsPageViewModel.LoadingVideosVisibility),
                    3 => nameof(AnimeDetailsPageViewModel.LoadingReviews),
                    4 => nameof(AnimeDetailsPageViewModel.LoadingRecommendations),
                    5 => nameof(AnimeDetailsPageViewModel.LoadingRelated),
                    6 or 7 => nameof(AnimeDetailsPageViewModel.LoadingCharactersVisibility),
                    _ => null
                };

                var loadedProp = tab switch
                {
                    1 => nameof(AnimeDetailsPageViewModel.EpisodesLoaded),
                    3 => nameof(AnimeDetailsPageViewModel.ReviewsLoaded),
                    4 => nameof(AnimeDetailsPageViewModel.RecommendationsLoaded),
                    6 or 7 => nameof(AnimeDetailsPageViewModel.CharactersLoaded),
                    _ => null
                };

                if (!string.IsNullOrEmpty(loadingProp) || !string.IsNullOrEmpty(loadedProp))
                {
                    await WaitUntilAsync(() =>
                    {
                        if (!string.IsNullOrEmpty(loadingProp) && GetBoolProp(detailsVm, loadingProp))
                            return false;
                        if (!string.IsNullOrEmpty(loadedProp) && !GetBoolProp(detailsVm, loadedProp))
                            return false;
                        return true;
                    }, 15000, $"Tab {tab} ({loadedProp ?? loadingProp}) did not finish loading");
                }

                await Task.Delay(350);
                int count = tab switch
                {
                    1 => detailsVm.Episodes?.Count ?? 0,
                    2 => detailsVm.OpEdThemes?.Count ?? 0,
                    3 => detailsVm.Reviews?.Count ?? 0,
                    4 => detailsVm.Recommendations?.Count ?? 0,
                    5 => detailsVm.RelatedAnime?.Count ?? 0,
                    6 => (detailsVm.AnimeMode ? detailsVm.AnimeStaffData?.AnimeCharacterPairs?.Count : detailsVm.MangaCharacterData?.Count) ?? 0,
                    7 => detailsVm.AnimeStaffData?.AnimeStaff?.Count ?? 0,
                    _ => 0
                };
                return $"tab={detailsVm.DetailsPivotSelectedIndex} count={count} page={GetActivePage().GetType().Name}";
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

            case "clone_items":
            {
                if (GetActivePage() is not AnimeListPage listPage || listPage.BindingContext is not AnimeListViewModel listVm)
                    throw new InvalidOperationException($"Expected AnimeListPage, got {GetActivePage()?.GetType().Name ?? "null"}");
                var target = int.TryParse(arg, out var n) ? Math.Clamp(n, 50, 2000) : 1000;
                var grid = listPage.FindByName<MALPlus.Controls.AnimePosterGrid>("AnimeGrid");
                var src = listVm.DisplayedItems.ToList();
                if (src.Count == 0)
                    throw new InvalidOperationException("No source items to clone");
                var extra = new List<AnimeItemViewModel>(Math.Max(0, target - src.Count));
                int idx = 0;
                while (src.Count + extra.Count < target)
                {
                    extra.Add(src[idx % src.Count]);
                    idx++;
                }
                if (extra.Count > 0)
                    listVm.DisplayedItems.AppendRange(extra);
                if (grid != null)
                {
                    grid.DetailedListEnabled = true;
                    grid.QuickStepEnabled = true;
                }
                await Task.Delay(500);
                return $"items={listVm.DisplayedItems.Count} detailedEnabled={grid?.DetailedListEnabled} quickStep={grid?.QuickStepEnabled}";
            }

            case "scroll_trace":
            {
#if ANDROID
                var mode = (arg ?? string.Empty).Trim().ToLowerInvariant();
                if (mode == "stop")
                {
                    StopScrollTrace();
                    return "stopped=true";
                }
                if (mode == "report")
                {
                    return BuildScrollTraceReport();
                }

                if (GetActivePage() is DiscoverHomePage discoverPage)
                {
                    var mainScroll = discoverPage.FindByName<ScrollView>("MainScroll");
                    if (mainScroll?.Handler?.PlatformView is not Android.Views.View scrollPv)
                        throw new InvalidOperationException("MainScroll not ready");
                    StartDiscoverScrollTrace(scrollPv, mainScroll);
                    return BuildScrollTraceReport();
                }

                if (GetActivePage() is not AnimeListPage listPage)
                    throw new InvalidOperationException($"Expected AnimeListPage or DiscoverHomePage, got {GetActivePage()?.GetType().Name ?? "null"}");
                var grid = listPage.FindByName<MALPlus.Controls.AnimePosterGrid>("AnimeGrid");
                if (grid?.Inner?.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView rv)
                    throw new InvalidOperationException("RecyclerView not ready");
                StartScrollTrace(rv, grid);
                return BuildScrollTraceReport();
#else
                return "unsupported=true";
#endif
            }

            case "pop_check":
            {
                var stack = Shell.Current?.Navigation?.NavigationStack;
                var depth = stack?.Count ?? 0;
                var atRoot = Shell.Current?.CurrentPage is MainTabsPage;
                var active = GetActivePage();
                return $"atRoot={atRoot} page={active?.GetType().Name ?? "null"} stackDepth={depth}";
            }

            case "session_check":
            {
                return $"auth={Credentials.Authenticated} user={Sanitize(Credentials.UserName)} defaultTab={Settings.DefaultMenuTab}";
            }

            case "layout_snapshot":
            {
                _savedLayout = (
                    Settings.PosterListLayoutMode,
                    Settings.PosterTitleBelow,
                    Settings.PosterGridSpacingDp,
                    Settings.GridColumns,
                    Settings.PosterGridZoom,
                    Settings.HeroLayout);
                return $"saved listMode={Settings.PosterListLayoutMode} titleBelow={Settings.PosterTitleBelow} spacing={Settings.PosterGridSpacingDp} cols={Settings.GridColumns} zoom={Settings.PosterGridZoom:0.00} hero={Settings.HeroLayout}";
            }

            case "layout_restore":
            {
                if (_savedLayout.HasValue)
                {
                    var s = _savedLayout.Value;
                    Settings.PosterListLayoutMode = s.ListMode;
                    Settings.PosterTitleBelow = s.TitleBelow;
                    Settings.PosterGridSpacingDp = s.SpacingDp;
                    Settings.GridColumns = s.GridCols;
                    Settings.PosterGridZoom = s.Zoom;
                    Settings.HeroLayout = s.Hero;
                    _savedLayout = null;
                    await Task.Delay(350);
                }
                return $"restored listMode={Settings.PosterListLayoutMode} titleBelow={Settings.PosterTitleBelow} spacing={Settings.PosterGridSpacingDp} cols={Settings.GridColumns} zoom={Settings.PosterGridZoom:0.00} hero={Settings.HeroLayout}";
            }

            case "list_layout":
            {
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    foreach (var pair in arg.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = pair.Split('=', 2);
                        if (kv.Length != 2) continue;
                        var k = kv[0].Trim().ToLowerInvariant();
                        var v = kv[1].Trim();
                        switch (k)
                        {
                            case "mode":
                                if (int.TryParse(v, out var m)) Settings.PosterListLayoutMode = m;
                                break;
                            case "titlebelow":
                                if (bool.TryParse(v, out var tb)) Settings.PosterTitleBelow = tb;
                                break;
                            case "spacing":
                                if (int.TryParse(v, out var sp)) Settings.PosterGridSpacingDp = sp;
                                break;
                            case "cols":
                                if (int.TryParse(v, out var cols)) Settings.GridColumns = cols;
                                break;
                            case "zoom":
                                if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var zm))
                                    Settings.PosterGridZoom = zm;
                                break;
                        }
                    }
                    await Task.Delay(500);
                }
                return $"listMode={Settings.PosterListLayoutMode} titleBelow={Settings.PosterTitleBelow} spacing={Settings.PosterGridSpacingDp} cols={Settings.GridColumns} zoom={Settings.PosterGridZoom:0.00}";
            }

            case "hero_layout":
            {
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    var key = arg.Trim().ToLowerInvariant();
                    int variant = key switch
                    {
                        "1" or "framed" or "framedposter" => (int)HeroLayoutVariant.FramedPoster,
                        "8" or "compact" => (int)HeroLayoutVariant.Compact,
                        "6" or "banner" or "topbanner" => (int)HeroLayoutVariant.TopBanner,
                        _ => int.TryParse(key, out var parsed) ? parsed : (int)HeroLayoutVariant.TopBanner
                    };
                    Settings.HeroLayout = variant;
                    await Task.Delay(150);
                }
                return $"hero={Settings.HeroLayout} variant={HeroLayout.Current}";
            }

            case "nav_stats":
            {
                await Shell.Current.Navigation.PushAsync(new StatsPage());
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is StatsPage, DefaultTimeoutMs, "StatsPage did not push");
                var stats = (StatsPage)Shell.Current.CurrentPage;
                var loading = stats.FindByName<ActivityIndicator>("LoadingIndicator");
                await WaitUntilAsync(() => loading == null || !loading.IsVisible, DefaultTimeoutMs, "StatsPage did not finish loading");
                await Task.Delay(250);
                var empty = stats.FindByName<VisualElement>("EmptyStateCard")?.IsVisible ?? false;
                var content = stats.FindByName<VisualElement>("ContentStack")?.IsVisible ?? false;
                return $"page=StatsPage empty={empty} content={content} width={stats.Width:0} height={stats.Height:0}";
            }

            case "nav_wrapped":
            {
                var report = await MALPlus.XShared.BL.LocalStatsCalculator.ComputeAsync(null);
                await Shell.Current.Navigation.PushAsync(new WrappedPage(report));
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is WrappedPage, DefaultTimeoutMs, "WrappedPage did not push");
                await Task.Delay(400);
                var wp = (WrappedPage)Shell.Current.CurrentPage;
                return $"page=WrappedPage empty={report.IsEmpty} anime={report.TotalAnime} manga={report.TotalManga} width={wp.Width:0} height={wp.Height:0}";
            }

            case "layout_audit":
            {
                var page = GetActivePage();
                if (page == null)
                    throw new InvalidOperationException("No active page");

                // Hosted tab pages inside MainTabsPage report -1x-1 on the detached Page shell;
                // inspect their mounted HostedContent root view instead.
                var rootView = (page.Width > 0 && page.Height > 0)
                    ? (VisualElement)page
                    : (page.GetType().GetProperty("HostedContent", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(page) as VisualElement)
                      ?? Shell.Current?.CurrentPage
                      ?? page;

                double pw = rootView.Width;
                double ph = rootView.Height;
                if (pw <= 0 || ph <= 0)
                    throw new InvalidOperationException($"Active page {page.GetType().Name} has invalid size {pw:0}x{ph:0}");

                if (page is AnimeListPage listPage)
                {
                    var grid = listPage.FindByName<MALPlus.Controls.AnimePosterGrid>("AnimeGrid");
                    var vm = listPage.BindingContext as AnimeListViewModel;
                    var span = grid != null ? grid.EffectiveSpan(grid.Width > 0 ? grid.Width : pw) : 0;
                    int zeroSize = 0;
                    int nullImg = 0;
                    int cards = 0;
#if ANDROID
                    if (grid?.Inner?.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rvAudit &&
                        rvAudit.GetAdapter() is MALPlus.Platforms.Android.Cards.NativePosterRecyclerAdapter)
                    {
                        cards = rvAudit.ChildCount;
                        for (int i = 0; i < rvAudit.ChildCount; i++)
                        {
                            var ch = rvAudit.GetChildAt(i);
                            if (ch == null || ch.Width <= 0 || ch.Height <= 0) zeroSize++;
                        }
                    }
                    else
#endif
                    if (Settings.PosterListLayoutMode == 1)
                    {
                        foreach (var c in rootView.GetVisualTreeDescendants().OfType<MALPlus.Controls.AnimeDetailedListCard>())
                        {
                            if (!c.IsVisible) continue;
                            cards++;
                            if (c.Width <= 0 || c.Height <= 0) zeroSize++;
                        }
                    }
                    else
                    {
                        foreach (var c in rootView.GetVisualTreeDescendants().OfType<MALPlus.Controls.AnimePosterCard>())
                        {
                            if (!c.IsVisible) continue;
                            cards++;
                            if (c.Width <= 0 || c.Height <= 0) zeroSize++;
                            var img = c.FindByName<Image>("PosterImage");
                            if (img != null && img.Source == null) nullImg++;
                        }
                    }
                    return $"page=AnimeListPage route={listPage.RootRoute} mode={Settings.PosterListLayoutMode} titleBelow={Settings.PosterTitleBelow} spacing={Settings.PosterGridSpacingDp} w={pw:0} h={ph:0} gridW={grid?.Width ?? 0:0} span={span} cellW={grid?.CellWidth ?? 0:0.0} cellH={grid?.CellHeight ?? 0:0.0} items={vm?.DisplayedItems?.Count ?? 0} cards={cards} zeroSize={zeroSize} nullImg={nullImg}";
                }

                if (IsAnimeDetailsPage(page))
                {
                    var heroC = page.FindByName<VisualElement>("HeroVariantC");
                    var heroCompact = page.FindByName<VisualElement>("HeroVariantCompact");
                    var activeHero = HeroLayout.Current == HeroLayoutVariant.Compact ? heroCompact : heroC;
                    var heroVisible = activeHero?.IsVisible ?? false;
                    var heroW = activeHero?.Width ?? 0;
                    var heroH = activeHero?.Height ?? 0;
                    int overflow = CountHorizontalOverflow(activeHero, pw);
                    if (!heroVisible || heroW <= 0 || heroH <= 0)
                        throw new InvalidOperationException($"Hero {HeroLayout.Current} invalid visible={heroVisible} size={heroW:0}x{heroH:0}");
                    return $"page={page.GetType().Name} hero={HeroLayout.Current} w={pw:0} h={ph:0} heroW={heroW:0} heroH={heroH:0} overflow={overflow}";
                }

                if (page is DiscoverHomePage discoverPage)
                {
                    int overflow = CountHorizontalOverflow(page, pw);
                    return $"page=DiscoverHomePage w={pw:0} h={ph:0} overflow={overflow} {discoverPage.GetDiscoveryComponentsReport()}";
                }

                if (page is StatsPage statsPage)
                {
                    bool empty = statsPage.FindByName<VisualElement>("EmptyStateCard")?.IsVisible ?? false;
                    bool content = statsPage.FindByName<VisualElement>("ContentStack")?.IsVisible ?? false;
                    int overflow = CountHorizontalOverflow(statsPage, pw);
                    return $"page=StatsPage w={pw:0} h={ph:0} empty={empty} content={content} overflow={overflow}";
                }

                return $"page={page.GetType().Name} w={pw:0} h={ph:0} overflow={CountHorizontalOverflow(page, pw)}";
            }

            case "back_pop":
            {
                if (Shell.Current != null && Shell.Current.CurrentPage is not MainTabsPage)
                    await Shell.Current.GoToAsync("..");
                await Task.Delay(250);
                var atRoot = Shell.Current?.CurrentPage is MainTabsPage;
                return $"atRoot={atRoot} page={GetActivePage()?.GetType().Name ?? "null"}";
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

    private static int CountHorizontalOverflow(Element root, double maxWidth)
    {
        if (root == null || maxWidth <= 0)
            return 0;
        int overflow = 0;
        const double tolerance = 2.0;
        foreach (var ve in root.GetVisualTreeDescendants().OfType<View>())
        {
            if (!ve.IsVisible || ve.Width <= 0)
                continue;
            if (ve is Label or Button or Border && ve.Width > maxWidth + tolerance)
                overflow++;
        }
        return overflow;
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

#if ANDROID
    private static ScrollTraceState _scrollTrace;

    private sealed class ScrollTraceState : Java.Lang.Object, Android.Views.View.IOnLayoutChangeListener, Android.Views.View.IOnScrollChangeListener
    {
        public AndroidX.RecyclerView.Widget.RecyclerView Rv;
        public Android.Views.View DiscoverView;
        public ScrollView DiscoverScroll;
        public MALPlus.Controls.AnimePosterGrid Grid;
        public TraceScrollListener Listener;
        public readonly Dictionary<int, (int Top, int Height, int MeasuredH)> LastChildren = new();
        public readonly HashSet<int> SeenHeights = new();
        public readonly List<string> Jumps = new();
        public int LastOffset = int.MinValue;
        public int Events;
        public int DyZeroEvents;
        public int UpEvents;
        public int DownEvents;
        public int AnchorJumps;
        public int HeightChanges;
        public int OffsetMismatches;
        public int LayoutCount;
        public int MaxJumpPx;
        public int FirstScrollOffset = int.MinValue;
        public int LastScrollRange;
        public int PrevDy;
        public int Reversals;
        public int BigSteps;
        public int MaxAbsDy;
        public long LastEventMs;
        public long MaxGapMs;
        public long LastBinds;
        public int LastGen0;
        public int LastScrollY = int.MinValue;
        public string Meta = "";

        public void OnLayoutChange(Android.Views.View v, int left, int top, int right, int bottom, int oldLeft, int oldTop, int oldRight, int oldBottom)
        {
            LayoutCount++;
        }

        public void OnScrollChange(Android.Views.View v, int scrollX, int scrollY, int oldScrollX, int oldScrollY)
        {
            try
            {
                var now = Environment.TickCount64;
                if (LastEventMs > 0)
                {
                    var dt = now - LastEventMs;
                    if (dt > MaxGapMs) MaxGapMs = dt;
                    if (dt > 50 && Jumps.Count < 40)
                        Jumps.Add($"GAP ev={Events} dt={dt}ms y={oldScrollY}->{scrollY} lay={LayoutCount}");
                }
                LastEventMs = now;
                var dy = scrollY - oldScrollY;
                Events++;
                if (dy == 0) DyZeroEvents++;
                else if (dy < 0) UpEvents++;
                else DownEvents++;
                if (Math.Abs(dy) > MaxAbsDy) MaxAbsDy = Math.Abs(dy);
                if (Math.Abs(dy) > 120)
                {
                    BigSteps++;
                    if (Jumps.Count < 40)
                        Jumps.Add($"BIG ev={Events} dy={dy} y={oldScrollY}->{scrollY} lay={LayoutCount}");
                }
                if (PrevDy != 0 && dy != 0 && Math.Sign(PrevDy) != Math.Sign(dy) && Math.Abs(PrevDy) >= 4 && Math.Abs(dy) >= 4)
                {
                    Reversals++;
                    if (Jumps.Count < 40)
                        Jumps.Add($"REV ev={Events} prevDy={PrevDy} dy={dy} y={oldScrollY}->{scrollY} lay={LayoutCount}");
                }
                if (Math.Abs(dy) >= 2) PrevDy = dy;
                LastScrollY = scrollY;
            }
            catch { }
        }
    }

    private sealed class TraceScrollListener : AndroidX.RecyclerView.Widget.RecyclerView.OnScrollListener
    {
        private readonly ScrollTraceState _state;
        public TraceScrollListener(ScrollTraceState state) => _state = state;

        public override void OnScrollStateChanged(AndroidX.RecyclerView.Widget.RecyclerView rv, int newState)
        {
            if (newState == AndroidX.RecyclerView.Widget.RecyclerView.ScrollStateDragging ||
                newState == AndroidX.RecyclerView.Widget.RecyclerView.ScrollStateIdle)
            {
                _state.PrevDy = 0;
                _state.LastEventMs = 0;
            }
        }

        public override void OnScrolled(AndroidX.RecyclerView.Widget.RecyclerView rv, int dx, int dy)
        {
            try
            {
                var now = Environment.TickCount64;
                var dt = _state.LastEventMs > 0 ? now - _state.LastEventMs : 0;
                var bindsNow = MALPlus.Controls.AnimePosterCard.BindCalls;
                var dBinds = bindsNow - _state.LastBinds;
                var g0 = GC.CollectionCount(0);
                var dg0 = g0 - _state.LastGen0;
                if (_state.LastEventMs > 0 && dt < 2000 && dt > _state.MaxGapMs)
                    _state.MaxGapMs = dt;
                _state.LastEventMs = now;
                _state.LastBinds = bindsNow;
                _state.LastGen0 = g0;

                _state.Events++;
                if (dy == 0) _state.DyZeroEvents++;
                else if (dy < 0) _state.UpEvents++;
                else _state.DownEvents++;
                if (Math.Abs(dy) > _state.MaxAbsDy) _state.MaxAbsDy = Math.Abs(dy);
                var lmFirst = rv.GetLayoutManager() is AndroidX.RecyclerView.Widget.LinearLayoutManager llmPos ? llmPos.FindFirstVisibleItemPosition() : -1;
                if (dt > 50 && dt < 1500 && _state.Jumps.Count < 40)
                    _state.Jumps.Add($"GAP ev={_state.Events} dt={dt}ms dy={dy} first={lmFirst} binds={dBinds} g0={dg0} off={_state.LastOffset} lay={_state.LayoutCount}");
                if (Math.Abs(dy) > 120)
                {
                    _state.BigSteps++;
                    if (_state.Jumps.Count < 40)
                        _state.Jumps.Add($"BIG ev={_state.Events} dt={dt}ms dy={dy} first={lmFirst} binds={dBinds} g0={dg0} off={_state.LastOffset} lay={_state.LayoutCount}");
                }
                if (_state.PrevDy != 0 && dy != 0 && Math.Sign(_state.PrevDy) != Math.Sign(dy) && Math.Abs(_state.PrevDy) >= 4 && Math.Abs(dy) >= 4)
                {
                    _state.Reversals++;
                    if (_state.Jumps.Count < 40)
                        _state.Jumps.Add($"REV ev={_state.Events} dt={dt}ms prevDy={_state.PrevDy} dy={dy} first={lmFirst} binds={dBinds} g0={dg0} off={_state.LastOffset} lay={_state.LayoutCount}");
                }
                if (Math.Abs(dy) >= 2) _state.PrevDy = dy;

                var offset = rv.ComputeVerticalScrollOffset();
                var range = rv.ComputeVerticalScrollRange();
                _state.LastScrollRange = range;
                if (_state.FirstScrollOffset == int.MinValue)
                    _state.FirstScrollOffset = offset;

                if (_state.LastOffset != int.MinValue)
                {
                    var dOff = offset - _state.LastOffset;
                    if (Math.Abs(dOff - dy) >= 2)
                    {
                        _state.OffsetMismatches++;
                        if (_state.Jumps.Count < 30)
                            _state.Jumps.Add($"OFFMISMATCH ev={_state.Events} dy={dy} dOff={dOff} off={_state.LastOffset}->{offset} range={range} lay={_state.LayoutCount}");
                    }
                }
                _state.LastOffset = offset;

                var lm = rv.GetLayoutManager();
                var curr = new Dictionary<int, (int Top, int Height, int MeasuredH)>();
                int anchorJump = 0;
                string anchorMsg = null;

                for (int i = 0; i < rv.ChildCount; i++)
                {
                    var child = rv.GetChildAt(i);
                    if (child == null) continue;
                    var pos = rv.GetChildAdapterPosition(child);
                    if (pos < 0) continue;
                    var top = child.Top;
                    var h = child.Height;
                    var mh = child.MeasuredHeight;
                    _state.SeenHeights.Add(h);
                    curr[pos] = (top, h, mh);

                    if (_state.LastChildren.TryGetValue(pos, out var prev))
                    {
                        if (prev.Height != h)
                        {
                            _state.HeightChanges++;
                            if (_state.Jumps.Count < 30)
                                _state.Jumps.Add($"HCHG ev={_state.Events} pos={pos} dy={dy} h={prev.Height}->{h} mh={prev.MeasuredH}->{mh} top={prev.Top}->{top} off={offset}");
                        }

                        var expectedTop = prev.Top - dy;
                        var delta = top - expectedTop;
                        if (Math.Abs(delta) >= 2 && Math.Abs(delta) > Math.Abs(anchorJump))
                        {
                            anchorJump = delta;
                            anchorMsg = $"JUMP ev={_state.Events} pos={pos} dy={dy} prevTop={prev.Top} exp={expectedTop} act={top} d={delta} h={h} off={offset} range={range} lay={_state.LayoutCount}";
                        }
                    }
                }

                if (anchorMsg != null)
                {
                    _state.AnchorJumps++;
                    if (Math.Abs(anchorJump) > Math.Abs(_state.MaxJumpPx))
                        _state.MaxJumpPx = anchorJump;
                    if (_state.Jumps.Count < 30)
                        _state.Jumps.Add(anchorMsg);
                    Android.Util.Log.Info("MALPLUS_SCROLL", anchorMsg);
                }

                _state.LastChildren.Clear();
                foreach (var kv in curr)
                    _state.LastChildren[kv.Key] = kv.Value;

                if (dy == 0 && _state.DyZeroEvents <= 10)
                    Android.Util.Log.Info("MALPLUS_SCROLL", $"DY0 ev={_state.Events} off={offset} range={range} kids={rv.ChildCount} lay={_state.LayoutCount} first={(lm is AndroidX.RecyclerView.Widget.LinearLayoutManager llm ? llm.FindFirstVisibleItemPosition() : -1)}");
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPLUS_SCROLL", ex.Message);
            }
        }
    }

    private static string InspectSwipeRefreshMeta(Android.Views.View view)
    {
        try
        {
            var chain = new List<string>();
            string srlInfo = "srl=none";
            var cur = view?.Parent;
            int depth = 0;
            while (cur != null && depth < 12)
            {
                chain.Add(cur.GetType().Name);
                if (cur is AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout srl)
                {
                    var hasCb = "unknown";
                    try
                    {
                        var cls = Java.Lang.Class.FromType(typeof(AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout));
                        var f = cls.GetDeclaredField("mChildScrollUpCallback");
                        f.Accessible = true;
                        var val = f.Get(srl);
                        hasCb = val != null ? val.GetType().Name : "NULL";
                    }
                    catch (Exception ex) { hasCb = "err:" + ex.GetType().Name; }
                    var child0 = srl.ChildCount > 0 ? srl.GetChildAt(0)?.GetType().Name : "none";
                    srlInfo = $"srlCb={hasCb} srlChild0={child0} srlRefresh={srl.Refreshing} srlNested={srl.NestedScrollingEnabled}";
                    break;
                }
                cur = cur.Parent;
                depth++;
            }
            return $"{srlInfo} parents=[{string.Join(">", chain)}]";
        }
        catch (Exception ex)
        {
            return "metaErr=" + ex.Message;
        }
    }

    private static void StartScrollTrace(AndroidX.RecyclerView.Widget.RecyclerView rv, MALPlus.Controls.AnimePosterGrid grid)
    {
        StopScrollTrace();
        var state = new ScrollTraceState
        {
            Rv = rv,
            Grid = grid,
            LastBinds = MALPlus.Controls.AnimePosterCard.BindCalls,
            LastGen0 = GC.CollectionCount(0),
            Meta = InspectSwipeRefreshMeta(rv) + $" rvNested={rv.NestedScrollingEnabled} over={rv.OverScrollMode}"
        };
        state.Listener = new TraceScrollListener(state);
        rv.AddOnScrollListener(state.Listener);
        rv.AddOnLayoutChangeListener(state);
        // Snapshot initial children
        for (int i = 0; i < rv.ChildCount; i++)
        {
            var child = rv.GetChildAt(i);
            if (child == null) continue;
            var pos = rv.GetChildAdapterPosition(child);
            if (pos < 0) continue;
            state.SeenHeights.Add(child.Height);
            state.LastChildren[pos] = (child.Top, child.Height, child.MeasuredHeight);
        }
        state.LastOffset = rv.ComputeVerticalScrollOffset();
        state.FirstScrollOffset = state.LastOffset;
        state.LastScrollRange = rv.ComputeVerticalScrollRange();
        _scrollTrace = state;
    }

    private static void StartDiscoverScrollTrace(Android.Views.View pv, ScrollView sv)
    {
        StopScrollTrace();
        var state = new ScrollTraceState
        {
            DiscoverView = pv,
            DiscoverScroll = sv,
            Meta = InspectSwipeRefreshMeta(pv) + $" svNested={pv.NestedScrollingEnabled} over={pv.OverScrollMode}"
        };
        pv.SetOnScrollChangeListener(state);
        pv.AddOnLayoutChangeListener(state);
        _scrollTrace = state;
    }

    private static void StopScrollTrace()
    {
        if (_scrollTrace == null) return;
        try
        {
            if (_scrollTrace.Rv != null)
            {
                if (_scrollTrace.Listener != null)
                    _scrollTrace.Rv.RemoveOnScrollListener(_scrollTrace.Listener);
                _scrollTrace.Rv.RemoveOnLayoutChangeListener(_scrollTrace);
            }
            if (_scrollTrace.DiscoverView != null)
            {
                _scrollTrace.DiscoverView.SetOnScrollChangeListener(null);
                _scrollTrace.DiscoverView.RemoveOnLayoutChangeListener(_scrollTrace);
            }
        }
        catch { }
        _scrollTrace = null;
    }

    private static string BuildScrollTraceReport()
    {
        if (_scrollTrace == null)
            return "trace=none";
        var s = _scrollTrace;
        foreach (var j in s.Jumps)
            Android.Util.Log.Info("MALPLUS_SCROLL", "REPORT " + j);
        if (s.DiscoverView != null)
            return $"kind=discover ev={s.Events} up={s.UpEvents} down={s.DownEvents} dy0={s.DyZeroEvents} lay={s.LayoutCount} maxDy={s.MaxAbsDy} big={s.BigSteps} rev={s.Reversals} maxGap={s.MaxGapMs} y={s.LastScrollY} {s.Meta}";

        var rv = s.Rv;
        var grid = s.Grid;
        var lm = rv?.GetLayoutManager();
        var lmName = lm?.GetType().Name ?? "null";
        var span = (lm as AndroidX.RecyclerView.Widget.GridLayoutManager)?.SpanCount ?? -1;
        var decoCount = rv?.ItemDecorationCount ?? -1;
        var fixedSize = rv?.HasFixedSize ?? false;
        var count = rv?.GetAdapter()?.ItemCount ?? -1;
        var off = rv?.ComputeVerticalScrollOffset() ?? -1;
        var range = rv?.ComputeVerticalScrollRange() ?? -1;
        var ext = rv?.ComputeVerticalScrollExtent() ?? -1;
        var spacing = (grid?.Inner?.ItemsLayout as GridItemsLayout)?.VerticalItemSpacing ?? -1;
        var heights = string.Join(",", s.SeenHeights.OrderBy(h => h));
        return $"lm={lmName} span={span} items={count} decos={decoCount} fixed={fixedSize} ev={s.Events} up={s.UpEvents} down={s.DownEvents} dy0={s.DyZeroEvents} lay={s.LayoutCount} anchorJumps={s.AnchorJumps} maxJump={s.MaxJumpPx} maxDy={s.MaxAbsDy} big={s.BigSteps} rev={s.Reversals} maxGap={s.MaxGapMs} hChg={s.HeightChanges} offMis={s.OffsetMismatches} heights=[{heights}] off={off} range={range} ext={ext} cellW={grid?.CellWidth:0.##} cellH={grid?.CellHeight:0.##} rowH={grid?.RowHeight:0.##} vSpace={spacing:0.##} pad={grid?.Padding.Top:0.##} firstJumps={s.Jumps.Count} {s.Meta}";
    }
#endif
}
#endif
