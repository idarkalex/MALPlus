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
