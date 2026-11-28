using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;
using MALPlus.Services;

namespace MALPlus;

public partial class App : Application
{
    public App()
    {
        StartupTrace.Mark("app-ctor-begin");
        InitializeComponent();
        MALPlus.XShared.ViewModels.SettingsViewModelBase.OnAmoledThemeChanged = () => ThemeService.ApplyTheme();
        MALPlus.XShared.Comm.Articles.AnnNewsQuery.UiDispatcher = action => MainThread.BeginInvokeOnMainThread(action);
        MALPlus.XShared.Comm.Articles.AnnNewsQuery.ImagePrewarmer = MALPlus.Converters.StringToImageSourceConverter.PrewarmUrlAsync;
        ThemeService.ApplyTheme();
        MauiCrashDiagnostics.Install();
        MainPage = new AppShell();
        StartupTrace.Mark("shell-built");
    }

    protected override Window CreateWindow(IActivationState activationState)
    {
        var window = new Window(MainPage ?? new AppShell())
        {
            Title = "MAL+"
        };
#if WINDOWS
        window.Width = 1000;
        window.Height = 720;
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

        void ApplyNativeTitleBarColors()
        {
            try
            {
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
                initTask.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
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
                                await appShell.SwitchRootTabAsync(route);
                            else if (Shell.Current != null)
                                await Shell.Current.GoToAsync(route);
                        });
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("MALPLUS start tab nav failed: " + ex.Message);
                    }
                    try
                    {
                        var client = await MALPlus.XShared.ViewModels.ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync();
                        Console.WriteLine("MALPLUS boot api client ok=" + (client != null));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("MALPLUS boot api client FAILED " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("MALPLUS login nav failed: " + ex.Message);
            }
            await MainActivity.ApplyPendingDeepLinkAsync();

            _ = Task.Run(async () =>
            {
                await Task.Delay(3000);
                await AppUpdateService.CheckStartupUpdateAsync();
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
            Console.WriteLine("MALPLUS EnglishTitles save on sleep failed: " + ex.GetType().Name);
        }
    }
}