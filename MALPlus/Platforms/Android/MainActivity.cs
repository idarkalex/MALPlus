using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using System.Linq;
using Microsoft.Maui;

namespace MALPlus;

[Activity(Theme = "@style/Maui.SplashTheme.Midnight", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Portrait,
    WindowSoftInputMode = SoftInput.AdjustNothing,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(new[] { Microsoft.Maui.ApplicationModel.Platform.Intent.ActionAppAction },
    Categories = new[] { Android.Content.Intent.CategoryDefault })]
[IntentFilter(new[] { Android.Content.Intent.ActionView },
    Categories = new[] { Android.Content.Intent.CategoryDefault, Android.Content.Intent.CategoryBrowsable },
    DataScheme = "malplus")]
[IntentFilter(new[] { Android.Content.Intent.ActionView },
    Categories = new[] { Android.Content.Intent.CategoryDefault, Android.Content.Intent.CategoryBrowsable },
    DataScheme = "https",
    DataHost = "myanimelist.net",
    DataPathPrefix = "/anime")]
[IntentFilter(new[] { Android.Content.Intent.ActionView },
    Categories = new[] { Android.Content.Intent.CategoryDefault, Android.Content.Intent.CategoryBrowsable },
    DataScheme = "https",
    DataHost = "myanimelist.net",
    DataPathPrefix = "/manga")]
public class MainActivity : MauiAppCompatActivity
{
    public static MainActivity Instance { get; private set; }
    public static Intent DeepLinkIntent { get; private set; }
    public static string PendingDeepLinkPath { get; private set; }

/// <summary>
    ///     The callback currently sitting in front of the Shell's, if any. Static because the pages
    ///     that open a video only ever have the activity to hand, never this object.
    /// </summary>
    private static VideoOverlayBackCallback _armedBackCallback;

    /// <summary>
    ///     The callback currently routing back to whatever page registered itself, if any.
    /// </summary>
    private static BackNavCallback _armedBackNavCallback;
    private static BackNavCallback _armedExitBackCallback;
    private static long _lastExitBackPressTick;

    /// <summary>
    ///     Arms double-back-to-exit at the root tabs page so ConfirmExitOnBack works
    ///     even when BackRouter has nothing registered. Reuses BackNavCallback to avoid
    ///     introducing a new JNI type.
    /// </summary>
    public static void ArmExitBackCallback()
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity as MainActivity;
        if (activity == null)
            return;
        DisarmExitBackCallback();
        _armedExitBackCallback = new BackNavCallback(activity, isExitGuard: true);
        activity.OnBackPressedDispatcher.AddCallback(activity, _armedExitBackCallback);
        Android.Util.Log.Info("MALPlus Back", "exit-guard armed");
    }

    public static void DisarmExitBackCallback()
    {
        if (_armedExitBackCallback == null)
            return;
        Android.Util.Log.Info("MALPlus Back", "exit-guard disarmed");
        _armedExitBackCallback.Enabled = false;
        _armedExitBackCallback = null;
    }

    private static bool TryConsumeExitBackPress(MainActivity owner)
    {
        if (!XShared.Utils.Settings.ConfirmExitOnBack)
            return false;

        var nav = Microsoft.Maui.Controls.Shell.Current?.Navigation;
        if (nav != null && ((nav.NavigationStack?.Count ?? 1) > 1 || (nav.ModalStack?.Count ?? 0) > 0))
            return false;

        if (Services.Navigation.BackRouter.HasTarget)
            return false;

        var now = System.Environment.TickCount64;
        if (_lastExitBackPressTick == 0 || now - _lastExitBackPressTick > 2000)
        {
            _lastExitBackPressTick = now;
            try
            {
                Android.Widget.Toast.MakeText(owner, "Press back again to exit", Android.Widget.ToastLength.Short)?.Show();
            }
            catch { }
            return true;
        }

        _lastExitBackPressTick = 0;
        return false;
    }

    /// <summary>
    ///     Puts the page navigation in front of the back gesture, so pressing back goes where the
    ///     reader came from rather than popping to whatever happens to be under the current page.
    /// </summary>
    /// <remarks>
    ///     Registered at the moment a page arrives, not at startup, for the same reason as the video
    ///     overlay: the dispatcher runs the most recently added enabled callback first, and the Shell
    ///     adds its own after OnCreate returns. A callback added in OnCreate therefore sits behind the
    ///     Shell's and never sees a press, which is exactly what was measured for the video overlay
    ///     before this mechanism was adopted.
    ///     <para>
    ///     When nothing has registered anywhere to go back to, the callback stands itself down for that
    ///     press and re-dispatches, which lets the Shell's own callback do the navigating. That keeps
    ///     the behaviour of every page that does not use this identical to how it was.
    ///     </para>
    /// </remarks>
    public static void ArmBackNavCallback()
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity as MainActivity;
        if (activity == null)
            return;
        DisarmBackNavCallback();
        _armedBackNavCallback = new BackNavCallback(activity);
        activity.OnBackPressedDispatcher.AddCallback(activity, _armedBackNavCallback);
        Android.Util.Log.Info("MALPlus Back", "backnav armed");
    }

    /// <summary>
    ///     Takes the back navigation back out of the back gesture.
    /// </summary>
    public static void DisarmBackNavCallback()
    {
        if (_armedBackNavCallback == null)
            return;
        Android.Util.Log.Info("MALPlus Back", "backnav disarmed");
        _armedBackNavCallback.Enabled = false;
        _armedBackNavCallback = null;
    }

    private sealed class BackNavCallback : AndroidX.Activity.OnBackPressedCallback
    {
        private readonly MainActivity _owner;
        private readonly bool _isExitGuard;

        public BackNavCallback(MainActivity owner) : this(owner, isExitGuard: false) { }

        public BackNavCallback(MainActivity owner, bool isExitGuard) : base(enabled: true)
        {
            _owner = owner;
            _isExitGuard = isExitGuard;
        }

        public override void HandleOnBackPressed()
        {
            if (_isExitGuard)
            {
                if (TryConsumeExitBackPress(_owner))
                {
                    Android.Util.Log.Info("MALPlus Back", "exit-guard toast shown");
                    return;
                }

                Enabled = false;
                if (ReferenceEquals(_armedExitBackCallback, this))
                    _armedExitBackCallback = null;
                _owner.OnBackPressedDispatcher.OnBackPressed();
                return;
            }

            var handled = false;
            try
            {
                handled = Services.Navigation.BackRouter.TryGoBack();
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPLUS", "back-nav callback failed: " + ex.GetType().Name);
            }
            Android.Util.Log.Info("MALPlus Back", $"backnav handled={handled}");
            if (handled)
                return;

            if (TryConsumeExitBackPress(_owner))
                return;

            // Nobody has anything to go back to, so this becomes the Shell's press. Left disabled
            // rather than re-enabled, so a stale entry does not keep intercepting later presses just
            // to forward them.
            Enabled = false;
            if (ReferenceEquals(_armedBackNavCallback, this))
                _armedBackNavCallback = null;
            _owner.OnBackPressedDispatcher.OnBackPressed();
        }
    }

    private sealed class GlobalNavigationInsetsListener : global::Java.Lang.Object,
        global::AndroidX.Core.View.IOnApplyWindowInsetsListener
    {
        public global::AndroidX.Core.View.WindowInsetsCompat OnApplyWindowInsets(
            global::Android.Views.View v, global::AndroidX.Core.View.WindowInsetsCompat insets)
        {
            try
            {
                var statusBars = insets.GetInsets(global::AndroidX.Core.View.WindowInsetsCompat.Type.StatusBars());
                var cutoutTop = insets.DisplayCutout?.SafeInsetTop ?? 0;
                MALPlus.Services.WindowInsetsHelper.UpdateCachedTopInset(Math.Max(statusBars.Top, cutoutTop));

                var navBars = insets.GetInsets(global::AndroidX.Core.View.WindowInsetsCompat.Type.NavigationBars());
                v.SetPadding(0, 0, 0, navBars.Bottom);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("MALPLUS", "Global insets failed: " + ex.Message);
            }

            return insets;
        }
    }

    private static bool IsSavedThemeBlack()
    {
        try
        {
            var rawTheme = global::Microsoft.Maui.Storage.Preferences.Default.Get("AppTheme", (string)null);
            if (!string.IsNullOrEmpty(rawTheme))
            {
                var idx = rawTheme.IndexOf(':');
                var val = idx >= 0 ? rawTheme.Substring(idx + 1) : rawTheme;
                if (int.TryParse(val, out var themeId) && themeId >= 0 && (themeId % 2 == 1))
                    return true;
            }
            var rawAmoled = global::Microsoft.Maui.Storage.Preferences.Default.Get("DarkThemeAmoled", (string)null);
            if (!string.IsNullOrEmpty(rawAmoled))
            {
                var idx = rawAmoled.IndexOf(':');
                var val = idx >= 0 ? rawAmoled.Substring(idx + 1) : rawAmoled;
                if (bool.TryParse(val, out var amoled) && amoled)
                    return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static global::Android.Graphics.Color ResolveSavedBackgroundColor()
    {
        try
        {
            var rawTheme = global::Microsoft.Maui.Storage.Preferences.Default.Get("AppTheme", (string)null);
            if (!string.IsNullOrEmpty(rawTheme))
            {
                var idx = rawTheme.IndexOf(':');
                var val = idx >= 0 ? rawTheme.Substring(idx + 1) : rawTheme;
                if (int.TryParse(val, out var themeId))
                {
                    var bg = MALPlus.Services.ThemeService.GetPalette(themeId).Background;
                    return new global::Android.Graphics.Color(
                        (int)(bg.Red * 255), (int)(bg.Green * 255), (int)(bg.Blue * 255), (int)(bg.Alpha * 255));
                }
            }
        }
        catch { }

        return IsSavedThemeBlack()
            ? new global::Android.Graphics.Color(0, 0, 0, 255)
            : new global::Android.Graphics.Color(5, 21, 34, 255);
    }

    protected override void OnCreate(Bundle savedInstanceState)
    {
        var initialBg = ResolveSavedBackgroundColor();
        try
        {
            Window?.SetBackgroundDrawable(new global::Android.Graphics.Drawables.ColorDrawable(initialBg));
            Window?.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
            Window?.SetNavigationBarColor(initialBg);
        }
        catch { }
        base.OnCreate(savedInstanceState);
        Instance = this;
        try
        {
            Window?.DecorView?.SetBackgroundColor(initialBg);
        }
        catch { }

        // Unlock max display refresh rate (120Hz/144Hz)
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                var display = Display;
                if (display != null)
                {
                    var modes = display.GetSupportedModes();
                    if (modes != null && modes.Length > 0)
                    {
                        var maxFps = modes.Max(m => m.RefreshRate);
                        if (Window?.Attributes != null)
                        {
                            Window.Attributes.PreferredRefreshRate = maxFps;
                            var bestMode = modes.OrderByDescending(m => m.RefreshRate).First();
                            Window.Attributes.PreferredDisplayModeId = bestMode.ModeId;
                        }
                    }
                }
            }
            else if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
            {
                var modes = Display?.GetSupportedModes();
                if (modes != null && modes.Length > 0)
                {
                    var bestMode = modes.OrderByDescending(m => m.RefreshRate).First();
                    var lp = Window?.Attributes;
                    if (lp != null)
                    {
                        lp.PreferredDisplayModeId = bestMode.ModeId;
                        Window.Attributes = lp;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("MALPLUS", "Failed to set preferred refresh rate: " + ex.Message);
        }

        try
        {
            var content = FindViewById(global::Android.Resource.Id.Content);
            if (content != null)
            {
                global::AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(content,
                    new GlobalNavigationInsetsListener());
                HoldSplashUntilPrimaryTabReady(content);
            }

            SetWindowThemeColors(MALPlus.XShared.Utils.Settings.DarkThemeAmoled);

            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                if (Window?.DecorView != null)
                    Window.DecorView.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;

                try
                {
                    var afm = GetSystemService(Java.Lang.Class.FromType(typeof(Android.Views.Autofill.AutofillManager))) as Android.Views.Autofill.AutofillManager;
                    afm?.DisableAutofillServices();
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPLUS", "global insets listener failed: " + ex.Message);
        }

        // Edge to edge, declared in the manifest AND applied here. The manifest attribute only
        // tells the system the app is willing to draw under the cutout; this is what makes the
        // window actually do it. Without it every WindowInsets the app reads comes back as zero,
        // the notch keeps a black band, and a full screen video is letterboxed by the status bar.
        //
        // Every page applies its own top inset now (EdgeToEdgeInsets), because MAUI does not do
        // it for us and the alternative was the window shrinking, which is what the system bar
        // colours used to handle.
        try
        {
            MALPlus.Services.WindowInsetsHelper.Enable(this);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("MALPLUS", "edge to edge failed: " + ex.GetType().Name);
        }

        // Portrait on a phone, free to rotate on a tablet. Applied before anything is built so the
        // first layout is already the right way up rather than flashing sideways.
        MALPlus.Services.OrientationPolicy.Apply(this);

        Android.Util.Log.Info("MALPLUS", $"OnCreate intent data: {Intent?.Data}");
        if (Intent?.Data != null)
        {
            var path = ResolveDeepLinkPath(Intent.Data.ToString());
            if (!string.IsNullOrEmpty(path))
            {
                DeepLinkIntent = Intent;
                PendingDeepLinkPath = path;
            }
        }

        // An open video overlay has to be the first thing the back gesture meets, otherwise back
        // pops the navigation stack and leaves the player behind.
        //
        // This cannot live in an OnBackPressed override. Verified on device: with predictive back
        // the platform routes through OnBackPressedDispatcher and Activity.OnBackPressed is never
        // called at all, which is why pressing back used to close the whole details page instead of
        // just the video. Registering here does not work either: the dispatcher runs the most
        // recently added callback FIRST and the Shell adds its own after OnCreate returns, so one
        // added here sits behind the Shell's and never sees the press, which is also what was
        // measured. ArmVideoBackCallback adds it at the moment an overlay opens instead.
#if DEBUG
        HandleSmokeIntent(Intent);
#endif
    }

    /// <summary>
    ///     Re-applies the portrait lock when the window crosses the compact breakpoint.
    /// </summary>
    /// <remarks>
    ///     The activity declares ScreenSize and Orientation in ConfigurationChanges, so a rotation
    ///     does not recreate it and this is the only place that sees the new size. A tablet folded
    ///     down to a narrow window, or a phone put into split screen, crosses the line in both
    ///     directions and the lock has to follow it. Apply is a no-op when the orientation is already
    ///     what the policy wants, which is what keeps this from looping against itself: assigning
    ///     RequestedOrientation raises a configuration change even when the value does not move.
    /// </remarks>
    public static void SetWindowThemeColors(bool isAmoled)
    {
        try
        {
            var sheet = MALPlus.Services.ThemeService.CurrentSheet;
            var bg = MALPlus.Services.ThemeService.CurrentBackground;
            var navColor = new global::Android.Graphics.Color(
                (int)(sheet.Red * 255), (int)(sheet.Green * 255), (int)(sheet.Blue * 255), (int)(sheet.Alpha * 255));
            var bgColor = new global::Android.Graphics.Color(
                (int)(bg.Red * 255), (int)(bg.Green * 255), (int)(bg.Blue * 255), (int)(bg.Alpha * 255));
            Instance?.Window?.SetNavigationBarColor(navColor);
            Instance?.Window?.DecorView?.SetBackgroundColor(bgColor);
            ApplySystemBarIconContrast();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPLUS", "SetWindowThemeColors failed: " + ex.Message);
        }
    }

    private static void ApplySystemBarIconContrast()
    {
        try
        {
            var window = Instance?.Window;
            if (window?.DecorView == null)
                return;
            // All MAL+ palettes are dark; force light (white) status/nav bar icons even
            // when the device OS is set to light mode.
            var controller = global::AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView);
            if (controller != null)
            {
                controller.AppearanceLightStatusBars = false;
                controller.AppearanceLightNavigationBars = false;
            }
        }
        catch { }
    }

    protected override void OnResume()
    {
        base.OnResume();
        ApplySystemBarIconContrast();
        MALPlus.Services.AppUpdateService.ResumePendingInstallIfAny();
        try
        {
            var nav = Microsoft.Maui.Controls.Shell.Current?.Navigation;
            if (_armedExitBackCallback == null &&
                _menuBackCallback == null &&
                _armedBackCallback == null &&
                _armedBackNavCallback == null &&
                Microsoft.Maui.Controls.Shell.Current?.CurrentPage is Views.MainTabsPage &&
                (nav == null || ((nav.NavigationStack?.Count ?? 1) <= 1 && (nav.ModalStack?.Count ?? 0) == 0)))
            {
                ArmExitBackCallback();
            }
        }
        catch { }
    }

    private static volatile bool _keepSplashOnScreen = true;

    private void HoldSplashUntilPrimaryTabReady(Android.Views.View content)
    {
        var readyTask = MALPlus.XShared.BL.InitializationRoutines.PrimaryTabReady.Task;
        if (readyTask.IsCompleted)
        {
            _keepSplashOnScreen = false;
            MALPlus.Services.StartupTrace.TryMarkOnce("splash-released-ready");
            return;
        }

        _keepSplashOnScreen = true;
        var observer = content.ViewTreeObserver;
        if (observer != null && observer.IsAlive)
            observer.AddOnPreDrawListener(new KeepSplashPreDrawListener(content));

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            var reason = "timeout";
            try
            {
                await MALPlus.XShared.BL.InitializationRoutines.AwaitPrimaryTabReadyAsync(3800).ConfigureAwait(false);
                if (MALPlus.XShared.BL.InitializationRoutines.PrimaryTabReady.Task.IsCompleted)
                    reason = "ready";
            }
            catch { }
            _keepSplashOnScreen = false;
            MALPlus.Services.StartupTrace.TryMarkOnce("splash-released-" + reason);
            Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(() =>
            {
                try { FindViewById(global::Android.Resource.Id.Content)?.Invalidate(); } catch { }
            });
        });
    }

    private sealed class KeepSplashPreDrawListener : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        private readonly Android.Views.View _content;

        public KeepSplashPreDrawListener(Android.Views.View content)
        {
            _content = content;
        }

        public bool OnPreDraw()
        {
            if (_keepSplashOnScreen)
                return false;

            try
            {
                var obs = _content?.ViewTreeObserver;
                if (obs != null && obs.IsAlive)
                    obs.RemoveOnPreDrawListener(this);
            }
            catch { }
            return true;
        }
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        MALPlus.Services.OrientationPolicy.Apply(this);
    }

    private bool _swipeChildCancelSent;

    public override bool DispatchTouchEvent(MotionEvent e)
    {
        var suppress = PullToRefreshObserver.Observe(this, e);
        if (!suppress)
        {
            suppress = HorizontalSwipeObserver.Observe(this, e);
            if (suppress)
                PullToRefreshObserver.Cancel();
        }
        if (suppress)
        {
            if (!_swipeChildCancelSent && e.ActionMasked != MotionEventActions.Cancel)
            {
                var cancel = MotionEvent.Obtain(e);
                cancel.Action = MotionEventActions.Cancel;
                base.DispatchTouchEvent(cancel);
                cancel.Recycle();
                _swipeChildCancelSent = true;
            }

            if (e.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
                _swipeChildCancelSent = false;

            return true;
        }

        if (e.ActionMasked is MotionEventActions.Down or MotionEventActions.Up or MotionEventActions.Cancel)
            _swipeChildCancelSent = false;

        return base.DispatchTouchEvent(e);
    }

    /// <summary>
    ///     Puts the video overlay in front of the back gesture, for as long as one is open.
    /// </summary>
    /// <remarks>
    ///     Re-adding is the whole point: OnBackPressedDispatcher runs the most recently added
    ///     callback first, so registering while the overlay is opening is the only moment at which
    ///     this callback is guaranteed to be ahead of the Shell's. The previous one is only disabled
    ///     rather than removed, because this binding of AndroidX.Activity exposes addCallback but
    ///     not removeCallback; the dispatcher skips disabled callbacks, so that is equivalent apart
    ///     from the dead entry, which costs nothing on a press.
    /// </remarks>
    public static void ArmVideoBackCallback()
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity as MainActivity;
        if (activity == null)
            return;
        DisarmVideoBackCallback();
        _armedBackCallback = new VideoOverlayBackCallback(activity);
        activity.OnBackPressedDispatcher.AddCallback(activity, _armedBackCallback);
    }

    /// <summary>
    ///     Takes the overlay back out of the back gesture once it is closed, so the next press
    ///     navigates instead of being handed to a callback with nothing to do.
    /// </summary>
    public static void DisarmVideoBackCallback()
    {
        if (_armedBackCallback == null)
            return;
        _armedBackCallback.Enabled = false;
        _armedBackCallback = null;
    }

        /// <summary>
        ///     Gives the video overlay first refusal on the back gesture. If nothing claims the
        ///     press it stands itself down for that one press so the next callback, the Shell's,
        ///     does the navigating, and then re-enables itself so it can claim a later press.
        /// </summary>
        private sealed class VideoOverlayBackCallback : AndroidX.Activity.OnBackPressedCallback
        {
            private readonly MainActivity _owner;

            public VideoOverlayBackCallback(MainActivity owner) : base(enabled: true) => _owner = owner;

public override void HandleOnBackPressed()
            {
                try
                {
                    if (Services.VideoWebViewHelper.TryExitCustomView())
                    {
                        return;
                    }

                    if (Services.FullscreenVideo.IsActive)
                    {
                        Services.FullscreenVideo.Exit();
                        return;
                    }

                    if (Services.VideoWebViewHelper.BackHandler?.Invoke() == true)
                    {
                            return;
                    }
                }
                catch (Exception ex)
                {
                    Android.Util.Log.Warn("MALPLUS", "Video back callback failed: " + ex.GetType().Name);
                }

                // Left disabled rather than re-enabled: the overlay is closed by now, and a stale
                // callback sitting on top of the dispatcher would keep intercepting later presses
                // just to forward them. Arming again makes a fresh one.
                Enabled = false;
                _armedBackCallback = null;
                _owner.OnBackPressedDispatcher.OnBackPressed();
            }
        }

    /// <summary>
    ///     Puts a dismissing panel in front of the back gesture, for as long as one is open.
    ///     <remarks>
    ///     Same mechanism as the video overlay, and for the same reason: the dispatcher runs the most
    ///     recently added callback first, so a callback registered while the panel is opening is the
    ///     only one guaranteed to be ahead of the Shell's. Registering on page load does not work.
    ///     </remarks>
    /// </summary>
    public static void ArmMenuBackCallback(Action onBack)
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity as MainActivity;
        if (activity == null || onBack == null)
            return;
        DisarmMenuBackCallback();
        _menuBackCallback = new MenuBackCallback(activity, onBack);
        activity.OnBackPressedDispatcher.AddCallback(activity, _menuBackCallback);
        Android.Util.Log.Info("MALPlus Back", "menu-back armed");
    }

    public static void DisarmMenuBackCallback()
    {
        if (_menuBackCallback == null)
            return;
        Android.Util.Log.Info("MALPlus Back", "menu-back disarmed");
        // Disabled rather than removed: this binding of AndroidX.Activity exposes addCallback but not
        // removeCallback, and the dispatcher skips disabled callbacks, so this is equivalent apart from
        // the dead entry.
        _menuBackCallback.Enabled = false;
        _menuBackCallback = null;
    }

    private static MenuBackCallback _menuBackCallback;

    private sealed class MenuBackCallback : AndroidX.Activity.OnBackPressedCallback
    {
        private readonly MainActivity _owner;
        private readonly Action _onBack;

        public MenuBackCallback(MainActivity owner, Action onBack) : base(enabled: true)
        {
            _owner = owner;
            _onBack = onBack;
        }

        public override void HandleOnBackPressed()
        {
            Android.Util.Log.Info("MALPlus Back", "menu-back handled");
            try
            {
                _onBack();
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPLUS", "Menu back callback failed: " + ex.GetType().Name);
            }

            // Deliberately NOT forwarding to the dispatcher afterwards, unlike the video overlay: a
            // forwarded press is handled by the Shell as well, so closing the panel also popped the
            // page under it. The press that opened the panel belongs to the panel.
            Enabled = false;
            _menuBackCallback = null;
        }
    }

    /// <summary>
    ///     Kept only as a fallback for platforms and manifest settings where the dispatcher is
    ///     not in charge and the system still calls this. On Android 13+ with predictive back it
    ///     never runs, and <see cref="VideoOverlayBackCallback"/> is what actually gets the
    ///     gesture.
    /// </summary>
        public override void OnBackPressed()
        {
            // An open video overlay gets first refusal: the back gesture must drop the player and
            // leave the user on the same page instead of popping the navigation stack.
            try
            {
                if (Services.VideoWebViewHelper.BackHandler?.Invoke() == true)
                    return;
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("MALPLUS", "BackHandler failed: " + ex.GetType().Name);
            }

            base.OnBackPressed();
        }

        protected override void OnNewIntent(Intent intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
#if DEBUG
        HandleSmokeIntent(intent);
#endif
        Android.Util.Log.Info("MALPLUS", $"OnNewIntent data: {intent?.Data}");
        if (intent?.Data != null)
        {
            var path = ResolveDeepLinkPath(intent.Data.ToString());
            if (!string.IsNullOrEmpty(path))
            {
                DeepLinkIntent = intent;
                PendingDeepLinkPath = path;
                HandleDeepLinkNavigation(path);
            }
        }
    }

#if DEBUG
    private static void HandleSmokeIntent(Intent intent)
    {
        var cmd = intent?.GetStringExtra("smoke_cmd");
        if (string.IsNullOrWhiteSpace(cmd))
            return;
        var arg = intent.GetStringExtra("smoke_arg") ?? "30";
        var seq = intent.GetStringExtra("smoke_seq") ?? "intent";
        MALPlus.Services.DebugSmokeRunner.Execute(cmd, arg, seq);
    }
#endif

    private static bool IsAllowedDeepLinkRoute(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var qIdx = path.IndexOf('?');
        var route = (qIdx >= 0 ? path.Substring(0, qIdx) : path).Trim().TrimStart('/');
        return route.Equals("animedetails", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("calendar", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("animelist", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("search", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("notifications", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("settings", StringComparison.OrdinalIgnoreCase) ||
               route.Equals("profile", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveDeepLinkPath(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return null;

        const string schemePrefix = "malplus://";
        if (uri.StartsWith(schemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var route = uri.Substring(schemePrefix.Length);
#if DEBUG
            if (string.Equals(route, "star-prompt", StringComparison.OrdinalIgnoreCase))
                return route;
#endif
            return IsAllowedDeepLinkRoute(route) ? route : null;
        }

        if (uri.Contains("myanimelist.net/anime/", StringComparison.OrdinalIgnoreCase) ||
            uri.Contains("myanimelist.net/manga/", StringComparison.OrdinalIgnoreCase))
        {
            var isManga = uri.Contains("/manga/", StringComparison.OrdinalIgnoreCase);
            var match = System.Text.RegularExpressions.Regex.Match(uri, @"^https?://(?:www\.)?myanimelist\.net/(?:anime|manga)/(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var id))
            {
                return $"animedetails?id={id}&manga={isManga.ToString().ToLowerInvariant()}";
            }
        }

        return null;
    }

    public static async Task ApplyPendingDeepLinkAsync()
    {
        var path = PendingDeepLinkPath;
        if (string.IsNullOrWhiteSpace(path))
            return;
#if DEBUG
        if (string.Equals(path, "star-prompt", StringComparison.OrdinalIgnoreCase))
        {
            PendingDeepLinkPath = null;
            await Services.GitHubStarService.ShowPromptAsync();
            return;
        }
#endif
        if (!IsAllowedDeepLinkRoute(path))
        {
            PendingDeepLinkPath = null;
            return;
        }
        Android.Util.Log.Info("MALPLUS", $"Applying pending deep link: {path}");
        var succeeded = await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            try
            {
                await Shell.Current.GoToAsync(path);
                Android.Util.Log.Info("MALPLUS", "Pending deep link success");
                return true;
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("MALPLUS", $"Pending deep link failed: {ex}");
                return false;
            }
        });
        // Only clear on success: a link dropped while Shell was still building
        // would otherwise be lost with no way to retry.
        if (succeeded)
            PendingDeepLinkPath = null;
    }

    private void HandleDeepLinkNavigation(string uri)
    {
        var path = ResolveDeepLinkPath(uri) ?? (IsAllowedDeepLinkRoute(uri) ? uri : null);
        if (string.IsNullOrWhiteSpace(path))
            return;
        Android.Util.Log.Info("MALPLUS", $"Deep link path: {path}");
#if DEBUG
        if (string.Equals(path, "star-prompt", StringComparison.OrdinalIgnoreCase))
        {
            PendingDeepLinkPath = null;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    if (Shell.Current != null)
                    {
                        await Services.GitHubStarService.ShowPromptAsync();
                        return;
                    }
                    await System.Threading.Tasks.Task.Delay(250);
                }
            });
            return;
        }
#endif
        MainThread.BeginInvokeOnMainThread(async () =>
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    if (Shell.Current != null)
                    {
                        try
                        {
                            Android.Util.Log.Info("MALPLUS", $"GoToAsync: {path}");
                            await Shell.Current.GoToAsync(path);
                            if (string.Equals(PendingDeepLinkPath, path, StringComparison.Ordinal))
                                PendingDeepLinkPath = null;
                            Android.Util.Log.Info("MALPLUS", "GoToAsync success");
                            return;
                        }
                            catch (Exception ex)
                            {
                                Android.Util.Log.Error("MALPLUS", $"Deep link failed: {ex}");
                                return;
                            }
                    }
                    Android.Util.Log.Info("MALPLUS", $"Shell.Current null, retry {attempt + 1}/20");
                    await System.Threading.Tasks.Task.Delay(250);
                }
                Android.Util.Log.Info("MALPLUS", "Shell.Current never became ready (20 retries)");
            });
        }
    }
