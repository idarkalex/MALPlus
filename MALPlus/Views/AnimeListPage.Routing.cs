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
    private void OnSectionActivated(string route)
    {
        if (!string.IsNullOrEmpty(RootRoute) &&
            !string.Equals(AppShell.SectionOf(route), RootRoute, StringComparison.OrdinalIgnoreCase))
            return;

        ApplyRouteFromShell(route);
    }

    internal void ApplyRootLocation(string location)
    {
        if (_returningFromDetails || !IsRootLocation(location, out var hasQuery) || hasQuery)
            return;

        if (_appliedSettingsRevision == SettingsViewModelBase.SettingsRevision &&
            !string.IsNullOrEmpty(_rootResetSuppressedFor) &&
            (DateTime.UtcNow - _rootResetSuppressedAt).TotalSeconds <= 3 &&
            string.Equals(_rootResetSuppressedFor, RootRoute, StringComparison.OrdinalIgnoreCase))
        {
            _rootResetSuppressedFor = null;
            return;
        }

        if (TryTakePendingRootRoute(RootRoute, out var pending))
        {
            _rootResetSuppressedFor = RootRoute;
            _rootResetSuppressedAt = DateTime.UtcNow;
            Android.Util.Log.Info("MALPLUS",
                $"AnimeList pending root route '{pending}' loc='{location}'");
            ApplyRouteFromShell(pending);
            return;
        }

        var mode = string.Equals(RootRoute, "manga", StringComparison.OrdinalIgnoreCase)
            ? (int)AnimeListWorkModes.Manga
            : (int)AnimeListWorkModes.Anime;
        var route = $"///{RootRoute}?mode={mode}&status=0";
        _lastShellRoute = location;
        _rootResetSuppressedFor = RootRoute;
        _rootResetSuppressedAt = DateTime.UtcNow;
        CloseStatusDropdown();
        ResetTemporaryFilters();
        Android.Util.Log.Info("MALPLUS",
            $"AnimeList root reset loc='{location}' -> {route} applied=({_appliedMode},{_appliedStatus},{_appliedType})");
        ApplyRoute(route);
    }

    private bool IsRootLocation(string location, out bool hasQuery)
    {
        hasQuery = false;
        if (string.IsNullOrEmpty(location))
            return false;

        var queryIndex = location.IndexOf('?');
        hasQuery = queryIndex >= 0;
        var path = hasQuery ? location.Substring(0, queryIndex) : location;
        var segments = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 1 &&
               string.Equals(segments[0], RootRoute, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Runs on the tap, before the shell has navigated, so the status name and the dropdown
    ///     follow the finger. Waiting for <see cref="OnSectionActivated" /> meant the name only
    ///     changed once the pager had finished scrolling, which read as lag on the label.
    /// </summary>
    private void OnSectionChanging(string route)
    {
        if (!string.IsNullOrEmpty(RootRoute) &&
            !string.Equals(AppShell.SectionOf(route), RootRoute, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var query = ParseQuery(route);
            var mode = ResolveMode(query, out var modeFromQuery);
            var status = ResolveStatus(query, modeFromQuery);
            // Only when this is not the way back from a details page. This runs on the tab tap, before
            // the shell navigates, and it writes the very fields ResolveMode falls back to. Returning
            // from a details page re-activates the section, so on the way back this overwrote the panel
            // with whatever Mode held and the panel was lost before ApplyRoute ever looked at it.
            if (!_returningFromDetails)
            {
                _lastMode = mode;
                _lastStatus = status;
            }
            CloseStatusDropdown();
            CloseQuickInspector();
            UpdateContextBars();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS section changing failed: " + ex.Message);
        }
    }

    internal void ApplyRouteFromShell(string route)
    {
        if (string.IsNullOrEmpty(route))
            return;
        if (!string.IsNullOrEmpty(RootRoute) && !RouteTargetsRoot(route, RootRoute))
            return;
        ClearPendingRootRoute(route);
        if (!string.IsNullOrEmpty(RootRoute) && RouteTargetsRoot(route, RootRoute))
        {
            _rootResetSuppressedFor = RootRoute;
            _rootResetSuppressedAt = DateTime.UtcNow;
        }
        if (_applied &&
            _appliedSettingsRevision == SettingsViewModelBase.SettingsRevision &&
            string.Equals(_lastShellRoute, route, StringComparison.Ordinal) &&
            Vm != null &&
            _appliedMode >= 0 &&
            Vm.DisplayedMode == (AnimeListWorkModes)_appliedMode &&
            (Vm.AnimeItems?.Count ?? 0) > 0 &&
            AnimeGrid?.ItemsSource != null)
            return;
        _lastShellRoute = route;
        ApplyRoute(route);
    }

    private string _lastShellRoute;

    // The desktop sidebar derives its active sub-item from this page's VM
    // (top type), which only becomes correct once the route above has been
    // applied — refresh it now that it has, instead of relying on the
    // Shell Navigated event that fired with the previous panel's values.
    private void NotifySidebarSelectionRefresh()
    {
#if WINDOWS
        try { (Shell.Current as AppShell)?.DesktopSidebar?.RefreshSelection(); }
        catch { }
#endif
    }
#if DEBUG
    private System.Diagnostics.Stopwatch _smokeSw;
    private readonly List<string> _smokeEvents = new();

    private void RecordSmokeEvent(string tag)
    {
        if (_smokeSw == null)
            _smokeSw = System.Diagnostics.Stopwatch.StartNew();
        var ms = _smokeSw.ElapsedMilliseconds;
        lock (_smokeEvents)
        {
            _smokeEvents.Add($"{tag}@{ms}ms");
        }
    }

    internal string GetListComponentsReport()
    {
        string timeline;
        lock (_smokeEvents)
        {
            timeline = string.Join(" -> ", _smokeEvents);
        }
        return $"route={RootRoute} mode={_lastMode} status={_lastStatus} range={_rangeIndex} " +
               $"liveBound={_liveBound} loading={Vm?.Loading ?? false} " +
               $"displayed={Vm?.DisplayedItems?.Count ?? 0} total={Vm?.AnimeItems?.Count ?? 0} " +
               $"preview={_previewList?.Count ?? 0} timeline=[{timeline}]";
    }
#endif

    private void ApplyRoute(string route)
    {
        try
        {
#if DEBUG
            if (_smokeSw == null)
                _smokeSw = System.Diagnostics.Stopwatch.StartNew();
            RecordSmokeEvent($"applyRoute({route})");
#endif
            var query = ParseQuery(route);
            var mode = ResolveMode(query, out var modeFromQuery);
            // Consumed here, AFTER the resolve above rather than before it. Clearing it first meant
            // ResolveMode never saw the flag it is supposed to honour, and the panel was flattened to
            // the plain library anyway while the log cheerfully reported back=True.
            var returningFromDetails = _returningFromDetails;
            _returningFromDetails = false;
            var status = ResolveStatus(query, modeFromQuery, returningFromDetails);
            _detailsReturnStatus = -1;
            _detailsReturnMode = -1;
            var type = ResolveType(query, modeFromQuery);
            ParseTypeQuery(mode, type);
            ParseRangeQuery(query);

            // A genre or studio filter arrives on the pushed "animelist" route. Remembering what the
            // anime tab was showing is what lets RestoreTabAfterFilterPut it back on the way out.
            if (IsFilterMode(mode))
            {
                if (!_pushedAsFilter)
                {
                    _pushedAsFilter = true;
                    _tabMode = IsMangaLocation() ? (int)AnimeListWorkModes.Manga : (int)AnimeListWorkModes.Anime;
                    _tabStatus = DefaultStatusIndex;
                }
            }
            else
            {
                _pushedAsFilter = false;
            }

            var openStatusMenu = string.Equals(QueryValue(query, "menu", Menu), "status", StringComparison.OrdinalIgnoreCase);
            var forceReset = string.Equals(QueryValue(query, "reset", Reset), "1", StringComparison.Ordinal);
            Menu = null;
            Reset = null;
            // The query-backed properties are consumed above, so they must not leak into the
            // next entry. ApplyRoute also runs on a plain back-nav with no query at all, and a
            // Status left over from an earlier route kept ResolveStatus pinned to that stale
            // value, which is why returning from a details page reopened the default tab
            // instead of the one that had been selected.
Mode = null;
            Status = null;
            Type = null;
            RouteSeason = null;
            RouteYear = null;
            var targetUser = QueryValue(query, "user", SourceUser);
            SourceUser = null;
            if (!string.IsNullOrEmpty(targetUser))
            {
                Vm.ListSource = targetUser;
            }

            // Seasonal only: a route can name the season it wants to open, and it is read BEFORE the
            // already-showing check so that a route asking for a season other than the one on screen
            // is treated as a real change. Otherwise the check would pass on a matching work mode
            // and status and quietly keep the old grid while the route said something else.
            var routeSeason = ResolveSeason(query);
            var routeYear = ResolveYear(query);
            var seasonalRoute = routeSeason.HasValue && routeYear.HasValue;

            var settingsChanged = _appliedSettingsRevision != SettingsViewModelBase.SettingsRevision;
            var alreadyShowing =
                !forceReset &&
                !settingsChanged &&
                _applied &&
                _appliedMode == mode &&
                _appliedStatus == status &&
                string.Equals(_appliedType, type, StringComparison.Ordinal) &&
                string.Equals(_appliedUser, targetUser, StringComparison.OrdinalIgnoreCase) &&
                !(seasonalRoute && (routeSeason.Value != _shownSeason || routeYear.Value != _shownYear)) &&
                Vm.DisplayedMode == (AnimeListWorkModes)mode &&
                (Vm.AnimeItems?.Count ?? 0) > 0 &&
                (Vm.PanelFilterActive || (Vm.DisplayedItems?.Count ?? 0) > 0);
            Android.Util.Log.Info("MALPLUS",
                $"AnimeList apply route='{route ?? "(properties)"}' -> mode={mode} status={status} type={type} reset={forceReset} skip={alreadyShowing} settingsChanged={settingsChanged} applied=({_appliedMode},{_appliedStatus},{_appliedType})");
            if (alreadyShowing)
            {
                _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
                if (openStatusMenu)
                    ToggleContextMenu(ContextMenuKind.Status);
                else
                    CloseStatusDropdown();
                UpdateContextBars();
                return;
            }

            _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
            _applied = true;
            _appliedMode = mode;
            _appliedStatus = status;
            _appliedType = type;
            _appliedUser = targetUser;
            _lastMode = mode;
            _lastStatus = status;
            // The magnifier scopes itself to whatever the panel is showing, so text left over from
            // the previous one would silently filter the new panel by a term the user never typed
            // here. Closing it also puts the magnifier back where they expect it.
            if (!returningFromDetails)
            {
                CloseQuickInspector();
                ResetTemporaryFilters();
            }
            UpdateContextBars();

            _ = InitAndObserveAsync(mode, status, openStatusMenu, routeSeason, routeYear, !returningFromDetails);
            NotifySidebarSelectionRefresh();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS AnimeListPage ApplyRoute failed: " + ex);
        }
    }

    private static Dictionary<string, string> ParseQuery(string route)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(route))
            return result;
        var parts = route.Split(new[] { '?' }, 2);
        if (parts.Length < 2)
            return result;
        foreach (var pair in parts[1].Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split(new[] { '=' }, 2);
            var key = Uri.UnescapeDataString(kv[0]);
            if (result.ContainsKey(key))
                continue;
            result[key] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;
        }
        return result;
    }

    private static string QueryValue(Dictionary<string, string> query, string key, string fallback)
        => query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    /// <summary>
    ///     The season a route is asking for, if it names one.
    /// </summary>
    /// <remarks>
    ///     Parsed rather than cast: it arrives as text off the Shell route, and an unparseable value
    ///     means the route is not one of ours, which is no reason to throw away the season already
    ///     on screen.
    /// </remarks>
    private static Season? ResolveSeason(Dictionary<string, string> query)
    {
        var raw = QueryValue(query, "season", null);
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        return System.Enum.TryParse<Season>(raw, true, out var parsed) && parsed != Season.Unknown
            ? parsed
            : (Season?)null;
    }

    private static int? ResolveYear(Dictionary<string, string> query)
    {
        var raw = QueryValue(query, "year", null);
        return !string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, out var parsed) && parsed > 1990
            ? parsed
            : (int?)null;
    }

    private async Task InitAndObserveAsync(int mode, int status, bool openStatusMenu,
Season? routeSeason = null, int? routeYear = null, bool resetScroll = false)
    {
        try
        {
            var args = BuildArgs(mode, status);
            // Whether the content setting changed under the panel while it was on screen. Read before
            // the load, because the load is what replaces the rows, and afterwards it is too late to
            // know they were replaced on purpose.
            var contentChanged = _appliedContentTag != ContentFilter.CacheTag;
            _appliedContentTag = ContentFilter.CacheTag;
            // Opening Seasonal means the user wants the source now, so the background warmer stands
            // down instead of keeping requests queued ahead of theirs.
            SeasonCacheWarmer.StopWarming();
            await Vm.Init(args);
            SetLiveLibrary(true);
            TryBindLive();
            // Changing what the app is allowed to show asks a different question of the source, so the
            // panel reads again and opens at its first row. Left where the reader was, they would be
            // looking at row two hundred of a list that had just been replaced underneath them, and
            // that reads as a broken screen rather than as a setting having taken effect.
            if (contentChanged || resetScroll)
                ScrollGridToFirstRow();
            // Init resets the season to the current one whenever the args do not carry it, so a
            // route that named a season has to be applied on top afterwards. Doing it here rather
            // than before matters: the view model clears the season as part of initialising.
            if (mode == (int)AnimeListWorkModes.SeasonalAnime && routeSeason.HasValue && routeYear.HasValue &&
                (routeSeason.Value != _shownSeason || routeYear.Value != _shownYear))
            {
                _shownSeason = routeSeason.Value;
                _shownYear = routeYear.Value;
                await LoadSeasonAsync(ComposeSeason(_shownSeason, _shownYear));
            }
        }
        catch (Exception ex)
        {
            _applied = false;
            AppLog.Warn("AnimeList", "MALPLUS AnimeListPage Init failed: " + ex);
        }
        finally
        {
            UpdateContextBars();
            if (openStatusMenu)
                MainThread.BeginInvokeOnMainThread(() => ToggleContextMenu(ContextMenuKind.Status));
        }
    }

    /// <summary>
    ///     Both context bars read from the applied route, never from the VM, so they always say what
    ///     the grid is actually showing. The status bar replaces the "â‹®" glyph that used to sit inside
    ///     the Anime and Manga cells of the navigation bar: the four tabs were already centred, but
    ///     those two cells carried an extra element and the row read as off centre. The season bar is
    ///     Seasonal only and sits directly above the navigation so the grid never moves.
    /// </summary>
    private void UpdateContextBars()
    {
        try
        {
            var manga = _lastMode == (int)AnimeListWorkModes.Manga;
            var byGenre = _lastMode == (int)AnimeListWorkModes.AnimeByGenre;
            var byStudio = _lastMode == (int)AnimeListWorkModes.AnimeByStudio;
            var isList = _lastMode == (int)AnimeListWorkModes.Anime || manga;

            // The tag and note indicators are the only place they appear, and only here: they are
            // facts about the user's own entry, which is exactly what this panel is. Manga has the
            // same fields and deliberately does not show them.
            if (AnimeGrid != null)
            {
                AnimeGrid.ShowEntryIndicators = _lastMode == (int)AnimeListWorkModes.Anime;
                AnimeGrid.QuickStepEnabled = isList;
                AnimeGrid.DetailedListEnabled = isList;
            }

            // A genre or studio panel keeps the same bar, but it names the filter instead of a
            // status. Otherwise the bar said "Watching" over a grid of Drama, which is the one thing
            // it exists to prevent.
            var seasonal = _lastMode == (int)AnimeListWorkModes.SeasonalAnime;
            var topPanel = _lastMode == (int)AnimeListWorkModes.TopAnime ||
                           _lastMode == (int)AnimeListWorkModes.TopManga ||
                           _lastMode == (int)AnimeListWorkModes.MangaAdapted;

            // Seasonal, Top and Adapted are opened from More and only borrowed this page to show
            // themselves, so the tab bar is told to mark More instead. A genre or studio panel is
            // deliberately not in here: it is opened from a details page, it is part of the anime
            // section's own subject, and back from it leads back to that entry.
            // Seasonal, Top and Adapted are opened from More and only borrowed this page to show
            // themselves, so the tab bar is told to mark More instead. Genre and studio are not
            // in here even though they are panels too: they are opened from a details page and
            // back from them leads to that entry, so marking More would point the wrong way.
            EffectiveBottomNav?.SetSectionOverride(
                PanelOriginOf(_lastMode) == PanelOrigin.More ? "more" : null);
            // Seasonal gets the same bar as the list, with the season and the year standing in for
            // the status word. There is no status to choose on this panel, and the bar exists to
            // name what the grid is holding, so naming the season is exactly its job.
            StatusBar.IsVisible = isList || byGenre || byStudio || seasonal || topPanel;
#if WINDOWS
            DesktopStatusPills.IsVisible = isList;
            StatusWordGroup.IsVisible = !isList && (byGenre || byStudio);
            if (isList)
                RebuildDesktopStatusPills(manga);
            if ((Shell.Current as AppShell)?.DesktopSidebar is Controls.Desktop.DesktopSidebar sidebar)
            {
                var key = (AnimeListWorkModes)_lastMode switch
                {
                    AnimeListWorkModes.SeasonalAnime => "seasonal",
                    AnimeListWorkModes.TopAnime => "top_anime",
                    AnimeListWorkModes.TopManga => "top_manga",
                    AnimeListWorkModes.MangaAdapted => "adapted",
                    AnimeListWorkModes.Manga => "manga_list",
                    _ => "anime_list"
                };
                sidebar.SetContextOverride(key, parentHighlight: false);
            }
#else
            StatusWordGroup.IsVisible = isList || byGenre || byStudio;
#endif
#if WINDOWS
            SeasonSelectors.IsVisible = seasonal;
#else
            SeasonSelectors.IsVisible = seasonal && !_panelFilterOpen;
#endif
            TypeSelector.IsVisible = topPanel;
            if (topPanel)
            {
                TypeLabel.Text = _lastMode == (int)AnimeListWorkModes.TopAnime
                    ? TopTypeLabel(_topType)
                    : _lastMode == (int)AnimeListWorkModes.TopManga
                        ? _mangaTopType.ToString()
                        : AnimeAdaptedToAnimeQuery.ToDisplayName(_adaptedType);
            }

            // Only the tabs that are the whole ranking have a band to choose. On a filtered one
            // (Airing, TV, Upcoming) the endpoint returns that slice and its rows keep their own
            // global rank, so there is nothing here to page through: showing the control would offer
            // a choice that cannot mean anything.
            var rankedList = _lastMode == (int)AnimeListWorkModes.TopAnime
                                 ? _topType == TopAnimeType.General
                                 : _lastMode == (int)AnimeListWorkModes.TopManga &&
                                   _mangaTopType == MangaTopType.All;
            RangeSelector.IsVisible = topPanel && rankedList;
            if (rankedList)
                RangeLabel.Text = RangeLabelText(_rangeIndex);
            else if (byGenre || byStudio)
            {
                StatusLabel.Text = byGenre
                    ? _genreFilter?.ToString() ?? "Genre"
                    : _studioFilter?.ToString() ?? "Studio";
            }
            else if (isList)
            {
                var tabs = manga ? MangaStatusTabs : AnimeStatusTabs;
                var label = tabs.FirstOrDefault(tab => tab.StatusSelectorIndex == _lastStatus).Label;
                StatusLabel.Text = manga && label == "Watching" ? "Reading" : label ?? tabs[1].Label;
            }
            else if (seasonal)
            {
                SyncSeasonFromPanel();
            }

            PanelFilterBox.IsVisible = StatusBar.IsVisible && _panelFilterOpen;
            PanelFilterButton.IsVisible = StatusBar.IsVisible && !_panelFilterOpen;
            // The bar names one genre or studio and there is nothing else to switch to, so the
            // status chevron goes away and the sort control takes its place.
            if (StatusChevronButton != null)
                StatusChevronButton.IsVisible = !(byGenre || byStudio);
            var topMangaOrAdapted = _lastMode == (int)AnimeListWorkModes.TopManga ||
                                    _lastMode == (int)AnimeListWorkModes.MangaAdapted;
            if (SortButton != null)
                SortButton.IsVisible = StatusBar.IsVisible && (isList || byGenre || byStudio || seasonal || topMangaOrAdapted);
            UpdatePanelBackNavigation();
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeList", "MALPLUS context bars failed: " + ex.Message);
        }
    }


    private int ResolveMode(Dictionary<string, string> query, out bool fromQuery)
    {
        fromQuery = false;

        // FIRST, ahead of the query and ahead of the Mode property, because on this one navigation both
        // of those are unreliable. The list is coming back from a details page it opened itself, so the
        // panel that was on screen is the answer by definition: the query arrives empty and Mode has
        // just been re-applied by MAUI holding whatever the shell last had, which for a panel opened
        // off More is the plain library's own value. The log caught this going out as mode=1 and
        // coming back as mode=0 with _appliedMode still on 1, and the only branch that can do that is
        // the Mode property. Checking this flag after it, as it was, could never fire.
        if (_returningFromDetails && _appliedMode >= 0 &&
            System.Enum.IsDefined(typeof(AnimeListWorkModes), _appliedMode))
            return _appliedMode;

        if (query.TryGetValue("mode", out var raw) &&
            int.TryParse(raw, out var parsed) &&
            System.Enum.IsDefined(typeof(AnimeListWorkModes), parsed))
        {
            fromQuery = true;
            return parsed;
        }
        if (!string.IsNullOrWhiteSpace(Mode) &&
            int.TryParse(Mode, out var fromProperty) &&
            System.Enum.IsDefined(typeof(AnimeListWorkModes), fromProperty))
        {
            fromQuery = true;
            return fromProperty;
        }

        // Nothing at all asked for a mode: the panel the reader had open is still the one to reopen.
        // Falling back to "Anime" here is what made Seasonal, Top anime, Top manga, Adapted, and the
        // genre/studio panels all come back as the plain library list instead of themselves, which for a
        // Seasonal that is also what left the grid empty: the plain list filters by the status index,
        // and a library with nothing in that band has nothing to show.
        if (_appliedMode >= 0 && System.Enum.IsDefined(typeof(AnimeListWorkModes), _appliedMode))
            return _appliedMode;
        if (_lastMode >= 0 && System.Enum.IsDefined(typeof(AnimeListWorkModes), _lastMode))
            return _lastMode;

        if (string.Equals(RootRoute, "manga", StringComparison.OrdinalIgnoreCase))
            return (int)AnimeListWorkModes.Manga;
        if (string.Equals(RootRoute, "anime", StringComparison.OrdinalIgnoreCase))
            return (int)AnimeListWorkModes.Anime;

        return IsMangaLocation() ? (int) AnimeListWorkModes.Manga : (int) AnimeListWorkModes.Anime;
    }

    private static bool IsMangaLocation()
    {
        var location = Shell.Current?.CurrentState?.Location?.OriginalString ?? string.Empty;
        var path = location.Split(new[] { '?' }, 2)[0];
        foreach (var segment in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(segment, "manga", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private int ResolveStatus(Dictionary<string, string> query, bool fromQuery, bool returningFromDetails = false)
    {
        if (returningFromDetails)
        {
            if (_detailsReturnStatus >= 0 && _detailsReturnStatus <= MaxStatusIndex)
                return _detailsReturnStatus;
            if (_appliedStatus >= 0 && _appliedStatus <= MaxStatusIndex)
                return _appliedStatus;
            if (_lastStatus >= 0 && _lastStatus <= MaxStatusIndex)
                return _lastStatus;
        }

        if (fromQuery && query.TryGetValue("status", out var raw) &&
            int.TryParse(raw, out var parsed) && parsed >= 0 && parsed <= MaxStatusIndex)
            return parsed;
        return ResolveStatus();
    }

    private int ResolveStatus()
    {
        if (_detailsReturnStatus >= 0 && _detailsReturnStatus <= MaxStatusIndex)
            return _detailsReturnStatus;
        if (_appliedStatus >= 0 && _appliedStatus <= MaxStatusIndex)
            return _appliedStatus;
        if (_lastStatus >= 0 && _lastStatus <= MaxStatusIndex)
            return _lastStatus;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            if (int.TryParse(Status, out var parsed) && parsed >= 0 && parsed <= MaxStatusIndex)
                return parsed;
            return DefaultStatusIndex;
        }

        return DefaultStatusIndex;
    }

    private string ResolveType(Dictionary<string, string> query, bool fromQuery)
    {
        if (fromQuery && query.TryGetValue("type", out var raw) && !string.IsNullOrWhiteSpace(raw))
            return raw.Trim();
        return ResolveType();
    }

    private string ResolveType()
    {
        if (!string.IsNullOrWhiteSpace(Type))
            return Type.Trim();
        if (_appliedType != null)
            return _appliedType;
        return null;
    }

    private void ParseRangeQuery(Dictionary<string, string> query)
    {
        var raw = QueryValue(query, "range", null);
        if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw, out var parsed))
            return;
        // Clamped rather than rejected: the count is a constant the query knows nothing about, and a
        // hand-edited or stale route naming a band past the end should land on the last real band
        // instead of leaving the bar showing a range no grid was ever asked for.
        _rangeIndex = Math.Min(Math.Max(parsed, DefaultRangeIndex), AnimeTopQuery.RangeCount - 1);
    }

    private void ParseTypeQuery(int mode, string type)
    {
        if (string.IsNullOrWhiteSpace(type) && _appliedType != null)
            type = _appliedType;

        _topType = TopAnimeType.General;
        _mangaTopType = MangaTopType.All;
        _adaptedType = MangaAdaptedType.AiringNow;
        _genreFilter = null;
        _studioFilter = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            try
            {
                switch ((AnimeListWorkModes)mode)
                {
                    case AnimeListWorkModes.TopAnime:
                        _topType = (TopAnimeType)System.Enum.Parse(typeof(TopAnimeType), type);
                        break;
                    case AnimeListWorkModes.TopManga:
                        _mangaTopType = (MangaTopType)System.Enum.Parse(typeof(MangaTopType), type);
                        break;
                    case AnimeListWorkModes.MangaAdapted:
                        _adaptedType = (MangaAdaptedType)System.Enum.Parse(typeof(MangaAdaptedType), type);
                        break;
                }
            }
            catch
            {
                // fall back to defaults
            }
        }

        // The genre and the studio ride along in the same "type" parameter, because a mode has
        // exactly one of the three and the page already had a slot for it. Both are enum names, so
        // Enum.Parse resolves them; an unknown one leaves the filter null and the query falls back
        // to its default rather than throwing.
        //
        // The parse is NOT case insensitive here. Enum.TryParse would accept "gourmet" for
        // Gourmet, but it also accepts any casing, which is not the problem. The problem is the
        // reverse: a value that does not exist resolves to nothing and the page then silently shows
        // the default genre's results, so a bad chip looks like a broken chip. Comparing against the
        // real member names keeps that honest, and the caller sends exactly what it read off
        // ToString().
        if ((AnimeListWorkModes)mode == AnimeListWorkModes.AnimeByGenre)
            _genreFilter = System.Enum.GetNames(typeof(AnimeGenreSearch))
                .FirstOrDefault(name => string.Equals(name, type, StringComparison.Ordinal)) is { } genreName
                ? (AnimeGenreSearch)System.Enum.Parse(typeof(AnimeGenreSearch), genreName)
                : null;
        if ((AnimeListWorkModes)mode == AnimeListWorkModes.AnimeByStudio)
            _studioFilter = System.Enum.GetNames(typeof(AnimeStudios))
                .FirstOrDefault(name => string.Equals(name, type, StringComparison.Ordinal)) is { } studioName
                ? (AnimeStudios)System.Enum.Parse(typeof(AnimeStudios), studioName)
                : null;
    }


    private AnimeListPageNavigationArgs BuildArgs(int mode, int statusSelectorIndex)
    {
        var workMode = (AnimeListWorkModes)mode;
        SortOptions? sortOpt = _customSortOption;
        bool? sortDesc = _customSortDescending;

        if (Settings.IndividualSortPerList && (workMode == AnimeListWorkModes.Anime || workMode == AnimeListWorkModes.Manga))
        {
            var isManga = workMode == AnimeListWorkModes.Manga;
            var status = AnimeListViewModel.StatusFromIndex(statusSelectorIndex);
            if (Settings.TryGetPerListSort(isManga, status, out var opt, out var desc))
            {
                sortOpt = opt;
                sortDesc = desc;
            }
            else
            {
                sortOpt = isManga ? Settings.MangaSortOrder : Settings.AnimeSortOrder;
                sortDesc = Settings.AutoDescendingSorting
                    ? AnimeListViewModel.ResolveDefaultSortDescending(sortOpt.Value, isManga)
                    : (isManga ? Settings.IsMangaSortDescending : Settings.IsSortDescending);
            }
            _customSortOption = sortOpt;
            _customSortDescending = sortDesc;
        }

        switch (workMode)
        {
            case AnimeListWorkModes.Manga:
                return new AnimeListPageNavigationArgs(statusSelectorIndex, AnimeListWorkModes.Manga)
                {
                    CustomSortOption = sortOpt,
                    CustomSortDescending = sortDesc
                };
            case AnimeListWorkModes.Anime:
                // Never silently switch work mode when there is no session: let the
                // ViewModel surface its "log in or set it manually" notice instead.
                return new AnimeListPageNavigationArgs(statusSelectorIndex, AnimeListWorkModes.Anime)
                {
                    ListSource = Credentials.UserName,
                    CustomSortOption = sortOpt,
                    CustomSortDescending = sortDesc
                };
case AnimeListWorkModes.SeasonalAnime:
                    // Carries the season on show. This is what makes coming back from an anime open
                    // the season that was on screen instead of jumping to the current one, because
                    // these args are what the details page registers as its back navigation.
                    return AnimeListPageNavigationArgs.SeasonalFor(ComposeSeason(_shownSeason, _shownYear));
            case AnimeListWorkModes.TopAnime:
                // Carries the band on show, so opening an entry and coming back through the
                // registered back navigation reopens the band that was on screen instead of the
                // first one. Only the ranking itself has a band; a filtered tab ignores it.
                var topAnimeArgs = AnimeListPageNavigationArgs.TopAnime(_topType);
                topAnimeArgs.TopRangeIndex = _topType == TopAnimeType.General ? _rangeIndex : -1;
                return topAnimeArgs;
            case AnimeListWorkModes.TopManga:
                var topMangaArgs = AnimeListPageNavigationArgs.TopMangaCategory(_mangaTopType);
                topMangaArgs.TopRangeIndex = _mangaTopType == MangaTopType.All ? _rangeIndex : -1;
                return topMangaArgs;
            case AnimeListWorkModes.MangaAdapted:
                return AnimeListPageNavigationArgs.MangaAdapted(_adaptedType);
            case AnimeListWorkModes.AnimeByGenre:
                // Reached from a genre chip on the details page. The value travels as a query
                // parameter because this page rebuilds its own args from the route, so anything the
                // caller put in AnimeListPageNavigationArgs would be dropped on the way in.
                //
                // No fallback: a genre mode with no parsed filter is a routing mistake, and quietly
                // standing in Action's results would hide it. Dropping to plain Anime is the honest
                // outcome, because that is the mode the query would otherwise be lying about.
                return _genreFilter.HasValue
                    ? new AnimeListPageNavigationArgs(_genreFilter.Value)
                    : new AnimeListPageNavigationArgs(0, AnimeListWorkModes.Anime);
            case AnimeListWorkModes.AnimeByStudio:
                return _studioFilter.HasValue
                    ? new AnimeListPageNavigationArgs(_studioFilter.Value)
                    : new AnimeListPageNavigationArgs(0, AnimeListWorkModes.Anime);
            default:
                return AnimeListPageNavigationArgs.TopAnime(_topType);
        }
    }
}
