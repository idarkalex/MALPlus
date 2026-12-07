using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    public SmartObservableCollection<AnimeEpisode> DisplayedEpisodes { get; } = new();
    public ObservableCollection<AnimeReviewData> DisplayedReviews { get; } = new();
    public ObservableCollection<DirectRecommendationData> DisplayedRecommendations { get; } = new();
    public ObservableCollection<AnimeCharacterCard> DisplayedCharacters { get; } = new();
    public ObservableCollection<MangaCharacterCard> DisplayedMangaCharacters { get; } = new();
    public ObservableCollection<StaffCard> DisplayedStaff { get; } = new();
    public ObservableCollection<RelatedAnimeData> DisplayedRelated { get; } = new();

    public string GeneralErrorText => EmptyStateText(_generalError, "Unable to load general details.");
    public bool GeneralErrorVisible => !string.IsNullOrWhiteSpace(_generalError);
    public bool GeneralLoadingVisible => Vm?.LoadingGlobal == true;
    public bool GeneralContentVisible => Vm != null && !Vm.LoadingGlobal && !GeneralErrorVisible;
    public bool GeneralSynopsisEmptyVisible => GeneralContentVisible && string.IsNullOrWhiteSpace(Vm.Synopsis);

    public string DetailsErrorText => EmptyStateText(_detailsError, "Unable to load details.");
    public bool DetailsErrorVisible => !string.IsNullOrWhiteSpace(_detailsError);
    public bool DetailsEmptyVisible => Vm != null && !Vm.LoadingDetails && !DetailsErrorVisible && !HasDetailsContent();
    public bool DetailsContentVisible => Vm != null && !Vm.LoadingDetails && !DetailsErrorVisible && HasDetailsContent();

    public string EpisodesErrorText => EmptyStateText(_episodesError, "Unable to load episodes.");
    public bool EpisodesErrorVisible => !string.IsNullOrWhiteSpace(_episodesError);
    public bool EpisodesLoadingVisible => Vm != null && Vm.LoadingEpisodes && !EpisodesErrorVisible && Vm.Episodes.Count == 0;
    public bool EpisodesEmptyVisible => Vm != null && !Vm.LoadingEpisodes && !EpisodesErrorVisible && Vm.Episodes.Count == 0;
    public bool EpisodesContentVisible => Vm != null && !EpisodesErrorVisible && Vm.Episodes.Count > 0;
    public bool HasFillerEpisodes => Vm?.Episodes?.Any(e => e.Filler) == true;
    public string FilterFillerButtonText => _hideFiller ? "Show filler" : "Hide filler";
    public bool HideFiller
    {
        get => _hideFiller;
        set
        {
            if (_hideFiller == value) return;
            _hideFiller = value;
            OnPropertyChanged(nameof(HideFiller));
            OnPropertyChanged(nameof(FilterFillerButtonText));
            RefreshDisplayedEpisodes(true);
            NotifyStateProperties();
        }
    }

    public string ReviewsErrorText => EmptyStateText(_reviewsError, "Unable to load reviews.");
    public bool ReviewsErrorVisible => !string.IsNullOrWhiteSpace(_reviewsError);
    public bool ReviewsEmptyVisible => Vm != null && !Vm.LoadingReviews && !ReviewsErrorVisible && Vm.Reviews.Count == 0;
    public bool ReviewsContentVisible => Vm != null && !ReviewsErrorVisible && Vm.Reviews.Count > 0;

    public string RecommendationsErrorText => EmptyStateText(_recommendationsError, "Unable to load recommendations.");
    public bool RecommendationsErrorVisible => !string.IsNullOrWhiteSpace(_recommendationsError);
    public bool RecommendationsEmptyVisible => Vm != null && !Vm.LoadingRecommendations && !RecommendationsErrorVisible && Vm.Recommendations.Count == 0;
    public bool RecommendationsContentVisible => Vm != null && !RecommendationsErrorVisible && Vm.Recommendations.Count > 0;

    public string RelatedErrorText => EmptyStateText(_relatedError, "Unable to load related titles.");
    public bool RelatedErrorVisible => !string.IsNullOrWhiteSpace(_relatedError);
    public bool RelatedEmptyVisible => Vm != null && !Vm.LoadingRelated && !RelatedErrorVisible && Vm.RelatedAnime.Count == 0;
    public bool RelatedContentVisible => Vm != null && !RelatedErrorVisible && Vm.RelatedAnime.Count > 0;

    /// <summary>
    /// Related normally shows everything, so this is only a guard for a pathological list.
    /// The old growth path relied on the page reaching its bottom, which a short grid never
    /// does, and there was no visible control at all, so it just looked cut.
    /// </summary>
    public int RelatedRemainingCount =>
        Vm == null ? 0 : Math.Max(0, Vm.RelatedAnime.Count - DisplayedRelated.Count);

    public bool RelatedMoreVisible => DisplayedRelated.Count >= RelatedShowCap && RelatedRemainingCount > 0;

    public string RelatedMoreText => $"Show {RelatedRemainingCount} more";

    private double _relatedCardWidth = 130d;
    public double RelatedCardWidth
    {
        get => _relatedCardWidth;
        private set
        {
            if (Math.Abs(_relatedCardWidth - value) < 0.5) return;
            _relatedCardWidth = value;
            OnPropertyChanged(nameof(RelatedCardWidth));
        }
    }

    private double _relatedCardHeight = 195d;
    public double RelatedCardHeight
    {
        get => _relatedCardHeight;
        private set
        {
            if (Math.Abs(_relatedCardHeight - value) < 0.5) return;
            _relatedCardHeight = value;
            OnPropertyChanged(nameof(RelatedCardHeight));
        }
    }

    private Microsoft.Maui.Layouts.FlexBasis _relatedCardBasis = new Microsoft.Maui.Layouts.FlexBasis(130f, false);
    public Microsoft.Maui.Layouts.FlexBasis RelatedCardBasis
    {
        get => _relatedCardBasis;
        private set
        {
            _relatedCardBasis = value;
            OnPropertyChanged(nameof(RelatedCardBasis));
        }
    }

    private Thickness _relatedCardMargin = new Thickness(0);
    public Thickness RelatedCardMargin
    {
        get => _relatedCardMargin;
        private set
        {
            if (_relatedCardMargin == value) return;
            _relatedCardMargin = value;
            OnPropertyChanged(nameof(RelatedCardMargin));
        }
    }

    private Thickness _relatedPanelPadding = new Thickness(0, 0, 0, 32);
    public Thickness RelatedPanelPadding
    {
        get => _relatedPanelPadding;
        private set
        {
            if (_relatedPanelPadding == value) return;
            _relatedPanelPadding = value;
            OnPropertyChanged(nameof(RelatedPanelPadding));
        }
    }

    public void UpdateRelatedCardDimensions(double viewportWidth)
    {
        if (viewportWidth <= 0) return;
        var gap = Math.Max(0d, MALPlus.XShared.Utils.Settings.PosterGridSpacingDp);
        var outerPad = gap > 0d ? gap * 2d : 0d;
        var marginPerCard = gap;
        var availableWidth = Math.Max(0, viewportWidth - outerPad);
        const double targetCardWidth = 135d;

        int span;
        if (availableWidth < 500d)
        {
            span = 3;
        }
        else
        {
            var calculated = (int)Math.Round(availableWidth / targetCardWidth);
            span = Math.Max(3, calculated);
        }

        var cardSlotWidth = availableWidth / span;
        var cardWidth = Math.Max(60d, Math.Floor(cardSlotWidth - marginPerCard));
        var titleFooter = MALPlus.XShared.Utils.Settings.PosterTitleBelow
            ? MALPlus.Controls.AnimePosterCard.GetTitleFooterHeight(cardWidth)
            : 0d;
        var cardHeight = Math.Round(cardWidth * 1.5d) + titleFooter;

        RelatedCardWidth = cardWidth;
        RelatedCardHeight = cardHeight;
        RelatedCardBasis = new Microsoft.Maui.Layouts.FlexBasis((float)cardSlotWidth, isRelative: false);
        RelatedCardMargin = gap > 0d ? new Thickness(gap / 2d) : new Thickness(0);
        RelatedPanelPadding = gap > 0d ? new Thickness(gap, gap, gap, 32) : new Thickness(0, 0, 0, 32);
    }

    private void OnPosterGridSpacingChanged()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var w = PageScroll?.Width > 0 ? PageScroll.Width : Width;
            if (w > 0)
                UpdateRelatedCardDimensions(w);
        });
    }

    public string CharactersErrorText => EmptyStateText(_charactersError, "Unable to load characters.");
    public bool CharactersErrorVisible => !string.IsNullOrWhiteSpace(_charactersError);
    public bool CharactersEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility && !CharactersErrorVisible &&
        (Vm.AnimeMode ? Vm.AnimeStaffData?.AnimeCharacterPairs?.Count > 0 : Vm.MangaCharacterData?.Count > 0) == false;
    public bool CharactersContentVisible => Vm != null && !Vm.LoadingCharactersVisibility && !CharactersErrorVisible &&
        (Vm.AnimeMode ? Vm.AnimeStaffData?.AnimeCharacterPairs?.Count > 0 : Vm.MangaCharacterData?.Count > 0) == true;

    public string StaffErrorText => EmptyStateText(_staffError, "Unable to load staff.");
    public bool StaffErrorVisible => !string.IsNullOrWhiteSpace(_staffError);
    public bool StaffEmptyVisible => Vm != null && !Vm.LoadingCharactersVisibility && !StaffErrorVisible && (Vm.AnimeStaffData?.AnimeStaff?.Count ?? 0) == 0;
    public bool StaffContentVisible => Vm != null && !Vm.LoadingCharactersVisibility && !StaffErrorVisible && (Vm.AnimeStaffData?.AnimeStaff?.Count ?? 0) > 0;

    /// <summary>
    /// A CollectionView living inside the page's own ScrollView has to be told how tall it
    /// is or it collapses. The rows are a fixed height by design, so the total is exact.
    /// </summary>
    public double CharactersListHeight => CharacterRowHeight * DisplayedCharacters.Count;

    public double MangaCharactersListHeight => CharacterRowHeight * DisplayedMangaCharacters.Count;

    /// <summary>
    ///     Row count times row height, where the rows are three across. The grid lives inside the
    ///     page ScrollView, so without an explicit height it collapses to nothing.
    /// </summary>
    public double StaffListHeight
    {
        get
        {
            var rows = (DisplayedStaff.Count + StaffColumns - 1) / StaffColumns;
            return rows * StaffRowHeight;
        }
    }

    /// <summary>Three across, matching the Span on the staff grid in the XAML.</summary>
    private const int StaffColumns = 3;

    /// <summary>
    ///     The tallest the staff card can get: 96 image + name + two role lines + three 5dp gaps +
    ///     the card's own padding and margin. Measured, not guessed, and it has to cover the two
    ///     role lines case because a fixed row height clips whatever does not fit.
    /// </summary>
    /// <remarks>
    ///     It was 156, which is 19 short of the above: every entry with two role lines had its
    ///     second one cut off. Reducing it further would only hide more.
    /// </remarks>
    private const double StaffRowHeight = 176;

    private double _tabListHeight = 520;
    private bool _tabListHeightSet;

    /// <summary>
    /// Bounded viewport for the character and staff lists. Sizing these to their content
    /// (row height times count) is what stopped them virtualising: the viewport then IS the
    /// list, so MAUI realises every row at once. A shorter box than the content is the whole
    /// trick - the CollectionView recycles, only the visible rows exist, and the memory stays
    /// flat no matter how far the user scrolls. It also means these two lists no longer grow
    /// by chunks, so the scroll driven append in AppendNextProgressiveChunk is not used for
    /// them; the list scrolls itself.
    /// </summary>
    public double TabListHeight
    {
        get => _tabListHeight;
        private set
        {
            if (value <= 0 || Math.Abs(value - _tabListHeight) < 0.5)
                return;
            _tabListHeight = value;
            OnPropertyChanged(nameof(TabListHeight));
        }
    }

    private void UpdateTabListHeight()
    {
        if (PageScroll == null)
            return;
        var viewport = PageScroll.Height;
        if (viewport <= 0 || double.IsNaN(viewport))
            return;
        // Big enough to be worth scrolling, small enough to leave the page something to scroll
        // for the hero. The floor keeps a short list from becoming a two row window.
        const double floor = 320;
        const double heroRoom = 120;
        const double minimumUsable = 160;

        var preferred = viewport * 0.72;
        var ceiling = viewport - heroRoom;

        // On a short viewport the floor and the room left for the hero collide, and
        // Math.Clamp throws Argument_MinMaxValue as soon as min > max. The page has to fit
        // first, so on those viewports the floor is dropped instead of the viewport.
        TabListHeight = ceiling > floor
            ? Math.Clamp(preferred, floor, ceiling)
            : Math.Max(minimumUsable, Math.Min(preferred, ceiling));
        _tabListHeightSet = true;
    }
}
