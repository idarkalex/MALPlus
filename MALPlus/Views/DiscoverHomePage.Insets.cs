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
        // Retry only where the inset can still arrive (Android). On Windows
        // it is always 0, and re-arming a DispatcherQueueTimer from inside
        // its own tick (CreateTimer re-entering the dispatcher lock) can
        // deadlock the UI thread against a queued COM-object writer.
        if (inset <= 0 && _heroInsetRetry++ < 8 && !OperatingSystem.IsWindows())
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

        var cellWidth = Math.Round(AnimePosterGrid.ZoomedListCellWidth);
        var posterHeight = cellWidth / AnimePosterGrid.PosterAspect;
        var targetHeight = posterHeight + (Settings.PosterTitleBelow ? AnimePosterCard.GetTitleFooterHeight(cellWidth) : 0d);

        foreach (var entry in _railViews.Values)
        {
            if (entry.RailCollection != null)
            {
                if (Math.Abs(entry.RailCollection.HeightRequest - (targetHeight + 6d)) > 0.5)
                    entry.RailCollection.HeightRequest = targetHeight + 6d;
#if ANDROID
                if (entry.NativeRailAdapter != null && entry.NativeItems != null)
                {
                    var d = (float)GetDisplayDensity();
                    if (entry.NativeRailSpacing != null)
                        entry.NativeRailSpacing.SpacingPx = (int)Math.Round(10d * Settings.PosterGridZoom * d);
                    foreach (var it in entry.NativeItems)
                    {
                        it.CardWidth = cellWidth;
                        it.CardHeight = targetHeight;
                    }
                    entry.NativeRailAdapter.Update(entry.NativeItems, (int)Math.Round(cellWidth * d), (int)Math.Round(targetHeight * d));
                    if (entry.RailCollection.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                        rv.InvalidateItemDecorations();
                    continue;
                }
#elif !WINDOWS
                if (entry.RailCollection.ItemsLayout is LinearItemsLayout railLayout)
                {
                    var targetSpacing = 10d * Settings.PosterGridZoom;
                    if (Math.Abs(railLayout.ItemSpacing - targetSpacing) > 0.5)
                        railLayout.ItemSpacing = targetSpacing;
                }
                if (entry.RailCollection.ItemsSource is IEnumerable<DiscoverRailCardItem> items)
                {
                    foreach (var it in items)
                    {
                        if (Math.Abs(it.CardHeight - targetHeight) > 0.5 || Math.Abs(it.CardWidth - cellWidth) > 0.5)
                        {
                            it.CardWidth = cellWidth;
                            it.CardHeight = targetHeight;
                            it.NotifySizeChanged();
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
                if (child is AnimePosterCard card)
                {
                    if (Math.Abs(card.HeightRequest - targetHeight) > 0.5)
                        card.HeightRequest = targetHeight;
                    if (Math.Abs(card.WidthRequest - cellWidth) > 0.5)
                        card.WidthRequest = cellWidth;
                }
            }
        }
    }

    // The Explore bento tiles are fixed-size XAML, so the poster zoom never
    // reached them. Scale the whole subtree proportionally (sizes, fonts,
    // spacing, padding, absolute row/column definitions) by the ratio
    // between the new zoom and the one last applied, tracking drift-free
    // through _bentoAppliedZoom (zoom steps are the round picker values).
    private double _bentoAppliedZoom = 1.0;

    private void ApplyBentoZoom()
    {
        var zoom = Settings.PosterGridZoom;
        if (Math.Abs(zoom - _bentoAppliedZoom) < 0.001)
            return;

        var ratio = zoom / _bentoAppliedZoom;
        _bentoAppliedZoom = zoom;

        if (ExploreBentoGrid != null)
            ScaleBentoSubtree(ExploreBentoGrid, ratio);
#if WINDOWS
        if (_exploreScroll != null)
            ScaleBentoSubtree(_exploreScroll, ratio);
#endif
    }

    private static void ScaleBentoSubtree(Element element, double ratio)
    {
        if (element is VisualElement ve)
        {
            if (ve.WidthRequest > 0)
                ve.WidthRequest *= ratio;
            if (ve.HeightRequest > 0)
                ve.HeightRequest *= ratio;
        }

        if (element is View view)
            view.Margin = ScaleThickness(view.Margin, ratio);

        if (element is Layout layout)
            layout.Padding = ScaleThickness(layout.Padding, ratio);
        else if (element is Border borderForPadding)
            borderForPadding.Padding = ScaleThickness(borderForPadding.Padding, ratio);
        else if (element is ContentView contentViewForPadding)
            contentViewForPadding.Padding = ScaleThickness(contentViewForPadding.Padding, ratio);

        if (element is Label label && label.FontSize > 0)
            label.FontSize *= ratio;

        if (element is Microsoft.Maui.Controls.StackLayout stack && stack.Spacing > 0)
            stack.Spacing *= ratio;

        if (element is Grid grid)
        {
            if (grid.RowSpacing > 0)
                grid.RowSpacing *= ratio;
            if (grid.ColumnSpacing > 0)
                grid.ColumnSpacing *= ratio;
            foreach (var col in grid.ColumnDefinitions)
            {
                if (col.Width.GridUnitType == GridUnitType.Absolute && col.Width.Value > 0)
                    col.Width = new GridLength(col.Width.Value * ratio, GridUnitType.Absolute);
            }
            foreach (var row in grid.RowDefinitions)
            {
                if (row.Height.GridUnitType == GridUnitType.Absolute && row.Height.Value > 0)
                    row.Height = new GridLength(row.Height.Value * ratio, GridUnitType.Absolute);
            }
        }

        if (element is Layout layoutView)
        {
            foreach (var child in layoutView.Children)
            {
                if (child is Element childElement)
                    ScaleBentoSubtree(childElement, ratio);
            }
        }
        else if (element is Border border && border.Content is Element borderContent)
        {
            ScaleBentoSubtree(borderContent, ratio);
        }
        else if (element is ContentView contentView && contentView.Content is Element content)
        {
            ScaleBentoSubtree(content, ratio);
        }
        else if (element is ScrollView scrollView && scrollView.Content is Element scrollContent)
        {
            ScaleBentoSubtree(scrollContent, ratio);
        }
    }

    private static Thickness ScaleThickness(Thickness thickness, double ratio) =>
        new Thickness(
            thickness.Left * ratio,
            thickness.Top * ratio,
            thickness.Right * ratio,
            thickness.Bottom * ratio);
}
