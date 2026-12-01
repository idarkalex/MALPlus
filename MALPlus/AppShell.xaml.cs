using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.Views;
using MALPlus.Services;

namespace MALPlus;

public partial class AppShell : Shell
{
    public static string CurrentRootSection { get; private set; } = "anime";

    internal static void SetCurrentRootSection(string section)
    {
        if (!string.IsNullOrWhiteSpace(section))
            CurrentRootSection = section.ToLowerInvariant();
    }

    public AppShell()
    {
        InitializeComponent();

        BuildSections();

#if WINDOWS
        var sheetColor = MALPlus.Services.ThemeService.CurrentSheet;
        FlyoutBehavior = FlyoutBehavior.Locked;
        FlyoutWidth = Controls.Desktop.DesktopSidebar.ExpandedWidth;
        FlyoutBackgroundColor = sheetColor;
        _desktopSidebar = new Controls.Desktop.DesktopSidebar();
        FlyoutContent = _desktopSidebar;
        _desktopSidebar.AttachToShell(this);
        Loaded += (_, _) => Platforms.Windows.DesktopInputHandler.Attach(Window ?? Application.Current?.Windows?.FirstOrDefault());
        HandlerChanged += (_, _) => Platforms.Windows.DesktopInputHandler.Attach(Window ?? Application.Current?.Windows?.FirstOrDefault());
#endif

        // Push routes
#if WINDOWS
        Routing.RegisterRoute("animedetails", typeof(Views.Desktop.DesktopAnimeDetailsPage));
#else
        Routing.RegisterRoute("animedetails", typeof(AnimeDetailsPage));
#endif
        Routing.RegisterRoute("animelist", typeof(AnimeListPage));
        Routing.RegisterRoute("login", typeof(LogInPage));
        Routing.RegisterRoute("search", typeof(SearchPage));
        Routing.RegisterRoute("calendar", typeof(CalendarPage));
        Routing.RegisterRoute("profile", typeof(ProfilePage));

        Routing.RegisterRoute("settings", typeof(SettingsPage));
        Routing.RegisterRoute("articles", typeof(ArticlesPage));
        Routing.RegisterRoute("videos", typeof(VideosPage));
        Routing.RegisterRoute("forums", typeof(ForumsIndexPage));
        Routing.RegisterRoute("forumboard", typeof(ForumsBoardPage));
        Routing.RegisterRoute("forumtopic", typeof(ForumsTopicPage));
        Routing.RegisterRoute("forumnewtopic", typeof(ForumNewTopicPage));
        Routing.RegisterRoute("forumreply", typeof(ForumReplyPage));
        Routing.RegisterRoute("history", typeof(HistoryPage));
        Routing.RegisterRoute("feeds", typeof(FeedsPage));
        Routing.RegisterRoute("friends", typeof(FriendsPage));
        Routing.RegisterRoute("wallpapers", typeof(WallpapersPage));
        Routing.RegisterRoute("messaging", typeof(MessagingPage));
        Routing.RegisterRoute("messagedetails", typeof(MessageDetailsPage));
        Routing.RegisterRoute("clubs", typeof(ClubsIndexPage));
        Routing.RegisterRoute("clubdetails", typeof(ClubDetailsPage));
        Routing.RegisterRoute("listcomparison", typeof(ListComparisonPage));
        Routing.RegisterRoute("notifications", typeof(NotificationsHubPage));
        Routing.RegisterRoute("recommendations", typeof(RecommendationsPage));
        Routing.RegisterRoute("character", typeof(CharacterDetailsPage));
        Routing.RegisterRoute("staff", typeof(StaffDetailsPage));
        Routing.RegisterRoute("discoveryresults", typeof(DiscoveryResultsPage));
        Routing.RegisterRoute("seasonthemes", typeof(SeasonThemesPage));
        Routing.RegisterRoute("randomtheme", typeof(RandomThemePage));
        Routing.RegisterRoute("welcomesetup", typeof(WelcomeSetupPage));

        ViewModelLocator.LogIn.LogOutRequested += OnLogOutRequested;
    }

    private async void OnLogOutRequested(object sender, EventArgs e)
    {
        try
        {
            if (Credentials.Authenticated)
                return;

            await Shell.Current?.GoToAsync("login");
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS sign-out navigation failed: " + ex.Message);
        }
    }

#if WINDOWS
    private Controls.Desktop.DesktopSidebar _desktopSidebar;
    internal Controls.Desktop.DesktopSidebar DesktopSidebar => _desktopSidebar;
    private readonly Dictionary<string, WeakReference<Views.AnimeListPage>> _rootListPages = new();
#endif
    private string _lastNavigatedSection;

#if ANDROID
    private void PaintPagers()
    {
        var background = ResolveBackground();
        if (background is not global::Android.Graphics.Color color)
            return;

        if (Handler?.PlatformView is global::Android.Views.View root)
            PaintPagers(root, color);
    }

    private static global::Android.Graphics.Color? ResolveBackground()
    {
        try
        {
            if (Application.Current?.Resources != null &&
                Application.Current.Resources.TryGetValue("EmBackground", out var value))
            {
                if (value is global::Android.Graphics.Color androidColor)
                    return androidColor;

                if (value is Color mauiColor)
                    return new global::Android.Graphics.Color(
                        (int)(mauiColor.Red * 255), (int)(mauiColor.Green * 255), (int)(mauiColor.Blue * 255),
                        (int)(mauiColor.Alpha * 255));
            }
        }
        catch { }

        return null;
    }

    private static void PaintPagers(global::Android.Views.View view, global::Android.Graphics.Color color)
    {
        if (view is global::AndroidX.RecyclerView.Widget.RecyclerView list)
            list.OverScrollMode = global::Android.Views.OverScrollMode.Never;
        else if (view is global::AndroidX.Core.Widget.NestedScrollView scroll)
            scroll.OverScrollMode = global::Android.Views.OverScrollMode.Never;

        if (view is global::AndroidX.ViewPager2.Widget.ViewPager2 viewPager)
        {
            viewPager.SetBackgroundColor(color);
            viewPager.OverScrollMode = global::Android.Views.OverScrollMode.Never;

            for (int i = 0; i < viewPager.ChildCount; i++)
            {
                if (viewPager.GetChildAt(i) is not global::AndroidX.RecyclerView.Widget.RecyclerView recyclerView)
                    continue;

                recyclerView.SetBackgroundColor(color);
                recyclerView.SetItemAnimator(null);
            }
        }

        if (view is global::Android.Views.ViewGroup group)
        {
            for (int i = 0; i < group.ChildCount; i++)
                PaintPagers(group.GetChildAt(i), color);
        }
    }
#else
    private void PaintPagers() { }
#endif

    public void RefreshTheme()
    {
        PaintPagers();
#if WINDOWS
        FlyoutBackgroundColor = MALPlus.Services.ThemeService.CurrentSheet;
        _desktopSidebar?.RefreshSelection();
#else
        if (CurrentPage is Views.MainTabsPage tabs)
            tabs.RefreshTheme();
#endif
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();

#if ANDROID
        if (Handler != null)
        {
            PaintPagers();
            Dispatcher.Dispatch(PaintPagers);
        }
#endif
    }

    public async Task SwitchRootTabAsync(string route)
    {
        if (string.IsNullOrWhiteSpace(route))
            return;

        if (Navigation?.NavigationStack?.Count > 1)
        {
            try
            {
                await Navigation.PopToRootAsync(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine("MALPLUS SwitchRootTab PopToRoot failed: " + ex.Message);
            }
        }

#if WINDOWS
        await GoToAsync(route);
        var targetSection = SectionOf(route);
        if (!string.IsNullOrEmpty(targetSection) &&
            _rootListPages.TryGetValue(targetSection, out var listRef) &&
            listRef.TryGetTarget(out var listPage))
        {
            listPage.ApplyRouteFromShell(route);
        }
        else if (CurrentPage is Views.AnimeListPage currentListPage)
        {
            currentListPage.ApplyRouteFromShell(route);
        }
#else
        if (CurrentPage is Views.MainTabsPage tabs)
        {
            await tabs.NavigateToRouteAsync(route);
        }
        else
        {
            await GoToAsync("//main");
            if (CurrentPage is Views.MainTabsPage tabsAfter)
                await tabsAfter.NavigateToRouteAsync(route);
        }
#endif
    }

    private readonly System.Diagnostics.Stopwatch _navStopwatch = new();
    private string _currentNavTarget;

    internal static bool IsRootSectionLocation(string location)
    {
        if (string.IsNullOrEmpty(location))
            return false;
        var path = location.Split('?')[0].Trim('/');
        return path == "anime" || path == "manga" || path == "discover" || path == "more";
    }

    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        base.OnNavigating(args);
        PaintPagers();

        try
        {
            _currentNavTarget = args?.Target?.Location?.OriginalString;
            _navStopwatch.Restart();
            AppLog.Debug("Navigation", $"Navigating to '{_currentNavTarget}'");
        }
        catch { }
    }

    protected override void OnNavigated(ShellNavigatedEventArgs args)
    {
        base.OnNavigated(args);

        try
        {
            _navStopwatch.Stop();
            var ms = _navStopwatch.ElapsedMilliseconds;
            var loc = args?.Current?.Location?.OriginalString ?? _currentNavTarget ?? "unknown";
            if (ms >= 400)
                AppLog.Warn("Performance", $"[Lag] Slow navigation to '{loc}' took {ms}ms");
            else
                AppLog.Info("Navigation", $"Navigated to '{loc}' in {ms}ms");
        }
        catch { }

        if (!Credentials.Authenticated &&
            (args?.Current?.Location?.OriginalString?.Contains("login") ?? false) != true)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await GoToAsync("login");
                }
                catch (Exception)
                {
                }
            });
            return;
        }

        PaintPagers();

#if WINDOWS
        try
        {
            var location = args?.Current?.Location?.OriginalString;
            var section = SectionOf(location);

            Views.AnimeListPage.DismissAllDropdowns();
            if (!string.IsNullOrEmpty(location) && CurrentPage is Views.AnimeListPage listPage)
            {
                if (location.Contains('?'))
                    listPage.ApplyRouteFromShell(location);
                else if (!string.Equals(section, _lastNavigatedSection, StringComparison.OrdinalIgnoreCase))
                    listPage.ApplyRootLocation(location);
            }

            _lastNavigatedSection = section;

            if (!string.IsNullOrEmpty(section))
            {
                SetCurrentRootSection(section);
                foreach (var (_, reference) in _rootListPages)
                {
                    if (reference.TryGetTarget(out var page))
                        page.SetLiveLibrary(true);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS root route apply failed: " + ex.GetType().Name);
        }
#endif
    }

    internal static string SectionOf(string location)
    {
        if (string.IsNullOrEmpty(location))
            return null;

        var path = location.Split(new[] { '?' }, 2)[0];
        foreach (var segment in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            switch (segment.ToLowerInvariant())
            {
                case "discover":
                case "anime":
                case "manga":
                case "more":
                    return segment.ToLowerInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// Feature toggle for the experimental Option-A Netflix/Crunchyroll Discover Home on branch discover-test.
    /// Set to false to restore classic DiscoverPage immediately.
    /// </summary>
    public static bool UseDiscoverHomeTest { get; set; } = true;

    private void BuildSections()
    {
#if WINDOWS
        var section = new ShellSection();
        var contents = new List<ShellContent>();
        foreach (var (route, title, pageType) in new (string, string, Type)[]
        {
            ("discover", "Discover", UseDiscoverHomeTest ? typeof(Views.DiscoverHomeTestPage) : typeof(Views.DiscoverPage)),
            ("anime", "Anime", typeof(Views.AnimeListPage)),
            ("manga", "Manga", typeof(Views.AnimeListPage)),
            ("more", "More", typeof(Views.MorePage))
        })
        {
            var content = Section(route, title, pageType, page =>
            {
                if (page is Views.AnimeListPage listPage)
                {
                    _rootListPages[route] = new WeakReference<Views.AnimeListPage>(listPage);
                    if (string.Equals(route, "manga", StringComparison.OrdinalIgnoreCase))
                    {
                        Dispatcher.Dispatch(async () =>
                        {
                            try
                            {
                                await MALPlus.XShared.BL.InitializationRoutines.AwaitableCompletion.Task;
                                listPage.PreloadRootData();
                            }
                            catch { }
                        });
                    }
                }
                else if (page is Views.MorePage morePage)
                {
                    Dispatcher.Dispatch(async () =>
                    {
                        try
                        {
                            await MALPlus.XShared.BL.InitializationRoutines.AwaitableCompletion.Task;
                            morePage.Preload();
                        }
                        catch { }
                    });
                }
            });
            contents.Add(content);
            section.Items.Add(content);
        }

        var currentItemProperty = typeof(ShellSection).GetProperty("CurrentItem",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        if (currentItemProperty != null && currentItemProperty.CanWrite)
            currentItemProperty.SetValue(section, contents[1]);

        var item = new ShellItem();
        item.Items.Add(section);
        Items.Add(item);
#else
        var mainContent = new ShellContent
        {
            Title = "MAL+",
            Route = "main",
            ContentTemplate = new DataTemplate(() => new Views.MainTabsPage())
        };
        var section = new ShellSection();
        section.Items.Add(mainContent);
        var item = new ShellItem();
        item.Items.Add(section);
        Items.Add(item);
#endif
    }

#if WINDOWS
    private static ShellContent Section(string route, string title, Type pageType,
        Action<Page> onCreated = null)
    {
        var content = new ShellContent
        {
            Title = title,
            Route = route
        };

        var templateProperty = typeof(ShellContent).GetProperty("ContentTemplate",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);

        if (templateProperty != null && templateProperty.CanWrite)
        {
            templateProperty.SetValue(content, new DataTemplate(() =>
            {
                var page = (Page)Activator.CreateInstance(pageType);
                if (page is Views.AnimeListPage listPage)
                {
                    listPage.RootRoute = route;
                    listPage.SetLiveLibrary(true);
                }

                onCreated?.Invoke(page);
                return page;
            }));
            return content;
        }

        var contentProperty = typeof(ShellContent).GetProperty("Content",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);

        if (contentProperty != null && contentProperty.CanWrite)
        {
            var page = (Page)Activator.CreateInstance(pageType);
            if (page is Views.AnimeListPage listPage)
            {
                listPage.RootRoute = route;
                listPage.SetLiveLibrary(true);
            }

            onCreated?.Invoke(page);
            contentProperty.SetValue(content, page);
            return content;
        }

        throw new InvalidOperationException("ShellContent exposes neither ContentTemplate nor Content");
    }
#endif
}
