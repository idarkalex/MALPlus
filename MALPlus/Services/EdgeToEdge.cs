#if ANDROID
using System.Collections.Generic;
using Android.App;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using Microsoft.Maui.ApplicationModel;
using AndroidX.Core.Graphics;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Controls;

namespace MALPlus.Services;

/// <summary>
///     Edge-to-edge helpers for the Android window.
/// </summary>
/// <remarks>
///     <para>
///     The app draws under the system bars and into the display cutout. That is what a video
///     overlay needs, and <c>windowLayoutInDisplayCutoutMode</c> in the manifest is only the
///     permission: something still has to tell the window to lay itself out behind the bars, or
///     every WindowInsets the app reads comes back as zero and the notch keeps a black band.
///     </para>
///     <para>
///     The cost is that ordinary pages now sit under the status bar, so they add their own top
///     inset through <see cref="ApplyTop" />. Without it every header is half hidden behind the
///     clock.
///     </para>
/// </remarks>
public static class WindowInsetsHelper
{
    private const int Api35 = 35;
    private static int _cachedTopInsetPx;

    public static event Action TopInsetChanged;

    public static void UpdateCachedTopInset(int topPx)
    {
        if (topPx > 0 && topPx != _cachedTopInsetPx)
        {
            _cachedTopInsetPx = topPx;
            TopInsetChanged?.Invoke();
        }
    }

    private static int GetResourceStatusBarHeightPx()
    {
        try
        {
            var res = global::Android.Content.Res.Resources.System;
            var resId = res?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
            if (resId > 0)
                return res.GetDimensionPixelSize(resId);
        }
        catch { }
        return 0;
    }

    /// <summary>
    ///     Lets the window extend behind the bars and into the cutout. Safe to call repeatedly.
    /// </summary>
    public static void Enable(Activity activity)
    {
        if (activity == null)
            return;
        var window = activity.Window;
        if (window == null)
            return;

        WindowCompat.SetDecorFitsSystemWindows(window, false);

        if ((int)Build.VERSION.SdkInt >= (int)BuildVersionCodes.P)
        {
            var attributes = window.Attributes;
            if (attributes != null)
            {
                attributes.LayoutInDisplayCutoutMode =
                    global::Android.Views.LayoutInDisplayCutoutMode.ShortEdges;
                window.Attributes = attributes;
            }
        }

        // Android 15+ actually clears the bars via the platform EdgeToEdge call.
        // The extension method lives in AndroidX.Core.SplashScreen or similar - skip for now
        // as the manifest + SetDecorFitsSystemWindows is enough for pre-15.
    }

    /// <summary>
    ///     The real inset of the status bar plus any display cutout, in pixels.
    /// </summary>
    public static (int Top, int Bottom, int Left, int Right) Insets()
    {
        try
        {
            var activity = Platform.CurrentActivity;
            var view = activity?.Window?.DecorView;
            var insets = view?.RootWindowInsets;
            if (insets == null)
            {
                var fallbackTop = _cachedTopInsetPx > 0 ? _cachedTopInsetPx : GetResourceStatusBarHeightPx();
                return (fallbackTop, 0, 0, 0);
            }

            var bars = insets.GetInsets(global::Android.Views.WindowInsets.Type.SystemBars());
            var cutout = insets.DisplayCutout;

            var top = Math.Max(bars.Top, cutout?.SafeInsetTop ?? 0);
            if (top > 0)
                _cachedTopInsetPx = top;
            else
                top = _cachedTopInsetPx > 0 ? _cachedTopInsetPx : GetResourceStatusBarHeightPx();
            var bottom = Math.Max(bars.Bottom, cutout?.SafeInsetBottom ?? 0);
            var left = Math.Max(bars.Left, cutout?.SafeInsetLeft ?? 0);
            var right = Math.Max(bars.Right, cutout?.SafeInsetRight ?? 0);
            return (top, bottom, left, right);
        }
        catch (Exception)
        {
            var fallbackTop = _cachedTopInsetPx > 0 ? _cachedTopInsetPx : GetResourceStatusBarHeightPx();
            return (fallbackTop, 0, 0, 0);
        }
    }

    /// <summary>
    ///     The top system-bar/cutout inset in dp, read synchronously. After the first
    ///     window-insets dispatch this is the real value (cached), so a page can apply
    ///     it in OnAppearing and be laid out correctly on its very first frame instead
    ///     of waiting for MAUI's safe-area pass, which lands a frame late after a
    ///     re-attach and shows as a jump up under the status bar.
    /// </summary>
    public static double TopInsetDp()
    {
        try
        {
            var density = global::Android.Content.Res.Resources.System.DisplayMetrics.Density;
            return density > 0 ? Insets().Top / density : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    ///     Places the two video overlay buttons clear of the notch and of the bars, in the given
    ///     orientation. Works with MAUI views (Border, Button, etc.) by getting their native
    ///     Android view from the handler.
    /// </summary>
    public static void ApplyTop(Microsoft.Maui.Controls.View left, Microsoft.Maui.Controls.View right, int baseMarginPx = 0)
    {
        if (left == null && right == null)
            return;
        try
        {
            var density = Math.Max(1d, DeviceDisplay.MainDisplayInfo.Density);
            var marginTopDp = baseMarginPx > 0 ? baseMarginPx : 24d;
            var marginSideDp = 12d;
            var (top, _, leftInset, rightInset) = Insets();
            var topDp = (top / density) + marginTopDp;
            var leftDp = (leftInset / density) + marginSideDp;
            var rightDp = (rightInset / density) + marginSideDp;

            if (left != null)
                left.Margin = new Thickness(leftDp, topDp, left.Margin.Right, left.Margin.Bottom);
            if (right != null)
                right.Margin = new Thickness(right.Margin.Left, topDp, rightDp, right.Margin.Bottom);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "edge insets failed: " + ex.GetType().Name);
        }
    }

    private static readonly List<
        (global::Android.Views.ViewGroup View, int Left, int Top, int Right, int Bottom, bool ClipToPadding)>
        _savedOverlayInsets = new List<
            (global::Android.Views.ViewGroup, int, int, int, int, bool)>();

    public static void ExtendViewUnderBars(global::Android.Views.View anchor)
    {
        if (anchor == null || _savedOverlayInsets.Count > 0)
            return;
        try
        {
            var parent = anchor.Parent;
            while (parent is global::Android.Views.ViewGroup group)
            {
                _savedOverlayInsets.Add((
                    group,
                    group.PaddingLeft,
                    group.PaddingTop,
                    group.PaddingRight,
                    group.PaddingBottom,
                    group.ClipToPadding));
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
            global::Android.Util.Log.Warn("MALPlus Video", "overlay insets extend failed: " + ex.GetType().Name);
        }
    }

    public static void RestoreViewUnderBars()
    {
        try
        {
            for (var i = _savedOverlayInsets.Count - 1; i >= 0; i--)
            {
                var saved = _savedOverlayInsets[i];
                saved.View.SetPadding(saved.Left, saved.Top, saved.Right, saved.Bottom);
                saved.View.SetClipToPadding(saved.ClipToPadding);
                saved.View.RequestLayout();
            }
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "overlay insets restore failed: " + ex.GetType().Name);
        }
        finally
        {
            _savedOverlayInsets.Clear();
        }
    }

    private static ViewGroup.MarginLayoutParams UpdateMargin(ViewGroup.LayoutParams lp, int marginLeftOrRight, int marginTop, bool isRight = false)
    {
        ViewGroup.MarginLayoutParams mlp = lp as ViewGroup.MarginLayoutParams ?? new ViewGroup.MarginLayoutParams(lp);
        if (isRight)
        {
            mlp.TopMargin = marginTop;
            mlp.RightMargin = marginLeftOrRight;
        }
        else
        {
            mlp.TopMargin = marginTop;
            mlp.LeftMargin = marginLeftOrRight;
        }
        return mlp;
    }
}
#else
namespace MALPlus.Services;

public static class WindowInsetsHelper
{
    public static event Action TopInsetChanged { add { } remove { } }
    public static void Enable(object activity) { }
    public static (int Top, int Bottom, int Left, int Right) Insets() => (0, 0, 0, 0);
    public static double TopInsetDp() => 0;
    public static void ApplyTop(Microsoft.Maui.Controls.View left, Microsoft.Maui.Controls.View right, int baseMarginPx = 0) { }
    public static void ExtendViewUnderBars(object anchor) { }
    public static void RestoreViewUnderBars() { }
}
#endif