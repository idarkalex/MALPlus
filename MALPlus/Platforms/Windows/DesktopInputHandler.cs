#if WINDOWS
using System;
using System.Collections.Generic;
using MALPlus.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace MALPlus.Platforms.Windows;

/// <summary>
///     Global Windows Desktop input handler providing:
///     - Keyboard scrolling (Up, Down, PageUp, PageDown, Home, End, Space) and tab switching (Left, Right)
///       exclusively targeting the active right-hand page (never the left navigation sidebar).
///     - Mouse Back button (XButton1) and keyboard Back navigation (Alt+Left, BrowserBack, Backspace outside text fields, Escape for overlays/back).
/// </summary>
public static class DesktopInputHandler
{
    private static UIElement _hookedRoot;
    private static Shell _hookedShell;
    private static long _lastBackTick;
    private static readonly PointerEventHandler PointerHandler = OnRootPointerPressed;
    private static readonly KeyEventHandler PreviewKeyHandler = OnRootPreviewKeyDown;

    public static void Attach(Microsoft.Maui.Controls.Window mauiWindow)
    {
        if (mauiWindow == null)
            return;

        if (Shell.Current != null && !ReferenceEquals(_hookedShell, Shell.Current))
        {
            if (_hookedShell != null)
                _hookedShell.Navigated -= OnShellNavigated;
            _hookedShell = Shell.Current;
            _hookedShell.Navigated += OnShellNavigated;
        }

        if (mauiWindow.Handler?.PlatformView is Microsoft.UI.Xaml.Window win)
        {
            AttachToNativeWindow(win);
        }
        else
        {
            mauiWindow.HandlerChanged += OnMauiWindowHandlerChanged;
        }
    }

    private static void OnMauiWindowHandlerChanged(object sender, EventArgs e)
    {
        if (sender is Microsoft.Maui.Controls.Window mw && mw.Handler?.PlatformView is Microsoft.UI.Xaml.Window win)
        {
            mw.HandlerChanged -= OnMauiWindowHandlerChanged;
            AttachToNativeWindow(win);
        }
    }

    private static void AttachToNativeWindow(Microsoft.UI.Xaml.Window win)
    {
        if (win?.Content is not UIElement root || ReferenceEquals(_hookedRoot, root))
            return;

        if (_hookedRoot != null)
        {
            try
            {
                _hookedRoot.RemoveHandler(UIElement.PointerPressedEvent, PointerHandler);
                _hookedRoot.RemoveHandler(UIElement.PreviewKeyDownEvent, PreviewKeyHandler);
            }
            catch { }
        }

        _hookedRoot = root;
        root.AddHandler(UIElement.PointerPressedEvent, PointerHandler, handledEventsToo: true);
        root.AddHandler(UIElement.PreviewKeyDownEvent, PreviewKeyHandler, handledEventsToo: true);
    }

    private static void OnShellNavigated(object sender, ShellNavigatedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                if (_hookedRoot?.XamlRoot == null)
                    return;
                var focused = FocusManager.GetFocusedElement(_hookedRoot.XamlRoot) as DependencyObject;
                if (focused == null || IsInsideSidebar(focused))
                    MoveFocusToRightPage();
            }
            catch { }
        });
    }

    private static void OnRootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            var props = e.GetCurrentPoint(null)?.Properties;
            if (props != null && props.IsXButton1Pressed)
            {
                if (TriggerBack(isEscape: false))
                    e.Handled = true;
            }
        }
        catch { }
    }

    private static void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            if (sender is not UIElement root)
                return;

            var key = e.Key;
            var altDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
                .HasFlag(CoreVirtualKeyStates.Down);
            var ctrlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(CoreVirtualKeyStates.Down);

            var focused = root.XamlRoot != null ? FocusManager.GetFocusedElement(root.XamlRoot) as DependencyObject : null;
            var inSidebar = IsInsideSidebar(focused);
            if (inSidebar && (key == VirtualKey.PageUp || key == VirtualKey.PageDown ||
                              key == VirtualKey.Home || key == VirtualKey.End))
                MoveFocusToRightPage();

            var inTextInput = !inSidebar && IsTextInputFocused(focused);
            var inWebView = !inSidebar && IsWebViewFocused(focused);

            if (key == VirtualKey.GoBack || (altDown && key == VirtualKey.Left))
            {
                if (TriggerBack(isEscape: false))
                    e.Handled = true;
                return;
            }

            if (key == VirtualKey.Escape)
            {
                if (TriggerBack(isEscape: true))
                    e.Handled = true;
                return;
            }

            if (key == VirtualKey.Back && !inTextInput && !inWebView)
            {
                if (TriggerBack(isEscape: false))
                    e.Handled = true;
                return;
            }

            // Poster zoom on library pages: Ctrl+Plus/Minus steps the persisted
            // grid zoom, Ctrl+0 resets it (Ctrl+wheel is handled by the grid
            // itself). VirtualKey.Add/Subtract are the numpad keys; the main
            // keyboard +/- arrive as the OEM codes 0xBB/0xBD, so match raw too.
            // The zoom relayout rebuilds the grid rows; if focus was on one of
            // them it gets stranded on a detached element and every following
            // key event stops reaching this handler, so put focus back on the
            // grid's platform view once the relayout has run.
            var zoomPage = Shell.Current?.CurrentPage;
            if (ctrlDown && !inTextInput && !inWebView &&
                (zoomPage is Views.AnimeListPage or Views.DiscoverHomePage or Views.SearchPage or Views.CalendarPage))
            {
                int vk = (int)key;
                string zoomAction = null;
                if (key == VirtualKey.Add || vk == 0xBB)
                {
                    MALPlus.Controls.AnimePosterGrid.AdjustPosterZoom(1.15);
                    zoomAction = "in";
                }
                else if (key == VirtualKey.Subtract || vk == 0xBD)
                {
                    MALPlus.Controls.AnimePosterGrid.AdjustPosterZoom(1d / 1.15d);
                    zoomAction = "out";
                }
                else if (vk == 0x30 || vk == 0x60)
                {
                    MALPlus.Controls.AnimePosterGrid.ResetPosterZoom();
                    zoomAction = "reset";
                }

                if (zoomAction != null)
                {
                    AppLog.Info("PosterGrid",
                        $"ctrl-key zoom {zoomAction} vk=0x{vk:X} focus={focused?.GetType().Name} " +
                        $"zoom={MALPlus.XShared.Utils.Settings.PosterGridZoom:0.00}");
                    e.Handled = true;
                    if (zoomPage is Views.AnimeListPage listPage)
                    {
                        root.DispatcherQueue?.TryEnqueue(
                            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                            () => listPage.RefocusPosterGrid());
                    }
                    return;
                }
            }

            if (inTextInput || inWebView || ctrlDown || altDown)
                return;

            if (key is VirtualKey.Left or VirtualKey.Right)
            {
                if (Shell.Current?.CurrentPage is Views.DiscoverHomePage discoverHome &&
                    discoverHome.TryScrollFocusedOrVisibleRail(key == VirtualKey.Right ? 1 : -1))
                {
                    e.Handled = true;
                }
                else if (Shell.Current?.CurrentPage is Controls.ITabSwipeHost swipeHost &&
                    swipeHost.TrySwipe(key == VirtualKey.Right ? 1 : -1))
                {
                    e.Handled = true;
                }
                else if (inSidebar)
                {
                    e.Handled = true;
                }
                return;
            }

            if (key is VirtualKey.Down or VirtualKey.Up or VirtualKey.PageDown or VirtualKey.PageUp
                or VirtualKey.Home or VirtualKey.End or VirtualKey.Space)
            {
                if (TryScrollActivePage(key, inSidebar ? null : focused))
                {
                    e.Handled = true;
                }
                else if (inSidebar)
                {
                    e.Handled = true;
                }
            }
        }
        catch { }
    }

    private static bool IsInsideSidebar(DependencyObject node)
    {
        if (node == null)
            return false;
        var sidebarRoot = (Shell.Current as AppShell)?.DesktopSidebar?.Handler?.PlatformView as DependencyObject;
        if (sidebarRoot == null)
            return false;

        for (var cur = node; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (ReferenceEquals(cur, sidebarRoot))
                return true;
        }
        return false;
    }

    private static void MoveFocusToRightPage()
    {
        try
        {
            if (Shell.Current?.CurrentPage?.Handler?.PlatformView is not DependencyObject pageRoot)
                return;

            var focusTarget = FindFocusableTarget(pageRoot);
            if (focusTarget is Control ctrl)
            {
                ctrl.Focus(FocusState.Programmatic);
            }
            else if (pageRoot is UIElement el)
            {
                el.StartBringIntoView();
            }
        }
        catch { }
    }

    private static DependencyObject FindFocusableTarget(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur is UIElement el && el.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
                continue;

            if (cur is ScrollViewer sv && sv.ActualWidth > 40 && sv.ActualHeight > 40)
            {
                sv.IsTabStop = true;
                return sv;
            }

            if (cur is Control c && c.IsEnabled && c.IsTabStop && c is not TextBox and not PasswordBox)
                return c;

            var count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(cur, i));
        }

        return null;
    }

    private static bool IsTextInputFocused(DependencyObject focused)
    {
        for (var cur = focused; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or ComboBox or Microsoft.UI.Xaml.Controls.Slider)
                return true;
        }
        return false;
    }

    private static bool IsWebViewFocused(DependencyObject focused)
    {
        for (var cur = focused; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is Microsoft.UI.Xaml.Controls.WebView2)
                return true;
        }
        return false;
    }

    private static bool TriggerBack(bool isEscape)
    {
        var now = Environment.TickCount64;
        if (now - _lastBackTick < 180)
            return true;
        _lastBackTick = now;

        try
        {
            if (VideoWebViewHelper.BackHandler?.Invoke() == true)
                return true;
        }
        catch { }

        var page = Shell.Current?.CurrentPage;
        if (page is Views.Desktop.DesktopAnimeDetailsPage details && details.TryCloseTopOverlay())
            return true;

        if (page is Views.AnimeListPage lp && lp.CloseTrailerOverlayIfOpen())
            return true;

        if (page is Views.AnimeListPage listPage && listPage.CloseQuickInspectorIfOpen())
            return true;

        if (page != null)
        {
            try
            {
                if (page.SendBackButtonPressed())
                    return true;
            }
            catch { }
        }

        if ((Shell.Current?.Navigation?.NavigationStack?.Count ?? 0) > 1)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await Shell.Current.GoToAsync(".."); } catch { }
            });
            return true;
        }

        return false;
    }

    private static bool TryScrollActivePage(VirtualKey key, DependencyObject focused)
    {
        var page = Shell.Current?.CurrentPage;
        if (page?.Handler?.PlatformView is not DependencyObject pageRoot)
            return false;

        // If focus is inside a specific scrollable container within the active page (e.g. QuickInspector), scroll it.
        var target = FindScrollableAncestor(focused, pageRoot) ?? FindLargestVisibleScrollViewer(pageRoot);
        if (target == null)
            return false;

        var current = target.VerticalOffset;
        var viewport = target.ViewportHeight > 0 ? target.ViewportHeight : 480d;
        var step = 120d;
        var pageStep = Math.Max(180d, viewport * 0.85d);

        double next = key switch
        {
            VirtualKey.Down => Math.Min(target.ScrollableHeight, current + step),
            VirtualKey.Up => Math.Max(0, current - step),
            VirtualKey.PageDown or VirtualKey.Space => Math.Min(target.ScrollableHeight, current + pageStep),
            VirtualKey.PageUp => Math.Max(0, current - pageStep),
            VirtualKey.Home => 0,
            VirtualKey.End => target.ScrollableHeight,
            _ => current
        };

        if (Math.Abs(next - current) < 0.5 && key is not VirtualKey.Home and not VirtualKey.End)
            return false;

        return target.ChangeView(null, next, null, disableAnimation: false);
    }

    private static ScrollViewer FindScrollableAncestor(DependencyObject node, DependencyObject stopAt)
    {
        for (var cur = node; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is ScrollViewer sv && sv.ScrollableHeight > 0.5 && IsChainVisible(sv, stopAt))
                return sv;
            if (ReferenceEquals(cur, stopAt))
                break;
        }
        return null;
    }

    private static ScrollViewer FindLargestVisibleScrollViewer(DependencyObject root)
    {
        ScrollViewer best = null;
        double bestArea = 0;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur is UIElement el && (el.Visibility != Microsoft.UI.Xaml.Visibility.Visible || el.Opacity <= 0.01))
                continue;

            if (cur is ScrollViewer sv && sv.ScrollableHeight > 0.5 && sv.ActualWidth > 40 && sv.ActualHeight > 40)
            {
                var area = sv.ActualWidth * sv.ActualHeight;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = sv;
                }
            }

            var count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(cur, i));
        }

        return best;
    }

    private static bool IsChainVisible(DependencyObject node, DependencyObject stopAt)
    {
        for (var cur = node; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is UIElement el && el.Visibility != Microsoft.UI.Xaml.Visibility.Visible)
                return false;
            if (ReferenceEquals(cur, stopAt))
                return true;
        }
        return false;
    }
}
#endif
