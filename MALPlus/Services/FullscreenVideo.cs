#if ANDROID
namespace MALPlus.Services;

/// <summary>
///     Full screen playback for the video overlays.
/// </summary>
/// <remarks>
///     Landscape plus the system bars hidden, which is what a video actually wants: the bars take a
///     slice of the short edge in portrait and nothing at all once they are gone. Both are restored
///     on the way out, orientation included, so leaving full screen never strands the app sideways.
/// </remarks>
public static class FullscreenVideo
{
    /// <summary>True while the app is in full screen. Read by the overlays to pick their icon.</summary>
    public static bool IsActive { get; private set; }

    private static readonly System.Collections.Generic.List<
        (global::Android.Views.ViewGroup View, int Left, int Top, int Right, int Bottom, bool ClipToPadding)>
        _savedVideoInsets = new System.Collections.Generic.List<
            (global::Android.Views.ViewGroup, int, int, int, int, bool)>();

    /// <summary>
    ///     Go landscape and hide the bars.
    /// </summary>
    /// <remarks>
    ///     Nothing is saved here, and nothing needs to be: <see cref="Exit" /> asks
    ///     <see cref="OrientationPolicy" /> what the app should be, which knows whether this is a
    ///     phone that has to stay portrait or a tablet that is free. The earlier version of this saved
    ///     the activity's orientation and there was nothing to save, because the activity never set
    ///     one: it inherited Unspecified from the manifest, so "restore what we found" restored
    ///     nothing and the app stayed landscape after the overlay closed.
    /// </remarks>
    public static void Enter(global::Android.Views.View anchor = null)
    {
        try
        {
            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            if (activity == null)
                return;

            // The lock stops applying before the rotation is asked for, and not after. MainActivity
            // re-applies the portrait lock from OnConfigurationChanged, and the rotation below is what
            // raises that: lock on, rotate to landscape, lock pulls it straight back to portrait,
            // WebView reads the second rotation as the video leaving full screen and the picture
            // closes itself the moment it opens.
            OrientationPolicy.Suspended = true;

            activity.RequestedOrientation = global::Android.Content.PM.ScreenOrientation.SensorLandscape;

            var window = activity.Window;
            if (window == null)
                return;

            // Two separate things were needed for the picture to reach the notch. Hiding the bars only
            // removes them; the window still reserves the cutout, which is why landscape video came
            // up with a black wedge along the long edge.
            //
            // LayoutInDisplayCutoutMode is what lets the window extend into it. ShortEdges is the one
            // that matters in landscape, where the cutout sits on a side; Always is only valid from
            // API 30 and buys nothing further for a video.
            if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.P)
            {
                var attributes = window.Attributes;
                if (attributes != null)
                {
                    attributes.LayoutInDisplayCutoutMode = global::Android.Views.LayoutInDisplayCutoutMode.ShortEdges;
                    window.Attributes = attributes;
                }
            }

            // And the window has to be told to lay out behind the bars rather than inside them.
            // Without this the insets still shrink the surface even with the bars hidden.
            AndroidX.Core.View.WindowCompat.SetDecorFitsSystemWindows(window, false);

            window.SetStatusBarColor(global::Android.Graphics.Color.Black);
            window.SetNavigationBarColor(global::Android.Graphics.Color.Black);

            // The modern API hides the bars without the layout resizing around them; the decor one is
            // kept as a fallback because some devices still only honour that path.
            var controller = window.InsetsController;
            if (controller != null)
            {
                controller.Hide(global::Android.Views.WindowInsets.Type.StatusBars() |
                                global::Android.Views.WindowInsets.Type.NavigationBars());
            }
            else if (window?.DecorView is { } decor)
            {
                // The compat controller is what Android 37 points the obsolete SystemUiVisibility
                // property at: it wraps the same platform API and emulates it below API 30, so the
                // pre-30 devices keep the immersive behaviour they had through the old flags.
                var compat = new AndroidX.Core.View.WindowInsetsControllerCompat(window, decor);
                compat.Hide(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
                compat.SystemBarsBehavior =
                    AndroidX.Core.View.WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
            }

            ReleaseVideoInsets(anchor ?? VideoWebViewHelper.ActivePlatformWebView as global::Android.Views.View);

            IsActive = true;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "Fullscreen enter failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Leave full screen and hand the orientation back to what the app should be.
    /// </summary>
    /// <remarks>
    ///     It used to hand it back to the sensor with Unspecified, which was right while nothing
    ///     locked the phone, and wrong the moment something did: Unspecified is the platform's own
    ///     "free to rotate", so a portrait locked phone that played one video came out of it unlocked
    ///     for the rest of the session. Asking the policy is what makes a phone portrait again and
    ///     still leaves a tablet free, which is why this does not just force Portrait.
    /// </remarks>
    public static void Exit()
    {
        // Released before the IsActive check, not inside it. Enter can suspend the portrait lock and
        // then return without ever reaching IsActive = true, and it can do the same by throwing: an
        // early return for a null window is the ordinary case, not an edge case. Gating the release on
        // IsActive left the lock suspended with no flag left to reset it, which is a phone that never
        // locks sideways again for the rest of the session.
        var wasSuspended = OrientationPolicy.Suspended;
        OrientationPolicy.Suspended = false;
        RestoreVideoInsets();

        if (!IsActive)
        {
            // Nothing else to undo, but the orientation still has to come back if the lock was the
            // only thing that had moved it.
            if (wasSuspended)
                RestoreDesiredOrientation();
            return;
        }

        try
        {
            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            var window = activity?.Window;

            window?.InsetsController?.Show(global::Android.Views.WindowInsets.Type.StatusBars() |
                                            global::Android.Views.WindowInsets.Type.NavigationBars());
            if (window?.DecorView is { } decor)
            {
                // Same replacement as Enter: below API 30 the compat controller is the only path, and
                // the obsolete property it used to set is gone.
                var compat = new AndroidX.Core.View.WindowInsetsControllerCompat(window, decor);
                compat.Show(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
            }

            // The app is edge-to-edge globally (see WindowInsetsHelper.Enable in MainActivity), so
            // leaving fullscreen re-asserts that instead of switching decor-fits back on and losing
            // the hero/Discover bleed for the rest of the session.
            if (activity != null)
                WindowInsetsHelper.Enable(activity);

            IsActive = false;

            // The lock starts applying again BEFORE the orientation is handed back, so the rotation to
            // portrait it causes cannot be undone by a later configuration change.
            OrientationPolicy.Suspended = false;
            RestoreDesiredOrientation();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "Fullscreen exit failed: " + ex.GetType().Name);
        }
    }

    private static void ReleaseVideoInsets(global::Android.Views.View anchor)
    {
        try
        {
            var parent = anchor?.Parent;
            while (parent is global::Android.Views.ViewGroup group)
            {
                if (!_savedVideoInsets.Any(saved => saved.View == group))
                {
                    _savedVideoInsets.Add((
                        group,
                        group.PaddingLeft,
                        group.PaddingTop,
                        group.PaddingRight,
                        group.PaddingBottom,
                        group.ClipToPadding));
                }

                group.SetClipToPadding(false);
                if (group.PaddingLeft != 0 || group.PaddingTop != 0 ||
                    group.PaddingRight != 0 || group.PaddingBottom != 0)
                {
                    group.SetPadding(0, 0, 0, 0);
                }

                parent = group.Parent;
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "fullscreen insets release failed: " + ex.GetType().Name);
        }
    }

    private static void RestoreVideoInsets()
    {
        try
        {
            for (var i = _savedVideoInsets.Count - 1; i >= 0; i--)
            {
                var saved = _savedVideoInsets[i];
                saved.View.SetPadding(saved.Left, saved.Top, saved.Right, saved.Bottom);
                saved.View.SetClipToPadding(saved.ClipToPadding);
                saved.View.RequestLayout();
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "fullscreen insets restore failed: " + ex.GetType().Name);
        }
        finally
        {
            _savedVideoInsets.Clear();
        }
    }

    /// <summary>
    ///     Puts the activity back on whatever <see cref="OrientationPolicy" /> wants: portrait on a
    ///     phone, free on a tablet.
    /// </summary>
    /// <remarks>
    ///     Not Unspecified. That is the platform's own "free to rotate", so restoring it here would
    ///     quietly unlock the phone for the rest of the session, once for every video watched.
    /// </remarks>
    private static void RestoreDesiredOrientation()
    {
        try
        {
            var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
            if (activity == null)
                return;
            activity.RequestedOrientation = OrientationPolicy.Desired(activity.Resources?.Configuration);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "orientation restore failed: " + ex.GetType().Name);
        }
    }
}
#else
namespace MALPlus.Services;

public static class FullscreenVideo
{
    public static bool IsActive { get; private set; }
    public static void Enter() => IsActive = true;
    public static void Exit() => IsActive = false;
    public static void Toggle() => IsActive = !IsActive;
}
#endif
