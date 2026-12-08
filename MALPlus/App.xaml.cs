using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;
using MALPlus.Services;

namespace MALPlus;

public partial class App : Application
{
    public App()
    {
        CoreLog.WarnSink = AppLog.Warn;
        CoreLog.InfoSink = AppLog.Info;
        StartupTrace.Mark("app-ctor-begin");
        InitializeComponent();
        MALPlus.XShared.ViewModels.SettingsViewModelBase.OnAmoledThemeChanged = () => ThemeService.ApplyTheme();
        MALPlus.XShared.Comm.Articles.AnnNewsQuery.UiDispatcher = action => MainThread.BeginInvokeOnMainThread(action);
        MALPlus.XShared.Comm.Articles.AnnNewsQuery.ImagePrewarmer = MALPlus.Converters.StringToImageSourceConverter.PrewarmUrlAsync;
        ThemeService.ApplyTheme();
        const string heroMigrationKey = "HeroLayoutMigratedV083";
        if (!Preferences.Default.Get(heroMigrationKey, false))
        {
            Preferences.Default.Set(heroMigrationKey, true);
            Settings.HeroLayout = 6; // Immersive (TopBanner)
        }
        MauiCrashDiagnostics.Install();
        // Start the stall watchdog at launch, not on first Details open: tab-switch
        // and first-scroll stalls before that were invisible, and the stale phase
        // label then stuck to everything afterwards.
        UiWatchdog.Start();
#if ANDROID
        // Shell-pushed pages (Settings, Profile, ...) get their top safe area from
        // MAUI's default pass, which lands a frame after the new page is attached
        // and flashed the header up under the status bar before settling. Apply
        // the (already cached) top inset synchronously on appearing instead, and
        // take the page's own top safe-area pass out of the way.
        PageAppearing += (sender, appearingPage) =>
        {
            if (appearingPage != null)
                ApplyManualTopInset(appearingPage);
        };
        MALPlus.Services.WindowInsetsHelper.TopInsetChanged += OnTopInsetChangedResync;
#endif
    }

#if ANDROID
    private sealed class BasePaddingHolder
    {
        public Thickness Value;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, BasePaddingHolder> _rootBasePadding = new();

    private void OnTopInsetChangedResync()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var page = Shell.Current?.CurrentPage;
            if (page != null)
                ApplyManualTopInset(page);
        });
    }

    private void ApplyManualTopInset(Page page)
    {
        // MainTabsPage hosts the manual-inset slots; AnimeDetailsPage bleeds its
        // hero under the bar with its own inset pass; the options sheet is a
        // bottom-anchored overlay where page padding must not move anything.
        if (page is MALPlus.Views.MainTabsPage ||
            page is MALPlus.Views.AnimeDetailsPage ||
            page is MALPlus.Views.OptionsSheetPage)
            return;

        var top = MALPlus.Services.WindowInsetsHelper.TopInsetDp();
        if (top <= 0)
            return;

        // SafeAreaEdges lives on the content root (Layout/ScrollView), not on Page.
        // Take its top pass away and apply the same inset as padding right now, so
        // the first frame is already settled instead of jumping down a frame later.
        if (page is not ContentPage contentPage)
            return;
        View root = contentPage.Content;
        Thickness basePadding;
        if (root is Layout layout)
        {
            var edges = layout.SafeAreaEdges;
            if (edges.Top == Microsoft.Maui.SafeAreaRegions.None)
                return; // root does not consume top inset; nothing flashes here
            if (!_rootBasePadding.TryGetValue(layout, out var holder))
            {
                holder = new BasePaddingHolder { Value = layout.Padding };
                _rootBasePadding.Add(layout, holder);
                layout.SafeAreaEdges = new Microsoft.Maui.SafeAreaEdges(edges.Left, Microsoft.Maui.SafeAreaRegions.None, edges.Right, edges.Bottom);
            }
            basePadding = holder.Value;
            layout.Padding = new Thickness(basePadding.Left, basePadding.Top + top, basePadding.Right, basePadding.Bottom);
        }
        else if (root is ScrollView scrollView)
        {
            var edges = scrollView.SafeAreaEdges;
            if (edges.Top == Microsoft.Maui.SafeAreaRegions.None)
                return;
            if (!_rootBasePadding.TryGetValue(scrollView, out var holder))
            {
                holder = new BasePaddingHolder { Value = scrollView.Padding };
                _rootBasePadding.Add(scrollView, holder);
                scrollView.SafeAreaEdges = new Microsoft.Maui.SafeAreaEdges(edges.Left, Microsoft.Maui.SafeAreaRegions.None, edges.Right, edges.Bottom);
            }
            basePadding = holder.Value;
            scrollView.Padding = new Thickness(basePadding.Left, basePadding.Top + top, basePadding.Right, basePadding.Bottom);
        }
    }
#endif

    protected override Window CreateWindow(IActivationState activationState)
    {
        var shell = new AppShell();
        StartupTrace.Mark("shell-built");
        var window = new Window(shell)
        {
            Title = "MAL+"
        };
#if WINDOWS
        var savedW = Preferences.Default.Get("WinWindowWidth", 1080d);
        var savedH = Preferences.Default.Get("WinWindowHeight", 740d);
        if (double.IsNaN(savedW) || savedW < 460d || savedW > 4096d) savedW = 1080d;
        if (double.IsNaN(savedH) || savedH < 550d || savedH > 2560d) savedH = 740d;

        window.Width = savedW;
        window.Height = savedH;
        window.MinimumWidth = 460;
        window.MinimumHeight = 550;

        var brandLogo = new Image
        {
            Source = ImageSource.FromResource("MALPlus.Resources.Raw.brand_wordmark_primary.png", typeof(App).Assembly),
            HeightRequest = 24,
            WidthRequest = 48,
            Aspect = Aspect.AspectFit,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Start,
            Margin = new Thickness(12, 0, 8, 0)
        };

        var titleBar = new TitleBar
        {
            Title = string.Empty,
            BackgroundColor = ThemeService.CurrentSheet,
            ForegroundColor = Colors.White,
            HeightRequest = 34,
            LeadingContent = brandLogo
        };
        window.TitleBar = titleBar;

        bool boundsRestored = false;
        CancellationTokenSource saveBoundsCts = null;

        void PersistWindowBounds()
        {
            try
            {
                if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWin)
                    return;
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWin);
                var winId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                var appWin = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(winId);
                if (appWin?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
                {
                    var maximized = op.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized;
                    Preferences.Default.Set("WinWindowMaximized", maximized);
                    if (maximized)
                        return;
                }
                if (window.Width >= 460d && window.Height >= 550d)
                {
                    Preferences.Default.Set("WinWindowWidth", window.Width);
                    Preferences.Default.Set("WinWindowHeight", window.Height);
                }
                if (appWin != null)
                {
                    Preferences.Default.Set("WinWindowX", appWin.Position.X);
                    Preferences.Default.Set("WinWindowY", appWin.Position.Y);
                }
            }
            catch { }
        }

        void SchedulePersistWindowBounds()
        {
            if (!boundsRestored)
                return;
            saveBoundsCts?.Cancel();
            saveBoundsCts = new CancellationTokenSource();
            var token = saveBoundsCts.Token;
            _ = Task.Delay(350, token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                    MainThread.BeginInvokeOnMainThread(PersistWindowBounds);
            });
        }

        void RestoreWindowBounds()
        {
            try
            {
                if (boundsRestored || window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWin)
                    return;
                boundsRestored = true;

                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWin);
                var winId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                var appWin = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(winId);
                if (appWin == null)
                    return;

                appWin.Changed += (_, args) =>
                {
                    if (args.DidSizeChange || args.DidPositionChange || args.DidPresenterChange)
                        SchedulePersistWindowBounds();
                };

                var savedX = Preferences.Default.Get("WinWindowX", int.MinValue);
                var savedY = Preferences.Default.Get("WinWindowY", int.MinValue);
                if (savedX != int.MinValue && savedY != int.MinValue)
                {
                    var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                        winId, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest)?.WorkArea;
                    if (area.HasValue)
                    {
                        var wa = area.Value;
                        var maxX = wa.X + Math.Max(0, wa.Width - 200);
                        var maxY = wa.Y + Math.Max(0, wa.Height - 150);
                        var x = Math.Clamp(savedX, wa.X, maxX);
                        var y = Math.Clamp(savedY, wa.Y, maxY);
                        appWin.Move(new global::Windows.Graphics.PointInt32(x, y));
                    }
                }

                if (Preferences.Default.Get("WinWindowMaximized", false) &&
                    appWin.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
                {
                    op.Maximize();
                }
            }
            catch { }
        }

        window.Destroying += (_, _) => PersistWindowBounds();
        window.Deactivated += (_, _) => PersistWindowBounds();
        window.SizeChanged += (_, _) => SchedulePersistWindowBounds();

        void ApplyNativeTitleBarColors()
        {
            try
            {
                RestoreWindowBounds();
                var sheet = ThemeService.CurrentSheet;
                var border = ThemeService.CurrentBorder;
                titleBar.BackgroundColor = sheet;
                titleBar.ForegroundColor = Colors.White;

                if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWin)
                {
                    if (nativeWin.Content is Microsoft.UI.Xaml.Controls.Panel rootPanel)
                    {
                        var bg = ThemeService.CurrentBackground;
                        rootPanel.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(bg));
                    }
                    else if (nativeWin.Content is Microsoft.UI.Xaml.Controls.Control rootControl)
                    {
                        var bg = ThemeService.CurrentBackground;
                        rootControl.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(bg));
                    }
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWin);
                    var winId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
                    var appWin = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(winId);
                    if (appWin?.TitleBar is { } tb)
                    {
                        var sheetUi = ToWinColor(sheet);
                        var hoverUi = ToWinColor(border);
                        var whiteUi = global::Windows.UI.Color.FromArgb(255, 255, 255, 255);
                        var mutedUi = global::Windows.UI.Color.FromArgb(200, 200, 214, 229);
                        var transparentUi = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);

                        tb.BackgroundColor = sheetUi;
                        tb.InactiveBackgroundColor = sheetUi;
                        tb.ForegroundColor = whiteUi;
                        tb.InactiveForegroundColor = mutedUi;
                        tb.ButtonBackgroundColor = transparentUi;
                        tb.ButtonInactiveBackgroundColor = transparentUi;
                        tb.ButtonForegroundColor = whiteUi;
                        tb.ButtonInactiveForegroundColor = mutedUi;
                        tb.ButtonHoverBackgroundColor = hoverUi;
                        tb.ButtonHoverForegroundColor = whiteUi;
                        tb.ButtonPressedBackgroundColor = sheetUi;
                        tb.ButtonPressedForegroundColor = whiteUi;
                    }
                }
            }
            catch { }
        }

        window.HandlerChanged += (_, _) => ApplyNativeTitleBarColors();
        ThemeService.ThemeChanged += () => MainThread.BeginInvokeOnMainThread(ApplyNativeTitleBarColors);
#endif
        return window;
    }

#if WINDOWS
    private static global::Windows.UI.Color ToWinColor(Color c) =>
        global::Windows.UI.Color.FromArgb(
            (byte)Math.Clamp((int)Math.Round(c.Alpha * 255f), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Red * 255f), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Green * 255f), 0, 255),
            (byte)Math.Clamp((int)Math.Round(c.Blue * 255f), 0, 255));
#endif

    private static string TryPeekVaultUser()
    {
        try
        {
            return Credentials.PasswordVault.Get("MALPlus")?.UserName;
        }
        catch (Exception ex)
        {
            return "err:" + ex.GetType().Name;
        }
    }

    protected override void OnStart()
    {
base.OnStart();

        System.Diagnostics.Debug.WriteLine("=== MALPlus App.OnStart ===");
        try
        {
            AppLog.Info("Lifecycle", $"MAL+ v{AppInfo.VersionString} started on {DeviceInfo.Manufacturer} {DeviceInfo.Model} ({DeviceInfo.Platform} {DeviceInfo.VersionString})");
        }
        catch { }

        Task.Run(async () =>
        {
            StartupTrace.Mark("initapp-begin");
            var initTask = InitializationRoutines.InitApp();
            try
            {
                await Task.WhenAny(InitializationRoutines.AwaitableCompletion.Task, Task.Delay(TimeSpan.FromSeconds(6)));
            }
            catch
            {
            }
            finally
            {
                InitializationRoutines.AwaitableCompletion.TrySetResult(true);
                _ = initTask.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }

            StartupTrace.Mark("initapp-ready");
            try
            {
                Console.WriteLine("MALPLUS boot state: auth=" + Credentials.Authenticated +
                                  " user='" + (Credentials.UserName ?? "<null>") + "'" +
                                  " id=" + Credentials.Id +
                                  " token=" + !string.IsNullOrEmpty(Settings.ApiToken) +
                                  " refresh=" + !string.IsNullOrEmpty(Settings.RefreshToken) +
                                  " vaultUser=" + (TryPeekVaultUser() ?? "<none>"));

                if (!string.Equals(Settings.LastOnboardingVersion, Settings.CurrentOnboardingVersion, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MALPLUS_SKIP_ONBOARDING")))
                {
                    StartupTrace.Mark("welcome-setup-begin");
                    await Views.WelcomeSetupPage.PresentAsync();
                    StartupTrace.Mark("welcome-setup-done");
                }

                if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        if (Shell.Current?.CurrentState?.Location?.OriginalString?.Contains("login") != true)
                            Shell.Current?.GoToAsync("login");
                    });
                }
                else
                {
                    // Apply DefaultMenuTab setting (anime/manga/discover) or test route
                    try
                    {
                        var envRoute = Environment.GetEnvironmentVariable("MALPLUS_START_ROUTE");
                        var startTab = Settings.DefaultMenuTab ?? "anime";
                        var route = !string.IsNullOrWhiteSpace(envRoute) ? envRoute : startTab switch
                        {
                            "discover" => "//discover",
                            "manga" => "//manga",
                            "more" => "//more",
                            _ => "//anime"
                        };
                        StartupTrace.Mark("start-tab-" + (envRoute ?? startTab));
                        await MainThread.InvokeOnMainThreadAsync(async () =>
                        {
                            if (Shell.Current is AppShell appShell && AppShell.IsRootSectionLocation(route))
                            {
                                var targetSection = AppShell.SectionOf(route);
                                if (appShell.CurrentPage is Views.MainTabsPage tabs &&
                                    string.Equals(tabs.ActiveSection, targetSection, StringComparison.OrdinalIgnoreCase))
                                    return;
                                await appShell.SwitchRootTabAsync(route);
                            }
                            else if (Shell.Current != null)
                                await Shell.Current.GoToAsync(route);
                        });
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("App", "MALPLUS start tab nav failed: " + ex.Message);
                    }
                    try
                    {
                        var client = await MALPlus.XShared.ViewModels.ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync();
                        Console.WriteLine("MALPLUS boot api client ok=" + (client != null));
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("App", "MALPLUS boot api client FAILED " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("App", "MALPLUS login nav failed: " + ex.Message);
            }
            await MainActivity.ApplyPendingDeepLinkAsync();

            _ = Task.Run(async () =>
            {
                await InitializationRoutines.AwaitPrimaryTabReadyAsync(3500);
                await Task.Delay(2000);
                await AppUpdateService.CheckStartupUpdateAsync();
                await Services.GitHubStarService.MaybePromptOnStartupAsync();
            });
        });
    }

    /// <summary>
    ///     Writes out the English titles the reader collected this session.
    /// </summary>
    /// <remarks>
    ///     Without this the dictionary stayes in memory only, so every cold start began with an empty
    ///     one and the switch had no effect on a list that was not already showing English titles.
    ///     Nothing else in the app ever saved it: the provider had no caller at all.
    /// </remarks>
    protected override void OnSleep()
    {
        base.OnSleep();
        try
        {
            // Started and left running rather than waited on. Blocking here on GetResult is the
            // classic way to wedge the platform's own save path: resume has to come back through
            // this same thread, and anything the write needs from it cannot get it while we hold it.
            // The write is skipped entirely when nothing changed, so there is rarely anything to lose.
            _ = MALPlus.XShared.ViewModels.ResourceLocator.EnglishTitlesProvider.SaveData();
        }
        catch (Exception ex)
        {
            AppLog.Warn("App", "MALPLUS EnglishTitles save on sleep failed: " + ex.GetType().Name);
        }
    }
}