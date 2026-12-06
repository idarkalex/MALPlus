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
                if (Shell.Current?.CurrentPage is not MainTabsPage)
                {
                    await Shell.Current.GoToAsync("//main");
                    await WaitUntilAsync(() => Shell.Current?.CurrentPage is MainTabsPage, DefaultTimeoutMs, "MainTabsPage did not load");
                }

                if (Shell.Current?.CurrentPage is MainTabsPage tabs)
                {
                    await tabs.NavigateToRouteAsync($"///{route}");
                }

                await WaitUntilAsync(() =>
                {
                    var p = GetActivePage();
                    if (route == "more") return p is MorePage;
                    if (route == "discover") return p is DiscoverPage || p is DiscoverHomeTestPage;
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
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is AnimeDetailsPage, DefaultTimeoutMs, "AnimeDetailsPage did not open");
                var detailsPage = (AnimeDetailsPage)Shell.Current.CurrentPage;
                var vm = detailsPage.BindingContext as AnimeDetailsPageViewModel;

                await WaitUntilAsync(
                    () => vm != null && !vm.LoadingGlobal && !string.IsNullOrWhiteSpace(vm.Title),
                    DefaultTimeoutMs,
                    "AnimeDetailsPage did not finish loading");

                return $"id={first.Id} title={Sanitize(vm?.Title)}";
            }

            case "nav_push":
            {
                await Shell.Current.GoToAsync(arg);
                await WaitUntilAsync(() => Shell.Current?.CurrentPage is not MainTabsPage, DefaultTimeoutMs, $"Route '{arg}' did not push");
                var page = Shell.Current.CurrentPage;
                var count = await WaitForPagePopulatedAsync(page, DefaultTimeoutMs);
                return $"page={page?.GetType().Name ?? "null"} items={count}";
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
#endif
    }
}
#endif
