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

public partial class DiscoverHomePage : ContentPage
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
        public double CardWidth { get; set; }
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
        var bannerOk = !string.IsNullOrWhiteSpace(HeroBannerImage?.ImageUrl) && HeroBannerImage.Opacity > 0.5;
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

    public DiscoverHomePage()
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

        // The poster zoom chosen in a library list (Ctrl+wheel / Ctrl+Plus)
        // applies to the Discover rails and bento tiles too.
        Settings.PosterGridZoomChanged += () =>
            MainThread.BeginInvokeOnMainThread(() =>
            {
                RefreshRailCardHeights();
                ApplyBentoZoom();
            });
        ApplyBentoZoom();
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
        // Cold-start race: the first feed load can run before the library is
        // hydrated, leaving the hero pick empty for the whole session (the
        // locked pick is not among library-less candidates). Retry once the
        // library is actually available.
        if (_hasLoadedOnce && _dailyPickItem == null && !_isLoading &&
            (ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions?.Count ?? 0) > 0)
        {
            _ = LoadFeedAsync(forceRefresh: false);
        }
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
        StartBentoEqAnimation();
    }

    // Season OP/ED equalizer: animate ScaleY (transform only, no layout
    // passes, no GIF asset — MAUI GIF animation is unreliable on Android
    // and cannot be tinted with the theme accent). AnchorY=1 pins the
    // shrink to the baseline. Runs only while Discover is visible.
    private CancellationTokenSource _eqAnimationCts;
    private List<BoxView> _eqBars;

    private void StartBentoEqAnimation()
    {
        StopBentoEqAnimation();
        _eqBars ??= CollectBentoEqBars();
        if (_eqBars.Count == 0)
            return;
        foreach (var bar in _eqBars)
            bar.AnchorY = 1;
        var cts = _eqAnimationCts = new CancellationTokenSource();
        // One platform-driven animation per bar (ScaleYTo interpolates on
        // vsync): smooth at any frame rate, unlike a Task.Delay loop
        // stepping ScaleY at ~11fps, which read as laggy/jittery.
        for (int i = 0; i < _eqBars.Count; i++)
            _ = AnimateBentoEqBarAsync(_eqBars[i], cts.Token, i);
    }

    private void StopBentoEqAnimation()
    {
        _eqAnimationCts?.Cancel();
        if (_eqBars != null)
        {
            foreach (var bar in _eqBars)
            {
                try { bar.CancelAnimations(); } catch { }
            }
        }
        _eqAnimationCts?.Dispose();
        _eqAnimationCts = null;
    }

    private List<BoxView> CollectBentoEqBars()
    {
        var bars = new List<BoxView>();
        var host = OperatingSystem.IsWindows() ? BentoEqBarsWindows : BentoEqBarsMobile;
        if (host != null)
            bars.AddRange(host.Children.OfType<BoxView>());
        return bars;
    }

    private async Task AnimateBentoEqBarAsync(BoxView bar, CancellationToken token, int index)
    {
        var rnd = new Random(7919 + index * 104729);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var target = 0.45d + rnd.NextDouble() * 0.55d;
                var duration = (uint)(380d + rnd.NextDouble() * 420d);
                await bar.ScaleYTo(target, duration, Easing.SinInOut);
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            try { bar.ScaleY = 1; } catch { }
        }
    }

    protected override void OnDisappearing()
    {
        StopBentoEqAnimation();
        _heroAdjustmentsActive = false;
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        _heroInsetRetry = 0;
        base.OnDisappearing();
    }


    private async void OnPullRefreshing(object sender, EventArgs e)
    {
        await LoadFeedAsync(forceRefresh: true);
    }





}
