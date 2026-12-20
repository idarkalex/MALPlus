using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeListPage
{
    private static readonly List<WeakReference<AnimeListPage>> _activeListPages = new();

    public static void DismissAllDropdowns()
    {
        List<AnimeListPage> pagesToClose = null;
        lock (_activeListPages)
        {
            for (int i = _activeListPages.Count - 1; i >= 0; i--)
            {
                if (_activeListPages[i].TryGetTarget(out var page))
                {
                    pagesToClose ??= new List<AnimeListPage>();
                    pagesToClose.Add(page);
                }
                else
                {
                    _activeListPages.RemoveAt(i);
                }
            }
        }

        if (pagesToClose != null)
        {
            foreach (var page in pagesToClose)
            {
                page.CloseStatusDropdown();
            }
        }
    }

    private void ClosePanelFilter()
    {
        if (!_panelFilterOpen)
            return;

        _panelFilterOpen = false;
        if (Vm != null)
            Vm.PanelFilter = "";
        PanelFilterEntry?.Unfocus();
        UpdateContextBars();
    }

    private void ResetTemporaryFilters()
    {
        if (Settings.IndividualSortPerList && (_lastMode == (int)AnimeListWorkModes.Anime || _lastMode == (int)AnimeListWorkModes.Manga))
        {
            var isManga = _lastMode == (int)AnimeListWorkModes.Manga;
            var status = AnimeListViewModel.StatusFromIndex(_lastStatus);
            if (Settings.TryGetPerListSort(isManga, status, out var opt, out var desc))
            {
                _customSortOption = opt;
                _customSortDescending = desc;
            }
            else
            {
                _customSortOption = isManga ? Settings.MangaSortOrder : Settings.AnimeSortOrder;
                _customSortDescending = Settings.AutoDescendingSorting
                    ? AnimeListViewModel.ResolveDefaultSortDescending(_customSortOption.Value, isManga)
                    : (isManga ? Settings.IsMangaSortDescending : Settings.IsSortDescending);
            }
        }
        else
        {
            _customSortOption = null;
            _customSortDescending = null;
        }

        _panelFilterOpen = false;
        if (Vm != null)
            Vm.PanelFilter = "";
        PanelFilterEntry?.Unfocus();
        UpdateContextBars();
    }

        /// <summary>
        ///     Swiping back out of a subpanel goes to the plain list underneath it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     These panels are a QUERY on a root section (`///anime?mode=3`), not a page pushed on the
        ///     Shell stack, so there is nothing for the back gesture to pop: the section is already the
        ///     root. What the gesture found was the app itself, which is why leaving Top or Seasonal
        ///     risked closing the app instead of the panel.
        ///     </para>
        ///     <para>
        ///     Reuses the menu back callback rather than a Shell pop. That callback is registered at the
        ///     moment the thing it dismisses opens, which is the only moment it is guaranteed to sit
        ///     ahead of the Shell's in the dispatcher, and it is already proven on the device for the
        ///     poster sheet.
        ///     </para>
        ///     <para>
        ///     Only armed for the panels that are reached from somewhere else. On the plain list the
        ///     Shell's own back behaviour is right, and taking it over there would break leaving the
        ///     app, which is the one thing back must still do.
        ///     </para>
        /// </remarks>
        private void UpdatePanelBackNavigation()
        {
            try
            {
                if (_panelFilterOpen)
                {
                    DisarmPanelBack();
                    _panelBackArmed = true;
                    MainActivity.ArmMenuBackCallback(() =>
                    {
                        MainThread.BeginInvokeOnMainThread(ClosePanelFilter);
                    });
                    return;
                }

                if (PanelOriginOf(_lastMode) == PanelOrigin.None)
                {
                    // Disarmed, not just unflagged. The flag is the page's belief about the dispatcher;
                    // clearing it while the callback is still registered left a live back handler pointing
                    // at GoToMainPageAsync with nothing left to take it down, and the next back press
                    // landed on the main list instead of doing what the reader expected.
                    DisarmPanelBack();
                    return;
                }

                if (_panelBackArmed)
                    return;

                _panelBackArmed = true;
                MainActivity.ArmMenuBackCallback(() => _ = GoToMainPageAsync());
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimeList", "MALPLUS panel back nav failed: " + ex.Message);
            }
        }

        private bool _panelBackArmed;

    /// <summary>
    ///     Takes the panel's back callback down and says so.
    /// </summary>
    /// <remarks>
    ///     Every place that used to write <c>_panelBackArmed = false</c> on its own left the flag and the
    ///     dispatcher disagreeing: the page believed it had released the gesture while a callback was
    ///     still registered. Since the flag is what OnDisappearing checks before disarming, that
    ///     disagreement made the disarm a no-op and the stale handler survived into the next navigation.
    /// </remarks>
    private void DisarmPanelBack()
    {
        if (!_panelBackArmed)
            return;
        _panelBackArmed = false;
        MainActivity.DisarmMenuBackCallback();
    }

        /// <summary>
        ///     Leaves a subpanel for the main page, which is where back is expected to land.
        /// </summary>
        /// <remarks>
        /// The main page is the one the reader picked in Settings and not the list that happens to
        /// sit under this panel. Back from a Top panel that was opened off the manga list used to
        /// land on the manga list, so a reader whose start page is Discover was sent to a tab they
        /// had chosen against every single time they pressed back.
        /// <para>
        /// The two list routes carry the same reset the panel itself arrives with, so landing on one
        /// of them shows the list it opens on rather than whatever state the previous visit left it
        /// in. Discover takes no such parameters.
        /// </para>
        /// </remarks>
        /// <summary>Where a work mode came from, and therefore where its back gesture leads.</summary>
        private enum PanelOrigin
        {
            /// <summary>Not a panel: the reader's own list.</summary>
            None,

            /// <summary>Opened from the More hub, so leaving it goes back to More.</summary>
            More,

            /// <summary>Opened from a details page, so leaving it goes back to that entry.</summary>
            Entry
        }

        /// <summary>
        ///     Where a work mode was opened from.
        /// </summary>
        /// <remarks>
        ///     Every mode that borrows this page instead of being a list of the reader's own is described
        ///     here and nowhere else. It used to be four places: the back callback, the context bar, the
        ///     More highlight and the destination on leaving, each with its own grouping, and they had
        ///     already drifted apart. Adding a ranking meant remembering all four, and missing one
        ///     produced a different symptom each time rather than a compile error.
        /// </remarks>
        private static PanelOrigin PanelOriginOf(int mode) => (AnimeListWorkModes)mode switch
        {
            AnimeListWorkModes.SeasonalAnime => PanelOrigin.More,
            AnimeListWorkModes.TopAnime => PanelOrigin.More,
            AnimeListWorkModes.TopManga => PanelOrigin.More,
            AnimeListWorkModes.MangaAdapted => PanelOrigin.More,
            // A genre or a studio is reached from a chip on the entry itself, so its back leads there.
            AnimeListWorkModes.AnimeByGenre => PanelOrigin.Entry,
            AnimeListWorkModes.AnimeByStudio => PanelOrigin.Entry,
            _ => PanelOrigin.None
        };

        /// <summary>
        ///     Leaves a subpanel: back to More for the ones opened there, and to the entry for the ones
        ///     opened from a details page.
        /// </summary>
        /// <remarks>
        ///     It used to go to the tab picked in Settings, which for most readers is the Anime tab. That
        ///     meant leaving a Seasonal panel dumped the reader into their library, and because the shell
        ///     still had More behind it the gesture to get back there took a second swipe.
        /// </remarks>
        private async Task GoToMainPageAsync()
        {
            DisarmPanelBack();
            var origin = PanelOriginOf(_lastMode);
            Android.Util.Log.Info("MALPLUS", $"AnimeList leaving panel mode={_lastMode} origin={origin}");
            try
            {
                if (origin == PanelOrigin.Entry)
                    await Shell.Current.GoToAsync("..");
                else if (Shell.Current is AppShell appShell)
                    await appShell.SwitchRootTabAsync("///more");
                else
                    await Shell.Current.GoToAsync("///more");
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimeList", "MALPLUS leave panel failed: " + ex.Message);
            }
        }

    private void OnSortButtonTapped(object sender, TappedEventArgs e)
    {
        try
        {
            var vm = Vm;
            if (vm == null) return;

            var currentOption = _customSortOption ?? vm.SortOption;
            var currentDesc = _customSortDescending ?? vm.SortDescending;

            var isManga = _lastMode == (int)AnimeListWorkModes.Manga;
            var unitsLabel = isManga ? "Volumes / Chapters" : "Episodes";
            var seasonal = _lastMode == (int)AnimeListWorkModes.SeasonalAnime;
            var topMangaOrAdapted = _lastMode == (int)AnimeListWorkModes.TopManga ||
                                    _lastMode == (int)AnimeListWorkModes.MangaAdapted;
            var catalogue = _lastMode == (int)AnimeListWorkModes.AnimeByGenre ||
                            _lastMode == (int)AnimeListWorkModes.AnimeByStudio ||
                            seasonal ||
                            topMangaOrAdapted;

            // A catalogue has no personal score, watch history or completion date, so those rows
            // would sort every card by the same zero. Only the fields the source actually fills
            // are offered.
            var choices = topMangaOrAdapted
                ? new (string Label, SortOptions Option, bool Descending)[]
                {
                    ("Default order", SortOptions.SortNothing, false),
                    ("Title (A → Z)", SortOptions.SortTitle, false),
                    ("Title (Z → A)", SortOptions.SortTitle, true),
                    ("Community score (Highest first)", SortOptions.SortGlobalScore, true),
                    ("Community score (Lowest first)", SortOptions.SortGlobalScore, false)
                }
                : catalogue
                ? new (string Label, SortOptions Option, bool Descending)[]
                {
                    ("Default order", SortOptions.SortNothing, false),
                    ("Title (A → Z)", SortOptions.SortTitle, false),
                    ("Title (Z → A)", SortOptions.SortTitle, true),
                    ("Community score (Highest first)", SortOptions.SortGlobalScore, true),
                    ("Community score (Lowest first)", SortOptions.SortGlobalScore, false),
                    ("Newest first", SortOptions.SortSeason, true),
                    ("Oldest first", SortOptions.SortSeason, false)
                }
                : new (string Label, SortOptions Option, bool Descending)[]
                {
                    ("Title (A → Z)", SortOptions.SortTitle, false),
                    ("Title (Z → A)", SortOptions.SortTitle, true),
                    ("Personal score (Highest first)", SortOptions.SortScore, true),
                    ("Personal score (Lowest first)", SortOptions.SortScore, false),
                    ("Community score (Highest first)", SortOptions.SortGlobalScore, true),
                    ("Last updated (Most recent first)", SortOptions.SortLastWatched, true),
                    ($"{unitsLabel} (Most first)", SortOptions.SortWatched, true),
                    ("Airing date (Newest first)", SortOptions.SortSeason, true),
                    ("Airing date (Oldest first)", SortOptions.SortSeason, false),
                    ("My start date (Newest first)", SortOptions.SortStartDate, true),
                    ("Completion date (Newest first)", SortOptions.SortEndDate, true)
                };

            var rows = choices.Select(c =>
            {
                var isSelected = c.Option == SortOptions.SortNothing
                    ? currentOption == SortOptions.SortNothing
                    : (c.Option == currentOption && c.Descending == currentDesc);
                return new OptionsSheetItem(c.Label, null, action: () =>
                {
                    _customSortOption = c.Option;
                    _customSortDescending = c.Descending;
                    vm.SortDescending = c.Descending;
                    vm.SortOption = c.Option;
                    if (Settings.IndividualSortPerList && (_lastMode == (int)AnimeListWorkModes.Anime || _lastMode == (int)AnimeListWorkModes.Manga))
                    {
                        var status = AnimeListViewModel.StatusFromIndex(_lastStatus);
                        Settings.SetPerListSort(isManga, status, c.Option, c.Descending);
                    }
                    vm.InvalidatePreviews();
                    vm.RefreshList();
                }, value: isSelected ? "✓" : null);
            }).ToList();

            var currentStatusLabel = seasonal
                ? $"{_shownSeason} {_shownYear}"
                : topMangaOrAdapted
                    ? TypeLabel?.Text
                    : StatusLabel?.Text;
            var subtitle = catalogue
                ? $"Change the order of {currentStatusLabel}".TrimEnd()
                : Settings.IndividualSortPerList && !string.IsNullOrWhiteSpace(currentStatusLabel)
                    ? $"Sort order for {currentStatusLabel}"
                    : "Temporarily change the order of this list";

            PosterSheet.OpenCompactWithSubtitle(catalogue ? "Sort catalogue" : "Sort list", subtitle, rows);
            MainActivity.ArmMenuBackCallback(() => PosterSheet.Dismiss());
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS OnSortButtonTapped failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Opens the magnifier field and hides the button that opened it, so there is one thing to
    ///     act on while typing. The field stays until it is cleared or the panel changes: closing it
    ///     on focus loss left the text on screen with no reachable way to clear it.
    /// </summary>
    private void OnPanelFilterTapped(object sender, TappedEventArgs e)
    {
        try
        {
            _panelFilterOpen = true;
            UpdateContextBars();
            PanelFilterEntry.Focus();
            StripEntryUnderline();
            // The field starts hidden, so its platform view only exists once the box is shown. The
            // immediate pass can therefore land before the handler exists, and this one after.
            _ = Task.Delay(200).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(StripEntryUnderline));
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS panel filter open failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Fixes the two things the Android theme does to an EditText that XAML cannot reach.
    ///     <para>
    ///     The underline is drawn as part of the themed background, so it is not a separate view and
    ///     no BackgroundColor removes it: the field carried a bright blue rule inside a bar that has
    ///     no other rules, where it read as a progress bar. The same style also carries top and bottom
    ///     padding, which pushed the text against the top of a 36dp pill. Entry exposes no Padding to
    ///     set, so both are done on the platform view.
    ///     </para>
    ///     <para>
    ///     Done here rather than in a custom handler because MAUI 11 changed the shape of the Entry
    ///     handler's connect hook, and this does not depend on that signature.
    ///     </para>
    /// </summary>
    private void StripEntryUnderline()
    {
#if ANDROID
        try
        {
            if (PanelFilterEntry?.Handler?.PlatformView is not global::Android.Widget.EditText edit)
                return;
            edit.Background = null;
            edit.SetPadding(0, 0, 0, 0);
            // The default gravity is top aligned, which is why the text still rode high once the
            // padding was gone.
            edit.Gravity = global::Android.Views.GravityFlags.CenterVertical |
                           global::Android.Views.GravityFlags.Start;
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS entry fixups failed: " + ex.GetType().Name);
        }
#endif
    }

    private void OnClearPanelFilter(object sender, TappedEventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(Vm?.PanelFilter))
            {
                ClosePanelFilter();
            }
            else
            {
                Vm.PanelFilter = "";
                PanelFilterEntry.Focus();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS panel filter clear failed: " + ex.Message);
        }
    }

    private void OnPanelFilterCompleted(object sender, EventArgs e)
    {
        PanelFilterEntry?.Unfocus();
    }

/// <summary>
    ///     The season on screen, and the year it belongs to.
    /// </summary>
    /// <remarks>
    ///     Held here rather than read back from the view model because the two selectors are edited
    ///     independently: changing the season has to keep the year that was showing, and changing
    ///     the year has to keep the season. The view model only ever sees the composed pair.
    /// </remarks>
    private Season _shownSeason = Season.Winter;
    private int _shownYear;

    private static string SeasonName(Season season)
        => MALPlus.Controls.SeasonYearSelector.SeasonName(season);

    /// <summary>
    ///     Builds the season to ask for out of the two independent picks.
    /// </summary>
    /// <remarks>
    ///     Name is not cosmetic here: it is the cache tag for the whole season's result set, since
    ///     AnimeSeasonalQuery both reads and writes DataCache under it. A season composed without
    ///     one lands on the same key as every other nameless season, so the seasons overwrite each
    ///     other's cache and going back shows the wrong list.
    /// </remarks>
    private static AnimeSeason ComposeSeason(Season season, int year)
        => new AnimeSeason { Season = season, Year = year, Name = $"{SeasonName(season)} {year}" };

    private void UpdateSeasonSelectors()
    {
        // The control owns the words now; this only tells it what the panel is showing. It paints
        // itself, so there is no label to set here any more.
        SeasonSelectors.Season = _shownSeason;
        SeasonSelectors.Year = _shownYear;
    }

    /// <summary>
    ///     Adopts whatever the panel is currently showing, so the two selectors always name the grid
    ///     and not some other state the view model happened to be left in.
    /// </summary>
    private void SyncSeasonFromPanel()
    {
        var season = Vm?.CurrentSeason;
        if (season != null && season.Year > 0)
        {
            _shownSeason = season.Season;
            _shownYear = season.Year;
        }
        else
        {
            // Same rule the query uses, so the bar never names a season the grid was not filled from.
            _shownSeason = AiringSeasonNow();
            _shownYear = DateTime.UtcNow.Year;
        }
        UpdateSeasonSelectors();
    }

    /// <summary>
    ///     Which of the bar's three dropdowns is the one currently open.
    /// </summary>
    /// <remarks>
    ///     There is one panel, so only one of them can be open and which one has to be known. The
    ///     chevrons live in the bar ABOVE the overlay, which means a tap on a chevron never reaches
    ///     the scrim that dismisses it: without this, tapping the same chevron twice opened the panel
    ///     twice over and tapping a second one left the first one standing there as well.
    /// </remarks>
    private enum ContextMenuKind
    {
        None,
        Status,
        Season,
        Year,
        Type,
        Range
    }

    private ContextMenuKind _openMenu = ContextMenuKind.None;

    /// <summary>
    ///     Bumped by every close and by every open. A menu that is still waiting on the seasons index
    ///     compares against it when it resumes and abandons itself if it has been superseded, instead
    ///     of writing its rows into a panel that now belongs to a different menu.
    /// </summary>
    private int _menuGeneration;

    /// <summary>
    ///     The shared selector asks for its season menu. Opens this page's own dropdown, which is where
    ///     a dropdown on a bar this short belongs: a panel inside the control would be clipped to the
    ///     control's bounds on Android and drawn behind it.
    /// </summary>
    private void OnSeasonPickerRequested(object sender, EventArgs e) => ToggleContextMenu(ContextMenuKind.Season);

    private void OnYearPickerRequested(object sender, EventArgs e) => ToggleContextMenu(ContextMenuKind.Year);

    private void OnSeasonMenuTapped(object sender, TappedEventArgs e)
        => ToggleContextMenu(ContextMenuKind.Season);

    private void OnYearMenuTapped(object sender, TappedEventArgs e)
        => ToggleContextMenu(ContextMenuKind.Year);

    private void OnTypeMenuTapped(object sender, TappedEventArgs e)
        => ToggleContextMenu(ContextMenuKind.Type);

    private void OnRangeMenuTapped(object sender, TappedEventArgs e)
        => ToggleContextMenu(ContextMenuKind.Range);

    /// <summary>
    ///     How a band names itself in the bar and in the menu: the first rank and the last.
    /// </summary>
    private static string RangeLabelText(int index)
    {
        var first = index * AnimeTopQuery.RangeSize + 1;
        return first + "-" + (first + AnimeTopQuery.RangeSize - 1);
    }

    /// <summary>
    ///     The band, appended to a panel switch only when the panel being switched to is one that
    ///     reads bands at all.
    /// </summary>
    /// <remarks>
    ///     Carried on the route rather than held privately so that leaving for a details page and
    ///     coming back through the registered back navigation reopens the band that was on screen.
    ///     Without it a filtered tab would inherit the last band chosen on the ranking, because both
    ///     share the one private field the bar is drawn from.
    /// </remarks>
    private string RangeQuerySuffix()
    {
        var mode = (AnimeListWorkModes)_lastMode;
        var readsBands = mode == AnimeListWorkModes.TopAnime && _topType == TopAnimeType.General ||
                         mode == AnimeListWorkModes.TopManga && _mangaTopType == MangaTopType.All;
        return readsBands ? $"&range={_rangeIndex}" : "";
    }

    /// <summary>
    ///     Puts the grid back on its first row.
    /// </summary>
    /// <remarks>
    ///     CollectionView has no ScrollToTop, so this asks for index zero, which is the same place
    ///     without needing a reference to a row the collection may not have materialised. Called after
    ///     the rows are in, so the request has something to aim at.
    /// </remarks>
    private void ScrollGridToFirstRow()
    {
        try
        {
            var grid = AnimeGrid?.Inner;
            if (HostedContent?.IsVisible == false)
                return;
            // Animated, so the reader watches the whole band run past them to get back to the top.
            // Nothing moved: the list was replaced underneath them and the offset it kept now points
            // at a row a couple of hundred places further down. Jumping is the honest presentation of
            // that, and it is what makes band two open on its own first entry.
            if (grid != null && grid.Height > 0 && Vm?.DisplayedItems is { Count: > 0 })
            {
#if ANDROID
                if (grid.Handler?.PlatformView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                    rv.ScrollToPosition(0);
#endif
                grid.ScrollTo(0, -1, ScrollToPosition.Start, false);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS grid reset to first row failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     The bands of the ranking, for the range menu.
    /// </summary>
    /// <remarks>
    ///     Goes through the route rather than straight to the view model, same as the subcategory
    ///     menu: reaching the view model directly is what lets the word in the bar and the rows in the
    ///     grid disagree about which band is on screen.
    /// </remarks>
    private List<(string Label, bool Selected, Action Act)> BuildRangeMenu()
    {
        var rows = new List<(string, bool, Action)>();
        for (var index = 0; index < AnimeTopQuery.RangeCount; index++)
        {
            var picked = index;
            rows.Add((RangeLabelText(picked), picked == _rangeIndex,
                () => OnRangeRowTapped(picked)));
        }
        return rows;
    }

    private async void OnRangeRowTapped(int index)
    {
        CloseStatusDropdown();
        if (_rangeIndex == index)
            return;
        _rangeIndex = index;
        RangeLabel.Text = RangeLabelText(index);
        Vm.TopRangeIndex = index;
        await Vm.RefetchForRangeChange();
        // On the first row of the band that was just asked for, so it opens on its own first entry:
        // band two starts at rank 251 and that is what the reader should be looking at. Left where
        // they were, the grid kept the offset it had, which lands them on whatever row happened to
        // be at that height in a list that had just been replaced underneath them.
        ScrollGridToFirstRow();
    }

#if DEBUG
    internal void SelectRangeForSmoke(int index) => OnRangeRowTapped(index);
#endif

    /// <summary>
    ///     Subcategory dropdown for the Top and Adapted panels.
    /// </summary>
    /// <remarks>
    ///     Goes through the route rather than straight to the view model, because these panels are
    ///     reached with a typed query already and building one by hand here is what would let the bar
    ///     and the grid disagree about which subcategory is showing.
    /// </remarks>
    private List<(string Label, bool Selected, Action Act)> BuildTypeMenu(int mode)
    {
        var rows = new List<(string, bool, Action)>();
        if (mode == (int)AnimeListWorkModes.TopAnime)
        {
            foreach (var type in System.Enum.GetValues(typeof(TopAnimeType)).Cast<TopAnimeType>())
            {
                var picked = type;
                rows.Add((TopTypeLabel(picked), picked == _topType,
                    () => OnTypeRowTapped(mode, picked.ToString())));
            }
        }
        else if (mode == (int)AnimeListWorkModes.TopManga)
        {
            // The same filter the More panel applies, so the two lists of subcategories cannot drift
            // apart. Doujinshi is offered only with the content filter off entirely.
            foreach (var type in System.Enum.GetValues(typeof(MangaTopType)).Cast<MangaTopType>()
                        .Where(ContentFilter.AllowsMangaSubcategory))
            {
                var picked = type;
                rows.Add((picked.ToString(), picked == _mangaTopType,
                    () => OnTypeRowTapped(mode, picked.ToString())));
            }
        }
        else if (mode == (int)AnimeListWorkModes.MangaAdapted)
        {
            foreach (var type in System.Enum.GetValues(typeof(MangaAdaptedType)).Cast<MangaAdaptedType>())
            {
                var picked = type;
                rows.Add((AnimeAdaptedToAnimeQuery.ToDisplayName(picked), picked == _adaptedType,
                    () => OnTypeRowTapped(mode, picked.ToString())));
            }
        }
        return rows;
    }

    private async void OnTypeRowTapped(int mode, string type)
    {
        CloseStatusDropdown();
        try
        {
            if (string.Equals(_appliedType, type, StringComparison.Ordinal) && _appliedMode == mode)
                return;

            ParseTypeQuery(mode, type);
            _appliedType = type;
            _applied = true;
            _appliedMode = mode;
            _lastMode = mode;
            _rangeIndex = 0;
            ResetTemporaryFilters();

            var args = BuildArgs(mode, _lastStatus);
            await Vm.Init(args);
            SetLiveLibrary(true);
            TryBindLive();
            ScrollGridToFirstRow();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS type row failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Words the Top anime subcategories, which are enum names and read as configuration otherwise.
    /// </summary>
    private static string TopTypeLabel(TopAnimeType type) => type switch
    {
        TopAnimeType.General => "All time",
        TopAnimeType.Airing => "Airing",
        TopAnimeType.Upcoming => "Upcoming",
        TopAnimeType.Tv => "TV",
        TopAnimeType.Movies => "Movies",
        TopAnimeType.Ovas => "OVAs",
        TopAnimeType.Popular => "Popular",
        TopAnimeType.Favourited => "Favorited",
        _ => type.ToString()
    };

    /// <summary>
    ///     Closes whatever is open, then opens this one unless it was already the open one, in which
    ///     case the tap closes it. The close happens synchronously here, before anything is awaited,
    ///     which is what stops two taps from racing to fill the same panel.
    /// </summary>
    private void ToggleContextMenu(ContextMenuKind kind)
    {
        var wasAlreadyOpen = _openMenu == kind;
        CloseStatusDropdown();
        if (wasAlreadyOpen)
            return;
        _openMenu = kind;
        _ = OpenContextMenuAsync(kind);
    }

    /// <summary>
    ///     The name of the panel this page is currently showing, for menu titles:
    ///     the plain lists by their section, the More-borrowed panels (Top,
    ///     Adapted, Seasonal) by what they are.
    /// </summary>
    private string PanelTitleForMode() => ((AnimeListWorkModes)_lastMode) switch
    {
        AnimeListWorkModes.Manga => "Manga List",
        AnimeListWorkModes.TopAnime => "Top Anime",
        AnimeListWorkModes.TopManga => "Top Manga",
        AnimeListWorkModes.MangaAdapted => "Adapted",
        AnimeListWorkModes.SeasonalAnime => "Seasonal Anime",
        AnimeListWorkModes.AnimeByGenre => StatusLabel.Text,
        AnimeListWorkModes.AnimeByStudio => StatusLabel.Text,
        _ => "Anime List",
    };

    private async Task OpenContextMenuAsync(ContextMenuKind kind)
    {
        var generation = ++_menuGeneration;
        try
        {
            // The status list needs nothing loaded. The season menus need the seasons index, and the
            // type menu is built from an enum, so only the season pair has to wait for anything.
            if (kind == ContextMenuKind.Season || kind == ContextMenuKind.Year)
                await Vm.PopulateSeasonSelectionAsync();

            // Superseded while it was loading: whatever the user asked for instead has already
            // claimed the sheet, and filling it now would put two menus' rows in the same list.
            if (generation != _menuGeneration || _openMenu != kind)
                return;

            // The bar dropdowns are the app's usual popup now (OptionsSheetHost),
            // same as the status picker on a poster card: one themed surface and
            // one set of row rules everywhere, instead of a bespoke panel whose
            // sheet colour never quite matched the bar it hung from.
            var rows = kind switch
            {
                ContextMenuKind.Status => BuildStatusMenu(_lastMode),
                ContextMenuKind.Season => BuildSeasonMenu(),
                ContextMenuKind.Year => BuildYearMenu(),
                ContextMenuKind.Type => BuildTypeMenu(_lastMode),
                ContextMenuKind.Range => BuildRangeMenu(),
                _ => new List<(string Label, bool Selected, Action Act)>(),
            };
            if (rows.Count == 0)
            {
                _openMenu = ContextMenuKind.None;
                return;
            }

            var title = kind switch
            {
                // The sheet names the panel being picked in, not the value
                // currently selected ("All" on top of the status list told the
                // reader nothing they did not already know).
                ContextMenuKind.Status => _lastMode == (int)AnimeListWorkModes.AnimeByGenre ||
                                          _lastMode == (int)AnimeListWorkModes.AnimeByStudio
                    ? StatusLabel.Text
                    : PanelTitleForMode(),
                ContextMenuKind.Season => "Season",
                ContextMenuKind.Year => "Year",
                ContextMenuKind.Type => PanelTitleForMode(),
                ContextMenuKind.Range => PanelTitleForMode(),
                _ => null,
            };
            var items = rows
                .Select(r => new OptionsSheetItem(r.Label, null, value: r.Selected ? "✓" : null))
                .ToList();
            var picked = await OptionsSheetHost.PickAsync(title, null, items);

            // No generation re-check here: popping the sheet navigates back to
            // this page, whose appearing path closes dropdowns and bumps the
            // generation — checking it now would discard every pick.
            _openMenu = ContextMenuKind.None;
            if (string.IsNullOrEmpty(picked))
                return;
            rows.FirstOrDefault(r => r.Label == picked).Act?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS context menu failed: " + ex.Message);
            CloseStatusDropdown();
        }
    }

    /// <summary>
    ///     Season dropdown. Chosen season first, then the calendar order.
    /// </summary>
    /// <remarks>
    ///     The list is a choice and not a history, so the season on screen opens at the top instead of
    ///     being hunted for in the middle of four entries. It reorders itself when the calendar rolls
    ///     over, which is the price of that and the reason it is a deliberate choice.
    ///     <para>
    ///     The order and the marks come from the shared control, so this page and the season themes page
    ///     cannot offer the seasons in a different order or disagree about which one is current.
    ///     </para>
    /// </remarks>
    private List<(string Label, bool Selected, Action Act)> BuildSeasonMenu()
    {
        var rows = new List<(string, bool, Action)>();
        foreach (var choice in MALPlus.Controls.SeasonYearSelector.SeasonChoices(_shownSeason))
        {
            var picked = choice.Season;
            // "(Current)" names the season that is airing now, which is NOT the one on screen once the
            // user has walked away from it. Marking the selected one instead would call a season from
            // three years ago the current one. Both marks can land on the same row, and that is correct:
            // it is both what is showing and what is airing.
            var label = SeasonName(picked) + (choice.IsNow ? " (Current)" : "");
            rows.Add((label, choice.IsChosen, () => OnSeasonRowTapped(picked)));
        }
        return rows;
    }

    /// <summary>
    ///     Which season is airing, taken from the shared control so the bar and the grid cannot name
    ///     different ones.
    /// </summary>
    private static Season AiringSeasonNow() => MALPlus.Controls.SeasonYearSelector.AiringSeasonNow();

    private async void OnSeasonRowTapped(Season season)
    {
        CloseStatusDropdown();
        if (season == _shownSeason)
            return;
        _shownSeason = season;
        UpdateSeasonSelectors();
        await LoadSeasonAsync(ComposeSeason(_shownSeason, _shownYear));
    }

    /// <summary>
    ///     Year dropdown, offering exactly the years the source says exist.
    /// </summary>
    /// <remarks>
    ///     Not a generated range: the seasons index is also what decides whether a year can be asked
    ///     for at all, so a year it does not list is a year the menu should not offer. Falls back to
    ///     the year on screen when the index came back empty, so the dropdown is never a dead panel.
    /// </remarks>
    private List<(string Label, bool Selected, Action Act)> BuildYearMenu()
    {
        var years = Vm.SeasonYears
            .Select(y => int.TryParse(y, out var parsed) ? parsed : 0)
            .Where(y => y > 0)
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();
        if (years.Count == 0)
            years.Add(_shownYear);

        var rows = new List<(string, bool, Action)>();
        foreach (var year in years)
        {
            var picked = year;
            rows.Add((picked.ToString(), picked == _shownYear,
                () => OnYearRowTapped(picked)));
        }
        return rows;
    }

    private async void OnYearRowTapped(int year)
    {
        CloseStatusDropdown();
        if (year == _shownYear)
            return;
        _shownYear = year;
        UpdateSeasonSelectors();
        await LoadSeasonAsync(ComposeSeason(_shownSeason, _shownYear));
    }

    private async Task LoadSeasonAsync(AnimeSeason season)
    {
        if (season == null)
            return;
        _lastMode = (int)AnimeListWorkModes.SeasonalAnime;
        // Goes through the view model's own season entry point rather than Init, because Init resets
        // the season on every pass for a panel that does not carry full navigation args, and the
        // reload that followed always came back with the season that is airing now.
        await Vm.ShowSeasonAsync(season);
        UpdateSeasonSelectors();
        UpdateContextBars();
    }

    /// <summary>
    ///     The status picker rows, shown through the app's usual popup
    ///     (OptionsSheetHost) like every other choice in the app; the chosen
    ///     status carries the ✓ mark.
    /// </summary>
    private List<(string Label, bool Selected, Action Act)> BuildStatusMenu(int mode)
    {
        var rows = new List<(string, bool, Action)>();
        try
        {
            var byGenre = mode == (int)AnimeListWorkModes.AnimeByGenre;
            var byStudio = mode == (int)AnimeListWorkModes.AnimeByStudio;

            if (byGenre || byStudio)
            {
                // The panel names exactly one genre or studio and the chevron that used to list
                // every other one is hidden, so the only row left is the way back.
                rows.Add(("Back to my list", _lastStatus == DefaultStatusIndex,
                    () => { _ = LoadPanelAsync((int)AnimeListWorkModes.Anime, null); }));
                return rows;
            }

            var manga = mode == (int)AnimeListWorkModes.Manga;
            var tabs = manga ? MangaStatusTabs : AnimeStatusTabs;
            foreach (var tab in tabs)
            {
                var selected = tab.StatusSelectorIndex == _lastStatus;
                var selectorIndex = tab.StatusSelectorIndex;
                rows.Add((manga && tab.Label == "Watching" ? "Reading" : tab.Label, selected,
                    () => OnStatusRowTapped(selectorIndex)));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS status dropdown build failed: " + ex.Message);
        }
        return rows;
    }

    /// <summary>
    ///     Switches the pushed panel to another work mode, or back to the plain list. Navigating the
    ///     "animelist" route again keeps this page on the Shell stack, so Back still returns to the
    ///     entry it was opened from.
    /// </summary>
    private async Task LoadPanelAsync(int mode, string type)
    {
        try
        {
            CloseStatusDropdown();
            CloseQuickInspector();
            Unfocus();
            ParseTypeQuery(mode, type);
            _appliedType = type;
            _applied = true;
            _appliedMode = mode;
            _lastMode = mode;
            _rangeIndex = 0;
            ResetTemporaryFilters();

            var args = BuildArgs(mode, _lastStatus);
            await Vm.Init(args);
            SetLiveLibrary(true);
            TryBindLive();
            ScrollGridToFirstRow();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS panel switch failed: " + ex.Message);
        }
    }

    private void OnStatusRowTapped(int statusSelectorIndex)
    {
        CloseStatusDropdown();
        if (statusSelectorIndex == _lastStatus)
            return;
        OnStatusTabClicked(statusSelectorIndex);
    }

    internal void CloseStatusDropdown()
    {
        try
        {
            // Bumping the generation is what abandons a menu that is still waiting on the seasons
            // index: it compares against this on resume and drops out instead of answering a
            // pick for a menu nobody is looking at any more. The sheet itself is modal, so
            // there is no panel left to hide here.
            _menuGeneration++;
            _openMenu = ContextMenuKind.None;
        }
        catch { }
    }

    private void OnStatusDropdownTapped(object sender, TappedEventArgs e)
    {
        try
        {
            UpdateContextBars();
            // The status, season and year dropdowns are three chevrons sharing one panel, so they
            // share this toggle too. Reading IsVisible off the overlay is not enough to decide: it is
            // the chevron that has to be closed, not whichever panel happens to be standing.
            ToggleContextMenu(ContextMenuKind.Status);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS status dropdown toggle failed: " + ex.Message);
        }
    }

    private async void OnStatusTabClicked(int statusSelectorIndex)
    {
        try
        {
            CloseQuickInspector();
            _lastStatus = statusSelectorIndex;
            // Keep the applied status in step with the tab the user just picked. Coming back
            // from a details page re-runs ApplyRoute with no query, and that guard compares
            // against _appliedStatus: without this the list silently reopened on the default
            // tab instead of the one that was selected.
            _appliedStatus = statusSelectorIndex;
            // This path does not go through ApplyRoute, so the bar would keep showing the old
            // status until something else happened to refresh it.
            UpdateContextBars();
            var args = BuildArgs(_lastMode, statusSelectorIndex);
            await Vm.Init(args);
            ScrollGridToFirstRow();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS status tab failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Puts the anime tab back the way it was after a pushed genre or studio filter is popped.
    ///     <para>
    ///     Going back to the tab re-runs its own ApplyRoute, which resolves the same mode and status
    ///     it had before and then hits the alreadyShowing guard, so it skipped the reload and left
    ///     the filtered list on screen: the tab came back showing Drama under a Watching heading and
    ///     looked broken until a manual refresh. The guard is right in general and wrong here, so the
    ///     reload is forced explicitly.
    ///     </para>
    ///     <para>
    ///     Only done when the view model really is still on a filter. If the list view model turns
    ///     out to be per page instance then the tab was never touched and re-initialising it would
    ///     cost a request for nothing.
    ///     </para>
    /// </summary>
    private void RestoreTabAfterFilterPush()
    {
        if (!_pushedAsFilter)
            return;
        _pushedAsFilter = false;
        try
        {
            if (Vm == null || (int)Vm.WorkMode == _tabMode)
                return;
            _ = Vm.Init(BuildArgs(_tabMode, _tabStatus));
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS tab restore failed: " + ex.Message);
        }
    }

    private bool _navigatingToDetails;
    private bool _pushedAsFilter;
    private bool _panelFilterOpen;
    private int _tabMode = (int)AnimeListWorkModes.Anime;
    private int _tabStatus = DefaultStatusIndex;

    private static bool IsFilterMode(int mode)
        => mode == (int)AnimeListWorkModes.AnimeByGenre || mode == (int)AnimeListWorkModes.AnimeByStudio;
}
