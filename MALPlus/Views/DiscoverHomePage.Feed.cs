using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Library;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace MALPlus.Views;

public partial class DiscoverHomePage
{
    private async Task LoadFeedAsync(bool forceRefresh)
    {
        if (_isLoading)
        {
            HomeRefreshView.IsRefreshing = false;
            return;
        }

        _isLoading = true;
        var perfSw = System.Diagnostics.Stopwatch.StartNew();
        long perfFetchMs = 0;
#if DEBUG
        _smokeSw = System.Diagnostics.Stopwatch.StartNew();
        lock (_smokeEvents) { _smokeEvents.Clear(); }
        RecordSmokeEvent($"start(lib={ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions?.Count ?? 0})");
#endif
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        if (forceRefresh)
        {
            ClearVmSubscriptions();
            _pendingRailQueue.Clear();
            _drainingRailQueue = false;
            _rawRisingRail = null;
            _dailyPickItem = null;
            _dailyGemItem = null;
            _airingCountLoaded = false;
            ContinueHost.Children.Clear();
            RailsHost.Children.Clear();
            _railViews.Clear();
            ResetHeroUi();
        }

        try
        {
            var animeLib = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions;
            var mangaLib = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedMangaItemAbstractions;
            if (ct.IsCancellationRequested)
                return;

            if (animeLib != null && animeLib.Count > 0)
            {
                TryLoadBentoAiringCount(animeLib);
            }
            else if (!ct.IsCancellationRequested)
            {
                // Start hydrating the Anime library immediately in parallel with LoadHomeFeedAsync
                // so Calendar & Continue Watching land ASAP instead of waiting for feedDone.
                _ = Task.Run(async () =>
                {
                    if (ct.IsCancellationRequested)
                        return;

                    // Cold start on Windows: Discover is the first page and the
                    // library fetch can run before Credentials.Init finishes, so
                    // EnsureAnimeLibraryAsync saw "not authenticated" and returned
                    // empty — the bento/compare rails then never painted ("—").
                    // Wait for init, then poll briefly instead of giving up once.
                    try
                    {
                        await Task.WhenAny(InitializationRoutines.AwaitableCompletion.Task, Task.Delay(15000)).ConfigureAwait(false);
                    }
                    catch { }
                    IReadOnlyList<AnimeItemAbstraction> loadedLib = null;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        if (ct.IsCancellationRequested)
                            return;
                        loadedLib = await MainThread.InvokeOnMainThreadAsync(EnsureAnimeLibraryAsync).ConfigureAwait(false);
                        if (loadedLib != null && loadedLib.Count > 0)
                            break;
                        await Task.Delay(1500, ct).ConfigureAwait(false);
                    }
#if DEBUG
                    RecordSmokeEvent($"hydrateLib({loadedLib?.Count ?? 0})");
#endif
                    if (ct.IsCancellationRequested || loadedLib == null || loadedLib.Count == 0)
                        return;
                    TryLoadBentoAiringCount(loadedLib);
                    var cachedAiring = await HomeDiscoveryService.TryGetCachedLibraryAiringInfoAsync(loadedLib).ConfigureAwait(false);
                    var immediateContinue = HomeDiscoveryService.BuildContinueWatchingRail(loadedLib, cachedAiring.Count > 0 ? cachedAiring : null);
                    if (immediateContinue.Items.Count > 0 && !ct.IsCancellationRequested)
                        MainThread.BeginInvokeOnMainThread(() => EnqueueRail(immediateContinue));

                    var airing = await HomeDiscoveryService.TryGetLibraryAiringInfoAsync(loadedLib, CancellationToken.None).ConfigureAwait(false);
                    var continueRail = HomeDiscoveryService.BuildContinueWatchingRail(loadedLib, airing.Count > 0 ? airing : null);
                    if (continueRail.Items.Count > 0 && !ct.IsCancellationRequested)
                        MainThread.BeginInvokeOnMainThread(() => EnqueueRail(continueRail));

                    if (!ct.IsCancellationRequested &&
                        (string.Equals(_dailyPickItem?.ReasonBadge, "TODAY'S TOP", StringComparison.OrdinalIgnoreCase) ||
                         _dailyPickItem == null ||
                         !await HomeDiscoveryService.HasFreshDailyPickAsync().ConfigureAwait(false)))
                    {
                        await HomeDiscoveryService.LoadHomeFeedAsync(
                            loadedLib,
                            ResourceLocator.AnimeLibraryDataStorage?.AllLoadedMangaItemAbstractions,
                            forceRefresh: false,
                            rail => MainThread.BeginInvokeOnMainThread(() => EnqueueRail(rail)),
                            pick => MainThread.BeginInvokeOnMainThread(() => RenderDailyPick(pick)),
                            gem  => MainThread.BeginInvokeOnMainThread(() => RenderDailyGem(gem)),
                            ct).ConfigureAwait(false);
                    }
                }, ct);
            }

            await HomeDiscoveryService.LoadHomeFeedAsync(
                animeLib,
                mangaLib,
                forceRefresh,
                rail => MainThread.BeginInvokeOnMainThread(() => EnqueueRail(rail)),
                pick => MainThread.BeginInvokeOnMainThread(() => RenderDailyPick(pick)),
                gem  => MainThread.BeginInvokeOnMainThread(() => RenderDailyGem(gem)),
                ct);
            perfFetchMs = perfSw.ElapsedMilliseconds;
#if DEBUG
            RecordSmokeEvent("feedDone");
#endif

            _hasLoadedOnce = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("DiscoverHomeTest", "DiscoverHomeTest LoadFeed failed: " + ex);
        }
        finally
        {
            if (perfSw.ElapsedMilliseconds > 400)
                AppLog.Warn("Perf", $"discover-load total={perfSw.ElapsedMilliseconds}ms fetch={perfFetchMs}ms force={forceRefresh}");
            _isLoading = false;
            if (!_drainingRailQueue)
                InitializationRoutines.MarkPrimaryTabReady();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                HomeRefreshView.IsRefreshing = false;
            });
        }
    }

    // ── Airing-today count for the Calendar bento card ──────────────────────
    private bool _airingCountLoaded;

    private void TryLoadBentoAiringCount(IReadOnlyList<AnimeItemAbstraction> lib)
    {
        if (_airingCountLoaded)
            return;
        _airingCountLoaded = true;
        if (lib == null || lib.Count == 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                // The Tenrai seasonal schedule is the primary "airing today" source,
                // but on a cold start the provider may not have published its cached
                // data yet when Discover paints (every entry then reads hasEntry=
                // false and the count falls back to AniList's next-episode only).
                // Load it cache-only first (publishes stale data immediately).
                try
                {
                    var provider = ResourceLocator.AiringInfoProvider;
                    if (provider != null)
                        await Task.WhenAny(provider.Init(cacheOnly: true), Task.Delay(8000)).ConfigureAwait(false);
                }
                catch { }

                // Paint Calendar immediately from cached airing info, then refresh from network if needed.
                var cachedAiring = await HomeDiscoveryService.TryGetCachedLibraryAiringInfoAsync(lib).ConfigureAwait(false);
                if (cachedAiring.Count > 0)
                    ApplyBentoAiringDisplay(lib, cachedAiring);

                // Real next-episode dates only: today's weekly broadcast slot is not a release.
                var airing = await HomeDiscoveryService.TryGetLibraryAiringInfoAsync(lib, CancellationToken.None).ConfigureAwait(false);

                // Merge over the cache (network wins per series) and ALWAYS paint:
                // returning early on an empty fetch left the Windows tile on its
                // placeholder ("—", no fan) for the whole session.
                var merged = new Dictionary<int, HomeDiscoveryService.LibraryAiringInfo>(cachedAiring);
                foreach (var pair in airing)
                    merged[pair.Key] = pair.Value;
                ApplyBentoAiringDisplay(lib, merged);
            }
            catch { }
        });
    }

    private void ApplyBentoAiringDisplay(
        IReadOnlyList<AnimeItemAbstraction> lib,
        Dictionary<int, HomeDiscoveryService.LibraryAiringInfo> airing)
    {

                var today = CalendarTimeZone.ToZone(DateTime.UtcNow, CalendarTimeZone.Resolved).Date;
                var watching = lib.Where(IsWatchingEntry).ToList();
                // Tenrai schedule first (episodes already aired today included),
                // AniList next-episode as fallback — see CountsAsAiringToday.
                var myAiring = watching
                    .Where(a =>
                    {
                        airing.TryGetValue(a.Id, out var info);
                        var malId = (a.EntryData as MALPlus.Models.Models.Library.AnimeLibraryItemData)?.MalId ?? a.MalId;
                        return HomeDiscoveryService.CountsAsAiringToday(malId, info, today, a.MyEpisodes);
                    })
                    .ToList();

                var display = myAiring.Count.ToString("D2", CultureInfo.InvariantCulture);

                // Fan posters always come from the reader's own shows. When none airs today the
                // fan shows the next ones due, so the card is never left visually blank.
                var fanSource = myAiring.Count > 0
                    ? myAiring
                    : watching
                        .Where(a => airing.ContainsKey(a.Id))
                        .OrderBy(a => airing[a.Id].NextAirUtc ?? DateTime.MaxValue)
                        .ToList();
                if (fanSource.Count == 0)
                    fanSource = watching;

                var fanUrls = new List<string>(3);
                foreach (var mine in fanSource)
                {
                    if (!string.IsNullOrWhiteSpace(mine.ImgUrl) && !fanUrls.Contains(mine.ImgUrl))
                    {
                        fanUrls.Add(mine.ImgUrl);
                        if (fanUrls.Count >= 3) break;
                    }
                }

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (BentoAiringCount != null)
                        BentoAiringCount.Text = display;
                    if (WinBentoAiringCount != null)
                        WinBentoAiringCount.Text = display;

                    ApplyCalendarFan(fanUrls);
#if DEBUG
                    RecordSmokeEvent($"bentoCal({display},fan={fanUrls.Count})");
#endif
                });
    }

    // Same inclusion switches as the Mine calendar the bento card opens: the
    // count used to be Watching-only, so Plan-to-Watch shows airing today
    // (three of Saturday's four) were missing from the tile but present on
    // the calendar it links to.
    private static bool IsWatchingEntry(AnimeItemAbstraction abst)
    {
        if (abst == null)
            return false;
        var status = abst.EntryData is AnimeLibraryItemData d ? d.MyStatus : abst.MyStatus;
        var rewatching = abst.EntryData is AnimeLibraryItemData d2 ? d2.IsRewatching : abst.IsRewatching;
        if (Settings.CalendarIncludeWatching && (status == AnimeStatus.Watching || rewatching))
            return true;
        return Settings.CalendarIncludePlanned && status == AnimeStatus.PlanToWatch;
    }

    private void ApplyCalendarFan(List<string> urls)
    {
        ApplyCalendarFanToTargets(BentoCalendarFan, urls,
            (BentoCalPosterFrame1, BentoCalPoster1),
            (BentoCalPosterFrame2, BentoCalPoster2),
            (BentoCalPosterFrame3, BentoCalPoster3));
        ApplyCalendarFanToTargets(WinBentoCalendarFan, urls,
            (WinBentoCalPosterFrame1, WinBentoCalPoster1),
            (WinBentoCalPosterFrame2, WinBentoCalPoster2),
            (WinBentoCalPosterFrame3, WinBentoCalPoster3));
    }

    private static void ApplyCalendarFanToTargets(Grid fanGrid, List<string> urls, params (Border Frame, Image Img)[] targets)
    {
        if (fanGrid == null)
            return;

        if (urls == null || urls.Count == 0)
        {
            fanGrid.IsVisible = false;
            return;
        }

        bool anyVisible = false;
        for (int i = 0; i < targets.Length; i++)
        {
            var src = i < urls.Count ? BuildRemoteImageSource(urls[i]) : null;
            if (src != null && targets[i].Frame != null && targets[i].Img != null)
            {
                targets[i].Img.Source = src;
                targets[i].Frame.IsVisible = true;
                anyVisible = true;
            }
            else if (targets[i].Frame != null)
            {
                targets[i].Frame.IsVisible = false;
            }
        }

        fanGrid.IsVisible = anyVisible;
    }

    private static async Task<IReadOnlyList<AnimeItemAbstraction>> EnsureAnimeLibraryAsync()
    {
        var storage = ResourceLocator.AnimeLibraryDataStorage;
        var items = storage?.AllLoadedAnimeItemAbstractions;
        if (items != null && items.Count > 0)
            return items;

        if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName))
        {
            try
            {
                await ViewModelLocator.AnimeList.FetchData(false, AnimeListWorkModes.Anime);
                items = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions;
            }
            catch
            {
            }
        }
        return items ?? new List<AnimeItemAbstraction>();
    }

    // ── Hero ────────────────────────────────────────────────────────────────

    private static readonly MALPlus.Converters.StringToImageSourceConverter SharedImageConverter = new();

    private static ImageSource BuildRemoteImageSource(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        return SharedImageConverter.Convert(url, typeof(ImageSource), null, System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
    }
}
