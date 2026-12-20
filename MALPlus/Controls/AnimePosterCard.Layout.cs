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
        PosterImage.HandlerChanged += OnPosterImageHandlerChanged;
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

    private bool _cardMetricsInitialized;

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
        if (!_cardMetricsInitialized ||
            _appliedTitleBelow != (TitleOverlay && Settings.PosterTitleBelow))
        {
            _cardMetricsInitialized = true;
            UpdateTitlePlacement();
            UpdateTitleAlignment();
            ApplyCornerRadius();
            UpdateQuickStepButtons();
            UpdateProgressBar();
            UpdateLeftChipsPosition();
            UpdateTopRightBadgesVisibility();
            UpdateIndicatorsPosition();
        }
        else
        {
            ApplyCornerRadius();
            UpdateProgressBar();
        }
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
        if (PosterScrimOverlay != null)
        {
            if (showOverlay && PosterScrimOverlay.Background is not LinearGradientBrush &&
                Resources.TryGetValue("PosterScrimBrush", out var scrimRes) && scrimRes is Brush scrimBrush)
            {
                PosterScrimOverlay.Background = scrimBrush;
            }
            if (PosterScrimOverlay.IsVisible != showOverlay)
                PosterScrimOverlay.IsVisible = showOverlay;
        }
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

    private void ApplyTargetCardWidth(double width, bool invalidateChildren)
    {
        if (width <= 0)
            return;

        int mode = width >= 155 ? 2 : (width < 110 ? 0 : 1);
        double scale = Math.Clamp(width / 135d, 0.7, 2.4);
        var titleBelow = TitleOverlay && Settings.PosterTitleBelow;
        if (_cardMetricsInitialized &&
            mode == _appliedScaleMode &&
            Math.Abs(scale - _appliedScale) < 0.01 &&
            _appliedTitleBelow == titleBelow)
            return;

        _currentScaleMode = mode;
        _currentScale = scale;
        _appliedScaleMode = mode;
        _appliedScale = scale;
        _appliedTitleBelow = titleBelow;
        _cardMetricsInitialized = true;
        ApplyCardScale(scale, invalidateChildren);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
            return;

        if (TargetCardWidth > 0 && Math.Abs(width - TargetCardWidth) < 2d && _appliedScale > 0)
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
                _cardMetricsInitialized = true;
                ApplyCardScale(scale, invalidateChildren: true);
            }
        });
#else
        _appliedScaleMode = mode;
        _appliedScale = scale;
        _appliedTitleBelow = TitleOverlay && Settings.PosterTitleBelow;
        _cardMetricsInitialized = true;
        ApplyCardScale(scale, invalidateChildren: IsLoaded);
#endif
    }

    private void ApplyCardScale(double scale, bool invalidateChildren = true)
    {
        // Continuous scale from the cell width (see _currentScale): every
        // chip/title metric derives from the classic 135dp tier, so zooming
        // the poster grid (or resizing the window) scales the overlays with
        // the artwork instead of jumping between three fixed sizes.
        var s = Math.Clamp(scale, 0.7, 2.4);
        var titleBelow = ShowBelowTitle;

        SetIfChanged(TitleLabel, Label.FontSizeProperty, 11 * s);
        SetIfChanged(TitleLabel, HeightRequestProperty, 32 * s);
        var titleMargin = new Thickness(6 * s, 0, 6 * s, 4 * s);
        if (TitleLabel.Margin != titleMargin)
            TitleLabel.Margin = titleMargin;
        SetIfChanged(BelowTitleLabel, Label.FontSizeProperty, 11.5 * s);
        // MAUI's Windows label handler converts LineHeight (1.15 in XAML) to
        // an absolute pixel value using the font size at the moment the
        // property changes — changing FontSize alone leaves the old absolute
        // line height behind, so scaled-up titles overlap their lines and
        // scaled-down ones clip the second line. Toggle it (after FontSize)
        // to force the handler to recompute it at the new size.
#if WINDOWS
        BelowTitleLabel.LineHeight = 1.151;
        BelowTitleLabel.LineHeight = 1.15;
#endif
        SetIfChanged(BelowTitleLabel, HeightRequestProperty, 34 * s);
        var belowMargin = new Thickness(3, 5 * s, 3, 1 * s);
        if (BelowTitleLabel.Margin != belowMargin)
            BelowTitleLabel.Margin = belowMargin;

        var pad = new Thickness(6.5 * s, 2.5 * s);
        var leftMargin = new Thickness(6 * s, 6 * s, 0, 0);
        if (LeftChipsLayout.Margin != leftMargin)
            LeftChipsLayout.Margin = leftMargin;
        if (TypeTagBorder.Padding != pad) TypeTagBorder.Padding = pad;
        if (Math.Abs(TypeTagBorder.ChipFontSize - 9 * s) > 0.05) TypeTagBorder.ChipFontSize = 9 * s;
        if (ScoreTagBorder.Padding != pad) ScoreTagBorder.Padding = pad;
        SetIfChanged(ScoreGlobalLabel, Label.FontSizeProperty, 9 * s);
        SetIfChanged(ScorePersonalIcon, Label.FontSizeProperty, 8 * s);
        SetIfChanged(ScorePersonalLabel, Label.FontSizeProperty, 9 * s);
        if (SeasonTagBorder.Padding != pad) SeasonTagBorder.Padding = pad;
        if (Math.Abs(SeasonTagBorder.ChipFontSize - 9 * s) > 0.05) SeasonTagBorder.ChipFontSize = 9 * s;

        if (BadgeBorder.Padding != pad) BadgeBorder.Padding = pad;
        SetIfChanged(BadgeAccentLabel, Label.FontSizeProperty, 9 * s);
        SetIfChanged(BadgeMainLabel, Label.FontSizeProperty, 9 * s);
        SetIfChanged(BadgeExtraLabel, Label.FontSizeProperty, 9 * s);

        var topRightMargin = new Thickness(0, 6 * s, 6 * s, 0);
        if (TopRightStack.Margin != topRightMargin) TopRightStack.Margin = topRightMargin;
        SetIfChanged(TagIndicatorIcon, Label.FontSizeProperty, 12 * s);
        SetIfChanged(NoteIndicatorIcon, Label.FontSizeProperty, 12 * s);

        if (BottomAirBorder.Padding != pad) BottomAirBorder.Padding = pad;
        SetIfChanged(BottomAirLabel, Label.FontSizeProperty, 9 * s);
        if (RankBorder.Padding != pad) RankBorder.Padding = pad;
        SetIfChanged(RankLabel, Label.FontSizeProperty, 9 * s);
        var discoverMargin = new Thickness(0, 0, 6 * s, titleBelow ? 6 * s : 32 * s);
        if (DiscoverBottomBadgesLayout.Margin != discoverMargin) DiscoverBottomBadgesLayout.Margin = discoverMargin;
        if (DiscoverAirBorder.Padding != pad) DiscoverAirBorder.Padding = pad;
        SetIfChanged(DiscoverAirLabel, Label.FontSizeProperty, 9 * s);
        if (DiscoverRankBorder.Padding != pad) DiscoverRankBorder.Padding = pad;
        SetIfChanged(DiscoverRankLabel, Label.FontSizeProperty, 9 * s);

        // Badge corner radius matches Android's crisp rounded-rectangle silhouette at any
        // zoom level (avoiding overly rounded pills on Windows where font height is tighter).
        ApplyBadgeCornerRadius(Math.Clamp(4.5 * s, 2.5, 6.5));
        UpdateQuickStepButtons();
        UpdateLeftChipsPosition();
        UpdateTopRightBadgesVisibility();
        UpdateIndicatorsPosition();
#if !WINDOWS
        if (invalidateChildren && IsLoaded)
        {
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
        }
#endif
    }

    private static void SetIfChanged(BindableObject target, BindableProperty property, double value)
    {
        if (target == null)
            return;
        if (target.GetValue(property) is double current && Math.Abs(current - value) <= 0.05)
            return;
        target.SetValue(property, value);
    }

    private void ApplyBadgeCornerRadius(double radius)
    {
        ApplySingleBadgeRadius(TypeTagBorder, radius);
        ApplySingleBadgeRadius(SeasonTagBorder, radius);
        ApplySingleBadgeRadius(ScoreTagBorder, radius);
        ApplySingleBadgeRadius(BadgeBorder, radius);
        ApplySingleBadgeRadius(BottomAirBorder, radius);
        ApplySingleBadgeRadius(RankBorder, radius);
        ApplySingleBadgeRadius(DiscoverAirBorder, radius);
        ApplySingleBadgeRadius(DiscoverRankBorder, radius);
    }

    private static void ApplySingleBadgeRadius(Border border, double radius)
    {
        if (border == null)
            return;
        if (border.StrokeShape is RoundRectangle rr)
        {
            if (Math.Abs(rr.CornerRadius.TopLeft - radius) > 0.05)
                rr.CornerRadius = radius;
        }
        else
        {
            border.StrokeShape = new RoundRectangle { CornerRadius = radius };
        }
    }
}
