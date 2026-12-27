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
        BindableProperty.Create(nameof(SeasonTag), typeof(string), typeof(AnimePosterCard), default(string),
            propertyChanged: (b, _, n) => ((AnimePosterCard)b).HasSeasonTag = !string.IsNullOrWhiteSpace(n as string));

    public static readonly BindableProperty HasTypeTagProperty =
        BindableProperty.Create(nameof(HasTypeTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasTypeTag
    {
        get => (bool)GetValue(HasTypeTagProperty);
        private set => SetValue(HasTypeTagProperty, value);
    }

    public static readonly BindableProperty HasSeasonTagProperty =
        BindableProperty.Create(nameof(HasSeasonTag), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasSeasonTag
    {
        get => (bool)GetValue(HasSeasonTagProperty);
        private set => SetValue(HasSeasonTagProperty, value);
    }

    public static readonly BindableProperty HasBadgeAccentProperty =
        BindableProperty.Create(nameof(HasBadgeAccent), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBadgeAccent
    {
        get => (bool)GetValue(HasBadgeAccentProperty);
        private set => SetValue(HasBadgeAccentProperty, value);
    }

    public static readonly BindableProperty HasBadgeMainProperty =
        BindableProperty.Create(nameof(HasBadgeMain), typeof(bool), typeof(AnimePosterCard), false);

    public bool HasBadgeMain
    {
        get => (bool)GetValue(HasBadgeMainProperty);
        private set => SetValue(HasBadgeMainProperty, value);
    }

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
        card.HasBadgeAccent = !string.IsNullOrWhiteSpace(card.BadgeAccent);
        card.HasBadgeMain = !string.IsNullOrWhiteSpace(card.BadgeMain);
        card.HasBadge = card.HasBadgeAccent
                        || card.HasBadgeMain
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

        double side = 6 * _currentScale;
        double bottom;
        if (QuickStepLayout != null && QuickStepLayout.IsVisible)
        {
            double quickH = Math.Max(
                QuickPlusButton != null && QuickPlusButton.IsVisible ? QuickPlusButton.HeightRequest : 0,
                QuickMinusButton != null && QuickMinusButton.IsVisible ? QuickMinusButton.HeightRequest : 0);
            if (quickH <= 0)
                quickH = 32 * _currentScale;
            double baseH = ShowBelowTitle ? quickH : Math.Max(quickH, TitleLabel?.HeightRequest ?? 32 * _currentScale);
            bottom = baseH + side;
        }
        else if (!ShowBelowTitle)
        {
            double titleH = TitleLabel?.HeightRequest > 0 ? TitleLabel.HeightRequest : 32 * _currentScale;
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
        double side = 6 * _currentScale;
        bool pushDown = _currentScale < 1.15 &&
                        HasBadge &&
                        HasBothScoreTags &&
                        string.IsNullOrWhiteSpace(TypeTag);
        double top = pushDown ? side + 22 * _currentScale : side;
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
            double side = 6 * _currentScale;
            bool titleBelow = ShowBelowTitle;
            double bottomOffset;
            if (titleBelow)
            {
                bool hasTwoQuickBtns = QuickStepEnabled && Settings.PosterQuickStepMode >= 2;
                double quickH = 32 * _currentScale;
                bottomOffset = hasTwoQuickBtns ? quickH + side : side;
            }
            else
            {
                double titleH = TitleLabel?.HeightRequest > 0 ? TitleLabel.HeightRequest : 32 * _currentScale;
                bottomOffset = titleH + side;
            }

            if (DiscoverBottomBadgesLayout.HorizontalOptions != LayoutOptions.Start)
                DiscoverBottomBadgesLayout.HorizontalOptions = LayoutOptions.Start;
            var nextMargin = new Thickness(side, 0, 0, bottomOffset);
            if (DiscoverBottomBadgesLayout.Margin != nextMargin)
                DiscoverBottomBadgesLayout.Margin = nextMargin;
            if (DiscoverBottomBadgesLayout.IsVisible != hasBadges)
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
        // Continuous with the card's chip scale: the reserve must cover the
        // below-title label at the same scale (34dp label + 6dp margins
        // = 40dp at the classic 135dp cell). The old three tiers reserved
        // too little height once zoomed in, clipping the under-poster title
        // into the next row, and too little at small cells, truncating it
        // to one line.
        if (cardWidth <= 0)
            return 40d;
        var s = Math.Clamp(cardWidth / 135d, 0.7, 2.4);
        return Math.Clamp(40d * s, 32d, 96d);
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

    private VerticalStackLayout _dynamicChipsHost;

    public static readonly BindableProperty ChipSourceProperty =
        BindableProperty.Create(nameof(ChipSource), typeof(IEnumerable), typeof(AnimePosterCard), default(IEnumerable),
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).SyncDynamicChips());

    public static readonly BindableProperty ChipTemplateProperty =
        BindableProperty.Create(nameof(ChipTemplate), typeof(DataTemplate), typeof(AnimePosterCard),
            default(DataTemplate),
            propertyChanged: (b, _, _) => ((AnimePosterCard)b).SyncDynamicChips());

    private void SyncDynamicChips()
    {
        var source = ChipSource;
        var hasItems = false;
        if (source != null)
        {
            foreach (var _ in source)
            {
                hasItems = true;
                break;
            }
        }

        if (!hasItems)
        {
            if (_dynamicChipsHost != null)
            {
                _dynamicChipsHost.IsVisible = false;
                BindableLayout.SetItemsSource(_dynamicChipsHost, null);
            }
            return;
        }

        if (_dynamicChipsHost == null)
        {
            _dynamicChipsHost = new VerticalStackLayout
            {
                Spacing = 0,
                HorizontalOptions = LayoutOptions.Start
            };
            LeftChipsLayout?.Children.Add(_dynamicChipsHost);
        }

        BindableLayout.SetItemTemplate(_dynamicChipsHost, ChipTemplate);
        BindableLayout.SetItemsSource(_dynamicChipsHost, source);
        _dynamicChipsHost.IsVisible = true;
    }
}
