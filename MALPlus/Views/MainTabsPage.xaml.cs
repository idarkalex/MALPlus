using MALPlus.Controls;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Views;

public partial class MainTabsPage : ContentPage
{
    private sealed class TabSlot
    {
        public string Section { get; init; }
        public Func<ContentPage> Factory { get; init; }
        public ContentPage Page { get; set; }
        public View RootView { get; set; }
        public bool Mounted { get; set; }
    }

    private readonly Dictionary<string, TabSlot> _slots;
    private readonly Dictionary<string, string> _sectionLocations = new(StringComparer.OrdinalIgnoreCase);
    private bool _preloadedSecondaryTabs;

    public string ActiveSection { get; private set; } = "anime";

    public string CurrentLocation =>
        _sectionLocations.TryGetValue(ActiveSection, out var loc) ? loc : $"///{ActiveSection}";

    public Page ActivePage =>
        _slots.TryGetValue(ActiveSection, out var slot) ? slot.Page : null;

    public MainTabsPage()
    {
        InitializeComponent();

        RootBottomNav.IsSharedRootHost = true;

        _slots = new Dictionary<string, TabSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["discover"] = new TabSlot
            {
                Section = "discover",
                Factory = () => new DiscoverHomePage()
            },
            ["anime"] = new TabSlot
            {
                Section = "anime",
                Factory = () => CreateRootListPage("anime")
            },
            ["manga"] = new TabSlot
            {
                Section = "manga",
                Factory = () => CreateRootListPage("manga")
            },
            ["more"] = new TabSlot
            {
                Section = "more",
                Factory = () => new MorePage()
            }
        };

        _sectionLocations["discover"] = "///discover";
        _sectionLocations["anime"] = "///anime?mode=0&status=0";
        _sectionLocations["manga"] = "///manga?mode=2&status=0";
        _sectionLocations["more"] = "///more";

        // Populate UserName synchronously from the local encrypted vault mirror so
        // DiscoverHomePage never starts with UserName == null ("anon" cache keys).
        Credentials.EnsureLocalUserRestored();

        var initialSection = ResolveInitialSection();
        ActiveSection = initialSection;
        AppShell.SetCurrentRootSection(initialSection);
        EnsureSlotMounted(initialSection, makeVisible: true);
        if (_slots.TryGetValue(initialSection, out var initSlot))
        {
            if (initSlot.Page is AnimeListPage initListPage)
                initListPage.ApplyRouteFromShell(_sectionLocations[initialSection]);
            else if (initSlot.Page is DiscoverHomePage initDiscover)
                initDiscover.HandleHostAppearing();
            else
                InitializationRoutines.MarkPrimaryTabReady();
        }
        RootBottomNav.RefreshSelectionForSection(initialSection, clearOverride: true);
        ScheduleSecondaryPreload();
    }

    private static string ResolveInitialSection()
    {
        var envRoute = Environment.GetEnvironmentVariable("MALPLUS_START_ROUTE");
        if (!string.IsNullOrWhiteSpace(envRoute))
        {
            var parsed = AppShell.SectionOf(envRoute);
            if (!string.IsNullOrWhiteSpace(parsed))
                return parsed;
        }

        var startTab = Settings.DefaultMenuTab ?? "anime";
        return startTab.ToLowerInvariant() switch
        {
            "discover" => "discover",
            "manga" => "manga",
            "more" => "more",
            _ => "anime"
        };
    }

    private AnimeListPage CreateRootListPage(string route)
    {
        return new AnimeListPage
        {
            RootRoute = route,
            HostBottomNav = RootBottomNav,
            HostLocationProvider = () => _sectionLocations.TryGetValue(route, out var loc) ? loc : $"///{route}"
        };
    }

    private void ScheduleSecondaryPreload()
    {
        if (_preloadedSecondaryTabs)
            return;
        _preloadedSecondaryTabs = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await InitializationRoutines.AwaitableCompletion.Task.ConfigureAwait(false);
                await InitializationRoutines.AwaitPrimaryTabReadyAsync(5000).ConfigureAwait(false);
                await Task.Delay(2000).ConfigureAwait(false);
                if (!Credentials.Authenticated)
                    return;

                if (!string.Equals(ActiveSection, "more", StringComparison.OrdinalIgnoreCase))
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        var moreSlot = EnsureSlotMounted("more", makeVisible: false);
                        if (moreSlot?.Page is MorePage morePage)
                            morePage.Preload();
                    }).ConfigureAwait(false);
                    await Task.Delay(350).ConfigureAwait(false);
                }

                if (!string.Equals(ActiveSection, "anime", StringComparison.OrdinalIgnoreCase) && Credentials.Authenticated)
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        var animeSlot = EnsureSlotMounted("anime", makeVisible: false);
                        if (animeSlot?.Page is AnimeListPage animePage)
                            animePage.PreloadRootData();
                    }).ConfigureAwait(false);
                    await Task.Delay(350).ConfigureAwait(false);
                }

                // Mount Manga's UI shell without calling PreloadRootData() in the background
                // so it never interferes with the Anime tab's initial binding/load.
                if (!string.Equals(ActiveSection, "manga", StringComparison.OrdinalIgnoreCase))
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                        EnsureSlotMounted("manga", makeVisible: false)).ConfigureAwait(false);
                    await Task.Delay(350).ConfigureAwait(false);
                }

                if (!string.Equals(ActiveSection, "discover", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Credentials.Authenticated)
                        return;

                    // Pre-inflate the lightweight Discover shell and warm JSON/profile caches off the UI thread,
                    // without building hidden rail cards while IsVisible=false (which Android defers to first tab open).
                    await MainThread.InvokeOnMainThreadAsync(() =>
                        EnsureSlotMounted("discover", makeVisible: false)).ConfigureAwait(false);
                    var animeLib = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedAnimeItemAbstractions;
                    var mangaLib = ResourceLocator.AnimeLibraryDataStorage?.AllLoadedMangaItemAbstractions;
                    _ = MALPlus.XShared.Comm.Discovery.HomeDiscoveryService.WarmFeedCacheAsync(animeLib, mangaLib);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("MainTabs", "MALPLUS MainTabsPage preload failed: " + ex.Message);
            }
        });
    }

    private TabSlot EnsureSlotMounted(string section, bool makeVisible)
    {
        if (!_slots.TryGetValue(section, out var slot))
            return null;

        if (!slot.Mounted)
        {
            var page = slot.Factory();
            slot.Page = page;

            if (page.FindByName<BottomNavBar>("BottomNav") is { } innerBar)
            {
                innerBar.IsVisible = false;
                innerBar.HeightRequest = 0;
                innerBar.MaximumHeightRequest = 0;
                innerBar.IsEnabled = false;
            }

            if (page is AnimeListPage && page.FindByName<FloatingShareButton>("ShareFab") is { } shareFab)
            {
                shareFab.Margin = new Thickness(0, 0, 16, 16);
            }

            var rootView = page.Content;
            if (rootView != null)
            {
                page.Content = null;
                rootView.BindingContext = page.BindingContext;
                SetSlotVisibility(rootView, makeVisible);
                if (page is AnimeListPage listPage)
                {
                    listPage.HostedContent = rootView;
                    listPage.SetLiveLibrary(true);
                }

                TabsHost.Children.Add(rootView);
                slot.RootView = rootView;
            }

            slot.Mounted = true;
        }
        else if (slot.RootView != null)
        {
            SetSlotVisibility(slot.RootView, makeVisible);
        }

        return slot;
    }

    private static void SetSlotVisibility(View rootView, bool visible)
    {
        if (rootView == null)
            return;
        rootView.IsVisible = visible;
    }

    internal async Task NavigateToRouteAsync(string route)
    {
        var section = AppShell.SectionOf(route) ?? ActiveSection ?? "anime";
        var effectiveRoute = string.IsNullOrWhiteSpace(route)
            ? (_sectionLocations.TryGetValue(section, out var savedLoc) ? savedLoc : $"///{section}")
            : (!route.Contains('?') && _sectionLocations.TryGetValue(section, out var defaultLoc) ? defaultLoc : route);

        AnimeListPage.DismissAllDropdowns();
        _sectionLocations[section] = effectiveRoute;

        var switchingSection = !string.Equals(section, ActiveSection, StringComparison.OrdinalIgnoreCase);

        if (switchingSection && _slots.TryGetValue(ActiveSection, out var oldSlot))
        {
            SetSlotVisibility(oldSlot.RootView, visible: false);
            NotifyHostDisappearing(oldSlot.Page);
        }

        var nextSlot = EnsureSlotMounted(section, makeVisible: true);
        ActiveSection = section;
        AppShell.SetCurrentRootSection(section);

        if (nextSlot?.Page is AnimeListPage listPage)
        {
            if (switchingSection)
                NotifyHostAppearing(listPage);

            if (effectiveRoute.Contains('?'))
                listPage.ApplyRouteFromShell(effectiveRoute);
            else
                listPage.ApplyRootLocation(effectiveRoute);
        }
        else
        {
            RootBottomNav.SetSectionOverride(null);
            NotifyHostAppearing(nextSlot?.Page);
        }

        RootBottomNav.RefreshSelectionForSection(section, clearOverride: nextSlot?.Page is not AnimeListPage);
        await Task.CompletedTask;
    }

    internal void RefreshTheme()
    {
        BackgroundColor = ThemeService.CurrentBackground;
        RootBottomNav.BackgroundColor = ThemeService.CurrentSheet;
        if (ActivePage is MorePage morePage)
            morePage.HandleHostAppearing();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        BackgroundColor = ThemeService.CurrentBackground;
        RootBottomNav.BackgroundColor = ThemeService.CurrentSheet;

        var slot = EnsureSlotMounted(ActiveSection, makeVisible: true);
        NotifyHostAppearing(slot?.Page);
        RootBottomNav.RefreshSelectionForSection(ActiveSection, clearOverride: slot?.Page is not AnimeListPage);
#if ANDROID
        Dispatcher.Dispatch(() =>
        {
            if (Shell.Current?.CurrentPage == this)
                MainActivity.ArmExitBackCallback();
        });
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
#if ANDROID
        MainActivity.DisarmExitBackCallback();
#endif
        if (_slots.TryGetValue(ActiveSection, out var slot))
            NotifyHostDisappearing(slot.Page);
    }

    private static void NotifyHostAppearing(ContentPage page)
    {
        switch (page)
        {
            case AnimeListPage listPage:
                listPage.HandleHostAppearing();
                break;
            case DiscoverHomePage discoverHome:
                discoverHome.HandleHostAppearing();
                break;
            case MorePage morePage:
                morePage.HandleHostAppearing();
                break;
        }
    }

    private static void NotifyHostDisappearing(ContentPage page)
    {
        switch (page)
        {
            case AnimeListPage listPage:
                listPage.HandleHostDisappearing();
                break;
            case DiscoverHomePage discoverHome:
                discoverHome.HandleHostDisappearing();
                break;
            case MorePage morePage:
                morePage.HandleHostDisappearing();
                break;
        }
    }
}
