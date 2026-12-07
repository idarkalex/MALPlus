using System;
using MALPlus.Services;
using MALPlus.XShared.Utils;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    private const double DefaultHeroExpandedHeight = 460;
    private const double CompactHeroExpandedHeight = 218;
    private double HeroExpandedHeight => HeroLayout.Current == HeroLayoutVariant.Compact
        ? CompactHeroExpandedHeight
        : DefaultHeroExpandedHeight;
    private double _heroInsetDp;
    private double HeroVisualHeight => HeroExpandedHeight + _heroInsetDp;
    private double HeroCollapsedHeight => GetHeroCollapsedHeight();
    private double HeroCollapseRange => HeroVisualHeight - HeroCollapsedHeight;

    private double GetHeroCollapsedHeight()
    {
        if (HeroLayout.Enabled)
        {
            if (HeroLayout.Current == HeroLayoutVariant.Compact)
            {
                return HeroVisualHeight;
            }

            // The redesign keeps the same expanded hero; what collapses is its bottom content.
            // A keeps the chips inside that content stack; B and C pin the chips to the top of
            // the header, so their pinned row has to be added to the collapsed height to leave
            // room for it above the title row.
            // Every redesign variant (A–E) reuses C's content and pinned chips; only the poster
            // size differs, so the collapsed height is the same for all of them.
            View content = HeroVariantCContent;
            View chips = HeroChipsC;
            if (content != null && content.Height > 60 && !double.IsNaN(content.Height))
            {
                if (chips != null)
                {
                    // The more/play buttons share that row but only their dots/triangle show,
                    // so the chips remain the height the title has to clear.
                    var chipsHeight = chips.Height > 0 && !double.IsNaN(chips.Height) ? chips.Height : 38;
                    var total = content.Height + chipsHeight;
                    return Math.Min(HeroVisualHeight, Math.Round(total));
                }
                return Math.Round(content.Height);
            }
            return 170;
        }

        if (TitleSection != null && TitleSection.Height > 60 && !double.IsNaN(TitleSection.Height))
            return Math.Round(TitleSection.Height);
        return 140;
    }

    /// <summary>
    ///     Shows the layout the Hero setting asks for. The classic TitleSection and ActionBar stay
    ///     in the tree, hidden, so switching back is one line and there is nothing to rebuild.
    /// </summary>
    private void ApplyHeroLayout()
    {
        var enabled = HeroLayout.Enabled;

        if (HeroRedesign != null)
            HeroRedesign.IsVisible = enabled;
        if (TitleSection != null)
            TitleSection.IsVisible = !enabled;
        if (ActionBar != null)
            ActionBar.IsVisible = !enabled;
        if (TabStripScroll != null)
            TabStripScroll.Padding = enabled ? new Thickness(14, 12, 14, 8) : new Thickness(14, 0, 14, 8);

        if (!enabled)
        {
            if (PosterContainer != null)
                PosterContainer.IsVisible = true;
            if (PosterTapTarget != null)
                PosterTapTarget.IsVisible = true;
            ApplyHeroInsets(false);
            return;
        }

        var variant = HeroLayout.Current;
        var isCompact = variant == HeroLayoutVariant.Compact;

        if (PosterContainer != null)
            PosterContainer.IsVisible = !isCompact;
        if (PosterTapTarget != null)
            PosterTapTarget.IsVisible = !isCompact;

        // FramedPoster and TopBanner reuse C's hero (chips on top, big action row, progress line);
        // Compact uses its own split layout.
        if (HeroVariantA != null)
            HeroVariantA.IsVisible = false;
        if (HeroVariantB != null)
            HeroVariantB.IsVisible = false;
        if (HeroVariantC != null)
            HeroVariantC.IsVisible = !isCompact;
        if (HeroVariantCompact != null)
            HeroVariantCompact.IsVisible = isCompact;

        if (HeroRowC != null)
            HeroRowC.IsVisible = false;
        if (HeroRowG != null)
            HeroRowG.IsVisible = true;
        if (HeroProgressHostC != null)
            HeroProgressHostC.IsVisible = true;

        if (HeroRowB != null)
            HeroRowB.IsVisible = false;
        if (HeroRowD != null)
            HeroRowD.IsVisible = false;
        if (HeroRowE != null)
            HeroRowE.IsVisible = false;
        if (HeroRowF != null)
            HeroRowF.IsVisible = false;

        if (HeroTrailerHostB != null)
            HeroTrailerHostB.IsVisible = false;
        if (HeroTrailerGlyphD != null)
            HeroTrailerGlyphD.IsVisible = false;
        if (HeroTrailerGlyphE != null)
            HeroTrailerGlyphE.IsVisible = false;
        if (HeroTrailerGlyphF != null)
            HeroTrailerGlyphF.IsVisible = false;

        ApplyHeroPosterSize(variant);
        ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar);
    }

    private double PosterTopInset() => 0;

    /// <summary>
    ///     The B-family hero is drawn behind the status bar. The page keeps its safe area, so the
    ///     header is pulled up by the inset and the hero grows upward by the same amount: its
    ///     bottom, and therefore the ActionBar and the tabs, stay exactly where they were. A, C
    ///     and Classic keep the old inset.
    /// </summary>
    private void ApplyHeroInsets(bool bleed)
    {
        var inset = 0d;
        if (bleed)
        {
            inset = GetTopInsetDp();
            // The insets are not guaranteed to be readable while the page is still being built.
            if (inset <= 0 && _heroInsetRetry++ < 8)
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100),
                    () => ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar));
        }
        else
        {
            _heroInsetRetry = 0;
        }

        _heroInsetDp = inset;
        var heroHeight = HeroExpandedHeight + inset;

        if (HeroContainer != null)
            HeroContainer.HeightRequest = heroHeight;
        if (HeroVisual != null)
            HeroVisual.HeightRequest = heroHeight;
        if (HeroRedesign != null)
            HeroRedesign.HeightRequest = heroHeight;
        if (HeaderFlow != null)
        {
            HeaderFlow.Margin = new Thickness(0, 0, 0, 0);
            HeaderFlow.TranslationY = 0;
            // Invalidate the cached progress so ApplyHeroState re-applies the current scroll
            // offset instead of leaving HeaderFlow stale while Poster/Chips stay collapsed.
            _lastHeroProgress = double.NaN;
            ApplyHeroState(PageScroll?.ScrollY ?? 0);
        }
        // The poster is vertically centred, so the extra space would move it down half an inset.
        // A bottom margin gives that space back and leaves the poster where it was.
        if (PosterContainer != null)
            PosterContainer.Margin = new Thickness(0, PosterTopInset(), 0, inset);
        if (PosterTapTarget != null)
            PosterTapTarget.Margin = new Thickness(0, 56 + inset, 0, 0);

        var bInset = 0d;
        // A and B bleed, so their pinned chips carry the status-bar inset; C/D/E keep the old inset.
        var cInset = HeroLayout.BleedsUnderStatusBar ? inset : 0;

        if (HeroTopActionsA != null)
            HeroTopActionsA.Margin = new Thickness(0, 12 + cInset, 12, 0);
        if (HeroChipsB != null)
            HeroChipsB.Padding = new Thickness(20, 12 + bInset, 20, 0);
        if (HeroMoreB != null)
            HeroMoreB.Margin = new Thickness(0, -2 + bInset, 8, 0);
        if (HeroTrailerHostB != null)
            HeroTrailerHostB.Margin = new Thickness(8, -2 + bInset, 0, 0);
        if (HeroChipsC != null)
            HeroChipsC.Padding = new Thickness(20, 12 + cInset, 20, 0);
        if (HeroMoreC != null)
            HeroMoreC.Margin = new Thickness(0, -2 + cInset, 8, 0);
        if (HeroPlayLeftC != null)
            HeroPlayLeftC.Margin = new Thickness(8, -2 + cInset, 0, 0);
        if (HeroCompactContent != null)
            HeroCompactContent.Padding = new Thickness(16, 10 + cInset, 16, 12);

        Dispatcher.Dispatch(UpdateHeaderSpacer);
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

    /// <summary>
    ///     Re-points the hero's fades at the current theme's sheet colour. Several stops were
    ///     hardcoded to #0A1F2E (the Dark theme sheet), so on Charcoal (#0D0D0D) and RealDark
    ///     (#000000) the hero faded to navy and the strip under the tabs painted a blue band.
    ///     The base fade melts into the body (last two stops = sheet), and the header fade is
    ///     opaque sheet at the top and transparent at the bottom.
    /// </summary>
    private void UpdateHeroGradientTheme()
    {
        var sheet = MALPlus.Services.ThemeService.CurrentSheet;

        if (HeroBaseGradient?.Background is LinearGradientBrush baseBrush && baseBrush.GradientStops.Count >= 2)
        {
            baseBrush.GradientStops[^2].Color = sheet;
            baseBrush.GradientStops[^1].Color = sheet;
        }

        if (HeaderFade?.Background is LinearGradientBrush fadeBrush && fadeBrush.GradientStops.Count >= 2)
        {
            fadeBrush.GradientStops[0].Color = sheet;
            fadeBrush.GradientStops[^1].Color = sheet.WithAlpha(0f);
        }
    }

    /// <summary>
    ///     Puts the hero back where it was after a status/score/favourite change. The mutation
    ///     re-lays-out the content and the ScrollView clamps ScrollY (often to 0) before any
    ///     handler runs, so the pre-press position comes from the cached <see cref="_lastHeroScrollY" />,
    ///     not from PageScroll.ScrollY. The scroll is restored on the next dispatcher pass, once the
    ///     new content height is known, and the collapse is re-asserted from it.
    /// </summary>
    private void RestoreHeroScroll(double heroScrollY)
    {
        if (PageScroll == null || heroScrollY <= 0)
            return;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () =>
        {
            if (PageScroll == null)
                return;
            var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
            var target = Math.Clamp(heroScrollY, 0, Math.Max(maxScroll, HeroCollapseRange));
            if (Math.Abs(PageScroll.ScrollY - target) > 1)
                _ = SafeScrollToAsync(PageScroll, 0, target, false);
            ApplyHeroState(target);
        });
    }

    /// <summary>
    /// LAST AIRED only exists while something is actually airing, so the row can end up with a
    /// single field. The fields are packed to the left with a fixed gap so SCORE and STATUS stay
    /// together, and when only one is left it is stretched so the row keeps its shape.
    /// </summary>
    private void UpdateHeroMetaLayout()
    {
        // The redesign has its own status row; the classic meta layout is hidden with TitleSection.
        if (HeroLayout.Enabled)
            return;

        if (HeroMetaLayout == null || StatusMetaGroup == null ||
            LastAiredMetaGroup == null)
            return;

        var vm = Vm;
        bool showLastAired = vm != null && AirTimeUtils.IsCurrentlyAiringStatus(vm.Status) &&
                             !string.IsNullOrWhiteSpace(vm.LastAired);
        // The last aired block is one Grid spanning both rows, so hiding it hides its header and
        // its value together and leaves the row spacing to the Grid rather than to the items.
        LastAiredMetaGroup.IsVisible = showLastAired;

        // When it is the only thing left the row would otherwise sit at the start of a wide grid
        // and the stepper would drift away from it.
        var solo = showLastAired ? null : new View[] { StatusHeaderGroup, StatusMetaGroup };
        if (solo != null)
            foreach (var view in solo)
                view.HorizontalOptions = LayoutOptions.Start;
    }

    /// <summary>
    ///     Absorbs taps on the lower hero content (chips, title, status row) so they never
    ///     fall through to the poster viewer hit area behind it.
    /// </summary>
    private void OnHeroContentAbsorbTapped(object sender, TappedEventArgs e)
    {
    }

    private double _lastHeroProgress = double.NaN;
    private double _lastHeroScrollY;

    private void ResetHeaderLayoutState()
    {
        _headerSpacerRetry = 0;
        if (PageScroll != null)
            _ = SafeScrollToAsync(PageScroll, 0, 0, false);
        if (TabStripScroll != null)
            _ = SafeScrollToAsync(TabStripScroll, 0, 0, false);
        if (HeaderFlow != null)
            HeaderFlow.TranslationY = 0;
        if (TabContentHost != null)
            TabContentHost.TranslationX = 0;
        if (TabContentHost != null)
            TabContentHost.TranslationY = 0;
        _lastHeroProgress = double.NaN;
        ApplyHeroState(0);
        Dispatcher.Dispatch(UpdateHeaderSpacer);
    }

    private void UpdateHeaderSpacer()
    {
        if (HeaderSpacer == null)
            return;
        var bar = (ActionBar?.Height ?? 0) + (TabStripScroll?.Height ?? 0);
        if (bar <= 0)
        {
            if (_headerSpacerRetry++ < 5)
                Dispatcher.Dispatch(UpdateHeaderSpacer);
            return;
        }
        _headerSpacerRetry = 0;
        var height = HeroVisualHeight + bar;
        if (Math.Abs(HeaderSpacer.HeightRequest - height) > 0.5)
            HeaderSpacer.HeightRequest = height;

        if (TabContentHost != null && PageScroll != null && PageScroll.Height > 0)
        {
            var minContent = Math.Max(0, PageScroll.Height - HeroCollapsedHeight - bar);
            if (Math.Abs(TabContentHost.MinimumHeightRequest - minContent) > 0.5)
                TabContentHost.MinimumHeightRequest = minContent;
        }
    }

    private void MaintainScrollOnTabSwitch()
    {
        if (PageScroll == null)
            return;

        var targetScroll = PageScroll.ScrollY;
        if (targetScroll > HeroCollapseRange)
        {
            targetScroll = HeroCollapseRange;
        }

        var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
        if (targetScroll > maxScroll)
        {
            targetScroll = maxScroll;
        }

        if (Math.Abs(PageScroll.ScrollY - targetScroll) > 1)
        {
            _ = SafeScrollToAsync(PageScroll, 0, targetScroll, false);
            ApplyHeroState(targetScroll);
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

    private void ApplyHeroState(double scrollY)
    {
#if WINDOWS
        var clamped = Math.Clamp(scrollY, 0.0, Math.Max(0.0, HeroCollapseRange));
        if (!double.IsNaN(_lastHeroProgress) && Math.Abs(clamped - _lastHeroProgress) < 0.25)
            return;
        _lastHeroProgress = clamped;

        if (HeaderFlow != null)
            HeaderFlow.TranslationY = -clamped;
        UpdateHeroTopActionsTranslation(clamped);
        if (HeroScrim != null)
            HeroScrim.Opacity = Math.Clamp(clamped / Math.Max(1.0, HeroCollapseRange), 0.0, 1.0);
        if (HeaderFade != null)
            HeaderFade.Opacity = HeroScrim != null ? HeroScrim.Opacity : 0;
#else
        if (HeaderFlow == null || HeroContainer == null || PosterContainer == null || HeroScrim == null)
            return;
        if (HeroLayout.Current == HeroLayoutVariant.Compact)
        {
            _lastHeroProgress = 0;
            HeaderFlow.TranslationY = 0;
            HeroScrim.Opacity = 0;
            if (HeaderFade != null)
                HeaderFade.Opacity = 0;
            return;
        }
        var progress = GetCollapseProgress(scrollY);
        if (!double.IsNaN(_lastHeroProgress) && Math.Abs(progress - _lastHeroProgress) < 0.001)
            return;
        _lastHeroProgress = progress;

        var offset = HeroCollapseRange * progress;
        HeaderFlow.TranslationY = -offset;
        UpdateHeroTopActionsTranslation(offset);
        var targetScale = GetPosterTargetScale();
        var scale = 1 + (targetScale - 1) * progress;
        PosterContainer.ScaleX = scale;
        PosterContainer.ScaleY = scale;
        PosterContainer.TranslationY = offset * 0.5;
        HeroScrim.Opacity = progress;
        if (HeaderFade != null)
            HeaderFade.Opacity = progress;
#endif
    }

    private void UpdateHeroTopActionsTranslation(double offset)
    {
        if (HeroTopActionsA != null)
            HeroTopActionsA.TranslationY = offset;
        // B and C pin the chip row to the top of the header, so it stays visible in the
        // collapsed hero exactly like A's chips do. The more/play buttons sit on that same
        // row, so they get the same translation and stay visible with the chips instead of
        // scrolling away. A's chips and buttons are already part of the bottom content stack
        // and must not be translated twice.
        if (HeroChipsB != null)
            HeroChipsB.TranslationY = offset;
        if (HeroChipsC != null)
            HeroChipsC.TranslationY = offset;
        if (HeroMoreB != null)
            HeroMoreB.TranslationY = offset;
        if (HeroTrailerHostB != null)
            HeroTrailerHostB.TranslationY = offset;
        if (HeroMoreC != null)
            HeroMoreC.TranslationY = offset;
        if (HeroPlayLeftC != null)
            HeroPlayLeftC.TranslationY = offset;
    }

    private double GetCollapseProgress(double scrollY)
    {
        var range = HeroCollapseRange;
        if (range <= 0)
            return 1;
        return Math.Clamp(Math.Max(0, scrollY) / range, 0, 1);
    }

    private double GetPosterTargetScale()
    {
        var availableWidth = PageScroll?.Width ?? 0;
        var posterWidth = PosterContainer?.Width ?? 0;
        if (availableWidth <= 0 || posterWidth <= 0)
            return 1;
        return Math.Max(1, availableWidth / posterWidth);
    }
}
