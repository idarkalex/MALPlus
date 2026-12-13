using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MALPlus.Controls.Desktop;

/// <summary>
///     Persistent Windows Desktop left navigation rail replacing the mobile top tabs and More menu.
///     Collapses completely on non-Windows platforms.
/// </summary>
public partial class DesktopSidebar : ContentView
{
    public const double ExpandedWidth = 220d;

    private static Color ActiveFill => ThemeService.CurrentAccent;
    private static Color ParentFill => ThemeService.CurrentAccent.WithAlpha(0.16f);
    private static Color ParentStroke => ThemeService.CurrentAccent.WithAlpha(0.50f);
    private static readonly Color DefaultLabelColor = Color.FromArgb("#C8D6E5");

    private static string _cachedUserName;
    private static string _cachedAvatarUrl;
    private static int _cachedCompletedCount;
    private static bool _isNavigating;

    private Shell _subscribedShell;
    private bool _profileRequested;

    public static readonly BindableProperty ActiveKeyProperty =
        BindableProperty.Create(nameof(ActiveKey), typeof(string), typeof(DesktopSidebar), default(string),
            propertyChanged: (b, _, _) => ((DesktopSidebar)b).RefreshSelection());

    public static readonly BindableProperty ParentHighlightProperty =
        BindableProperty.Create(nameof(ParentHighlight), typeof(bool), typeof(DesktopSidebar), false,
            propertyChanged: (b, _, _) => ((DesktopSidebar)b).RefreshSelection());

    public string ActiveKey
    {
        get => (string)GetValue(ActiveKeyProperty);
        set => SetValue(ActiveKeyProperty, value);
    }

    public bool ParentHighlight
    {
        get => (bool)GetValue(ParentHighlightProperty);
        set => SetValue(ParentHighlightProperty, value);
    }

    public DesktopSidebar()
    {
        InitializeComponent();

#if !WINDOWS
        IsVisible = false;
        WidthRequest = 0;
        MinimumWidthRequest = 0;
        MaximumWidthRequest = 0;
        RootBorder.IsVisible = false;
        RootBorder.WidthRequest = 0;
#else
        IsVisible = true;
        WidthRequest = ExpandedWidth;
        MinimumWidthRequest = ExpandedWidth;
        MaximumWidthRequest = ExpandedWidth;
        RootBorder.IsVisible = true;
#endif
        Loaded += (_, _) =>
        {
#if WINDOWS
            AttachToShell(Shell.Current);
            DisableSidebarKeyboardFocus();
            RefreshSelection();
#if WINDOWS
            SuppressShellFrameTransitions(Shell.Current);
#endif
            LoadProfileHeader();
#endif
        };
    }

#if WINDOWS
    private void DisableSidebarKeyboardFocus()
    {
        try
        {
            if (RootBorder?.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement rootEl)
                rootEl.XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Disabled;
            if (SidebarScroll?.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer sv)
            {
                sv.IsTabStop = false;
                sv.XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Disabled;
            }
        }
        catch { }
    }
#endif

    public void AttachToShell(Shell shell)
    {
#if WINDOWS
        if (shell != null && !ReferenceEquals(_subscribedShell, shell))
        {
            Unsubscribe();
            _subscribedShell = shell;
            _subscribedShell.Navigated += OnShellNavigated;
        }
        ThemeService.ThemeChanged -= OnThemeChanged;
        ThemeService.ThemeChanged += OnThemeChanged;
        RefreshSelection();
        LoadProfileHeader();
        SuppressShellFrameTransitions(shell);
#endif
    }

#if WINDOWS
    private object _suppressedShellRef;
    private Color _suppressedFrameBg;
    private Microsoft.UI.Xaml.Media.SolidColorBrush _suppressedFrameBrush;

    private void SuppressShellFrameTransitions(Shell shell)
    {
        try
        {
            if (shell?.Handler?.PlatformView is not Microsoft.UI.Xaml.DependencyObject root)
                return;

            var bg = ThemeService.CurrentBackground;
            // Walking the whole Shell tree + assigning frame backgrounds on
            // EVERY navigation was a visible chunk of the tab-switch stall
            // and flashed the sidebar. Once per shell+theme is enough:
            // transitions stay cleared and the brush only changes with bg.
            if (ReferenceEquals(_suppressedShellRef, shell) &&
                _suppressedFrameBg != null && _suppressedFrameBg.Equals(bg) &&
                _suppressedFrameBrush != null)
                return;

            var winBg = _suppressedFrameBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Windows.UI.Color.FromArgb(
                    (byte)(bg.Alpha * 255),
                    (byte)(bg.Red * 255),
                    (byte)(bg.Green * 255),
                    (byte)(bg.Blue * 255)));
            _suppressedShellRef = shell;
            _suppressedFrameBg = bg;

            var stack = new Stack<Microsoft.UI.Xaml.DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (current is Microsoft.UI.Xaml.Controls.Frame frame)
                {
                    if (frame.ContentTransitions != null && frame.ContentTransitions.Count > 0)
                        frame.ContentTransitions.Clear();
                    frame.Background = winBg;
                }

                var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(current);
                for (int i = 0; i < count; i++)
                {
                    var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(current, i);
                    if (child != null)
                        stack.Push(child);
                }
            }
        }
        catch { }
    }
#endif

    protected override void OnParentSet()
    {
        base.OnParentSet();
#if WINDOWS
        if (Parent != null)
        {
            AttachToShell(Shell.Current);
        }
#endif
    }

    private void Subscribe() => AttachToShell(Shell.Current);

    private void Unsubscribe()
    {
        if (_subscribedShell != null)
        {
            _subscribedShell.Navigated -= OnShellNavigated;
            _subscribedShell = null;
        }
        ThemeService.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged() => MainThread.BeginInvokeOnMainThread(() =>
    {
        RefreshSelection();
#if WINDOWS
        SuppressShellFrameTransitions(Shell.Current);
#endif
    });

    private static string _calendarContextKey = "cal_global";
    private string _activeSubKey;
    private string _lastSelectionKey;
    private string _lastSelectionSubKey;
    private bool _lastSelectionParentHighlight;
    private Color _lastSelectionAccent;
    private readonly Dictionary<string, (Border Row, Label Label)> _subItemMap = new(StringComparer.Ordinal);

    private void OnShellNavigated(object sender, ShellNavigatedEventArgs e)
        => MainThread.BeginInvokeOnMainThread(() =>
        {
            var loc = Shell.Current?.CurrentState?.Location?.OriginalString ?? string.Empty;
            if (!loc.Contains("animedetails", StringComparison.OrdinalIgnoreCase))
            {
                ActiveKey = null;
                ParentHighlight = false;
            }
            var resolved = !string.IsNullOrEmpty(ActiveKey) ? ActiveKey : ResolveActiveKeyFromShell();
            if (resolved is not ("top_anime" or "top_manga" or "adapted"))
            {
                _activeSubKey = null;
            }
            RefreshSelection();
#if WINDOWS
            SuppressShellFrameTransitions(Shell.Current);
#endif
            if (string.IsNullOrEmpty(_cachedUserName) || ProfileUsernameLabel.Text == "Log in")
                LoadProfileHeader();
        });

    public void SetContextOverride(string activeKey, bool parentHighlight = false)
    {
        ActiveKey = activeKey;
        ParentHighlight = parentHighlight;
        RefreshSelection();
    }

    public void RefreshSelection()
    {
#if WINDOWS
        try
        {
            var key = !string.IsNullOrEmpty(ActiveKey) ? ActiveKey : ResolveActiveKeyFromShell();

            // Derive the active sub-item from the VM (authoritative once its
            // route has applied; AnimeListPage re-triggers this refresh right
            // after applying its route). Shell.CurrentState.Location carries
            // no query string, so route parsing cannot be used.Deriving here
            // (before painting) is what makes intermediate navigation events
            // harmless: they resolve to the previous key/sub-key and the
            // final refresh after ApplyRoute corrects it in one paint.
            if (key is "top_anime" or "top_manga" or "adapted")
            {
                if (Shell.Current?.CurrentPage is Views.AnimeListPage currentList &&
                    currentList.BindingContext is MALPlus.XShared.ViewModels.Main.AnimeListViewModel currentVm)
                {
                    var expectedMode = key switch
                    {
                        "top_manga" => AnimeListWorkModes.TopManga,
                        "top_anime" => AnimeListWorkModes.TopAnime,
                        _ => AnimeListWorkModes.MangaAdapted
                    };
                    if (currentVm.WorkMode == expectedMode)
                    {
                        _activeSubKey = key + "_" + (key switch
                        {
                            "top_manga" => currentVm.MangaTopWorkMode.ToString(),
                            "top_anime" => currentVm.TopAnimeWorkMode.ToString(),
                            _ => currentVm.MangaAdaptedWorkMode.ToString()
                        });
                    }
                }
            }

            // Idempotency: Navigated/appearing/theme events fire several
            // refreshes per navigation; repainting identical colors still
            // invalidates and flashes the sidebar. Skip when nothing applied
            // would change (key, sub-key, parent highlight, accent).
            var accentNow = ThemeService.CurrentAccent;
            if (string.Equals(key, _lastSelectionKey, StringComparison.Ordinal) &&
                string.Equals(_activeSubKey, _lastSelectionSubKey, StringComparison.Ordinal) &&
                ParentHighlight == _lastSelectionParentHighlight &&
               (_lastSelectionAccent != null && _lastSelectionAccent.Equals(accentNow)))
                return;
            _lastSelectionKey = key;
            _lastSelectionSubKey = _activeSubKey;
            _lastSelectionParentHighlight = ParentHighlight;
            _lastSelectionAccent = accentNow;

            var items = new Dictionary<string, (Border Border, Label Label, Image Icon)>(StringComparer.Ordinal)
            {
                ["anime_list"] = (NavAnimeList, LabelAnimeList, IconAnimeList),
                ["seasonal"] = (NavSeasonal, LabelSeasonal, IconSeasonal),
                ["top_anime"] = (NavTopAnime, LabelTopAnime, IconTopAnime),
                ["cal_global"] = (NavGlobalCal, LabelGlobalCal, IconGlobalCal),
                ["cal_mine"] = (NavMySchedule, LabelMySchedule, IconMySchedule),
                ["manga_list"] = (NavMangaList, LabelMangaList, IconMangaList),
                ["top_manga"] = (NavTopManga, LabelTopManga, IconTopManga),
                ["adapted"] = (NavAdapted, LabelAdapted, IconAdapted),
                ["discover"] = (NavDiscover, LabelDiscover, IconDiscover),
                ["recommendations"] = (NavRecommendations, LabelRecommendations, IconRecommendations),
                ["articles"] = (NavArticles, LabelArticles, IconArticles),
                ["videos"] = (NavVideos, LabelVideos, IconVideos),
                ["forums"] = (NavForums, LabelForums, IconForums),
                ["clubs"] = (NavClubs, LabelClubs, IconClubs),
                ["notifications"] = (NavNotifications, LabelNotifications, IconNotifications),
                ["friends"] = (NavFriends, LabelFriends, IconFriends),
                ["feeds"] = (NavFeeds, LabelFeeds, IconFeeds),
                ["history"] = (NavHistory, LabelHistory, IconHistory),
                ["messaging"] = (NavMessages, LabelMessages, IconMessages),
                ["settings"] = (NavSettings, LabelSettings, IconSettings),
            };

            foreach (var (itemKey, entry) in items)
            {
                var isSelected = string.Equals(itemKey, key, StringComparison.Ordinal);
                if (isSelected)
                {
                    entry.Border.BackgroundColor = ParentHighlight ? ParentFill : ActiveFill;
                    entry.Border.Stroke = ParentHighlight ? ParentStroke : Colors.Transparent;
                    entry.Label.TextColor = Colors.White;
                    entry.Icon.Opacity = 1.0;
                }
                else
                {
                    entry.Border.BackgroundColor = Colors.Transparent;
                    entry.Border.Stroke = Colors.Transparent;
                    entry.Label.TextColor = DefaultLabelColor;
                    entry.Icon.Opacity = 0.78;
                }
            }

            foreach (var (subKey, subEntry) in _subItemMap)
            {
                var subActive = string.Equals(subKey, _activeSubKey, StringComparison.Ordinal);
                // Solid accent like the main items: the 16%-alpha parent fill
                // read as a faint outline and the active sub-item looked unmarked.
                subEntry.Row.BackgroundColor = subActive ? ActiveFill : Colors.Transparent;
                subEntry.Row.Stroke = Colors.Transparent;
                subEntry.Label.TextColor = subActive ? Colors.White : DefaultLabelColor;
            }
        }
        catch { }
#endif
    }

    private static string ResolveActiveKeyFromShell()
    {
        var currentPage = Shell.Current?.CurrentPage;
        if (currentPage is Views.CalendarPage calPage)
        {
            if (string.Equals(calPage.InitialMode, "mine", StringComparison.OrdinalIgnoreCase))
                return "cal_mine";
            if (string.Equals(calPage.InitialMode, "global", StringComparison.OrdinalIgnoreCase))
                return "cal_global";
            return _calendarContextKey;
        }
        if (currentPage is Views.AnimeListPage listPage)
        {
            var mode = (AnimeListWorkModes)listPage.CurrentWorkMode;
            switch (mode)
            {
                case AnimeListWorkModes.SeasonalAnime: return "seasonal";
                case AnimeListWorkModes.TopAnime: return "top_anime";
                case AnimeListWorkModes.TopManga: return "top_manga";
                case AnimeListWorkModes.MangaAdapted: return "adapted";
                case AnimeListWorkModes.Manga: return "manga_list";
            }

            // CurrentWorkMode lags the route on first appearance (the VM
            // still defaults to Anime until ApplyRoute runs), so a plain
            // mode read here marked the manga tab as anime_list. The
            // instance's root route is set at creation and always correct.
            if (string.Equals(listPage.RootRoute, "manga", StringComparison.OrdinalIgnoreCase))
                return "manga_list";
            if (string.Equals(listPage.RootRoute, "anime", StringComparison.OrdinalIgnoreCase))
                return "anime_list";

            var loc = Shell.Current?.CurrentState?.Location?.OriginalString ?? string.Empty;
            if (loc.Contains("///manga", StringComparison.OrdinalIgnoreCase))
                return "manga_list";
            return "anime_list";
        }

        var location = Shell.Current?.CurrentState?.Location?.OriginalString ?? string.Empty;
        var lower = location.ToLowerInvariant();
        if (lower.Contains("discover"))
            return "discover";
        if (lower.Contains("settings"))
            return "settings";
        if (lower.Contains("calendar"))
            return lower.Contains("mode=mine") ? "cal_mine" : _calendarContextKey;
        if (lower.Contains("recommendations"))
            return "recommendations";
        if (lower.Contains("articles"))
            return "articles";
        if (lower.Contains("videos"))
            return "videos";
        if (lower.Contains("forum"))
            return "forums";
        if (lower.Contains("club"))
            return "clubs";
        if (lower.Contains("notification"))
            return "notifications";
        if (lower.Contains("friends"))
            return "friends";
        if (lower.Contains("feeds"))
            return "feeds";
        if (lower.Contains("history"))
            return "history";
        if (lower.Contains("messag"))
            return "messaging";

        if (lower.Contains("manga"))
        {
            if (lower.Contains($"mode={(int)AnimeListWorkModes.TopManga}"))
                return "top_manga";
            if (lower.Contains($"mode={(int)AnimeListWorkModes.MangaAdapted}"))
                return "adapted";
            return "manga_list";
        }

        if (lower.Contains("anime"))
        {
            if (lower.Contains($"mode={(int)AnimeListWorkModes.SeasonalAnime}"))
                return "seasonal";
            if (lower.Contains($"mode={(int)AnimeListWorkModes.TopAnime}"))
                return "top_anime";
            return "anime_list";
        }

        return string.Empty;
    }

    private async void LoadProfileHeader()
    {
        try
        {
            // During cold boot, Authenticated can already be true from persisted settings while
            // Credentials.UserName is still null until Credentials.Init() finishes inside InitApp().
            if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
            {
                try { await InitializationRoutines.AwaitableCompletion.Task; } catch { }
            }

            if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    ProfileUsernameLabel.Text = "Log in";
                    ProfileSubLabel.Text = "Connect MAL account";
                    ApplyAvatar(null);
                });
                return;
            }

            var user = Credentials.UserName;
            MainThread.BeginInvokeOnMainThread(() => ProfileUsernameLabel.Text = user);

            if (string.Equals(_cachedUserName, user, StringComparison.OrdinalIgnoreCase) &&
                (!string.IsNullOrEmpty(_cachedAvatarUrl) || _cachedCompletedCount > 0))
            {
                ApplyAvatar(_cachedAvatarUrl);
                ProfileSubLabel.Text = _cachedCompletedCount > 0
                    ? $"{_cachedCompletedCount} Completed"
                    : "Profile & Stats";
                return;
            }

            if (_profileRequested)
                return;
            _profileRequested = true;

            var data = await DataCache.RetrieveProfileData(user);
            if (data == null)
                data = await new ProfileQuery(user).GetProfileData(false);

            if (data != null)
            {
                _cachedUserName = user;
                _cachedAvatarUrl = data.User?.ImgUrl;
                _cachedCompletedCount = data.AnimeCompleted;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    ApplyAvatar(_cachedAvatarUrl);
                    ProfileSubLabel.Text = _cachedCompletedCount > 0
                        ? $"{_cachedCompletedCount} Completed"
                        : "Profile & Stats";
                });
            }
        }
        catch { }
    }

    private string _appliedAvatarUrl;

    private void ApplyAvatar(string url)
    {
        // Reassigning Source on every navigation re-decodes/reloads the same
        // picture and flashed the header. Only touch the image when the URL
        // actually changed (null included).
        if (string.Equals(_appliedAvatarUrl, url, StringComparison.Ordinal))
            return;
        _appliedAvatarUrl = url;

        if (!string.IsNullOrWhiteSpace(url))
        {
            ProfileAvatarImage.Source = new UriImageSource
            {
                Uri = new Uri(url),
                CachingEnabled = true,
                CacheValidity = TimeSpan.FromMinutes(10)
            };
            ProfileAvatarImage.IsVisible = true;
            ProfileFallbackIcon.IsVisible = false;
        }
        else
        {
            ProfileAvatarImage.Source = null;
            ProfileAvatarImage.IsVisible = false;
            ProfileFallbackIcon.IsVisible = true;
        }
    }

    private static void DismissActiveQuickInspector()
    {
        if (Shell.Current?.CurrentPage is Views.AnimeListPage listPage)
            listPage.CloseQuickInspector();
    }

    private static async Task NavigateToRootAsync(string route, string section)
    {
        if (_isNavigating)
            return;
        _isNavigating = true;
        try
        {
            DismissActiveQuickInspector();
            var shell = Shell.Current;
            if (shell == null)
                return;

            MALPlus.Services.Navigation.BackRouter.Clear();
            var isList = string.Equals(section, "anime", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(section, "manga", StringComparison.OrdinalIgnoreCase);

            if (isList)
                Views.AnimeListPage.SetPendingRootRoute(route);

            if (shell.Navigation?.NavigationStack?.Count > 1)
            {
                try { await shell.Navigation.PopToRootAsync(false); }
                catch { }
            }

            await shell.GoToAsync(route);

            if (isList)
            {
                if (shell.CurrentPage is Views.AnimeListPage listPage)
                    listPage.ApplyRouteFromShell(route);
                else
                    Views.AnimeListPage.ClearPendingRootRoute(route);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("DesktopSidebar", $"MALPLUS DesktopSidebar route '{route}' failed: {ex.Message}");
        }
        finally
        {
            _isNavigating = false;
        }
    }

    private static void NavigateViaLocator(PageIndex page, object args = null, bool fromMore = false)
    {
        if (_isNavigating)
            return;
        _isNavigating = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                DismissActiveQuickInspector();
                // No PopToRoot here: it rendered the section root (anime
                // list) for a beat between peer pages (clubs -> forums).
                // The locator now navigates with an absolute route on the
                // desktop shell, replacing the stack in one transition;
                // root-page targets still clear the stack internally.

                if (fromMore && args is AnimeListPageNavigationArgs animeArgs)
                {
                    animeArgs.FromMore = true;
                    animeArgs.ResetBackNav = false;
                }

                ViewModelLocator.GeneralMain.Navigate(page, args);
            }
            catch (Exception ex)
            {
                AppLog.Warn("DesktopSidebar", $"MALPLUS DesktopSidebar nav '{page}' failed: {ex.Message}");
            }
            finally
            {
                _isNavigating = false;
            }
        });
    }

    private static async void NavigateShellRelative(string route)
    {
        try
        {
            DismissActiveQuickInspector();
            var shell = Shell.Current;
            if (shell == null)
                return;
            if (shell.Navigation?.NavigationStack?.Count > 1)
            {
                try { await shell.Navigation.PopToRootAsync(false); }
                catch { }
            }
            await shell.GoToAsync(route);
        }
        catch (Exception ex)
        {
            AppLog.Warn("DesktopSidebar", $"MALPLUS DesktopSidebar relative route '{route}' failed: {ex.Message}");
        }
    }

    private void OnProfileTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated)
        {
            NavigateShellRelative("login");
            return;
        }
        NavigateViaLocator(PageIndex.PageProfile, new ProfilePageNavigationArgs { TargetUser = Credentials.UserName });
    }

    private void OnSearchTapped(object sender, TappedEventArgs e) => NavigateShellRelative("search");
    private void OnAnimeListTapped(object sender, TappedEventArgs e) => _ = NavigateToRootAsync("///anime?mode=0&status=0", "anime");
    private void OnSeasonalTapped(object sender, TappedEventArgs e)
    {
        SetContextOverride("seasonal", parentHighlight: false);
        NavigateViaLocator(PageIndex.PageSeasonal, AnimeListPageNavigationArgs.Seasonal, fromMore: true);
    }

    private void OnTopAnimeTapped(object sender, TappedEventArgs e)
    {
        EnsureTopAnimeSubmenu();
        ToggleSubmenu(TopAnimeSubmenu, ArrowTopAnime);
    }

    private void OnGlobalCalendarTapped(object sender, TappedEventArgs e)
    {
        _calendarContextKey = "cal_global";
        SetContextOverride("cal_global", parentHighlight: false);
        NavigateShellRelative("calendar?mode=global");
    }

    private void OnMyScheduleTapped(object sender, TappedEventArgs e)
    {
        _calendarContextKey = "cal_mine";
        SetContextOverride("cal_mine", parentHighlight: false);
        NavigateShellRelative("calendar?mode=mine");
    }

    private void OnMangaListTapped(object sender, TappedEventArgs e) => _ = NavigateToRootAsync("///manga?mode=2&status=0", "manga");

    private void OnTopMangaTapped(object sender, TappedEventArgs e)
    {
        EnsureTopMangaSubmenu();
        ToggleSubmenu(TopMangaSubmenu, ArrowTopManga);
    }

    private void OnAdaptedTapped(object sender, TappedEventArgs e)
    {
        EnsureAdaptedSubmenu();
        ToggleSubmenu(AdaptedSubmenu, ArrowAdapted);
    }

    private void ToggleSubmenu(VerticalStackLayout container, Image arrow)
    {
        if (container == null)
            return;
        container.IsVisible = !container.IsVisible;
        if (arrow != null)
            arrow.Rotation = container.IsVisible ? 180 : 0;
    }

    private void EnsureTopAnimeSubmenu()
    {
        if (TopAnimeSubmenu == null || TopAnimeSubmenu.Children.Count > 0)
            return;

        foreach (TopAnimeType t in Enum.GetValues(typeof(TopAnimeType)))
        {
            var picked = t;
            var label = picked switch
            {
                TopAnimeType.General => "All time",
                TopAnimeType.Airing => "Airing",
                TopAnimeType.Upcoming => "Upcoming",
                TopAnimeType.Tv => "TV",
                TopAnimeType.Movies => "Movies",
                TopAnimeType.Ovas => "OVAs",
                TopAnimeType.Popular => "Popular",
                TopAnimeType.Favourited => "Favorited",
                _ => picked.ToString()
            };
            var subKey = $"top_anime_{picked}";
            AddSubmenuRow(TopAnimeSubmenu, subKey, label, () =>
            {
                _activeSubKey = subKey;
                NavigateViaLocator(PageIndex.PageTopAnime, AnimeListPageNavigationArgs.TopAnime(picked), fromMore: true);
                RefreshSelection();
#if WINDOWS
            SuppressShellFrameTransitions(Shell.Current);
#endif
            });
        }
    }

    private void EnsureTopMangaSubmenu()
    {
        if (TopMangaSubmenu == null || TopMangaSubmenu.Children.Count > 0)
            return;

        foreach (MangaTopType t in Enum.GetValues(typeof(MangaTopType)))
        {
            if (!ContentFilter.AllowsMangaSubcategory(t))
                continue;
            var picked = t;
            var label = picked switch
            {
                MangaTopType.All => "All time",
                MangaTopType.Manga => "Manga",
                MangaTopType.Novels => "Novels",
                MangaTopType.LightNovels => "Light Novels",
                MangaTopType.OneShots => "One-shots",
                MangaTopType.Doujinshi => "Doujinshi",
                MangaTopType.Manhwa => "Manhwa",
                MangaTopType.Manhua => "Manhua",
                MangaTopType.Popular => "Popular",
                MangaTopType.Favourited => "Favorited",
                _ => picked.ToString()
            };
            var subKey = $"top_manga_{picked}";
            AddSubmenuRow(TopMangaSubmenu, subKey, label, () =>
            {
                _activeSubKey = subKey;
                NavigateViaLocator(PageIndex.PageTopManga, AnimeListPageNavigationArgs.TopMangaCategory(picked), fromMore: true);
                RefreshSelection();
#if WINDOWS
            SuppressShellFrameTransitions(Shell.Current);
#endif
            });
        }
    }

    private void EnsureAdaptedSubmenu()
    {
        if (AdaptedSubmenu == null || AdaptedSubmenu.Children.Count > 0)
            return;

        foreach (MangaAdaptedType t in Enum.GetValues(typeof(MangaAdaptedType)))
        {
            var picked = t;
            var label = AnimeAdaptedToAnimeQuery.ToDisplayName(picked);
            var subKey = $"adapted_{picked}";
            AddSubmenuRow(AdaptedSubmenu, subKey, label, () =>
            {
                _activeSubKey = subKey;
                NavigateViaLocator(PageIndex.PageMangaAdapted, AnimeListPageNavigationArgs.MangaAdapted(picked), fromMore: true);
                RefreshSelection();
#if WINDOWS
            SuppressShellFrameTransitions(Shell.Current);
#endif
            });
        }
    }

    private void AddSubmenuRow(VerticalStackLayout parent, string subKey, string title, Action onTap)
    {
        var label = new Label
        {
            Text = title,
            FontFamily = "InterMedium",
            FontSize = 12,
            TextColor = DefaultLabelColor,
            VerticalOptions = LayoutOptions.Center,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        var row = new Border
        {
            BackgroundColor = Colors.Transparent,
            Stroke = Colors.Transparent,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(7) },
            HeightRequest = 29,
            Padding = new Thickness(10, 0),
            Content = label
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        row.GestureRecognizers.Add(tap);
        _subItemMap[subKey] = (row, label);
        parent.Children.Add(row);
    }
    private void OnDiscoverTapped(object sender, TappedEventArgs e) => _ = NavigateToRootAsync("///discover", "discover");
    private void OnRecommendationsTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PageRecomendations);
    private void OnArticlesTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PageArticles, new MalArticlesPageNavigationArgs { WorkMode = ArticlePageWorkMode.Articles, Source = PageIndex.PageMore });
    private void OnVideosTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PagePopularVideos);
    private void OnForumsTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PageForumIndex);
    private void OnClubsTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PageClubIndex);

    private void OnNotificationsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateShellRelative("login"); return; }
        NavigateViaLocator(PageIndex.PageNotificationHub);
    }

    private void OnFriendsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateShellRelative("login"); return; }
        NavigateViaLocator(PageIndex.PageFriends);
    }

    private void OnFeedsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateShellRelative("login"); return; }
        NavigateViaLocator(PageIndex.PageFeeds);
    }

    private void OnHistoryTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateShellRelative("login"); return; }
        NavigateViaLocator(PageIndex.PageHistory);
    }

    private void OnMessagingTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateShellRelative("login"); return; }
        NavigateViaLocator(PageIndex.PageMessanging);
    }

    private void OnSettingsTapped(object sender, TappedEventArgs e) => NavigateViaLocator(PageIndex.PageSettings);
}
