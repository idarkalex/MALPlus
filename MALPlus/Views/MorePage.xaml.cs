using MALPlus.Models.Enums;
using MALPlus.Controls;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Profile;

using System.Collections.Generic;
using System.Linq;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class MorePage : ContentPage
{
    private bool _initialized;
    private int _lastAppliedTheme = Settings.AppTheme;

    private bool _topAnimePanelExpanded;
    private bool _topMangaPanelExpanded;
    private bool _adaptedPanelExpanded;
    private int _appliedMoreColumns = -1;

    public MorePage()
    {
        InitializeComponent();
        MainScroll.SizeChanged += (_, _) => UpdateResponsiveLayout(MainScroll.Width);
        ApplyTopSafeArea();
        if (MoreVersionLabel != null)
            MoreVersionLabel.Text = $"v{AppInfo.VersionString}";
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        UpdateResponsiveLayout(width);
    }

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0 || MoreColumnsGrid == null)
            return;

        int cols = width >= 760d ? 2 : 1;
        if (cols == _appliedMoreColumns)
            return;

        _appliedMoreColumns = cols;
        if (cols == 2)
        {
            MoreColumnsGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            };
            MoreColumnsGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto)
            };
            Grid.SetRow(PrimaryColumn, 0);
            Grid.SetColumn(PrimaryColumn, 0);
            Grid.SetRow(SecondaryColumn, 0);
            Grid.SetColumn(SecondaryColumn, 1);
        }
        else
        {
            MoreColumnsGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star)
            };
            MoreColumnsGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            };
            Grid.SetRow(PrimaryColumn, 0);
            Grid.SetColumn(PrimaryColumn, 0);
            Grid.SetRow(SecondaryColumn, 1);
            Grid.SetColumn(SecondaryColumn, 0);
        }
    }

    internal void Preload()
    {
        ApplyTopSafeArea();
        if (_initialized)
            return;
        _initialized = true;
        _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
        _appliedContentTag = ContentFilter.CacheTag;
        LoadProfileDataAsync();
        RestorePanelState();
    }

    private string _appliedContentTag;
    private long _appliedSettingsRevision;

    private bool _navigating;

    private void OnTopInsetChanged()
    {
        MainThread.BeginInvokeOnMainThread(ApplyTopSafeArea);
    }

    private void ApplyTopSafeArea()
    {
        if (StatusBarSpacer == null || PageRootGrid == null)
            return;
        var top = MALPlus.Services.WindowInsetsHelper.TopInsetDp();
        Console.WriteLine($"MALPLUS MorePage.ApplyTopSafeArea top={top}");
        if (top <= 0)
            return;
        if (PageRootGrid.RowDefinitions.Count > 0)
            PageRootGrid.RowDefinitions[0].Height = new GridLength(top, GridUnitType.Absolute);
        if (Math.Abs(StatusBarSpacer.HeightRequest - top) > 0.1)
            StatusBarSpacer.HeightRequest = top;
    }

    internal void HandleHostAppearing() => OnAppearing();

    internal void HandleHostDisappearing() => OnDisappearing();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Top safe area applied manually/synchronously (see ApplyTopSafeArea):
        // MAUI's Container pass lands a frame late on re-attach, which showed as
        // the page jumping up under the status bar on tab switches.
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged += OnTopInsetChanged;
        ApplyTopSafeArea();
        _navigating = false;
        ApplyTheme();
        if (_initialized)
        {
            if (_appliedContentTag != ContentFilter.CacheTag)
            {
                _appliedContentTag = ContentFilter.CacheTag;
                if (_topMangaPanelExpanded)
                    PopulateTopMangaPanel();
            }
            if (_appliedSettingsRevision != SettingsViewModelBase.SettingsRevision)
            {
                _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
                if (SettingsViewModelBase.ResetDataOnNextAppearance)
                {
                    LoadProfileDataAsync();
                }
            }
            RestorePanelState();
            return;
        }
        _initialized = true;
        _appliedSettingsRevision = SettingsViewModelBase.SettingsRevision;
        _appliedContentTag = ContentFilter.CacheTag;

        Dispatcher.Dispatch(() => LoadProfileDataAsync());

        // Restore panel state from saved UI state (lazy populates any expanded panel)
        RestorePanelState();
    }

    private async void LoadProfileDataAsync()
    {
        try
        {
            if (Credentials.Authenticated)
            {
                ProfileUsername.Text = Credentials.UserName;
                ProfileCompleted.Text = "Profile & stats";
                ProfileCompleted.IsVisible = true;

                // The profile HTML is the only reliable source: an account with no
                // picture has no <img> in user-image, and the CDN id URL 404s.
                SetProfileImage(null);

                // Load profile data from cache
                try
                {
                    var data = await DataCache.RetrieveProfileData(Credentials.UserName);
                    if (data?.User?.ImgUrl != null)
                    {
                        SetProfileImage(data.User.ImgUrl);
                        if (data.AnimeCompleted > 0 || data.MangaCompleted > 0)
                            ProfileCompleted.Text = $"{data.AnimeCompleted} Completed";
                    }
                    else
                    {
                        RefreshProfileCacheInBackground();
                    }
                }
                catch
                {
                    RefreshProfileCacheInBackground();
                }
            }
            else
            {
                ProfileUsername.Text = "Log in";
                ProfileCompleted.Text = "Sign in with MyAnimeList";
                ProfileCompleted.IsVisible = true;
                SetProfileImage(null);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MALPLUS MorePage LoadProfileDataAsync error: {ex.Message}");
        }
    }

    private void SetProfileImage(string url)
    {
        if (!string.IsNullOrEmpty(url))
        {
            ProfileImage.Source = new UriImageSource
            {
                Uri = new Uri(url),
                CachingEnabled = true,
                CacheValidity = TimeSpan.FromMinutes(10)
            };
            ProfileImage.IsVisible = true;
            ProfileFallbackIcon.IsVisible = false;
        }
        else
        {
            ProfileImage.Source = null;
            ProfileImage.IsVisible = false;
            ProfileFallbackIcon.IsVisible = true;
        }
    }

    private async void RefreshProfileCacheInBackground()
    {
        try
        {
            var fresh = await new ProfileQuery(Credentials.UserName).GetProfileData(false);
            if (!string.IsNullOrEmpty(fresh?.User?.ImgUrl))
                SetProfileImage(fresh.User.ImgUrl);
            if (fresh != null && (fresh.AnimeCompleted > 0 || fresh.MangaCompleted > 0))
            {
                ProfileCompleted.Text = $"{fresh.AnimeCompleted} Completed";
                ProfileCompleted.IsVisible = true;
            }
        }
        catch (Exception) { }
    }

    #region Navigation Handlers

    private void OnTopAnimeTapped(object sender, TappedEventArgs e)
    {
        EnsureTopAnimePanel();
        TogglePanel(TopAnimePanel, TopAnimeArrow, null, v => _topAnimePanelExpanded = v, _topAnimePanelExpanded);
    }

    private void OnTopMangaTapped(object sender, TappedEventArgs e)
    {
        EnsureTopMangaPanel();
        TogglePanel(TopMangaPanel, TopMangaArrow, null, v => _topMangaPanelExpanded = v, _topMangaPanelExpanded);
    }

    private void OnAdaptedTapped(object sender, TappedEventArgs e)
    {
        EnsureAdaptedPanel();
        TogglePanel(AdaptedPanel, AdaptedArrow, null, v => _adaptedPanelExpanded = v, _adaptedPanelExpanded);
    }

    private void OnSeasonalTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageSeasonal, AnimeListPageNavigationArgs.Seasonal);
    }

    private void OnRecommendationsTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageRecomendations, null);
    }

    private void OnArticlesTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageArticles, new MalArticlesPageNavigationArgs { WorkMode = ArticlePageWorkMode.Articles, Source = PageIndex.PageMore });
    }

    private void OnVideosTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PagePopularVideos, null);
    }

    private void OnForumsTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageForumIndex, null);
    }

    private void OnClubsTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageClubIndex, null);
    }

    private void OnMessagingTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageMessanging, null);
    }

    private void OnNotificationsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageNotificationHub, null);
    }

    private void OnFriendsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageFriends, null);
    }

    private void OnFeedsTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageFeeds, null);
    }

    private void OnHistoryTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageHistory, null);
    }

    private async void OnStatsTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if (Shell.Current != null)
                await Shell.Current.Navigation.PushAsync(new StatsPage());
        }
        catch (Exception ex)
        {
            AppLog.Warn("MorePage", "OnStatsTapped failed: " + ex.Message);
            MALPlus.XShared.ViewModels.ResourceLocator.SnackbarProvider?.ShowText("Could not open Stats: " + ex.Message);
        }
    }

    private void OnSettingsTapped(object sender, TappedEventArgs e)
    {
        NavigateTo(PageIndex.PageSettings, null);
    }

    // About & Support (moved from Settings): app info and support actions
    // live on this hub; a Donate row can join them in a future release.
    private async void OnViewChangelogClicked(object sender, TappedEventArgs e)
    {
        await AppUpdateService.ShowCurrentChangelogAsync();
    }

    private async void OnGitHubStarClicked(object sender, TappedEventArgs e)
    {
        await GitHubStarService.OpenGitHubForStarAsync();
    }

    private async void OnGitHubIssuesClicked(object sender, TappedEventArgs e)
    {
        await GitHubStarService.OpenGitHubIssuesAsync();
    }

    private async void OnSendFeedbackClicked(object sender, TappedEventArgs e)
    {
        await GitHubStarService.SendFeedbackAsync();
    }

    private async void OnCheckUpdatesClicked(object sender, TappedEventArgs e)
    {
        await AppUpdateService.CheckManualUpdateAsync();
    }

    private async void OnDonateClicked(object sender, TappedEventArgs e)
    {
        try
        {
            await Launcher.OpenAsync(new Uri("https://ko-fi.com/idarkalex"));
        }
        catch { }
    }

    private void OnProfileHeaderTapped(object sender, TappedEventArgs e)
    {
        if (!Credentials.Authenticated) { NavigateToLogin(); return; }
        NavigateTo(PageIndex.PageProfile, new ProfilePageNavigationArgs { TargetUser = Credentials.UserName });
    }

    private void OnLogOutTapped(object sender, TappedEventArgs e)
    {
        try
        {
            // The shared command, not a private Credentials.Reset(). This page used to reset the
            // credentials and navigate on its own, which left the library in memory, the list cache
            // and the http context populated: a sign-out from here was a half sign-out. The command
            // is also what raises LogOutRequested, and AppShell is what navigates, so signing out
            // from here lands exactly like signing out from Settings.
            ViewModelLocator.LogIn.LogOutCommand.Execute(null);
        }
        catch (Exception ex) { AppLog.Warn("More", "MALPLUS logout failed: " + ex); }
    }

    private void NavigateToLogin()
    {
        _ = NavigateToLoginAsync();
    }

    // "login" is a global route, so it must be addressed relatively. Absolute
    // routing ("//login") throws inside ShellNavigationManager and the faulted
    // task was being discarded, which left logout and every auth-gated row as
    // a silent no-op.
    private static async Task NavigateToLoginAsync()
    {
        var shell = Shell.Current;
        if (shell == null)
            return;
        try
        {
            await shell.GoToAsync("login");
        }
        catch (Exception ex)
        {
            AppLog.Warn("More", "MALPLUS login navigation failed: " + ex);
        }
    }

    #endregion

    #region Panel Animation

    private void TogglePanel(Grid panel, VisualElement arrow, BoxView divider, System.Action<bool> setExpanded, bool currentExpanded)
    {
        if (currentExpanded)
        {
            AnimateCollapse(panel, arrow, divider);
            setExpanded(false);
        }
        else
        {
            AnimateExpand(panel, arrow, divider);
            setExpanded(true);
        }
    }

    private static void ApplyPanelState(Grid panel, VisualElement arrow, BoxView divider, bool expanded)
    {
        panel.IsVisible = expanded;
        panel.Opacity = expanded ? 1 : 0;
        panel.TranslationY = 0;
        arrow.Rotation = expanded ? 180 : 0;
        if (divider != null)
            divider.IsVisible = expanded;
    }

    private void AnimateExpand(Grid panel, VisualElement arrow, BoxView divider)
    {
        panel.IsVisible = true;
        if (divider != null)
            divider.IsVisible = true;
        panel.Opacity = 0;
        panel.TranslationY = -20;
        
        var animation = new Animation(
            d => panel.Opacity = d, 0, 1, Easing.CubicOut);
        animation.Commit(panel, "Expand", 16, 180, Easing.CubicOut);

        var translateAnim = new Animation(
            d => panel.TranslationY = d, -20, 0, Easing.CubicOut);
        translateAnim.Commit(panel, "TranslateExpand", 16, 180, Easing.CubicOut);

        var rotateAnim = new Animation(d => arrow.Rotation = d, 0, 180, Easing.CubicOut);
        rotateAnim.Commit(arrow, "RotateExpand", 16, 180, Easing.CubicOut);
    }

    private void AnimateCollapse(Grid panel, VisualElement arrow, BoxView divider)
    {
        var animation = new Animation(
            d => panel.Opacity = d, 1, 0, Easing.CubicIn);
        animation.Commit(panel, "Collapse", 16, 160, Easing.CubicIn, finished: (d, b) =>
        {
            panel.IsVisible = false;
            if (divider != null)
                divider.IsVisible = false;
        });

        var translateAnim = new Animation(
            d => panel.TranslationY = d, 0, -20, Easing.CubicIn);
        translateAnim.Commit(panel, "TranslateCollapse", 16, 160, Easing.CubicIn);

        var rotateAnim = new Animation(d => arrow.Rotation = d, 180, 0, Easing.CubicIn);
        rotateAnim.Commit(arrow, "RotateCollapse", 16, 160, Easing.CubicIn);
    }

    #endregion

    #region Panel Population

    private void ApplyTheme()
    {
        try
        {
            var theme = Settings.AppTheme;
            if (_lastAppliedTheme == theme)
                return;
            _lastAppliedTheme = theme;

            if (TopAnimePanel.Children.Count > 0)
            {
                TopAnimePanel.Children.Clear();
                EnsureTopAnimePanel();
            }
            if (TopMangaPanel.Children.Count > 0)
                PopulateTopMangaPanel();
            if (AdaptedPanel.Children.Count > 0)
            {
                AdaptedPanel.Children.Clear();
                EnsureAdaptedPanel();
            }
        }
        catch { }
    }

    private void EnsureTopAnimePanel()
    {
        if (TopAnimePanel.Children.Count == 0)
        {
            PopulateTypePanel(TopAnimePanel,
                Enum.GetValues(typeof(TopAnimeType)).Cast<TopAnimeType>().Select(t => (PrettyTopAnime(t), (Action)(() => NavigateTo(PageIndex.PageTopAnime, AnimeListPageNavigationArgs.TopAnime(t))))).ToList());
        }
    }

    private void EnsureTopMangaPanel()
    {
        if (TopMangaPanel.Children.Count == 0)
        {
            PopulateTopMangaPanel();
        }
    }

    private void PopulateTopMangaPanel()
    {
        PopulateTypePanel(TopMangaPanel,
            Enum.GetValues(typeof(MangaTopType)).Cast<MangaTopType>()
                .Where(ContentFilter.AllowsMangaSubcategory)
                .Select(t => (PrettyTopManga(t), (Action)(() => NavigateTo(PageIndex.PageTopManga, AnimeListPageNavigationArgs.TopMangaCategory(t))))).ToList());
    }

    private void EnsureAdaptedPanel()
    {
        if (AdaptedPanel.Children.Count == 0)
        {
            PopulateTypePanel(AdaptedPanel,
                Enum.GetValues(typeof(MangaAdaptedType)).Cast<MangaAdaptedType>().Select(t => (AnimeAdaptedToAnimeQuery.ToDisplayName(t), (Action)(() => NavigateTo(PageIndex.PageMangaAdapted, AnimeListPageNavigationArgs.MangaAdapted(t))))).ToList());
        }
    }

    private void PopulateTypePanel(Grid panel, List<(string Label, Action OnClick)> items)
    {
        panel.RowDefinitions.Clear();
        panel.ColumnDefinitions.Clear();
        panel.Children.Clear();

        var sunkenBg = MALPlus.Services.ThemeService.CurrentSunkenBg;
        var sunkenStroke = MALPlus.Services.ThemeService.CurrentSunkenBorder;
        var chipBg = MALPlus.Services.ThemeService.CurrentChipBg;
        var chipBorder = MALPlus.Services.ThemeService.CurrentBorder;
        var chipText = MALPlus.Services.ThemeService.CurrentChipText;

        var container = new Border
        {
            BackgroundColor = sunkenBg,
            Stroke = sunkenStroke,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
            Margin = new Thickness(16, 2, 16, 12),
            Padding = new Thickness(10)
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 8,
            RowSpacing = 8
        };

        int rows = (items.Count + 1) / 2;
        for (int r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var chip = new Border
            {
                BackgroundColor = chipBg,
                Stroke = chipBorder,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                HeightRequest = 36,
                Padding = new Thickness(10, 0)
            };

            chip.Content = new Label
            {
                Text = item.Label,
                FontFamily = "InterMedium",
                FontSize = 13,
                TextColor = chipText,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 1,
                InputTransparent = true
            };

            var tapGesture = new TapGestureRecognizer();
            tapGesture.Tapped += (_, _) => item.OnClick();
            chip.GestureRecognizers.Add(tapGesture);
            grid.Add(chip, i % 2, i / 2);
        }

        container.Content = grid;
        panel.Children.Add(container);
    }

    private static string PrettyTopAnime(TopAnimeType type) => type switch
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

    private static string PrettyTopManga(MangaTopType type) => type switch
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
        _ => type.ToString()
    };

    #endregion

    #region Navigation

    private void NavigateTo(PageIndex page, object args = null)
    {
        if (_navigating)
            return;
        _navigating = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(450), () => _navigating = false);

        if (args is AnimeListPageNavigationArgs animeArgs)
        {
            animeArgs.FromMore = true;
            animeArgs.ResetBackNav = false;
        }
        ViewModelLocator.GeneralMain.Navigate(page, args);

        // Only arm BackRouter for root panels that borrow the anime/manga tabs without pushing
        // onto the navigation stack. Pushed pages (Profile, Settings, Forums, etc.) naturally pop
        // through Shell's back dispatcher and must NOT trigger BackRouter.
        if (page == PageIndex.PageSeasonal || page == PageIndex.PageTopAnime ||
            page == PageIndex.PageTopManga || page == PageIndex.PageMangaAdapted)
        {
            ViewModelLocator.NavMgr.DeregisterBackNav();
            MALPlus.Services.Navigation.BackRouter.Register(PageIndex.PageMore);
#if ANDROID
            global::MALPlus.MainActivity.ArmBackNavCallback();
#endif
        }
    }

    #endregion

    #region State Persistence

    private void RestorePanelState()
    {
        try
        {
            var ui = MALPlus.XShared.ViewModels.Main.FragmentUiState.More;
            if (ui == null)
                return;

            if (ui.TryGetValue("TopAnime", out var ta) && ta is bool tab && tab)
            {
                _topAnimePanelExpanded = true;
                EnsureTopAnimePanel();
            }
            if (ui.TryGetValue("TopManga", out var tm) && tm is bool tmb && tmb)
            {
                _topMangaPanelExpanded = true;
                EnsureTopMangaPanel();
            }
            if (ui.TryGetValue("Adapted", out var ad) && ad is bool adb && adb)
            {
                _adaptedPanelExpanded = true;
                EnsureAdaptedPanel();
            }

            ApplyPanelState(TopAnimePanel, TopAnimeArrow, null, _topAnimePanelExpanded);
            ApplyPanelState(TopMangaPanel, TopMangaArrow, null, _topMangaPanelExpanded);
            ApplyPanelState(AdaptedPanel, AdaptedArrow, null, _adaptedPanelExpanded);
        }
        catch { }
    }

    protected override void OnDisappearing()
    {
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged -= OnTopInsetChanged;
        // A back destination is only meaningful while the page it was registered for is still on
        // screen. Back at More, there is nowhere to go but the Shell's own handling, so the
        // registration is dropped and the armed callback disarms.
        MALPlus.Services.Navigation.BackRouter.Clear();
#if ANDROID
        global::MALPlus.MainActivity.DisarmBackNavCallback();
#endif
        base.OnDisappearing();
        SavePanelState();
    }

    private void SavePanelState()
    {
        try
        {
            var ui = MALPlus.XShared.ViewModels.Main.FragmentUiState.More;
            if (ui != null)
            {
                ui["TopAnime"] = _topAnimePanelExpanded;
                ui["TopManga"] = _topMangaPanelExpanded;
                ui["Adapted"] = _adaptedPanelExpanded;
            }
        }
        catch { }
    }

    #endregion
}