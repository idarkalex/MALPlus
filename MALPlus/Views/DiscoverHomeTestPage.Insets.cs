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

public partial class DiscoverHomeTestPage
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
}
