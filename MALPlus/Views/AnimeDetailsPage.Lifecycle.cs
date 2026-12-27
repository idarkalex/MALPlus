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
    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        EnsureInitialized();
    }


    protected override void OnAppearing()
    {
        base.OnAppearing();
        using var perf = MALPlus.Services.AppLog.Measure("details-appearing", 200);
#if DEBUG
        MALPlus.Services.UiWatchdog.Start();
#endif
        BackgroundColor = MALPlus.Services.ThemeService.CurrentBackground;
        if (RandomFloatingControls != null)
            RandomFloatingControls.IsVisible = IsRandomMode;
        _isAppearing = true;
        // Attached here and released on disappearing, because these are static events: a page that
        // subscribed once and never unsubscribed would answer for every overlay opened afterwards.
        _player.Attach();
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
            // Random mode: rerolling repurposes this instance for a new entry, but
            // the route's original ?id= is still the page query. Shell reapplies
            // it when a modal (the random filters sheet) pops, which used to
            // bounce back to the first random anime and reload everything.
            // A fresh navigation arrives on a new instance (_initialized false)
            // or with a handoff, so the entry already loaded here wins.
            if (IsRandomMode && handoff == null && _initialized && _initializedId > 0 && id != _initializedId && id != _pendingRandomId)
            {
                _malId = _initializedId.ToString();
                id = _initializedId;
                // No load is starting for the entry already on screen, so a
                // reroll's spinner must not be left spinning over it.
                if (Vm != null)
                    Vm.LoadingGlobal = false;
            }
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
            if (_pendingRandomId == args.Id)
                _pendingRandomId = 0;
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
            AppLog.Warn("AnimeDetails", "MALPLUS Details Init failed: " + ex);
        }
    }

    private async Task InitAsyncSafe(AnimeDetailsPageViewModel vm, AnimeDetailsPageNavigationArgs args)
    {
        using var perf = MALPlus.Services.AppLog.Measure("details-init", 400);
        try
        {
            _generalError = string.Empty;
            NotifyStateProperties();
            using (MALPlus.Services.AppLog.Measure("details-vm-init", 100))
            {
                await vm.InitAsync(args, fakeDelay: false);
            }

            // Wait via PropertyChanged instead of 100ms polling so UI updates land immediately
            // when LoadingGlobal clears.
            var version = _entryVersion;
            if (vm.LoadingGlobal)
            {
                var waitStarted = DateTime.UtcNow;
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                PropertyChangedEventHandler handler = (_, e) =>
                {
                    if (e.PropertyName == nameof(AnimeDetailsPageViewModel.LoadingGlobal) && !vm.LoadingGlobal)
                        tcs.TrySetResult(true);
                };
                vm.PropertyChanged += handler;
                try
                {
                    if (vm.LoadingGlobal)
                        await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(15)));
                }
                finally
                {
                    vm.PropertyChanged -= handler;
                }
                if (version != _entryVersion)
                    return;
                var waitedMs = (DateTime.UtcNow - waitStarted).TotalMilliseconds;
                if (waitedMs > 100)
                    AppLog.Warn("Perf", $"details-loadwait {waitedMs:0}ms");
            }

            if (PageScroll != null)
                await SafeScrollToAsync(PageScroll, 0, 0, false);
            if (PageScroll != null && PageScroll.Width > 0)
            {
                using (MALPlus.Services.AppLog.Measure("details-relateddims", 50))
                    UpdateRelatedCardDimensions(PageScroll.Width);
            }
            using (MALPlus.Services.AppLog.Measure("details-hero", 50))
                ApplyHeroState(0);
            var initialTab = Math.Clamp(args.SourceTabIndex, 0, 7);
            vm.DetailsPivotSelectedIndex = IsTabVisible(initialTab) ? initialTab : 0;
            _lastTabIndex = vm.DetailsPivotSelectedIndex;
            ApplyTabStripVisibility();
            ApplyTabActiveState();
            using (MALPlus.Services.AppLog.Measure("details-charstaff", 50))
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
            AppLog.Warn("AnimeDetails", "MALPLUS Details Init failed: " + ex);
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
            AppLog.Warn("AnimeDetails", $"[SafeScrollToAsync] Scroll failed: {ex.Message}");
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
        _player.Stop();
        _player.Dispose();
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
            var prevTab = Vm.DetailsPivotSelectedIndex;
            ApplyTabStripVisibility();
            if (IsTabVisible(prevTab) && Vm.DetailsPivotSelectedIndex != prevTab)
            {
                Vm.DetailsPivotSelectedIndex = prevTab;
                _lastTabIndex = prevTab;
            }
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
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS char/staff binding failed: " + ex.Message);
        }
    }

    private void ResetTabLoadedFlags()
    {
        _lastScrolledTabIndex = -1;
        _lastAppliedActiveTab = -1;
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
            AppLog.Warn("AnimeDetails", "MALPLUS LoadTabData failed: " + ex);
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
}
