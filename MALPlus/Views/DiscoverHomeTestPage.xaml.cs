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

public partial class DiscoverHomeTestPage : ContentPage
{
    private sealed class RailRenderState
    {
        public VerticalStackLayout Root { get; init; }
        public HorizontalStackLayout CardsHost { get; init; }
        public ScrollView Scroll { get; init; }
        public CollectionView RailCollection { get; init; }
        public HomeRail Rail { get; set; }
        public int RenderedCount { get; set; }
        public bool Appending { get; set; }
    }

#if !WINDOWS
    private sealed class DiscoverRailCardItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public DiscoveryItem Item { get; init; }
        public AnimeItemViewModel Vm { get; init; }
        public double CardWidth { get; init; }
        public double CardHeight { get; set; }
        public string PosterUrl { get; init; }
        public string Title { get; init; }
        public string TypeTag { get; init; }
        public string ScoreTag { get; init; }
        public string SeasonTag { get; init; }
        public string BottomAirTag { get; set; }
        public string BadgeAccent { get; set; }
        public Color BadgeAccentColor { get; set; }
        public string BadgeMain { get; set; }

        public void NotifyAllChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
#endif

    private const int InitialRailCardCount = 5;
    private const int IncrementalRailCardBatch = 5;

    private readonly Dictionary<string, RailRenderState> _railViews = new();
    private readonly Queue<HomeRail> _pendingRailQueue = new();
    private bool _drainingRailQueue;
    private readonly List<(AnimeItemViewModel Vm, PropertyChangedEventHandler Handler)> _vmSubscriptions = new();
    private DiscoveryItem _dailyPickItem;
    private DiscoveryItem _dailyGemItem;
    private CancellationTokenSource _loadCts;
    private bool _hasLoadedOnce;
    private bool _isLoading;
    private double _heroInsetDp;
    private int _heroInsetRetry;
    private bool _heroAdjustmentsActive;
    private bool _heroLayoutApplied;
    private const double HeroBaseHeight = 245;

#if DEBUG
    private System.Diagnostics.Stopwatch _smokeSw;
    private readonly List<string> _smokeEvents = new();

    private void RecordSmokeEvent(string tag)
    {
        var ms = _smokeSw?.ElapsedMilliseconds ?? 0;
        lock (_smokeEvents)
        {
            _smokeEvents.Add($"{tag}@{ms}ms");
        }
    }

    internal (bool IsLoading, bool Draining, int Pending, int RailCount, int TotalCards, bool HasPick, bool HasGem, string Summary, string Timeline) GetSmokeState()
    {
        var total = 0;
        var parts = new List<string>();
        foreach (var kv in _railViews)
        {
            var count = kv.Value?.Rail?.Items?.Count ?? 0;
            total += count;
            parts.Add($"{kv.Key}:{count}");
        }
        string timeline;
        lock (_smokeEvents)
        {
            timeline = string.Join(" -> ", _smokeEvents);
        }
        return (_isLoading, _drainingRailQueue, _pendingRailQueue.Count, _railViews.Count, total, _dailyPickItem != null, _dailyGemItem != null, string.Join(",", parts), timeline);
    }

    internal string GetDiscoveryComponentsReport()
    {
        var s = GetSmokeState();
        var titleOk = !string.IsNullOrWhiteSpace(HeroTitleLabel?.Text);
        var bannerOk = HeroBannerImage?.Source != null && HeroBannerImage.Opacity > 0.5;
        var blurOk = !string.IsNullOrWhiteSpace(HeroBlurView?.ImageUrl);
        var calText = BentoAiringCount?.Text ?? "?";
        var fanVis = (BentoCalPosterFrame1?.IsVisible == true ? 1 : 0)
                   + (BentoCalPosterFrame2?.IsVisible == true ? 1 : 0)
                   + (BentoCalPosterFrame3?.IsVisible == true ? 1 : 0);
        var continueCount = _railViews.TryGetValue("continue", out var cont) ? (cont?.Rail?.Items?.Count ?? 0) : 0;
        var elapsed = _smokeSw?.ElapsedMilliseconds ?? 0;
        return $"elapsedMs={elapsed} loading={s.IsLoading} draining={s.Draining} pending={s.Pending} " +
               $"hero(title={titleOk},banner={bannerOk},blur={blurOk}) " +
               $"calendar(count={calText},fan={fanVis}) " +
               $"continue(hostChildren={ContinueHost?.Children?.Count ?? 0},items={continueCount}) " +
               $"rails={s.RailCount} cards={s.TotalCards} [{s.Summary}] timeline=[{s.Timeline}]";
    }

    internal Task TriggerSmokeRefreshAsync() => LoadFeedAsync(forceRefresh: true);
#endif
    private bool _toolBusy;

    private long _suppressCardTapUntilTick;
    private RailRenderState _hoveredRail;
    private HomeRail _rawRisingRail;

    private const string IconicAnimeCoverUrl = "https://cdn.myanimelist.net/images/anime/1208/94745.jpg"; // Fullmetal Alchemist: Brotherhood
    private const string IconicMangaCoverUrl = "https://cdn.myanimelist.net/images/manga/1/157897.jpg";  // Berserk

    public DiscoverHomeTestPage()
    {
        InitializeComponent();
#if WINDOWS
        HomeRefreshView.Content = null;
        PageRootGrid.Children.Remove(HomeRefreshView);
        PageRootGrid.Children.Insert(0, MainScroll);
#endif
        if (BentoRouletteMangaPoster != null)
            BentoRouletteMangaPoster.Source = BuildRemoteImageSource(IconicMangaCoverUrl);
        if (BentoRouletteAnimePoster != null)
            BentoRouletteAnimePoster.Source = BuildRemoteImageSource(IconicAnimeCoverUrl);
        if (WinBentoRouletteMangaPoster != null)
            WinBentoRouletteMangaPoster.Source = BuildRemoteImageSource(IconicMangaCoverUrl);
        if (WinBentoRouletteAnimePoster != null)
            WinBentoRouletteAnimePoster.Source = BuildRemoteImageSource(IconicAnimeCoverUrl);
#if ANDROID
        if (HomeRefreshView != null)
            HomeRefreshView.HandlerChanged += OnHomeRefreshHandlerChanged;
#endif
#if WINDOWS
        // The Explore rail scrolls sideways exactly like a poster shelf, so it needs the same
        // wheel/drag handling (and the same "a drag is not a tap" guard).
        AttachDesktopCarouselHandlers(ExploreScroll);
#endif
        ApplyHeroInsets();
    }

    private static Color ThemeColor(string key, string fallbackHex) =>
        Application.Current?.Resources != null &&
        Application.Current.Resources.TryGetValue(key, out var res) &&
        res is Color color
            ? color
            : Color.FromArgb(fallbackHex);

    internal void HandleHostAppearing() => OnAppearing();

    internal void PreloadFromHost()
    {
        if (!_hasLoadedOnce && !_isLoading)
            _ = LoadFeedAsync(forceRefresh: false);
    }

    internal void HandleHostDisappearing() => OnDisappearing();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _heroAdjustmentsActive = true;
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        Services.WindowInsetsHelper.TopInsetChanged += OnTopInsetChanged;
        ApplyHeroInsets();
        RefreshRailCardHeights();
#if DEBUG
        if (System.IO.File.Exists(System.IO.Path.Combine(FileSystem.AppDataDirectory, "smoke_todaypicks")))
            Services.DebugSmokeRunner.Execute("todaypicks", "30", "file");
#endif
        if (!_hasLoadedOnce && !_isLoading)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!_hasLoadedOnce && !_isLoading)
                    _ = LoadFeedAsync(forceRefresh: false);
            });
        }
    }

    protected override void OnDisappearing()
    {
        _heroAdjustmentsActive = false;
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        _heroInsetRetry = 0;
        base.OnDisappearing();
    }

    private void OnTopInsetChanged()
    {
        if (!_heroAdjustmentsActive)
            return;
        MainThread.BeginInvokeOnMainThread(ApplyHeroInsets);
    }

#if ANDROID
    private void OnHomeRefreshHandlerChanged(object sender, EventArgs e)
    {
        try
        {
            if (HomeRefreshView?.Handler?.PlatformView is global::AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout srl)
            {
                var topPx = Services.WindowInsetsHelper.Insets().Top;
                var density = GetDisplayDensity();
                var startOffset = topPx + (int)(8 * density);
                var endOffset = topPx + (int)(64 * density);
                srl.SetProgressViewOffset(false, startOffset, endOffset);
            }
        }
        catch { }
    }
#endif

    /// <summary>
    ///     Lets the Today's Pick hero extend seamlessly under the status bar using MAUI 11
    ///     SafeAreaEdges="None" on the page and hero containers. The hero grows by the top inset
    ///     and top controls shift down by the inset so the clock never overlaps them.
    /// </summary>
    private void ApplyHeroInsets()
    {
        var inset = GetTopInsetDp();
        if (inset <= 0 && _heroInsetRetry++ < 8)
        {
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), ApplyHeroInsets);
            return;
        }

        _heroInsetRetry = 0;
        if (_heroLayoutApplied && Math.Abs(_heroInsetDp - inset) <= 0.1)
            return;

        _heroInsetDp = inset;
        _heroLayoutApplied = true;

        if (HeroGrid != null)
        {
            HeroGrid.HeightRequest = HeroBaseHeight + inset;
            HeroGrid.Margin = new Thickness(0);
            HeroGrid.TranslationY = 0;
        }
        if (HeroPickLabel != null)
        {
            HeroPickLabel.Margin = new Thickness(16, 14, 0, 0);
            HeroPickLabel.Padding = new Thickness(0, inset + 16, 0, 0);
            HeroPickLabel.TranslationY = 0;
        }
        if (HeroSearchButton != null)
        {
            HeroSearchButton.Margin = new Thickness(0, inset + 4, 14, 0);
            HeroSearchButton.TranslationY = 0;
        }
        if (HeroTopGradient != null)
            HeroTopGradient.HeightRequest = 72 + inset;
    }

    private static double GetTopInsetDp()
    {
        try
        {
            return Services.WindowInsetsHelper.Insets().Top / GetDisplayDensity();
        }
        catch
        {
            return 0;
        }
    }

    private static double GetDisplayDensity()
    {
#if ANDROID
        return global::Android.Content.Res.Resources.System.DisplayMetrics.Density;
#else
        return 1;
#endif
    }

    private void RefreshRailCardHeights()
    {
        if (_railViews.Count == 0)
            return;

        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var targetHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        foreach (var entry in _railViews.Values)
        {
            if (entry.RailCollection != null)
            {
                if (Math.Abs(entry.RailCollection.HeightRequest - (targetHeight + 6d)) > 0.5)
                    entry.RailCollection.HeightRequest = targetHeight + 6d;
#if !WINDOWS
                if (entry.RailCollection.ItemsSource is IEnumerable<DiscoverRailCardItem> items)
                {
                    foreach (var it in items)
                    {
                        if (Math.Abs(it.CardHeight - targetHeight) > 0.5)
                        {
                            it.CardHeight = targetHeight;
                            it.NotifyAllChanged();
                        }
                    }
                }
#endif
                continue;
            }

            if (entry.CardsHost == null)
                continue;

            foreach (var child in entry.CardsHost.Children)
            {
                if (child is AnimePosterCard card && Math.Abs(card.HeightRequest - targetHeight) > 0.5)
                    card.HeightRequest = targetHeight;
            }
        }
    }

    private async void OnPullRefreshing(object sender, EventArgs e)
    {
        await LoadFeedAsync(forceRefresh: true);
    }

    private async Task LoadFeedAsync(bool forceRefresh)
    {
        if (_isLoading)
        {
            HomeRefreshView.IsRefreshing = false;
            return;
        }

        _isLoading = true;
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

                    var loadedLib = await MainThread.InvokeOnMainThreadAsync(EnsureAnimeLibraryAsync).ConfigureAwait(false);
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

                    if ((string.Equals(_dailyPickItem?.ReasonBadge, "TODAY'S TOP", StringComparison.OrdinalIgnoreCase) ||
                         _dailyPickItem == null ||
                         !await HomeDiscoveryService.HasFreshDailyPickAsync().ConfigureAwait(false)) &&
                        !ct.IsCancellationRequested)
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
#if DEBUG
            RecordSmokeEvent("feedDone");
#endif

            _hasLoadedOnce = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("DiscoverHomeTest LoadFeed failed: " + ex);
        }
        finally
        {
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
                // Paint Calendar immediately from cached airing info, then refresh from network if needed.
                var cachedAiring = await HomeDiscoveryService.TryGetCachedLibraryAiringInfoAsync(lib).ConfigureAwait(false);
                if (cachedAiring.Count > 0)
                    ApplyBentoAiringDisplay(lib, cachedAiring);

                // Real next-episode dates only: today's weekly broadcast slot is not a release.
                var airing = await HomeDiscoveryService.TryGetLibraryAiringInfoAsync(lib, CancellationToken.None).ConfigureAwait(false);
                if (airing.Count == 0)
                    return;

                ApplyBentoAiringDisplay(lib, airing);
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
                var myAiring = watching
                    .Where(a => airing.TryGetValue(a.Id, out var info) && HomeDiscoveryService.IsAiringOnLocalDay(info, today))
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

    private static bool IsWatchingEntry(AnimeItemAbstraction abst)
    {
        if (abst?.EntryData is AnimeLibraryItemData d)
            return d.MyStatus == AnimeStatus.Watching || d.IsRewatching;
        return abst != null && abst.MyStatus == AnimeStatus.Watching;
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

    private static ImageSource BuildRemoteImageSource(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        return new UriImageSource
        {
            Uri = uri,
            CachingEnabled = true,
            CacheValidity = TimeSpan.FromDays(3)
        };
    }

    private void ResetHeroUi()
    {
        HeroTitleLabel.Text = string.Empty;
        HeroPickLabel.Text = "Today's Pick";
        HeroScoreChip.IsVisible = false;
        HeroTypeChip.IsVisible = false;
        HeroSeasonChip.IsVisible = false;
        HeroEpsChip.IsVisible = false;
        HeroSynopsisLabel.IsVisible = false;

        HeroBannerImage.Source = null;
        HeroBannerImage.Opacity = 0;
        HeroBannerImage.IsVisible = true;

        HeroBlurView.IsVisible = true;
        HeroBlurView.ImageUrl = null;
    }

    private void RenderDailyPick(DiscoveryItem item)
    {
        if (item == null)
            return;

        _dailyPickItem = item;
#if DEBUG
        RecordSmokeEvent($"pick:{item.ReasonBadge ?? "?"}");
#endif

        var immediateBanner = BuildRemoteImageSource(item.BannerUrl);
        if (immediateBanner != null)
        {
            HeroBannerImage.Source = immediateBanner;
            HeroBannerImage.IsVisible = true;
            HeroBannerImage.Opacity = 1;
#if DEBUG
            RecordSmokeEvent("banner");
#endif
        }
        else
        {
            // BlurHeroView acts as backdrop until the horizontal banner fades in over it
            var posterUrl = !string.IsNullOrWhiteSpace(item.LargeImgUrl) ? item.LargeImgUrl : item.ImgUrl;
            HeroBlurView.ImageUrl = posterUrl;
            HeroBlurView.IsVisible = true;
            HeroBannerImage.Opacity = 0;
            HeroBannerImage.IsVisible = true;

            // Resolve horizontal banner ASAP (disk cache -> direct AniList -> Kitsu)
            var malId = item.Id;
            var isManga = item.IsManga;
            var ct = _loadCts?.Token ?? CancellationToken.None;
            _ = Task.Run(async () =>
            {
                var bannerUrl = await AniListAiringQuery.GetBannerImageUrlAsync(malId, isManga, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(bannerUrl) || ct.IsCancellationRequested)
                {
#if DEBUG
                    RecordSmokeEvent("bannerMiss");
#endif
                    return;
                }

                item.BannerUrl = bannerUrl;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_dailyPickItem == null || _dailyPickItem.Id != malId)
                        return;

                    var bannerSrc = BuildRemoteImageSource(bannerUrl);
                    if (bannerSrc == null)
                        return;

                    HeroBannerImage.Source = bannerSrc;
                    HeroBannerImage.IsVisible = true;
                    HeroBannerImage.Opacity = 1;
#if DEBUG
                    RecordSmokeEvent("banner");
#endif
                });
            }, ct);
        }

        // 1. Title
        HeroTitleLabel.Text = item.Title ?? string.Empty;

        // 2. Section header above the title, then Score > Type > Season > Episodes chips
        HeroPickLabel.Text = "Today's Pick";

        if (item.Score > 0)
        {
            HeroScoreChip.Text = $"★ {item.Score:0.00}";
            HeroScoreChip.IsVisible = true;
        }
        else
        {
            HeroScoreChip.IsVisible = false;
        }

        if (!string.IsNullOrWhiteSpace(item.Type))
        {
            HeroTypeChip.Text = item.Type.ToUpperInvariant();
            HeroTypeChip.IsVisible = true;
        }
        else
        {
            HeroTypeChip.IsVisible = false;
        }

        var seasonText = BuildSeasonLabel(item);
        if (!string.IsNullOrWhiteSpace(seasonText))
        {
            HeroSeasonChip.Text = seasonText.ToUpperInvariant();
            HeroSeasonChip.IsVisible = true;
        }
        else
        {
            HeroSeasonChip.IsVisible = false;
        }

        if (item.AllEpisodes > 0 && !string.Equals(item.Type, "Movie", StringComparison.OrdinalIgnoreCase))
        {
            HeroEpsChip.Text = item.AllEpisodes == 1 ? "1 EP" : $"{item.AllEpisodes} EPS";
            HeroEpsChip.IsVisible = true;
        }
        else
        {
            HeroEpsChip.IsVisible = false;
        }

        // 3. Synopsis (2 lines)
        if (!string.IsNullOrWhiteSpace(item.Synopsis))
        {
            HeroSynopsisLabel.Text = item.Synopsis;
            HeroSynopsisLabel.IsVisible = true;
        }
        else
        {
            HeroSynopsisLabel.IsVisible = false;
        }
    }

    private static string BuildSeasonLabel(DiscoveryItem item)
    {
        if (item.Year <= 0)
            return string.Empty;

        // Try to derive a season from AirStartDate month
        if (!string.IsNullOrWhiteSpace(item.AirStartDate) &&
            DateTime.TryParse(item.AirStartDate, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var dt))
        {
            var season = dt.Month switch
            {
                1 or 2 or 3   => "Winter",
                4 or 5 or 6   => "Spring",
                7 or 8 or 9   => "Summer",
                _             => "Fall"
            };
            return $"{season} {item.Year}";
        }
        return item.Year.ToString(CultureInfo.InvariantCulture);
    }

    private void RenderDailyGem(DiscoveryItem item)
    {
        if (item == null)
            return;
        _dailyGemItem = item;
#if DEBUG
        RecordSmokeEvent("gem");
#endif
        // Gem is used only for the Rising rail fold-in on mobile; no separate card in new layout.
        SyncGemPresentation();
    }

    private bool GemFoldsIntoRail => _dailyGemItem != null;

    private HomeRail WithGemFirst(HomeRail rail)
    {
        if (rail == null || rail.Id != "rising" || !GemFoldsIntoRail)
            return rail;
        if (rail.Items.Any(i => i.Id == _dailyGemItem.Id))
            return rail;

        var items = new List<DiscoveryItem>(rail.Items.Count + 1) { _dailyGemItem };
        items.AddRange(rail.Items);
        return new HomeRail
        {
            Id = rail.Id,
            Title = rail.Title,
            Subtitle = rail.Subtitle,
            AccentHex = rail.AccentHex,
            DisplayOrder = rail.DisplayOrder,
            IsFromLibrary = rail.IsFromLibrary,
            Items = items
        };
    }

    private void SyncGemPresentation()
    {
        // In the new layout the gem folds into the Rising rail (mobile-only folding).
        if (_rawRisingRail != null && _dailyGemItem != null && _railViews.ContainsKey("rising"))
            ApplyRail(WithGemFirst(_rawRisingRail));
    }

    // ── Rails ───────────────────────────────────────────────────────────────

    private void EnqueueRail(HomeRail rail)
    {
        if (rail == null || rail.Items == null || rail.Items.Count == 0)
            return;

        if (rail.Id == "rising")
        {
            _rawRisingRail = rail;
            if (GemFoldsIntoRail)
                rail = WithGemFirst(rail);
        }

        if (rail.DisplayOrder <= 2 && !_drainingRailQueue)
        {
            ApplyRail(rail);
            return;
        }

        _pendingRailQueue.Enqueue(rail);
        if (_drainingRailQueue)
            return;

        _drainingRailQueue = true;
        MainThread.BeginInvokeOnMainThread(DrainNextQueuedRail);
    }

    private void DrainNextQueuedRail()
    {
        if (_pendingRailQueue.Count == 0)
        {
            _drainingRailQueue = false;
            SyncGemPresentation();
            InitializationRoutines.MarkPrimaryTabReady();
            return;
        }

        // Batch 1 below-the-fold rail per UI turn so each frame stays responsive.
        if (_pendingRailQueue.Count > 0)
            ApplyRail(_pendingRailQueue.Dequeue());

        if (_pendingRailQueue.Count > 0)
            MainThread.BeginInvokeOnMainThread(DrainNextQueuedRail);
        else
        {
            _drainingRailQueue = false;
            SyncGemPresentation();
            InitializationRoutines.MarkPrimaryTabReady();
        }
    }

    private void ApplyRail(HomeRail rail)
    {
        if (rail == null || rail.Items == null || rail.Items.Count == 0)
            return;

        if (_railViews.TryGetValue(rail.Id, out var existing))
        {
            if (existing.Rail?.Items != null &&
                existing.Rail.Items.Count == rail.Items.Count &&
                existing.Rail.Items.Zip(rail.Items, (a, b) => a.Id == b.Id && string.Equals(a.ReasonBadge, b.ReasonBadge, StringComparison.Ordinal)).All(same => same))
            {
                return;
            }
#if DEBUG
            RecordSmokeEvent($"railUpdate:{rail.Id}({rail.Items.Count})");
#endif

            var oldItems = existing.Rail?.Items;
            existing.Rail = rail;
#if !WINDOWS
            if (existing.RailCollection != null)
            {
                existing.RailCollection.ItemsSource = BuildDiscoverRailItems(rail.Items);
                return;
            }
#endif
            var targetCount = Math.Min(Math.Max(existing.RenderedCount, InitialRailCardCount), rail.Items.Count);
            for (int i = 0; i < targetCount; i++)
            {
                var nextItem = rail.Items[i];
                if (i < existing.CardsHost.Children.Count &&
                    existing.CardsHost.Children[i] is AnimePosterCard existingCard &&
                    oldItems != null && i < oldItems.Count && oldItems[i].Id == nextItem.Id)
                {
                    if (!string.Equals(oldItems[i].ReasonBadge, nextItem.ReasonBadge, StringComparison.Ordinal))
                        PopulatePosterCard(existingCard, nextItem, includeTitleOverlay: true);
                }
                else if (i < existing.CardsHost.Children.Count)
                {
                    existing.CardsHost.Children[i] = BuildAppPosterCard(nextItem);
                }
                else
                {
                    existing.CardsHost.Children.Add(BuildAppPosterCard(nextItem));
                }
            }
            while (existing.CardsHost.Children.Count > targetCount)
                existing.CardsHost.Children.RemoveAt(existing.CardsHost.Children.Count - 1);
            existing.RenderedCount = targetCount;
            EnsureRailFillsViewport(existing);
            return;
        }
#if DEBUG
        RecordSmokeEvent($"railPaint:{rail.Id}({rail.Items.Count})");
#endif

        var accent = ThemeColor("EmAccent", "#0066FF");

#if !WINDOWS
        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);
        var railItems = BuildDiscoverRailItems(rail.Items);

        var railCollection = new CollectionView
        {
            HeightRequest = cellHeight + 6d,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal)
            {
                ItemSpacing = 10
            },
            ItemTemplate = CreateDiscoverRailCardTemplate(),
            ItemsSource = railItems
        };

        var titleLabel = new Label
        {
            Text = rail.Title,
            FontFamily = "InterBold",
            FontSize = 17,
            TextColor = ThemeColor("BrushText", "#FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };

        var headerLeft = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            VerticalOptions = LayoutOptions.Center
        };
        var sectionBar = new BoxView
        {
            WidthRequest = 3,
            HeightRequest = 18,
            CornerRadius = 2,
            VerticalOptions = LayoutOptions.Center
        };
        sectionBar.SetDynamicResource(BoxView.ColorProperty, "EmAccent");
        headerLeft.Add(sectionBar, 0, 0);
        headerLeft.Add(titleLabel, 1, 0);

        var root = new VerticalStackLayout
        {
            Spacing = 9,
            Children = { headerLeft, railCollection }
        };

        var state = new RailRenderState
        {
            Root = root,
            RailCollection = railCollection,
            Rail = rail,
            RenderedCount = railItems.Count
        };

        _railViews[rail.Id] = state;
        if (rail.Id == "continue")
            ContinueHost.Children.Add(root);
        else
            InsertRailSorted(root);
#else
        var cardsHost = new HorizontalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(0, 2, 0, 4)
        };
        var initialCount = Math.Min(InitialRailCardCount, rail.Items.Count);
        for (int i = 0; i < initialCount; i++)
            cardsHost.Children.Add(BuildAppPosterCard(rail.Items[i]));

        var hScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = cardsHost
        };

        var titleLabel = new Label
        {
            Text = rail.Title,
            FontFamily = "InterBold",
            FontSize = 17,
            TextColor = ThemeColor("BrushText", "#FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };

        var headerLeft = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10,
            VerticalOptions = LayoutOptions.Center
        };
        var sectionBar = new BoxView
        {
            WidthRequest = 3,
            HeightRequest = 18,
            CornerRadius = 2,
            VerticalOptions = LayoutOptions.Center
        };
        sectionBar.SetDynamicResource(BoxView.ColorProperty, "EmAccent");
        headerLeft.Add(sectionBar, 0, 0);
        headerLeft.Add(titleLabel, 1, 0);

        var root = new VerticalStackLayout
        {
            Spacing = 9,
            Children = { headerLeft, hScroll }
        };

        var state = new RailRenderState
        {
            Root = root,
            CardsHost = cardsHost,
            Scroll = hScroll,
            Rail = rail,
            RenderedCount = initialCount
        };

        hScroll.Scrolled += (_, args) =>
        {
            if (state.RenderedCount >= state.Rail.Items.Count || state.Appending)
                return;

            var viewportW = hScroll.Width > 0 ? hScroll.Width : 360;
            if (args.ScrollX + viewportW >= hScroll.ContentSize.Width - 260)
                AppendNextRailCards(state, IncrementalRailCardBatch);
        };

        hScroll.SizeChanged += (_, _) => EnsureRailFillsViewport(state);
        AttachDesktopCarouselHandlers(hScroll, state);

        _railViews[rail.Id] = state;
        if (rail.Id == "continue")
            ContinueHost.Children.Add(root);
        else
            InsertRailSorted(root);
        EnsureRailFillsViewport(state);
#endif
    }

#if WINDOWS
    internal bool TryScrollFocusedOrVisibleRail(int direction)
    {
        if (direction == 0 || _railViews.Count == 0)
            return false;

        RailRenderState target = _hoveredRail;
        if (target == null || target.Scroll == null || !_railViews.ContainsValue(target))
        {
            var scrollY = MainScroll?.ScrollY ?? 0;
            target = _railViews.Values
                .Where(r => r.Root != null && r.Scroll != null && r.Scroll.ContentSize.Width > r.Scroll.Width + 4)
                .OrderBy(r =>
                {
                    var y = r.Root.Y + (RailsHost?.Y ?? 0);
                    return y + r.Root.Height < scrollY ? double.MaxValue / 2 + Math.Abs(scrollY - y) : Math.Abs(y - scrollY);
                })
                .FirstOrDefault();
        }

        if (target?.Scroll?.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer sv || sv.ScrollableWidth <= 1)
            return false;

        var step = Math.Max(280d, sv.ViewportWidth * 0.45d);
        var nextX = Math.Clamp(sv.HorizontalOffset + direction * step, 0d, sv.ScrollableWidth);
        sv.ChangeView(nextX, null, null, disableAnimation: false);
        return true;
    }

    private void AttachDesktopCarouselHandlers(ScrollView hScroll, RailRenderState state = null)
    {
        if (hScroll == null)
            return;

        void Hook()
        {
            if (hScroll.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer sv)
                return;

            sv.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.HorizontalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
            sv.HorizontalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
            sv.IsVerticalRailEnabled = false;
            sv.IsHorizontalRailEnabled = false;
            sv.IsHorizontalScrollChainingEnabled = false;
            sv.IsVerticalScrollChainingEnabled = true;

            // Mouse drag: WinUI only pans on touch by default, so the shelf could not be dragged
            // with the pointer even though that is the obvious gesture on desktop. TranslateX
            // manipulations also cover the mouse, and the delta is applied to the offset the
            // gesture started from so the rail follows the pointer exactly.
            sv.ManipulationMode = Microsoft.UI.Xaml.Input.ManipulationModes.TranslateX;
            double manipulationStartOffset = 0;

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.ManipulationStartingEvent,
                new Microsoft.UI.Xaml.Input.ManipulationStartingEventHandler((_, _) =>
                {
                    manipulationStartOffset = sv.HorizontalOffset;
                }), handledEventsToo: true);

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.ManipulationDeltaEvent,
                new Microsoft.UI.Xaml.Input.ManipulationDeltaEventHandler((_, args) =>
                {
                    if (sv.ScrollableWidth <= 0 || Math.Abs(args.Cumulative.Translation.X) <= 6)
                        return;
                    var target = Math.Clamp(manipulationStartOffset - args.Cumulative.Translation.X,
                        0d, sv.ScrollableWidth);
                    sv.ChangeView(target, null, null, disableAnimation: true);
                    _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                    args.Handled = true;
                }), handledEventsToo: true);

            bool isPointerDown = false;
            bool isDragging = false;
            double dragStartX = 0;
            double dragStartOffset = 0;

            sv.PointerEntered += (_, _) =>
            {
                if (state != null)
                    _hoveredRail = state;
            };
            sv.PointerExited += (_, _) =>
            {
                if (state != null && ReferenceEquals(_hoveredRail, state))
                    _hoveredRail = null;
            };

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
            {
                try
                {
                    var props = args.GetCurrentPoint(sv)?.Properties;
                    if (props == null)
                        return;

                    var shiftDown = Microsoft.UI.Input.InputKeyboardSource
                        .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

                    if (props.IsHorizontalMouseWheel || shiftDown)
                    {
                        if (sv.ScrollableWidth > 1)
                        {
                            var delta = props.MouseWheelDelta;
                            var targetX = Math.Clamp(sv.HorizontalOffset - delta * 0.9d, 0d, sv.ScrollableWidth);
                            sv.ChangeView(targetX, null, null, disableAnimation: true);
                            args.Handled = true;
                        }
                        return;
                    }

                    if (MainScroll?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer mainSv && mainSv.ScrollableHeight > 1)
                    {
                        var deltaY = -props.MouseWheelDelta * 0.9d;
                        var nextY = Math.Clamp(mainSv.VerticalOffset + deltaY, 0d, mainSv.ScrollableHeight);
                        mainSv.ChangeView(null, nextY, null, disableAnimation: false);
                        args.Handled = true;
                    }
                }
                catch { }
            }), handledEventsToo: true);

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
                {
                    var pt = args.GetCurrentPoint(sv);
                    if (pt?.Properties?.IsLeftButtonPressed != true)
                        return;
                    isPointerDown = true;
                    isDragging = false;
                    dragStartX = pt.Position.X;
                    dragStartOffset = sv.HorizontalOffset;
                }), handledEventsToo: true);

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
                {
                    if (!isPointerDown)
                        return;
                    var pt = args.GetCurrentPoint(sv);
                    if (pt?.Properties?.IsLeftButtonPressed != true)
                    {
                        isPointerDown = false;
                        isDragging = false;
                        return;
                    }

                    var dx = pt.Position.X - dragStartX;
                    if (!isDragging && Math.Abs(dx) > 8d)
                    {
                        isDragging = true;
                        sv.CapturePointer(args.Pointer);
                        // The card's Tapped is raised by the child before this parent handler
                        // ever sees the release, so marking the suppression on release is too
                        // late: the drag had already opened the details page. Mark it here,
                        // the instant the drag is recognised.
                        _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                    }

                    if (isDragging && sv.ScrollableWidth > 0)
                    {
                        var nextX = Math.Clamp(dragStartOffset - dx, 0d, sv.ScrollableWidth);
                        sv.ChangeView(nextX, null, null, disableAnimation: true);
                        args.Handled = true;
                    }

                    if (isDragging)
                    {
                        // Keep the window alive for as long as the drag lasts: the long-press
                        // recognizer fires half a second into the gesture, while the pointer is
                        // still down, and without this it opened the poster options sheet in
                        // the middle of scrolling the rail.
                        _suppressCardTapUntilTick = Environment.TickCount64 + 400;
                        args.Handled = true;
                    }
                }), handledEventsToo: true);

            void EndDrag(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
            {
                if (!isPointerDown)
                    return;
                if (isDragging)
                {
                    _suppressCardTapUntilTick = Environment.TickCount64 + 350;
                    try { sv.ReleasePointerCapture(args.Pointer); } catch { }
                    args.Handled = true;
                }
                isPointerDown = false;
                isDragging = false;
            }

            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), handledEventsToo: true);
            sv.AddHandler(Microsoft.UI.Xaml.UIElement.PointerCanceledEvent,
                new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), handledEventsToo: true);
        }

        if (hScroll.Handler != null)
            Hook();
        else
            hScroll.HandlerChanged += (_, _) => Hook();
    }
#endif

    private void EnsureRailFillsViewport(RailRenderState state)
    {
        if (state == null || state.Rail?.Items == null || state.RenderedCount >= state.Rail.Items.Count)
            return;

        var viewportW = state.Scroll?.Width > 0 ? state.Scroll.Width : (MainScroll?.Width > 0 ? MainScroll.Width : 0);
        if (viewportW <= 0)
            return;

        var cardStep = Math.Round(AnimePosterGrid.DefaultCellHeight * AnimePosterGrid.PosterAspect) + 10d;
        // Only what the viewport can show (plus a small margin): the rest is appended on scroll.
        var needed = (int)Math.Ceiling((viewportW + 60d) / cardStep);
        if (needed > state.RenderedCount)
            AppendNextRailCards(state, needed - state.RenderedCount);
    }

    private void AppendNextRailCards(RailRenderState state, int batchSize)
    {
        if (state == null || state.Appending || state.Rail?.Items == null)
            return;
        if (state.RenderedCount >= state.Rail.Items.Count)
            return;

        state.Appending = true;
        try
        {
            var end = Math.Min(state.Rail.Items.Count, state.RenderedCount + batchSize);
            for (int i = state.RenderedCount; i < end; i++)
                state.CardsHost.Children.Add(BuildAppPosterCard(state.Rail.Items[i]));
            state.RenderedCount = end;
        }
        finally
        {
            state.Appending = false;
        }
    }

    private void InsertRailSorted(VerticalStackLayout railRoot)
    {
        var orderedRoots = _railViews.Values
            .Where(v => v.Rail.Id != "continue")
            .OrderBy(v => v.Rail.DisplayOrder)
            .Select(v => v.Root)
            .ToList();
        var targetIndex = orderedRoots.IndexOf(railRoot);
        if (targetIndex < 0 || targetIndex >= RailsHost.Children.Count)
            RailsHost.Children.Add(railRoot);
        else
            RailsHost.Children.Insert(targetIndex, railRoot);
    }

#if !WINDOWS
    private DataTemplate CreateDiscoverRailCardTemplate() => new(() =>
    {
        var posterCard = new AnimePosterCard
        {
            QuickStepEnabled = false,
            CornerRadius = 10,
            TitleOverlay = true,
            BadgeVisible = true
        };
        posterCard.SetBinding(VisualElement.WidthRequestProperty, nameof(DiscoverRailCardItem.CardWidth));
        posterCard.SetBinding(VisualElement.HeightRequestProperty, nameof(DiscoverRailCardItem.CardHeight));
        posterCard.SetBinding(AnimePosterCard.PosterUrlProperty, nameof(DiscoverRailCardItem.PosterUrl));
        posterCard.SetBinding(AnimePosterCard.TitleProperty, nameof(DiscoverRailCardItem.Title));
        posterCard.SetBinding(AnimePosterCard.TypeTagProperty, nameof(DiscoverRailCardItem.TypeTag));
        posterCard.SetBinding(AnimePosterCard.ScoreTagProperty, nameof(DiscoverRailCardItem.ScoreTag));
        posterCard.SetBinding(AnimePosterCard.SeasonTagProperty, nameof(DiscoverRailCardItem.SeasonTag));
        posterCard.SetBinding(AnimePosterCard.BottomAirTagProperty, nameof(DiscoverRailCardItem.BottomAirTag));
        posterCard.SetBinding(AnimePosterCard.BadgeAccentProperty, nameof(DiscoverRailCardItem.BadgeAccent));
        posterCard.SetBinding(AnimePosterCard.BadgeAccentColorProperty, nameof(DiscoverRailCardItem.BadgeAccentColor));
        posterCard.SetBinding(AnimePosterCard.BadgeMainProperty, nameof(DiscoverRailCardItem.BadgeMain));

        posterCard.LongPressed += async (s, _) =>
        {
            if (s is AnimePosterCard c && c.BindingContext is DiscoverRailCardItem cardItem)
                await HandleCardLongPressAsync(cardItem.Item, cardItem.Vm);
        };

        var cardTap = new TapGestureRecognizer();
        cardTap.Tapped += async (s, _) =>
        {
            if (Environment.TickCount64 < _suppressCardTapUntilTick)
                return;
            if (s is AnimePosterCard c && c.BindingContext is DiscoverRailCardItem cardItem)
                await NavigateToDetailsAsync(cardItem.Item);
        };
        posterCard.GestureRecognizers.Add(cardTap);
        return posterCard;
    });

    private List<DiscoverRailCardItem> BuildDiscoverRailItems(IReadOnlyList<DiscoveryItem> items)
    {
        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);
        var list = new List<DiscoverRailCardItem>(items.Count);

        foreach (var item in items)
        {
            var vm = AnimeItemFactory.CreateFromDiscovery(item);
            if (vm != null && (vm.Airing || string.Equals(item.ReasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase) || vm.MyStatus == AnimeStatus.Watching))
                vm.RefreshTimeTillNextAirInBackground();

            var reasonOverride = BuildContinueBadgeTag(item.ReasonBadge);
            var bottomAirTag = reasonOverride
                ?? (!string.IsNullOrWhiteSpace(vm?.BottomAirTag) ? vm.BottomAirTag : null);

            var accentColor = !string.IsNullOrWhiteSpace(vm?.LibraryBadgeAccentColor) &&
                              Color.TryParse(vm.LibraryBadgeAccentColor, out var parsedColor)
                ? parsedColor
                : Colors.White;

            var cardItem = new DiscoverRailCardItem
            {
                Item = item,
                Vm = vm,
                CardWidth = cellWidth,
                CardHeight = cellHeight,
                PosterUrl = vm?.ImgUrl ?? item.ImgUrl,
                Title = item.Title ?? string.Empty,
                TypeTag = !string.IsNullOrWhiteSpace(vm?.TypeTag) ? vm.TypeTag : (Settings.ShowFormatTag ? item.Type : null),
                ScoreTag = !string.IsNullOrWhiteSpace(vm?.CardScore)
                    ? vm.CardScore
                    : (Settings.PosterScoreDisplay == 0 && item.Score > 0 ? item.Score.ToString("0.00", CultureInfo.InvariantCulture) : null),
                SeasonTag = vm?.SeasonTag,
                BottomAirTag = bottomAirTag,
                BadgeAccent = vm?.LibraryBadgeAccent,
                BadgeAccentColor = accentColor,
                BadgeMain = vm?.LibraryBadgeMain
            };

            if (vm != null)
            {
                PropertyChangedEventHandler handler = (_, args) =>
                {
                    if (args.PropertyName == nameof(AnimeItemViewModel.BottomAirTag) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccent) ||
                        args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccentColor))
                    {
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            cardItem.BottomAirTag = reasonOverride
                                ?? (!string.IsNullOrWhiteSpace(vm.BottomAirTag) ? vm.BottomAirTag : null);
                            cardItem.BadgeAccent = vm.LibraryBadgeAccent;
                            cardItem.BadgeMain = vm.LibraryBadgeMain;
                            if (!string.IsNullOrWhiteSpace(vm.LibraryBadgeAccentColor) &&
                                Color.TryParse(vm.LibraryBadgeAccentColor, out var updatedColor))
                            {
                                cardItem.BadgeAccentColor = updatedColor;
                            }
                            cardItem.NotifyAllChanged();
                        });
                    }
                };
                vm.PropertyChanged += handler;
                _vmSubscriptions.Add((vm, handler));
            }

            list.Add(cardItem);
        }

        return list;
    }
#endif

    private View BuildAppPosterCard(DiscoveryItem item)
    {
        var posterHeight = AnimePosterGrid.DefaultCellHeight;
        var cellWidth = Math.Round(posterHeight * AnimePosterGrid.PosterAspect);
        var cellHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        var posterCard = new AnimePosterCard
        {
            IsStandalone = true,
            QuickStepEnabled = false,
            CornerRadius = 10,
            WidthRequest = cellWidth,
            HeightRequest = cellHeight,
            TitleOverlay = true,
            BadgeVisible = true
        };
        PopulatePosterCard(posterCard, item, includeTitleOverlay: true);

        posterCard.LongPressed += async (_, ctx) => await HandleCardLongPressAsync(item, ctx as AnimeItemViewModel);

        var cardTap = new TapGestureRecognizer();
        cardTap.Tapped += async (_, _) =>
        {
            if (Environment.TickCount64 < _suppressCardTapUntilTick)
                return;
            await NavigateToDetailsAsync(item);
        };
        posterCard.GestureRecognizers.Add(cardTap);

        return posterCard;
    }

    private void PopulatePosterCard(AnimePosterCard posterCard, DiscoveryItem item, bool includeTitleOverlay)
    {
        var vm = AnimeItemFactory.CreateFromDiscovery(item);
        if (vm != null && (vm.Airing || string.Equals(item.ReasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase) || vm.MyStatus == AnimeStatus.Watching))
            vm.RefreshTimeTillNextAirInBackground();

        // Continue Watching carries its own priority badge ("EP 12 new", "All watched"); it
        // wins over the generic countdown so the new episode is what the card shouts about.
        var reasonOverride = BuildContinueBadgeTag(item.ReasonBadge);
        var bottomAirTag = reasonOverride
            ?? (!string.IsNullOrWhiteSpace(vm?.BottomAirTag) ? vm.BottomAirTag : null);

        var accentColor = !string.IsNullOrWhiteSpace(vm?.LibraryBadgeAccentColor) &&
                          Color.TryParse(vm.LibraryBadgeAccentColor, out var parsedColor)
            ? parsedColor
            : Colors.White;

        posterCard.BindingContext = vm;
        posterCard.PosterUrl = vm?.ImgUrl ?? item.ImgUrl;
        posterCard.Title = item.Title ?? string.Empty;
        posterCard.TitleOverlay = includeTitleOverlay;
        posterCard.TypeTag = !string.IsNullOrWhiteSpace(vm?.TypeTag) ? vm.TypeTag : (Settings.ShowFormatTag ? item.Type : null);
        posterCard.ScoreTag = !string.IsNullOrWhiteSpace(vm?.CardScore)
            ? vm.CardScore
            : (Settings.PosterScoreDisplay == 0 && item.Score > 0 ? item.Score.ToString("0.00", CultureInfo.InvariantCulture) : null);
        posterCard.SeasonTag = vm?.SeasonTag;
        posterCard.BottomAirTag = bottomAirTag;
        posterCard.BadgeVisible = true;
        posterCard.BadgeAccent = vm?.LibraryBadgeAccent;
        posterCard.BadgeAccentColor = accentColor;
        posterCard.BadgeMain = vm?.LibraryBadgeMain;

        if (vm != null)
        {
            PropertyChangedEventHandler handler = (_, args) =>
            {
                if (args.PropertyName == nameof(AnimeItemViewModel.BottomAirTag) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccent) ||
                    args.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeAccentColor))
                {
                    MainThread.BeginInvokeOnMainThread(() => SyncPosterCardFromVm(posterCard, vm, reasonOverride));
                }
            };
            vm.PropertyChanged += handler;
            _vmSubscriptions.Add((vm, handler));
        }
    }

    private void ClearVmSubscriptions()
    {
        foreach (var (vm, handler) in _vmSubscriptions)
            vm.PropertyChanged -= handler;
        _vmSubscriptions.Clear();
    }

    private static string BuildContinueBadgeTag(string reasonBadge)
    {
        if (string.IsNullOrWhiteSpace(reasonBadge))
            return null;
        if (string.Equals(reasonBadge, "Airing today", StringComparison.OrdinalIgnoreCase))
            return "● Airing today";
        if (string.Equals(reasonBadge, "All watched", StringComparison.OrdinalIgnoreCase))
            return "● All watched";
        if (reasonBadge.StartsWith("New EP ", StringComparison.Ordinal))
            return "● " + reasonBadge;
        return null;
    }

    private static void SyncPosterCardFromVm(AnimePosterCard card, AnimeItemViewModel vm, string reasonOverride)
    {
        if (card == null || vm == null)
            return;

        card.BottomAirTag = reasonOverride
            ?? (!string.IsNullOrWhiteSpace(vm.BottomAirTag) ? vm.BottomAirTag : null);
        card.BadgeAccent = vm.LibraryBadgeAccent;
        card.BadgeMain = vm.LibraryBadgeMain;
        if (!string.IsNullOrWhiteSpace(vm.LibraryBadgeAccentColor) &&
            Color.TryParse(vm.LibraryBadgeAccentColor, out var accentColor))
        {
            card.BadgeAccentColor = accentColor;
        }
    }

    private async Task HandleCardLongPressAsync(DiscoveryItem item, AnimeItemViewModel vm)
    {
        if (item == null)
            return;

        // A long press that lands in the middle of a horizontal drag is not a request for the
        // options sheet: the rail is being scrolled.
        if (Environment.TickCount64 < _suppressCardTapUntilTick)
            return;

        var rows = new List<OptionsSheetItem>
        {
            new("Open details", "icon_anime")
        };

        if (vm != null && vm.IsOnMyList && vm.IncrementEpsVisibility)
            rows.Add(new("Mark +1 episode", "icon_episodes"));

        if (vm != null)
            rows.Add(new("Open in browser", "icon_search"));

        var picked = await OptionsSheetHost.PickAsync(item.Title, null, rows);
        if (string.IsNullOrEmpty(picked))
            return;

        if (picked == "Open details")
            await NavigateToDetailsAsync(item);
        else if (picked == "Mark +1 episode" && vm != null)
            vm.IncrementWatchedCommand.Execute(null);
        else if (picked == "Open in browser" && vm != null)
            vm.OpenInMALCommand.Execute(null);
    }

    private async Task NavigateToDetailsAsync(DiscoveryItem item)
    {
        if (item == null || item.Id <= 0)
            return;

        try
        {
            var args = new AnimeDetailsPageNavigationArgs(
                item.Id,
                item.Title ?? string.Empty,
                null,
                null,
                null)
            {
                AnimeMode = !item.IsManga,
                Source = PageIndex.PageDiscover
            };

            var qs = item.IsManga ? "&manga=true" : "";
            await MauiDetailsNavigationHandoff.NavigateAsync(
                $"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? string.Empty)}{qs}",
                args);
        }
        catch
        {
        }
    }

    // ── Tap Handlers ─────────────────────────────────────────────────────────

    private async void OnHeroTapped(object sender, EventArgs e)
    {
        await NavigateToDetailsAsync(_dailyPickItem);
    }

    private async void OnSearchTapped(object sender, EventArgs e)
    {
        try { await Shell.Current.GoToAsync("search"); } catch { }
    }

    private async void OnUpcomingAllTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        try { await Shell.Current.GoToAsync("calendar?mode=global"); } catch { }
    }

    private async void OnUpcomingMineTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        try { await Shell.Current.GoToAsync("calendar?mode=mine"); } catch { }
    }

    private async void OnRandomAnimeTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await JumpToRandomAsync(false);
    }

    private async void OnRandomMangaTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await JumpToRandomAsync(true);
    }

    private async void OnRandomFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        var picked = await OptionsSheetHost.PickAsync("Random Roulette Filters", null, new[]
        {
            new OptionsSheetItem("Anime filters", "icon_anime"),
            new OptionsSheetItem("Manga filters", "icon_search")
        });
        if (picked == "Anime filters")
            await RandomDiscoveryService.EditFilterAsync(false);
        else if (picked == "Manga filters")
            await RandomDiscoveryService.EditFilterAsync(true);
    }

    private async void OnRandomAnimeFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await RandomDiscoveryService.EditFilterAsync(false);
    }

    private async void OnRandomMangaFiltersTapped(object sender, EventArgs e)
    {
        if (Environment.TickCount64 < _suppressCardTapUntilTick) return;
        await RandomDiscoveryService.EditFilterAsync(true);
    }

    private async Task JumpToRandomAsync(bool manga)
    {
        if (_toolBusy)
            return;
        _toolBusy = true;
        ToolSpinner.IsRunning = true;
        try
        {
            var item = await RandomDiscoveryService.PickRandomAsync(manga);
            if (item == null)
            {
                await OptionsSheetHost.ConfirmAsync("", "Nothing matched those filters.", "OK");
                return;
            }
            var qs = manga ? "&manga=true&random=true" : "&random=true";
            await MauiDetailsNavigationHandoff.NavigateAsync(
                $"animedetails?id={item.Id}&title={Uri.EscapeDataString(item.Title ?? "")}{qs}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
            ToolSpinner.IsRunning = false;
        }
    }

    private async void OnSeasonThemesTapped(object sender, EventArgs e)
    {
        if (_toolBusy || Environment.TickCount64 < _suppressCardTapUntilTick)
            return;
        _toolBusy = true;
        try
        {
            var now = SeasonYearSelector.AiringSeasonNow();
            await Shell.Current.GoToAsync(
                $"seasonthemes?year={DateTime.UtcNow.Year}&season={SeasonYearSelector.SeasonName(now).ToLowerInvariant()}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
        }
    }

    private async void OnRandomThemeTapped(object sender, EventArgs e)
    {
        if (_toolBusy || Environment.TickCount64 < _suppressCardTapUntilTick)
            return;
        _toolBusy = true;
        ToolSpinner.IsRunning = true;
        try
        {
            var theme = await AnimeThemesHelper.GetRandomThemeAsync();
            if (string.IsNullOrEmpty(theme?.Url))
            {
                await OptionsSheetHost.ConfirmAsync("", "AnimeThemes returned no theme.", "OK");
                return;
            }

            var animeName = await AnimeThemesHelper.GetAnimeNameAsync(theme.AnimeSlug);
            await Shell.Current.GoToAsync(
                $"randomtheme?slug={Uri.EscapeDataString(theme.AnimeSlug ?? "")}" +
                $"&anime={Uri.EscapeDataString(animeName ?? "")}" +
                $"&song={Uri.EscapeDataString(theme.SongTitle ?? "")}" +
                $"&slot={Uri.EscapeDataString(theme.Type + " " + theme.Sequence)}" +
                $"&url={Uri.EscapeDataString(theme.Url)}");
        }
        catch
        {
        }
        finally
        {
            _toolBusy = false;
            ToolSpinner.IsRunning = false;
        }
    }
}
