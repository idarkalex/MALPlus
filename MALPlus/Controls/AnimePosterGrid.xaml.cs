using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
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

    private bool IsDetailedListActive => DetailedListEnabled && MALPlus.XShared.Utils.Settings.PosterListLayoutMode == 1;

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
    ///     How many upcoming items get their countdown resolved ahead of the scroll.
    ///     A countdown is only free when the series is in the cached airing schedule; the rest cost
    ///     one request each. Resolving just the visible screenful meant everything below it waited
    ///     in the global lookup queue, so the lower rows of a grid showed their date about ten
    ///     seconds late. A window of thirty six covers a long screenful plus what the user
    ///     reaches while the next batch is already in flight.
    /// </summary>
    private const int AirWarmWindow = 36;

    /// <summary>Index up to which countdowns have been asked for, in grid order.</summary>
    private int _airWarmed;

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
        else
            grid.Inner.ItemsSource = newValue as IEnumerable;
        grid._airWarmed = 0;
        grid.ScheduleApplyLayout(force: true);
        grid.WarmAirTimes();
    }

    private void OnItemsSourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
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
            if (count == 0 || _airWarmed >= count)
                return;

            var target = Math.Min(count, _airWarmed + AirWarmWindow);
            for (var i = _airWarmed; i < target; i++)
            {
                if (list[i] is AnimeItemViewModel item &&
                    item.ParentAbstraction?.RepresentsAnime == true &&
                    (item.Airing || !string.IsNullOrEmpty(item.TimeTillNextAirCache)))
                    item.RefreshTimeTillNextAirInBackground();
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
        }
    }

    /// <summary>
    ///     Grows the warm window as the user approaches its end, so a long grid keeps resolving
    ///     ahead of the scroll instead of one row at a time behind it.
    /// </summary>
    private void OnItemsScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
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
        if (e.LastVisibleItemIndex < 0 || _airWarmed == 0)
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
        BindableProperty.Create(nameof(ShowEntryIndicators), typeof(bool), typeof(AnimePosterGrid), false);

    public bool ShowEntryIndicators
    {
        get => (bool)GetValue(ShowEntryIndicatorsProperty);
        set => SetValue(ShowEntryIndicatorsProperty, value);
    }

    public static readonly BindableProperty QuickStepEnabledProperty =
        BindableProperty.Create(nameof(QuickStepEnabled), typeof(bool), typeof(AnimePosterGrid), true);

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
        BindableProperty.Create(nameof(CenterTitle), typeof(bool), typeof(AnimePosterGrid), false);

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

    private double EffectiveSpacing => Spacing > 0
        ? Spacing
        : MALPlus.XShared.Utils.Settings.PosterGridSpacingDp;

    public AnimePosterGrid()
    {
        InitializeComponent();
        var gap = EffectiveSpacing;
        var initFooter = MALPlus.XShared.Utils.Settings.PosterTitleBelow
            ? AnimePosterCard.GetTitleFooterHeight(130d)
            : 0d;
        CellWidth = 130d;
        CellHeight = DefaultCellHeight + initFooter;
        RowHeight = CellHeight + gap;
        ItemsView.Scrolled += OnItemsScrolled;
        SizeChanged += OnGridSizeChanged;
        Loaded += OnGridLoaded;
        Unloaded += OnGridUnloaded;
#if ANDROID
        ItemsView.HandlerChanged += OnItemsViewHandlerChanged;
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
    }

    private void UnsubscribeLayoutSettings()
    {
        MALPlus.XShared.Utils.Settings.GridColumnsChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged -= OnGridLayoutSettingChanged;
        MALPlus.XShared.Utils.Settings.PosterListLayoutModeChanged -= OnGridLayoutSettingChanged;
    }

    private void OnGridLayoutSettingChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            ScheduleApplyLayout(force: true, refreshAdapter: true);
        });
    }


    internal DataTemplate ResolveCellTemplate() => CellTemplate ?? (DataTemplate)Root.Resources["DefaultCellTemplate"];

    private static ObservableCollection<PosterRow> BuildPosterRows(
        IEnumerable source, int span, double cellWidth, double cellHeight, double gap)
    {
        var rows = new ObservableCollection<PosterRow>();
        if (source == null || span <= 0)
            return rows;

        var buffer = new List<object>(span);
        foreach (var item in source)
        {
            buffer.Add(item);
            if (buffer.Count == span)
            {
                rows.Add(new PosterRow(buffer, cellWidth, cellHeight, gap));
                buffer = new List<object>(span);
            }
        }
        if (buffer.Count > 0)
            rows.Add(new PosterRow(buffer, cellWidth, cellHeight, gap));
        return rows;
    }

    private void AppendWinItems(IList newItems)
    {
        if (_winRows == null || _appliedSpan <= 0 || newItems == null || newItems.Count == 0)
            return;

        var gap = EffectiveSpacing;
        int idx = 0;
        if (_winRows.Count > 0 && _winRows[^1].Items.Count < _appliedSpan)
        {
            var merged = new List<object>(_appliedSpan);
            merged.AddRange(_winRows[^1].Items);
            while (idx < newItems.Count && merged.Count < _appliedSpan)
                merged.Add(newItems[idx++]);
            _winRows[^1] = new PosterRow(merged, CellWidth, CellHeight, gap);
        }

        while (idx < newItems.Count)
        {
            var chunk = new List<object>(_appliedSpan);
            while (idx < newItems.Count && chunk.Count < _appliedSpan)
                chunk.Add(newItems[idx++]);
            _winRows.Add(new PosterRow(chunk, CellWidth, CellHeight, gap));
        }
    }

    private sealed class PosterRow
    {
        public IReadOnlyList<object> Items { get; }
        public double CellWidth { get; private set; }
        public double CellHeight { get; private set; }
        public double Gap { get; private set; }

        public event Action MetricsChanged;

        public PosterRow(IReadOnlyList<object> items, double cellWidth, double cellHeight, double gap)
        {
            Items = items;
            CellWidth = cellWidth;
            CellHeight = cellHeight;
            Gap = gap;
        }

        public void UpdateMetrics(double cellWidth, double cellHeight, double gap)
        {
            CellWidth = cellWidth;
            CellHeight = cellHeight;
            Gap = gap;
            MetricsChanged?.Invoke();
        }
    }

    private sealed class PosterRowView : HorizontalStackLayout
    {
        private readonly AnimePosterGrid _owner;
        private PosterRow _boundRow;

        public PosterRowView(AnimePosterGrid owner)
        {
            _owner = owner;
            HorizontalOptions = LayoutOptions.Start;
        }

        private void ApplyChildMetrics()
        {
            if (_boundRow == null)
                return;
            Spacing = _boundRow.Gap;
            HeightRequest = _boundRow.CellHeight;
            for (int i = 0; i < Children.Count; i++)
            {
                if (Children[i] is not View v)
                    continue;
                if (i < _boundRow.Items.Count)
                {
                    v.WidthRequest = _boundRow.CellWidth;
                    v.HeightRequest = _boundRow.CellHeight;
                }
            }
        }

        private void OnRowMetricsChanged() => MainThread.BeginInvokeOnMainThread(ApplyChildMetrics);

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_boundRow != null)
            {
                _boundRow.MetricsChanged -= OnRowMetricsChanged;
                _boundRow = null;
            }

            if (BindingContext is not PosterRow row)
            {
                foreach (var child in Children)
                {
                    if (child is View v)
                    {
                        v.IsVisible = false;
                        v.BindingContext = null;
                    }
                }
                return;
            }

            _boundRow = row;
            _boundRow.MetricsChanged += OnRowMetricsChanged;
            Spacing = row.Gap;
            HeightRequest = row.CellHeight;
            var template = _owner.ResolveCellTemplate();
            while (Children.Count < row.Items.Count)
            {
                if (template.CreateContent() is View card)
                    Children.Add(card);
                else
                    break;
            }

            for (int i = 0; i < Children.Count; i++)
            {
                if (Children[i] is not View v)
                    continue;
                if (i < row.Items.Count)
                {
                    v.WidthRequest = row.CellWidth;
                    v.HeightRequest = row.CellHeight;
                    v.BindingContext = row.Items[i];
                    v.IsVisible = true;
                }
                else
                {
                    v.IsVisible = false;
                    v.BindingContext = null;
                }
            }
        }
    }

#if WINDOWS
    private void SyncWinUiUniformGridLayout(int span)
    {
        try
        {
            if (ItemsView?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ItemsView nativeIv &&
                nativeIv.Layout is Microsoft.UI.Xaml.Controls.UniformGridLayout ugl)
            {
                ugl.MaximumRowsOrColumns = span;
                if (CellWidth > 0)
                    ugl.MinItemWidth = CellWidth;
                if (CellHeight > 0)
                    ugl.MinItemHeight = CellHeight;
                ugl.ItemsStretch = Microsoft.UI.Xaml.Controls.UniformGridLayoutItemsStretch.None;
            }
        }
        catch { }
    }
#endif

private static readonly Thickness NoMargin = new Thickness(0);
private DataTemplate _appliedTemplate;
private double _appliedCellHeight = -1;
private Thickness _appliedMargin = new Thickness(-1);

    private void OnCellTapped(object sender, TappedEventArgs e)
    {
        if (sender is View view && view.BindingContext != null)
            ItemTapped?.Invoke(this, view.BindingContext);
    }

    /// <summary>
    ///     Same contract as <see cref="OnCellTapped" />. Called by the card itself, which walks up to
    ///     its enclosing grid, so this covers the default cell template and every custom one built
    ///     from AnimePosterCard without any host having to wire anything.
    /// </summary>
    public void RaiseItemLongPressed(object item)
    {
        if (item != null)
            ItemLongPressed?.Invoke(this, item);
    }
}
