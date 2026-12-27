using System.ComponentModel;
using System.Runtime.CompilerServices;
using Android.App;
using Android.Views;
using MALPlus.Controls;
using MALPlus.Views;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace MALPlus;

/// <summary>
///     Unified Android pull-to-refresh touch observer for the entire app:
///     <list type="bullet">
///       <item>Pages implementing <see cref="IPullToRefreshHost" /> (e.g. AnimeDetailsPage, DiscoverHomePage)
///       use their own attached <see cref="PullToRefreshIndicator" /> directly.</item>
///       <item>Every other page using a standard MAUI <see cref="RefreshView" /> (Forums, Clubs,
///       Profile, Lists, Articles, Feeds, History, Friends, Messaging, Notifications, Videos, and
///       any future page) is automatically discovered and driven through a lazily attached
///       <see cref="PullToRefreshIndicator" /> overlay with zero per-page XAML changes.</item>
///     </list>
///     Pure managed static class (no JNI subclass).
/// </summary>
internal static class PullToRefreshObserver
{
    private const double StartSlopDp = 10;
    private const double VerticalToHorizontalRatio = 1.4;
    private const int AutoRefreshTimeoutMs = 15000;

    private static readonly ConditionalWeakTable<Grid, PullToRefreshIndicator> AutoIndicators = new();
    private static readonly Android.Graphics.Rect HitRect = new();
    private static readonly int[] RootLoc = new int[2];
    private static readonly int[] TargetLoc = new int[2];

    private static bool _tracking;
    private static bool _cancelled;
    private static bool _pulling;
    private static float _downX;
    private static float _downY;
    private static float _lastRawPullDp;
    private static float _density = 1;

    private static PullToRefreshIndicator _activeIndicator;
    private static Grid _activeAutoRoot;
    private static RefreshView _activeRefreshView;

    public static bool IsPulling => _pulling;

    public static void Cancel()
    {
        if (_pulling && _activeIndicator != null)
        {
            var indicator = _activeIndicator;
            MainThread.BeginInvokeOnMainThread(indicator.CancelPull);
        }
        Reset();
    }

    public static bool Observe(Activity activity, MotionEvent e)
    {
        if (e == null)
            return false;

        try
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    Begin(activity, e);
                    return false;
                case MotionEventActions.Move:
                    Track(e);
                    return _pulling;
                case MotionEventActions.Up:
                {
                    var wasPulling = _pulling;
                    var indicator = _activeIndicator;
                    var rawPullDp = _lastRawPullDp;
                    Reset();
                    if (wasPulling && indicator != null)
                        MainThread.BeginInvokeOnMainThread(() => indicator.EndPull(rawPullDp));
                    return wasPulling;
                }
                case MotionEventActions.PointerDown:
                case MotionEventActions.Cancel:
                {
                    var wasPulling = _pulling;
                    var indicator = _activeIndicator;
                    Reset();
                    if (wasPulling && indicator != null)
                        MainThread.BeginInvokeOnMainThread(indicator.CancelPull);
                    return wasPulling;
                }
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("MALPlusRefresh", "observe failed: " + ex.GetType().Name);
            Reset();
        }

        return false;
    }

    private static void Begin(Activity activity, MotionEvent e)
    {
        Reset();

        if (e.PointerCount > 1)
            return;

        var shell = Shell.Current;
        if (shell == null || (shell.Navigation?.ModalStack?.Count ?? 0) > 0)
            return;

        var current = shell.CurrentPage;
        ContentPage activePage = current is MainTabsPage tabs
            ? tabs.ActivePage as ContentPage
            : current as ContentPage;
        if (activePage == null)
            return;

        _density = Math.Max(0.1f, activity?.Resources?.DisplayMetrics?.Density ?? 1f);
        _downX = e.GetX();
        _downY = e.GetY();

        // 1. Explicit IPullToRefreshHost pages (AnimeDetailsPage, DiscoverHomePage, etc.)
        if (activePage is IPullToRefreshHost host && host.PullRefreshHost != null)
        {
            if (!host.PullRefreshHost.CanStart(_downY / _density))
                return;

            _activeIndicator = host.PullRefreshHost;
            _tracking = true;
            return;
        }

        // 2. Auto-discover any visible, enabled RefreshView on the active page (including
        //    MainTabsPage-hosted AnimeListPage whose content is moved into HostedContent).
        var decor = activity?.Window?.DecorView;
        if (decor != null && IsInsideEditText(decor, _downX, _downY))
            return;

        var rootContent = activePage is AnimeListPage listPage && listPage.HostedContent != null
            ? listPage.HostedContent
            : activePage.Content;
        if (rootContent == null)
            return;

        var rootGrid = FindRootGrid(rootContent);
        if (rootGrid == null)
            return;

        if (HasOpenOverlay(rootContent))
            return;

        var refreshView = FindRefreshViewAt(rootContent, _downX, _downY);
        if (refreshView == null || !refreshView.IsRefreshEnabled || refreshView.IsRefreshing)
            return;

        if (AutoIndicators.TryGetValue(rootGrid, out var existing) && existing.IsRefreshing)
            return;

        if (!IsRefreshViewAtTop(refreshView, _downX, _downY))
            return;

        _activeAutoRoot = rootGrid;
        _activeRefreshView = refreshView;
        _tracking = true;
    }

    private static void Track(MotionEvent e)
    {
        if (!_tracking || _cancelled)
            return;
        if (_activeIndicator == null && (_activeAutoRoot == null || _activeRefreshView == null))
            return;

        if (e.PointerCount > 1)
        {
            var indicator = _activeIndicator;
            Reset();
            if (indicator != null)
                MainThread.BeginInvokeOnMainThread(indicator.CancelPull);
            return;
        }

        var dxPx = e.GetX() - _downX;
        var dyPx = e.GetY() - _downY;

        if (!_pulling)
        {
            var slopPx = (float)(StartSlopDp * _density);
            if (dyPx < -slopPx)
            {
                _cancelled = true;
                return;
            }
            if (Math.Abs(dxPx) > slopPx && Math.Abs(dxPx) > Math.Abs(dyPx))
            {
                _cancelled = true;
                return;
            }
            if (dyPx < slopPx || dyPx < Math.Abs(dxPx) * VerticalToHorizontalRatio)
                return;

            if (_activeIndicator != null)
            {
                if (!_activeIndicator.IsAtTop())
                {
                    _cancelled = true;
                    return;
                }
            }
            else
            {
                if (!IsRefreshViewAtTop(_activeRefreshView, _downX, _downY))
                {
                    _cancelled = true;
                    return;
                }

                var indicator = EnsureAutoIndicator(_activeAutoRoot, _activeRefreshView);
                if (indicator == null)
                {
                    _cancelled = true;
                    return;
                }
                _activeIndicator = indicator;
            }

            _pulling = true;
            HorizontalSwipeObserver.Cancel();
        }

        var rawPullDp = (float)Math.Max(0, dyPx / _density);
        _lastRawPullDp = rawPullDp;
        var target = _activeIndicator;
        MainThread.BeginInvokeOnMainThread(() => target?.UpdatePull(rawPullDp));
    }

    private static PullToRefreshIndicator EnsureAutoIndicator(Grid rootGrid, RefreshView refreshView)
    {
        if (rootGrid == null || refreshView == null)
            return null;

        if (!AutoIndicators.TryGetValue(rootGrid, out var indicator))
        {
            indicator = new PullToRefreshIndicator
            {
                ZIndex = 260,
                MaxVisualTravelDp = 44.0,
                HoldTravelDp = 14.0
            };
            Grid.SetRow(indicator, 0);
            Grid.SetColumn(indicator, 0);
            Grid.SetRowSpan(indicator, Math.Max(1, rootGrid.RowDefinitions.Count));
            Grid.SetColumnSpan(indicator, Math.Max(1, rootGrid.ColumnDefinitions.Count));
            rootGrid.Children.Add(indicator);
            AutoIndicators.Add(rootGrid, indicator);
        }

        var density = _density;
        indicator.Attach(
            isAtTopProvider: () => IsRefreshViewAtTop(refreshView, _downX, _downY),
            refreshAsync: () => RunRefreshViewAsync(refreshView),
            topInsetProvider: () => ComputeRelativeTopDp(rootGrid, refreshView, density),
            canStartProvider: () => refreshView.IsVisible && refreshView.IsEnabled && refreshView.IsRefreshEnabled);

        return indicator;
    }

    private static double ComputeRelativeTopDp(Grid rootGrid, RefreshView refreshView, float density)
    {
        try
        {
            if (rootGrid?.Handler?.PlatformView is not Android.Views.View rootNative ||
                refreshView?.Handler?.PlatformView is not Android.Views.View rvNative)
                return 0;

            rootNative.GetLocationInWindow(RootLoc);
            rvNative.GetLocationInWindow(TargetLoc);
            var deltaPx = TargetLoc[1] - (RootLoc[1] + rootNative.PaddingTop);
            return Math.Max(0, deltaPx / Math.Max(0.1f, density));
        }
        catch
        {
            return 0;
        }
    }

    private static readonly HashSet<string> KnownLoadingProperties = new(StringComparer.Ordinal)
    {
        "Loading",
        "LoadingTopics",
        "LoadingTopic",
        "LoadingVisibility",
        "LoadingPending",
        "Refreshing"
    };

    private static bool IsVmLoading(object vm)
    {
        if (vm == null)
            return false;
        var type = vm.GetType();
        foreach (var name in KnownLoadingProperties)
        {
            var prop = type.GetProperty(name);
            if (prop != null && prop.PropertyType == typeof(bool) && prop.GetValue(vm) is true)
                return true;
        }
        return false;
    }

    private static async Task RunRefreshViewAsync(RefreshView refreshView)
    {
        if (refreshView == null)
            return;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = refreshView.BindingContext;
        var npc = vm as INotifyPropertyChanged;
        var sawVmLoadingTrue = false;

        PropertyChangedEventHandler rvHandler = (_, args) =>
        {
            if (args.PropertyName == nameof(RefreshView.IsRefreshing) && !refreshView.IsRefreshing)
                tcs.TrySetResult(true);
        };

        PropertyChangedEventHandler vmHandler = (_, args) =>
        {
            if (args.PropertyName == null || !KnownLoadingProperties.Contains(args.PropertyName))
                return;
            try
            {
                var prop = vm?.GetType().GetProperty(args.PropertyName);
                if (prop != null && prop.PropertyType == typeof(bool))
                {
                    var val = prop.GetValue(vm) is true;
                    if (val)
                        sawVmLoadingTrue = true;
                    else
                        tcs.TrySetResult(true);
                }
            }
            catch { }
        };

        refreshView.PropertyChanged += rvHandler;
        if (npc != null)
            npc.PropertyChanged += vmHandler;

        try
        {
            // Setting IsRefreshing = true fires RefreshView.Refreshing and executes Command,
            // matching what MAUI's native RefreshViewHandler.OnSwipeRefresh does.
            refreshView.IsRefreshing = true;

            if (!refreshView.IsRefreshing)
                return;

            // Brief grace window: handles pages (like Clubs Search with an empty query) that
            // return without toggling a loading flag or clearing IsRefreshing.
            var grace = Task.WhenAny(tcs.Task, Task.Delay(350));
            await grace;
            if (tcs.Task.IsCompleted || !refreshView.IsRefreshing)
                return;

            if (!sawVmLoadingTrue && !IsVmLoading(vm))
                return;

            await Task.WhenAny(tcs.Task, Task.Delay(AutoRefreshTimeoutMs));
        }
        finally
        {
            refreshView.PropertyChanged -= rvHandler;
            if (npc != null)
                npc.PropertyChanged -= vmHandler;
            // Always unlock the RefreshView so subsequent pulls can fire, including pages that
            // forget to clear IsRefreshing or use a OneWay binding cleared by SetValue.
            if (refreshView.IsRefreshing)
                refreshView.IsRefreshing = false;
        }
    }

    private static bool HasOpenOverlay(IVisualTreeElement element)
    {
        if (element == null)
            return false;
        if (element is OptionsSheet { IsOpen: true } || element is ImageViewerOverlay { IsOpen: true })
            return true;
        if (element is VisualElement ve && !ve.IsVisible)
            return false;
        foreach (var child in element.GetVisualChildren())
        {
            if (HasOpenOverlay(child))
                return true;
        }
        return false;
    }

    private static Grid FindRootGrid(Microsoft.Maui.Controls.View rootContent)
    {
        if (rootContent is Grid g)
            return g;
        if (rootContent is IVisualTreeElement vte)
        {
            foreach (var child in vte.GetVisualChildren())
            {
                if (child is Grid childGrid)
                    return childGrid;
            }
        }
        return null;
    }

    private static RefreshView FindRefreshViewAt(IVisualTreeElement element, float screenX, float screenY)
    {
        if (element == null)
            return null;

        if (element is VisualElement ve)
        {
            if (!ve.IsVisible || !ve.IsEnabled || ve.Opacity <= 0)
                return null;
            if (ve.Handler?.PlatformView is Android.Views.View native)
            {
                if (!native.IsShown || !native.GetGlobalVisibleRect(HitRect) || !HitRect.Contains((int)screenX, (int)screenY))
                    return null;
            }
        }

        // Recurse children top-to-bottom (last child paints on top) so overlays / nested views win.
        var children = element.GetVisualChildren();
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var found = FindRefreshViewAt(children[i], screenX, screenY);
            if (found != null)
                return found;
        }

        return element as RefreshView;
    }

    private static bool IsRefreshViewAtTop(RefreshView refreshView, float screenX, float screenY)
    {
        if (refreshView?.Content?.Handler?.PlatformView is not Android.Views.View contentNative)
            return false;

        return !HasVerticallyScrollableChildThatCanScrollUp(contentNative, screenX, screenY);
    }

    private static bool HasVerticallyScrollableChildThatCanScrollUp(Android.Views.View view, float screenX, float screenY)
    {
        if (view == null || !view.IsShown)
            return false;

        if (!view.GetGlobalVisibleRect(HitRect) || !HitRect.Contains((int)screenX, (int)screenY))
            return false;

        if (view.CanScrollVertically(-1))
            return true;

        if (view is ViewGroup group)
        {
            for (int i = group.ChildCount - 1; i >= 0; i--)
            {
                if (HasVerticallyScrollableChildThatCanScrollUp(group.GetChildAt(i), screenX, screenY))
                    return true;
            }
        }

        return false;
    }

    private static bool IsInsideEditText(Android.Views.View view, float screenX, float screenY)
    {
        if (view == null || !view.IsShown)
            return false;

        if (!view.GetGlobalVisibleRect(HitRect) || !HitRect.Contains((int)screenX, (int)screenY))
            return false;

        if (view is Android.Widget.EditText)
            return true;

        if (view is ViewGroup group)
        {
            for (int i = group.ChildCount - 1; i >= 0; i--)
            {
                if (IsInsideEditText(group.GetChildAt(i), screenX, screenY))
                    return true;
            }
        }

        return false;
    }

    private static void Reset()
    {
        _tracking = false;
        _cancelled = false;
        _pulling = false;
        _lastRawPullDp = 0;
        _activeIndicator = null;
        _activeAutoRoot = null;
        _activeRefreshView = null;
    }
}
