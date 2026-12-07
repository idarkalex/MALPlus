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
    private bool? _appliedTitleBelow;

    private void UpdateTitlePlacement()
    {
        var showBelow = TitleOverlay && Settings.PosterTitleBelow;
        var showOverlay = TitleOverlay && !Settings.PosterTitleBelow;
        if (ShowOverlayTitle != showOverlay)
            ShowOverlayTitle = showOverlay;
        if (ShowBelowTitle != showBelow)
            ShowBelowTitle = showBelow;
        if (_appliedScaleMode == _currentScaleMode && _appliedTitleBelow == showBelow)
            return;
        _appliedScaleMode = _currentScaleMode;
        _appliedTitleBelow = showBelow;
        ApplyCardScale(_currentScaleMode);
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

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
            return;

        int mode = width >= 155 ? 2 : (width < 110 ? 0 : 1);
        if (mode == _currentScaleMode)
            return;

        _currentScaleMode = mode;
#if WINDOWS
        // On WinUI 3, mutating child layout properties inside OnSizeAllocated (ArrangeOverride)
        // inside a virtualizing CollectionView can trigger a LayoutCycle crash/hang (0x80073b01).
        Dispatcher.Dispatch(() =>
        {
            if (_currentScaleMode == mode)
            {
                _appliedScaleMode = mode;
                _appliedTitleBelow = TitleOverlay && Settings.PosterTitleBelow;
                ApplyCardScale(mode);
            }
        });
#else
        _appliedScaleMode = mode;
        _appliedTitleBelow = TitleOverlay && Settings.PosterTitleBelow;
        ApplyCardScale(mode);
#endif
    }

    private void ApplyCardScale(int mode)
    {
        var titleBelow = ShowBelowTitle;
        switch (mode)
        {
            case 0: // Compact (e.g. 4-5 columns)
                TitleLabel.FontSize = 9.5;
                TitleLabel.HeightRequest = 26;
                TitleLabel.Margin = new Thickness(4, 0, 4, 3);
                BelowTitleLabel.FontSize = 10;
                BelowTitleLabel.HeightRequest = 27;
                BelowTitleLabel.Margin = new Thickness(3, 4, 3, 1);

                var pad0 = new Thickness(4, 1.5);
                LeftChipsLayout.Margin = new Thickness(4, 4, 0, 0);
                TypeTagBorder.Padding = pad0;
                TypeTagBorder.ChipFontSize = 7.5;
                ScoreTagBorder.Padding = pad0;
                ScoreGlobalLabel.FontSize = 7.5;
                ScorePersonalIcon.FontSize = 7;
                ScorePersonalLabel.FontSize = 7.5;
                SeasonTagBorder.Padding = pad0;
                SeasonTagBorder.ChipFontSize = 7.5;

                BadgeBorder.Padding = pad0;
                BadgeAccentLabel.FontSize = 7.5;
                BadgeMainLabel.FontSize = 7.5;
                BadgeExtraLabel.FontSize = 7.5;

                TopRightStack.Margin = new Thickness(0, 4, 4, 0);
                TagIndicatorIcon.FontSize = 10;
                NoteIndicatorIcon.FontSize = 10;

                BottomAirBorder.Padding = pad0;
                BottomAirLabel.FontSize = 7.5;
                RankBorder.Padding = pad0;
                RankLabel.FontSize = 7.5;
                DiscoverBottomBadgesLayout.Margin = new Thickness(0, 0, 4, titleBelow ? 4 : 27);
                DiscoverAirBorder.Padding = pad0;
                DiscoverAirLabel.FontSize = 7.5;
                DiscoverRankBorder.Padding = pad0;
                DiscoverRankLabel.FontSize = 7.5;
                break;

            case 2: // Large (e.g. 2 columns)
                TitleLabel.FontSize = 13;
                TitleLabel.HeightRequest = 38;
                TitleLabel.Margin = new Thickness(8, 0, 8, 5);
                BelowTitleLabel.FontSize = 13;
                BelowTitleLabel.HeightRequest = 36;
                BelowTitleLabel.Margin = new Thickness(3, 6, 3, 2);

                var pad2 = new Thickness(7.5, 3);
                LeftChipsLayout.Margin = new Thickness(8, 8, 0, 0);
                TypeTagBorder.Padding = pad2;
                TypeTagBorder.ChipFontSize = 10.5;
                ScoreTagBorder.Padding = pad2;
                ScoreGlobalLabel.FontSize = 10.5;
                ScorePersonalIcon.FontSize = 9.5;
                ScorePersonalLabel.FontSize = 10.5;
                SeasonTagBorder.Padding = pad2;
                SeasonTagBorder.ChipFontSize = 10.5;

                BadgeBorder.Padding = pad2;
                BadgeAccentLabel.FontSize = 10.5;
                BadgeMainLabel.FontSize = 10.5;
                BadgeExtraLabel.FontSize = 10.5;

                TopRightStack.Margin = new Thickness(0, 8, 8, 0);
                TagIndicatorIcon.FontSize = 14;
                NoteIndicatorIcon.FontSize = 14;

                BottomAirBorder.Padding = pad2;
                BottomAirLabel.FontSize = 10.5;
                RankBorder.Padding = pad2;
                RankLabel.FontSize = 10.5;
                DiscoverBottomBadgesLayout.Margin = new Thickness(0, 0, 8, titleBelow ? 8 : 40);
                DiscoverAirBorder.Padding = pad2;
                DiscoverAirLabel.FontSize = 10.5;
                DiscoverRankBorder.Padding = pad2;
                DiscoverRankLabel.FontSize = 10.5;
                break;

            default: // Classic / Standard (e.g. 3 columns)
                TitleLabel.FontSize = 11;
                TitleLabel.HeightRequest = 32;
                TitleLabel.Margin = new Thickness(6, 0, 6, 4);
                BelowTitleLabel.FontSize = 11.5;
                BelowTitleLabel.HeightRequest = 32;
                BelowTitleLabel.Margin = new Thickness(3, 5, 3, 1);

                var pad1 = new Thickness(6, 2);
                LeftChipsLayout.Margin = new Thickness(6, 6, 0, 0);
                TypeTagBorder.Padding = pad1;
                TypeTagBorder.ChipFontSize = 9;
                ScoreTagBorder.Padding = pad1;
                ScoreGlobalLabel.FontSize = 9;
                ScorePersonalIcon.FontSize = 8;
                ScorePersonalLabel.FontSize = 9;
                SeasonTagBorder.Padding = pad1;
                SeasonTagBorder.ChipFontSize = 9;

                BadgeBorder.Padding = pad1;
                BadgeAccentLabel.FontSize = 9;
                BadgeMainLabel.FontSize = 9;
                BadgeExtraLabel.FontSize = 9;

                TopRightStack.Margin = new Thickness(0, 6, 6, 0);
                TagIndicatorIcon.FontSize = 12;
                NoteIndicatorIcon.FontSize = 12;

                BottomAirBorder.Padding = pad1;
                BottomAirLabel.FontSize = 9;
                RankBorder.Padding = pad1;
                RankLabel.FontSize = 9;
                DiscoverBottomBadgesLayout.Margin = new Thickness(0, 0, 6, titleBelow ? 6 : 32);
                DiscoverAirBorder.Padding = pad1;
                DiscoverAirLabel.FontSize = 9;
                DiscoverRankBorder.Padding = pad1;
                DiscoverRankLabel.FontSize = 9;
                break;
        }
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
}
