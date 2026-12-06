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

[QueryProperty(nameof(MalId), "id")]
[QueryProperty(nameof(AnimeTitle), "title")]
[QueryProperty(nameof(InitialIsManga), "manga")]
[QueryProperty(nameof(InitialTabIndex), "tab")]
[QueryProperty(nameof(RandomMode), "random")]
public partial class AnimeDetailsPage : ContentPage, ISwipePreviewHost
{
    //First paint shows five rows; the rest is already in the VM and gets appended as the user
    //scrolls. The number is deliberately small: a long-runner has well over a thousand episodes
    //and painting forty of them on the tap is what made the tab feel like it hung.
    private const int ProgressiveChunkSize = 10;
    private const int EpisodeChunkSize = 100;
    private const int EpisodeRangeSize = 100;
    private const int RecommendationChunkSize = 10;
    private const long ProgressiveAppendCooldownMs = 400;
    private const double ProgressiveAppendScrollDelta = 180;
    private long _lastProgressiveAppendTimestamp;
    private double _lastProgressiveAppendScrollY = double.NaN;
    //Characters, staff and related were the three tabs that still froze on first paint. Their
    //CollectionViews sit inside the page ScrollView with a HeightRequest sized to the whole list,
    //so the viewport is as tall as the data (sixty character rows is 6480px) and MAUI realises
    //every row in one layout pass: sixty portraits plus sixty seiyuu avatars, all decoded on the
    //UI thread. Measured 3000ms frames at p95 on a cold open. Growing them from the page scroll is
    //not an option, the scroll threshold says nothing about where these lists are, and an earlier
    //attempt at it appended forty rows per frame and was reverted. So the height is bounded and
    //the rest is reached with the Show more button instead.
    private const int ImageTabChunkSize = 12;
    private int _charactersShown = ImageTabChunkSize;
    private int _mangaCharactersShown = ImageTabChunkSize;
    private int _staffShown = ImageTabChunkSize;
    private int _relatedShown = ImageTabChunkSize;
    /// <summary>
    ///     Related is shown in full. It used to be capped, first at twelve rows and then at forty,
    ///     and both were guesses rather than measurements: One Piece has thirty relations and a
    ///     handful of other franchises have more, so the tab looked permanently cut for them. A
    ///     hundred is a safety net rather than a limit, since nothing real comes close; past it
    ///     the Show N more button takes over, and the scroll driven growth keeps working so the
    ///     list never ends in a dead end.
    /// </summary>
    private const int RelatedShowCap = 100;
    private const double DefaultHeroExpandedHeight = 460;
    private const double CompactHeroExpandedHeight = 218;
    private double HeroExpandedHeight => HeroLayout.Current == HeroLayoutVariant.Compact
        ? CompactHeroExpandedHeight
        : DefaultHeroExpandedHeight;
    private double _heroInsetDp;
    // Poster width/height ratio, decoded from the cached cover. F (top-anchored) and G (zoom to the
    // sides) need it to size the poster exactly; defaults to 2:3 until the cover is available.
    private double _posterAspect = 2d / 3d;
    private string _posterAspectUrl;
    private double HeroVisualHeight => HeroExpandedHeight + _heroInsetDp;
    private double HeroCollapsedHeight => GetHeroCollapsedHeight();
    private double HeroCollapseRange => HeroVisualHeight - HeroCollapsedHeight;

    private double GetHeroCollapsedHeight()
    {
        if (HeroLayout.Enabled)
        {
            if (HeroLayout.Current == HeroLayoutVariant.Compact)
            {
                return HeroVisualHeight;
            }

            // The redesign keeps the same expanded hero; what collapses is its bottom content.
            // A keeps the chips inside that content stack; B and C pin the chips to the top of
            // the header, so their pinned row has to be added to the collapsed height to leave
            // room for it above the title row.
            // Every redesign variant (A–E) reuses C's content and pinned chips; only the poster
            // size differs, so the collapsed height is the same for all of them.
            View content = HeroVariantCContent;
            View chips = HeroChipsC;
            if (content != null && content.Height > 60 && !double.IsNaN(content.Height))
            {
                if (chips != null)
                {
                    // The more/play buttons share that row but only their dots/triangle show,
                    // so the chips remain the height the title has to clear.
                    var chipsHeight = chips.Height > 0 && !double.IsNaN(chips.Height) ? chips.Height : 38;
                    var total = content.Height + chipsHeight;
                    return Math.Min(HeroVisualHeight, Math.Round(total));
                }
                return Math.Round(content.Height);
            }
            return 170;
        }

        if (TitleSection != null && TitleSection.Height > 60 && !double.IsNaN(TitleSection.Height))
            return Math.Round(TitleSection.Height);
        return 140;
    }

    /// <summary>
    ///     Shows the layout the Hero setting asks for. The classic TitleSection and ActionBar stay
    ///     in the tree, hidden, so switching back is one line and there is nothing to rebuild.
    /// </summary>
    private void ApplyHeroLayout()
    {
        var enabled = HeroLayout.Enabled;

        if (HeroRedesign != null)
            HeroRedesign.IsVisible = enabled;
        if (TitleSection != null)
            TitleSection.IsVisible = !enabled;
        if (ActionBar != null)
            ActionBar.IsVisible = !enabled;
        if (TabStripScroll != null)
            TabStripScroll.Padding = enabled ? new Thickness(14, 12, 14, 8) : new Thickness(14, 0, 14, 8);

        if (!enabled)
        {
            if (PosterContainer != null)
                PosterContainer.IsVisible = true;
            if (PosterTapTarget != null)
                PosterTapTarget.IsVisible = true;
            ApplyHeroInsets(false);
            return;
        }

        var variant = HeroLayout.Current;
        var isCompact = variant == HeroLayoutVariant.Compact;

        if (PosterContainer != null)
            PosterContainer.IsVisible = !isCompact;
        if (PosterTapTarget != null)
            PosterTapTarget.IsVisible = !isCompact;

        // FramedPoster and TopBanner reuse C's hero (chips on top, big action row, progress line);
        // Compact uses its own split layout.
        if (HeroVariantA != null)
            HeroVariantA.IsVisible = false;
        if (HeroVariantB != null)
            HeroVariantB.IsVisible = false;
        if (HeroVariantC != null)
            HeroVariantC.IsVisible = !isCompact;
        if (HeroVariantCompact != null)
            HeroVariantCompact.IsVisible = isCompact;

        if (HeroRowC != null)
            HeroRowC.IsVisible = false;
        if (HeroRowG != null)
            HeroRowG.IsVisible = true;
        if (HeroProgressHostC != null)
            HeroProgressHostC.IsVisible = true;

        if (HeroRowB != null)
            HeroRowB.IsVisible = false;
        if (HeroRowD != null)
            HeroRowD.IsVisible = false;
        if (HeroRowE != null)
            HeroRowE.IsVisible = false;
        if (HeroRowF != null)
            HeroRowF.IsVisible = false;

        if (HeroTrailerHostB != null)
            HeroTrailerHostB.IsVisible = false;
        if (HeroTrailerGlyphD != null)
            HeroTrailerGlyphD.IsVisible = false;
        if (HeroTrailerGlyphE != null)
            HeroTrailerGlyphE.IsVisible = false;
        if (HeroTrailerGlyphF != null)
            HeroTrailerGlyphF.IsVisible = false;

        ApplyHeroPosterSize(variant);
        ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar);
    }

    /// <summary>
    ///     Sets the poster size and aspect for the chosen variant. A keeps the original 340x380;
    ///     B fills the whole hero (cropped); C is medium; D is small and E is a mini poster. F is a
    ///     big poster anchored to the top (the hero crops the bottom) and G fits the whole poster at
    ///     hero height so the collapse zoom grows it until it fills the width. The hero stays 460 dp.
    /// </summary>
    private void ApplyHeroPosterSize(HeroLayoutVariant variant)
    {
        if (PosterContainer == null)
            return;

        var heroWidth = PageScroll?.Width > 0
            ? PageScroll.Width
            : Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Width /
              Math.Max(1, Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density);
        var aspect = _posterAspect > 0 ? _posterAspect : 2d / 3d;

        double width;
        double height;
        Aspect imageAspect;

        switch (variant)
        {
            case HeroLayoutVariant.TopBanner:
                // The container is the poster's natural height at full width and is pinned to the
                // top, so the hero (460) shows the top of the poster and crops the bottom.
                width = heroWidth;
                height = heroWidth / aspect;
                imageAspect = Aspect.AspectFill;
                break;
            case HeroLayoutVariant.Compact:
                if (HeroCompactPosterContainer != null)
                {
                    var targetH = Math.Max(180, CompactHeroExpandedHeight - 22);
                    var compactW = Math.Clamp(targetH * aspect, 118, 145);
                    HeroCompactPosterContainer.WidthRequest = compactW;
                    HeroCompactPosterContainer.HeightRequest = -1;
                }
                return;
            default: // FramedPoster
                // Fit the entire poster inside the frame so tall covers are never cropped at the bottom.
                height = 380;
                width = Math.Min(340, height * aspect);
                imageAspect = Aspect.AspectFit;
                break;
        }

        PosterContainer.WidthRequest = width;
        PosterContainer.HeightRequest = height;

        // TopBanner is top-anchored; FramedPoster is centered.
        PosterContainer.VerticalOptions = variant == HeroLayoutVariant.TopBanner
            ? LayoutOptions.Start
            : LayoutOptions.Center;

        if (PosterContainer.Content is Image posterImage)
        {
            posterImage.Aspect = imageAspect;
            posterImage.HeightRequest = double.NaN;
            posterImage.VerticalOptions = variant == HeroLayoutVariant.TopBanner
                ? LayoutOptions.Start
                : LayoutOptions.Center;
        }
    }

    /// <summary>
    ///     Decodes the cached cover to learn its aspect ratio and re-sizes the poster when it changes.
    ///     The cover may not be cached yet on first open, so this also runs from ImageDownloaded.
    /// </summary>
    private void RefreshPosterAspect()
    {
        var url = CleanPosterUrl((BindingContext as AnimeDetailsPageViewModel)?.DetailImage);
        if (string.IsNullOrEmpty(url))
            return;
        if (url != _posterAspectUrl)
        {
            _posterAspectUrl = url;
            _posterAspect = 2d / 3d;
        }
        TryApplyPosterAspect(url);
    }

    private void OnPosterImageDownloaded(string url)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var cleaned = CleanPosterUrl(url);
            var current = CleanPosterUrl((BindingContext as AnimeDetailsPageViewModel)?.DetailImage);
            if (!string.IsNullOrEmpty(current) && cleaned == current)
            {
                _posterAspectUrl = current;
                TryApplyPosterAspect(current);
            }
        });
    }

    private static string CleanPosterUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return url;
        var idx = url.IndexOf("#_r=", StringComparison.Ordinal);
        return idx >= 0 ? url.Substring(0, idx) : url;
    }

    private void TryApplyPosterAspect(string url)
    {
        var cached = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
        if (string.IsNullOrEmpty(cached))
            return;
        try
        {
            using var bmp = SkiaSharp.SKBitmap.Decode(cached);
            if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                return;
            var aspect = (double)bmp.Width / bmp.Height;
            if (Math.Abs(aspect - _posterAspect) <= 0.01)
            {
                // Width may have been unknown at first layout; sizing again is cheap and fixes F.
                ApplyHeroPosterSize(HeroLayout.Current);
                return;
            }
            _posterAspect = aspect;
            ApplyHeroPosterSize(HeroLayout.Current);
            _lastHeroProgress = double.NaN;
            ApplyHeroState(PageScroll?.ScrollY ?? 0);
        }
        catch
        {
            // Keep the previous aspect.
        }
    }

    private double PosterTopInset() => 0;

    /// <summary>
    ///     The B-family hero is drawn behind the status bar. The page keeps its safe area, so the
    ///     header is pulled up by the inset and the hero grows upward by the same amount: its
    ///     bottom, and therefore the ActionBar and the tabs, stay exactly where they were. A, C
    ///     and Classic keep the old inset.
    /// </summary>
    private void ApplyHeroInsets(bool bleed)
    {
        var inset = 0d;
        if (bleed)
        {
            inset = GetTopInsetDp();
            // The insets are not guaranteed to be readable while the page is still being built.
            if (inset <= 0 && _heroInsetRetry++ < 8)
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100),
                    () => ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar));
        }
        else
        {
            _heroInsetRetry = 0;
        }

        _heroInsetDp = inset;
        var heroHeight = HeroExpandedHeight + inset;

        if (HeroContainer != null)
            HeroContainer.HeightRequest = heroHeight;
        if (HeroVisual != null)
            HeroVisual.HeightRequest = heroHeight;
        if (HeroRedesign != null)
            HeroRedesign.HeightRequest = heroHeight;
        if (HeaderFlow != null)
        {
            HeaderFlow.Margin = new Thickness(0, 0, 0, 0);
            HeaderFlow.TranslationY = 0;
            // Invalidate the cached progress so ApplyHeroState re-applies the current scroll
            // offset instead of leaving HeaderFlow stale while Poster/Chips stay collapsed.
            _lastHeroProgress = double.NaN;
            ApplyHeroState(PageScroll?.ScrollY ?? 0);
        }
        // The poster is vertically centred, so the extra space would move it down half an inset.
        // A bottom margin gives that space back and leaves the poster where it was.
        if (PosterContainer != null)
            PosterContainer.Margin = new Thickness(0, PosterTopInset(), 0, inset);
        if (PosterTapTarget != null)
            PosterTapTarget.Margin = new Thickness(0, 56 + inset, 0, 0);

        var bInset = 0d;
        // A and B bleed, so their pinned chips carry the status-bar inset; C/D/E keep the old inset.
        var cInset = HeroLayout.BleedsUnderStatusBar ? inset : 0;

        if (HeroTopActionsA != null)
            HeroTopActionsA.Margin = new Thickness(0, 12 + cInset, 12, 0);
        if (HeroChipsB != null)
            HeroChipsB.Padding = new Thickness(20, 12 + bInset, 20, 0);
        if (HeroMoreB != null)
            HeroMoreB.Margin = new Thickness(0, -2 + bInset, 8, 0);
        if (HeroTrailerHostB != null)
            HeroTrailerHostB.Margin = new Thickness(8, -2 + bInset, 0, 0);
        if (HeroChipsC != null)
            HeroChipsC.Padding = new Thickness(20, 12 + cInset, 20, 0);
        if (HeroMoreC != null)
            HeroMoreC.Margin = new Thickness(0, -2 + cInset, 8, 0);
        if (HeroPlayLeftC != null)
            HeroPlayLeftC.Margin = new Thickness(8, -2 + cInset, 0, 0);
        if (HeroCompactContent != null)
            HeroCompactContent.Padding = new Thickness(16, 10 + cInset, 16, 12);

        Dispatcher.Dispatch(UpdateHeaderSpacer);
    }

    private static double GetTopInsetDp()
    {
        try
        {
            return Services.WindowInsetsHelper.Insets().Top / GetDisplayDensity();
        }
        catch
        {
            return 0;
        }
    }

    private const uint TabTransitionLength = 110;
    private const uint SwipeSettleLength = 120;
    private bool _swipeTabBusy;
    private int _swipePreviewIndex = -1;
    private int _swipePreviewDirection;
    private double _swipePreviewDx;
    private bool _swipePreviewAnimating;
    private bool _swipePreviewClipped;

    /// <summary>
    /// Height of one character/staff row: PanelStyle padding 10 top and bottom, the 88px
    /// image, and the 4px margin above and below the 100px row. Every row is built to this
    /// height so the virtualised lists get an exact HeightRequest instead of a guess.
    /// </summary>
    private const double CharacterRowHeight = 108;

    private bool _initialized;
    private int _initializedId;
    private bool _initializedAnimeMode;
    private int _entryVersion;
    private string _charStaffSignature;
#if DEBUG
    private long _lastCharStaffBindMs;
    internal long LastCharStaffBindMsForSmoke => _lastCharStaffBindMs;
#endif
    private bool _isAppearing;
    private int _lastTabIndex = -1;
    private bool _episodesLoaded;
    private bool _reviewsLoaded;
    private bool _charactersLoaded;
    private bool _recommendationsLoaded;
    private bool _relatedLoaded;
    private readonly HashSet<(int Tab, int Version)> _loadingTabs = new();
    private AnimeDetailsPageViewModel _subscribedVm;
    private int _headerSpacerRetry;
    private int _heroInsetRetry;
    private double _headerPanLastY;
    private bool _headerPanActive;
    private double _lastViewportWidth = -1;
    private double _lastViewportHeight = -1;
    private string _generalError = string.Empty;
    private string _detailsError = string.Empty;
    private string _episodesError = string.Empty;
    private string _reviewsError = string.Empty;
    private string _recommendationsError = string.Empty;
    private string _relatedError = string.Empty;
    private string _charactersError = string.Empty;
    private string _staffError = string.Empty;
#if ANDROID
    private bool _videoHandlerSubscribed;
#endif
    private WebView _videoWebView;

    private string _malId;
    public string MalId
    {
        get => _malId;
        set
        {
            _malId = value;
            EnsureInitialized();
        }
    }
    public string AnimeTitle { get; set; }
    public string InitialIsManga { get; set; }
    public int InitialTabIndex { get; set; }
    public string RandomMode { get; set; }
    private bool _randomBusy;
    private bool IsRandomMode => string.Equals(RandomMode, "true", StringComparison.OrdinalIgnoreCase);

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
    private bool _hideFiller;

    private void OnToggleFillerTapped(object sender, TappedEventArgs e)
    {
        HideFiller = !HideFiller;
    }

    public SmartObservableCollection<EpisodeRangeItem> EpisodeRanges { get; } = new();
    private EpisodeRangeItem _selectedRange;
    public EpisodeRangeItem SelectedRange
    {
        get => _selectedRange;
        private set
        {
            if (_selectedRange == value) return;
            if (_selectedRange != null) _selectedRange.IsSelected = false;
            _selectedRange = value;
            if (_selectedRange != null) _selectedRange.IsSelected = true;
            OnPropertyChanged(nameof(SelectedRange));
            NotifyRangeProperties();
        }
    }

    public bool HasEpisodeRanges => EpisodeRanges.Count > 1;
    public bool HasPrevRange => EpisodeRanges.Count > 1 && SelectedRange != null && EpisodeRanges.IndexOf(SelectedRange) > 0;
    public bool HasNextRange => EpisodeRanges.Count > 1 && SelectedRange != null && EpisodeRanges.IndexOf(SelectedRange) < EpisodeRanges.Count - 1;

    public string PrevRangeButtonText
    {
        get
        {
            if (!HasPrevRange) return string.Empty;
            var idx = EpisodeRanges.IndexOf(SelectedRange);
            return idx > 0 ? $"← {EpisodeRanges[idx - 1].DisplayText}" : string.Empty;
        }
    }

    public string NextRangeButtonText
    {
        get
        {
            if (!HasNextRange) return string.Empty;
            var idx = EpisodeRanges.IndexOf(SelectedRange);
            return idx >= 0 && idx < EpisodeRanges.Count - 1 ? $"{EpisodeRanges[idx + 1].DisplayText} →" : string.Empty;
        }
    }

    public string EpisodesRangeSummary
    {
        get
        {
            var source = GetActiveEpisodesSource();
            var total = Math.Max(source?.Count ?? 0, Math.Max(Vm?.AllEpisodes ?? 0, Vm?.EstimatedTotalEpisodes ?? 0));
            if (total == 0) return string.Empty;
            if (!HasEpisodeRanges || SelectedRange == null)
                return $"{total} episodes";
            if (DisplayedEpisodes.Count == 0 && (source?.Count ?? 0) < total)
                return $"Loading {SelectedRange.DisplayText}...";
            return $"Episodes {SelectedRange.DisplayText} of {total}";
        }
    }

    private bool? _episodeSortDescending;
    public string EpisodeSortButtonText => (_episodeSortDescending ?? IsNaturalDescending()) ? "⇅ Newest" : "⇅ Oldest";

    private bool IsNaturalDescending()
    {
        return string.Equals(Vm?.Status, "Currently Airing", StringComparison.OrdinalIgnoreCase);
    }

    private void OnToggleEpisodeSortTapped(object sender, TappedEventArgs e)
    {
        var current = _episodeSortDescending ?? IsNaturalDescending();
        _episodeSortDescending = !current;
        OnPropertyChanged(nameof(EpisodeSortButtonText));
        if (SelectedRange != null)
            PopulateRangeEpisodes(SelectedRange);
        else
            RefreshDisplayedEpisodes(false);
    }

    private void OnEpisodeRangeTapped(object sender, TappedEventArgs e)
    {
        var range = e.Parameter as EpisodeRangeItem ?? (sender as VisualElement)?.BindingContext as EpisodeRangeItem;
        if (range != null)
        {
            SelectRange(range, false);
        }
    }

    private void OnNextRangeTapped(object sender, TappedEventArgs e)
    {
        if (!HasNextRange || SelectedRange == null) return;
        var idx = EpisodeRanges.IndexOf(SelectedRange);
        if (idx >= 0 && idx < EpisodeRanges.Count - 1)
        {
            SelectRange(EpisodeRanges[idx + 1], true);
        }
    }

    private void OnPrevRangeTapped(object sender, TappedEventArgs e)
    {
        if (!HasPrevRange || SelectedRange == null) return;
        var idx = EpisodeRanges.IndexOf(SelectedRange);
        if (idx > 0)
        {
            SelectRange(EpisodeRanges[idx - 1], true);
        }
    }

    private void SelectRange(EpisodeRangeItem range, bool scrollToTop = true)
    {
        if (range == null) return;
        SelectedRange = range;
        PopulateRangeEpisodes(range);
        ScrollRangePillIntoView(range);
        if (scrollToTop && PageScroll != null)
        {
            _ = SafeScrollToAsync(PageScroll, 0, HeroExpandedHeight, true);
        }
    }

    private void ScrollRangePillIntoView(EpisodeRangeItem range)
    {
        if (EpisodeRangesScroll == null || range == null) return;
        var idx = EpisodeRanges.IndexOf(range);
        if (idx < 0) return;
        var targetX = Math.Max(0, idx * 86 - 40);
        _ = SafeScrollToAsync(EpisodeRangesScroll, targetX, 0, true);
    }

    private void PopulateRangeEpisodes(EpisodeRangeItem range)
    {
        var source = GetActiveEpisodesSource();
        if (source == null)
        {
            DisplayedEpisodes.Clear();
            return;
        }

        IEnumerable<AnimeEpisode> items;
        if (range != null)
        {
            items = source.Where(ep => ep.EpisodeId >= range.StartEpisode && ep.EpisodeId <= range.EndEpisode);
        }
        else
        {
            items = source;
        }

        MarkTopEpisodes(source);

        var descending = _episodeSortDescending ?? IsNaturalDescending();
        var ordered = descending
            ? items.OrderByDescending(ep => ep.EpisodeId)
            : items.OrderBy(ep => ep.EpisodeId);

        DisplayedEpisodes.ReplaceRange(ordered);
        UpdateEpisodeScoreChart();
    }

    private static void MarkTopEpisodes(IList<AnimeEpisode> episodes)
    {
        if (episodes == null || episodes.Count == 0)
            return;

        var scored = episodes.Where(e => e != null && e.HasScore).ToList();
        if (scored.Count < 3)
        {
            foreach (var ep in episodes)
                if (ep != null) ep.IsTopEpisode = false;
            return;
        }

        // Highlight up to top 3 highest-rated episodes (minimum threshold 4.20, or the #1 peak if >= 3.80)
        var maxSlots = Math.Min(3, Math.Max(1, scored.Count / 6));
        var topIds = scored
            .OrderByDescending(e => e.Score!.Value)
            .ThenByDescending(e => e.Replies ?? 0)
            .Where((e, idx) => idx == 0 ? e.Score!.Value >= 3.80 : e.Score!.Value >= 4.20)
            .Take(maxSlots)
            .Select(e => e.EpisodeId)
            .ToHashSet();

        foreach (var ep in episodes)
        {
            if (ep != null)
                ep.IsTopEpisode = topIds.Contains(ep.EpisodeId);
        }
    }

    private void RebuildEpisodeRanges()
    {
        var source = GetActiveEpisodesSource();
        if (source == null || source.Count == 0)
        {
            EpisodeRanges.Clear();
            SelectedRange = null;
            DisplayedEpisodes.Clear();
            NotifyRangeProperties();
            return;
        }

        int minId = int.MaxValue;
        int maxId = int.MinValue;
        var episodeIdSet = new HashSet<int>();
        foreach (var ep in source)
        {
            var id = (int)ep.EpisodeId;
            if (id > 0)
            {
                if (id < minId) minId = id;
                if (id > maxId) maxId = id;
                episodeIdSet.Add(id);
            }
        }
        if (minId == int.MaxValue) minId = 1;
        if (maxId == int.MinValue) maxId = source.Count;

        var knownTotal = Math.Max(Vm?.AllEpisodes ?? 0, Vm?.EstimatedTotalEpisodes ?? 0);
        maxId = Math.Max(maxId, knownTotal);

        if (maxId <= EpisodeRangeSize)
        {
            EpisodeRanges.Clear();
            SelectedRange = null;
            PopulateRangeEpisodes(null);
            NotifyRangeProperties();
            return;
        }

        var isBackfilling = source.Count < maxId;
        var newRanges = new List<EpisodeRangeItem>();
        for (var start = 1; start <= maxId; start += EpisodeRangeSize)
        {
            var end = Math.Min(start + EpisodeRangeSize - 1, maxId);
            bool hasAny = isBackfilling;
            if (!hasAny)
            {
                for (var checkId = start; checkId <= end; checkId++)
                {
                    if (episodeIdSet.Contains(checkId))
                    {
                        hasAny = true;
                        break;
                    }
                }
            }
            if (hasAny)
            {
                newRanges.Add(new EpisodeRangeItem { StartEpisode = start, EndEpisode = end });
            }
        }

        var rangesChanged = newRanges.Count != EpisodeRanges.Count;
        if (!rangesChanged)
        {
            for (var i = 0; i < newRanges.Count; i++)
            {
                if (newRanges[i].StartEpisode != EpisodeRanges[i].StartEpisode ||
                    newRanges[i].EndEpisode != EpisodeRanges[i].EndEpisode)
                {
                    rangesChanged = true;
                    break;
                }
            }
        }

        if (rangesChanged)
        {
            EpisodeRanges.ReplaceRange(newRanges);
        }

        EpisodeRangeItem targetRange = null;
        if (_selectedRange != null)
        {
            targetRange = EpisodeRanges.FirstOrDefault(r => r.StartEpisode == _selectedRange.StartEpisode);
        }

        if (targetRange == null)
        {
            var myWatched = Vm?.MyEpisodes ?? 0;
            if (myWatched > 0 && myWatched <= maxId)
            {
                targetRange = EpisodeRanges.FirstOrDefault(r => myWatched >= r.StartEpisode && myWatched <= r.EndEpisode);
            }

            if (targetRange == null)
            {
                if (IsNaturalDescending())
                {
                    targetRange = EpisodeRanges.LastOrDefault();
                }
                else
                {
                    targetRange = EpisodeRanges.FirstOrDefault();
                }
            }
        }

        SelectRange(targetRange ?? EpisodeRanges.FirstOrDefault(), false);
        if (targetRange != null)
        {
            Dispatcher.Dispatch(() => ScrollRangePillIntoView(targetRange));
        }
        NotifyRangeProperties();
    }

    private void NotifyRangeProperties()
    {
        OnPropertyChanged(nameof(HasEpisodeRanges));
        OnPropertyChanged(nameof(HasPrevRange));
        OnPropertyChanged(nameof(HasNextRange));
        OnPropertyChanged(nameof(PrevRangeButtonText));
        OnPropertyChanged(nameof(NextRangeButtonText));
        OnPropertyChanged(nameof(EpisodesRangeSummary));
        OnPropertyChanged(nameof(EpisodeSortButtonText));
        OnPropertyChanged(nameof(HasEpisodeScores));
        OnPropertyChanged(nameof(ShowEpisodeScoreChart));
        OnPropertyChanged(nameof(EpisodeStatsToggleBg));
        OnPropertyChanged(nameof(EpisodeStatsToggleStroke));
        OnPropertyChanged(nameof(EpisodeChartSummary));
    }

    public EpisodeScoreChartDrawable EpisodeChartDrawable { get; } = new();
    private bool _showEpisodeScoreChart;
    private readonly MALPlus.XShared.Comm.Anime.AnimeEpisodesQuery _episodeHistoryQuery = new();
    private CancellationTokenSource _episodeHistoryCts;
    private AnimeEpisode _analyticsEpisode;

    public bool HasEpisodeScores => Vm?.Episodes?.Count(e => e != null && e.HasScore) >= 2;
    public bool ShowEpisodeScoreChart => _showEpisodeScoreChart && HasEpisodeScores;
    public Color EpisodeStatsToggleBg => ShowEpisodeScoreChart ? Color.FromArgb("#330066FF") : Color.FromArgb("#1AFFFFFF");
    public Color EpisodeStatsToggleStroke => ShowEpisodeScoreChart ? Color.FromArgb("#0066FF") : Color.FromArgb("#33FFFFFF");

    public string EpisodeChartSummary
    {
        get
        {
            var scored = DisplayedEpisodes.Where(e => e != null && e.HasScore).ToList();
            if (scored.Count == 0)
                return string.Empty;
            var avg = scored.Average(e => e.Score!.Value);
            var peak = scored.OrderByDescending(e => e.Score!.Value).First();
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Avg ★ {avg:0.00} · Peak Ep {peak.EpisodeId} ({peak.Score.Value:0.00})");
        }
    }

    private void OnToggleEpisodeStatsTapped(object sender, TappedEventArgs e)
    {
        _showEpisodeScoreChart = !_showEpisodeScoreChart;
        OnPropertyChanged(nameof(ShowEpisodeScoreChart));
        OnPropertyChanged(nameof(EpisodeStatsToggleBg));
        OnPropertyChanged(nameof(EpisodeStatsToggleStroke));
        UpdateEpisodeScoreChart();
    }

    private void UpdateEpisodeScoreChart()
    {
        EpisodeChartDrawable.SetEpisodes(DisplayedEpisodes);
        OnPropertyChanged(nameof(EpisodeChartSummary));
        EpisodeScoreChart?.Invalidate();
    }

    private async void OnEpisodeChartTapped(object sender, TappedEventArgs e)
    {
        if (EpisodeScoreChart == null)
            return;
        var pos = e.GetPosition(EpisodeScoreChart);
        if (!pos.HasValue)
            return;
        var ep = EpisodeChartDrawable.HitTest((float)pos.Value.X, (float)pos.Value.Y);
        if (ep != null)
            await OpenEpisodeAnalyticsAsync(ep);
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

    private AnimeDetailsPageViewModel Vm => BindingContext as AnimeDetailsPageViewModel;

    public AnimeDetailsPage()
    {
        try
        {
            InitializeComponent();
#if WINDOWS
            if (DesktopBackButton != null)
                DesktopBackButton.IsVisible = true;
            if (PageScroll != null)
                PageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Always;
            if (HeroPanBox != null)
                HeroPanBox.InputTransparent = true;
            if (HeaderFlow != null)
            {
                void AttachWheel()
                {
                    if (HeaderFlow.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement headerElement)
                    {
                        headerElement.PointerWheelChanged -= OnHeaderPointerWheelChanged;
                        headerElement.PointerWheelChanged += OnHeaderPointerWheelChanged;
                    }
                }
                AttachWheel();
                HeaderFlow.Loaded += (s, e) => AttachWheel();
                HeaderFlow.HandlerChanged += (s, e) => AttachWheel();
            }
#endif
            // Set here rather than as a <BindableLayout.ItemsLayout> property element in the XAML:
            // on this RC the compiler rejects that form with MAUIX2002.
            BindingContext = ViewModelLocator.AnimeDetails;
            DetailsSheet.Closed += OnDetailsSheetClosed;
            ApplyTabActiveState();
            UpdateHeroMetaLayout();
        }
        catch (Exception ex)
        {
            throw;
        }
    }

    private void AttachSubscriptions()
    {
        DetachVmSubscriptions();
        if (BindingContext is AnimeDetailsPageViewModel vm)
        {
            _subscribedVm = vm;
            vm.ShowMoreRequested += OnShowMoreRequested;
            vm.PropertyChanged += OnVmPropertyChanged;
            vm.Episodes.CollectionChanged += OnEpisodesSourceChanged;
            vm.Reviews.CollectionChanged += OnReviewsSourceChanged;
            vm.LeftGenres.CollectionChanged += OnDetailsSourceChanged;
            vm.RightGenres.CollectionChanged += OnDetailsSourceChanged;
            vm.Information.CollectionChanged += OnDetailsSourceChanged;
            vm.Stats.CollectionChanged += OnDetailsSourceChanged;
            vm.OPs.CollectionChanged += OnDetailsSourceChanged;
            vm.EDs.CollectionChanged += OnDetailsSourceChanged;
            vm.Recommendations.CollectionChanged += OnRecommendationsSourceChanged;
            vm.RelatedAnime.CollectionChanged += OnRelatedSourceChanged;
            vm.RequestVideoPlayback += ShowVideoOverlay;
        }
#if ANDROID
        if (!_videoHandlerSubscribed)
        {
            _videoHandlerSubscribed = true;
        }
#endif
    }

    private void DetachSubscriptions()
    {
        DetachVmSubscriptions();
#if ANDROID
        if (_videoHandlerSubscribed)
        {
            if (VideoWebView != null)
                VideoWebView.HandlerChanged -= OnVideoWebViewHandlerChanged;
            _videoHandlerSubscribed = false;
        }
#endif
    }

    private void DetachVmSubscriptions()
    {
        if (_subscribedVm == null)
            return;
        _subscribedVm.ShowMoreRequested -= OnShowMoreRequested;
        _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
        _subscribedVm.Episodes.CollectionChanged -= OnEpisodesSourceChanged;
        _subscribedVm.Reviews.CollectionChanged -= OnReviewsSourceChanged;
        _subscribedVm.LeftGenres.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.RightGenres.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Information.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Stats.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.OPs.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.EDs.CollectionChanged -= OnDetailsSourceChanged;
        _subscribedVm.Recommendations.CollectionChanged -= OnRecommendationsSourceChanged;
        _subscribedVm.RelatedAnime.CollectionChanged -= OnRelatedSourceChanged;
        _subscribedVm.RequestVideoPlayback -= ShowVideoOverlay;
        _subscribedVm = null;
    }

#if ANDROID
    private void OnVideoWebViewHandlerChanged(object sender, EventArgs e)
    {
        try
        {
            var platformView = VideoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (platformView == null)
                return;
            VideoWebViewHelper.ConfigurePlatformView(platformView);
            VideoWebViewHelper.Resume(platformView);
        }
        catch { }
    }

    private static void SetSystemBars(bool video)
    {
        try
        {
            var window = Platform.CurrentActivity?.Window;
            if (window == null)
                return;
            window.SetStatusBarColor(video
                ? global::Android.Graphics.Color.Black
                : global::Android.Graphics.Color.Transparent);
            window.SetNavigationBarColor(global::Android.Graphics.Color.Black);
        }
        catch { }
    }
#else
    private static void SetSystemBars(bool video) { }
#endif

    /// <summary>
    ///     The overflow menu, as the shared options sheet rather than a native action sheet.
    ///     <para>
    ///     It is the original's nine options in the original's order. The sheet it used to be was three
    ///     of them, and one of those three opened a URL hardcoded to /anime/, which is not a page on
    ///     MAL for a manga. OpenInMalCommand already knows the difference.
    ///     </para>
    /// </summary>
    private void OnShowMoreRequested()
    {
        try
        {
            var vm = Vm;
            if (vm == null)
                return;

            var onList = !vm.AddAnimeVisibility;
            var rows = new List<MALPlus.Controls.OptionsSheetItem>();

            // Every redesign variant reuses C's hero, which already has the trailer button and the
            // share chip in the top-right menu, so the share entry lives here and the trailer is not
            // offered twice.
            if (HeroLayout.Enabled)
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Share", "icon_share",
                    submenu: sheet => OpenShareMenuSubmenu(sheet, vm)));
            }

            rows.Add(new MALPlus.Controls.OptionsSheetItem("Forum board", "icon_forum",
                action: () => OpenForumBoard(vm)));

            if (vm.AnimeMode)
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Promotional videos", "icon_video",
                    submenu: sheet => OpenPromotionalVideosSubmenu(sheet, vm)));

            // Only offered while the entry can actually be rewatching, same as the original.
            if (vm.IsRewatchingButtonVisibility)
            {
                var rewatchLabel = vm.IsRewatching
                    ? (vm.AnimeMode ? "Stop rewatching" : "Stop rereading")
                    : (vm.AnimeMode ? "Start rewatching" : "Start rereading");

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    rewatchLabel, "icon_history",
                    action: () =>
                    {
                        if (!vm.IsRewatching)
                        {
                            DetailsSheet.OpenConfirm(
                                vm.AnimeMode ? "Start rewatching?" : "Start rereading?",
                                vm.AnimeMode
                                    ? "This will set status to Rewatching and reset watched episodes to 0.\n\nDo you want to set your start date to today and clear the finish date?"
                                    : "This will set status to Rereading and reset read chapters to 0.\n\nDo you want to set your start reading date to today and clear the finish reading date?",
                                "Update dates",
                                "Keep original dates",
                                destructive: false,
                                onConfirm: async () =>
                                {
                                    await vm.StartRewatchingAsync(updateDates: true);
                                },
                                onCancel: async () =>
                                {
                                    await vm.StartRewatchingAsync(updateDates: false);
                                });
                        }
                        else
                        {
                            vm.IsRewatching = false;
                            DetailsSheet.Dismiss();
                        }
                    },
                    value: vm.IsRewatching ? "Active" : null));
            }

            if (onList)
            {
                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Set rewatch count" : "Set reread count", "icon_episodes",
                    submenu: sheet => OpenRewatchSubmenu(sheet, vm),
                    value: vm.RewatchCount > 0 ? vm.RewatchCount.ToString() : "None"));

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Start date" : "Start reading date", "icon_history",
                    submenu: sheet => OpenStartDateSubmenu(sheet, vm),
                    value: vm.MyStartDate));

                rows.Add(new MALPlus.Controls.OptionsSheetItem(
                    vm.AnimeMode ? "Finish date" : "Finish reading date", "icon_history",
                    submenu: sheet => OpenEndDateSubmenu(sheet, vm),
                    value: vm.MyEndDate));

                // The two fields at the bottom of MAL's own edit form. Only offered while the entry
                // is on the list, because my_list_status does not exist for anything else and both
                // of them are written to it.
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Note", "icon_note",
                    action: () => EditNote(vm)));
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Tags", "icon_tag",
                    action: () => EditTags(vm)));
            }

            rows.Add(new MALPlus.Controls.OptionsSheetItem("Open in browser", "icon_search",
                vm.OpenInMalCommand));

            if (onList)
                rows.Add(new MALPlus.Controls.OptionsSheetItem("Remove from my list", "icon_list",
                    vm.RemoveAnimeCommand, destructive: true));

            DetailsSheet.Open("More", vm.Title, rows);
            MainActivity.ArmMenuBackCallback(() => DetailsSheet.Dismiss());
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnShowMoreRequested failed: " + ex.GetType().Name);
        }
    }

    private void OnShareButtonTapped(object sender, EventArgs e)
    {
        var vm = Vm;
        if (vm == null || DetailsSheet == null)
            return;

        OpenShareSubmenu(DetailsSheet, vm);
    }

    private bool OpenShareSubmenu(MALPlus.Controls.OptionsSheet sheet, AnimeDetailsPageViewModel vm)
    {
        try
        {
            sheet.Open("Share", vm.Title, BuildShareRows(sheet, vm));
            MainActivity.ArmMenuBackCallback(() => sheet.Dismiss());
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OpenShareSubmenu failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    ///     Rows behind the share entry. A opens them from its share chip and B/C from the More
    ///     menu, so both entry points have to offer exactly the same list.
    /// </summary>
    private List<MALPlus.Controls.OptionsSheetItem> BuildShareRows(MALPlus.Controls.OptionsSheet sheet,
        AnimeDetailsPageViewModel vm)
    {
        var onList = !vm.AddAnimeVisibility;
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Recommend to friends", "icon_share", action: async () =>
            {
                var msg = ResourceLocator.ShareManager.GenerateRecommendMessage(
                    vm.Title, vm.Id, vm.AnimeMode, vm.GlobalScore, vm.Type, vm.AllEpisodes);
                var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = vm.AnimeMode,
                    ImageUrl = vm.DetailImage,
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = !string.IsNullOrWhiteSpace(vm.GeneralSeason) ? vm.GeneralSeason : vm.StartYear,
                    TotalEpisodes = vm.AllEpisodes,
                    StatusText = "Recommended",
                    ShareText = msg,
                    Url = url
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            })
        };

        if (onList)
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Share my progress", "icon_user", action: async () =>
            {
                var isVolumes = !vm.AnimeMode && XShared.Utils.Settings.MangaFocusVolumes;
                var watched = isVolumes ? vm.MyVolumes : vm.MyEpisodes;
                var total = isVolumes ? vm.AllVolumes : vm.AllEpisodes;
                var statusText = vm.IsRewatching
                    ? (vm.AnimeMode ? "Rewatching" : "Rereading")
                    : vm.MyStatus.ToString();
                var msg = ResourceLocator.ShareManager.GenerateMyEntryMessage(
                    vm.Title, vm.Id, vm.AnimeMode, statusText, (int)vm.MyScore, watched, total);
                var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
                var model = new MALPlus.Models.Models.Anime.ShareCardModel
                {
                    Id = vm.Id,
                    Title = vm.Title,
                    IsAnime = vm.AnimeMode,
                    IsVolumes = isVolumes,
                    ImageUrl = vm.DetailImage,
                    Score = (int)vm.MyScore,
                    GlobalScore = vm.GlobalScore,
                    Type = vm.Type,
                    SeasonTag = !string.IsNullOrWhiteSpace(vm.GeneralSeason) ? vm.GeneralSeason : vm.StartYear,
                    WatchedEpisodes = watched,
                    TotalEpisodes = total,
                    RewatchCount = vm.RewatchCount,
                    StatusText = statusText,
                    ProgressText = total > 0 ? $"{watched}/{total}" : $"{watched} {(vm.AnimeMode ? "eps" : (isVolumes ? "vol" : "ch"))}",
                    ShareText = msg,
                    Url = url
                };
                sheet.Dismiss();
                await OptionsSheetHost.ShowSharePreviewAsync(model);
            }));
        }

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Share link only", "icon_list", action: () =>
        {
            var url = $"https://myanimelist.net/{(vm.AnimeMode ? "anime" : "manga")}/{vm.Id}";
            var shareUrl = XShared.BL.ShareManager.FormatShareUrls(url);
            AppServices.Get<MALPlus.Adapters.IShareProvider>()?.Share(shareUrl);
        }));

        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy link to clipboard", "icon_copy",
            vm.CopyToClipboardCommand));
        rows.Add(new MALPlus.Controls.OptionsSheetItem("Copy title to clipboard", "icon_copy",
            vm.CopyTitleToClipboardCommand));
        return rows;
    }

    /// <summary>
    ///     Share as a submenu of the More sheet, so the back arrow returns to More instead of
    ///     dropping the whole sheet.
    /// </summary>
    private bool OpenShareMenuSubmenu(MALPlus.Controls.OptionsSheet sheet, AnimeDetailsPageViewModel vm)
    {
        try
        {
            sheet.OpenSubmenu("Share", BuildShareRows(sheet, vm), () => OnShowMoreRequested());
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OpenShareMenuSubmenu failed: " + ex.Message);
            return false;
        }
    }

    private bool OpenPromotionalVideosSubmenu(MALPlus.Controls.OptionsSheet sheet,
        AnimeDetailsPageViewModel vm)
    {
        if (sheet == null || vm == null)
            return false;

        if (vm.AvailableVideos.Count > 0)
        {
            var rows = BuildPromotionalVideoRows(vm);
            sheet.OpenSubmenu("Promotional videos", rows, () => OnShowMoreRequested());
            return true;
        }

        var loadingRows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("Loading promotional videos...", "icon_video", action: null)
        };
        sheet.OpenSubmenu("Promotional videos", loadingRows, () => OnShowMoreRequested());

        _ = Task.Run(async () =>
        {
            var videos = await vm.GetPromotionalVideosAsync();
            Dispatcher.Dispatch(() =>
            {
                if (!sheet.IsOpen)
                    return;
                var loadedRows = BuildPromotionalVideoRows(vm);
                sheet.OpenSubmenu("Promotional videos", loadedRows, () => OnShowMoreRequested());
            });
        });

        return true;
    }

    private List<MALPlus.Controls.OptionsSheetItem> BuildPromotionalVideoRows(AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>();

        if (!string.IsNullOrWhiteSpace(vm.TrailerUrl))
        {
            var trailerThumb = GetYouTubeThumbnail(vm.TrailerUrl);
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Main Trailer", "icon_video",
                action: () =>
                {
                    DetailsSheet?.Dismiss();
                    ShowVideoOverlay(vm.TrailerUrl);
                },
                previewUrl: trailerThumb));
        }

        foreach (var v in vm.AvailableVideos)
        {
            if (string.IsNullOrWhiteSpace(v.YtLink))
                continue;

            if (!string.IsNullOrWhiteSpace(vm.TrailerUrl) && string.Equals(v.YtLink, vm.TrailerUrl, StringComparison.OrdinalIgnoreCase))
                continue;

            var link = v.YtLink;
            var name = !string.IsNullOrWhiteSpace(v.Name) ? v.Name : "Promotional Video";
            var thumb = !string.IsNullOrWhiteSpace(v.Thumb) ? v.Thumb : GetYouTubeThumbnail(link);
            rows.Add(new MALPlus.Controls.OptionsSheetItem(name, "icon_video",
                action: () =>
                {
                    DetailsSheet?.Dismiss();
                    ShowVideoOverlay(link);
                },
                previewUrl: thumb));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("No promotional videos found", "icon_video", action: null));
        }

        return rows;
    }

    private static string GetYouTubeThumbnail(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var ytId = ExtractYouTubeId(url);
        return !string.IsNullOrWhiteSpace(ytId)
            ? $"https://img.youtube.com/vi/{ytId}/mqdefault.jpg"
            : null;
    }

    private static string ExtractYouTubeId(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(url, @"(?:youtu\.be\/|v\/|u\/\w\/|embed\/|watch\?v=|\&v=)([^#\&\?]{11})");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    ///     The free text note, edited on the panel that is already up rather than in a dialog on top
    ///     of it.
    /// </summary>
    private void EditNote(AnimeDetailsPageViewModel vm)
    {
        try
        {
            if (DetailsSheet == null)
                return;

            DetailsSheet.OpenPrompt("Note", null, vm.Comment, "Write a note...", 2000, false,
                value => _ = vm.ChangeCommentAsync(value), null, multiline: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS EditNote failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     The tags, as the comma joined field MAL actually stores. Same shape as the note, one line.
    /// </summary>
    private void EditTags(AnimeDetailsPageViewModel vm)
    {
        try
        {
            if (DetailsSheet == null)
                return;

            DetailsSheet.OpenPrompt("Tags", "Separate them with commas", vm.TagsText,
                "favorite, rewatching...", 200, false,
                value => _ = vm.ChangeTagsAsync(value), null,
                keyboard: Keyboard.Text);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS EditTags failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Rewatch count, 1 to 5 plus none, which is the range the original offered. A submenu rather
    ///     than a picker dialog because it belongs to the panel the user is already in, and a dialog on
    ///     top of a sheet is two dismissible surfaces stacked.
    /// </summary>
    /// <summary>
    ///     This entry's own discussion board.
    ///     <para>
    ///     Straight to the route rather than through <c>NavigateForumBoardCommand</c>: that command goes
    ///     out to the platform's PageForumIndex, which in MAUI is the global forum index with no id, so
    ///     it opened the boards list instead of the entry's board.
    ///     </para>
    /// </summary>
    private static async void OpenForumBoard(
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        try
        {
            var title = Uri.EscapeDataString(vm.Title ?? "");
            var manga = vm.AnimeMode ? "0" : "1";
            await Shell.Current.GoToAsync($"forumboard?anime={vm.Id}&title={title}&manga={manga}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS forum board navigation failed: " + ex.Message);
        }
    }

    private bool OpenRewatchSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var currentCount = vm.RewatchCount;
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new("None", "icon_episodes",
                action: () =>
                {
                    vm.SetRewatchCount(0);
                    sheet.Dismiss();
                },
                value: currentCount == 0 ? "✓" : null)
        };
        for (var count = 1; count <= 5; count++)
        {
            var picked = count;
            rows.Add(new MALPlus.Controls.OptionsSheetItem(picked.ToString(), "icon_episodes",
                action: () =>
                {
                    if (!vm.IsRewatching)
                    {
                        sheet.OpenConfirm(
                            vm.AnimeMode ? "Start rewatching?" : "Start rereading?",
                            vm.AnimeMode
                                ? $"Set rewatch count to {picked} and start rewatching (episodes reset to 0).\n\nDo you want to set your start date to today and clear the finish date?"
                                : $"Set reread count to {picked} and start rereading (chapters reset to 0).\n\nDo you want to set your start reading date to today and clear the finish reading date?",
                            "Update dates",
                            "Keep original dates",
                            destructive: false,
                            onConfirm: async () =>
                            {
                                await vm.SetRewatchCountAsync(picked);
                                await vm.StartRewatchingAsync(updateDates: true);
                            },
                            onCancel: async () =>
                            {
                                await vm.SetRewatchCountAsync(picked);
                                await vm.StartRewatchingAsync(updateDates: false);
                            });
                    }
                    else
                    {
                        vm.SetRewatchCount(picked);
                        sheet.Dismiss();
                    }
                },
                value: currentCount == picked ? "✓" : null));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Rewatch count" : "Reread count", rows, () => OnShowMoreRequested());
        return true;
    }

    private bool OpenStartDateSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new($"Today ({DateTime.Now:yyyy-MM-dd})", "icon_history", action: () =>
            {
                vm.StartDateTimeOffset = DateTimeOffset.Now;
                sheet.Dismiss();
            }),
            new("Custom date (YYYY-MM-DD)", "icon_history", action: () =>
            {
                sheet.OpenPrompt(vm.AnimeMode ? "Start date" : "Start reading date", "Enter date as YYYY-MM-DD",
                    vm.MyStartDate != "Not set" ? vm.MyStartDate : DateTime.Now.ToString("yyyy-MM-dd"),
                    "YYYY-MM-DD", 10, false,
                    value =>
                    {
                        if (DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dto))
                        {
                            vm.StartDateTimeOffset = dto;
                        }
                        else
                        {
                            MALPlus.XShared.ViewModels.ResourceLocator.SnackbarProvider.ShowText("Invalid date format. Use YYYY-MM-DD.");
                        }
                    },
                    onCancel: () => OnShowMoreRequested(),
                    keyboard: Keyboard.Numeric);
            })
        };

        if (vm.MyStartDate != "Not set")
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Clear date (Not set)", "icon_close",
                action: () =>
                {
                    vm.ResetStartDateCommand?.Execute(null);
                    sheet.Dismiss();
                },
                destructive: true));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Start date" : "Start reading date", rows, () => OnShowMoreRequested());
        return true;
    }

    private bool OpenEndDateSubmenu(MALPlus.Controls.OptionsSheet sheet,
        MALPlus.XShared.ViewModels.Details.AnimeDetailsPageViewModel vm)
    {
        var rows = new List<MALPlus.Controls.OptionsSheetItem>
        {
            new($"Today ({DateTime.Now:yyyy-MM-dd})", "icon_history", action: () =>
            {
                vm.EndDateTimeOffset = DateTimeOffset.Now;
                sheet.Dismiss();
            }),
            new("Custom date (YYYY-MM-DD)", "icon_history", action: () =>
            {
                sheet.OpenPrompt(vm.AnimeMode ? "Finish date" : "Finish reading date", "Enter date as YYYY-MM-DD",
                    vm.MyEndDate != "Not set" ? vm.MyEndDate : DateTime.Now.ToString("yyyy-MM-dd"),
                    "YYYY-MM-DD", 10, false,
                    value =>
                    {
                        if (DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dto))
                        {
                            vm.EndDateTimeOffset = dto;
                        }
                        else
                        {
                            MALPlus.XShared.ViewModels.ResourceLocator.SnackbarProvider.ShowText("Invalid date format. Use YYYY-MM-DD.");
                        }
                    },
                    onCancel: () => OnShowMoreRequested(),
                    keyboard: Keyboard.Numeric);
            })
        };

        if (vm.MyEndDate != "Not set")
        {
            rows.Add(new MALPlus.Controls.OptionsSheetItem("Clear date (Not set)", "icon_close",
                action: () =>
                {
                    vm.ResetEndDateCommand?.Execute(null);
                    sheet.Dismiss();
                },
                destructive: true));
        }

        sheet.OpenSubmenu(vm.AnimeMode ? "Finish date" : "Finish reading date", rows, () => OnShowMoreRequested());
        return true;
    }

    private void OnDetailsSheetClosed(object sender, EventArgs e)
    {
        MainActivity.DisarmMenuBackCallback();
    }

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        EnsureInitialized();
    }

    /// <summary>
    ///     Re-points the hero's fades at the current theme's sheet colour. Several stops were
    ///     hardcoded to #0A1F2E (the Dark theme sheet), so on Charcoal (#0D0D0D) and RealDark
    ///     (#000000) the hero faded to navy and the strip under the tabs painted a blue band.
    ///     The base fade melts into the body (last two stops = sheet), and the header fade is
    ///     opaque sheet at the top and transparent at the bottom.
    /// </summary>
    private void UpdateHeroGradientTheme()
    {
        var sheet = MALPlus.Services.ThemeService.CurrentSheet;

        if (HeroBaseGradient?.Background is LinearGradientBrush baseBrush && baseBrush.GradientStops.Count >= 2)
        {
            baseBrush.GradientStops[^2].Color = sheet;
            baseBrush.GradientStops[^1].Color = sheet;
        }

        if (HeaderFade?.Background is LinearGradientBrush fadeBrush && fadeBrush.GradientStops.Count >= 2)
        {
            fadeBrush.GradientStops[0].Color = sheet;
            fadeBrush.GradientStops[^1].Color = sheet.WithAlpha(0f);
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        using var perf = MALPlus.Services.AppLog.Measure("details-appearing", 200);
        MALPlus.Services.UiWatchdog.Start();
        BackgroundColor = MALPlus.Services.ThemeService.CurrentBackground;
        if (RandomFloatingControls != null)
            RandomFloatingControls.IsVisible = IsRandomMode;
        _isAppearing = true;
        // Attached here and released on disappearing, because these are static events: a page that
        // subscribed once and never unsubscribed would answer for every overlay opened afterwards.
        VideoWebViewHelper.PlaybackError += OnVideoPlaybackError;
        VideoWebViewHelper.PlaybackStarted += OnVideoPlaybackStarted;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged -= OnPosterGridSpacingChanged;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged += OnPosterGridSpacingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged -= OnPosterGridSpacingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged += OnPosterGridSpacingChanged;
        // The hero's bottom fade is painted from the theme's sheet colour; re-point it on every
        // theme change (Dark/Charcoal/RealDark) so it never fades to the wrong colour.
        MALPlus.Services.ThemeService.ThemeChanged -= UpdateHeroGradientTheme;
        MALPlus.Services.ThemeService.ThemeChanged += UpdateHeroGradientTheme;
        // The poster aspect (F/G) is decoded from the cached cover; retry when a download lands.
        MALPlus.Converters.StringToImageSourceConverter.ImageDownloaded -= OnPosterImageDownloaded;
        MALPlus.Converters.StringToImageSourceConverter.ImageDownloaded += OnPosterImageDownloaded;
        if (PageScroll?.Width > 0)
            UpdateRelatedCardDimensions(PageScroll.Width);
        ApplyHeroLayout();
        UpdateHeroGradientTheme();
        RefreshPosterAspect();
        AttachSubscriptions();
        EnsureInitialized();
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        Services.WindowInsetsHelper.TopInsetChanged += OnTopInsetChanged;
    }

    private void OnTopInsetChanged()
    {
        if (!_isAppearing)
            return;
        MainThread.BeginInvokeOnMainThread(() => ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar));
    }

    private void EnsureInitialized()
    {
        try
        {
            if (!MainThread.IsMainThread)
            {
                MainThread.BeginInvokeOnMainThread(EnsureInitialized);
                return;
            }

            if (!_isAppearing)
                return;

            if (RandomFloatingControls != null)
                RandomFloatingControls.IsVisible = IsRandomMode;

            if (!int.TryParse(MalId, out var id) || id <= 0)
                return;

            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            var handoff = MauiDetailsNavigationHandoff.Take(id, !isManga);
            var args = handoff ?? new AnimeDetailsPageNavigationArgs(id, AnimeTitle, null, null, null)
            {
                SourceTabIndex = Math.Clamp(InitialTabIndex, 0, 7)
            };
            if (isManga)
                args.AnimeMode = false;
            if (handoff != null)
                args.AnimeMode = handoff.AnimeMode;

            // The details view model is a singleton, so coming back from a nested details page
            // re-initializes this page at whatever tab the other page left behind. Keep the tab
            // this page was showing; a handoff means a fresh navigation and wins instead.
            var returningToSameEntry = handoff == null
                                       && _initialized
                                       && _initializedId == id
                                       && _initializedAnimeMode == args.AnimeMode
                                       && _lastTabIndex >= 0;
            if (returningToSameEntry)
                args.SourceTabIndex = Math.Clamp(_lastTabIndex, 0, 7);

            var entryChanged = !_initialized || _initializedId != args.Id || _initializedAnimeMode != args.AnimeMode ||
                               Vm?.Id != args.Id || Vm?.AnimeMode != args.AnimeMode;
            if (!entryChanged)
                return;

            _initialized = true;
            _initializedId = args.Id;
            _initializedAnimeMode = args.AnimeMode;
            _entryVersion++;
            MALPlus.Services.UiWatchdog.Phase("details-init");
            ResetTabLoadedFlags();
            ResetPageStateForEntry();
            _loadingTabs.Clear();
            ApplyTabStripVisibilityFromParams(!args.AnimeMode);
            Dispatcher.Dispatch(async () =>
            {
                if (Vm != null)
                    await InitAsyncSafe(Vm, args);
            });
        }
        catch (Exception ex)
        {
            _generalError = "Unable to open this title.";
            NotifyStateProperties();
            System.Diagnostics.Debug.WriteLine("MALPLUS Details Init failed: " + ex);
        }
    }

    private async Task InitAsyncSafe(AnimeDetailsPageViewModel vm, AnimeDetailsPageNavigationArgs args)
    {
        using var perf = MALPlus.Services.AppLog.Measure("details-init", 400);
        try
        {
            _generalError = string.Empty;
            NotifyStateProperties();
            await vm.InitAsync(args, fakeDelay: false);

            // The wait is bounded and entry-aware. A load that never clears LoadingGlobal used to
            // park this continuation forever, so the tab strip and the character/staff bindings
            // below never ran and the page looked frozen even though the UI thread was idle.
            var version = _entryVersion;
            var waitStarted = DateTime.UtcNow;
            while (vm.LoadingGlobal && DateTime.UtcNow - waitStarted < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(100);
                if (version != _entryVersion)
                    return;
            }

            if (PageScroll != null)
                await SafeScrollToAsync(PageScroll, 0, 0, false);
            if (PageScroll != null && PageScroll.Width > 0)
                UpdateRelatedCardDimensions(PageScroll.Width);
            ApplyHeroState(0);
            var initialTab = Math.Clamp(args.SourceTabIndex, 0, 7);
            vm.DetailsPivotSelectedIndex = IsTabVisible(initialTab) ? initialTab : 0;
            _lastTabIndex = vm.DetailsPivotSelectedIndex;
            ApplyTabStripVisibility();
            ApplyTabActiveState();
            ApplyCharacterStaffBindings();
            Dispatcher.Dispatch(UpdateHeaderSpacer);
            NotifyStateProperties();

            System.Diagnostics.Debug.WriteLine("MALPLUS Details Init returned title=" + vm.Title
                + " rank=" + vm.GeneralRank + " pop=" + vm.GeneralPopularity
                + " studios=" + vm.GeneralStudios + " animemode=" + vm.AnimeMode);
        }
        catch (Exception ex)
        {
            _generalError = "Unable to load this title.";
            NotifyStateProperties();
            System.Diagnostics.Debug.WriteLine("MALPLUS Details Init failed: " + ex);
        }
    }

    private static async Task SafeScrollToAsync(ScrollView scroll, double x, double y, bool animated)
    {
        if (scroll == null)
            return;
        try
        {
            if (!MainThread.IsMainThread)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    try { await scroll.ScrollToAsync(x, y, animated); } catch { }
                });
            }
            else
            {
                await scroll.ScrollToAsync(x, y, animated);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SafeScrollToAsync] Scroll failed: {ex.Message}");
        }
    }

#if WINDOWS
    private double _pendingScrollY = -1;
    private bool _scrollDispatchPending;

    private void OnHeaderPointerWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            if (PageScroll == null)
                return;
            var pointerPoint = e.GetCurrentPoint(sender as Microsoft.UI.Xaml.UIElement);
            var delta = pointerPoint.Properties.MouseWheelDelta;
            if (delta != 0)
            {
                e.Handled = true;
                var currentY = _pendingScrollY >= 0 ? _pendingScrollY : PageScroll.ScrollY;
                var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
                _pendingScrollY = Math.Clamp(currentY - delta, 0, maxScroll);

                if (!_scrollDispatchPending)
                {
                    _scrollDispatchPending = true;
                    Dispatcher.Dispatch(() =>
                    {
                        _scrollDispatchPending = false;
                        if (PageScroll != null && _pendingScrollY >= 0)
                        {
                            var target = _pendingScrollY;
                            _pendingScrollY = -1;
                            if (PageScroll.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
                            {
                                sv.ChangeView(null, target, null, true);
                            }
                        }
                    });
                }
            }
        }
        catch { }
    }
#endif

    /// <summary>
    ///     Manga gets Reviews, Recs and Related too. The three queries behind them all take an
    ///     animeMode flag and already handle manga: AnimeReviewsQuery builds its url as
    ///     /manga/{id}/whatever/reviews, and the other two pass the flag straight through. They
    ///     were hidden from the manga strip on the assumption the manga scrapes came back empty,
    ///     which is not true. Staff stays hidden because MAL's staff table is anime-only.
    /// </summary>
    private void ApplyTabStripVisibilityFromParams(bool isManga)
    {
        TabGeneral.IsVisible = true;
        TabEpisodes.IsVisible = !isManga;
        TabOpEd.IsVisible = !isManga && Vm?.OpEdVisible == true;
        TabReviews.IsVisible = true;
        TabRecs.IsVisible = true;
        TabRelated.IsVisible = true;
        TabCharacters.IsVisible = true;
        TabStaff.IsVisible = true;
        TabStaff.Text = isManga ? (Vm?.StaffTabTitle ?? "Author") : "Staff";
        ApplyTabActiveState();
    }

    private void ApplyTabStripVisibility()
    {
        TabGeneral.IsVisible = true;
        TabEpisodes.IsVisible = true;
        TabOpEd.IsVisible = true;
        TabReviews.IsVisible = true;
        TabRecs.IsVisible = true;
        TabRelated.IsVisible = true;
        TabCharacters.IsVisible = true;
        TabStaff.IsVisible = true;
        if (Vm == null)
            return;
        if (!Vm.AnimeMode)
        {
            // Episodes and OP/ED are anime-only. Reviews, Recs and Related serve manga as well.
            // TabStaff serves as Author/Authors in manga when author metadata is present.
            TabEpisodes.IsVisible = false;
            TabOpEd.IsVisible = false;
            TabStaff.IsVisible = true;
        }
        else if (Vm.Type?.Equals("Movie", StringComparison.OrdinalIgnoreCase) == true)
        {
            TabEpisodes.IsVisible = false;
        }

        TabStaff.Text = Vm.StaffTabTitle;

        // Keep OP/ED visible from frame 0 for anime so the tab strip does not shift once
        // details arrive; only hide it after DetailsLoaded confirms there are no themes.
        TabOpEd.IsVisible = Vm.AnimeMode && (!Vm.DetailsLoaded || Vm.OpEdVisible);
        ApplyTabActiveState();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _isAppearing = false;
        Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        // The "More" sheet arms the menu back callback when it opens and this page never released it on
        // the way out. A callback left registered outlives the page that armed it and goes on answering
        // for it: the dispatcher runs the most recently added callback first, so back on whatever the
        // reader reached next was spent dismissing a sheet that was not there, which reads as back doing
        // nothing at all.
        MainActivity.DisarmMenuBackCallback();
        VideoWebViewHelper.PlaybackError -= OnVideoPlaybackError;
        VideoWebViewHelper.PlaybackStarted -= OnVideoPlaybackStarted;
        MALPlus.XShared.Utils.Settings.PosterGridSpacingChanged -= OnPosterGridSpacingChanged;
        MALPlus.XShared.Utils.Settings.PosterTitleBelowChanged -= OnPosterGridSpacingChanged;
        MALPlus.Services.ThemeService.ThemeChanged -= UpdateHeroGradientTheme;
        MALPlus.Converters.StringToImageSourceConverter.ImageDownloaded -= OnPosterImageDownloaded;
        DetachSubscriptions();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        DetachVmSubscriptions();
        if (_isAppearing)
            AttachSubscriptions();
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnVmPropertyChanged(sender, e));
            return;
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.DetailImage))
            RefreshPosterAspect();
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.LastAired) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.Status) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.GlobalScoreBind) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.MyStatusBind) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.IsFavourite))
        {
            // A status/score/favourite press must not move the hero. The mutation re-lays-out the
            // content and the ScrollView clamps ScrollY (often to 0), which would re-expand a
            // collapsed hero. Remember where the hero was and put it back after the refresh.
            var savedScrollY = PageScroll?.ScrollY ?? 0;
            var heroScrollY = Math.Clamp(savedScrollY, 0, Math.Max(0, HeroCollapseRange));

            UpdateHeroMetaLayout();
            // The refresh can also put the safe-area padding back on the root grid, leaving a black
            // band under the status bar. Re-running the inset pass zeroes it and re-disables the clip.
            ApplyHeroInsets(HeroLayout.BleedsUnderStatusBar);

            if (PageScroll != null)
            {
                // Only restore scroll if the layout pass shrank content and clamped ScrollY upward;
                // never clamp a user who is scrolled down past HeroCollapseRange back to the hero.
                if (PageScroll.ScrollY < savedScrollY - 1)
                    _ = SafeScrollToAsync(PageScroll, 0, savedScrollY, false);
                ApplyHeroState(heroScrollY);
            }
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.DetailsPivotSelectedIndex))
        {
            ApplyTabActiveState();
            MaintainScrollOnTabSwitch();
            if (Vm.Id == _initializedId && Vm.AnimeMode == _initializedAnimeMode)
                LoadTabData(Vm.DetailsPivotSelectedIndex);
            return;
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.AnimeMode) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.AnimeStaffData) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.MangaCharacterData))
        {
            ApplyTabStripVisibility();
            ApplyCharacterStaffBindings();
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.OpEdVisible) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.HasMangaAuthors) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.StaffTabTitle))
        {
            ApplyTabStripVisibility();
            if (!IsTabVisible(Vm.DetailsPivotSelectedIndex))
            {
                Vm.DetailsPivotSelectedIndex = FindAdjacentVisibleTab(Vm.DetailsPivotSelectedIndex, 1) ?? 0;
                _lastTabIndex = Vm.DetailsPivotSelectedIndex;
            }
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.Type))
        {
            ApplyTabStripVisibility();
            if (!IsTabVisible(Vm.DetailsPivotSelectedIndex))
            {
                Vm.DetailsPivotSelectedIndex = FindAdjacentVisibleTab(Vm.DetailsPivotSelectedIndex, 1) ?? 0;
                _lastTabIndex = Vm.DetailsPivotSelectedIndex;
            }
        }
        if (e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingGlobal) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingDetails) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingEpisodes) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingReviews) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingRecommendations) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingRelated) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingCharactersVisibility) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.Synopsis) ||
            e.PropertyName == nameof(AnimeDetailsPageViewModel.DetailedDataVisibility))
        {
            NotifyStateProperties();
        }
    }

    private IEnumerable<AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel> OrderByImportance(
            List<AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel> pairs, int take)
        {
            if (pairs == null)
                return Enumerable.Empty<AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel>();

            // Main before Supporting, then most favourited first, then the name so the order does
            // not shuffle between two entries with the same count.
            return pairs
                .OrderByDescending(pair => IsMain(pair))
                .ThenByDescending(pair => CharacterData(pair)?.Favorites ?? 0)
                .ThenBy(pair => pair.AnimeCharacter?.Data?.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Take(take);
        }

        private static AnimeCharacter CharacterData(
            AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel pair)
            // The wrapper only carries FavouriteBase, and the role and the favourite count live on
            // the concrete character. Anything that is not one keeps its source position.
            => pair?.AnimeCharacter?.Data as AnimeCharacter;

        private static bool IsMain(
            AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel pair)
            => string.Equals(CharacterData(pair)?.Role, "Main", StringComparison.OrdinalIgnoreCase);

        private void ApplyCharacterStaffBindings()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(ApplyCharacterStaffBindings);
            return;
        }
        try
        {
            if (Vm == null)
                return;
            var animeMode = Vm.AnimeMode;
            var pairs = animeMode ? Vm.AnimeStaffData?.AnimeCharacterPairs : null;
            var mangaCharacters = animeMode ? null : Vm.MangaCharacterData;
            var staff = animeMode ? Vm.AnimeStaffData?.AnimeStaff : null;
            var cap = MALPlus.XShared.Comm.Anime.AnimeCharactersStaffQuery.MaxCharacterPairs;
            var staffCap = MALPlus.XShared.Comm.Anime.AnimeCharactersStaffQuery.MaxStaff;
            var charTarget = Math.Min(cap, Math.Min(pairs?.Count ?? 0, _charactersShown));
            var mangaTarget = Math.Min(cap, Math.Min(mangaCharacters?.Count ?? 0, _mangaCharactersShown));
            var staffTarget = Math.Min(staffCap, Math.Min(staff?.Count ?? 0, _staffShown));

            // Every property notification used to clear and rebuild all three card lists, and a
            // details load fires dozens of them. Building the cards is not free and the collections
            // raise a change per row, so an unchanged source is left alone. Reference hashes are in
            // the signature because a reload can hand back the same count with different people.
            var signature = string.Join("|",
                _entryVersion, animeMode,
                pairs == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pairs),
                mangaCharacters == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mangaCharacters),
                staff == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(staff),
                pairs?.Count ?? -1, mangaCharacters?.Count ?? -1, staff?.Count ?? -1,
                charTarget, mangaTarget, staffTarget);
            if (signature == _charStaffSignature &&
                DisplayedCharacters.Count == charTarget &&
                DisplayedMangaCharacters.Count == mangaTarget &&
                DisplayedStaff.Count == staffTarget)
                return;

#if DEBUG
            var bindSw = System.Diagnostics.Stopwatch.StartNew();
#endif
            _charStaffSignature = signature;
            DisplayedCharacters.Clear();
            DisplayedMangaCharacters.Clear();
            DisplayedStaff.Clear();
            foreach (var pair in OrderByImportance(pairs, charTarget))
                DisplayedCharacters.Add(new AnimeCharacterCard(pair));
            foreach (var character in mangaCharacters?.Take(mangaTarget) ?? Enumerable.Empty<FavouriteViewModel>())
                DisplayedMangaCharacters.Add(new MangaCharacterCard(character));
            foreach (var person in staff?.Take(staffTarget) ?? Enumerable.Empty<FavouriteViewModel>())
                DisplayedStaff.Add(new StaffCard(person));
            NotifyStateProperties();
            if (!_tabListHeightSet)
                UpdateTabListHeight();
            OnPropertyChanged(nameof(TabListHeight));
            OnPropertyChanged(nameof(CharactersListHeight));
            OnPropertyChanged(nameof(MangaCharactersListHeight));
            OnPropertyChanged(nameof(StaffListHeight));
#if DEBUG
            bindSw.Stop();
            _lastCharStaffBindMs = bindSw.ElapsedMilliseconds;
#endif
            Console.WriteLine($"MALPlusTabs rows pairs={pairs?.Count ?? 0}/{DisplayedCharacters.Count} manga={mangaCharacters?.Count ?? 0}/{DisplayedMangaCharacters.Count} staff={staff?.Count ?? 0}/{DisplayedStaff.Count} related={Vm.RelatedAnime.Count}/{DisplayedRelated.Count} tabListH={TabListHeight}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS char/staff binding failed: " + ex.Message);
        }
    }

    private void ResetTabLoadedFlags()
    {
        _episodesLoaded = false;
        _reviewsLoaded = false;
        _charactersLoaded = false;
        _recommendationsLoaded = false;
        // A new entry starts at the first chunk again; carrying the grown count over would
        // hand the next anime a list that is already past its own first paint.
        _charactersShown = ImageTabChunkSize;
        _mangaCharactersShown = ImageTabChunkSize;
        _staffShown = ImageTabChunkSize;
        _relatedShown = ImageTabChunkSize;
        _relatedLoaded = false;
        ResetReviewExpansionState();
    }

    private void ResetPageStateForEntry()
    {
        _charStaffSignature = null;
        _generalError = string.Empty;
        _detailsError = string.Empty;
        _episodesError = string.Empty;
        _reviewsError = string.Empty;
        _recommendationsError = string.Empty;
        _relatedError = string.Empty;
        _charactersError = string.Empty;
        _staffError = string.Empty;
        _hideFiller = false;
        ResetProgressiveCollections();
        ResetHeaderLayoutState();
        NotifyStateProperties();
    }

    private void ResetProgressiveCollections()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(ResetProgressiveCollections);
            return;
        }
        EpisodeRanges.Clear();
        _selectedRange = null;
        _episodeSortDescending = null;
        DisplayedEpisodes.Clear();
        DisplayedReviews.Clear();
        DisplayedRecommendations.Clear();
        DisplayedCharacters.Clear();
        DisplayedMangaCharacters.Clear();
        DisplayedStaff.Clear();
        DisplayedRelated.Clear();
    }

    private async void LoadTabData(int tabIndex)
    {
        using var perf = MALPlus.Services.AppLog.Measure("details-tab-" + tabIndex, 300);
        var entryVersion = _entryVersion;
        var loadingKey = (tabIndex, entryVersion);
        if (!_loadingTabs.Add(loadingKey))
            return;

        // Breadcrumb: "warm" means the background chain had already filled this tab before the
        // user touched it, "cold" means the tap is what triggered the fetch. This is how we tell
        // a preload that works from one that silently never ran.
        global::Android.Util.Log.Info("MALPlusTabs",
            $"tap tab={tabIndex} warm={IsTabWarm(tabIndex)} entry={_initializedId}");
        LogMemory($"tab{tabIndex}-tap");
        MALPlus.Services.UiWatchdog.Phase("tab-" + tabIndex);

        var entryId = _initializedId;
        var entryAnimeMode = _initializedAnimeMode;
        try
        {
            SetTabError(tabIndex, null);
            switch (tabIndex)
            {
                // OP/ED used to be a section of the Details tab, so tapping it still has to make
                // sure the payload that carries the themes has actually been asked for.
                case 1:
                    if (!_episodesLoaded)
                    {
                        await Vm.LoadEpisodes(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _episodesLoaded = Vm.EpisodesLoaded;
                            RefreshDisplayedEpisodes(false);
                        }
                    }
                    break;
                case 2:
                    if (!Vm.DetailsLoaded)
                        await Vm.LoadDetails(false);
                    break;
                case 3:
                    if (!_reviewsLoaded)
                    {
                        await Vm.LoadReviews(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _reviewsLoaded = Vm.ReviewsLoaded;
                            ResetReviewExpansionState();
                            RefreshDisplayedReviews(false);
                        }
                    }
                    break;
                case 4:
                    if (!_recommendationsLoaded)
                    {
                        await Vm.LoadRecommendations(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _recommendationsLoaded = Vm.RecommendationsLoaded;
                            RefreshDisplayedRecommendations(false);
                        }
                    }
                    break;
                case 5:
                    if (!_relatedLoaded)
                    {
                        await Vm.LoadRelatedAnime(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _relatedLoaded = Vm.RelatedLoaded;
                            _ = TopUpTabUntilScrollable(5);
                        }
                    }
                    break;
                case 6:
                    if (!_charactersLoaded)
                    {
                        await Vm.LoadCharacters(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _charactersLoaded = Vm.CharactersLoaded;
                            ApplyCharacterStaffBindings();
                        }
                    }
                    break;
                case 7:
                    if (!entryAnimeMode)
                    {
                        await Vm.LoadMangaAuthorsAsync(false);
                    }
                    else if (!_charactersLoaded)
                    {
                        await Vm.LoadCharacters(false);
                        if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
                        {
                            _charactersLoaded = Vm.CharactersLoaded;
                            ApplyCharacterStaffBindings();
                        }
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            if (entryId == _initializedId && entryAnimeMode == _initializedAnimeMode)
            {
                ResetTabLoadedFlags();
                SetTabError(tabIndex, ex);
            }
            System.Diagnostics.Debug.WriteLine("MALPLUS LoadTabData failed: " + ex);
        }
        finally
        {
            _loadingTabs.Remove(loadingKey);
        }
    }

    private void OnEpisodesSourceChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnEpisodesSourceChanged(sender, e));
            return;
        }
        _episodesLoaded = Vm?.EpisodesLoaded ?? false;
        RefreshDisplayedEpisodes(false);
        NotifyStateProperties();
    }

    private void OnReviewsSourceChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnReviewsSourceChanged(sender, e));
            return;
        }
        if (e.Action == NotifyCollectionChangedAction.Reset)
            ResetReviewExpansionState();
        RefreshDisplayedReviews(false);
        NotifyStateProperties();
    }

    private void OnDetailsSourceChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnDetailsSourceChanged(sender, e));
            return;
        }
        NotifyStateProperties();
    }

    private void OnRecommendationsSourceChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnRecommendationsSourceChanged(sender, e));
            return;
        }
        RefreshDisplayedRecommendations(false);
        NotifyStateProperties();
    }

    private void OnRelatedSourceChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnRelatedSourceChanged(sender, e));
            return;
        }
        // The grid binds to the paged DisplayedRelated, not straight to the source, so it has to
        // be filled here. The load path clears the VM collection and then adds the entries one by
        // one, so this runs once per item and appends whatever the tab is allowed to show.
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _relatedShown = ImageTabChunkSize;
            DisplayedRelated.Clear();
        }
        var source = Vm?.RelatedAnime;
        if (source != null)
        {
            var target = Math.Min(source.Count, _relatedShown);
            var addedAny = false;
            for (var index = DisplayedRelated.Count; index < target; index++)
            {
                DisplayedRelated.Add(source[index]);
                addedAny = true;
            }
            if (addedAny || e.Action == NotifyCollectionChangedAction.Reset)
                NotifyStateProperties();
        }
    }

    private IList<AnimeEpisode> GetActiveEpisodesSource()
    {
        var episodes = Vm?.Episodes;
        if (episodes == null)
            return Array.Empty<AnimeEpisode>();
        if (!_hideFiller)
            return episodes;
        return episodes.Where(e => !e.Filler).ToList();
    }

    private void RefreshDisplayedEpisodes(bool reset)
    {
        RebuildEpisodeRanges();
    }

    private void RefreshDisplayedReviews(bool reset)
    {
        var source = Vm?.Reviews;
        if (source == null)
            return;
        if (reset || source.Count < DisplayedReviews.Count)
            DisplayedReviews.Clear();
        var target = Math.Min(source.Count, Math.Max(ProgressiveChunkSize, DisplayedReviews.Count));
        for (var index = DisplayedReviews.Count; index < target; index++)
            DisplayedReviews.Add(source[index]);
    }

    private void ResetReviewExpansionState()
    {
        if (Vm == null)
            return;
        foreach (var review in Vm.Reviews)
            review.IsExpanded = false;
    }

    private void RefreshDisplayedRecommendations(bool reset)
    {
        var source = Vm?.Recommendations;
        if (source == null)
            return;
        if (reset || source.Count < DisplayedRecommendations.Count)
            DisplayedRecommendations.Clear();
        var target = Math.Min(source.Count, Math.Max(RecommendationChunkSize, DisplayedRecommendations.Count));
        for (var index = DisplayedRecommendations.Count; index < target; index++)
            DisplayedRecommendations.Add(source[index]);
    }

    private async void OnEpisodeTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode)
            return;
        await OpenEpisodeForumAsync(episode);
    }

    private static async Task OpenEpisodeForumAsync(AnimeEpisode episode)
    {
        try
        {
            if (episode == null || string.IsNullOrWhiteSpace(episode.ForumUrl))
                return;
            var match = System.Text.RegularExpressions.Regex.Match(
                episode.ForumUrl,
                @"(?:topicid|topic)=([0-9]+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success)
                return;
            await Shell.Current.GoToAsync($"forumtopic?id={match.Groups[1].Value}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OpenEpisodeForumAsync failed: " + ex.GetType().Name);
        }
    }

    private async void OnEpisodeStatsTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeEpisode episode)
            return;
        await OpenEpisodeAnalyticsAsync(episode);
    }

    private void OnCloseEpisodeAnalyticsTapped(object sender, TappedEventArgs e)
    {
        _episodeHistoryCts?.Cancel();
        EpisodeAnalyticsOverlay.IsVisible = false;
    }

    private async void OnEpStatsOpenForumTapped(object sender, TappedEventArgs e)
    {
        var ep = _analyticsEpisode;
        EpisodeAnalyticsOverlay.IsVisible = false;
        await OpenEpisodeForumAsync(ep);
    }

    private async Task OpenEpisodeAnalyticsAsync(AnimeEpisode episode)
    {
        if (episode == null || Vm == null)
            return;

        _analyticsEpisode = episode;
        _episodeHistoryCts?.Cancel();
        _episodeHistoryCts?.Dispose();
        _episodeHistoryCts = new CancellationTokenSource();
        var token = _episodeHistoryCts.Token;

        EpStatsHeaderLabel.Text = $"Ep {episode.EpisodeId} · {episode.Title}";
        EpStatsSubheaderLabel.Text = episode.HasAiredLabel ? $"Aired {episode.AiredLabel}" : "Episode analytics";
        EpStatsScorePill.Text = episode.HasScore
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {episode.Score.Value:0.00} / 5")
            : "No score";

        if (episode.Replies.HasValue && episode.Replies.Value > 0)
        {
            EpStatsRepliesPill.Text = $"{episode.Replies.Value:N0} replies";
            EpStatsRepliesBorder.IsVisible = true;
        }
        else
        {
            EpStatsRepliesBorder.IsVisible = false;
        }

        EpStatsVotesBorder.IsVisible = false;
        EpStatsVoteBars.Children.Clear();
        EpStatsHistoryRows.Children.Clear();
        EpStatsVotesSection.IsVisible = false;
        EpStatsHistorySection.IsVisible = false;
        EpStatsEmptyLabel.IsVisible = false;

        if (!string.IsNullOrWhiteSpace(episode.Synopsis))
        {
            EpStatsSynopsisLabel.Text = episode.Synopsis;
            EpStatsSynopsisLabel.IsVisible = true;
        }
        else
        {
            EpStatsSynopsisLabel.IsVisible = false;
        }

        EpStatsForumButton.IsVisible = !string.IsNullOrWhiteSpace(episode.ForumUrl);
        EpStatsLoadingRow.IsVisible = true;
        EpisodeAnalyticsOverlay.IsVisible = true;

        try
        {
            var history = await _episodeHistoryQuery.GetEpisodeHistoryAsync(Vm.Id, episode.EpisodeId, token);
            if (token.IsCancellationRequested)
                return;

            EpStatsLoadingRow.IsVisible = false;

            if (history == null || history.Count == 0)
            {
                EpStatsEmptyLabel.IsVisible = true;
                return;
            }

            // Vote distribution from the most recent snapshot that includes votes
            var latestVotes = history.FirstOrDefault(h => h.Votes != null && h.Votes.Scores.Count > 0)?.Votes;
            if (latestVotes != null)
            {
                EpStatsVotesPill.Text = $"{latestVotes.Total:N0} votes";
                EpStatsVotesBorder.IsVisible = true;
                EpStatsVotesTitle.Text = $"Vote distribution ({latestVotes.Total:N0} votes)";
                EpStatsVotesSection.IsVisible = true;

                foreach (var bucket in latestVotes.Scores.OrderByDescending(b => b.Score))
                {
                    EpStatsVoteBars.Children.Add(BuildVoteBarRow(bucket.Score, bucket.Votes, bucket.Percentage));
                }
            }

            // Recent timeline snapshots
            var timeline = history.Take(8).ToList();
            if (timeline.Count > 0)
            {
                EpStatsHistorySection.IsVisible = true;
                foreach (var entry in timeline)
                {
                    EpStatsHistoryRows.Children.Add(BuildHistoryRow(entry));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            EpStatsLoadingRow.IsVisible = false;
            EpStatsEmptyLabel.IsVisible = true;
        }
    }

    internal static View BuildVoteBarRow(int stars, int votes, double percentage)
    {
        var barColor = stars switch
        {
            5 => Color.FromArgb("#2E9E5B"),
            4 => Color.FromArgb("#3B82F6"),
            3 => Color.FromArgb("#60A5FA"),
            2 => Color.FromArgb("#FFB84D"),
            _ => Color.FromArgb("#FF6666")
        };

        var pct = Math.Clamp(percentage, 0, 100);
        var track = new Grid
        {
            HeightRequest = 10,
            VerticalOptions = LayoutOptions.Center
        };
        track.Children.Add(new BoxView
        {
            Color = Color.FromArgb("#1AFFFFFF"),
            CornerRadius = 5
        });

        var fillGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(Math.Max(0.5, pct), GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(Math.Max(0.01, 100 - pct), GridUnitType.Star) }
            }
        };
        fillGrid.Add(new BoxView
        {
            Color = barColor,
            CornerRadius = 5
        }, 0, 0);
        track.Children.Add(fillGrid);

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(30) },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = new GridLength(96) }
            },
            ColumnSpacing = 8
        };

        row.Add(new Label
        {
            Text = $"{stars}★",
            FontFamily = "InterSemiBold",
            FontSize = 11,
            TextColor = Color.FromArgb("#D0FFFFFF"),
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);

        row.Add(track, 1, 0);

        row.Add(new Label
        {
            Text = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{pct:0.0}% ({votes:N0})"),
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#90FFFFFF"),
            HorizontalTextAlignment = TextAlignment.End,
            VerticalOptions = LayoutOptions.Center
        }, 2, 0);

        return row;
    }

    internal static View BuildHistoryRow(AnimeEpisodeHistoryEntry entry)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 10
        };

        row.Add(new Label
        {
            Text = entry.Date ?? "—",
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#A0FFFFFF"),
            VerticalOptions = LayoutOptions.Center
        }, 0, 0);

        row.Add(new Label
        {
            Text = entry.Score.HasValue
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {entry.Score.Value:0.00}")
                : "—",
            FontFamily = "InterSemiBold",
            FontSize = 11,
            TextColor = Color.FromArgb("#93C5FD"),
            VerticalOptions = LayoutOptions.Center
        }, 1, 0);

        row.Add(new Label
        {
            Text = entry.Replies.HasValue ? $"{entry.Replies.Value:N0} replies" : "—",
            FontFamily = "Inter",
            FontSize = 11,
            TextColor = Color.FromArgb("#80FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.End,
            MinimumWidthRequest = 72
        }, 2, 0);

        return row;
    }

    /// <summary>
    ///     Splits the recommendation blurb so it really wraps around the poster: the first slice sits
    ///     beside the artwork, whatever is left flows underneath it at full card width. The only honest
    ///     budget comes from the measured title height, so this runs on SizeChanged and memoizes its
    ///     inputs on the item.
    /// </summary>
    private void OnRecommendationTitleSized(object sender, EventArgs e)
    {
        if (sender is not Label title || title.BindingContext is not DirectRecommendationData item)
            return;

        var width = title.Width;
        var titleHeight = title.Height;
        if (width <= 1 || titleHeight <= 0)
            return;

        var unchanged = Math.Abs(item.SplitWidth - width) < 1 &&
                        Math.Abs(item.SplitTitleHeight - titleHeight) < 1 &&
                        string.Equals(item.DescriptionSplitSource, item.Description, StringComparison.Ordinal);
        if (unchanged)
            return;

        item.SplitWidth = width;
        item.SplitTitleHeight = titleHeight;

        var full = item.Description;
        if (string.IsNullOrWhiteSpace(full))
        {
            item.SetDescriptionSplit(null, null);
            return;
        }

        const double lineHeight = 13 * 1.35;
        const double rowSpacing = 8;
        const double charWidth = 7.2;
        const double posterHeight = 195;

        var available = Math.Max(0, posterHeight - titleHeight - rowSpacing);
        var lines = (int)Math.Floor(available / lineHeight);
        var charsPerLine = (int)Math.Floor(width / charWidth);
        var budget = charsPerLine * Math.Max(0, lines);
        if (budget <= 8)
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(null, full);
            return;
        }

        // If the full text fits or only exceeds by ~1 line, keep it all beside the poster
        // to avoid awkward orphan line breaks under the card.
        if (full.Length <= budget + 45)
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(full, null);
            return;
        }

        // Natural split: prioritize paragraph breaks (\n) and sentence endings (. ! ?)
        // so bullet points and sentences never break in half.
        int cut = -1;
        var minSearch = (int)(budget * 0.55);
        var maxSearch = Math.Min(full.Length - 1, budget);

        if (maxSearch > minSearch)
        {
            // 1. Newline / paragraph break
            var lastNewline = full.LastIndexOf('\n', maxSearch, maxSearch - minSearch);
            if (lastNewline > minSearch)
            {
                cut = lastNewline;
            }
            else
            {
                // 2. Sentence boundary (. ! ?)
                var lastDot = full.LastIndexOf(". ", maxSearch, maxSearch - minSearch);
                var lastExcl = full.LastIndexOf("! ", maxSearch, maxSearch - minSearch);
                var lastQ = full.LastIndexOf("? ", maxSearch, maxSearch - minSearch);
                var bestPunct = Math.Max(lastDot, Math.Max(lastExcl, lastQ));
                if (bestPunct > (int)(budget * 0.65))
                {
                    cut = bestPunct + 1;
                }
            }
        }

        // 3. Fallback: word boundary before budget
        if (cut <= 0)
        {
            cut = full.LastIndexOf(' ', maxSearch, maxSearch);
            if (cut <= 0)
                cut = maxSearch;
        }

        var top = full.Substring(0, cut).Trim();
        var bottom = full.Substring(cut).Trim();

        // Avoid leaving a tiny orphan word (< 4 chars) dangling at the end of DescriptionTop
        var lastSpace = top.LastIndexOf(' ');
        if (lastSpace > 0 && (top.Length - lastSpace - 1) < 4 && lastSpace > (budget * 0.65))
        {
            bottom = top.Substring(lastSpace + 1) + " " + bottom;
            top = top.Substring(0, lastSpace).TrimEnd();
        }

        // Avoid leaving a tiny orphan word (< 4 chars) as the first word of DescriptionBottom before a newline
        var firstNewlineInBottom = bottom.IndexOf('\n');
        if (firstNewlineInBottom > 0 && firstNewlineInBottom < 5)
        {
            top = top + " " + bottom.Substring(0, firstNewlineInBottom).Trim();
            bottom = bottom.Substring(firstNewlineInBottom + 1).TrimStart();
        }

        if (string.IsNullOrWhiteSpace(bottom))
        {
            item.MinTopHeight = 0;
            item.SetDescriptionSplit(top, null);
        }
        else
        {
            item.MinTopHeight = available;
            item.SetDescriptionSplit(top, bottom);
        }
    }

    private async void OnRecommendationTapped(object sender, TappedEventArgs e)
        => await NavigateToRelatedItem(e.Parameter as IDetailsPageArgs);

    private async void OnRelatedCardTapped(object sender, TappedEventArgs e)
    {
        var item = (sender as VisualElement)?.BindingContext as IDetailsPageArgs;
        if (item != null)
            await NavigateToRelatedItem(item);
    }

    private async Task NavigateToRelatedItem(IDetailsPageArgs item)
    {
        try
        {
            if (item == null || item.Id <= 0)
                return;
            var animeMode = item.Type != RelatedItemType.Manga;
            var args = new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, null, null)
            {
                AnimeMode = animeMode,
                Source = PageIndex.PageAnimeDetails,
                SourceTabIndex = Vm.DetailsPivotSelectedIndex
            };
            MauiDetailsNavigationHandoff.Set(args);
            var title = Uri.EscapeDataString(item.Title ?? string.Empty);
            var route = animeMode
                ? $"animedetails?id={item.Id}&title={title}"
                : $"animedetails?id={item.Id}&title={title}&manga=true";
            await Shell.Current.GoToAsync(route);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnRecommendationTapped failed: " + ex.GetType().Name);
        }
    }

    private void OnReviewMoreClicked(object sender, EventArgs e)
    {
        try
        {
            // CommandParameter carries the review instance when tapped from Button,
            // or BindingContext carries it when tapped from the Review Label.
            var review = (sender as Button)?.CommandParameter as AnimeReviewData
                         ?? (sender as Element)?.BindingContext as AnimeReviewData;
            if (review != null && review.ReviewToggleVisible)
                review.IsExpanded = !review.IsExpanded;
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnReviewMoreClicked failed: " + ex.GetType().Name);
        }
    }

    private async void OnStatusClicked(object sender, EventArgs e)
    {
        try
        {
            // Remember where the hero was: the status change re-lays-out the content and the
            // ScrollView clamps ScrollY (often to 0) before this handler runs, so use the cached
            // pre-press position instead of the (already lost) PageScroll.ScrollY.
            var heroScrollY = Math.Clamp(_lastHeroScrollY, 0, Math.Max(0, HeroCollapseRange));

            var options = new[]
            {
                AnimeStatus.Watching, AnimeStatus.Completed, AnimeStatus.OnHold,
                AnimeStatus.Dropped, AnimeStatus.PlanToWatch
            };
            var rows = options.Select(status => new OptionsSheetItem(
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false),
                "icon_status")).ToList();

            // Removal lives here rather than only in the overflow because this is the one control that
            // already says where the entry stands. Offered only while there is something to remove:
            // AddAnimeVisibility is the flag for "not on the list", so the row is added when it is
            // down, and an entry that was never added has nothing to take off.
            if (!Vm.AddAnimeVisibility)
                rows.Add(new OptionsSheetItem("Remove from list", "icon_list",
                    // action, not command: Choose runs a row's Command and then reports the row as
                    // chosen, so a row carrying the command AND being dispatched by label here ran the
                    // removal twice and the confirmation came back up a second time. Action is checked
                    // first and is the only one, so this row does exactly one thing.
                    action: () => Vm.RemoveAnimeCommand?.Execute(null),
                    destructive: true));

            var choice = await OptionsSheetHost.PickAsync("Set status", null, rows);
            if (string.IsNullOrEmpty(choice))
            {
                RestoreHeroScroll(heroScrollY);
                return;
            }

            var index = Array.IndexOf(options.Select(status =>
                MALPlus.XShared.Utils.Utilities.StatusToString((int)status, !Vm.AnimeMode, false)).ToArray(), choice);
            if (index < 0)
            {
                RestoreHeroScroll(heroScrollY);
                return;
            }

            // Off the list there is no entry behind ChangeStatus, which writes straight onto the
            // library item. Setting a status is a decision to start following the entry, so it is put
            // on the list first, exactly as the stepper's plus does, and only then given that status.
            if (Vm.AddAnimeVisibility)
            {
                // Awaited, which is the whole point. AddAnimeCommand is async void: checked without
                // waiting, this raced the add and ChangeStatus lost, because the add finishes by
                // sending its own update with Settings.DefaultStatusAfterAdding, which is Plan to
                // watch. Choosing "On hold" from an entry that was not on the list landed on Plan to
                // watch every time for that reason and nothing else.
                if (!await Vm.AddToListAsync())
                {
                    RestoreHeroScroll(heroScrollY);
                    return;
                }
            }

            if (options[index] == AnimeStatus.Completed && Vm.IsRewatching)
            {
                await Vm.CompleteRewatchAsync();
                RestoreHeroScroll(heroScrollY);
                return;
            }

            Vm.ChangeStatus(options[index]);
            // The sheet closing and status mutation both re-lay-out the content and can clamp
            // ScrollY, so restore the hero's pre-press position after the mutation runs.
            RestoreHeroScroll(heroScrollY);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnStatusClicked failed: " + ex.GetType().Name);
        }
    }

    private async void OnScoreClicked(object sender, EventArgs e)
    {
        try
        {
            // Remember where the hero was before the score change re-lays-out the content (use the
            // cached pre-press position; PageScroll.ScrollY is already clamped by the time we run).
            var heroScrollY = Math.Clamp(_lastHeroScrollY, 0, Math.Max(0, HeroCollapseRange));

            var rows = Enumerable.Range(0, 11)
                .Select(score => new OptionsSheetItem(score == 0 ? "0 (clear)" : score.ToString(), "icon_score"))
                .Reverse()
                .ToArray();
            var choice = await OptionsSheetHost.PickAsync("Set score", null, rows);
            // The sheet opening re-lays-out the content and clamps ScrollY to 0, so restore the
            // hero's position on the way out (even on cancel) from the cached pre-press value.
            RestoreHeroScroll(heroScrollY);
            if (string.IsNullOrEmpty(choice))
                return;
            var number = choice.Split(' ')[0];
            if (int.TryParse(number, out var score))
                Vm.ChangeScoreCommand.Execute(score.ToString());
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnScoreClicked failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Puts the hero back where it was after a status/score/favourite change. The mutation
    ///     re-lays-out the content and the ScrollView clamps ScrollY (often to 0) before any
    ///     handler runs, so the pre-press position comes from the cached <see cref="_lastHeroScrollY" />,
    ///     not from PageScroll.ScrollY. The scroll is restored on the next dispatcher pass, once the
    ///     new content height is known, and the collapse is re-asserted from it.
    /// </summary>
    private void RestoreHeroScroll(double heroScrollY)
    {
        if (PageScroll == null || heroScrollY <= 0)
            return;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () =>
        {
            if (PageScroll == null)
                return;
            var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
            var target = Math.Clamp(heroScrollY, 0, Math.Max(maxScroll, HeroCollapseRange));
            if (Math.Abs(PageScroll.ScrollY - target) > 1)
                _ = SafeScrollToAsync(PageScroll, 0, target, false);
            ApplyHeroState(target);
        });
    }

/// <summary>
    /// The old client let you type the watched count straight into the flyout; the model still
    /// carries WatchedEpsInput and ChangeWatchedEps for it, only the input surface was missing.
    /// </summary>
    private async void OnEpisodesCounterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null)
                return;

            int.TryParse(vm.MyEpisodesBind?.Split('/')[0], out var current);
            int.TryParse(vm.MyEpisodesBind?.Split('/').LastOrDefault(), out var max);

            var entered = await OptionsSheetHost.PromptAsync(
                vm.AnimeMode ? "Episodes watched" : "Chapters read",
                max > 0 ? $"Max {max}" : string.Empty,
                current.ToString(),
                max > 0 ? $"Max {max}" : string.Empty,
                maxLength: 6);

            if (entered == null)
                return;

            // An empty field clears the count, which is what the prompt says it does, so it is read as
            // zero rather than ignored. Anything that is not a number is ignored instead of being pushed
            // at the model, which used to be the only thing that could come back.
            vm.WatchedEpsInput = int.TryParse(entered.Trim(), out var watched) ? watched.ToString() : "0";
            vm.ChangeWatchedCommand.Execute(null);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPlus OnEpisodesCounterTapped failed: " + ex.GetType().Name);
        }
    }

    private void OnTrailerClicked(object sender, EventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(Vm.TrailerUrl))
                return;
            ShowVideoOverlay(Vm.TrailerUrl);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnTrailerClicked failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     The synopsis is capped at four lines with a Show more underneath. Same reason as the
    ///     moreinfo note: the full text is printed by nobody on purpose, it just pushes the rest of
    ///     the tab below a wall of MAL Rewrite prose.
    /// </summary>
    private void OnSynopsisTapped(object sender, TappedEventArgs e)
    {
        Vm?.SetSynopsisExpanded();
    }

    /// <summary>
    ///     Expands the moreinfo note in place. The preview is capped at two lines because Tenrai's
    ///     field is AniDB's note dump: on a long show it is pages of crossover trivia and schedule
    ///     history that nobody wants pushed in front of them unasked.
    /// </summary>
    private void OnMoreInfoTapped(object sender, TappedEventArgs e)
    {
        Vm?.SetMoreInfoExpanded();
    }

    /// <summary>
    ///     An off-site reference chip. MAL is a list, not a browser, so these leave the app rather
    ///     than try to render inside it.
    /// </summary>
    private async void OnExternalLinkTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not string url || string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(url);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnExternalLinkTapped failed: " + ex.GetType().Name);
        }
    }

    private async void OnOpEdTapped(object sender, TappedEventArgs e)
        => await ResolveOpEdAsync(e.Parameter as string);

    /// <summary>
    ///     The row's own command, so the extracted rows share this handler with the rows that used to
    ///     own it themselves.
    /// </summary>
    /// <remarks>
    ///     Held in a field rather than built on each read: an inline RelayCommand leaves the delegate
    ///     with nothing rooting it and Execute becomes a silent no-op that still answers CanExecute
    ///     true, which is a row that highlights and does nothing.
    /// </remarks>
    public ICommand OpEdRowCommand => _opEdRowCommand ?? (_opEdRowCommand =
        new Command<string>(async text => await ResolveOpEdAsync(text)));

    private ICommand _opEdRowCommand;

    private async Task ResolveOpEdAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Vm == null)
            return;
        try
        {
            var isOp = Vm.OPs.Contains(text);
            var sequence = AnimeThemesHelper.ParseSequence(text);
            var song = AnimeThemesHelper.ExtractOpEdSong(text);
            var query = AnimeThemesHelper.BuildOpEdSearchQuery(text);
            var entryId = Vm.Id;

            var request = new ThemeRequest(entryId, isOp, sequence, query, song, text, Vm.OpEdThemes);
            _currentThemeRequest = request;
            _themeFallbackAttempted = false;
            HideFallbackNotice();
            ShowVideoLoading();

            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={entryId} reason={resolution.Reason}");
                HideVideoLoading();
                await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                if (resolution.IsFallback)
                    ShowFallbackNotice(resolution.Source);
                ShowVideoOverlay(resolution.Url);
                return;
            }

            HideVideoLoading();
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(
                new Uri("https://www.youtube.com/results?search_query=" +
                        System.Net.WebUtility.UrlEncode(query)));
        }
        catch (Exception ex)
        {
            HideVideoLoading();
            MALPlus.Services.AppLog.Warn("Themes", "ResolveOpEdAsync: " + ex.GetType().Name);
        }
    }

    private void OnCharacterItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.Count == 0)
            return;
        var id = ResolveCharacterId(e.CurrentSelection[0]);
        ClearSenderSelection(sender);
        if (id > 0)
            NavigateToCharacter(id);
    }

    // All three CollectionViews (CharactersList, MangaCharactersList, StaffList) are now
    // BindableLayouts to avoid WinUI 3 ItemsRepeater crashes with dynamic HeightRequest.
    // Taps are handled via TapGestureRecognizer in the templates instead of SelectionChanged.
    private void OnMangaCharacterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as MangaCharacterCard)
                       ?? (sender as BindableObject)?.BindingContext as MangaCharacterCard;
            var id = ResolveStringId(card?.Id);
            if (id > 0)
                _ = NavigateToCharacter(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnMangaCharacterTapped: " + ex.Message);
        }
    }

    // CharactersList (anime) is now a BindableLayout to avoid the same WinUI 3 crash.
    private void OnAnimeCharacterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as AnimeCharacterCard)
                       ?? (sender as BindableObject)?.BindingContext as AnimeCharacterCard;
            var id = ResolveStringId(card?.AnimeCharacter?.Data?.Id);
            if (id > 0)
                _ = NavigateToCharacter(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnAnimeCharacterTapped: " + ex.Message);
        }
    }

    // StaffList is now a FlexLayout+BindableLayout to avoid the same WinUI 3 crash.
    private void OnStaffItemTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var card = (e?.Parameter as StaffCard)
                       ?? (sender as BindableObject)?.BindingContext as StaffCard;
            var id = ResolveStringId(card?.Id);
            if (id > 0)
                _ = NavigateToStaff(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnStaffItemTapped: " + ex.Message);
        }
    }

private async void OnJapaneseVoiceClicked(object sender, EventArgs e)
    {
        try
        {
            if (TryGetNavigationId((sender as ImageButton)?.CommandParameter, out var id))
                await Shell.Current.GoToAsync($"staff?id={id}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPlus OnJapaneseVoiceClicked failed: " + ex.Message);
        }
    }

    private async void OnJapaneseVoiceTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (TryGetNavigationId(e?.Parameter, out var id))
                await Shell.Current.GoToAsync($"staff?id={id}");
            else if (sender is BindableObject bo && bo.BindingContext is AnimeCharacterCard card &&
                     TryGetNavigationId(card?.JapaneseVoice?.Data?.Id, out var cardStaffId))
                await Shell.Current.GoToAsync($"staff?id={cardStaffId}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("MALPLUS OnJapaneseVoiceTapped: " + ex.Message);
        }
    }

    private void OnSeeAllCharactersClicked(object sender, EventArgs e) => _ = SelectTabAsync(6, 1);
    private void OnSeeAllStaffClicked(object sender, EventArgs e) => _ = SelectTabAsync(7, 1);

    private static int ResolveCharacterId(object item) => item switch
    {
        AnimeCharacterCard card => ResolveStringId(card.AnimeCharacter?.Data?.Id),
        MangaCharacterCard mangaCard => ResolveStringId(mangaCard.Id),
        _ => 0
    };

    private static int ResolveStaffId(object item) => item switch
    {
        StaffCard card => ResolveStringId(card.Id),
        _ => 0
    };

    private static int ResolveStringId(string value) => int.TryParse(value, out var id) ? id : 0;

    private static void ClearSenderSelection(object sender)
    {
        if (sender is CollectionView collectionView)
            collectionView.SelectedItem = null;
    }

    private static async Task NavigateToCharacter(int id)
    {
        try
        {
            await Shell.Current.GoToAsync($"character?id={id}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPlus character nav failed: " + ex.Message);
        }
    }

    private static async Task NavigateToStaff(int id)
    {
        try
        {
            await Shell.Current.GoToAsync($"staff?id={id}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPlus staff nav failed: " + ex.Message);
        }
    }

    private void OnMangaAuthorTapped(object sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is AnimeDetailsPageViewModel.MangaAuthorProfile author && author.Id > 0)
            _ = NavigateToStaff(author.Id);
    }

    private async void OnMangaAuthorWorkTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if ((sender as BindableObject)?.BindingContext is not AnimeLightEntry work || work.Id <= 0)
                return;
            var args = new AnimeDetailsPageNavigationArgs(work.Id, work.Title, null, null, null)
            {
                AnimeMode = work.IsAnime
            };
            await Shell.Current.GoToAsync("details", new Dictionary<string, object> { ["Args"] = args });
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPlus author work nav failed: " + ex.Message);
        }
    }

    private static bool TryGetNavigationId(object value, out int id)
    {
        if (value is int numericId)
        {
            id = numericId;
            return id > 0;
        }
        return int.TryParse(value as string, out id) && id > 0;
    }

    private WebView VideoWebView => _videoWebView ??= EnsureVideoWebView();

    /// <summary>
    ///     URL handed to ExoPlayer, kept so a playback failure can fall back to the WebView with the
    ///     same file instead of leaving a black rectangle.
    /// </summary>
    private string _directMediaUrl;

    private WebView EnsureVideoWebView()
    {
        if (_videoWebView != null)
            return _videoWebView;

            _videoWebView = new WebView
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                BackgroundColor = Colors.Black
            };
            // Spans rows 0 and 1, so it covers the WHOLE overlay instead of only the area below
            // the button row. Row 0 is left empty precisely so the buttons can float over the
            // video; sizing the video to row 1 left a dead band across the top of the picture.
            Grid.SetRow(_videoWebView, 0);
            Grid.SetRowSpan(_videoWebView, 2);
            _videoWebView.ZIndex = 1;
#if WINDOWS
            VideoWebViewHelper.AttachWindowsMediaBehavior(_videoWebView);
#endif
            VideoOverlay.Add(_videoWebView);
#if ANDROID
        _videoWebView.HandlerChanged += OnVideoWebViewHandlerChanged;
        // Adding the view can make MAUI attach the handler immediately, and HandlerChanged does not
        // fire again for a handler that is already there. Configuring only from that event is why the
        // chrome client was sometimes never installed and the player reported nothing: no logging, no
        // error reporting, and a refused file looked like a broken screen. The handler is therefore
        // configured here as well, which is harmless when the event still arrives and the only thing
        // that works when it does not.
        try
        {
            VideoWebViewHelper.ConfigurePlatformView(
                _videoWebView.Handler?.PlatformView as global::Android.Views.View);
        }
        catch
        {
        }
#endif
        return _videoWebView;
    }

    /// <summary>
    ///     One overlay, two players, and this is the only place that decides between them.
    ///
    ///     Direct media (AnimeThemes WebM) goes to ExoPlayer through <see cref="NativeVideoView"/>,
    ///     which finally gives a real scrub bar, a play button that agrees with what you can hear,
    ///     a start that does not wait on preload='auto', and a stop that actually silences it.
    ///     YouTube, the OP/ED search results page and the YouTube fallback stay on the WebView,
    ///     because a watch page is HTML with an iframe and ExoPlayer cannot load one.
    ///
    ///     MAUI 11 RC1 ships no MediaElement at all, which is why this is a hand written handler
    ///     over AndroidX Media3 rather than the built in control.
    /// </summary>
    private void ShowVideoOverlay(string url)
    {
        try
        {
            if (VideoOverlay == null || string.IsNullOrWhiteSpace(url))
                return;
            VideoWebViewHelper.BackHandler = OnVideoBackPressed;
            MainActivity.ArmVideoBackCallback();
            OrientationPolicy.SetVideoActive(true);
            VideoOverlay.IsVisible = true;
            VideoOverlayInsets.ExtendUnderBars(VideoOverlay);
            VideoOverlayInsets.Apply(OverlayControls, null);
            SetSystemBars(true);

            StopDirectMedia();
            var webView = EnsureVideoWebView();
            webView.IsVisible = true;
            VideoWebViewHelper.AttachDesktopAutoHideControls(VideoOverlay, OverlayControls, webView);
            VideoWebViewHelper.ShowDesktopControlsTemporarily(OverlayControls);
            VideoWebViewHelper.ActivePlatformWebView = webView.Handler?.PlatformView as global::Android.Webkit.WebView;
            VideoWebViewHelper.Resume(webView.Handler?.PlatformView as global::Android.Views.View);

            // Only when this theme is asked for right after the last one was. Tapping down the list
            // spends the origin's per-IP allowance in a burst and the refusals start at the third
            // theme; a single theme opened normally is never delayed.
            var delay = VideoWebViewHelper.BurstDelay();
            if (delay <= TimeSpan.Zero)
            {
                _currentVideoUrl = url;
                VideoWebViewHelper.LoadSource(webView, url);
                return;
            }

            _pendingBurstUrl = url;
            _currentVideoUrl = url;
            ShowVideoLoading();
            _ = PlayAfterBurstAsync(url, delay);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "ShowVideoOverlay: " + ex);
        }
    }

    /// <summary>
    ///     Waits out a burst and then plays, giving up quietly if the overlay is gone or the reader
    ///     has already moved on to another theme.
    /// </summary>
    private async Task PlayAfterBurstAsync(string url, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay);
            if (VideoOverlay == null || !VideoOverlay.IsVisible || _pendingBurstUrl != url)
                return;
            _pendingBurstUrl = null;
            var webView = EnsureVideoWebView();
            VideoWebViewHelper.Resume(webView.Handler?.PlatformView as global::Android.Views.View);
            VideoWebViewHelper.LoadSource(webView, url);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "PlayAfterBurst: " + ex.GetType().Name);
        }
    }

    private string _pendingBurstUrl;

    /// <summary>
    ///     How many times a refused theme has been asked for again, so one stubborn file cannot hold the
    ///     overlay open and a temporary refusal recovers by itself.
    /// </summary>
    private readonly VideoRetryPolicy _videoRetry = new();

    private ThemeRequest _currentThemeRequest;
    private bool _themeFallbackAttempted;
    private CancellationTokenSource _fallbackNoticeCts;

    private string _currentVideoUrl;

    private void ShowFallbackNotice(ThemeSource source)
    {
        if (FallbackNotice == null)
            return;
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = new CancellationTokenSource();
        var token = _fallbackNoticeCts.Token;
        FallbackNotice.Text = source == ThemeSource.YouTubeSearch
            ? "AnimeThemes is unavailable. Showing YouTube search results."
            : "AnimeThemes is unavailable. Using YouTube instead.";
        FallbackNotice.IsVisible = true;
        _ = HideFallbackNoticeAfterDelayAsync(token);
    }

    private async Task HideFallbackNoticeAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(5000, token);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!token.IsCancellationRequested && FallbackNotice != null)
                    FallbackNotice.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HideFallbackNotice()
    {
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = null;
        if (FallbackNotice != null)
            FallbackNotice.IsVisible = false;
    }

    private async Task FallbackToYouTubeAsync(string reason)
    {
        if (_themeFallbackAttempted || _currentThemeRequest == null)
            return;
        _themeFallbackAttempted = true;
        MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={_currentThemeRequest.MalId} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(_currentThemeRequest, _currentVideoUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            MALPlus.Services.AppLog.Warn("Themes", $"alternative malId={_currentThemeRequest.MalId} reason={alternative.Reason}");
            ShowVideoOverlay(alternative.Url);
            return;
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(_currentThemeRequest, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            HideVideoLoading();
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return;
        }

        if (!string.IsNullOrEmpty(resolution.Url))
        {
            if (resolution.IsFallback)
                ShowFallbackNotice(resolution.Source);
            ShowVideoOverlay(resolution.Url);
            return;
        }

        HideVideoLoading();
        await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(
            new Uri("https://www.youtube.com/results?search_query=" +
                    System.Net.WebUtility.UrlEncode(_currentThemeRequest.Query)));
    }

    /// <summary>
    ///     A theme was refused. Asked for again after a wait, up to a point, and then left alone: the
    ///     origin's refusals are a full budget rather than a broken file, and stopping at the first one
    ///     is what left the ninth theme dead on a black splash.
    /// </summary>
    private void OnVideoPlaybackError(string url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                url = _currentVideoUrl;
            if (string.IsNullOrWhiteSpace(url) || url != _currentVideoUrl)
                return;

            _videoRetry.NoteFailed(url);
            var delay = _videoRetry.DelayFor(url);
            if (!delay.HasValue)
            {
                if (VideoWebViewHelper.IsDirectMedia(url))
                {
                    _ = FallbackToYouTubeAsync($"webview:{url}");
                    return;
                }

                MALPlus.Services.AppLog.Warn("Themes", "giving up on " + url);
                HideVideoLoading();
                return;
            }

            // Only for a retry the reader is still waiting on. ShowVideoLoading reopens the overlay, so
            // calling it after the overlay was closed put a spinner back over a video already dismissed.
            if (VideoOverlay == null || !VideoOverlay.IsVisible)
                return;

            global::Android.Util.Log.Warn("MALPlus Video",
                $"refused, retrying in {delay.Value.TotalSeconds}s: {url}");
            ShowVideoLoading();
            CancelPendingRetries();
            _retryTokenSource = new CancellationTokenSource();
            var token = _retryTokenSource.Token;
            _ = RetryVideoAsync(url, delay.Value, token);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "OnVideoPlaybackError: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Stops any retry that has not fired yet.
    /// </summary>
    /// <remarks>
    ///     A retry scheduled for a theme the reader has already left is worse than no retry: it waits out
    ///     its delay and then puts that theme back on screen by itself, which is what left the loading
    ///     spinner showing over a video that had been dismissed.
    /// </remarks>
    private void CancelPendingRetries()
    {
        try
        {
            _retryTokenSource?.Cancel();
            _retryTokenSource?.Dispose();
        }
        catch
        {
        }

        _retryTokenSource = null;
        _pendingBurstUrl = null;
    }

    private CancellationTokenSource _retryTokenSource;

    private void OnVideoPlaybackStarted(string url)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(url) && url == _currentVideoUrl)
                _videoRetry.NotePlaying(url);
        }
        catch
        {
        }
    }

    private async Task RetryVideoAsync(string url, TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token);
            // Everything has to still line up: the reader may have closed the overlay, moved to another
            // theme, or left the page entirely while this was waiting.
            if (token.IsCancellationRequested || VideoOverlay == null || !VideoOverlay.IsVisible ||
                _currentVideoUrl != url)
                return;
            var webView = EnsureVideoWebView();
            VideoWebViewHelper.Resume(webView.Handler?.PlatformView as global::Android.Views.View);
            VideoWebViewHelper.LoadSource(webView, url);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "RetryVideo: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Starts direct media on ExoPlayer immediately, and nothing checks the file first.
    /// </summary>
    /// <remarks>
    ///     A probe was tried here, asking for a kilobyte with a range header to discover a refusal
    ///     cheaply. It was wrong twice over: the Range header is a restricted one and has to be set with
    ///     AddRange, so the request either threw or, when the header went ignored, downloaded the whole
    ///     file it was supposed to sample. Either way playback stopped for reasons unrelated to the
    ///     file, and the themes that used to play stopped playing.
    ///     <para>
    ///     So the source is asked once, by the player, which is the one client that needs the answer.
    ///     A refusal surfaces as a player error and is retried from <see cref="OnDirectVideoFailed"/>,
    ///     which is the only place that answers one.
    ///     </para>
    /// </remarks>
    private void StartDirectMedia(string url)
    {
        var player = DirectVideoPlayer;
        if (player == null)
            return;
        _directMediaUrl = url;
        if (_videoWebView != null)
            _videoWebView.IsVisible = false;
        player.IsVisible = true;
        player.Source = url;
    }

    /// <summary>
    ///     ExoPlayer could not play the file. Asks the source again before treating it as final,
    ///     because the refusals here are a moment and not a verdict.
    /// </summary>
    /// <remarks>
    ///     The origin refuses bursts. One file answered 206, then 503 twice, then 206 twice across a
    ///     handful of requests minutes apart, so a 503 on the third theme in a row is not that theme
    ///     being broken, it is the source being unhappy at that instant, and asking again a couple of
    ///     seconds later gets the file. Reporting it as final instead is what made playback stop after
    ///     two.
    ///     <para>
    ///     The waits are seconds rather than the 700/1400ms this first used. A refusal means the
    ///     budget is spent, and retrying inside that window spends it again: each early retry is one
    ///     more request against the same exhausted allowance, which is what turned a hiccup into
    ///     playback that never recovers.
    ///     </para>
    ///     <para>
    ///     Nothing falls back to the WebView player for a direct file. That fallback was the answer to
    ///     a codec the device cannot read, which is a real thing on some hardware, but it was also
    ///     firing on every refusal —and a refusal is what the retry above is for. Letting it through
    ///     meant the old WebView player and its white flash replacing playback the moment the source
    ///     blinked.
    ///     </para>
    /// </remarks>
    private void OnDirectVideoFailed(object sender, string reason)
    {
        var url = _directMediaUrl;
        if (string.IsNullOrWhiteSpace(url))
            return;

        MALPlus.Services.AppLog.Warn("Themes", $"direct playback failed malId={(_currentThemeRequest?.MalId ?? 0)} reason={reason}");

        if (reason.IndexOf("BAD_HTTP_STATUS", StringComparison.Ordinal) >= 0 && RetryDirectMedia(url))
            return;

        _directMediaUrl = null;
        _ = FallbackToYouTubeAsync($"direct:{reason}");
    }

    /// <summary>
    ///     How many times each URL has been asked again, so one stubborn file cannot loop forever and
    ///     a refusal does not spend the origin's budget twice for the same theme.
    /// </summary>
    private readonly Dictionary<string, int> _directMediaRetries = new();

    /// <summary>
    ///     The URL a retry is waiting to serve, kept apart from <see cref="_directMediaUrl"/> on purpose.
    ///     Stopping the player clears the current URL, and the pending retry has to outlive that or it
    ///     would cancel itself before it ever fired.
    /// </summary>
    private string _pendingRetryUrl;

    private bool RetryDirectMedia(string url)
    {
        var attempts = _directMediaRetries.TryGetValue(url, out var seen) ? seen : 0;
        if (attempts >= 2)
            return false;
        _directMediaRetries[url] = attempts + 1;

        // Seconds, not the 700/1400ms this started with. The origin refuses bursts, so arriving while
        // the previous refusal is still settling spends the budget again and earns another refusal.
        var wait = TimeSpan.FromSeconds(2 + 2 * attempts);
        _pendingRetryUrl = url;
        global::Android.Util.Log.Warn("MALPlus Video",
            $"direct media retry {attempts + 1} in {wait.TotalSeconds}s: {url}");
        StopDirectMedia();
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Task.Delay(wait);
            // The reader may have moved on or closed the overlay while waiting, and a newer retry
            // for another theme supersedes this one.
            if (VideoOverlay == null || !VideoOverlay.IsVisible || _pendingRetryUrl != url)
                return;
            _pendingRetryUrl = null;
            _directMediaUrl = url;
            DirectVideoPlayer.IsVisible = true;
            DirectVideoPlayer.Source = url;
        });
        return true;
    }

    private void OnDirectControllerVisibilityChanged(object sender, bool visible)
    {
        if (OverlayControls == null)
            return;
        OverlayControls.InputTransparent = !visible;
        OverlayControls.Opacity = visible ? 1 : 0;
    }

    private void StopDirectMedia()
    {
        // Closing is also the end of any retry that has not fired yet, and of the record of what was
        // playing. Without both, a scheduled retry survives the close, reopens the overlay by itself a
        // few seconds later and puts a spinner over a video the reader already dismissed.
        CancelPendingRetries();
        _currentVideoUrl = null;
        if (OverlayControls != null)
        {
            OverlayControls.InputTransparent = false;
            OverlayControls.Opacity = 1;
        }
        var player = DirectVideoPlayer;
        _directMediaUrl = null;
        if (player == null)
            return;
        try
        {
            // Source = null makes the handler Stop and Release, which is what guarantees the audio
            // is gone. Pause alone would leave the track running behind the closed overlay.
            player.IsPlaying = false;
            player.Source = null;
            player.IsVisible = false;
        }
        catch (Exception)
        {
        }
    }

    private void ShowVideoLoading()
    {
        try
        {
            if (VideoOverlay == null)
                return;
        var webView = EnsureVideoWebView();
        VideoOverlay.IsVisible = true;
        VideoOverlayInsets.ExtendUnderBars(VideoOverlay);
        VideoWebViewHelper.Resume(webView.Handler?.PlatformView as global::Android.Views.View);
        VideoWebViewHelper.LoadLoadingHtml(webView);
        SetSystemBars(true);
        }
        catch { }
    }

    /// <summary>
    ///     Tears the overlay down, and this is where the "the music keeps playing after I close it"
    ///     bug lived. Setting Source = null unloads the WebView's document but does not stop what
    ///     is already playing inside it, and a quick close gesture races that unload entirely. The
    ///     media has to be paused explicitly first, and only then pointed at about:blank, which
    ///     tears the document down rather than just navigating it. The native side is paused and
    ///     stopped too, so either player goes quiet.
    /// </summary>
private void HideVideoLoading()
    {
        try
        {
            HideFallbackNotice();
            VideoOverlayInsets.RestoreUnderBars(VideoOverlay);
            // Leaving full screen is part of closing, not something to remember: an overlay that went
            // away while the activity was still landscape left the whole app sideways.
            FullscreenVideo.Exit();
            OrientationPolicy.SetVideoActive(false);
            VideoWebViewHelper.ActivePlatformWebView = null;
            if (VideoOverlay != null && VideoOverlay.IsVisible)
            {
                VideoWebViewHelper.BackHandler = null;
                MainActivity.DisarmVideoBackCallback();
                StopDirectMedia();
                if (_videoWebView != null)
                {
                    VideoWebViewHelper.StopMediaAndClear(_videoWebView);
                    _videoWebView.IsVisible = false;
                }
                VideoOverlay.IsVisible = false;
                SetSystemBars(false);
            }
        }
        catch { }
    }


    private async void OnRandomFiltersTapped(object sender, TappedEventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try
        {
            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            await RandomDiscoveryService.EditFilterAsync(isManga);
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS RandomFilters failed: " + ex.Message);
        }
        finally
        {
            _randomBusy = false;
        }
    }

    private async void OnRandomRerollTapped(object sender, TappedEventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try
        {
            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            if (Vm != null)
                Vm.LoadingGlobal = true;

            var item = await RandomDiscoveryService.PickRandomAsync(isManga, excludeId: _initializedId);
            if (item == null)
            {
                if (Vm != null)
                    Vm.LoadingGlobal = false;
                await OptionsSheetHost.ConfirmAsync("", "Nothing matched those filters.", "OK");
                return;
            }

            AnimeTitle = item.Title ?? string.Empty;
            InitialTabIndex = 0;
            _lastTabIndex = 0;
            MalId = item.Id.ToString();
        }
        catch (Exception ex)
        {
            if (Vm != null)
                Vm.LoadingGlobal = false;
            Console.WriteLine("MALPLUS RandomReroll failed: " + ex.Message);
        }
        finally
        {
            _randomBusy = false;
        }
    }

    private async void OnDesktopBackClicked(object sender, EventArgs e)
    {
        try
        {
            if (Navigation?.NavigationStack?.Count > 1)
                await Navigation.PopAsync();
            else
                await Shell.Current.GoToAsync("..");
        }
        catch { }
    }

    private void CloseVideoOverlay(object sender, EventArgs e)
    {
        if (FullscreenVideo.IsActive)
        {
            if (VideoWebViewHelper.TryExitCustomView())
                return;
            FullscreenVideo.Exit();
            return;
        }
        HideVideoLoading();
    }

    /// <summary>
    ///     Opens the list filtered by the genre or studio of the chip that was tapped.
    ///     <para>
    ///     It goes to the "animelist" route rather than the "///anime" section on purpose. A section
    ///     route pops back down to the section root, so Back had nothing to return to and closed the
    ///     app; a registered route is pushed, and Back lands on this entry again.
    ///     </para>
    ///     <para>
    ///     Themes such as "Ensemble Cast" have no genre id and therefore no list to open, which is
    ///     why they are not navigable and never reach this handler.
    ///     </para>
    /// </summary>
    private async void OnChipTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if ((sender as Border)?.BindingContext is not DetailChipViewModel chip || !chip.IsNavigable)
                return;

            var mode = chip.Genre.HasValue
                ? (int)AnimeListWorkModes.AnimeByGenre
                : (int)AnimeListWorkModes.AnimeByStudio;
            var type = chip.Genre.HasValue
                ? chip.Genre.Value.ToString()
                : chip.Studio?.ToString() ?? string.Empty;

            await Shell.Current.GoToAsync(
                $"animelist?mode={mode}&type={Uri.EscapeDataString(type)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS OnChipTapped failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Back gesture / back button while the player is up closes it and cancels navigation, so
    ///     the swipe drops you back onto the details page instead of leaving the entry. Neither a
    ///     SwipeGestureRecognizer (the WebView child eats the drag) nor Page.BackButtonPressed
    ///     (not in MAUI 7) works: this is routed through MainActivity.OnBackPressed.
    /// </summary>
    private bool OnVideoBackPressed()
    {
        if (VideoOverlay == null || !VideoOverlay.IsVisible)
            return false;
        HideVideoLoading();
        return true;
    }

    private void OnTabButtonClicked(object sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string parameter && int.TryParse(parameter, out var tabIndex))
        {
            var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
            _ = SelectTabAsync(tabIndex, direction);
        }
    }

#if DEBUG
    internal Task SelectTabForSmokeAsync(int tabIndex)
    {
        var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
        return SelectTabAsync(tabIndex, direction);
    }

    internal bool IsTabVisibleForSmoke(int tabIndex) => IsTabVisible(tabIndex);

    internal Task ScrollHeroForSmokeAsync(double y) =>
        PageScroll != null ? SafeScrollToAsync(PageScroll, 0, y, false) : Task.CompletedTask;

    internal double GetPageScrollYForSmoke() => PageScroll?.ScrollY ?? 0;
#endif

    private void OnTabTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not string parameter || !int.TryParse(parameter, out var tabIndex))
            return;
        var direction = Vm != null && tabIndex >= Vm.DetailsPivotSelectedIndex ? 1 : -1;
        _ = SelectTabAsync(tabIndex, direction);
    }

    private bool IsTabWarm(int tabIndex)
    {
        if (Vm == null) return false;
        switch (tabIndex)
        {
            // The OP/ED tab rides on the details payload, so it is warm exactly when Overview is.
            case 2: return Vm.DetailsLoaded || Vm.DetailsRowsLoaded;
            case 1: return Vm.EpisodesLoaded;
            case 3: return Vm.ReviewsLoaded;
            case 4: return Vm.RecommendationsLoaded;
            case 5: return Vm.RelatedLoaded;
            case 6:
            case 7: return Vm.CharactersLoaded;
            default: return true;
        }
    }

    /// <summary>
    ///     Memory breadcrumb. The details page used to sit at ~900MB RSS on a long-runner and we
    ///     need to tell apart the three things that can dominate it: decoded artwork (Android
    ///     graphics), the managed heap (which lives in NATIVE memory under Mono/AOT, so it shows
    ///     up as Native Heap and not as a managed counter) and one Java peer object per view.
    /// </summary>
    public static void LogMemory(string label)
    {
        try
        {
            long managed = GC.GetTotalMemory(false);
            long committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
            global::Android.Util.Log.Info("MALPlusMem",
                $"{label} gcHeap={managed / 1048576}MB committed={committed / 1048576}MB");
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Warn("MALPlusMem", "LogMemory failed: " + e.GetType().Name);
        }
    }

    /// <summary>
    ///     Remembers the tab the user picked by hand. Only the START of the background warm-up
    ///     chain moves: the sequence itself is always General, Details, Episodes, Reviews,
    ///     Recommendations, Related, Characters, Staff.
    /// </summary>
    private void RememberPreferredTab(int tabIndex)
    {
        try { Settings.DetailsLastTab = tabIndex; }
        catch { }
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (Vm == null || _swipeTabBusy)
            return false;
        if (DetailsSheet?.IsOpen == true || (VideoOverlay?.IsVisible ?? false))
            return false;
        var next = FindAdjacentVisibleTab(Vm.DetailsPivotSelectedIndex, direction);
        if (next == null)
            return false;
        _swipeTabBusy = true;
        _ = SelectSwipeTabAsync(next.Value, direction);
        return true;
    }

    private async Task SelectSwipeTabAsync(int tabIndex, int direction)
    {
        try
        {
            await SelectTabAsync(tabIndex, direction);
        }
        finally
        {
            _swipeTabBusy = false;
        }
    }

    private void SnapSwipePreviewImmediate()
    {
        if (!_swipePreviewAnimating && !_swipeTabBusy && _swipePreviewIndex < 0)
            return;

        var nextIndex = _swipePreviewIndex;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = nextIndex >= 0 ? PanelForTab(nextIndex) : null;

        if (currentPanel != null)
        {
            currentPanel.CancelAnimations();
            currentPanel.TranslationX = 0;
        }
        if (nextPanel != null)
        {
            nextPanel.CancelAnimations();
            nextPanel.TranslationX = 0;
        }

        if (TabContentHost != null)
        {
            TabContentHost.CancelAnimations();
            TabContentHost.IsClippedToBounds = _swipePreviewClipped;
            TabContentHost.HeightRequest = -1;
            TabContentHost.TranslationX = 0;
        }

        if (_swipeTabBusy && nextIndex >= 0 && Vm != null)
        {
            Vm.DetailsPivotSelectedIndex = nextIndex;
            _lastTabIndex = nextIndex;
            RememberPreferredTab(nextIndex);
            MaintainScrollOnTabSwitch();
        }

        ApplyTabActiveState();

        _swipePreviewIndex = -1;
        _swipePreviewAnimating = false;
        _swipePreviewDx = 0;
        _swipeTabBusy = false;
    }

    bool ISwipePreviewHost.BeginSwipePreview(int direction)
    {
        if (Vm == null)
            return false;
        if (DetailsSheet?.IsOpen == true || (VideoOverlay?.IsVisible ?? false))
            return false;

        // If a previous swipe animation is still settling, snap it immediately so fast consecutive swipes work!
        if (_swipePreviewAnimating || _swipeTabBusy)
            SnapSwipePreviewImmediate();

        if (direction == 0 || TabContentHost == null || TabContentHost.Width <= 0 || TabContentHost.Height <= 0)
            return false;
        if (Math.Abs(TabContentHost.TranslationX) > 0.5)
            return false;

        var currentIndex = Vm.DetailsPivotSelectedIndex;
        var next = FindAdjacentVisibleTab(currentIndex, direction);
        if (next == null)
            return false;

        var currentPanel = PanelForTab(currentIndex);
        var nextPanel = PanelForTab(next.Value);
        if (currentPanel == null || nextPanel == null)
            return false;

        var width = TabContentHost.Width;
        _swipePreviewIndex = next.Value;
        _swipePreviewDirection = direction;
        _swipePreviewDx = 0;
        _swipePreviewClipped = TabContentHost.IsClippedToBounds;
        TabContentHost.HeightRequest = TabContentHost.Height;
        TabContentHost.IsClippedToBounds = true;

        currentPanel.TranslationX = 0;
        nextPanel.TranslationX = direction > 0 ? width : -width;
        nextPanel.IsVisible = true;

        LoadTabData(next.Value);
        return true;
    }

    void ISwipePreviewHost.UpdateSwipePreview(double dxDips)
    {
        if (_swipePreviewIndex < 0 || Vm == null || TabContentHost == null)
            return;

        var width = TabContentHost.Width;
        if (width <= 0)
            return;

        var currentPanel = PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(_swipePreviewIndex);
        if (currentPanel == null || nextPanel == null)
            return;

        var travel = _swipePreviewDirection > 0 ? Math.Min(0, dxDips) : Math.Max(0, dxDips);
        travel = Math.Max(-width, Math.Min(width, travel));
        _swipePreviewDx = travel;
        currentPanel.TranslationX = travel;
        nextPanel.TranslationX = travel + (_swipePreviewDirection > 0 ? width : -width);
    }

    void ISwipePreviewHost.EndSwipePreview(double dxDips, double velocityDipsPerSecond)
    {
        if (_swipePreviewIndex < 0)
            return;

        var distance = Math.Abs(_swipePreviewDx);
        var width = TabContentHost?.Width ?? 0;
        if (width <= 0)
        {
            CompleteSwipePreview();
            return;
        }

        var commit = distance >= Math.Max(36, width * 0.16)
                     || (Math.Abs(velocityDipsPerSecond) >= 450 && distance >= 18);
        if (commit)
            _swipeTabBusy = true;
        _ = FinishSwipePreviewAsync(commit);
    }

    private async Task FinishSwipePreviewAsync(bool commit)
    {
        _swipePreviewAnimating = true;
        var nextIndex = _swipePreviewIndex;
        var direction = _swipePreviewDirection;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(nextIndex);

        try
        {
            if (currentPanel == null || nextPanel == null || TabContentHost == null)
                return;

            var width = TabContentHost.Width;
            var currentTarget = commit ? (direction > 0 ? -width : width) : 0;
            var nextTarget = commit ? 0 : (direction > 0 ? width : -width);

            await Task.WhenAll(
                currentPanel.TranslateToAsync(currentTarget, 0, SwipeSettleLength, Easing.CubicOut),
                nextPanel.TranslateToAsync(nextTarget, 0, SwipeSettleLength, Easing.CubicOut));

            if (commit && Vm != null)
            {
                Vm.DetailsPivotSelectedIndex = nextIndex;
                _lastTabIndex = nextIndex;
                RememberPreferredTab(nextIndex);
                MaintainScrollOnTabSwitch();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS swipe preview failed: " + ex.Message);
        }
        finally
        {
            if (currentPanel != null)
                currentPanel.TranslationX = 0;
            if (nextPanel != null)
                nextPanel.TranslationX = 0;

            if (TabContentHost != null)
            {
                TabContentHost.IsClippedToBounds = _swipePreviewClipped;
                TabContentHost.HeightRequest = -1;
            }

            ApplyTabActiveState();

            _swipePreviewIndex = -1;
            _swipePreviewAnimating = false;
            _swipePreviewDx = 0;
            _swipeTabBusy = false;

            if (commit && nextIndex >= 1)
                _ = TopUpTabUntilScrollable(nextIndex);
        }
    }

    private void CompleteSwipePreview()
    {
        var nextIndex = _swipePreviewIndex;
        var currentPanel = Vm == null ? null : PanelForTab(Vm.DetailsPivotSelectedIndex);
        var nextPanel = PanelForTab(nextIndex);
        if (currentPanel != null)
            currentPanel.TranslationX = 0;
        if (nextPanel != null)
            nextPanel.TranslationX = 0;

        if (TabContentHost != null)
        {
            TabContentHost.IsClippedToBounds = _swipePreviewClipped;
            TabContentHost.HeightRequest = -1;
        }

        ApplyTabActiveState();

        _swipePreviewIndex = -1;
        _swipePreviewAnimating = false;
        _swipeTabBusy = false;
    }

    private void ApplyPanelVisibility(int selected)
    {
        OverviewPanel.IsVisible = selected == 0;
        EpisodesPanel.IsVisible = selected == 1;
        OpEdPanel.IsVisible = selected == 2;
        ReviewsPanel.IsVisible = selected == 3;
        RecommendationsPanel.IsVisible = selected == 4;
        RelatedPanel.IsVisible = selected == 5;
        CharactersPanel.IsVisible = selected == 6;
        StaffPanel.IsVisible = selected == 7;
    }

    private View PanelForTab(int index)
    {
        return index switch
        {
            0 => OverviewPanel,
            1 => EpisodesPanel,
            2 => OpEdPanel,
            3 => ReviewsPanel,
            4 => RecommendationsPanel,
            5 => RelatedPanel,
            6 => CharactersPanel,
            7 => StaffPanel,
            _ => null
        };
    }

    private void ResetTabScrollToTop(bool animated = true)
    {
        _lastProgressiveAppendScrollY = double.NaN;
        _lastProgressiveAppendTimestamp = 0;

        if (PageScroll != null && PageScroll.ScrollY > 0)
        {
            _ = SafeScrollToAsync(PageScroll, 0, 0, animated);
        }
    }

    private async Task SelectTabAsync(int tabIndex, int direction)
    {
        if (Vm == null || tabIndex < 0 || tabIndex > 7 || !IsTabVisible(tabIndex))
            return;
        var changed = Vm.DetailsPivotSelectedIndex != tabIndex;
        if (changed)
        {
            Vm.DetailsPivotSelectedIndex = tabIndex;
            _lastTabIndex = tabIndex;
            RememberPreferredTab(tabIndex);
            MaintainScrollOnTabSwitch();
        }
        ApplyTabActiveState();
        if (changed)
            await AnimateTabTransitionAsync(direction);
        if (tabIndex >= 1)
            await TopUpTabUntilScrollable(tabIndex);
    }

    /// <summary>
    ///     A list tab opens with one chunk, and on a tall screen that chunk is shorter than the
    ///     viewport. A ScrollView with nothing to scroll raises no Scrolled event, so the scroll
    ///     driven growth in OnPageScrolled never fires and the rest of the list is unreachable.
    ///     This tops the list up in chunks, with a beat between them so each chunk paints on its
    ///     own, until it is tall enough to scroll; from there normal scrolling takes over and
    ///     keeps appending. Applies to every growing tab, not just the poster grids: they all
    ///     hang off the same page scroll and all of them used to stall at the first chunk.
    /// </summary>
    private async Task TopUpTabUntilScrollable(int tabIndex)
    {
        // The list tabs below keep loading as the user scrolls, or until the tab is scrollable.
        var fillCompletely = false;
        for (var pass = 0; pass < 12; pass++)
        {
            if (Vm == null || Vm.DetailsPivotSelectedIndex != tabIndex)
                return;
            if (!fillCompletely && IsTabContentScrollable())
            {
                Console.WriteLine($"MALPlusTabs topup tab={tabIndex} pass={pass} scrollable viewport={PageScroll?.Height} content={PageScroll?.ContentSize.Height}");
                return;
            }
            var before = DisplayedCountFor(tabIndex);
            AppendNextProgressiveChunk();
            if (DisplayedCountFor(tabIndex) == before)
                return;
            // The HeightRequest is a binding, so the list has to remeasure before it can be
            // judged against the viewport.
            await Task.Delay(90);
        }
    }

    private int DisplayedCountFor(int tabIndex)
    {
        if (Vm == null)
            return 0;
        return tabIndex switch
        {
            1 => DisplayedEpisodes.Count,
            2 => DisplayedEpisodes.Count,
            3 => DisplayedReviews.Count,
            4 => DisplayedRecommendations.Count,
            5 => DisplayedRelated.Count,
            6 => Vm.AnimeMode ? DisplayedCharacters.Count : DisplayedMangaCharacters.Count,
            7 => DisplayedStaff.Count,
            _ => 0
        };
    }

    private bool IsTabContentScrollable()
    {
        if (PageScroll == null)
            return false;
        var viewport = PageScroll.Height;
        if (viewport <= 0 || double.IsNaN(viewport))
            return false;
        var content = PageScroll.ContentSize.Height;
        if (content <= 0 || double.IsNaN(content))
            return false;
        // Two screens, not one. A single screen of content is technically scrollable, but the
        // Related grid's inner CollectionView wins the nested gesture arbitration and the page
        // stops after a few pixels, so on that tab the list has to already be long enough to
        // browse without the scroll carrying the load.
        return content > viewport * 2;
    }

    private async Task AnimateTabTransitionAsync(int direction)
    {
        if (TabContentHost == null)
            return;
        //Dimming the whole host before switching (Opacity 0.35 + a 28px slide) was the visible
        //half of "tapping a tab takes ages": the fade only starts once the new tab has already
        //been laid out, so the screen sat dimmed and offset for the whole layout pass. A short
        //slide alone reads as responsive and does not hide the content while it measures.
        var offset = direction < 0 ? -20 : 20;
        TabContentHost.TranslationX = offset;
        TabContentHost.Opacity = 1;
        await Task.WhenAll(
            TabContentHost.TranslateToAsync(0, 0, TabTransitionLength, Easing.CubicOut),
            TabContentHost.FadeToAsync(1, TabTransitionLength / 2));
    }

    private int? FindAdjacentVisibleTab(int current, int direction)
    {
        var next = direction < 0 ? current - 1 : current + 1;
        while (next >= 0 && next <= 7)
        {
            if (IsTabVisible(next))
                return next;
            next += direction < 0 ? -1 : 1;
        }
        return null;
    }

/// <summary>
        ///     Which tabs exist for the current entry. General and Details merged into one Overview,
        ///     so the indices shifted: 0 Overview, 1 Episodes, 2 OP/ED, 3 Reviews, 4
        ///     Recommendations, 5 Related, 6 Characters, 7 Staff. Movies have no episode list and
        ///     OP/ED hides itself until the entry actually has themes, which is why both of those
        ///     answer to the view model instead of to the media type alone.
        /// </summary>
        private bool IsTabVisible(int index)
        {
            if (Vm == null)
                return true;
            // Manga keeps Reviews (3), Recs (4) and Related (5); only Episodes (1), OP/ED (2)
            // and Staff (7) are anime-only. This has to agree with
            // ApplyTabStripVisibility*, or a tab answers as visible while its label is gone.
            if (!Vm.AnimeMode)
                return index is not (1 or 2);
            if (index == 2)
                return Vm.OpEdVisible;
            if (Vm.Type?.Equals("Movie", StringComparison.OrdinalIgnoreCase) == true)
                return index != 1;
            return true;
        }

        private void ApplyTabActiveState()
        {
            var selected = Vm?.DetailsPivotSelectedIndex ?? 0;
            ApplyPanelVisibility(selected);
            if (TabGeneral == null || TabEpisodes == null || TabOpEd == null || TabReviews == null ||
                TabRecs == null || TabRelated == null || TabCharacters == null || TabStaff == null)
                return;
            var buttons = new[] { TabGeneral, TabEpisodes, TabOpEd, TabReviews, TabRecs, TabRelated, TabCharacters, TabStaff };
            for (var index = 0; index < buttons.Length; index++)
                TabChipHelper.ApplyStyle(buttons[index], index == selected);
            Dispatcher.Dispatch(() => ScrollSelectedTabIntoView(selected, buttons));
        }

        private void ScrollSelectedTabIntoView(int selectedIndex, Button[] buttons)
        {
            try
            {
                if (TabStripScroll == null || buttons == null || selectedIndex < 0 || selectedIndex >= buttons.Length)
                    return;

                var viewport = TabStripScroll.Width;
                if (viewport <= 0)
                    return;

                var stack = TabStripScroll.Content as Layout;
                if (stack == null)
                    return;

                var paddingLeft = TabStripScroll.Padding.Left;
                var paddingRight = TabStripScroll.Padding.Right;
                var contentWidth = stack.Width + paddingLeft + paddingRight;
                if (contentWidth <= viewport)
                    return;

                var maxScroll = Math.Max(0, contentWidth - viewport);

                // Identify the first and last visible button
                var firstVisibleIndex = -1;
                var lastVisibleIndex = -1;
                for (var i = 0; i < buttons.Length; i++)
                {
                    if (buttons[i] != null && buttons[i].IsVisible)
                    {
                        if (firstVisibleIndex == -1) firstVisibleIndex = i;
                        lastVisibleIndex = i;
                    }
                }

                double targetX;
                if (selectedIndex == firstVisibleIndex || selectedIndex == 0)
                {
                    targetX = 0;
                }
                else if (selectedIndex == lastVisibleIndex || selectedIndex >= buttons.Length - 1)
                {
                    // Scroll all the way to the end so the final chip (Staff) and right padding are 100% visible!
                    targetX = maxScroll + 50;
                }
                else
                {
                    var btn = buttons[selectedIndex];
                    if (btn == null || btn.Width <= 0)
                        return;
                    var btnCenter = paddingLeft + btn.X + (btn.Width / 2.0);
                    targetX = Math.Clamp(btnCenter - (viewport / 2.0), 0, maxScroll);
                }

                _ = SafeScrollToAsync(TabStripScroll, targetX, 0, true);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPlusSwipe", "strip scroll failed: " + ex.GetType().Name);
            }
        }

    /// <summary>
    /// LAST AIRED only exists while something is actually airing, so the row can end up with a
    /// single field. The fields are packed to the left with a fixed gap so SCORE and STATUS stay
    /// together, and when only one is left it is stretched so the row keeps its shape.
    /// </summary>
    private void UpdateHeroMetaLayout()
    {
        // The redesign has its own status row; the classic meta layout is hidden with TitleSection.
        if (HeroLayout.Enabled)
            return;

        if (HeroMetaLayout == null || StatusMetaGroup == null ||
            LastAiredMetaGroup == null)
            return;

        var vm = Vm;
        bool showLastAired = vm != null && AirTimeUtils.IsCurrentlyAiringStatus(vm.Status) &&
                             !string.IsNullOrWhiteSpace(vm.LastAired);
        // The last aired block is one Grid spanning both rows, so hiding it hides its header and
        // its value together and leaves the row spacing to the Grid rather than to the items.
        LastAiredMetaGroup.IsVisible = showLastAired;

        // When it is the only thing left the row would otherwise sit at the start of a wide grid
        // and the stepper would drift away from it.
        var solo = showLastAired ? null : new View[] { StatusHeaderGroup, StatusMetaGroup };
        if (solo != null)
            foreach (var view in solo)
                view.HorizontalOptions = LayoutOptions.Start;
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
        ApplyHeroState(PageScroll.ScrollY);
        UpdateTabListHeight();
        Dispatcher.Dispatch(UpdateHeaderSpacer);
    }

    /// <summary>
    ///     Absorbs taps on the lower hero content (chips, title, status row) so they never
    ///     fall through to the poster viewer hit area behind it.
    /// </summary>
    private void OnHeroContentAbsorbTapped(object sender, TappedEventArgs e)
    {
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
        ImageViewer.Show(vm.DetailImage, vm.Title);
    }

    /// <summary>
    ///     The redesign's poster hit area is a Button (a bare BoxView is not reliably hit-tested),
    ///     so it needs the Clicked signature rather than the gesture one.
    /// </summary>
    private void OnPosterButtonClicked(object sender, EventArgs e) => OnPosterTapped(sender, null);

    protected override bool OnBackButtonPressed()
    {
        if (ImageViewer != null && ImageViewer.IsOpen)
        {
            ImageViewer.Hide();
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
    private double _lastHeroProgress = double.NaN;
    private double _lastHeroScrollY;

    private void ResetHeaderLayoutState()
    {
        _headerSpacerRetry = 0;
        if (PageScroll != null)
            _ = SafeScrollToAsync(PageScroll, 0, 0, false);
        if (TabStripScroll != null)
            _ = SafeScrollToAsync(TabStripScroll, 0, 0, false);
        if (HeaderFlow != null)
            HeaderFlow.TranslationY = 0;
        if (TabContentHost != null)
            TabContentHost.TranslationX = 0;
        if (TabContentHost != null)
            TabContentHost.TranslationY = 0;
        _lastHeroProgress = double.NaN;
        ApplyHeroState(0);
        Dispatcher.Dispatch(UpdateHeaderSpacer);
    }

    private void UpdateHeaderSpacer()
    {
        if (HeaderSpacer == null)
            return;
        var bar = (ActionBar?.Height ?? 0) + (TabStripScroll?.Height ?? 0);
        if (bar <= 0)
        {
            if (_headerSpacerRetry++ < 5)
                Dispatcher.Dispatch(UpdateHeaderSpacer);
            return;
        }
        _headerSpacerRetry = 0;
        var height = HeroVisualHeight + bar;
        if (Math.Abs(HeaderSpacer.HeightRequest - height) > 0.5)
            HeaderSpacer.HeightRequest = height;

        if (TabContentHost != null && PageScroll != null && PageScroll.Height > 0)
        {
            var minContent = Math.Max(0, PageScroll.Height - HeroCollapsedHeight - bar);
            if (Math.Abs(TabContentHost.MinimumHeightRequest - minContent) > 0.5)
                TabContentHost.MinimumHeightRequest = minContent;
        }
    }

    private void MaintainScrollOnTabSwitch()
    {
        if (PageScroll == null)
            return;

        var targetScroll = PageScroll.ScrollY;
        if (targetScroll > HeroCollapseRange)
        {
            targetScroll = HeroCollapseRange;
        }

        var maxScroll = Math.Max(0, PageScroll.ContentSize.Height - PageScroll.Height);
        if (targetScroll > maxScroll)
        {
            targetScroll = maxScroll;
        }

        if (Math.Abs(PageScroll.ScrollY - targetScroll) > 1)
        {
            _ = SafeScrollToAsync(PageScroll, 0, targetScroll, false);
            ApplyHeroState(targetScroll);
        }
    }

    private static double GetDisplayDensity()
    {
#if ANDROID
        return global::Android.Content.Res.Resources.System.DisplayMetrics.Density;
#else
        return 1;
#endif
    }

    private void ApplyHeroState(double scrollY)
    {
#if WINDOWS
        var clamped = Math.Clamp(scrollY, 0.0, Math.Max(0.0, HeroCollapseRange));
        if (!double.IsNaN(_lastHeroProgress) && Math.Abs(clamped - _lastHeroProgress) < 0.25)
            return;
        _lastHeroProgress = clamped;

        if (HeaderFlow != null)
            HeaderFlow.TranslationY = -clamped;
        UpdateHeroTopActionsTranslation(clamped);
        if (HeroScrim != null)
            HeroScrim.Opacity = Math.Clamp(clamped / Math.Max(1.0, HeroCollapseRange), 0.0, 1.0);
        if (HeaderFade != null)
            HeaderFade.Opacity = HeroScrim != null ? HeroScrim.Opacity : 0;
#else
        if (HeaderFlow == null || HeroContainer == null || PosterContainer == null || HeroScrim == null)
            return;
        if (HeroLayout.Current == HeroLayoutVariant.Compact)
        {
            _lastHeroProgress = 0;
            HeaderFlow.TranslationY = 0;
            HeroScrim.Opacity = 0;
            if (HeaderFade != null)
                HeaderFade.Opacity = 0;
            return;
        }
        var progress = GetCollapseProgress(scrollY);
        if (!double.IsNaN(_lastHeroProgress) && Math.Abs(progress - _lastHeroProgress) < 0.001)
            return;
        _lastHeroProgress = progress;

        var offset = HeroCollapseRange * progress;
        HeaderFlow.TranslationY = -offset;
        UpdateHeroTopActionsTranslation(offset);
        var targetScale = GetPosterTargetScale();
        var scale = 1 + (targetScale - 1) * progress;
        PosterContainer.ScaleX = scale;
        PosterContainer.ScaleY = scale;
        PosterContainer.TranslationY = offset * 0.5;
        HeroScrim.Opacity = progress;
        if (HeaderFade != null)
            HeaderFade.Opacity = progress;
#endif
    }

    private void UpdateHeroTopActionsTranslation(double offset)
    {
        if (HeroTopActionsA != null)
            HeroTopActionsA.TranslationY = offset;
        // B and C pin the chip row to the top of the header, so it stays visible in the
        // collapsed hero exactly like A's chips do. The more/play buttons sit on that same
        // row, so they get the same translation and stay visible with the chips instead of
        // scrolling away. A's chips and buttons are already part of the bottom content stack
        // and must not be translated twice.
        if (HeroChipsB != null)
            HeroChipsB.TranslationY = offset;
        if (HeroChipsC != null)
            HeroChipsC.TranslationY = offset;
        if (HeroMoreB != null)
            HeroMoreB.TranslationY = offset;
        if (HeroTrailerHostB != null)
            HeroTrailerHostB.TranslationY = offset;
        if (HeroMoreC != null)
            HeroMoreC.TranslationY = offset;
        if (HeroPlayLeftC != null)
            HeroPlayLeftC.TranslationY = offset;
    }

    private double GetCollapseProgress(double scrollY)
    {
        var range = HeroCollapseRange;
        if (range <= 0)
            return 1;
        return Math.Clamp(Math.Max(0, scrollY) / range, 0, 1);
    }

    private double GetPosterTargetScale()
    {
        var availableWidth = PageScroll?.Width ?? 0;
        var posterWidth = PosterContainer?.Width ?? 0;
        if (availableWidth <= 0 || posterWidth <= 0)
            return 1;
        return Math.Max(1, availableWidth / posterWidth);
    }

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
            Console.WriteLine("Related grow failed: " + ex.GetType().Name);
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
        Console.WriteLine($"MALPlusTabs grow rows={target.Count} of {source.Count} (shown={shown})");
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
        _detailsError = tabIndex == 1 ? message : _detailsError;
        _episodesError = tabIndex == 2 ? message : _episodesError;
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

    public sealed class AnimeCharacterCard
    {
        public AnimeCharacterCard(AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel pair)
        {
            AnimeCharacter = pair?.AnimeCharacter;
            AnimeStaffPerson = pair?.AnimeStaffPerson;
            var character = AnimeCharacter?.Data as MALPlus.Models.Models.Favourites.AnimeCharacter;
            Role = character?.Role ?? string.Empty;
            Favorites = character?.Favorites ?? 0;
            // Only the Japanese seiyuu. Tenrai hands over up to 32 voice actors per character
            // across ten languages, and the card has room for exactly one row.
            JapaneseVoice =
                (pair?.VoiceActors ?? new List<FavouriteViewModel>())
                .FirstOrDefault(actor => actor?.Data is MALPlus.Models.Models.Favourites.AnimeStaffPerson va &&
                                        string.Equals(va.Language, "Japanese", StringComparison.OrdinalIgnoreCase))
                ?? (pair?.VoiceActors ?? new List<FavouriteViewModel>()).FirstOrDefault(actor => actor?.Data != null);
            VoiceFavorites = (JapaneseVoice?.Data as MALPlus.Models.Models.Favourites.AnimeStaffPerson)?.Favorites ?? 0;
        }

        public FavouriteViewModel AnimeCharacter { get; }
        public FavouriteViewModel AnimeStaffPerson { get; }

        /// <summary>The Japanese voice actor, or null when the character has none.</summary>
        public FavouriteViewModel JapaneseVoice { get; }

        public bool HasJapaneseVoice => JapaneseVoice?.Data != null && !string.IsNullOrEmpty(JapaneseVoice.Data.Name);

        public string Role { get; }

        public bool HasRole => !string.IsNullOrEmpty(Role);

        public int Favorites { get; }

        public string FavoritesText => Favorites > 0 ? ShortNumber(Favorites) : string.Empty;

        public bool HasFavorites => Favorites > 0;

        public int VoiceFavorites { get; }

        public string VoiceFavoritesText => VoiceFavorites > 0 ? ShortNumber(VoiceFavorites) : string.Empty;

        public bool HasVoiceFavorites => VoiceFavorites > 0;

        internal static string ShortNumber(int value) =>
            value >= 1000 ? (value / 1000d).ToString("0.#") + "K" : value.ToString();
    }

    /// <summary>
    /// Staff and manga rows bind straight to FavouriteViewModel.Data, which is typed as the
    /// FavouriteBase and therefore has no Role/Favorites/PrimaryPosition. These wrappers
    /// unwrap the concrete type so the templates can bind real fields.
    /// </summary>
    public sealed class StaffCard
    {
        public StaffCard(FavouriteViewModel person)
        {
            Person = person;
            var staff = person?.Data as MALPlus.Models.Models.Favourites.AnimeStaffPerson;
            PrimaryPosition = staff?.PrimaryPosition ?? string.Empty;
            ExtraPositions = staff?.ExtraPositions ?? 0;
            // Up to two lines of roles, the rest folded into a count so a six role person
            // does not push the row past its height. "+2" on its own said nothing; this says
            // what the roles are.
            var roles = staff?.Positions;
            if (roles != null && roles.Count > 0)
            {
                RoleLineOne = roles[0];
                if (roles.Count > 1)
                    RoleLineTwo = roles.Count > 2
                        ? $"{roles[1]}  +{roles.Count - 2} more"
                        : roles[1];
            }
        }

        public FavouriteViewModel Person { get; }
        public string Name => Person?.Data?.Name ?? string.Empty;
        public string ImgUrl => Person?.Data?.ImgUrl ?? string.Empty;
        public string Id => Person?.Data?.Id ?? string.Empty;
        public string PrimaryPosition { get; }
        public bool HasPrimaryPosition => !string.IsNullOrEmpty(PrimaryPosition);
        public int ExtraPositions { get; }
        public bool HasExtraPositions => ExtraPositions > 0;
        public string RoleLineOne { get; }
        public string RoleLineTwo { get; }
        public bool HasRoleLineOne => !string.IsNullOrEmpty(RoleLineOne);
        public bool HasRoleLineTwo => !string.IsNullOrEmpty(RoleLineTwo);
    }

    public sealed class MangaCharacterCard
    {
        public MangaCharacterCard(FavouriteViewModel character)
        {
            Character = character;
            var data = character?.Data as MALPlus.Models.Models.Favourites.AnimeCharacter;
            Role = data?.Role ?? string.Empty;
            Favorites = data?.Favorites ?? 0;
        }

        public FavouriteViewModel Character { get; }
        public string Name => Character?.Data?.Name ?? string.Empty;
        public string ImgUrl => Character?.Data?.ImgUrl ?? string.Empty;
        public string Id => Character?.Data?.Id ?? string.Empty;
        public string Role { get; }
        public bool HasRole => !string.IsNullOrEmpty(Role);
        public int Favorites { get; }
        public string FavoritesText => Favorites > 0 ? AnimeCharacterCard.ShortNumber(Favorites) : string.Empty;
        public bool HasFavorites => Favorites > 0;
    }

    public class EpisodeRangeItem : INotifyPropertyChanged
    {
        public int StartEpisode { get; set; }
        public int EndEpisode { get; set; }
        public string DisplayText => $"{StartEpisode} - {EndEpisode}";

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(StrokeBrush));
                OnPropertyChanged(nameof(TextColor));
                OnPropertyChanged(nameof(BackgroundColor));
                OnPropertyChanged(nameof(StrokeColor));
            }
        }

        public Brush BackgroundBrush => IsSelected ? new SolidColorBrush(Color.FromArgb("#0066FF")) : new SolidColorBrush(MALPlus.Controls.TabChipHelper.InactiveBackground);
        public Brush StrokeBrush => IsSelected ? new SolidColorBrush(Color.FromArgb("#0066FF")) : new SolidColorBrush(MALPlus.Controls.TabChipHelper.InactiveBorder);
        public Color BackgroundColor => IsSelected ? Color.FromArgb("#0066FF") : MALPlus.Controls.TabChipHelper.InactiveBackground;
        public Color StrokeColor => IsSelected ? Color.FromArgb("#0066FF") : MALPlus.Controls.TabChipHelper.InactiveBorder;
        public Color TextColor => IsSelected ? Colors.White : MALPlus.Controls.TabChipHelper.InactiveText;

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
