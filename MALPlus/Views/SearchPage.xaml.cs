using MALPlus.Controls;
using System.Collections.ObjectModel;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Models.Search;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Search;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Items;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.XShared.Utils;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(InitialQuery), "query")]
[QueryProperty(nameof(InitialMode), "mode")]
public partial class SearchPage : ContentPage, ITabSwipeHost
{
    private bool _initialized;
    private int _searchTabIndex;

    public string InitialQuery { get; set; }
    public string InitialMode { get; set; }

    private SearchPageViewModel MainVm => (SearchPageViewModel)BindingContext;
    private CharacterSearchViewModel CharVm => ViewModelLocator.CharacterSearch;
    public SearchEverywhereViewModel EverywhereVm => ViewModelLocator.SearchEverywhereViewModel;

    private string _allQuery;
    public string AllQuery
    {
        get => _allQuery;
        set { _allQuery = value; OnPropertyChanged(); }
    }

    public int SearchTabIndex
    {
        get => _searchTabIndex;
        set
        {
            _searchTabIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAllTabVisible));
            OnPropertyChanged(nameof(IsMainTabVisible));
            UpdateTabChipStyles();
        }
    }

    public bool IsAllTabVisible => SearchTabIndex == 0;
    public bool IsMainTabVisible => SearchTabIndex == 1 || SearchTabIndex == 2;

    private string _charQuery;
    public string CharQuery
    {
        get => _charQuery;
        set { _charQuery = value; OnPropertyChanged(); }
    }

    private string _musicQuery;
    public string MusicQuery
    {
        get => _musicQuery;
        set { _musicQuery = value; OnPropertyChanged(); }
    }

    private bool _musicLoading;
    public bool MusicLoading
    {
        get => _musicLoading;
        private set { _musicLoading = value; OnPropertyChanged(); }
    }

    private string _musicThemeType;
    private WebView _videoWebView;
    private VideoOverlayController _player;
    public ObservableCollection<ThemeSearchResultItem> MusicResults { get; } = new();

    // Forwarded property for XAML binding (CharacterSearch VM lives separately)
    public System.Collections.IEnumerable CharacterResults => CharVm.FoundCharacters;

    public SearchPage()
    {
        InitializeComponent();
#if WINDOWS
        if (SearchBackButton != null)
            SearchBackButton.IsVisible = true;
#endif
        BindingContext = ViewModelLocator.SearchPage;
        // Subscribed here rather than through XAML: the Focused attribute on an Entry does
        // not reach the handler on Android, so the dropdown never opened.
        SearchEntry.Focused += OnSearchEntryFocused;
            // Infinite scroll is list-level, so it lives on the grid's inner collection.
            ResultsGrid.Inner.SelectionMode = SelectionMode.Single;
            ResultsGrid.Inner.SelectionChanged += OnResultSelected;
            ResultsGrid.Inner.RemainingItemsThreshold = 4;
            ResultsGrid.Inner.RemainingItemsThresholdReachedCommand = MainVm?.LoadMoreCatalogueCommand;
            // Scrolling the results means the user has moved on from the dropdown, and there is
            // no scrim to catch the tap any more, so the scroll itself has to dismiss it.
            ResultsGrid.Inner.Scrolled += OnResultsScrolled;
        _player = new VideoOverlayController(EnsureVideoWebView, VideoOverlay, OverlayControls, FallbackNotice,
            onWebViewClosed: wv =>
            {
                if (_videoWebView != null)
                {
                    VideoOverlay.Remove(_videoWebView);
                    _videoWebView.Handler?.DisconnectHandler();
                    _videoWebView = null;
                }
            });
          }

protected override void OnDisappearing()
      {
          base.OnDisappearing();
          // The overlay is left on screen otherwise, so coming back to the tab finds it open.
          CloseRecentSearches();
          // Paired with the subscriptions in OnAppearing: static events outlive the page, so
          // leaving them attached kept every SearchPage ever created reachable from a root.
          StudioIconCache.IconResolved -= OnStudioIconResolved;
          StudioIconCache.MapReady -= OnStudioIconMapReady;
      }
  
      protected override async void OnAppearing()
      {
          base.OnAppearing();
          StudioIconCache.IconResolved -= OnStudioIconResolved;
          StudioIconCache.MapReady -= OnStudioIconMapReady;
          StudioIconCache.IconResolved += OnStudioIconResolved;
          StudioIconCache.MapReady += OnStudioIconMapReady;
          ResultsGrid?.InvalidateLayout();
          if (_initialized)
          {
              // Back from a result: the view models kept the results and the
              // tab, but the grid comes back at the top. Reapply the position
              // remembered in OnResultsScrolled instead of dropping the user
              // at the start of the list they were reading.
              MainThread.BeginInvokeOnMainThread(() =>
              {
                  try
                  {
                      switch (SearchTabIndex)
                      {
                          case 1:
                          case 2:
                              RestoreSearchScroll();
                              break;
                          case 5:
                              RestoreListScroll(GenreList, _genreListScrollIndex);
                              break;
                          case 6:
                              RestoreListScroll(StudioList, _studioListScrollIndex);
                              break;
                      }
                  }
                  catch (Exception ex)
                  {
                      AppLog.Warn("Search", "MALPLUS scroll restore on appearing failed: " + ex.Message);
                  }
              });
              return;
          }
        _initialized = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(InitialQuery))
            {
                if (InitialMode == "anime")
                {
                    SelectTab(1);
                    MainVm.Init(new SearchPageNavigationArgs { Anime = true, Query = InitialQuery, ForceQuery = true });
                }
                else if (InitialMode == "manga")
                {
                    SelectTab(2);
                    MainVm.Init(new SearchPageNavigationArgs { Anime = false, Query = InitialQuery, ForceQuery = true });
                }
                else
                {
                    // Global "All" search across MAL
                    AllQuery = InitialQuery;
                    SelectTab(0);
                    EverywhereVm.Init(new SearchPageNavigationArgs { Query = InitialQuery, ForceQuery = true });
                    MainVm.InternalQuery = InitialQuery;
                    CharQuery = InitialQuery;
                }
            }
            else
            {
                SelectTab(0);
                MainVm.Init(new SearchPageNavigationArgs { Anime = true, Query = "" });
            }
            MainVm.LoadRecentSearches();
            CharVm.Init(new SearchPageNavArgsBase());
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage Init failed: " + ex);
        }
    }

    private void OnSearchButtonClicked(object sender, EventArgs e)
    {
        if (sender is Button b && b.CommandParameter is string s && int.TryParse(s, out var idx))
        {
            SelectTab(idx);
        }
    }

    private void OnSearchTabTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not string s || !int.TryParse(s, out var idx))
            return;

        SelectTab(idx);
    }

    private void SelectTab(int idx)
    {
        SearchTabIndex = idx;
        CloseRecentSearches();
        SearchEntry?.Unfocus();
        CharSearchEntry?.Unfocus();
        AllSearchEntry?.Unfocus();
        StudioSearchEntry?.Unfocus();
        GenreSearchEntry?.Unfocus();
        UserSearchEntry?.Unfocus();
        MusicSearchEntry?.Unfocus();
        HideKeyboard();
        ScrollTabIntoView(idx);
        switch (idx)
        {
            case 0:
                if (!string.IsNullOrEmpty(AllQuery))
                    EverywhereVm.Init(new SearchPageNavigationArgs { Query = AllQuery, ForceQuery = true });
                break;
            case 1:
                MainVm.GenreSelectionGridVisibility = false;
                MainVm.AnimeSearch = true;
                _catalogueOpen = false;
                // A query typed on All is propagated into InternalQuery; landing
                // on a tab runs it there instead of showing the empty state.
                if (!string.IsNullOrWhiteSpace(MainVm.InternalQuery))
                    MainVm.SearchCommand.Execute(null);
                RestoreSearchScroll();
                break;
            case 2:
                MainVm.GenreSelectionGridVisibility = false;
                MainVm.AnimeSearch = false;
                _catalogueOpen = false;
                if (!string.IsNullOrWhiteSpace(MainVm.InternalQuery))
                    MainVm.SearchCommand.Execute(null);
                RestoreSearchScroll();
                break;
            case 3:
                if (!string.IsNullOrWhiteSpace(CharQuery))
                    DoCharacterSearch();
                else
                    CharVm.Init(new SearchPageNavArgsBase());
                break;
            case 4:
                if (!string.IsNullOrWhiteSpace(MusicQuery))
                    _ = ExecuteMusicSearchAsync();
                break;
            case 5:
                MainVm.EnsureGenresLoaded();
                RestoreListScroll(GenreList, _genreListScrollIndex);
                break;
            case 6:
                MainVm.Init(new SearchPageNavigationArgs { ByStudio = true, Anime = true, IsCatalogue = true });
                var studioIds = MainVm.AllStudioChoices
                    .Where(choice => choice.MalId > 0)
                    .Select(choice => choice.MalId);
                StudioIconCache.WarmMap(studioIds);
                RestoreListScroll(StudioList, _studioListScrollIndex);
                break;
            case 7:
                if (!string.IsNullOrWhiteSpace(MainVm.UserQuery))
                    _ = ExecuteUserSearchAsync();
                break;
        }
    }

    private int _tabStripGeneration;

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
            AppLog.Warn("Search", $"[SafeScrollToAsync] Scroll failed: {ex.Message}");
        }
    }

    private void ScrollTabIntoView(int idx)
    {
        // Same measured approach as AnimeDetailsPage ScrollSelectedTabIntoView:
        // ScrollToAsync(element, MakeVisible) measured against a moving strip
        // snapped it back to the start during fast scrolls. A computed target
        // clamped into range is deterministic, and the generation guard drops
        // scrolls that queued up behind a newer tab change.
        try
        {
            if (TabStripScroll == null || idx < 0)
                return;

            var buttons = new[] { TabAll, TabAnime, TabManga, TabCharacters, TabMusic, TabGenres, TabStudios, TabUsers };
            if (idx >= buttons.Length)
                return;

            var generation = ++_tabStripGeneration;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (generation != _tabStripGeneration)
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
                if (idx == firstVisibleIndex || idx == 0)
                {
                    targetX = 0;
                }
                else if (idx == lastVisibleIndex || idx >= buttons.Length - 1)
                {
                    targetX = maxScroll;
                }
                else
                {
                    var btn = buttons[idx];
                    if (btn == null || btn.Width <= 0)
                        return;
                    var btnCenter = paddingLeft + btn.X + (btn.Width / 2.0);
                    targetX = Math.Clamp(btnCenter - (viewport / 2.0), 0, maxScroll);
                }

                _ = SafeScrollToAsync(TabStripScroll, targetX, 0, true);
            });
        }
        catch { }
    }

    private void UpdateTabChipStyles()
    {
        if (TabAll == null || TabAnime == null || TabManga == null || TabCharacters == null || TabGenres == null || TabStudios == null || TabUsers == null || TabMusic == null)
            return;

        TabChipHelper.ApplyStyle(TabAll, _searchTabIndex == 0);
        TabChipHelper.ApplyStyle(TabAnime, _searchTabIndex == 1);
        TabChipHelper.ApplyStyle(TabManga, _searchTabIndex == 2);
        TabChipHelper.ApplyStyle(TabCharacters, _searchTabIndex == 3);
        TabChipHelper.ApplyStyle(TabMusic, _searchTabIndex == 4);
        TabChipHelper.ApplyStyle(TabGenres, _searchTabIndex == 5);
        TabChipHelper.ApplyStyle(TabStudios, _searchTabIndex == 6);
        TabChipHelper.ApplyStyle(TabUsers, _searchTabIndex == 7);
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        var next = _searchTabIndex + (direction > 0 ? 1 : -1);
        if (next < 0 || next > 7)
            return false;

        SelectTab(next);
        return true;
    }

    private void OnMusicSearchCompleted(object sender, EventArgs e) => _ = ExecuteMusicSearchAsync();
    private void OnMusicSearchClicked(object sender, EventArgs e) => _ = ExecuteMusicSearchAsync();

    private void OnClearMusicQueryClicked(object sender, TappedEventArgs e)
    {
        MusicQuery = string.Empty;
        MusicResults.Clear();
    }

    private void OnMusicTypeClicked(object sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string type)
        {
            _musicThemeType = string.Equals(type, "all", StringComparison.OrdinalIgnoreCase) ? null : type;
            TabChipHelper.ApplyStyle(MusicTypeAllBtn, _musicThemeType == null);
            TabChipHelper.ApplyStyle(MusicTypeOpBtn, _musicThemeType == "opening");
            TabChipHelper.ApplyStyle(MusicTypeEdBtn, _musicThemeType == "ending");
            if (!string.IsNullOrWhiteSpace(MusicQuery))
                _ = ExecuteMusicSearchAsync();
        }
    }

    private async Task ExecuteMusicSearchAsync()
    {
        var q = (MusicQuery ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(q))
            return;

        MusicLoading = true;
        try
        {
            var items = await ThemeSearchQuery.SearchAsync(q, _musicThemeType);
            MusicResults.Clear();
            foreach (var item in items)
                MusicResults.Add(item);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS Music search failed: " + ex.Message);
        }
        finally
        {
            MusicLoading = false;
        }
    }

    private void OnToggleShowAllStudiosClicked(object sender, EventArgs e)
    {
        if (MainVm != null)
            MainVm.ShowAllStudios = !MainVm.ShowAllStudios;
    }

    private void OnShowAllStudiosClicked(object sender, EventArgs e)
    {
        if (MainVm != null)
            MainVm.ShowAllStudios = true;
    }

    private async void OnMusicItemTapped(object sender, TappedEventArgs e)
    {
        var item = (e?.Parameter as ThemeSearchResultItem)
                   ?? (sender as BindableObject)?.BindingContext as ThemeSearchResultItem;
        if (item == null || item.AnimeId <= 0)
            return;

        await PlayMusicThemeAsync(item);
    }

    private async void OnMusicOpenAnimeTapped(object sender, TappedEventArgs e)
    {
        var raw = e?.Parameter ?? (sender as BindableObject)?.BindingContext;
        var item = raw as ThemeSearchResultItem ?? (raw as SearchEverywhereMusicItem)?.Theme;
        if (item == null || item.AnimeId <= 0)
            return;

        await OpenMusicAnimeAsync(item);
    }

    private static string ExtractCleanSongTitle(string songText)
    {
        if (string.IsNullOrWhiteSpace(songText))
            return string.Empty;
        var s = songText.Trim();
        var byIdx = s.IndexOf(" by ", StringComparison.OrdinalIgnoreCase);
        if (byIdx > 0)
            s = s.Substring(0, byIdx).Trim();
        return s.Trim('"', ' ');
    }

    private async Task PlayMusicThemeAsync(ThemeSearchResultItem item)
    {
        try
        {
            var isOpening = !string.Equals(item.ThemeType, "ED", StringComparison.OrdinalIgnoreCase);
            // Same construction as the details OP/ED rows: song/artist query for
            // the YouTube fallback, full theme line for episode-range matching.
            // (The long "AnimeTitle Song" query degraded the scrape to random hits.)
            var cleanSong = AnimeThemesHelper.ExtractOpEdSong(item.SongText);
            if (string.IsNullOrWhiteSpace(cleanSong))
                cleanSong = ExtractCleanSongTitle(item.SongText);
            var query = AnimeThemesHelper.BuildOpEdSearchQuery(item.SongText);
            if (string.IsNullOrWhiteSpace(query))
                query = $"{item.AnimeTitle} {cleanSong}".Trim();
            var request = new ThemeRequest(item.AnimeId, isOpening, item.Sequence, query, cleanSong, item.SongText);

            _player.HideFallbackNotice();
            MusicLoading = true;
            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            MusicLoading = false;

            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                await Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                _player.Play(resolution.Url, (failed, reason) => FallbackMusicPlaybackAsync(request, failed));
                if (resolution.IsFallback)
                    _player.ShowFallbackNotice(resolution.Source);
                return;
            }

            await Launcher.Default.OpenAsync(new Uri(
                "https://www.youtube.com/results?search_query=" + System.Net.WebUtility.UrlEncode(query)));
        }
        catch (Exception ex)
        {
            MusicLoading = false;
            AppLog.Warn("Search", "MALPLUS PlayMusicTheme failed: " + ex.Message);
        }
    }

    private async Task<(string Url, bool IsFallback)> FallbackMusicPlaybackAsync(ThemeRequest request, string failedUrl)
    {
        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(request, failedUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
            return (alternative.Url, false);

        var resolution = await ThemeVideoResolver.ResolveAsync(request, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            _player.Close();
            await Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return (null, false);
        }

        return (resolution.Url, resolution.IsFallback);
    }

    private void OnCloseVideoTapped(object sender, TappedEventArgs e) => _player?.Close();
    private void OnVideoOverlayTapped(object sender, TappedEventArgs e) => _player?.RevealControls();

    private WebView EnsureVideoWebView()
    {
        if (_videoWebView != null)
            return _videoWebView;

        _videoWebView = VideoWebViewHelper.CreatePlayerWebView();
        _videoWebView.ZIndex = 1;
#if WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(_videoWebView);
#endif
        VideoOverlay.Add(_videoWebView);
#if ANDROID
        _videoWebView.HandlerChanged += (s, e) =>
        {
            var pv = _videoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (pv != null)
                VideoWebViewHelper.ConfigurePlatformView(pv);
        };
        try
        {
            VideoWebViewHelper.ConfigurePlatformView(_videoWebView.Handler?.PlatformView as global::Android.Views.View);
        }
        catch { }
#endif
        return _videoWebView;
    }

    private async Task OpenMusicAnimeAsync(ThemeSearchResultItem item)
    {
        if (Shell.Current == null)
            return;

        var args = new AnimeDetailsPageNavigationArgs(item.AnimeId, item.AnimeTitle, null, null, null)
        {
            AnimeMode = true,
            Source = PageIndex.PageSearch
        };
        MauiDetailsNavigationHandoff.Set(args);
        await Shell.Current.GoToAsync($"animedetails?id={item.AnimeId}&title={Uri.EscapeDataString(item.AnimeTitle ?? string.Empty)}");
    }

    private void OnAllSearchCompleted(object sender, EventArgs e) => ExecuteAllSearch();
    private void OnAllSearchClicked(object sender, EventArgs e) => ExecuteAllSearch();
    private void OnClearAllQueryClicked(object sender, EventArgs e)
    {
        AllQuery = "";
        AllSearchEntry?.Focus();
    }

    private void OnClearCharQueryClicked(object sender, EventArgs e)
    {
        CharQuery = "";
        CharSearchEntry?.Focus();
    }

    private void OnClearStudioQueryClicked(object sender, EventArgs e)
    {
        MainVm.StudioFilterQuery = string.Empty;
        StudioSearchEntry?.Focus();
    }

    private void OnClearGenreQueryClicked(object sender, EventArgs e)
    {
        MainVm.GenreFilterQuery = string.Empty;
        GenreSearchEntry?.Focus();
    }

    private void OnSearchEntryHandlerChanged(object sender, EventArgs e)
    {
        if (sender is not Entry entry || entry.Handler?.PlatformView == null)
            return;

#if ANDROID
        if (entry.Handler.PlatformView is global::Android.Widget.EditText edit)
        {
            edit.Background = null;
            edit.SetBackgroundColor(global::Android.Graphics.Color.Transparent);
            edit.SetPadding(0, 0, 0, 0);
            edit.SetMinimumHeight(0);
            edit.Gravity = global::Android.Views.GravityFlags.CenterVertical |
                           global::Android.Views.GravityFlags.Start;
        }
#elif WINDOWS
        if (entry.Handler.PlatformView is Microsoft.UI.Xaml.Controls.TextBox textBox)
        {
            var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            textBox.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
            textBox.Background = transparent;
            textBox.Padding = new Microsoft.UI.Xaml.Thickness(0);
            textBox.MinHeight = 0;
            textBox.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            textBox.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            textBox.Resources["TextControlBackground"] = transparent;
            textBox.Resources["TextControlBackgroundPointerOver"] = transparent;
            textBox.Resources["TextControlBackgroundFocused"] = transparent;
            textBox.Resources["TextControlBorderBrush"] = transparent;
            textBox.Resources["TextControlBorderBrushPointerOver"] = transparent;
            textBox.Resources["TextControlBorderBrushFocused"] = transparent;
        }
#endif
    }

    private void ExecuteAllSearch()
    {
        CloseRecentSearches();
        var q = AllQuery?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            EverywhereVm.Init(new SearchPageNavigationArgs { Query = q, ForceQuery = true });
            MainVm.InternalQuery = q;
            MainVm.UserQuery = q;
            CharQuery = q;
            MusicQuery = q;
        }
    }

    private async void OnEverywhereItemTapped(object sender, EventArgs e)
    {
        if (sender is not BindableObject bo || bo.BindingContext is not ISearchEverywhereItem item)
            return;
        if (item is SearchEverywhereStudioItem studioItem)
        {
            await NavigateToStudioListAsync(studioItem.Studio);
            return;
        }
        if (item is SearchEverywhereAnimeItem anime)
            EverywhereVm.NavigateAnimeDetails(anime);
        else if (item is SearchEverywhereMangaItem manga)
            EverywhereVm.NavigateMangaDetails(manga);
        else if (item is SearchEverywhereCharacterItem ch)
            EverywhereVm.NavigateCharacterDetails(ch);
        else if (item is SearchEverywhereMusicItem music && music.Theme != null)
            await PlayMusicThemeAsync(music.Theme);
        else if (item is SearchEverywhereUserItem u)
            await NavigateToUserProfileAsync(u.Item?.Name);
        else if (item is SearchEverywherePersonItem p)
            EverywhereVm.NavigatePersonDetails(p);
    }

    private async Task NavigateToUserProfileAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return;
        try
        {
            AllSearchEntry?.Unfocus();
            UserSearchEntry?.Unfocus();
            HideKeyboard();
            await Shell.Current.GoToAsync($"profile?user={Uri.EscapeDataString(username)}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage user nav failed: " + ex.Message);
        }
    }

    private async Task NavigateToStudioListAsync(AnimeStudios studio)
    {
        try
        {
            AllSearchEntry?.Unfocus();
            StudioSearchEntry?.Unfocus();
            HideKeyboard();
            await Shell.Current.GoToAsync(
                $"animelist?mode={(int)AnimeListWorkModes.AnimeByStudio}&type={Uri.EscapeDataString(studio.ToString())}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage studio nav failed: " + ex.Message);
        }
    }

    private async Task NavigateToGenreListAsync(AnimeGenreSearch genre)
    {
        try
        {
            AllSearchEntry?.Unfocus();
            SearchEntry?.Unfocus();
            HideKeyboard();
            await Shell.Current.GoToAsync(
                $"animelist?mode={(int)AnimeListWorkModes.AnimeByGenre}&type={Uri.EscapeDataString(genre.ToString())}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage genre nav failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     A studio's logo arrived after the row that asked for it had already been bound, so it
    ///     gets pushed back in. One subscription for the whole list rather than one per studio.
    /// </summary>
    private void OnStudioIconResolved(int malId, string url)
    {
        var choices = MainVm.AllStudioChoices;
        if (choices == null || string.IsNullOrEmpty(url))
            return;
        foreach (var choice in choices)
        {
            if (choice.MalId == malId)
            {
                choice.IconUrl = url;
                return;
            }
        }
    }

    /// <summary>
    ///     The bulk map landed, so every row gets asked again rather than waiting for its own
    ///     single fetch to come back one at a time.
    /// </summary>
    private void OnStudioIconMapReady()
    {
        var choices = MainVm.AllStudioChoices;
        if (choices == null)
            return;
        foreach (var choice in choices)
            choice.IconUrl = StudioIconCache.GetIconUrl(choice.MalId);
    }

    private void OnSearchCompleted(object sender, EventArgs e)
    {
        CloseRecentSearches();
        try { MainVm.SearchCommand.Execute(null); } catch { }
    }

    // The dropdown hangs off the search bar: it opens when the bar takes focus and closes on
    // a tap anywhere else, on a picked entry, or on back. It is deliberately NOT closed from
    // Unfocused, because Android raises that the moment a finger lands inside the list, which
    // would close it before the row handled the tap. The scrim covers "tap outside" instead.
    private void OnSearchEntryFocused(object sender, FocusEventArgs e)
        => OpenRecentSearches();

    private void OpenRecentSearches()
    {
        if (IsRecentSearchesOpen)
            return;

        // Only an empty bar gets the list. With a query already typed it landed on top of the
        // results as an unexplained dark block whenever the entry regained focus.
        if (!string.IsNullOrWhiteSpace(SearchEntry?.Text))
            return;

        try
        {
            if (MainVm?.RecentSearches == null || MainVm.RecentSearches.Count == 0)
                return;
            RecentSearchesDrop.IsVisible = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS recent searches open failed: " + ex.Message);
        }
    }

    private void CloseRecentSearches()
    {
        try
        {
            if (!IsRecentSearchesOpen)
                return;

            RecentSearchesDrop.IsVisible = false;
            // Release the bar as well. While it keeps the focus, a tap on it raises no Focused
            // event, which is why the list used to open only every other time.
            SearchEntry.Unfocus();
        }
        catch { }
    }

    /// <summary>
    ///     Tracked off the dropdown itself. It used to read a scrim that no longer exists, because
    ///     the scrim was what broke scrolling: it covered the results grid and Android gave it the
    ///     touch first.
    /// </summary>
    private bool IsRecentSearchesOpen => RecentSearchesDrop?.IsVisible == true;

    private void OnRecentSearchRemoveTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (e?.Parameter is string q && !string.IsNullOrWhiteSpace(q))
                MainVm.RemoveRecentSearch(q);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS recent search remove failed: " + ex.Message);
        }
    }

    // The container below the search bar carries this. It used to be a full screen scrim, but
    // a transparent overlay that overlaps the bar is always above it on Android, and it
    // swallowed every tap meant for the rows, so the list only ever closed.
    /// <summary>
    ///     Scrolling the results dismisses the recent searches. With no scrim above the grid this is
    ///     what stops a leftover dropdown from hovering over the list the user is trying to read.
    /// </summary>
    private void OnResultsScrolled(object sender, ItemsViewScrolledEventArgs e)
    {
        // Kept live rather than sampled on the way out, because by the time back is pressed the
        // catalogue is on screen and the grid underneath is no longer the one being asked about.
        _searchScrollIndex = e.LastVisibleItemIndex;

        if (IsRecentSearchesOpen)
            CloseRecentSearches();
    }

    private void OnRecentSearchesDismissed(object sender, TappedEventArgs e)
        => CloseRecentSearches();

    private void OnRecentSearchRowTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (e?.Parameter is not string q || string.IsNullOrWhiteSpace(q))
                return;

            SearchEntry.Text = q;
            // Set the query directly instead of trusting the bar's binding to have flushed by
            // the time the command reads it: Search() bails out on an empty query.
            MainVm.InternalQuery = q;
            MainVm.SearchCommand.Execute(null);
            CloseRecentSearches();
            // Drop the focus too: while the bar keeps it, the next tap raises no Focused
            // event and the list would appear to be stuck shut.
            SearchEntry.Unfocus();
            HideKeyboard();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS recent search failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     A genre or studio was picked, so the poster grid is showing a catalogue rather than the
    ///     user's own results. Back has to unwind that before it would leave search.
    /// </summary>
    private bool _catalogueOpen;


    /// <summary>
    ///     Where the search grid was scrolled to, remembered so back returns there. The view model
    ///     had fields for exactly this and never wrote them, which is why leaving a catalogue and
    ///     coming back dropped the user at the top of the list.
    /// </summary>
    private int _searchScrollIndex;
    private int _genreListScrollIndex;
    private int _studioListScrollIndex;

    protected override bool OnBackButtonPressed()
    {
        // Back drops the dropdown first and only leaves the page once it is closed.
        if (IsRecentSearchesOpen)
        {
            CloseRecentSearches();
            return true;
        }

        // A catalogue opened from Genres or Studios is a layer inside search, not a page: back
        // returns to the list, at the row it was left at, and only the next back leaves.
        if (_catalogueOpen)
        {
            CloseCatalogue();
            return true;
        }

        SaveScrollPositions();
        return base.OnBackButtonPressed();
    }

    private void CloseCatalogue()
    {
        _catalogueOpen = false;
        SearchTabIndex = 0;
        // Clears the catalogue and recomputes the empty state in one go. Setting the mode instead
        // would repopulate from the search lists while the grid still held the catalogue, which is
        // how results and No results found ended up on screen together.
        MainVm.ClearCatalogueSession();
        RestoreSearchScroll();
    }

    /// <summary>
    ///     The scroll has to be applied after the tab is visible, or the grid has no height yet and
    ///     the position is discarded.
    /// </summary>
    private void RestoreSearchScroll()
    {
        if (_searchScrollIndex <= 0)
            return;
        try
        {
            ResultsGrid.Inner.ScrollTo(_searchScrollIndex, false);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    ///     Puts a picker list back where it was. Applied after the tab is up, since a
    ///     CollectionView has no height to scroll until it is visible and silently drops the position.
    /// </summary>
    private void RestoreListScroll(CollectionView list, int index)
    {
        if (list == null || index <= 0)
            return;
        try
        {
            list.ScrollTo(index, false);
        }
        catch (Exception)
        {
        }
    }

    private void SaveScrollPositions()
    {
        // Recorded continuously in OnResultsScrolled, so the grid position is already current. The
        // picker lists are not observed that way, so they are read on demand.
        _genreListScrollIndex = Math.Max(_genreListScrollIndex, 0);
        _studioListScrollIndex = Math.Max(_studioListScrollIndex, 0);
    }

    private static void HideKeyboard()
    {
#if ANDROID
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
        var inputManager = activity?.GetSystemService(global::Android.Content.Context.InputMethodService)
            as global::Android.Views.InputMethods.InputMethodManager;
        var token = activity?.Window?.DecorView?.WindowToken;
        if (inputManager != null && token != null)
            inputManager.HideSoftInputFromWindow(token, global::Android.Views.InputMethods.HideSoftInputFlags.None);
#endif
    }

    private async void OnResultTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not AnimeSearchItemViewModel item)
            return;
        await NavigateToResultAsync(item);
    }

    private async void OnResultSelected(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is AnimeSearchItemViewModel item)
            {
                ResultsGrid.Inner.SelectedItem = null;
                await NavigateToResultAsync(item);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage result nav failed: " + ex.Message);
        }
    }

    private async Task NavigateToResultAsync(AnimeSearchItemViewModel item)
    {
        CloseRecentSearches();
        SearchEntry.Unfocus();
        HideKeyboard();
        var titleQs = Uri.EscapeDataString(item.Title ?? string.Empty);
        var manga = !item.AnimeMode;
        var handoffArgs = new AnimeDetailsPageNavigationArgs(item.Id, item.Title, null, item,
            new SearchPageNavigationArgs
            {
                Query = MainVm.PrevQuery,
                Anime = item.AnimeMode,
                DisplayMode = MainVm.PrevArgs?.DisplayMode ?? SearchPageDisplayModes.Main
            })
        {
            Source = item.AnimeMode ? PageIndex.PageSearch : PageIndex.PageMangaSearch,
            AnimeMode = item.AnimeMode
        };
        var route = manga
            ? $"animedetails?id={item.Id}&title={titleQs}&manga=true"
            : $"animedetails?id={item.Id}&title={titleQs}";
        await MauiDetailsNavigationHandoff.NavigateAsync(route, handoffArgs);
    }

private async void OnGenreStudioSelected(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is SearchChoiceItem choice)
            {
                ((CollectionView)sender).SelectedItem = null;
                if (choice.Value is AnimeStudios studio)
                {
                    await NavigateToStudioListAsync(studio);
                    return;
                }

                // Genres go to the same poster grid as studios, which brings the panel filter
                // and the sort control with it instead of the inline catalogue this page used
                // to paint.
                if (choice.Value is AnimeGenreSearch genre)
                    await NavigateToGenreListAsync(genre);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage genre/studio failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Tapping a format chip in the bottom bar toggles it. Several can be marked at once and
    ///     they combine as a union, so OVA plus TV shows both.
    /// </summary>
    private void OnTypeFilterTapped(object sender, TappedEventArgs e)
    {
        if (e?.Parameter is not SearchTypeFilterChip chip)
            return;
        CloseRecentSearches();
        MainVm.ToggleTypeFilter(chip);
    }

    private async void OnSearchBackClicked(object sender, EventArgs e)
    {
        try
        {
            if (Navigation?.NavigationStack?.Count > 1)
                await Navigation.PopAsync();
            else if (Shell.Current is AppShell appShell)
                await appShell.SwitchRootTabAsync("///discover");
            else
                await Shell.Current.GoToAsync("///discover");
        }
        catch { }
    }

    /// <summary>
    ///     The clear button: text, results and filters all go, so the page is left as it was before
    ///     anything was typed. The dropdown is closed too, and the bar unfocused, otherwise the
    ///     keyboard stays up over an empty page.
    /// </summary>
    private void OnClearQueryClicked(object sender, EventArgs e)
    {
        try
        {
            CloseRecentSearches();
            SearchEntry.Text = "";
            MainVm.ClearSearch();
            SearchEntry.Unfocus();
            HideKeyboard();
        }
catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage clear failed: " + ex.GetType().Name);
        }
    }

    private void OnCharacterSearchCompleted(object sender, EventArgs e) => DoCharacterSearch();
    private void OnCharacterSearchClicked(object sender, EventArgs e) => DoCharacterSearch();

    private void DoCharacterSearch()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(CharQuery)) return;
            CharVm.SearchCharacters(CharQuery.Trim());
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS Character search failed: " + ex.Message);
        }
    }

    private async void OnCharacterSelected(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is FavouriteViewModel item)
            {
                ((CollectionView)sender).SelectedItem = null;
                CharSearchEntry.Unfocus();
                HideKeyboard();
                if (int.TryParse(item.Data.Id, out int id))
                    await Shell.Current.GoToAsync($"character?id={id}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage character nav failed: " + ex.Message);
        }
    }

    private void OnUserSearchCompleted(object sender, EventArgs e) => _ = ExecuteUserSearchAsync();
    private void OnUserSearchClicked(object sender, EventArgs e) => _ = ExecuteUserSearchAsync();

    private void OnClearUserQueryClicked(object sender, EventArgs e)
    {
        MainVm.ClearUserSearch();
        UserSearchEntry?.Focus();
    }

    private async Task ExecuteUserSearchAsync()
    {
        var q = MainVm.UserQuery?.Trim();
        if (string.IsNullOrEmpty(q) || q.Length < 2)
            return;

        UserSearchEntry?.Unfocus();
        HideKeyboard();
        await MainVm.SearchUsersAsync(q);
    }

    private async void OnUserSelected(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is MALPlus.Models.Models.MalSpecific.MalFriend selected)
            {
                ((CollectionView)sender).SelectedItem = null;
                await NavigateToUserProfileAsync(selected.User?.Name);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Search", "MALPLUS SearchPage user select failed: " + ex.Message);
        }
    }
}
