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
    /// <summary>
    ///     Scales the whole details content (hero, tab strip and every tab panel) as if the
    ///     device were always 393 dp wide. The layout inside runs in reference units and the
    ///     host is scaled uniformly to the real width, so fonts, cards and chips keep the same
    ///     proportions across resolutions instead of mixing fixed sp/dp sizes.
    /// </summary>
    private void ApplyPageScale()
    {
        if (PageRoot == null || ScaledPageHost == null)
            return;
        var width = PageRoot.Width;
        var height = PageRoot.Height;
        if (width <= 0 || height <= 0 || double.IsNaN(width) || double.IsNaN(height))
            return;

        // Wide windows (desktop/tablet) keep the normal dp layout; phones scale to the
        // reference width so 360/393/407/411 dp all show the same design proportions.
        var scale = width > 600
            ? 1
            : Math.Clamp(width / CompactHeroRefWidth, CompactHeroMinScale, CompactHeroMaxScale);
        if (double.IsNaN(scale) || scale <= 0)
            return;

        _pageVisualScale = scale;
        var virtualWidth = Math.Round(width / scale, 2);
        var virtualHeight = Math.Round(height / scale, 2);

        if (ScaledPageHost.HorizontalOptions != LayoutOptions.Start)
            ScaledPageHost.HorizontalOptions = LayoutOptions.Start;
        if (ScaledPageHost.VerticalOptions != LayoutOptions.Start)
            ScaledPageHost.VerticalOptions = LayoutOptions.Start;
        if (ScaledPageHost.AnchorX != 0)
            ScaledPageHost.AnchorX = 0;
        if (ScaledPageHost.AnchorY != 0)
            ScaledPageHost.AnchorY = 0;
        if (Math.Abs(ScaledPageHost.WidthRequest - virtualWidth) > 0.01)
            ScaledPageHost.WidthRequest = virtualWidth;
        if (Math.Abs(ScaledPageHost.HeightRequest - virtualHeight) > 0.01)
            ScaledPageHost.HeightRequest = virtualHeight;
        if (Math.Abs(ScaledPageHost.Scale - scale) > 0.0001)
            ScaledPageHost.Scale = scale;

        RefreshPageFontsOnDensityChange();
    }

    private double _lastRefreshedDensity = -1;

    /// <summary>
    ///     Android keeps the already-resolved pixel text size in each TextView when the display
    ///     density changes at runtime (wm density / display size), so existing labels keep the
    ///     old density while new ones use the new one: a mix of letter sizes. Re-running the Font
    ///     mapping on every label/button rebuilds their text size with the current metrics.
    /// </summary>
    private void RefreshPageFontsOnDensityChange()
    {
#if ANDROID
        var density = GetDisplayDensity();
        if (Math.Abs(density - _lastRefreshedDensity) < 0.001)
            return;
        _lastRefreshedDensity = density;
        RefreshFontsInTree(ScaledPageHost);
#endif
    }

#if ANDROID
    private static void RefreshFontsInTree(Element element)
    {
        if (element == null)
            return;
        if (element is Label or Button)
        {
            try
            {
                element.Handler?.UpdateValue("Font");
            }
            catch
            {
                // Best effort: a handler out of sync at this instant must not break resizing.
            }
        }
        if (element is IVisualTreeElement tree)
        {
            foreach (var child in tree.GetVisualChildren())
            {
                if (child is Element childElement)
                    RefreshFontsInTree(childElement);
            }
        }
    }
#endif

    private void OnPageRootSizeChanged(object sender, EventArgs e)
    {
        ApplyPageScale();
    }

    private void OnPageViewportSizeChanged(object sender, EventArgs e)
    {
        if (PageScroll == null)
            return;
        var width = PageScroll.Width;
        var height = PageScroll.Height;
        if (Math.Abs(width - _lastViewportWidth) < 0.5 && Math.Abs(height - _lastViewportHeight) < 0.5)
            return;
        _lastViewportWidth = width;
        _lastViewportHeight = height;
        UpdateRelatedCardDimensions(width);
        ApplyHeroPosterSize(HeroLayout.Current);
        if (HeroLayout.Current == HeroLayoutVariant.Compact)
            ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar);
        ApplyTabStripScale();
        ApplyHeroState(PageScroll.ScrollY);
        UpdateTabListHeight();
        Dispatcher.Dispatch(UpdateHeaderSpacer);
    }


    private ImageViewerOverlay _imageViewer;
    private ImageViewerOverlay EnsureImageViewer()
    {
        if (_imageViewer == null)
        {
            _imageViewer = new ImageViewerOverlay { ZIndex = 400 };
            PageRoot?.Children.Add(_imageViewer);
        }
        return _imageViewer;
    }

    /// <summary>
    ///     Opens the cover at its original size, with the save action.
    /// </summary>
    private void OnPosterTapped(object sender, TappedEventArgs e)
    {
        if (PageScroll != null && PageScroll.ScrollY > Math.Max(40, HeroCollapseRange * 0.45))
            return;
        var vm = Vm;
        if (vm == null || string.IsNullOrWhiteSpace(vm.DetailImage))
            return;
        EnsureImageViewer().Show(vm.DetailImage, vm.Title);
    }

    /// <summary>
    ///     The redesign's poster hit area is a Button (a bare BoxView is not reliably hit-tested),
    ///     so it needs the Clicked signature rather than the gesture one.
    /// </summary>
    private void OnPosterButtonClicked(object sender, EventArgs e) => OnPosterTapped(sender, null);

    protected override bool OnBackButtonPressed()
    {
        if (_imageViewer != null && _imageViewer.IsOpen)
        {
            _imageViewer.Hide();
            return true;
        }
        return base.OnBackButtonPressed();
    }

    private double _headerPanVelocityY;
    private long _headerPanLastTicks;

    private void OnHeaderPanUpdated(object sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _headerPanActive = true;
                _headerPanLastY = e.TotalY;
                _headerPanVelocityY = 0;
                _headerPanLastTicks = Environment.TickCount64;
                break;
            case GestureStatus.Running:
                if (!_headerPanActive || PageScroll == null)
                    return;
                var currentY = e.TotalY;
                var deltaY = currentY - _headerPanLastY;
                _headerPanLastY = currentY;
                if (Math.Abs(deltaY) < 0.1)
                    return;
                if (Math.Abs(e.TotalX) > Math.Max(12, Math.Abs(e.TotalY) * 1.5))
                    return;
                var now = Environment.TickCount64;
                var dt = Math.Max(1, now - _headerPanLastTicks);
                _headerPanVelocityY = deltaY / dt;
                _headerPanLastTicks = now;
                var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
                var target = Math.Clamp(PageScroll.ScrollY - deltaY, 0, maxScroll);
                _ = SafeScrollToAsync(PageScroll, 0, target, false);
                break;
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                if (_headerPanActive && PageScroll != null && Math.Abs(_headerPanVelocityY) > 0.15)
                {
                    var max = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
                    var fling = Math.Clamp(PageScroll.ScrollY - _headerPanVelocityY * 180.0, 0, max);
                    _ = SafeScrollToAsync(PageScroll, 0, fling, true);
                }
                _headerPanActive = false;
                _headerPanLastY = 0;
                _headerPanVelocityY = 0;
                break;
        }
    }

    public void OnBoundedListScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        // Characters and staff are sized to their content again and sit inside the page
        // ScrollView, so the page moves when they are scrolled and this handler has nothing left
        // to do. It is kept only as a spare hook: wiring it again would be a mistake, because the
        // hero has to follow the page scroll and nothing else.
    }

    private void OnPageScrolled(object sender, ScrolledEventArgs e)
    {
        MALPlus.Services.UiWatchdog.Phase("scroll");
        // Cache the last real scroll position. A status/score/favourite change re-lays-out the
        // content and the ScrollView clamps ScrollY (often to 0) before the press handler runs,
        // so the pre-press value has to come from here, not from PageScroll.ScrollY.
        _lastHeroScrollY = e.ScrollY;
        Vm?.NotifyUserScrolled();
#if WINDOWS
        var clamped = Math.Clamp(e.ScrollY, 0.0, Math.Max(0.0, HeroCollapseRange));
        if (HeaderFlow != null)
        {
            HeaderFlow.TranslationY = -clamped;
        }
        UpdateHeroTopActionsTranslation(clamped);
        if (HeroScrim != null)
        {
            HeroScrim.Opacity = Math.Clamp(e.ScrollY / Math.Max(1.0, HeroCollapseRange), 0.0, 1.0);
        }
#else
        ApplyHeroState(e.ScrollY);
#endif
        var near = IsNearPageBottom(e.ScrollY);
        if (!near)
        {
            _lastProgressiveAppendScrollY = double.NaN;
            return;
        }

        var now = Environment.TickCount64;
        if (now - _lastProgressiveAppendTimestamp < ProgressiveAppendCooldownMs)
            return;

        if (!double.IsNaN(_lastProgressiveAppendScrollY))
        {
            if (e.ScrollY < _lastProgressiveAppendScrollY)
                _lastProgressiveAppendScrollY = e.ScrollY;
            else if (e.ScrollY - _lastProgressiveAppendScrollY < ProgressiveAppendScrollDelta)
                return;
        }

        _lastProgressiveAppendTimestamp = now;
        _lastProgressiveAppendScrollY = e.ScrollY;
        if (!_progressiveAppendQueued)
        {
            _progressiveAppendQueued = true;
            Dispatcher.Dispatch(() =>
            {
                _progressiveAppendQueued = false;
                AppendNextProgressiveChunk();
            });
        }
    }

    private bool _progressiveAppendQueued;

    private bool IsNearPageBottom(double scrollY)
    {
        if (PageScroll == null)
            return false;
        var contentHeight = PageScroll.ContentSize.Height;
        if (contentHeight <= 0 || double.IsNaN(contentHeight) || double.IsInfinity(contentHeight))
            return false;
        var remaining = contentHeight - scrollY - Math.Max(0, PageScroll.Height);
        return remaining <= Math.Max(400, PageScroll.Height * 0.5);
    }

    private void AppendNextProgressiveChunk()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(AppendNextProgressiveChunk);
            return;
        }
        MALPlus.Services.UiWatchdog.Phase("chunk");
        var tab = Vm?.DetailsPivotSelectedIndex ?? -1;
        // Only the active tab grows, so scrolling a long Episodes list never quietly appends
        // rows to a list nobody is looking at. OnPageScrolled keeps one append per 120px of
        // scroll, which is what makes this safe to run for the three grid tabs as well: their
        // rows are a portrait each, so an unbounded append is a stutter, not a few lines of text.
        switch (tab)
        {
            case 1:
                // Episodes are managed by ranges and loaded per range.
                // No progressive appends into PageScroll to prevent fling freezes and layout thrashing.
                break;
            case 3:
                if (Vm.Reviews.Count > DisplayedReviews.Count)
                {
                    var target = Math.Min(Vm.Reviews.Count, DisplayedReviews.Count + ProgressiveChunkSize);
                    for (var index = DisplayedReviews.Count; index < target; index++)
                        DisplayedReviews.Add(Vm.Reviews[index]);
                }
                break;
            case 4:
                if (Vm.Recommendations.Count > DisplayedRecommendations.Count)
                {
                    var target = Math.Min(Vm.Recommendations.Count, DisplayedRecommendations.Count + RecommendationChunkSize);
                    for (var index = DisplayedRecommendations.Count; index < target; index++)
                        DisplayedRecommendations.Add(Vm.Recommendations[index]);
                }
                break;
            case 5:
                GrowImageTab(Vm.RelatedAnime, DisplayedRelated, ref _relatedShown, MakeRelatedCard, RelatedShowCap);
                NotifyStateProperties();
                break;
            case 6:
                if (!Vm.AnimeMode)
                    GrowImageTab(Vm.MangaCharacterData, DisplayedMangaCharacters,
                        ref _mangaCharactersShown, MakeMangaCharacterCard);
                else
                    GrowImageTab(Vm.AnimeStaffData?.AnimeCharacterPairs, DisplayedCharacters,
                        ref _charactersShown, MakeCharacterCard);
                break;
            case 7:
                GrowImageTab(Vm.AnimeStaffData?.AnimeStaff, DisplayedStaff,
                    ref _staffShown, MakeStaffCard);
                break;
        }

        // A row added to one of these lists changes the height that list is asked to occupy, and
        // that height is a plain number read through a binding, so it does not follow the
        // collection on its own. Without this the list stayed at its old height while its content
        // grew, and the page had empty space to scroll through at the end of it.
        if (tab >= 6 && tab <= 7)
        {
            OnPropertyChanged(nameof(CharactersListHeight));
            OnPropertyChanged(nameof(MangaCharactersListHeight));
            OnPropertyChanged(nameof(StaffListHeight));
        }
    }

    private void OnRelatedMoreTapped(object sender, EventArgs e)
    {
        try
        {
            // Only ever reached past RelatedShowCap, so the character pair limit that the other
            // tabs share does not apply here: it exists for cast lists, not for a grid of posters.
            _relatedShown = Math.Min(Vm.RelatedAnime.Count, _relatedShown + ImageTabChunkSize);
            GrowImageTab(Vm.RelatedAnime, DisplayedRelated, ref _relatedShown, MakeRelatedCard, int.MaxValue);
            NotifyStateProperties();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "Related grow failed: " + ex.GetType().Name);
        }
    }

    private delegate TCard TCardFactory<TSource, TCard>(TSource source);

    private static void GrowImageTab<TSource, TCard>(IReadOnlyList<TSource> source, ObservableCollection<TCard> target,
        ref int shown, TCardFactory<TSource, TCard> factory, int cap = MALPlus.XShared.Comm.Anime.AnimeCharactersStaffQuery.MaxCharacterPairs)
    {
        if (source == null || target == null)
            return;
        // One chunk per pass, and never past what the query already trimmed.
        var next = Math.Min(source.Count, Math.Min(cap, shown + ImageTabChunkSize));
        if (next <= target.Count)
            return;
        for (var index = target.Count; index < next; index++)
            target.Add(factory(source[index]));
        shown = next;
    }

    private static AnimeCharacterCard MakeCharacterCard(
        AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel pair)
        => new AnimeCharacterCard(pair);

    private static MangaCharacterCard MakeMangaCharacterCard(FavouriteViewModel character)
        => new MangaCharacterCard(character);

    private static StaffCard MakeStaffCard(FavouriteViewModel person)
        => new StaffCard(person);

    private static RelatedAnimeData MakeRelatedCard(RelatedAnimeData item)
        => item;

    private void SetTabError(int tabIndex, Exception exception)
    {
        var message = exception == null ? string.Empty : EmptyStateText(string.Empty, "Unable to load this section.");
        _detailsError = tabIndex == 0 ? message : _detailsError;
        _episodesError = tabIndex == 1 ? message : _episodesError;
        _reviewsError = tabIndex == 3 ? message : _reviewsError;
        _recommendationsError = tabIndex == 4 ? message : _recommendationsError;
        _relatedError = tabIndex == 5 ? message : _relatedError;
        _charactersError = tabIndex == 6 ? message : _charactersError;
        _staffError = tabIndex == 7 ? message : _staffError;
        NotifyStateProperties();
    }

    private bool HasDetailsContent()
    {
        return Vm.DetailedDataVisibility ||
               Vm.LeftGenres.Count > 0 ||
               Vm.RightGenres.Count > 0 ||
               Vm.Information.Count > 0 ||
               Vm.Stats.Count > 0 ||
               Vm.OPs.Count > 0 ||
               Vm.EDs.Count > 0;
    }

    private static string EmptyStateText(string value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private void NotifyStateProperties()
    {
        OnPropertyChanged(nameof(GeneralErrorText));
        OnPropertyChanged(nameof(GeneralErrorVisible));
        OnPropertyChanged(nameof(GeneralLoadingVisible));
        OnPropertyChanged(nameof(GeneralContentVisible));
        OnPropertyChanged(nameof(GeneralSynopsisEmptyVisible));
        OnPropertyChanged(nameof(DetailsErrorText));
        OnPropertyChanged(nameof(DetailsErrorVisible));
        OnPropertyChanged(nameof(DetailsEmptyVisible));
        OnPropertyChanged(nameof(DetailsContentVisible));
        OnPropertyChanged(nameof(EpisodesErrorText));
        OnPropertyChanged(nameof(EpisodesErrorVisible));
        OnPropertyChanged(nameof(EpisodesLoadingVisible));
        OnPropertyChanged(nameof(EpisodesEmptyVisible));
        OnPropertyChanged(nameof(EpisodesContentVisible));
        OnPropertyChanged(nameof(HasFillerEpisodes));
        OnPropertyChanged(nameof(FilterFillerButtonText));
        NotifyRangeProperties();
        OnPropertyChanged(nameof(ReviewsErrorText));
        OnPropertyChanged(nameof(ReviewsErrorVisible));
        OnPropertyChanged(nameof(ReviewsEmptyVisible));
        OnPropertyChanged(nameof(ReviewsContentVisible));
        OnPropertyChanged(nameof(RecommendationsErrorText));
        OnPropertyChanged(nameof(RecommendationsErrorVisible));
        OnPropertyChanged(nameof(RecommendationsEmptyVisible));
        OnPropertyChanged(nameof(RecommendationsContentVisible));
        OnPropertyChanged(nameof(RelatedErrorText));
        OnPropertyChanged(nameof(RelatedErrorVisible));
        OnPropertyChanged(nameof(RelatedEmptyVisible));
        OnPropertyChanged(nameof(RelatedContentVisible));
        OnPropertyChanged(nameof(RelatedRemainingCount));
        OnPropertyChanged(nameof(RelatedMoreVisible));
        OnPropertyChanged(nameof(RelatedMoreText));
        OnPropertyChanged(nameof(CharactersErrorText));
        OnPropertyChanged(nameof(CharactersErrorVisible));
        OnPropertyChanged(nameof(CharactersEmptyVisible));
        OnPropertyChanged(nameof(CharactersContentVisible));
        OnPropertyChanged(nameof(StaffErrorText));
        OnPropertyChanged(nameof(StaffErrorVisible));
        OnPropertyChanged(nameof(StaffEmptyVisible));
        OnPropertyChanged(nameof(StaffContentVisible));
    }
}
