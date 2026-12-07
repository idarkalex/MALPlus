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

public partial class AnimePosterCard : ContentView
{
    private static readonly StringToImageSourceConverter PosterImageConverter = new();
    private static Color QuickPlusBgColor => Services.ThemeService.CurrentAccent;
    private static Color QuickMinusBgColor => Services.ThemeService.CurrentChipBg;
    private static readonly CornerRadius QuickTopLeftCorner = new(8, 0, 0, 0);
    private static readonly CornerRadius QuickZeroCorner = new(0);

    public static readonly BindableProperty PosterUrlProperty =
        BindableProperty.Create(nameof(PosterUrl), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnPosterUrlChanged);

    private string _appliedPosterUrl;
    private bool _hadNonNullBindingContext;
    private AnimeItemViewModel _subscribedItemVm;

    /// <summary>
    ///     Set on cards constructed outside a recycled DataTemplate (e.g. live previews) so detaching
    ///     from a parent container never clears their explicit PosterUrl artwork.
    /// </summary>
    public bool IsStandalone { get; set; }

    public static readonly BindableProperty QuickStepEnabledProperty =
        BindableProperty.Create(nameof(QuickStepEnabled), typeof(bool), typeof(AnimePosterCard), true,
            propertyChanged: (b, _, _) =>
            {
                var c = (AnimePosterCard)b;
                c.UpdateTopRightBadgesVisibility();
                c.UpdateQuickStepButtons();
            });

    public bool QuickStepEnabled
    {
        get => (bool)GetValue(QuickStepEnabledProperty);
        set => SetValue(QuickStepEnabledProperty, value);
    }

    public static readonly BindableProperty QuickStepPreviewProperty =
        BindableProperty.Create(nameof(QuickStepPreview), typeof(bool), typeof(AnimePosterCard), false,
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).UpdateQuickStepButtons());

    public bool QuickStepPreview
    {
        get => (bool)GetValue(QuickStepPreviewProperty);
        set => SetValue(QuickStepPreviewProperty, value);
    }

    public static readonly BindableProperty CenterTitleProperty =
        BindableProperty.Create(nameof(CenterTitle), typeof(bool), typeof(AnimePosterCard), false,
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).UpdateTitleAlignment());

    public bool CenterTitle
    {
        get => (bool)GetValue(CenterTitleProperty);
        set => SetValue(CenterTitleProperty, value);
    }

    public static readonly BindableProperty PreviewProgressFractionProperty =
        BindableProperty.Create(nameof(PreviewProgressFraction), typeof(double), typeof(AnimePosterCard), -1d,
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).UpdateProgressBar());

    public double PreviewProgressFraction
    {
        get => (double)GetValue(PreviewProgressFractionProperty);
        set => SetValue(PreviewProgressFractionProperty, value);
    }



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

    private void UpdateQuickStepButtons()
    {
        if (QuickStepLayout == null)
            return;

        double sideMargin = _currentScaleMode == 0 ? 4 : (_currentScaleMode == 2 ? 8 : 6);
        double bottomMargin = _currentScaleMode == 0 ? 3 : (_currentScaleMode == 2 ? 5 : 4);

        var stepMode = Settings.PosterQuickStepMode;
        var itemVm = BindingContext as AnimeItemViewModel;
        bool allowed = QuickStepEnabled && stepMode > 0 && (QuickStepPreview || (itemVm != null && itemVm.IsOnMyList));
        if (!allowed)
        {
            if (QuickStepLayout.IsVisible)
                QuickStepLayout.IsVisible = false;
            var idleMargin = new Thickness(sideMargin, 0, sideMargin, bottomMargin);
            if (TitleLabel.Margin != idleMargin)
                TitleLabel.Margin = idleMargin;
            SetProgressBarRightInset(0d);
            return;
        }

        bool canPlus = itemVm == null ||
                       (itemVm.IncrementEpsVisibility &&
                        (itemVm.AllEpisodesFocused == 0 || itemVm.MyEpisodesFocused < itemVm.AllEpisodesFocused));
        bool canMinus = itemVm == null || itemVm.MyEpisodesFocused > 0;

        bool showPlus = canPlus;
        bool showMinus = (stepMode == 2 || stepMode == 3) && canMinus;

        if (!showPlus && !showMinus)
        {
            if (QuickStepLayout.IsVisible)
                QuickStepLayout.IsVisible = false;
            var idleMargin = new Thickness(sideMargin, 0, sideMargin, bottomMargin);
            if (TitleLabel.Margin != idleMargin)
                TitleLabel.Margin = idleMargin;
            SetProgressBarRightInset(0d);
            return;
        }

        if (QuickStepLayout.Margin != Thickness.Zero)
            QuickStepLayout.Margin = Thickness.Zero;
        if (QuickPlusButton.Opacity != 1.0) QuickPlusButton.Opacity = 1.0;
        if (!QuickPlusButton.IsEnabled) QuickPlusButton.IsEnabled = true;
        if (!Equals(QuickPlusButton.BackgroundColor, QuickPlusBgColor))
            QuickPlusButton.BackgroundColor = QuickPlusBgColor;
        if (!Equals(QuickPlusLabel.TextColor, Colors.White))
            QuickPlusLabel.TextColor = Colors.White;

        if (QuickMinusButton.Opacity != 1.0) QuickMinusButton.Opacity = 1.0;
        if (!QuickMinusButton.IsEnabled) QuickMinusButton.IsEnabled = true;
        if (!Equals(QuickMinusButton.BackgroundColor, QuickMinusBgColor))
            QuickMinusButton.BackgroundColor = QuickMinusBgColor;
        if (!Equals(QuickMinusLabel.TextColor, Colors.White))
            QuickMinusLabel.TextColor = Colors.White;

        double largeSize = _currentScaleMode == 0 ? 26 : (_currentScaleMode == 2 ? 36 : 32);
        double largeFont = _currentScaleMode == 0 ? 12 : (_currentScaleMode == 2 ? 16 : 14);
        double smallSize = _currentScaleMode == 0 ? 20 : (_currentScaleMode == 2 ? 28 : 24);
        double smallFont = _currentScaleMode == 0 ? 9 : (_currentScaleMode == 2 ? 12 : 11);
        double equalSize = _currentScaleMode == 0 ? 24 : (_currentScaleMode == 2 ? 32 : 28);
        double equalFont = _currentScaleMode == 0 ? 11 : (_currentScaleMode == 2 ? 14 : 12.5);

        if (QuickMinusButton.IsVisible != showMinus) QuickMinusButton.IsVisible = showMinus;
        if (QuickPlusButton.IsVisible != showPlus) QuickPlusButton.IsVisible = showPlus;

        double totalWidth = 0;
        if (showPlus && showMinus)
        {
            if (stepMode == 2)
            {
                if (QuickMinusButton.WidthRequest != smallSize) QuickMinusButton.WidthRequest = smallSize;
                if (QuickMinusButton.HeightRequest != smallSize) QuickMinusButton.HeightRequest = smallSize;
                if (QuickMinusLabel.FontSize != smallFont) QuickMinusLabel.FontSize = smallFont;
                SetCornerRadius(QuickMinusButton, QuickTopLeftCorner);

                if (QuickPlusButton.WidthRequest != largeSize) QuickPlusButton.WidthRequest = largeSize;
                if (QuickPlusButton.HeightRequest != largeSize) QuickPlusButton.HeightRequest = largeSize;
                if (QuickPlusLabel.FontSize != largeFont) QuickPlusLabel.FontSize = largeFont;
                SetCornerRadius(QuickPlusButton, QuickTopLeftCorner);
                totalWidth = smallSize + largeSize;
            }
            else
            {
                if (QuickMinusButton.WidthRequest != equalSize) QuickMinusButton.WidthRequest = equalSize;
                if (QuickMinusButton.HeightRequest != equalSize) QuickMinusButton.HeightRequest = equalSize;
                if (QuickMinusLabel.FontSize != equalFont) QuickMinusLabel.FontSize = equalFont;
                SetCornerRadius(QuickMinusButton, QuickTopLeftCorner);

                if (QuickPlusButton.WidthRequest != equalSize) QuickPlusButton.WidthRequest = equalSize;
                if (QuickPlusButton.HeightRequest != equalSize) QuickPlusButton.HeightRequest = equalSize;
                if (QuickPlusLabel.FontSize != equalFont) QuickPlusLabel.FontSize = equalFont;
                SetCornerRadius(QuickPlusButton, QuickZeroCorner);
                totalWidth = equalSize * 2d;
            }
        }
        else if (showPlus)
        {
            double size = stepMode == 3 ? equalSize : largeSize;
            double font = stepMode == 3 ? equalFont : largeFont;
            if (QuickPlusButton.WidthRequest != size) QuickPlusButton.WidthRequest = size;
            if (QuickPlusButton.HeightRequest != size) QuickPlusButton.HeightRequest = size;
            if (QuickPlusLabel.FontSize != font) QuickPlusLabel.FontSize = font;
            SetCornerRadius(QuickPlusButton, QuickTopLeftCorner);
            totalWidth = size;
        }
        else // showMinus only: takes the bottom-right slot
        {
            double size = stepMode == 2 ? largeSize : equalSize;
            double font = stepMode == 2 ? largeFont : equalFont;
            if (QuickMinusButton.WidthRequest != size) QuickMinusButton.WidthRequest = size;
            if (QuickMinusButton.HeightRequest != size) QuickMinusButton.HeightRequest = size;
            if (QuickMinusLabel.FontSize != font) QuickMinusLabel.FontSize = font;
            SetCornerRadius(QuickMinusButton, QuickTopLeftCorner);
            totalWidth = size;
        }

        // Reserve right space on the overlay title so text never collides with flush bottom-right buttons
        var targetTitleMargin = ShowOverlayTitle
            ? new Thickness(sideMargin, 0, totalWidth + 6d, bottomMargin)
            : new Thickness(sideMargin, 0, sideMargin, bottomMargin);
        if (TitleLabel.Margin != targetTitleMargin)
            TitleLabel.Margin = targetTitleMargin;

        SetProgressBarRightInset(totalWidth);

        if (!QuickStepLayout.IsVisible)
            QuickStepLayout.IsVisible = true;
    }

    private void SetProgressBarRightInset(double rightInset)
    {
        if (PosterProgressBar == null)
            return;
        var targetMargin = rightInset > 0d ? new Thickness(0, 0, rightInset, 0) : Thickness.Zero;
        if (PosterProgressBar.Margin != targetMargin)
            PosterProgressBar.Margin = targetMargin;
    }

    private static void SetCornerRadius(Border border, CornerRadius radius)
    {
        if (border.StrokeShape is RoundRectangle rr)
        {
            if (rr.CornerRadius != radius)
                rr.CornerRadius = radius;
        }
        else
        {
            border.StrokeShape = new RoundRectangle { CornerRadius = radius };
        }
    }

    private void OnQuickPlusTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm && vm.IncrementWatchedCommand.CanExecute(null))
            vm.IncrementWatchedCommand.Execute(null);
    }

    private void OnQuickMinusTapped(object sender, TappedEventArgs e)
    {
        if (BindingContext is AnimeItemViewModel vm && vm.DecrementWatchedCommand.CanExecute(null))
            vm.DecrementWatchedCommand.Execute(null);
    }

    /// <summary>
    ///     Raised when a poster is held down. The grid re-raises it as
    ///     <see cref="AnimePosterGrid.ItemLongPressed" />, which is what hosts actually subscribe to.
    /// </summary>
    public event EventHandler<object> LongPressed;

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        ApplyCornerRadius();
#if WINDOWS
        if (_winElement != null)
        {
            _winElement.RightTapped -= OnWinRightTapped;
            _winElement = null;
        }
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
        {
            _winElement = element;
            _winElement.RightTapped += OnWinRightTapped;
        }
#endif
    }

#if ANDROID
    private sealed class RoundedRectOutlineProvider : Android.Views.ViewOutlineProvider
    {
        public float RadiusPx { get; }

        public RoundedRectOutlineProvider(float radiusPx)
        {
            RadiusPx = radiusPx;
        }

        public override void GetOutline(Android.Views.View view, Android.Graphics.Outline outline)
        {
            if (view == null || outline == null || view.Width <= 0 || view.Height <= 0)
                return;
            outline.SetRoundRect(0, 0, view.Width, view.Height, RadiusPx);
        }
    }
#endif

#if WINDOWS
    private Microsoft.UI.Xaml.UIElement _winElement;

    private void OnWinRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        // Touch long-press is already handled by LongPressGestureRecognizer;
        // right-click (mouse, touchpad, pen) opens the same poster options menu on Windows.
        if (e.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
            return;
        e.Handled = true;
        OnLongPressed(this, EventArgs.Empty);
    }
#endif

    private void OnLongPressed(object sender, EventArgs e)
    {
        try
        {
            // The BindingContext is the view model, not the card: the card is recycled by the grid and
            // by this binding, while the model behind it is what an action has to act on.
            var context = BindingContext;
            if (context == null)
                return;

            LongPressed?.Invoke(this, context);

            // Also handed to the enclosing grid directly. A card lives inside a DataTemplate, so the
            // grid cannot subscribe to it from XAML, and five grids each passing their own cell
            // template is exactly the duplication this is meant to remove. Walking up to the grid is
            // what makes one recognizer cover the default template and every custom one.
            var parent = Parent;
            while (parent != null)
            {
                if (parent is AnimePosterGrid grid)
                {
                    grid.RaiseItemLongPressed(context);
                    return;
                }
                parent = parent.Parent;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimePosterCard", "MALPLUS poster long press failed: " + ex.GetType().Name);
        }
    }

    public string PosterUrl
    {
        get => (string)GetValue(PosterUrlProperty);
        set => SetValue(PosterUrlProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string TypeTag
    {
        get => (string)GetValue(TypeTagProperty);
        set => SetValue(TypeTagProperty, value);
    }

    public string ScoreTag
    {
        get => (string)GetValue(ScoreTagProperty);
        set => SetValue(ScoreTagProperty, value);
    }

    public string SeasonTag
    {
        get => (string)GetValue(SeasonTagProperty);
        set => SetValue(SeasonTagProperty, value);
    }

    public bool BadgeVisible
    {
        get => (bool)GetValue(BadgeVisibleProperty);
        set => SetValue(BadgeVisibleProperty, value);
    }

    public string BadgeAccent
    {
        get => (string)GetValue(BadgeAccentProperty);
        set => SetValue(BadgeAccentProperty, value);
    }

    public Color BadgeAccentColor
    {
        get => (Color)GetValue(BadgeAccentColorProperty);
        set => SetValue(BadgeAccentColorProperty, value);
    }

    public string BadgeMain
    {
        get => (string)GetValue(BadgeMainProperty);
        set => SetValue(BadgeMainProperty, value);
    }

    public string BadgeExtra
    {
        get => (string)GetValue(BadgeExtraProperty);
        set => SetValue(BadgeExtraProperty, value);
    }

    public bool TitleOverlay
    {
        get => (bool)GetValue(TitleOverlayProperty);
        set => SetValue(TitleOverlayProperty, value);
    }

    public IEnumerable ChipSource
    {
        get => (IEnumerable)GetValue(ChipSourceProperty);
        set => SetValue(ChipSourceProperty, value);
    }

    public DataTemplate ChipTemplate
    {
        get => (DataTemplate)GetValue(ChipTemplateProperty);
        set => SetValue(ChipTemplateProperty, value);
    }
}
