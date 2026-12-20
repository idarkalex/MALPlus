using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using MALPlus.XShared.ViewModels;
using MALPlus.Services;

namespace MALPlus.Controls;

/// <summary>
///     The one vertical-poster grid for the whole app: anime list, manga list, search results,
///     Related, Discover, ... They all used to hand-roll a CollectionView + GridItemsLayout and
///     hardcode the cell height, which is why the spacing drifted apart between pages and why
///     cards ended up with a visible gap next to the artwork.
///
///     Here the cell width comes from the width the control actually gets, and the cell height is
///     DERIVED from it through <see cref="PosterAspect" />. A poster therefore always fills its cell
///     exactly, on any screen, and rows are flush with a single <see cref="Spacing" /> between them.
/// </summary>
public partial class AnimePosterGrid : ContentView
{
    /// <summary>Poster aspect (width / height). MAL covers are 2:3.</summary>
    public const double PosterAspect = 2d / 3d;

    /// <summary>
    ///     The single spacing value used by every poster grid in the app. Zero: posters sit edge to
    ///     edge with no gutter and no frame, which is the look that was signed off.
    /// </summary>
    public const double DefaultSpacing = 0d;

    /// <summary>Cards per row. The app is designed around three.</summary>
    public const int DefaultSpan = 3;

    /// <summary>
    ///     Card height the app has always used. It is deliberately NOT derived from the cell width:
    ///     the posters are AspectFill, so the cell crops instead of letterboxing, and 195 is the
    ///     proportion that was signed off.
    /// </summary>
    public const double DefaultCellHeight = 195d;

    /// <summary>
    ///     Target cell width at the persisted poster zoom (75%..150% of the
    ///     144dp list target). Surfaces that build poster cards by hand
    ///     (Discover rails) size from this so their posters measure the same
    ///     as in the library lists at the same zoom.
    /// </summary>
    public static double ZoomedListCellWidth =>
        144d * MALPlus.XShared.Utils.Settings.PosterGridZoom;

    /// <summary>
    ///     True when there is nothing to show, so the host can draw its own empty state (the
    ///     control has no CollectionView.EmptyView to lean on).
    /// </summary>
    public static readonly BindableProperty IsEmptyProperty =
        BindableProperty.Create(nameof(IsEmpty), typeof(bool), typeof(AnimePosterGrid), true,
            propertyChanged: (b, o, n) => ((AnimePosterGrid)b).ItemsView.IsVisible = !(bool)n);

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        private set => SetValue(IsEmptyProperty, value);
    }

    private bool _spanApplied;
    private double _lastWidth = -1;
    private double _lockedMinCardWidth;
    private int _firstVisibleItemIndex;
    private int _firstVisibleRow;
    private bool _isResettingWinLayout;
    private bool _winRowsRebuildNeeded;
    private IEnumerable _logicalItemsSource;
    private ObservableCollection<PosterRow> _winRows;
    private DataTemplate _winRowTemplate;

    private bool UseWinRowGrid => OperatingSystem.IsWindows() && !FixedHeight && !IsDetailedListActive;

    private bool UseNativeAndroidGrid => OperatingSystem.IsAndroid() && CellTemplate == null && !FixedHeight;

    public event Action<int, int> NativeScrolled;

#if ANDROID
    private MALPlus.Platforms.Android.Cards.NativePosterRecyclerAdapter _nativeAdapter;
    private MALPlus.Platforms.Android.Cards.NativeGridSpacingDecoration _nativeSpacingDecoration;
    private NativeScrollForwarder _nativeScrollListener;
    private bool _nativeDecorationAdded;
#endif

    private bool IsDetailedListActive => DetailedListEnabled && MALPlus.XShared.Utils.Settings.PosterListLayoutMode >= 1;

    public int MapVisibleIndexToItemIndex(int visibleIndex)
    {
        if (visibleIndex < 0)
            return visibleIndex;
        return UseWinRowGrid
            ? (visibleIndex + 1) * Math.Max(1, _appliedSpan) - 1
            : visibleIndex;
    }

    public void LockMinimumCardWidth(double minCardWidth)
    {
        if (minCardWidth > 80d)
            _lockedMinCardWidth = minCardWidth;
    }

    public void ClearMinimumCardWidth()
    {
        _lockedMinCardWidth = 0d;
    }

    /// <summary>
    ///     Steps the persisted poster zoom (Ctrl+wheel / Ctrl+Plus/Minus on
    ///     desktop, Settings row everywhere) between round values instead of
    ///     accumulating float drift (1.21, 1.331...). Grids relayout through
    ///     the PosterGridZoomChanged subscription; card chips scale along via
    ///     the width tiers in AnimePosterCard.ApplyCardScale.
    /// </summary>
    private static readonly double[] PosterZoomSteps = { 0.75, 1.0, 1.25, 1.5 };

    /// <summary>
    ///     The factor labelled 100% (default). Physical poster sizes do not
    ///     change per platform — only the tags do: on Windows the 1.25 factor
    ///     reads as 100%, so the steps display as 60/80/100/120; Android keeps
    ///     75/100/125/150 (1.0 = 100%).
    /// </summary>
    public static double DefaultPosterZoom => OperatingSystem.IsWindows() ? 1.25d : 1.0d;

    public static int PosterZoomDisplayPercent(double zoom) =>
        (int)Math.Round(zoom / DefaultPosterZoom * 100d);

    // Debounce burst zoom input (wheel/trackpad notches arrive in flurries):
    // accumulate the target step and apply once the input pauses, so a
    // whole gesture repaints once instead of relayouting per notch.
    private static double _pendingZoomTarget = -1d;
    private static CancellationTokenSource _zoomDebounceCts;

    public static void AdjustPosterZoom(double factor)
    {
        if (factor <= 0 || double.IsNaN(factor))
            return;

        var current = _pendingZoomTarget > 0
            ? _pendingZoomTarget
            : MALPlus.XShared.Utils.Settings.PosterGridZoom;
        double next = current;
        if (factor > 1)
        {
            foreach (var step in PosterZoomSteps)
            {
                if (step > current + 0.001)
                {
                    next = step;
                    break;
                }
            }
            if (next == current)
                next = PosterZoomSteps[PosterZoomSteps.Length - 1];
        }
        else if (factor < 1)
        {
            for (int i = PosterZoomSteps.Length - 1; i >= 0; i--)
            {
                if (PosterZoomSteps[i] < current - 0.001)
                {
                    next = PosterZoomSteps[i];
                    break;
                }
            }
            if (next == current)
                next = PosterZoomSteps[0];
        }

        if (Math.Abs(next - MALPlus.XShared.Utils.Settings.PosterGridZoom) < 0.001 &&
            _pendingZoomTarget < 0)
            return;

        _pendingZoomTarget = next;
        _zoomDebounceCts?.Cancel();
        var cts = _zoomDebounceCts = new CancellationTokenSource();
        var target = next;
        _ = Task.Delay(120, cts.Token).ContinueWith(_ =>
        {
            if (cts.Token.IsCancellationRequested)
                return;
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(() =>
            {
                _pendingZoomTarget = -1d;
                MALPlus.XShared.Utils.Settings.PosterGridZoom = target;
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Resets the poster zoom to the labelled 100% immediately (Ctrl+0).</summary>
    public static void ResetPosterZoom()
    {
        _zoomDebounceCts?.Cancel();
        _pendingZoomTarget = -1d;
        MALPlus.XShared.Utils.Settings.PosterGridZoom = DefaultPosterZoom;
    }

    /// <summary>
    ///     How many upcoming items get their countdown resolved ahead of the scroll.
    ///     A countdown is only free when the series is in the cached airing schedule; the rest cost
    ///     one request each. Resolving just the visible screenful meant everything below it waited
    ///     in the global lookup queue, so the lower rows of a grid showed their date about ten
    ///     seconds late. A window of thirty six covers a long screenful plus what the user
    ///     reaches while the next batch is already in flight.
    /// </summary>
    private const int AirWarmWindow = 24;
    private const int DecodeWarmWindow = 12;

    /// <summary>Index up to which countdowns have been asked for, in grid order.</summary>
    private int _airWarmed;
    private int _airWarmTotal;

    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(AnimePosterGrid),
            default(IEnumerable), propertyChanged: OnItemsSourceChanged);

    private static void OnItemsSourceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var grid = (AnimePosterGrid)bindable;
        if (oldValue is INotifyCollectionChanged oldNotifier)
            oldNotifier.CollectionChanged -= grid.OnItemsSourceCollectionChanged;
        if (newValue is INotifyCollectionChanged newNotifier)
            newNotifier.CollectionChanged += grid.OnItemsSourceCollectionChanged;
        grid._logicalItemsSource = newValue as IEnumerable;
        grid._firstVisibleRow = 0;
        grid._firstVisibleItemIndex = 0;
        if (grid.UseWinRowGrid)
            grid._winRowsRebuildNeeded = true;
        else if (grid.UseNativeAndroidGrid)
        {
#if ANDROID
            grid._nativeAdapter?.SetSource(newValue as IEnumerable);
            if (grid.ItemsView.ItemsSource != null)
                grid.ItemsView.ItemsSource = null;
#endif
        }
        else
            grid.Inner.ItemsSource = newValue as IEnumerable;
        grid._airWarmed = 0;
        grid.ScheduleApplyLayout(force: true);
        grid.WarmAirTimes();
    }

    private void OnItemsSourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        _ccNotifications++;
        if (UseNativeAndroidGrid)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                _airWarmed = 0;
                _firstVisibleItemIndex = 0;
            }
            var nativeCount = CountItems(_logicalItemsSource);
            IsEmpty = nativeCount == 0;
            WarmAirTimes();
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
            _ccResets++;
        else if (e.NewItems != null)
            _ccItemsAdded += e.NewItems.Count;
        if (UseWinRowGrid)
        {
            if (e.Action == NotifyCollectionChangedAction.Add &&
                _spanApplied &&
                !_winRowsRebuildNeeded &&
                _winRows != null &&
                _appliedSpan > 0 &&
                e.NewItems != null &&
                e.NewItems.Count > 0 &&
                e.NewStartingIndex >= 0 &&
                e.NewStartingIndex + e.NewItems.Count == CountItems(_logicalItemsSource))
            {
                AppendWinItems(e.NewItems);
                IsEmpty = false;
            }
            else
            {
                if (UseNativeAndroidGrid)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                _airWarmed = 0;
                _firstVisibleItemIndex = 0;
            }
            var nativeCount = CountItems(_logicalItemsSource);
            IsEmpty = nativeCount == 0;
            WarmAirTimes();
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
                {
                    _airWarmed = 0;
                    _firstVisibleRow = 0;
                    _firstVisibleItemIndex = 0;
                }
                _winRowsRebuildNeeded = true;
                ScheduleApplyLayout(force: true);
            }
            WarmAirTimes();
            return;
        }

        if (UseNativeAndroidGrid)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                _airWarmed = 0;
                _firstVisibleItemIndex = 0;
            }
            var nativeCount = CountItems(_logicalItemsSource);
            IsEmpty = nativeCount == 0;
            WarmAirTimes();
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _airWarmed = 0;
            ScheduleApplyLayout(force: true);
        }
        else if (FixedHeight || !_spanApplied)
        {
            ScheduleApplyLayout(force: false);
        }
        else
        {
            // Keep IsEmpty synchronized without triggering a full layout pass on scrollable grids
            // during incremental LoadMore appends.
            var count = (ItemsView.ItemsSource as ICollection)?.Count
                        ?? (ItemsView.ItemsSource as IList)?.Count
                        ?? 0;
            IsEmpty = count == 0;
        }
        WarmAirTimes();
    }

    /// <summary>
    ///     Asks for the countdown of the next window of items, in the order they appear, so the
    ///     posters below the fold already carry their date by the time they are scrolled to.
    ///     <see cref="AnimeItemViewModel.RefreshTimeTillNextAirInBackground" /> is a no-op for an
    ///     entry that is already fresh, in flight, or in failure backoff, so this is safe to call
    ///     as often as the scroll asks for it.
    /// </summary>
    private void WarmAirTimes()
    {
#if DEBUG
        var warmSw = System.Diagnostics.Stopwatch.StartNew();
        try { WarmAirTimesCore(); }
        finally
        {
            _warmCalls++;
            _warmMsTotal += warmSw.ElapsedMilliseconds;
            if (warmSw.ElapsedMilliseconds > 20)
                AppLog.Warn("Perf", $"poster-warmair {warmSw.ElapsedMilliseconds}ms warmed={_airWarmed}");
        }
#else
        WarmAirTimesCore();
#endif
    }

    private long _ccNotifications;
    private long _ccResets;
    private long _ccItemsAdded;
    private long _warmCalls;
    private long _warmMsTotal;
    private long _lastScrollTick;
    private bool _scrollSummaryPending;
    private long _summaryBindCalls;
    private long _summaryBindMs;
    private long _summaryLayoutCalls;
    private long _summaryLayoutMs;
    private long _summaryCc;
    private long _summaryCcItems;
    private long _summaryResets;
    private long _summaryWarmCalls;
    private long _summaryWarmMs;

    private void ScheduleScrollSummary()
    {
#if DEBUG
        if (_scrollSummaryPending)
            return;
        _scrollSummaryPending = true;
        // Task.Delay, not Dispatcher.DispatchDelayed: this callback used to
        // re-arm a DispatcherQueueTimer from inside its own tick, which can
        // deadlock the UI thread (CreateTimer re-entering the dispatcher
        // lock against a queued writer). See ApplyHeroInsets.
        _ = Task.Delay(600).ContinueWith(_ =>
        {
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(() =>
            {
            _scrollSummaryPending = false;
            if (Environment.TickCount64 - _lastScrollTick < 550)
            {
                ScheduleScrollSummary();
                return;
            }
            var bindCalls = AnimePosterCard.BindCalls;
            var bindMs = AnimePosterCard.BindMsTotal;
            AppLog.Warn("Perf",
                $"scroll-summary binds={bindCalls - _summaryBindCalls} bindMs={bindMs - _summaryBindMs} " +
                $"layouts={_layoutCalls - _summaryLayoutCalls} layoutMs={_layoutMsTotal - _summaryLayoutMs} " +
                $"ccNotif={_ccNotifications - _summaryCc} ccItems={_ccItemsAdded - _summaryCcItems} resets={_ccResets - _summaryResets} " +
                $"warmCalls={_warmCalls - _summaryWarmCalls} warmMs={_warmMsTotal - _summaryWarmMs}");
            _summaryBindCalls = bindCalls;
            _summaryBindMs = bindMs;
            _summaryLayoutCalls = _layoutCalls;
            _summaryLayoutMs = _layoutMsTotal;
            _summaryCc = _ccNotifications;
            _summaryCcItems = _ccItemsAdded;
            _summaryResets = _ccResets;
            _summaryWarmCalls = _warmCalls;
            _summaryWarmMs = _warmMsTotal;
            });
        }, TaskScheduler.Default);
#endif
    }

    private void WarmAirTimesCore()
    {
        var source = _logicalItemsSource ?? ItemsView.ItemsSource;
        if (source == null)
            return;

        // Only anime air. A manga card is skipped outright rather than queued behind the gate for
        // a lookup that can never return anything.
        // We iterate only the active window [ _airWarmed .. target ] directly instead of filtering
        // and allocating a new List of the entire collection on every scroll frame.
        if (source is IList list)
        {
            var count = list.Count;
            _airWarmTotal = count;
            if (count == 0 || _airWarmed >= count)
                return;

            var target = Math.Min(count, _airWarmed + AirWarmWindow);
            var decodeEnd = Math.Min(count, _airWarmed + DecodeWarmWindow);
            for (var i = _airWarmed; i < target; i++)
            {
                if (list[i] is AnimeItemViewModel item)
                {
                    if (item.ParentAbstraction?.RepresentsAnime == true &&
                        (item.Airing || !string.IsNullOrEmpty(item.TimeTillNextAirCache)))
                        item.RefreshTimeTillNextAirInBackground();

                    // Warm the poster file ahead (download-only) and only pre-decode a
                    // small window of already-cached files so opening a list never floods
                    // DecodeGate or triggers GC bursts before the first fling.
                    if (!string.IsNullOrWhiteSpace(item.ImgUrl))
                    {
                        _ = MALPlus.Converters.StringToImageSourceConverter.PrewarmUrlAsync(item.ImgUrl);
#if ANDROID
                        if (i < decodeEnd && MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(item.ImgUrl) != null)
                            MALPlus.Services.AndroidPosterThumbnailCache.Prewarm(item.ImgUrl);
#endif
                    }
                }
            }
            _airWarmed = target;
        }
        else
        {
            int index = 0;
            int warmed = _airWarmed;
            int target = warmed + AirWarmWindow;
            foreach (var obj in source)
            {
                if (index >= target)
                    break;
                if (index >= warmed)
                {
                    if (obj is AnimeItemViewModel item &&
                        item.ParentAbstraction?.RepresentsAnime == true &&
                        (item.Airing || !string.IsNullOrEmpty(item.TimeTillNextAirCache)))
                        item.RefreshTimeTillNextAirInBackground();
                }
                index++;
            }
            _airWarmed = Math.Min(index, target);
            _airWarmTotal = index;
        }
    }

    /// <summary>
    ///     Grows the warm window as the user approaches its end, so a long grid keeps resolving
    ///     ahead of the scroll instead of one row at a time behind it.
    /// </summary>
    /// <summary>
    ///     Last visible logical item index from the most recent scroll event,
    ///     already mapped out of WinUI rows. The page's own scroll handler
    ///     sometimes receives a raw -1 last index on Windows; this tracked
    ///     value is the fallback that keeps infinite scroll firing.
    /// </summary>
    public int LastVisibleMappedItemIndex { get; private set; } = -1;

    private void OnItemsScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        MALPlus.Services.UiWatchdog.Phase("poster-scroll");
        _lastScrollTick = Environment.TickCount64;
        ScheduleScrollSummary();
        if (e.LastVisibleItemIndex >= 0)
            LastVisibleMappedItemIndex = MapVisibleIndexToItemIndex(e.LastVisibleItemIndex);
        if (!_isResettingWinLayout && e.FirstVisibleItemIndex >= 0)
        {
            if (UseWinRowGrid)
            {
                _firstVisibleRow = e.FirstVisibleItemIndex;
                _firstVisibleItemIndex = _firstVisibleRow * Math.Max(1, _appliedSpan);
            }
            else
            {
                _firstVisibleItemIndex = e.FirstVisibleItemIndex;
            }
        }
        if (e.LastVisibleItemIndex < 0 || _airWarmed == 0 || _airWarmed >= _airWarmTotal)
            return;
        var lastItem = MapVisibleIndexToItemIndex(e.LastVisibleItemIndex);
        if (lastItem >= _airWarmed - AirWarmWindow / 2 && !_airWarmPending)
        {
            _airWarmPending = true;
            Dispatcher.Dispatch(() =>
            {
                _airWarmPending = false;
                WarmAirTimes();
            });
        }
    }

    private bool _airWarmPending;

    public static readonly BindableProperty SpanProperty =
        BindableProperty.Create(nameof(Span), typeof(int), typeof(AnimePosterGrid), 0,
            propertyChanged: (b, o, n) => ((AnimePosterGrid)b).ScheduleApplyLayout(force: true));

    /// <summary>Gap between two cards, and half of it on each outer edge.</summary>
    public static readonly BindableProperty SpacingProperty =
        BindableProperty.Create(nameof(Spacing), typeof(double), typeof(AnimePosterGrid), DefaultSpacing,
            propertyChanged: (b, o, n) => ((AnimePosterGrid)b).ScheduleApplyLayout(force: true));

    /// <summary>Optional cell content. Null uses the standard library cell.</summary>
    public static readonly BindableProperty CellTemplateProperty =
        BindableProperty.Create(nameof(CellTemplate), typeof(DataTemplate), typeof(AnimePosterGrid),
            default(DataTemplate), propertyChanged: (b, o, n) => ((AnimePosterGrid)b).ScheduleApplyLayout(force: true));

    /// <summary>Width of a single card, derived from the available width.</summary>
    public static readonly BindableProperty CellWidthProperty =
        BindableProperty.Create(nameof(CellWidth), typeof(double), typeof(AnimePosterGrid), 0d);

    /// <summary>Height of a single card, derived from <see cref="CellWidth" />.</summary>
    public static readonly BindableProperty CellHeightProperty =
        BindableProperty.Create(nameof(CellHeight), typeof(double), typeof(AnimePosterGrid), 0d);

    /// <summary>Vertical pitch of one row: card height plus its margin.</summary>
    public static readonly BindableProperty RowHeightProperty =
        BindableProperty.Create(nameof(RowHeight), typeof(double), typeof(AnimePosterGrid), 0d);

    /// <summary>Half the spacing, so the row keeps the same gutter on its outer edges.</summary>
    public static readonly BindableProperty CellMarginProperty =
        BindableProperty.Create(nameof(CellMargin), typeof(Thickness), typeof(AnimePosterGrid), new Thickness(0));

    /// <summary>
    ///     Set when the grid lives inside a ScrollView and therefore cannot take its height from a
    ///     scroller: the control measures itself instead of letting the host guess.
    /// </summary>
    public static readonly BindableProperty FixedHeightProperty =
        BindableProperty.Create(nameof(FixedHeight), typeof(bool), typeof(AnimePosterGrid), false,
            propertyChanged: (b, o, n) => ((AnimePosterGrid)b).ScheduleApplyLayout(force: true));

    /// <summary>
    ///     Shows the tag and note indicators on the cards.
    /// </summary>
    /// <remarks>
    ///     Off unless a page asks. They are facts about the user's library entry, so they mean
    ///     nothing on a search result, a recommendation or a ranking, and the default cell is shared
    ///     by every grid in the app. Only the anime library list turns them on.
    /// </remarks>
    public static readonly BindableProperty ShowEntryIndicatorsProperty =
        BindableProperty.Create(nameof(ShowEntryIndicators), typeof(bool), typeof(AnimePosterGrid), false,
            propertyChanged: (b, o, n) =>
            {
                if ((bool)o != (bool)n)
                    ((AnimePosterGrid)b).ScheduleApplyLayout(force: true);
            });

    public bool ShowEntryIndicators
    {
        get => (bool)GetValue(ShowEntryIndicatorsProperty);
        set => SetValue(ShowEntryIndicatorsProperty, value);
    }

    public static readonly BindableProperty QuickStepEnabledProperty =
        BindableProperty.Create(nameof(QuickStepEnabled), typeof(bool), typeof(AnimePosterGrid), true,
            propertyChanged: (b, o, n) =>
            {
                if ((bool)o != (bool)n)
                    ((AnimePosterGrid)b).ScheduleApplyLayout(force: true);
            });

    /// <summary>
    ///     Enables the quick +/- episode buttons and moves airing/rank badges to the top-right.
    ///     True only on the user's own anime/manga library lists; false on rankings, seasonal, adapted, etc.
    /// </summary>
    public bool QuickStepEnabled
    {
        get => (bool)GetValue(QuickStepEnabledProperty);
        set => SetValue(QuickStepEnabledProperty, value);
    }

    public static readonly BindableProperty CenterTitleProperty =
        BindableProperty.Create(nameof(CenterTitle), typeof(bool), typeof(AnimePosterGrid), false,
            propertyChanged: (b, o, n) =>
            {
                if ((bool)o != (bool)n)
                    ((AnimePosterGrid)b).ScheduleApplyLayout(force: true);
            });

    public bool CenterTitle
    {
        get => (bool)GetValue(CenterTitleProperty);
        set => SetValue(CenterTitleProperty, value);
    }

    public static readonly BindableProperty DetailedListEnabledProperty =
        BindableProperty.Create(nameof(DetailedListEnabled), typeof(bool), typeof(AnimePosterGrid), false,
            propertyChanged: (b, o, n) =>
            {
                if ((bool)o != (bool)n)
                    ((AnimePosterGrid)b).ScheduleApplyLayout(force: true, refreshAdapter: true);
            });

    /// <summary>
    ///     Allows switching to Detailed List layout when Settings.PosterListLayoutMode == 1.
    ///     True only on the user's own anime/manga library lists.
    /// </summary>
    public bool DetailedListEnabled
    {
        get => (bool)GetValue(DetailedListEnabledProperty);
        set => SetValue(DetailedListEnabledProperty, value);
    }

    /// <summary>Raised with the bound item when a card is tapped.</summary>
    public event EventHandler<object> ItemTapped;

    /// <summary>
    ///     Enables or disables hit-testing across the grid wrapper and its underlying CollectionView
    ///     so a double-click cannot hit cells mid-navigation.
    /// </summary>
    public void SetInteractionEnabled(bool enabled)
    {
        InputTransparent = !enabled;
        if (ItemsView != null)
            ItemsView.InputTransparent = !enabled;
    }

    /// <summary>
    ///     Raised with the bound item on a long press.
    ///     <para>
    ///     This used to be inert by design, on the grounds that a recognizer in the shared cell
    ///     template would change the gesture behaviour of every poster grid in the app. It now lives
    ///     in AnimePosterCard instead of the template, which is where it belongs: every poster in the
    ///     app is that control, so one place covers the list, search, calendar, Discover and Related,
    ///     and any grid added later gets it for free. Tap and long press coexist, so opening an entry
    ///     is unchanged.
    ///     </para>
    /// </summary>
    public event EventHandler<object> ItemLongPressed;

    public IEnumerable ItemsSource
    {
        get => (IEnumerable)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>0 means "pick from the width" (3 columns on a phone, more on a tablet).</summary>
    public int Span
    {
        get => (int)GetValue(SpanProperty);
        set => SetValue(SpanProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public DataTemplate CellTemplate
    {
        get => (DataTemplate)GetValue(CellTemplateProperty);
        set => SetValue(CellTemplateProperty, value);
    }

    public double CellWidth
    {
        get => (double)GetValue(CellWidthProperty);
        private set => SetValue(CellWidthProperty, value);
    }

    public double CellHeight
    {
        get => (double)GetValue(CellHeightProperty);
        private set => SetValue(CellHeightProperty, value);
    }

    public double RowHeight
    {
        get => (double)GetValue(RowHeightProperty);
        private set => SetValue(RowHeightProperty, value);
    }

    public Thickness CellMargin
    {
        get => (Thickness)GetValue(CellMarginProperty);
        private set => SetValue(CellMarginProperty, value);
    }

    public bool FixedHeight
    {
        get => (bool)GetValue(FixedHeightProperty);
        set => SetValue(FixedHeightProperty, value);
    }

    // The settings-driven gap scales with the poster zoom so the
    // spacing/poster proportion stays constant (8dp at 100% is 16dp at 200%,
    // 4dp-ish at 50%) instead of staying fixed while posters grow/shrink.
    // Grids with an explicit Spacing keep it verbatim at every zoom.
    private double EffectiveSpacing => Spacing > 0
        ? Spacing
        : Math.Min(
            MALPlus.XShared.Utils.Settings.PosterGridSpacingDp *
                Math.Clamp(MALPlus.XShared.Utils.Settings.PosterGridZoom, 0.75, 1.5),
            32d);

    public AnimePosterGrid()
    {
        InitializeComponent();
        var gap = EffectiveSpacing;
        double initialWidth = 390d;
        try
        {
            var displayWidth = DeviceDisplay.Current.MainDisplayInfo.Width / DeviceDisplay.Current.MainDisplayInfo.Density;
            if (displayWidth > 0)
                initialWidth = displayWidth;
        }
        catch { }
        var initialSpan = EffectiveSpan(initialWidth);
        UpdateCellMetrics(initialWidth, gap, initialSpan);
        if (CellWidth <= 0)
        {
            var initFooter = MALPlus.XShared.Utils.Settings.PosterTitleBelow
                ? AnimePosterCard.GetTitleFooterHeight(130d)
                : 0d;
            CellWidth = 130d;
            CellHeight = DefaultCellHeight + initFooter;
            RowHeight = CellHeight + gap;
        }
        ItemsView.Scrolled += OnItemsScrolled;
        SizeChanged += OnGridSizeChanged;
        Loaded += OnGridLoaded;
        Unloaded += OnGridUnloaded;
#if ANDROID
        ItemsView.HandlerChanged += OnItemsViewHandlerChanged;
#endif
#if WINDOWS
        ItemsView.HandlerChanged += OnItemsViewHandlerChangedWindows;
        HandlerChanged += OnItemsViewHandlerChangedWindows;
#endif
        SubscribeLayoutSettings();
        ApplyLayout(force: true);
    }

    private void SubscribeLayoutSettings()
    {
        MALPlus.XShared.Utils.Settings.GridColumnsChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.GridColumnsChanged += OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged += OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged += OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterListLayoutModeChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterListLayoutModeChanged += OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridZoomChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridZoomChanged += OnGridLayoutSettingChanged;
    }

    private void UnsubscribeLayoutSettings()
    {
        MALPlus.XShared.Utils.Settings.GridColumnsChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterListLayoutModeChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridZoomChanged -= OnGridLayoutSettingChanged;
    }

    private void OnGridLayoutSettingChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            ScheduleApplyLayout(force: true, refreshAdapter: true);
        });
    }


    internal DataTemplate ResolveCellTemplate() => CellTemplate ?? (DataTemplate)Root.Resources["DefaultCellTemplate"];

}
