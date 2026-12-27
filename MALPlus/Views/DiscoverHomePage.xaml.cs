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

public partial class DiscoverHomePage : ContentPage, IPullToRefreshHost
{
    public PullToRefreshIndicator PullRefreshHost => PullRefresh;
    private sealed class RailRenderState
    {
        public VerticalStackLayout Root { get; init; }
        public HorizontalStackLayout CardsHost { get; init; }
        public ScrollView Scroll { get; init; }
        public CollectionView RailCollection { get; init; }
#if ANDROID
        public MALPlus.Platforms.Android.Cards.NativeHorizontalRailAdapter NativeRailAdapter { get; set; }
        public MALPlus.Platforms.Android.Cards.NativeHorizontalSpacingDecoration NativeRailSpacing { get; set; }
        public List<DiscoverRailCardItem> NativeItems { get; set; }
#endif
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

        public void NotifyTagChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BottomAirTag)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeAccent)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeAccentColor)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeMain)));
        }

        public void NotifySizeChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardWidth)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardHeight)));
        }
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

    private const string IconicAnimeCoverUrl = "https://cdn.myanimelist.net/images/anime/1208/94745l.jpg"; // Fullmetal Alchemist: Brotherhood
    private const string IconicMangaCoverUrl = "https://cdn.myanimelist.net/images/manga/1/157897l.jpg";  // Berserk

#if WINDOWS
    private ScrollView _exploreScroll;
    private Label _winBentoAiringCount;
    private Grid _winBentoCalendarFan;
    private Border _winBentoCalPosterFrame1;
    private Image _winBentoCalPoster1;
    private Border _winBentoCalPosterFrame2;
    private Image _winBentoCalPoster2;
    private Border _winBentoCalPosterFrame3;
    private Image _winBentoCalPoster3;
    private Image _winBentoRouletteAnimePoster;
    private Image _winBentoRouletteMangaPoster;
    private Grid _bentoEqBarsWindows;
#endif

    public DiscoverHomePage()
    {
        InitializeComponent();
        PullRefresh?.Attach(
            scrollView: MainScroll,
            refreshAsync: () => LoadFeedAsync(forceRefresh: true),
            topInsetProvider: GetTopInsetDp,
            canStartProvider: () => _heroAdjustmentsActive && !_isLoading);
        StartupTrace.TryMarkOnce("discover-ctor");
        if (HeroBannerImage != null)
        {
            HeroBannerImage.ImageCommitted += () =>
            {
                _heroPainted = true;
                TryMarkDiscoverReady();
            };
        }
#if WINDOWS
        if (WinExploreHost != null &&
            Resources.TryGetValue("WinExploreTemplate", out var tplObj) &&
            tplObj is DataTemplate winExploreTemplate &&
            winExploreTemplate.CreateContent() is View winExploreView)
        {
            WinExploreHost.Content = winExploreView;
            _exploreScroll = winExploreView as ScrollView ?? winExploreView.FindByName<ScrollView>("ExploreScroll");
            _winBentoAiringCount = winExploreView.FindByName<Label>("WinBentoAiringCount");
            _winBentoCalendarFan = winExploreView.FindByName<Grid>("WinBentoCalendarFan");
            _winBentoCalPosterFrame1 = winExploreView.FindByName<Border>("WinBentoCalPosterFrame1");
            _winBentoCalPoster1 = winExploreView.FindByName<Image>("WinBentoCalPoster1");
            _winBentoCalPosterFrame2 = winExploreView.FindByName<Border>("WinBentoCalPosterFrame2");
            _winBentoCalPoster2 = winExploreView.FindByName<Image>("WinBentoCalPoster2");
            _winBentoCalPosterFrame3 = winExploreView.FindByName<Border>("WinBentoCalPosterFrame3");
            _winBentoCalPoster3 = winExploreView.FindByName<Image>("WinBentoCalPoster3");
            _winBentoRouletteAnimePoster = winExploreView.FindByName<Image>("WinBentoRouletteAnimePoster");
            _winBentoRouletteMangaPoster = winExploreView.FindByName<Image>("WinBentoRouletteMangaPoster");
            _bentoEqBarsWindows = winExploreView.FindByName<Grid>("BentoEqBarsWindows");
        }
#endif
        if (BentoRouletteMangaPoster != null)
            BentoRouletteMangaPoster.Source = BuildRemoteImageSource(IconicMangaCoverUrl);
        if (BentoRouletteAnimePoster != null)
            BentoRouletteAnimePoster.Source = BuildRemoteImageSource(IconicAnimeCoverUrl);
#if WINDOWS
        if (_winBentoRouletteMangaPoster != null)
            _winBentoRouletteMangaPoster.Source = BuildRemoteImageSource(IconicMangaCoverUrl);
        if (_winBentoRouletteAnimePoster != null)
            _winBentoRouletteAnimePoster.Source = BuildRemoteImageSource(IconicAnimeCoverUrl);
#endif
#if WINDOWS
        // The Explore rail scrolls sideways exactly like a poster shelf, so it needs the same
        // wheel/drag handling (and the same "a drag is not a tap" guard).
        AttachDesktopCarouselHandlers(_exploreScroll);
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

    // Season OP/ED equalizer: single repeating Animation driving ScaleY across all
    // bars at ~30fps (1 callback total instead of 14 ScaleYTo loops/TaskCompletionSources).
    private const string BentoEqAnimationName = "BentoEqPulse";
    private List<BoxView> _eqBars;
    private Grid _eqHost;
    private double[] _eqPhases;
    private double[] _eqSpeeds;

    private void StartBentoEqAnimation()
    {
        StopBentoEqAnimation();
        _eqHost ??=
#if WINDOWS
            _bentoEqBarsWindows;
#else
            BentoEqBarsMobile;
#endif
        _eqBars ??= CollectBentoEqBars();
        if (_eqHost == null || _eqBars.Count == 0)
            return;

        if (_eqPhases == null || _eqPhases.Length != _eqBars.Count)
        {
            var rnd = new Random(7919);
            _eqPhases = new double[_eqBars.Count];
            _eqSpeeds = new double[_eqBars.Count];
            for (int i = 0; i < _eqBars.Count; i++)
            {
                _eqBars[i].AnchorY = 1;
                _eqPhases[i] = rnd.NextDouble() * Math.PI * 2d;
                _eqSpeeds[i] = 2d + (i % 3); // integer cycles per loop for seamless wrap
            }
        }

        var anim = new Animation(v =>
        {
            var angle = v * Math.PI * 2d;
            for (int i = 0; i < _eqBars.Count; i++)
            {
                var wave = 0.5d + 0.5d * Math.Sin(angle * _eqSpeeds[i] + _eqPhases[i]);
                _eqBars[i].ScaleY = 0.40d + wave * 0.60d;
            }
        }, 0d, 1d);
        anim.Commit(_eqHost, BentoEqAnimationName, rate: 33, length: 2800, repeat: () => true);
    }

    private void StopBentoEqAnimation()
    {
        if (_eqHost != null)
        {
            try { _eqHost.AbortAnimation(BentoEqAnimationName); } catch { }
        }
        if (_eqBars != null)
        {
            foreach (var bar in _eqBars)
            {
                try { bar.ScaleY = 1; } catch { }
            }
        }
    }

    private List<BoxView> CollectBentoEqBars()
    {
        var bars = new List<BoxView>();
        if (_eqHost != null)
            bars.AddRange(_eqHost.Children.OfType<BoxView>());
        return bars;
    }

    protected override void OnDisappearing()
    {
        StopBentoEqAnimation();
        _heroAdjustmentsActive = false;
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        _heroInsetRetry = 0;
        base.OnDisappearing();
    }

}
