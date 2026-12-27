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
#if WINDOWS
        // Must complete before anything reads settings/the vault (theme,
        // shell routing): a late migration raced the first-run login check,
        // and a store polluted by the earlier string-typed replay crashes
        // typed reads in this very constructor. The replay itself is typed
        // (SetLegacyPreference), so running it here is safe.
        MigrateLegacyUnpackagedDataIfPackaged();
#endif
        MALPlus.XShared.ViewModels.SettingsViewModelBase.OnAmoledThemeChanged = () => ThemeService.ApplyTheme();
        MALPlus.Models.Models.Anime.AnimeEpisode.HideSpoilersEnabledProvider = () => Settings.HideUnwatchedSpoilers;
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
            var newCts = new CancellationTokenSource();
            var prevCts = Interlocked.Exchange(ref saveBoundsCts, newCts);
            if (prevCts != null)
            {
                try { prevCts.Cancel(); } catch { }
                prevCts.Dispose();
            }
            var token = newCts.Token;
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

        bool rootFocusHooked = false;
        Action onWindowThemeChanged = () => MainThread.BeginInvokeOnMainThread(ApplyNativeTitleBarColors);

        window.Destroying += (_, _) =>
        {
            ThemeService.ThemeChanged -= onWindowThemeChanged;
            var ctsToDispose = Interlocked.Exchange(ref saveBoundsCts, null);
            if (ctsToDispose != null)
            {
                try { ctsToDispose.Cancel(); } catch { }
                ctsToDispose.Dispose();
            }
            PersistWindowBounds();
            Platforms.Windows.WindowsTrayService.Shutdown();
        };
        window.Deactivated += (_, _) => PersistWindowBounds();
        window.SizeChanged += (_, _) => SchedulePersistWindowBounds();

        // Containers (root panel, Shell content presenter, page scrollers,
        // tab strips, bordered blocks) draw a white system focus rectangle
        // around their whole block when they receive focus (window
        // activation, clicking empty page area, tabbing). Suppress it on
        // those element types proactively (near the root) and whenever a
        // large element takes focus; small leaf controls keep theirs.
        static bool IsFocusVisualContainer(Microsoft.UI.Xaml.FrameworkElement fe) =>
            fe is Microsoft.UI.Xaml.Controls.Panel or
                 Microsoft.UI.Xaml.Controls.ContentPresenter or
                 Microsoft.UI.Xaml.Controls.ScrollViewer or
                 Microsoft.UI.Xaml.Controls.Border ||
            (fe.ActualWidth > 400 && fe.ActualHeight > 200);

        void SuppressContainerFocusVisuals(Microsoft.UI.Xaml.DependencyObject root)
        {
            var stack = new System.Collections.Generic.Stack<(Microsoft.UI.Xaml.DependencyObject Element, int Depth)>();
            stack.Push((root, 0));
            int visited = 0;
            while (stack.Count > 0 && visited < 300)
            {
                var (element, depth) = stack.Pop();
                visited++;
                if (element is Microsoft.UI.Xaml.FrameworkElement fe &&
                    fe.UseSystemFocusVisuals &&
                    (element is Microsoft.UI.Xaml.Controls.Panel ||
                     element is Microsoft.UI.Xaml.Controls.ContentPresenter ||
                     element is Microsoft.UI.Xaml.Controls.ScrollViewer ||
                     element is Microsoft.UI.Xaml.Controls.Border))
                {
                    fe.UseSystemFocusVisuals = false;
                }
                if (depth >= 10)
                    continue;
                int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);
                for (int i = count - 1; i >= 0; i--)
                {
                    var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i);
                    if (child is Microsoft.UI.Xaml.Controls.Panel or
                        Microsoft.UI.Xaml.Controls.ContentPresenter or
                        Microsoft.UI.Xaml.Controls.ScrollViewer or
                        Microsoft.UI.Xaml.Controls.Border)
                    {
                        stack.Push((child, depth + 1));
                    }
                }
            }
        }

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
                        if (rootPanel.UseSystemFocusVisuals)
                            rootPanel.UseSystemFocusVisuals = false;
                    }
                    else if (nativeWin.Content is Microsoft.UI.Xaml.Controls.Control rootControl)
                    {
                        var bg = ThemeService.CurrentBackground;
                        rootControl.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(bg));
                        if (rootControl.UseSystemFocusVisuals)
                            rootControl.UseSystemFocusVisuals = false;
                    }

                    // When the window activates with no focused descendant,
                    // WinUI puts focus on a large container (the Shell
                    // content presenter), which draws a white focus
                    // rectangle around the whole content pane. Suppress the
                    // system focus visual on any such focused container;
                    // small leaf controls keep theirs.
                    try
                    {
                        var xamlRoot = nativeWin.Content?.XamlRoot;
                        if (xamlRoot != null &&
                            Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xamlRoot) is Microsoft.UI.Xaml.FrameworkElement focused &&
                            focused.UseSystemFocusVisuals &&
                            IsFocusVisualContainer(focused))
                        {
                            focused.UseSystemFocusVisuals = false;
                        }
                    }
                    catch { }

                    if (nativeWin.Content is Microsoft.UI.Xaml.UIElement contentRoot)
                    {
                        SuppressContainerFocusVisuals(contentRoot);
                        if (!rootFocusHooked)
                        {
                            rootFocusHooked = true;
                            contentRoot.GotFocus += (_, _) =>
                            {
                                try
                                {
                                    var xr = contentRoot.XamlRoot;
                                    if (xr != null &&
                                        Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xr) is Microsoft.UI.Xaml.FrameworkElement focusedNow &&
                                        focusedNow.UseSystemFocusVisuals &&
                                        IsFocusVisualContainer(focusedNow))
                                    {
                                        focusedNow.UseSystemFocusVisuals = false;
                                    }
                                }
                                catch { }
                            };
                        }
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

                    // The DWM frame border follows the OS theme, not ours:
                    // on a light-mode system it draws a white line around the
                    // window in windowed mode. Pin the frame to the palette
                    // (immersive dark mode + explicit border color) instead.
                    ApplyDwmWindowColors(hwnd);
                }
            }
            catch { }
        }

        window.HandlerChanged += (_, _) =>
        {
            ApplyNativeTitleBarColors();
            if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWin)
                Platforms.Windows.WindowsTrayService.Initialize(nativeWin);
        };
        window.Activated += (_, _) => ApplyNativeTitleBarColors();
        ThemeService.ThemeChanged += onWindowThemeChanged;
#endif
        return window;
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // DWMWA_USE_IMMERSIVE_DARK_MODE (20) + DWMWA_BORDER_COLOR (34): keeps the
    // windowed frame/border on the palette instead of the OS light theme's
    // white line. Border color is best-effort (unsupported before Win11
    // 22H2 returns an error we ignore); dark mode alone already fixes most.
    private static void ApplyDwmWindowColors(IntPtr hwnd)
    {
        try
        {
            var bg = ThemeService.CurrentBackground;
            double luminance = 0.299 * bg.Red + 0.587 * bg.Green + 0.114 * bg.Blue;
            int darkMode = luminance < 0.5 ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));

            int r = (int)Math.Round(bg.Red * 255f);
            int g = (int)Math.Round(bg.Green * 255f);
            int b = (int)Math.Round(bg.Blue * 255f);
            int borderColorRef = r | (g << 8) | (b << 16); // COLORREF 0x00BBGGRR
            DwmSetWindowAttribute(hwnd, 34, ref borderColorRef, sizeof(int));
        }
        catch { }
    }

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

    private static bool IsOnboardingPending()
        => !string.Equals(Settings.LastOnboardingVersion, Settings.CurrentOnboardingVersion, StringComparison.OrdinalIgnoreCase)
           && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MALPLUS_SKIP_ONBOARDING"));

    private bool _onboardingAfterLoginShown;

    private void OnLoginSucceededForOnboarding()
    {
        if (_onboardingAfterLoginShown || !IsOnboardingPending())
            return;
        _onboardingAfterLoginShown = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                // Let NavigateToStartPage's root-tab transition finish popping
                // LogInPage before pushing WelcomeSetupPage so PopToRootAsync/PopAsync
                // cannot swallow the setup wizard.
                await Task.Delay(250);
                if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
                {
                    _onboardingAfterLoginShown = false;
                    return;
                }
                if (!IsOnboardingPending())
                    return;
                await Views.WelcomeSetupPage.PresentAsync();
            }
            catch (Exception ex) { AppLog.Warn("App", "MALPLUS post-login onboarding failed: " + ex.Message); }
        });
    }

#if WINDOWS
    // First packaged (MSIX) launch after living under the unpackaged build:
    // carry the previous install's data over so settings/login/caches stay
    // where the user left them. The unpackaged app data directory is
    // %LOCALAPPDATA%\<PublisherDisplayName from the template manifest>\
    // com.idarkalex.malplus\Data (plus sibling Cache\ and Settings\).
    // Best-effort and only while the packaged data directory has no vault
    // yet, so it never overwrites live packaged data.
    private static void MigrateLegacyUnpackagedDataIfPackaged()
    {
        try
        {
            _ = global::Windows.ApplicationModel.Package.Current; // throws when unpackaged
        }
        catch { return; }

        try
        {
            var targetData = FileSystem.AppDataDirectory;
            var vaultExists = File.Exists(Path.Combine(targetData, "vault_MALPlus.dat"));

            // An earlier migration attempt replayed every legacy preference
            // as a raw string; the packaged Essentials store is typed
            // (LocalSettings objects), so typed reads then threw
            // InvalidCastException and killed startup. Detect that state
            // and repair it by replaying the legacy values with real types.
            var prefsNeedRepair = false;
            try { Preferences.Default.Get("HeroLayoutMigratedV083", false); }
            catch (InvalidCastException) { prefsNeedRepair = true; }

            if (vaultExists && !prefsNeedRepair)
                return;

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] legacyRoots =
            {
                Path.Combine(localAppData, "User Name", "com.idarkalex.malplus"),
                Path.Combine(localAppData, "com.idarkalex.malplus"),
                Path.Combine(localAppData, "MALPlus"),
            };
            string legacyBase = null;
            foreach (var root in legacyRoots)
            {
                var dataDir = Path.Combine(root, "Data");
                if (Directory.Exists(dataDir) && Directory.EnumerateFileSystemEntries(dataDir).Any())
                {
                    legacyBase = root;
                    break;
                }
            }
            if (legacyBase == null)
                return;

            // Deliberately NOT copying the legacy image Cache tree: it is
            // hundreds of MB of regenerable downloads, and copying it in the
            // constructor delayed first frame by ~20s (during which startup
            // routing had already decided the user was logged out).
            var copied = 0;
            if (!vaultExists)
                copied = CopyTree(Path.Combine(legacyBase, "Data"), targetData, skipTopLevelDirs: new[] { "logs" });

            // Essentials Preferences (settings + vault key) live in the legacy
            // Settings\preferences.dat as a JSON bag; replay it through the
            // packaged Preferences store so settings and the vault decrypt
            // key carry over. Without the key the copied vault file is useless.
            try
            {
                var prefsPath = Path.Combine(legacyBase, "Settings", "preferences.dat");
                if (File.Exists(prefsPath))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(prefsPath));
                    if (doc.RootElement.TryGetProperty("", out var bag) && bag.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        foreach (var entry in bag.EnumerateObject())
                        {
                            if (entry.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                                SetLegacyPreference(entry.Name, entry.Value.GetString());
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("App", "MALPLUS legacy preferences migration failed: " + ex.Message);
            }

            AppLog.Info("App", $"MALPLUS migrated {copied} files from legacy unpackaged install ({legacyBase}); preferences repaired={prefsNeedRepair}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("App", "MALPLUS legacy data migration failed: " + ex.Message);
        }
    }

    // Legacy values come in two shapes: MauiApplicationDataService keys
    // carry a "typecode:payload" prefix and are ALWAYS read back as strings
    // by that service in both stores, so they must be replayed verbatim as
    // strings. Direct Essentials keys (written with Preferences.Default.Set
    // from app code) have no prefix and are read back with typed getters;
    // those must be replayed as their real CLR types or the typed reads
    // throw InvalidCastException ("Unable to cast String to Boolean").
    private static void SetLegacyPreference(string key, string raw)
    {
        var sep = raw.IndexOf(':');
        var hasTypePrefix = sep > 0 && int.TryParse(raw.Substring(0, sep), out var code)
                            && Enum.IsDefined(typeof(TypeCode), code);
        if (!hasTypePrefix)
        {
            switch (key)
            {
                case "HeroLayoutMigratedV083":
                case "WinWindowMaximized":
                    Preferences.Default.Set(key, bool.TryParse(raw, out var b) && b);
                    return;
                case "WinWindowWidth":
                case "WinWindowHeight":
                    Preferences.Default.Set(key,
                        double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0d);
                    return;
                case "WinWindowX":
                case "WinWindowY":
                    Preferences.Default.Set(key, int.TryParse(raw, out var i) ? i : 0);
                    return;
            }
        }

        Preferences.Default.Set(key, raw);
    }

    private static int CopyTree(string sourceDir, string targetDir, string[] skipTopLevelDirs)
    {
        var copied = 0;
        if (!Directory.Exists(sourceDir))
            return 0;
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            try
            {
                var dest = Path.Combine(targetDir, Path.GetFileName(file));
                if (!File.Exists(dest))
                {
                    File.Copy(file, dest, overwrite: false);
                    copied++;
                }
            }
            catch { }
        }
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(dir);
            if (skipTopLevelDirs != null && skipTopLevelDirs.Contains(name))
                continue;
            copied += CopyTree(dir, Path.Combine(targetDir, name), skipTopLevelDirs: null);
        }
        return copied;
    }
#endif

    protected override void OnStart()
    {
base.OnStart();

        System.Diagnostics.Debug.WriteLine("=== MALPlus App.OnStart ===");
        try
        {
            AppLog.Info("Lifecycle", $"MAL+ v{AppInfo.VersionString} started on {DeviceInfo.Manufacturer} {DeviceInfo.Model} ({DeviceInfo.Platform} {DeviceInfo.VersionString})");
        }
        catch { }

        MALPlus.XShared.ViewModels.Main.LogInViewModel.LoginSucceeded -= OnLoginSucceededForOnboarding;
        MALPlus.XShared.ViewModels.Main.LogInViewModel.LoginSucceeded += OnLoginSucceededForOnboarding;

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

                if (!Credentials.Authenticated || string.IsNullOrWhiteSpace(Credentials.UserName))
                {
                    InitializationRoutines.MarkPrimaryTabReady();
                    // Login comes first: an unauthenticated launch goes to the
                    // login page; the pending first-run visual setup is then
                    // presented after a successful sign-in (LoginSucceeded
                    // hook in OnStart) or on a later authenticated launch.
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        if (Shell.Current?.CurrentState?.Location?.OriginalString?.Contains("login") != true)
                            Shell.Current?.GoToAsync("login");
                    });
                }
                else
                {
                    if (IsOnboardingPending())
                    {
                        InitializationRoutines.MarkPrimaryTabReady();
                        StartupTrace.Mark("welcome-setup-begin");
                        await Views.WelcomeSetupPage.PresentAsync();
                        StartupTrace.Mark("welcome-setup-done");
                    }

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

            AirCountdownClock.Start();

            _ = Task.Run(async () =>
            {
                await InitializationRoutines.AwaitPrimaryTabReadyAsync(3500);
                await Task.Delay(2000);
                await AppUpdateService.CheckStartupUpdateAsync();
                await RemoteNoticeService.CheckStartupNoticeAsync();
                if (!await AppUpdateService.MaybeShowWhatsNewAsync())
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
    protected override void OnResume()
    {
        base.OnResume();
        AirCountdownClock.Start();
        AirCountdownClock.RefreshNow();
    }

    protected override void OnSleep()
    {
        base.OnSleep();
        AirCountdownClock.Stop();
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