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
    private static ObservableCollection<PosterRow> BuildPosterRows(
        IEnumerable source, int span, double cellWidth, double cellHeight, double gap)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = BuildPosterRowsCore(source, span, cellWidth, cellHeight, gap);
        if (sw.ElapsedMilliseconds > 120)
            MALPlus.Services.AppLog.Warn("Perf", $"poster-rows build={sw.ElapsedMilliseconds}ms items={CountItems(source)} span={span} rows={result.Count}");
        return result;
    }

    private static ObservableCollection<PosterRow> BuildPosterRowsCore(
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

        private void OnRowMetricsChanged() => MainThread.BeginInvokeOnMainThread(() =>
        {
            ApplyChildMetrics();
            // The panel's cached uniform item height (MeasureFirstItem) must
            // be dropped now that this row has its new height, or the row
            // pitch keeps the previous size.
            try { _owner.ItemsView.InvalidateMeasure(); } catch { }
        });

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
