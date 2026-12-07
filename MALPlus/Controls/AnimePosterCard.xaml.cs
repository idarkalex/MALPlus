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
