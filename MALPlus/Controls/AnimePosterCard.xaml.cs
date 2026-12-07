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

    private static void OnPosterUrlChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((AnimePosterCard)bindable).UpdatePosterImage(newValue as string);
    }

    private void UpdatePosterImage(string url)
    {
        if (string.Equals(_appliedPosterUrl, url, StringComparison.Ordinal))
            return;

        _appliedPosterUrl = url;
        if (string.IsNullOrWhiteSpace(url))
        {
            PosterImage.Source = null;
            return;
        }

#if ANDROID
        // Clear any recycled native drawable synchronously without triggering a second MAUI Source pass.
        if (PosterImage.Handler?.PlatformView is Android.Widget.ImageView iv)
            iv.SetImageDrawable(null);
#else
        PosterImage.Source = null;
#endif
        PosterImage.Source = PosterImageConverter.Convert(url, typeof(ImageSource), null, CultureInfo.InvariantCulture) as ImageSource;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        if (_subscribedItemVm != null)
        {
            _subscribedItemVm.PropertyChanged -= OnItemVmPropertyChanged;
            _subscribedItemVm = null;
        }

        if (BindingContext is AnimeItemViewModel itemVm)
        {
            _subscribedItemVm = itemVm;
            _subscribedItemVm.PropertyChanged += OnItemVmPropertyChanged;
        }

        UpdateQuickStepButtons();
        UpdateProgressBar();
        UpdateLeftChipsPosition();
        UpdateTopRightBadgesVisibility();
        UpdateIndicatorsPosition();

        if (IsStandalone)
            return;

        if (BindingContext != null)
        {
            _hadNonNullBindingContext = true;
            return;
        }

        // Only reset recycled DataTemplate cards returning to the pool; standalone cards never had
        // an item BindingContext and keep their explicit PosterUrl.
        if (_hadNonNullBindingContext)
        {
            _hadNonNullBindingContext = false;
            UpdatePosterImage(null);
        }
    }

    private void OnItemVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnimeItemViewModel.MyEpisodes) ||
            e.PropertyName == nameof(AnimeItemViewModel.IncrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.DecrementEpsVisibility) ||
            e.PropertyName == nameof(AnimeItemViewModel.MyStatus) ||
            e.PropertyName == nameof(AnimeItemViewModel.IsOnMyList) ||
            e.PropertyName == nameof(AnimeItemViewModel.LibraryBadgeMain))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                UpdateQuickStepButtons();
                UpdateProgressBar();
            });
        }
        else if (e.PropertyName == nameof(AnimeItemViewModel.HasTags) ||
                 e.PropertyName == nameof(AnimeItemViewModel.HasNote) ||
                 e.PropertyName == nameof(AnimeItemViewModel.ShowEntryIndicators))
        {
            MainThread.BeginInvokeOnMainThread(() => OnIndicatorChanged(this, null, null));
        }
    }

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(AnimePosterCard), default(string));

    public static readonly BindableProperty TypeTagProperty =
        BindableProperty.Create(nameof(TypeTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).UpdateLeftChipsPosition());

    /// <summary>
    /// Mean score, drawn as a second blue tag under the type tag. Tops and search results used
    /// to spell it out in the counter pill as "Score 8.72", which put a word where a number
    /// belongs and left the type tag alone at the top.
    /// </summary>
    public static readonly BindableProperty ScoreTagProperty =
        BindableProperty.Create(nameof(ScoreTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnScoreTagChanged);

    public static readonly BindableProperty PersonalScoreTagProperty =
        BindableProperty.Create(nameof(PersonalScoreTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnScoreTagChanged);

    public string PersonalScoreTag
    {
        get => (string)GetValue(PersonalScoreTagProperty);
        set => SetValue(PersonalScoreTagProperty, value);
    }

    public static readonly BindableProperty HasScoreTagProperty =
        BindableProperty.Create(nameof(HasScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasScoreTag
    {
        get => (bool)GetValue(HasScoreTagProperty);
        private set => SetValue(HasScoreTagProperty, value);
    }

    public static readonly BindableProperty HasPersonalScoreTagProperty =
        BindableProperty.Create(nameof(HasPersonalScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasPersonalScoreTag
    {
        get => (bool)GetValue(HasPersonalScoreTagProperty);
        private set => SetValue(HasPersonalScoreTagProperty, value);
    }

    public static readonly BindableProperty HasBothScoreTagsProperty =
        BindableProperty.Create(nameof(HasBothScoreTags), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBothScoreTags
    {
        get => (bool)GetValue(HasBothScoreTagsProperty);
        private set => SetValue(HasBothScoreTagsProperty, value);
    }

    public static readonly BindableProperty HasAnyScoreTagProperty =
        BindableProperty.Create(nameof(HasAnyScoreTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasAnyScoreTag
    {
        get => (bool)GetValue(HasAnyScoreTagProperty);
        private set => SetValue(HasAnyScoreTagProperty, value);
    }

    private static void OnScoreTagChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var card = (AnimePosterCard)bindable;
        var hasGlobal = !string.IsNullOrWhiteSpace(card.ScoreTag);
        var hasPersonal = !string.IsNullOrWhiteSpace(card.PersonalScoreTag);
        card.HasScoreTag = hasGlobal;
        card.HasPersonalScoreTag = hasPersonal;
        card.HasBothScoreTags = hasGlobal && hasPersonal;
        card.HasAnyScoreTag = hasGlobal || hasPersonal;
        card.UpdateLeftChipsPosition();
        card.UpdateTopRightBadgesVisibility();
    }

    public static readonly BindableProperty SeasonTagProperty =
        BindableProperty.Create(nameof(SeasonTag), typeof(string), typeof(AnimePosterCard), default(string));

    public static readonly BindableProperty BottomAirTagProperty =
        BindableProperty.Create(nameof(BottomAirTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnBottomAirChanged);

    public string BottomAirTag
    {
        get => (string)GetValue(BottomAirTagProperty);
        set => SetValue(BottomAirTagProperty, value);
    }

    public static readonly BindableProperty EffectiveBottomAirTextProperty =
        BindableProperty.Create(nameof(EffectiveBottomAirText), typeof(string), typeof(AnimePosterCard), default(string));

    public string EffectiveBottomAirText
    {
        get => (string)GetValue(EffectiveBottomAirTextProperty);
        private set => SetValue(EffectiveBottomAirTextProperty, value);
    }

    public static readonly BindableProperty HasBottomAirTagProperty =
        BindableProperty.Create(nameof(HasBottomAirTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBottomAirTag
    {
        get => (bool)GetValue(HasBottomAirTagProperty);
        private set => SetValue(HasBottomAirTagProperty, value);
    }

    private static void OnBottomAirChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var card = (AnimePosterCard)bindable;
        UpdateBottomAir(card);
    }

    private static void UpdateBottomAir(AnimePosterCard card)
    {
        if (!string.IsNullOrWhiteSpace(card.BottomAirTag))
        {
            card.EffectiveBottomAirText = card.BottomAirTag;
            card.HasBottomAirTag = true;
        }
        else if (card.IsAiringExtra)
        {
            card.EffectiveBottomAirText = "● Airing now";
            card.HasBottomAirTag = true;
        }
        else
        {
            card.EffectiveBottomAirText = string.Empty;
            card.HasBottomAirTag = false;
        }
        card.UpdateTopRightBadgesVisibility();
    }

    public static readonly BindableProperty BadgeVisibleProperty =
        BindableProperty.Create(nameof(BadgeVisible), typeof(bool), typeof(AnimePosterCard), false);

    public static readonly BindableProperty BadgeAccentProperty =
        BindableProperty.Create(nameof(BadgeAccent), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnBadgeChanged);

    public static readonly BindableProperty BadgeAccentColorProperty =
        BindableProperty.Create(nameof(BadgeAccentColor), typeof(Color), typeof(AnimePosterCard), Color.FromArgb("#4ADE80"));

    public static readonly BindableProperty BadgeMainProperty =
        BindableProperty.Create(nameof(BadgeMain), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnBadgeChanged);

    public static readonly BindableProperty BadgeExtraProperty =
        BindableProperty.Create(nameof(BadgeExtra), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnBadgeChanged);

    /// <summary>
    /// True when at least one badge carries text. The accent/main pill had no visibility of
    /// its own, so a card with no badges still drew an empty dark blob in the corner.
    /// </summary>
    public static readonly BindableProperty HasBadgeProperty =
        BindableProperty.Create(nameof(HasBadge), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBadge
    {
        get => (bool)GetValue(HasBadgeProperty);
        private set => SetValue(HasBadgeProperty, value);
    }

    /// <summary>
    ///     True when the countdown is worth a separator inside the single merged counter pill.
    /// </summary>
    public static readonly BindableProperty HasBadgeExtraProperty =
        BindableProperty.Create(nameof(HasBadgeExtra), typeof(bool), typeof(AnimePosterCard), false);

    public static readonly BindableProperty IsAiringExtraProperty =
        BindableProperty.Create(nameof(IsAiringExtra), typeof(bool), typeof(AnimePosterCard), false);

    public bool IsAiringExtra
    {
        get => (bool)GetValue(IsAiringExtraProperty);
        private set => SetValue(IsAiringExtraProperty, value);
    }

    public static readonly BindableProperty HasBadgeExtraTopProperty =
        BindableProperty.Create(nameof(HasBadgeExtraTop), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBadgeExtraTop
    {
        get => (bool)GetValue(HasBadgeExtraTopProperty);
        private set => SetValue(HasBadgeExtraTopProperty, value);
    }

    public bool HasBadgeExtra
    {
        get => (bool)GetValue(HasBadgeExtraProperty);
        private set => SetValue(HasBadgeExtraProperty, value);
    }

    private static void OnBadgeChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var card = (AnimePosterCard)bindable;
        card.IsAiringExtra = string.Equals(card.BadgeExtra?.Trim(), "Airing now", StringComparison.OrdinalIgnoreCase);
        card.HasBadge = !string.IsNullOrWhiteSpace(card.BadgeAccent)
                        || !string.IsNullOrWhiteSpace(card.BadgeMain)
                        || (!string.IsNullOrWhiteSpace(card.BadgeExtra) && !card.IsAiringExtra);
        // The dot only earns its place when there is something on both sides of it. The countdown
        // itself shows either way, because on the calendar it is all a non-listed entry has: it
        // used to be gated behind a neighbour, which left those cards with an empty bubble.
        card.HasBadgeExtra = !string.IsNullOrWhiteSpace(card.BadgeExtra)
                              && (!string.IsNullOrWhiteSpace(card.BadgeAccent)
                                  || !string.IsNullOrWhiteSpace(card.BadgeMain))
                              && !card.IsAiringExtra;
        card.HasBadgeExtraTop = !string.IsNullOrWhiteSpace(card.BadgeExtra) && !card.IsAiringExtra;
        UpdateBottomAir(card);
        card.UpdateLeftChipsPosition();
    }

    /// <summary>
    ///     Whether this panel is one where the tag and note indicators belong at all.
    /// </summary>
    /// <remarks>
    ///     Off by default and the grid has to ask for them. These are per library entry facts, so
    ///     they mean nothing on a search result or a recommendation, and only the anime library list
    ///     wants them.
    /// </remarks>
    public static readonly BindableProperty IndicatorsVisibleProperty =
        BindableProperty.Create(nameof(IndicatorsVisible), typeof(bool), typeof(AnimePosterCard), false,
            propertyChanged: OnIndicatorChanged);

    public bool IndicatorsVisible
    {
        get => (bool)GetValue(IndicatorsVisibleProperty);
        set => SetValue(IndicatorsVisibleProperty, value);
    }

    /// <summary>True when the entry carries at least one tag.</summary>
    public static readonly BindableProperty TagsPresentProperty =
        BindableProperty.Create(nameof(TagsPresent), typeof(bool), typeof(AnimePosterCard), false,
            propertyChanged: OnIndicatorChanged);

    public bool TagsPresent
    {
        get => (bool)GetValue(TagsPresentProperty);
        set => SetValue(TagsPresentProperty, value);
    }

    /// <summary>True when the entry carries a note.</summary>
    public static readonly BindableProperty NotePresentProperty =
        BindableProperty.Create(nameof(NotePresent), typeof(bool), typeof(AnimePosterCard), false,
            propertyChanged: OnIndicatorChanged);

    public bool NotePresent
    {
        get => (bool)GetValue(NotePresentProperty);
        set => SetValue(NotePresentProperty, value);
    }

    public static readonly BindableProperty HasTagIndicatorProperty =
        BindableProperty.Create(nameof(HasTagIndicator), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasTagIndicator
    {
        get => (bool)GetValue(HasTagIndicatorProperty);
        private set => SetValue(HasTagIndicatorProperty, value);
    }

    public static readonly BindableProperty HasNoteIndicatorProperty =
        BindableProperty.Create(nameof(HasNoteIndicator), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasNoteIndicator
    {
        get => (bool)GetValue(HasNoteIndicatorProperty);
        private set => SetValue(HasNoteIndicatorProperty, value);
    }

    public static readonly BindableProperty HasAnyIndicatorProperty =
        BindableProperty.Create(nameof(HasAnyIndicator), typeof(bool), typeof(AnimePosterCard), false);

    /// <summary>True when at least one of the two is showing, so the row is only there for them.</summary>
    public bool HasAnyIndicator
    {
        get => (bool)GetValue(HasAnyIndicatorProperty);
        private set => SetValue(HasAnyIndicatorProperty, value);
    }

    /// <summary>
    ///     Recomputes the two indicators from the three inputs, the same way the counter pill is
    ///     derived from its three strings rather than each one carrying its own visibility.
    /// </summary>
    private static void OnIndicatorChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var card = (AnimePosterCard)bindable;
        card.HasTagIndicator = card.IndicatorsVisible && card.TagsPresent && Settings.ShowPosterTags;
        card.HasNoteIndicator = card.IndicatorsVisible && card.NotePresent && Settings.ShowPosterNotes;
        card.HasAnyIndicator = card.HasTagIndicator || card.HasNoteIndicator;
        card.UpdateIndicatorsPosition();
    }

    private void UpdateIndicatorsPosition()
    {
        if (IndicatorsLayout == null)
            return;

        double side = _currentScaleMode == 0 ? 4 : (_currentScaleMode == 2 ? 8 : 6);
        double bottom;
        if (QuickStepLayout != null && QuickStepLayout.IsVisible)
        {
            double quickH = Math.Max(
                QuickPlusButton != null && QuickPlusButton.IsVisible ? QuickPlusButton.HeightRequest : 0,
                QuickMinusButton != null && QuickMinusButton.IsVisible ? QuickMinusButton.HeightRequest : 0);
            if (quickH <= 0)
                quickH = _currentScaleMode == 0 ? 26 : (_currentScaleMode == 2 ? 36 : 32);
            double baseH = ShowBelowTitle ? quickH : Math.Max(quickH, TitleLabel?.HeightRequest ?? 32);
            bottom = baseH + side;
        }
        else if (!ShowBelowTitle)
        {
            double titleH = _currentScaleMode == 0 ? 26 : (_currentScaleMode == 2 ? 38 : 32);
            bottom = titleH + side;
        }
        else
        {
            bottom = side;
        }

        var nextMargin = new Thickness(0, 0, side, bottom);
        if (IndicatorsLayout.Margin != nextMargin)
            IndicatorsLayout.Margin = nextMargin;
    }

    /// <summary>
    ///     Position in a ranked list, as "#20". Empty on any panel that has no ranking.
    /// </summary>
    /// <remarks>
    ///     Its own property rather than one of the generic chips because the grid has to be able to
    ///     leave it blank without a page opting out: a template that always passes it means a panel
    ///     that does not care simply binds an empty string, and the cell's own visibility rule decides
    ///     whether it draws.
    /// </remarks>
    public static readonly BindableProperty RankTagProperty =
        BindableProperty.Create(nameof(RankTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: OnRankChanged);

    public string RankTag
    {
        get => (string)GetValue(RankTagProperty);
        set => SetValue(RankTagProperty, value);
    }

    /// <summary>
    ///     True when there is a rank to draw. Derived, because a Border with no text would still paint
    ///     its background and put a blue rectangle in the corner of every poster in the library.
    /// </summary>
    public static readonly BindableProperty HasRankProperty =
        BindableProperty.Create(nameof(HasRank), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasRank
    {
        get => (bool)GetValue(HasRankProperty);
        private set => SetValue(HasRankProperty, value);
    }

    private static void OnRankChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var card = (AnimePosterCard)bindable;
        card.HasRank = !string.IsNullOrWhiteSpace(card.RankTag);
        card.UpdateTopRightBadgesVisibility();
    }

    private void UpdateLeftChipsPosition()
    {
        if (LeftChipsLayout == null)
            return;
        double side = _currentScaleMode == 0 ? 4 : (_currentScaleMode == 2 ? 8 : 6);
        bool pushDown = _currentScaleMode <= 1 &&
                        HasBadge &&
                        HasBothScoreTags &&
                        string.IsNullOrWhiteSpace(TypeTag);
        double top = pushDown ? side + (_currentScaleMode == 0 ? 18 : 22) : side;
        var nextMargin = new Thickness(side, top, 0, 0);
        if (LeftChipsLayout.Margin != nextMargin)
            LeftChipsLayout.Margin = nextMargin;
    }

    private void UpdateTopRightBadgesVisibility()
    {
        var hasBadges = HasBottomAirTag || HasRank;

        if (BottomBadgesLayout != null)
        {
            BottomBadgesLayout.IsVisible = false;
            BottomBadgesLayout.Margin = new Thickness(0);
        }

        if (DiscoverBottomBadgesLayout != null)
        {
            double side = _currentScaleMode == 0 ? 4 : (_currentScaleMode == 2 ? 8 : 6);
            bool titleBelow = ShowBelowTitle;
            double bottomOffset;
            if (titleBelow)
            {
                bool hasTwoQuickBtns = QuickStepEnabled && Settings.PosterQuickStepMode >= 2;
                double quickH = _currentScaleMode == 0 ? 26 : (_currentScaleMode == 2 ? 36 : 32);
                bottomOffset = hasTwoQuickBtns ? quickH + side : side;
            }
            else
            {
                double titleH = _currentScaleMode == 0 ? 26 : (_currentScaleMode == 2 ? 38 : 32);
                bottomOffset = titleH + side;
            }

            DiscoverBottomBadgesLayout.HorizontalOptions = LayoutOptions.Start;
            DiscoverBottomBadgesLayout.Margin = new Thickness(side, 0, 0, bottomOffset);
            DiscoverBottomBadgesLayout.IsVisible = hasBadges;
        }
    }

    public static readonly BindableProperty TitleOverlayProperty =
        BindableProperty.Create(nameof(TitleOverlay), typeof(bool), typeof(AnimePosterCard), true,
            propertyChanged: OnTitleOverlayChanged);

    public static readonly BindableProperty ShowOverlayTitleProperty =
        BindableProperty.Create(nameof(ShowOverlayTitle), typeof(bool), typeof(AnimePosterCard), true);

    public static readonly BindableProperty ShowBelowTitleProperty =
        BindableProperty.Create(nameof(ShowBelowTitle), typeof(bool), typeof(AnimePosterCard), false);

    public bool ShowOverlayTitle
    {
        get => (bool)GetValue(ShowOverlayTitleProperty);
        private set => SetValue(ShowOverlayTitleProperty, value);
    }

    public bool ShowBelowTitle
    {
        get => (bool)GetValue(ShowBelowTitleProperty);
        private set => SetValue(ShowBelowTitleProperty, value);
    }

    private static void OnTitleOverlayChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((AnimePosterCard)bindable).UpdateTitlePlacement();
    }

    /// <summary>
    ///     Returns the reserved footer height (dp) below a poster when titles are placed under cards.
    /// </summary>
    public static double GetTitleFooterHeight(double cardWidth)
    {
        if (cardWidth > 0 && cardWidth < 110d)
            return 32d;
        if (cardWidth >= 155d)
            return 44d;
        return 38d;
    }

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(double), typeof(AnimePosterCard), -1d,
            propertyChanged: OnCornerRadiusChanged);

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private static void OnCornerRadiusChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((AnimePosterCard)bindable).ApplyCornerRadius();
    }

    public static readonly BindableProperty ChipSourceProperty =
        BindableProperty.Create(nameof(ChipSource), typeof(IEnumerable), typeof(AnimePosterCard), default(IEnumerable));

    public static readonly BindableProperty ChipTemplateProperty =
        BindableProperty.Create(nameof(ChipTemplate), typeof(DataTemplate), typeof(AnimePosterCard),
            default(DataTemplate));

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
