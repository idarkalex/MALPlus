using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using MALPlus.Converters;
using MALPlus.Models.Enums;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class AnimePosterCard
{
    public AnimePosterCard()
    {
        InitializeComponent();
        OuterGrid.BindingContext = this;
        CardClipBorder.HandlerChanged += OnCardClipHandlerChanged;
        Loaded += OnCardLoaded;
        Unloaded += OnCardUnloaded;
        UpdateTitlePlacement();
        ApplyCornerRadius();
#if WINDOWS
        // Desktop has no touch hold: keeping the left button down is how a shelf is dragged, and
        // the recognizer fired half a second into that drag and opened the poster options sheet
        // over the page. Right-click opens the same menu, so the recognizer is removed here.
        for (var i = GestureRecognizers.Count - 1; i >= 0; i--)
        {
            if (GestureRecognizers[i] is LongPressGestureRecognizer longPress)
            {
                longPress.LongPressed -= OnLongPressed;
                GestureRecognizers.RemoveAt(i);
            }
        }
#endif
    }

    private void OnCardClipHandlerChanged(object sender, EventArgs e)
    {
        ApplyCornerRadius();
    }

    private void OnCardLoaded(object sender, EventArgs e)
    {
        Settings.RoundedPostersChanged -= OnRoundedPostersChanged;
        Settings.RoundedPostersChanged += OnRoundedPostersChanged;
        Settings.PosterTitleBelowChanged -= OnPosterTitleBelowChanged;
        Settings.PosterTitleBelowChanged += OnPosterTitleBelowChanged;
        Settings.PosterQuickStepModeChanged -= OnPosterQuickStepModeChanged;
        Settings.PosterQuickStepModeChanged += OnPosterQuickStepModeChanged;
        Settings.ShowPosterProgressBarChanged -= OnShowPosterProgressBarChanged;
        Settings.ShowPosterProgressBarChanged += OnShowPosterProgressBarChanged;
        UpdateTitlePlacement();
        UpdateTitleAlignment();
        ApplyCornerRadius();
        UpdateQuickStepButtons();
        UpdateProgressBar();
        UpdateLeftChipsPosition();
        UpdateTopRightBadgesVisibility();
        UpdateIndicatorsPosition();
    }

    private void OnCardUnloaded(object sender, EventArgs e)
    {
        Settings.RoundedPostersChanged -= OnRoundedPostersChanged;
        Settings.PosterTitleBelowChanged -= OnPosterTitleBelowChanged;
        Settings.PosterQuickStepModeChanged -= OnPosterQuickStepModeChanged;
        Settings.ShowPosterProgressBarChanged -= OnShowPosterProgressBarChanged;
    }

    private void OnShowPosterProgressBarChanged()
    {
        MainThread.BeginInvokeOnMainThread(UpdateProgressBar);
    }

    private void UpdateTitleAlignment()
    {
        var alignment = CenterTitle ? TextAlignment.Center : TextAlignment.Start;
        if (TitleLabel != null && TitleLabel.HorizontalTextAlignment != alignment)
            TitleLabel.HorizontalTextAlignment = alignment;
        if (BelowTitleLabel != null && BelowTitleLabel.HorizontalTextAlignment != alignment)
            BelowTitleLabel.HorizontalTextAlignment = alignment;
    }

    private void UpdateProgressBar()
    {
        if (PosterProgressBar == null)
            return;

        if (!Settings.ShowPosterProgressBar)
        {
            if (PosterProgressBar.IsVisible)
                PosterProgressBar.IsVisible = false;
            return;
        }

        double fraction = 0;
        if (BindingContext is AnimeItemViewModel itemVm)
        {
            int total = itemVm.AllEpisodesFocused;
            int watched = itemVm.MyEpisodesFocused;
            bool inProgress = total > 0 && watched > 0 && watched < total &&
                              (itemVm.MyStatus == AnimeStatus.Watching ||
                               itemVm.MyStatus == AnimeStatus.OnHold ||
                               itemVm.MyStatus == AnimeStatus.Dropped);
            if (inProgress)
                fraction = Math.Min(1.0, (double)watched / total);
        }
        else if (PreviewProgressFraction > 0d && PreviewProgressFraction < 1.0d)
        {
            fraction = PreviewProgressFraction;
        }

        if (fraction <= 0d)
        {
            if (PosterProgressBar.IsVisible)
                PosterProgressBar.IsVisible = false;
            return;
        }

        if (Math.Abs(PosterProgressBar.ScaleX - fraction) > 0.001)
            PosterProgressBar.ScaleX = fraction;
        if (!PosterProgressBar.IsVisible)
            PosterProgressBar.IsVisible = true;
    }

    private void OnPosterQuickStepModeChanged()
    {
        MainThread.BeginInvokeOnMainThread(UpdateQuickStepButtons);
    }

    private void OnRoundedPostersChanged()
    {
        MainThread.BeginInvokeOnMainThread(ApplyCornerRadius);
    }

    private void OnPosterTitleBelowChanged()
    {
        MainThread.BeginInvokeOnMainThread(UpdateTitlePlacement);
    }

    private int _appliedScaleMode = -1;
    private double _appliedScale = -1d;
    private bool? _appliedTitleBelow;

    private void UpdateTitlePlacement()
    {
        var showBelow = TitleOverlay && Settings.PosterTitleBelow;
        var showOverlay = TitleOverlay && !Settings.PosterTitleBelow;
        if (ShowOverlayTitle != showOverlay)
            ShowOverlayTitle = showOverlay;
        if (ShowBelowTitle != showBelow)
            ShowBelowTitle = showBelow;
        if (_appliedScaleMode == _currentScaleMode &&
            Math.Abs(_appliedScale - _currentScale) < 0.001 &&
            _appliedTitleBelow == showBelow)
            return;
        _appliedScaleMode = _currentScaleMode;
        _appliedScale = _currentScale;
        _appliedTitleBelow = showBelow;
        ApplyCardScale(_currentScale);
    }

    private double ResolveEffectiveCornerRadius()
    {
        var explicitRadius = CornerRadius;
        if (explicitRadius >= 0d)
            return explicitRadius;
        return Settings.RoundedPosters ? 10d : 0d;
    }

    private void ApplyCornerRadius()
    {
        var radiusDp = ResolveEffectiveCornerRadius();
#if ANDROID
        if (CardClipBorder.StrokeShape != null)
            CardClipBorder.StrokeShape = null;

        if (CardClipBorder.Handler?.PlatformView is Android.Views.View platformView)
        {
            if (radiusDp > 0.1d)
            {
                var density = platformView.Resources?.DisplayMetrics?.Density ?? 1f;
                var radiusPx = (float)(radiusDp * density);
                if (platformView.OutlineProvider is RoundedRectOutlineProvider existing &&
                    Math.Abs(existing.RadiusPx - radiusPx) < 0.5f)
                {
                    if (!platformView.ClipToOutline)
                        platformView.ClipToOutline = true;
                }
                else
                {
                    platformView.OutlineProvider = new RoundedRectOutlineProvider(radiusPx);
                    platformView.ClipToOutline = true;
                    platformView.InvalidateOutline();
                }
            }
            else if (platformView.ClipToOutline)
            {
                platformView.ClipToOutline = false;
                platformView.OutlineProvider = Android.Views.ViewOutlineProvider.Background;
                platformView.InvalidateOutline();
            }
        }
#else
        if (radiusDp > 0.1d)
        {
            if (CardClipBorder.StrokeShape is not RoundRectangle rr || rr.CornerRadius.TopLeft != radiusDp)
                CardClipBorder.StrokeShape = new RoundRectangle { CornerRadius = radiusDp };
        }
        else if (CardClipBorder.StrokeShape != null)
        {
            CardClipBorder.StrokeShape = null;
        }
#endif
    }

    private int _currentScaleMode = 1;

    /// <summary>
    ///     Continuous chip/title scale derived from the actual cell width
    ///     (1.0 at the classic 135dp cell). Replaces the old three fixed tiers:
    ///     on desktop the cell width now follows the window and the poster
    ///     zoom, so a stepped tier left chips tiny on giant posters and
    ///     oversized on small ones. Clamped so chips stay readable at the
    ///     88dp zoom floor and don't balloon on poster-wall sizes.
    /// </summary>
    private double _currentScale = 1d;

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
            return;

        int mode = width >= 155 ? 2 : (width < 110 ? 0 : 1);
        double scale = Math.Clamp(width / 135d, 0.7, 2.4);
        // Reapply only when the step changes enough to see (0.04 ~ 0.4sp at
        // classic size): resizing a window would otherwise re-layout every
        // chip on every dp.
        if (mode == _currentScaleMode && Math.Abs(scale - _currentScale) < 0.04)
            return;

        _currentScaleMode = mode;
        _currentScale = scale;
#if WINDOWS
        // On WinUI 3, mutating child layout properties inside OnSizeAllocated (ArrangeOverride)
        // inside a virtualizing CollectionView can trigger a LayoutCycle crash/hang (0x80073b01).
        Dispatcher.Dispatch(() =>
        {
            if (_currentScaleMode == mode && Math.Abs(_currentScale - scale) < 0.001)
            {
                _appliedScaleMode = mode;
                _appliedScale = scale;
                _appliedTitleBelow = TitleOverlay && Settings.PosterTitleBelow;
                ApplyCardScale(scale);
            }
        });
#else
        _appliedScaleMode = mode;
        _appliedScale = scale;
        _appliedTitleBelow = TitleOverlay && Settings.PosterTitleBelow;
        ApplyCardScale(scale);
#endif
    }

    private void ApplyCardScale(double scale)
    {
        // Continuous scale from the cell width (see _currentScale): every
        // chip/title metric derives from the classic 135dp tier, so zooming
        // the poster grid (or resizing the window) scales the overlays with
        // the artwork instead of jumping between three fixed sizes.
        var s = Math.Clamp(scale, 0.7, 2.4);
        var titleBelow = ShowBelowTitle;

        TitleLabel.FontSize = 11 * s;
        TitleLabel.HeightRequest = 32 * s;
        TitleLabel.Margin = new Thickness(6 * s, 0, 6 * s, 4 * s);
        BelowTitleLabel.FontSize = 11.5 * s;
        // MAUI's Windows label handler converts LineHeight (1.15 in XAML) to
        // an absolute pixel value using the font size at the moment the
        // property changes — changing FontSize alone leaves the old absolute
        // line height behind, so scaled-up titles overlap their lines and
        // scaled-down ones clip the second line. Toggle it (after FontSize)
        // to force the handler to recompute it at the new size.
        BelowTitleLabel.LineHeight = 1.151;
        BelowTitleLabel.LineHeight = 1.15;
        BelowTitleLabel.HeightRequest = 34 * s;
        BelowTitleLabel.Margin = new Thickness(3, 5 * s, 3, 1 * s);

        var pad = new Thickness(6 * s, 2 * s);
        LeftChipsLayout.Margin = new Thickness(6 * s, 6 * s, 0, 0);
        TypeTagBorder.Padding = pad;
        TypeTagBorder.ChipFontSize = 9 * s;
        ScoreTagBorder.Padding = pad;
        ScoreGlobalLabel.FontSize = 9 * s;
        ScorePersonalIcon.FontSize = 8 * s;
        ScorePersonalLabel.FontSize = 9 * s;
        SeasonTagBorder.Padding = pad;
        SeasonTagBorder.ChipFontSize = 9 * s;

        BadgeBorder.Padding = pad;
        BadgeAccentLabel.FontSize = 9 * s;
        BadgeMainLabel.FontSize = 9 * s;
        BadgeExtraLabel.FontSize = 9 * s;

        TopRightStack.Margin = new Thickness(0, 6 * s, 6 * s, 0);
        TagIndicatorIcon.FontSize = 12 * s;
        NoteIndicatorIcon.FontSize = 12 * s;

        BottomAirBorder.Padding = pad;
        BottomAirLabel.FontSize = 9 * s;
        RankBorder.Padding = pad;
        RankLabel.FontSize = 9 * s;
        DiscoverBottomBadgesLayout.Margin = new Thickness(0, 0, 6 * s, titleBelow ? 6 * s : 32 * s);
        DiscoverAirBorder.Padding = pad;
        DiscoverAirLabel.FontSize = 9 * s;
        DiscoverRankBorder.Padding = pad;
        DiscoverRankLabel.FontSize = 9 * s;

        // Badge corner radius scales linearly with the chip (the Android
        // look is a lightly rounded rectangle at any size). Quadratic
        // growth overtook half the chip height once zoomed past ~120% and
        // turned every chip into a pill.
        ApplyBadgeCornerRadius(Math.Clamp(6 * s, 3, 9));
        UpdateQuickStepButtons();
        UpdateLeftChipsPosition();
        UpdateTopRightBadgesVisibility();
        UpdateIndicatorsPosition();
#if !WINDOWS
        try
        {
            TypeTagBorder.InvalidateMeasure();
            ScoreTagBorder.InvalidateMeasure();
            SeasonTagBorder.InvalidateMeasure();
            BadgeBorder.InvalidateMeasure();
            BottomAirBorder.InvalidateMeasure();
            RankBorder.InvalidateMeasure();
            DiscoverAirBorder.InvalidateMeasure();
            DiscoverRankBorder.InvalidateMeasure();
            LeftChipsLayout.InvalidateMeasure();
            TopRightStack.InvalidateMeasure();
        }
        catch { }
#endif
    }

    private void ApplyBadgeCornerRadius(double radius)
    {
        foreach (var border in new Border[]
                 {
                     TypeTagBorder, SeasonTagBorder, ScoreTagBorder, BadgeBorder,
                     BottomAirBorder, RankBorder, DiscoverAirBorder, DiscoverRankBorder
                 })
        {
            if (border == null)
                continue;
            if (border.StrokeShape is RoundRectangle rr)
            {
                if (rr.CornerRadius.TopLeft != radius)
                    rr.CornerRadius = radius;
            }
            else
            {
                border.StrokeShape = new RoundRectangle { CornerRadius = radius };
            }
        }
    }
}
