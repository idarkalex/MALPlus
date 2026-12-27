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

public partial class AnimePosterGrid
{
    private void OnGridLoaded(object sender, EventArgs e)
    {
        SubscribeLayoutSettings();
        if (_logicalItemsSource is INotifyCollectionChanged notifier)
        {
            notifier.CollectionChanged -= OnItemsSourceCollectionChanged;
            notifier.CollectionChanged += OnItemsSourceCollectionChanged;
        }
#if ANDROID
        Services.AirCountdownClock.CountdownsChanged -= OnCountdownsChanged;
        Services.AirCountdownClock.CountdownsChanged += OnCountdownsChanged;
        if (UseNativeAndroidGrid)
            EnsureNativeAdapterAttached();
#endif
        ScheduleApplyLayout(force: true);
    }

    private void OnGridUnloaded(object sender, EventArgs e)
    {
        UnsubscribeLayoutSettings();
        if (_logicalItemsSource is INotifyCollectionChanged notifier)
            notifier.CollectionChanged -= OnItemsSourceCollectionChanged;
#if ANDROID
        Services.AirCountdownClock.CountdownsChanged -= OnCountdownsChanged;
        _nativeAdapter?.UnsubscribeSettings();
#endif
    }

#if ANDROID
    private void OnCountdownsChanged()
    {
        if (UseNativeAndroidGrid)
            _nativeAdapter?.NotifyDataSetChanged();
    }
#endif

    public new void InvalidateLayout()
    {
        ScheduleApplyLayout(force: true);
    }

    private void OnGridSizeChanged(object sender, EventArgs e)
    {
        if (Width > 0)
        {
#if !WINDOWS
            var gap = EffectiveSpacing;
            var span = EffectiveSpan(Width);
            UpdateCellMetrics(Width, gap, span);
#endif
            if (Math.Abs(Width - _lastWidth) >= 1.0)
            {
                _lastWidth = Width;
                ScheduleResizeLayout();
            }
        }
    }

#if ANDROID
    private sealed class NativeScrollForwarder : AndroidX.RecyclerView.Widget.RecyclerView.OnScrollListener
    {
        private readonly WeakReference<AnimePosterGrid> _owner;
        public NativeScrollForwarder(AnimePosterGrid owner) => _owner = new WeakReference<AnimePosterGrid>(owner);

        public override void OnScrolled(AndroidX.RecyclerView.Widget.RecyclerView rv, int dx, int dy)
        {
            if (!_owner.TryGetTarget(out var grid))
                return;
            if (rv.GetLayoutManager() is AndroidX.RecyclerView.Widget.LinearLayoutManager llm)
            {
                int first = llm.FindFirstVisibleItemPosition();
                int last = llm.FindLastVisibleItemPosition();
                grid.HandleNativeScrolled(first, last);
            }
        }
    }

    private void HandleNativeScrolled(int firstVisible, int lastVisible)
    {
        MALPlus.Services.UiWatchdog.Phase("poster-scroll");
        _lastScrollTick = Environment.TickCount64;
        if (lastVisible >= 0)
            LastVisibleMappedItemIndex = lastVisible;
        if (firstVisible >= 0)
            _firstVisibleItemIndex = firstVisible;

        NativeScrolled?.Invoke(firstVisible, lastVisible);

        if (lastVisible < 0 || _airWarmed == 0 || _airWarmed >= _airWarmTotal)
            return;
        if (lastVisible >= _airWarmed - AirWarmWindow / 2 && !_airWarmPending)
        {
            _airWarmPending = true;
            Dispatcher.Dispatch(() =>
            {
                _airWarmPending = false;
                WarmAirTimes();
            });
        }
    }

    private void EnsureNativeAdapterAttached()
    {
        if (!UseNativeAndroidGrid)
            return;
        if (ItemsView.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView rv)
            return;

        if (_nativeAdapter == null)
        {
            _nativeAdapter = new MALPlus.Platforms.Android.Cards.NativePosterRecyclerAdapter(
                onTap: item =>
                {
                    if (item != null)
                        ItemTapped?.Invoke(this, item);
                },
                onLongPress: item =>
                {
                    if (item != null)
                        ItemLongPressed?.Invoke(this, item);
                },
                onStyleChanged: () => ScheduleApplyLayout(force: true, refreshAdapter: true));
        }
        else
        {
            _nativeAdapter.EnsureSubscribed();
        }

        if (_nativeSpacingDecoration == null)
            _nativeSpacingDecoration = new MALPlus.Platforms.Android.Cards.NativeGridSpacingDecoration();

        if (_nativeScrollListener == null)
        {
            _nativeScrollListener = new NativeScrollForwarder(this);
            rv.AddOnScrollListener(_nativeScrollListener);
        }

        if (!ReferenceEquals(rv.GetAdapter(), _nativeAdapter))
            rv.SetAdapter(_nativeAdapter);
    }

    private void OnItemsViewHandlerChanged(object sender, EventArgs e)
    {
        if (ItemsView.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
        {
            rv.HasFixedSize = true;
            rv.SetItemViewCacheSize(UseNativeAndroidGrid ? 18 : 24);
            rv.GetRecycledViewPool()?.SetMaxRecycledViews(0, UseNativeAndroidGrid ? 18 : 24);
            rv.GetRecycledViewPool()?.SetMaxRecycledViews(1, UseNativeAndroidGrid ? 12 : 24);
            rv.SetItemAnimator(null);
            rv.OverScrollMode = Android.Views.OverScrollMode.Never;
            if (UseNativeAndroidGrid)
            {
                _nativeDecorationAdded = false;
                _nativeScrollListener = null;
                EnsureNativeAdapterAttached();
                ScheduleApplyLayout(force: true);
            }
        }
    }

    private void ApplyNativeAndroidLayout(double availableWidth, bool refreshAdapter)
    {
        if (Padding != Thickness.Zero)
            Padding = Thickness.Zero;

        if (ItemsView.ItemsSource != null)
            ItemsView.ItemsSource = null;

        if (ItemsView.Handler?.PlatformView is not AndroidX.RecyclerView.Widget.RecyclerView rv)
            return;

        EnsureNativeAdapterAttached();
        if (_nativeAdapter == null)
            return;

        var density = rv.Resources?.DisplayMetrics?.Density ?? 1f;
        bool detailed = IsDetailedListActive;
        var gap = detailed ? 0d : EffectiveSpacing;
        int span = detailed ? 1 : EffectiveSpan(availableWidth);
        _appliedSpan = span;
        _spanApplied = true;

        int rvWidthPx = rv.Width > 0 ? rv.Width : (int)Math.Round(availableWidth * density);
        int gapPx = detailed ? 0 : Math.Max(0, (int)Math.Round(gap * density));

        int cellWidthPx = 0;
        int cellHeightPx = 0;
        if (!detailed)
        {
            int innerW = Math.Max(1, rvWidthPx - gapPx * 2);
            cellWidthPx = Math.Max(1, (innerW - (span - 1) * gapPx) / span);
            int posterHPx = (int)Math.Round(cellWidthPx * 1.5d);
            int footerPx = MALPlus.XShared.Utils.Settings.PosterTitleBelow
                ? (int)Math.Round(AnimePosterCard.GetTitleFooterHeight(cellWidthPx / density) * density)
                : 0;
            cellHeightPx = posterHPx + footerPx;

            // Keep DP metrics aligned for MaybeFireEndVisibleLoadMore and diagnostics
            double cwDp = cellWidthPx / density;
            double chDp = cellHeightPx / density;
            double rhDp = chDp + gap;
            if (Math.Abs(CellWidth - cwDp) > 0.5) CellWidth = cwDp;
            if (Math.Abs(_appliedCellHeight - chDp) > 0.5 || Math.Abs(CellHeight - chDp) > 0.5)
            {
                _appliedCellHeight = chDp;
                CellHeight = chDp;
            }
            if (Math.Abs(RowHeight - rhDp) > 0.5) RowHeight = rhDp;
        }
        else
        {
            int rowHPx = (int)Math.Round(154f * density);
            double rhDp = rowHPx / density;
            if (Math.Abs(RowHeight - rhDp) > 0.5) RowHeight = rhDp;
        }

        if (rv.PaddingLeft != gapPx || rv.PaddingTop != gapPx || rv.PaddingRight != gapPx || rv.PaddingBottom != gapPx)
        {
            rv.SetPadding(gapPx, gapPx, gapPx, gapPx);
            rv.SetClipToPadding(false);
        }

        if (detailed)
        {
            if (rv.GetLayoutManager() is not AndroidX.RecyclerView.Widget.LinearLayoutManager existingLlm ||
                existingLlm is AndroidX.RecyclerView.Widget.GridLayoutManager)
            {
                rv.SetLayoutManager(new AndroidX.RecyclerView.Widget.LinearLayoutManager(rv.Context)
                {
                    SmoothScrollbarEnabled = false
                });
            }
            else if (existingLlm.SmoothScrollbarEnabled)
            {
                existingLlm.SmoothScrollbarEnabled = false;
            }
        }
        else
        {
            if (rv.GetLayoutManager() is not AndroidX.RecyclerView.Widget.GridLayoutManager existingGlm)
            {
                rv.SetLayoutManager(new AndroidX.RecyclerView.Widget.GridLayoutManager(rv.Context, span)
                {
                    SmoothScrollbarEnabled = false
                });
            }
            else
            {
                if (existingGlm.SpanCount != span)
                    existingGlm.SpanCount = span;
                if (existingGlm.SmoothScrollbarEnabled)
                    existingGlm.SmoothScrollbarEnabled = false;
            }
        }

        if (!_nativeDecorationAdded || rv.ItemDecorationCount != 1)
        {
            while (rv.ItemDecorationCount > 0)
                rv.RemoveItemDecorationAt(0);
            rv.AddItemDecoration(_nativeSpacingDecoration);
            _nativeDecorationAdded = true;
        }
        _nativeSpacingDecoration.Span = span;
        _nativeSpacingDecoration.GapPx = gapPx;
        rv.InvalidateItemDecorations();

        _nativeAdapter.SetOptions(detailed, ShowEntryIndicators, QuickStepEnabled, CenterTitle, cellWidthPx, cellHeightPx);
        _nativeAdapter.SetSource(_logicalItemsSource);
        if (refreshAdapter)
            _nativeAdapter.NotifyDataSetChanged();
    }
#endif

#if WINDOWS
    private Microsoft.UI.Xaml.UIElement _hookedWheelView;
    private static readonly Microsoft.UI.Xaml.Input.PointerEventHandler GridWheelHandler =
        (sender, e) => OnGridPointerWheelStatic(sender, e);

    // Ctrl+wheel zooms the posters (persisted via Settings.PosterGridZoom);
    // a plain wheel keeps scrolling. HandledEventsToo so we see the event
    // even after the scroll viewer consumed it. The platform view is not
    // always there on the first HandlerChanged, so retry on every change
    // and fall back to this control's own platform view (an ancestor of the
    // CollectionView in the visual tree, so wheel events bubble through it).
    private void OnItemsViewHandlerChangedWindows(object sender, EventArgs e)
    {
        try
        {
            Microsoft.UI.Xaml.UIElement view = null;
            try { view = ItemsView.Handler?.PlatformView as Microsoft.UI.Xaml.UIElement; } catch { }
            if (view == null)
            {
                try { view = Handler?.PlatformView as Microsoft.UI.Xaml.UIElement; } catch { }
            }
            if (view == null || ReferenceEquals(_hookedWheelView, view))
                return;

            if (_hookedWheelView != null)
            {
                _hookedWheelView.RemoveHandler(
                    Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, GridWheelHandler);
            }
            _hookedWheelView = view;
            view.AddHandler(
                Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent,
                GridWheelHandler, handledEventsToo: true);
            // Same white focus rectangle as in FocusPlatformView: suppress it
            // however the element gained focus (click, tab, programmatic).
            // Set only when currently true: re-setting the same value
            // invalidates layout every time and can loop arrange passes.
            if (view is Microsoft.UI.Xaml.FrameworkElement fe && fe.UseSystemFocusVisuals)
                fe.UseSystemFocusVisuals = false;
            MALPlus.Services.AppLog.Info("PosterGrid", $"ctrl-wheel zoom hooked on {view.GetType().Name}");
        }
        catch { }
    }

    /// <summary>
    ///     Moves WinUI keyboard focus to the inner CollectionView's platform
    ///     view (the element that survives row rebuilds), so routed key
    ///     events keep flowing after a zoom relayout. No-op off Windows.
    /// </summary>
    public void FocusPlatformView()
    {
#if WINDOWS
        try
        {
            if (ItemsView.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement fe)
            {
                // A focused ItemsView draws a system focus rectangle around
                // the whole viewport — the white frame seen around the grid
                // whenever it holds focus (worst zoomed out, where posters
                // don't cover the edges). The grid doesn't need a focus
                // indicator of its own; suppress it on this element (only
                // when not already suppressed: re-setting invalidates layout).
                if (fe.UseSystemFocusVisuals)
                    fe.UseSystemFocusVisuals = false;
                fe.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            }
        }
        catch { }
#endif
    }

    private static void OnGridPointerWheelStatic(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // The handler is static (stored once for remove/re-hook symmetry);
        // zoom state lives in Settings, so no instance state is needed.
        try
        {
            var ctrlDown = Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrlDown)
                return;

            var props = e.GetCurrentPoint(null)?.Properties;
            if (props == null || props.MouseWheelDelta == 0)
                return;

            AdjustPosterZoom(props.MouseWheelDelta > 0 ? 1.1d : 1d / 1.1d);
            MALPlus.Services.AppLog.Info("PosterGrid",
                $"ctrl-wheel delta={props.MouseWheelDelta} zoom={MALPlus.XShared.Utils.Settings.PosterGridZoom:0.00}");
            e.Handled = true;
        }
        catch { }
    }

#endif

    /// <summary>
    ///     The inner collection, for the few hosts that need list-level features the grid does not
    ///     model (infinite scroll, selection). Layout and sizing stay owned by the control.
    /// </summary>
    public CollectionView Inner => ItemsView;

    /// <summary>
    ///     Height a poster grid of <paramref name="count" /> items needs when it cannot scroll.
    /// </summary>
    public static double CalculateHeight(int count, int span, double rowHeight)
    {
        if (count <= 0 || rowHeight <= 0)
            return 0;
        var columns = span > 0 ? span : DefaultSpan;
        var rows = (int)Math.Ceiling(count / (double)columns);
        return rows * rowHeight;
    }

    public int EffectiveSpan(double availableWidth)
    {
        if (Span > 0)
            return Span;

        if (DeviceInfo.Platform == DevicePlatform.WinUI)
        {
            var gap = EffectiveSpacing;
            var usable = Math.Max(0, availableWidth - (FixedHeight ? 0d : 18d) - gap * 2);
            // Poster zoom (Ctrl+wheel / Ctrl+Plus/Minus): bigger factor =
            // bigger posters = fewer columns. A hard floor on cell width
            // keeps posters readable even when zoomed fully out.
            // Zoom is a target cell width (144dp at 100%, bounded to
            // 108..216dp by the 75%..150% clamp in Settings); the span rounds
            // to the nearest column count so the real cell stays close to the
            // target across the whole range. No extra cell floor or low
            // column cap: those silently ate the zoom range and forced giant
            // posters on wide windows. The zoom clamp itself is the limit.
            var zoom = Math.Clamp(MALPlus.XShared.Utils.Settings.PosterGridZoom, 0.75, 1.5);
            var targetCard = (_lockedMinCardWidth > 80d ? _lockedMinCardWidth : 144d) * zoom;
            var desktopSpan = (int)Math.Round((usable + gap) / (targetCard + gap));
            return Math.Clamp(desktopSpan, 2, 32);
        }

        var userColumns = MALPlus.XShared.Utils.Settings.GridColumns;

        int baseSpan;
        if (userColumns > 0)
        {
            baseSpan = userColumns;
        }
        else if (availableWidth <= 0)
        {
            return DefaultSpan;
        }
        // Auto mode: scale columns dynamically based on available width:
        // - Small screens (< 350dp): 2 columns
        // - Standard screens (350dp - 520dp): 3 columns
        // - Large screens / Foldables (520dp - 700dp): 4 columns
        // - Tablets / Wide desktop (> 700dp): ~135dp target columns
        else if (availableWidth < 350d)
            baseSpan = 2;
        else if (availableWidth < 520d)
            baseSpan = 3;
        else if (availableWidth < 700d)
            baseSpan = 4;
        else
            baseSpan = Math.Clamp((int)Math.Round(availableWidth / 135d), 5, 8);

        // Poster zoom scales the base span on every platform (desktop adds
        // Ctrl+wheel / Ctrl+Plus/Minus on top of the same persisted factor).
        var zoomFactor = Math.Clamp(MALPlus.XShared.Utils.Settings.PosterGridZoom, 0.75, 1.5);
        var spanValue = Math.Abs(zoomFactor - 1.0) < 0.001
            ? baseSpan
            : Math.Clamp((int)Math.Round(baseSpan / zoomFactor), 2, 12);
        var gapValue = EffectiveSpacing;
        while (spanValue > 2 && (availableWidth - gapValue * 2 - (spanValue - 1) * gapValue) / spanValue < 72d)
            spanValue--;
        return spanValue;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
            return;
#if !WINDOWS
        var gap = EffectiveSpacing;
        var span = EffectiveSpan(width);
        UpdateCellMetrics(width, gap, span);
#endif
        if (Math.Abs(width - _lastWidth) < 1.0)
            return;
        _lastWidth = width;
        ScheduleResizeLayout();
    }

    private System.Threading.CancellationTokenSource _resizeDebounceCts;

    // Window-resize layout scheduling. Same-span steps only resize cells in
    // place (cheap, immediate); a span change rebuilds every row and
    // reassigns ItemsSource, which measured 300-550ms during drags and
    // froze the UI with the previous page held on screen. Span-changing
    // rebuilds now wait for the drag to settle (trailing debounce, same
    // pattern as the zoom burst).
    private void ScheduleResizeLayout()
    {
#if WINDOWS
        // Every span (not just span-changing ones) waits for the drag to
        // settle: even same-span passes walk every row updating metrics and
        // invalidate measure per drag step, which is the freeze reported on
        // window resize. One trailing pass when the drag pauses costs a
        // moment of old-size posters mid-drag and nothing else.
        _resizeDebounceCts?.Cancel();
        var cts = _resizeDebounceCts = new System.Threading.CancellationTokenSource();
        _ = System.Threading.Tasks.Task.Delay(120, cts.Token).ContinueWith(_ =>
        {
            if (cts.Token.IsCancellationRequested)
                return;
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(() =>
                ScheduleApplyLayout(force: true));
        }, System.Threading.Tasks.TaskScheduler.Default);
#else
        ScheduleApplyLayout(force: true);
#endif
    }

    private void UpdateCellMetrics(double availableWidth, double gap, int span)
    {
        if (availableWidth <= 0 || span <= 0)
            return;

        // WinUI 3 CollectionView hosts a vertical scrollbar (~16-18dp) inside its ScrollView when
        // scrolling long lists; reserving that width prevents UniformGridLayout from wrapping the
        // last column onto partial/1-poster rows.
        double scrollbarReserve = 0d;
#if WINDOWS
        if (!FixedHeight)
            scrollbarReserve = 18d;
#endif
        var contentWidth = Math.Max(0, availableWidth - gap * 2 - scrollbarReserve);
        if (contentWidth <= 0)
            return;

        var wantedCellWidth = Math.Floor((contentWidth - (span - 1) * gap) / span);
        if (wantedCellWidth <= 0)
            return;

        var posterHeight = Math.Round(wantedCellWidth * 1.5d);
        var titleFooter = MALPlus.XShared.Utils.Settings.PosterTitleBelow
            ? AnimePosterCard.GetTitleFooterHeight(wantedCellWidth)
            : 0d;
        var wantedCellHeight = posterHeight + titleFooter;
        var wantedRowHeight = wantedCellHeight + gap;

        if (Math.Abs(CellWidth - wantedCellWidth) > 0.5)
            CellWidth = wantedCellWidth;
        if (Math.Abs(_appliedCellHeight - wantedCellHeight) > 0.5 || Math.Abs(CellHeight - wantedCellHeight) > 0.5)
        {
            _appliedCellHeight = wantedCellHeight;
            CellHeight = wantedCellHeight;
        }
        if (Math.Abs(RowHeight - wantedRowHeight) > 0.5)
            RowHeight = wantedRowHeight;
    }

    private bool _layoutDispatchPending;
    private bool _pendingLayoutForce;
    private bool _pendingLayoutRefreshAdapter;

    private void ScheduleApplyLayout(bool force, bool refreshAdapter = false)
    {
        if (force)
            _pendingLayoutForce = true;
        if (refreshAdapter)
            _pendingLayoutRefreshAdapter = true;
        if (_layoutDispatchPending)
            return;

        // Every call (collection changes while scrolling, focus changes) is
        // coalesced through one dispatch instead of running the whole core
        // inline on the UI thread per change — that inline rerun per append
        // during a fling was the list scroll stutter, worst on the big ALL
        // queue. The first-ever layout also goes through the dispatch (it
        // used to run synchronous inside navigation): the dispatch runs
        // before the first render of the new page, so there is no
        // wrong-size flash frame, but Shell navigation itself no longer
        // blocks on the grid measure.
        _layoutDispatchPending = true;
        Dispatcher.Dispatch(() =>
        {
            var f = _pendingLayoutForce;
            var r = _pendingLayoutRefreshAdapter;
            _layoutDispatchPending = false;
            _pendingLayoutForce = false;
            _pendingLayoutRefreshAdapter = false;
            ApplyLayout(force: f, refreshAdapter: r);
        });
    }

    private int _appliedSpan = -1;
    private double _lastMeasureZoom = -1d;
    private bool _restoreMeasureStrategyAfterZoom;

    private static int CountItems(IEnumerable source)
    {
        if (source == null)
            return 0;
        if (source is ICollection col)
            return col.Count;
        if (source is IList list)
            return list.Count;
        return source.Cast<object>().Count();
    }

    private void ApplyLayout(bool force, bool refreshAdapter = false)
    {
#if DEBUG
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            ApplyLayoutCore(force, refreshAdapter);
            MaybeFireEndVisibleLoadMore();
        }
        finally
        {
            _layoutCalls++;
            _layoutMsTotal += sw.ElapsedMilliseconds;
            if (sw.ElapsedMilliseconds > 40)
                MALPlus.Services.AppLog.Warn("Perf", $"postergrid-applylayout {sw.ElapsedMilliseconds}ms force={force} count={CountItems(_logicalItemsSource ?? ItemsView.ItemsSource)} span={_appliedSpan}");
        }
#else
        ApplyLayoutCore(force, refreshAdapter);
        MaybeFireEndVisibleLoadMore();
#endif
    }

    private string _lastEndVisibleFireSig;

    // A short first page (25 rows) can fit entirely in a tall/wide window:
    // then there is nothing to scroll, no Scrolled event ever fires, and
    // RemainingItemsThresholdReached does not trigger either — the panel
    // sat at 25 until a resize made it scrollable. After every layout,
    // if the end of the list is already visible (or within the page's
    // 36-item gate of it), execute the threshold command directly. The
    // command's own single-flight guard makes repeats harmless, and each
    // append re-runs this check, so it chains until the list overflows
    // the viewport or the VM says there is no more.
    private void MaybeFireEndVisibleLoadMore()
    {
        try
        {
            var cmd = ItemsView.RemainingItemsThresholdReachedCommand;
            if (cmd == null || !cmd.CanExecute(null))
                return;
            var count = CountItems(_logicalItemsSource ?? ItemsView.ItemsSource);
            if (count <= 0 || _appliedSpan <= 0)
                return;
            var rowHeight = RowHeight > 0 ? RowHeight : (CellHeight > 0 ? CellHeight + EffectiveSpacing : 0);
            var viewportHeight = Height > 0 ? Height : ItemsView.Height;
            if (rowHeight <= 0 || viewportHeight <= 0)
                return;
            var visibleEnd = (int)Math.Ceiling(viewportHeight / rowHeight) * Math.Max(1, _appliedSpan) - 1;
            var remaining = count - 1 - visibleEnd;
            if (remaining <= 36)
            {
                // Fire once per (count, viewport, span) state: a refused page
                // (MaxPage reached, VM cannot load more) must not re-fire on
                // every later layout pass, while each append changes the
                // count and legitimately re-arms the check.
                var sig = $"{count}|{viewportHeight:0}|{_appliedSpan}";
                if (string.Equals(sig, _lastEndVisibleFireSig, StringComparison.Ordinal))
                    return;
                _lastEndVisibleFireSig = sig;
                MALPlus.Services.AppLog.Info("PosterGrid", $"end-visible loadmore count={count} visibleEnd={visibleEnd} remaining={remaining} span={_appliedSpan}");
                cmd.Execute(null);
            }
        }
        catch { }
    }

    private long _layoutCalls;
    private long _layoutMsTotal;

    private void ApplyLayoutCore(bool force, bool refreshAdapter = false)
    {
        var count = CountItems(_logicalItemsSource ?? ItemsView.ItemsSource);
        IsEmpty = count == 0;

        var availableWidth = _lastWidth > 0 ? _lastWidth : (Width > 0 ? Width : 0);
        if (availableWidth <= 0)
        {
            if (UseWinRowGrid)
                return;

            try
            {
                var displayWidth = DeviceDisplay.Current.MainDisplayInfo.Width / DeviceDisplay.Current.MainDisplayInfo.Density;
                if (displayWidth > 0)
                    availableWidth = displayWidth;
            }
            catch { }
        }

#if ANDROID
        if (UseNativeAndroidGrid)
        {
            ApplyNativeAndroidLayout(availableWidth, refreshAdapter);
            return;
        }
#endif

        if (IsDetailedListActive)
        {
            if (Padding != Thickness.Zero)
                Padding = Thickness.Zero;

            var listTemplate = (DataTemplate)Root.Resources["DetailedListCellTemplate"];
            bool layoutChanged = ItemsView.ItemsLayout is not LinearItemsLayout || !ReferenceEquals(_appliedTemplate, listTemplate);

            if (ItemsView.ItemsLayout is not LinearItemsLayout)
            {
                ItemsView.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical)
                {
                    ItemSpacing = 0
                };
            }

            if (ItemsView.ItemSizingStrategy != ItemSizingStrategy.MeasureFirstItem)
                ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;

            if (!ReferenceEquals(_appliedTemplate, listTemplate))
            {
                _appliedTemplate = listTemplate;
                ItemsView.ItemTemplate = listTemplate;
            }

            if (_logicalItemsSource != null && !ReferenceEquals(ItemsView.ItemsSource, _logicalItemsSource))
            {
                ItemsView.ItemsSource = _logicalItemsSource;
            }

            _appliedSpan = 1;
            _spanApplied = true;

#if ANDROID
            if (layoutChanged || refreshAdapter)
            {
                if (ItemsView.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                {
                    rv.Post(() =>
                    {
                        try
                        {
                            rv.GetAdapter()?.NotifyDataSetChanged();
                            rv.RequestLayout();
                            rv.Invalidate();
                        }
                        catch (Exception ex)
                        {
                            AppLog.Warn("AnimePosterGrid", $"[AnimePosterGrid] RV detailed update failed: {ex.Message}");
                        }
                    });
                }
            }
#endif
            return;
        }

        var gap = EffectiveSpacing;
        var targetPadding = gap > 0 ? new Thickness(gap, gap, gap, 0) : Thickness.Zero;
        if (Padding != targetPadding)
        {
            Padding = targetPadding;
            force = true;
        }

        var wasApplied = _spanApplied;
        var span = EffectiveSpan(availableWidth);
        var spanChanged = _appliedSpan != span;
        if (spanChanged)
        {
            _appliedSpan = span;
            force = true;
        }

        var prevWidth = CellWidth;
        var prevHeight = CellHeight;
        UpdateCellMetrics(availableWidth, gap, span);
        var sizeChanged = Math.Abs(prevWidth - CellWidth) > 0.5 || Math.Abs(prevHeight - CellHeight) > 0.5;

        if (FixedHeight)
        {
            var effectiveRowHeight = RowHeight > 0 ? RowHeight : DefaultCellHeight + gap;
            var extraTop = gap > 0 ? gap : 0;
            var wantedHeight = CalculateHeight(count, span, effectiveRowHeight) + extraTop;
            if (Math.Abs(HeightRequest - wantedHeight) > 0.5)
            {
                HeightRequest = wantedHeight;
                ItemsView.HeightRequest = wantedHeight;
            }
        }

        if (UseWinRowGrid)
        {
            _winRowTemplate ??= new DataTemplate(() => new PosterRowView(this));

            // MeasureFirstItem (the default) caches a uniform item height
            // from the first row ever measured; that estimate survives
            // source replacement and InvalidateMeasure, so after a live
            // zoom the row pitch stayed sized for the previous cell height.
            // MeasureAllItems permanently, however, makes the first layout
            // of a page realize+measure every row (visible as the previous
            // page lingering ~1s after navigation). Compromise: keep
            // MeasureFirstItem normally (fast first load, correct estimate
            // at the launch zoom) and, only when the zoom changed since the
            // last layout, measure all rows for that one pass and then
            // restore MeasureFirstItem, which recaches its estimate from
            // the first row at the new size.
            var zoomNow = MALPlus.XShared.Utils.Settings.PosterGridZoom;
            if (_spanApplied && _lastMeasureZoom > 0 &&
                Math.Abs(zoomNow - _lastMeasureZoom) > 0.001)
            {
                if (ItemsView.ItemSizingStrategy != ItemSizingStrategy.MeasureAllItems)
                    ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems;
                _restoreMeasureStrategyAfterZoom = true;
            }
            _lastMeasureZoom = zoomNow;

            if (ItemsView.ItemsLayout is not LinearItemsLayout existingLinear)
            {
                ItemsView.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical)
                {
                    ItemSpacing = gap
                };
            }
            else if (Math.Abs(existingLinear.ItemSpacing - gap) > 0.1)
            {
                existingLinear.ItemSpacing = gap;
            }

            if (!ReferenceEquals(ItemsView.ItemTemplate, _winRowTemplate))
                ItemsView.ItemTemplate = _winRowTemplate;

            // In-place updates only: recreating the layout / nulling the
            // source on every zoom step broke row realization (whole rows
            // vanished). With MeasureAllItems above, each realized row is
            // measured at its current height, so the pitch follows the
            // zoom without any reset.
            if (!wasApplied || spanChanged || _winRowsRebuildNeeded || !ReferenceEquals(ItemsView.ItemsSource, _winRows))
            {
                var savedItemIdx = spanChanged ? _firstVisibleItemIndex : 0;
                _winRows = BuildPosterRows(_logicalItemsSource, span, CellWidth, CellHeight, gap);
                _winRowsRebuildNeeded = false;
                _isResettingWinLayout = true;
                ItemsView.ItemsSource = _winRows;
                try { ItemsView.InvalidateMeasure(); } catch { }
                _spanApplied = true;
                Dispatcher.Dispatch(() =>
                {
                    try
                    {
                        if (spanChanged && savedItemIdx > 0 && _winRows.Count > 0)
                        {
                            var targetRow = Math.Clamp(savedItemIdx / span, 0, _winRows.Count - 1);
                            ItemsView.ScrollTo(targetRow, -1, ScrollToPosition.Start, animate: false);
                        }
                    }
                    catch { }
                    finally
                    {
                        _isResettingWinLayout = false;
                        if (_restoreMeasureStrategyAfterZoom)
                        {
                            _restoreMeasureStrategyAfterZoom = false;
                            ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;
                        }
                        try { ItemsView.InvalidateMeasure(); } catch { }
                    }
                });
            }
            else if (sizeChanged && _winRows != null)
            {
                // Update existing row dimensions in place without replacing ItemsSource (prevents WinUI cell flash).
                foreach (var row in _winRows)
                    row.UpdateMetrics(CellWidth, CellHeight, gap);
                if (_restoreMeasureStrategyAfterZoom)
                {
                    _restoreMeasureStrategyAfterZoom = false;
                    Dispatcher.Dispatch(() =>
                    {
                        ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;
                        try { ItemsView.InvalidateMeasure(); } catch { }
                    });
                }
                try { ItemsView.InvalidateMeasure(); } catch { }
                _spanApplied = true;
            }
            else
            {
                _spanApplied = true;
            }
            return;
        }

#if WINDOWS
        if (!wasApplied || spanChanged || ItemsView.ItemsLayout is not GridItemsLayout)
        {
            ItemsView.ItemsLayout = new GridItemsLayout(span, ItemsLayoutOrientation.Vertical)
            {
                HorizontalItemSpacing = gap,
                VerticalItemSpacing = gap
            };
            _spanApplied = true;
            SyncWinUiUniformGridLayout(span);
        }
        else if (ItemsView.ItemsLayout is GridItemsLayout winExistingGrid)
        {
            if (Math.Abs(winExistingGrid.HorizontalItemSpacing - gap) > 0.1)
                winExistingGrid.HorizontalItemSpacing = gap;
            if (Math.Abs(winExistingGrid.VerticalItemSpacing - gap) > 0.1)
                winExistingGrid.VerticalItemSpacing = gap;
            SyncWinUiUniformGridLayout(span);
        }
#else
        if (ItemsView.ItemsLayout is GridItemsLayout existingGrid)
        {
            if (existingGrid.Span != span)
            {
                try { existingGrid.Span = span; }
                catch (Exception ex) { AppLog.Warn("AnimePosterGrid", $"[AnimePosterGrid] Span update failed: {ex.Message}"); }
            }
            if (Math.Abs(existingGrid.HorizontalItemSpacing - gap) > 0.1)
                existingGrid.HorizontalItemSpacing = gap;
            if (Math.Abs(existingGrid.VerticalItemSpacing - gap) > 0.1)
                existingGrid.VerticalItemSpacing = gap;
            _spanApplied = true;
        }
        else
        {
            ItemsView.ItemsLayout = new GridItemsLayout(span, ItemsLayoutOrientation.Vertical)
            {
                HorizontalItemSpacing = gap,
                VerticalItemSpacing = gap
            };
            _spanApplied = true;
        }
#endif

#if ANDROID
        if (spanChanged || refreshAdapter)
        {
            if (ItemsView.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
            {
                rv.Post(() =>
                {
                    try
                    {
                        rv.GetAdapter()?.NotifyDataSetChanged();
                        rv.RequestLayout();
                        rv.Invalidate();
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("AnimePosterGrid", $"[AnimePosterGrid] RV update failed: {ex.Message}");
                    }
                });
            }
        }
#endif

        if (!force && _spanApplied)
            return;

        // The card template reads these through x:Reference, so no page has to repeat the numbers.
        //
        // Every one of these is only written when it actually changes, and that is the whole point of
        // this method: it is called on EVERY collection change, so while scrolling a long list. Assigning
        // ItemTemplate again, even to the same template, makes the CollectionView drop its adapter and
        // re-template every visible cell, and re-writing the sizing properties invalidates the layout of
        // every card again. That is what a scroll through already-loaded posters was stuttering against:
        // nothing about the grid had changed, but all of it was being rebuilt on every row that arrived.
        var wantedTemplate = CellTemplate ?? (DataTemplate)Root.Resources["DefaultCellTemplate"];
        if (ItemsView.ItemSizingStrategy != ItemSizingStrategy.MeasureFirstItem)
            ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureFirstItem;
        if (!ReferenceEquals(_appliedTemplate, wantedTemplate))
        {
            _appliedTemplate = wantedTemplate;
            ItemsView.ItemTemplate = wantedTemplate;
        }

        if (_appliedMargin != NoMargin)
        {
            _appliedMargin = NoMargin;
            CellMargin = NoMargin;
        }
    }
}
