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
        ScheduleApplyLayout(force: true);
    }

    private void OnGridUnloaded(object sender, EventArgs e)
    {
        UnsubscribeLayoutSettings();
    }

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
                ScheduleApplyLayout(force: true);
            }
        }
    }

#if ANDROID
    private void OnItemsViewHandlerChanged(object sender, EventArgs e)
    {
        if (ItemsView.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
        {
            rv.HasFixedSize = true;
            rv.SetItemViewCacheSize(24);
            rv.SetItemAnimator(null);
            rv.OverScrollMode = Android.Views.OverScrollMode.Never;
        }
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
            var minCard = _lockedMinCardWidth > 80d ? _lockedMinCardWidth : 144d;
            var desktopSpan = (int)Math.Floor((usable + gap) / (minCard + gap));
            return Math.Clamp(desktopSpan, 2, 8);
        }

        var userColumns = MALPlus.XShared.Utils.Settings.GridColumns;
        if (userColumns > 0)
            return userColumns;

        if (availableWidth <= 0)
            return DefaultSpan;

        // Auto mode: scale columns dynamically based on available width:
        // - Small screens (< 350dp): 2 columns
        // - Standard screens (350dp - 520dp): 3 columns
        // - Large screens / Foldables (520dp - 700dp): 4 columns
        // - Tablets / Wide desktop (> 700dp): 5+ columns
        if (availableWidth < 350d)
            return 2;
        if (availableWidth < 520d)
            return 3;
        if (availableWidth < 700d)
            return 4;

        const double targetCardWidth = 135d;
        var calculated = (int)Math.Round(availableWidth / targetCardWidth);
        return Math.Clamp(calculated, 3, 8);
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
        ScheduleApplyLayout(force: true);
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

        // The first-ever layout stays synchronous: the CollectionView measures its
        // cells from the applied span/template on the very first frame. Every later
        // call (collection changes while scrolling, focus changes) is coalesced
        // through one dispatch instead of running the whole core inline on the UI
        // thread per change — that inline rerun per append during a fling was the
        // list scroll stutter, worst on the big ALL queue.
        if (force && !_spanApplied)
        {
            _pendingLayoutForce = false;
            _pendingLayoutRefreshAdapter = false;
            ApplyLayout(force: true, refreshAdapter: refreshAdapter);
            return;
        }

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
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { ApplyLayoutCore(force, refreshAdapter); }
        finally
        {
            _layoutCalls++;
            _layoutMsTotal += sw.ElapsedMilliseconds;
            if (sw.ElapsedMilliseconds > 40)
                MALPlus.Services.AppLog.Warn("Perf", $"postergrid-applylayout {sw.ElapsedMilliseconds}ms force={force} count={CountItems(_logicalItemsSource ?? ItemsView.ItemsSource)} span={_appliedSpan}");
        }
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

            if (ItemsView.ItemSizingStrategy != ItemSizingStrategy.MeasureAllItems)
                ItemsView.ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems;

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

            if (!wasApplied || spanChanged || _winRowsRebuildNeeded || !ReferenceEquals(ItemsView.ItemsSource, _winRows))
            {
                var savedItemIdx = spanChanged ? _firstVisibleItemIndex : 0;
                _winRows = BuildPosterRows(_logicalItemsSource, span, CellWidth, CellHeight, gap);
                _winRowsRebuildNeeded = false;
                _isResettingWinLayout = true;
                ItemsView.ItemsSource = _winRows;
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
                    }
                });
            }
            else if (sizeChanged && _winRows != null)
            {
                // Update existing row dimensions in place without replacing ItemsSource (prevents WinUI cell flash).
                foreach (var row in _winRows)
                    row.UpdateMetrics(CellWidth, CellHeight, gap);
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
