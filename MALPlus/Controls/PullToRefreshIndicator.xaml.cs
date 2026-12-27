using System;
using System.Threading.Tasks;
using MALPlus.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;

namespace MALPlus.Controls;

/// <summary>
///     Implemented by any page that wants the unified MAL+ pull-to-refresh gesture and indicator.
///     Add a &lt;controls:PullToRefreshIndicator ZIndex="260" /&gt; to the page's root Grid,
///     implement this interface, and call Attach(...) once in the constructor.
/// </summary>
public interface IPullToRefreshHost
{
    PullToRefreshIndicator PullRefreshHost { get; }
}

/// <summary>
///     Unified theme-aware pull-to-refresh indicator shared across pages (AnimeDetailsPage,
///     DiscoverHomePage, and any future page). Paired with PullToRefreshObserver on Android so
///     the gesture works reliably over full-bleed heroes, scaled hosts, and complex scroll trees
///     and only triggers on release past the threshold.
/// </summary>
public partial class PullToRefreshIndicator : ContentView
{
    public const double DefaultThresholdDp = 105.0;
    public const double DefaultMaxVisualTravelDp = 74.0;
    public const double DefaultHoldTravelDp = 50.0;

    private Func<double> _topInsetProvider;
    private Func<double> _maxStartYProvider;
    private Func<bool> _canStartProvider;
    private Func<bool> _isAtTopProvider;
    private Func<Task> _refreshAction;

    private bool _isRefreshing;
    private bool _armedHapticSent;

    public double ThresholdDp { get; set; } = DefaultThresholdDp;
    public double MaxVisualTravelDp { get; set; } = DefaultMaxVisualTravelDp;
    public double HoldTravelDp { get; set; } = DefaultHoldTravelDp;
    public bool IsRefreshing => _isRefreshing;

    public PullToRefreshIndicator()
    {
        InitializeComponent();
    }

    public void Attach(
        ScrollView scrollView,
        Func<Task> refreshAsync,
        Func<double> topInsetProvider = null,
        Func<double> maxStartYProvider = null,
        Func<bool> canStartProvider = null)
    {
        Attach(
            isAtTopProvider: () => IsViewAtTop(scrollView),
            refreshAsync: refreshAsync,
            topInsetProvider: topInsetProvider,
            maxStartYProvider: maxStartYProvider,
            canStartProvider: canStartProvider);
    }

    public void Attach(
        Func<bool> isAtTopProvider,
        Func<Task> refreshAsync,
        Func<double> topInsetProvider = null,
        Func<double> maxStartYProvider = null,
        Func<bool> canStartProvider = null)
    {
        _isAtTopProvider = isAtTopProvider;
        _refreshAction = refreshAsync;
        _topInsetProvider = topInsetProvider;
        _maxStartYProvider = maxStartYProvider;
        _canStartProvider = canStartProvider;
    }

    public static bool IsViewAtTop(ScrollView scrollView)
    {
        if (scrollView == null || scrollView.ScrollY > 1)
            return false;
#if ANDROID
        if (scrollView.Handler?.PlatformView is Android.Views.View nativeScroll &&
            nativeScroll.CanScrollVertically(-1))
            return false;
#endif
        return true;
    }

    public bool CanStart(double downYDp)
    {
        if (_refreshAction == null || _isRefreshing)
            return false;
        if (_canStartProvider != null && !_canStartProvider())
            return false;
        if (!IsAtTop())
            return false;
        if (_maxStartYProvider != null)
        {
            var maxY = _maxStartYProvider();
            if (downYDp < 0 || downYDp > maxY)
                return false;
        }
        return true;
    }

    public bool IsAtTop() => _isAtTopProvider?.Invoke() ?? false;

    private double ResolveTopInsetDp()
    {
        try { return Math.Max(0, _topInsetProvider?.Invoke() ?? 0); }
        catch { return 0; }
    }

    public void UpdatePull(double rawPullDp)
    {
        if (IndicatorBorder == null)
            return;

        if (rawPullDp <= 2)
        {
            _armedHapticSent = false;
            if (IndicatorBorder.IsVisible)
            {
                IndicatorBorder.IsVisible = false;
                IndicatorBorder.Opacity = 0;
            }
            return;
        }

        var topInsetDp = ResolveTopInsetDp();
        var threshold = Math.Max(40, ThresholdDp);
        var progress = Math.Clamp(rawPullDp / threshold, 0.0, 1.0);
        var armed = progress >= 1.0;

        if (armed && !_armedHapticSent)
        {
            _armedHapticSent = true;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
        }
        else if (!armed)
        {
            _armedHapticSent = false;
        }

        var dampedTravel = Math.Min(rawPullDp * 0.58, MaxVisualTravelDp);
        if (rawPullDp > threshold)
        {
            var extra = (rawPullDp - threshold) * 0.16;
            dampedTravel = Math.Min(threshold * 0.58 + extra, MaxVisualTravelDp + 16);
        }

        IndicatorBorder.CancelAnimations();
        if (!IndicatorBorder.IsVisible)
            IndicatorBorder.IsVisible = true;
        if (IconLabel != null && !IconLabel.IsVisible)
            IconLabel.IsVisible = true;
        if (Spinner != null && Spinner.IsVisible)
        {
            Spinner.IsRunning = false;
            Spinner.IsVisible = false;
        }

        IndicatorBorder.TranslationY = topInsetDp + 8 + dampedTravel;
        IndicatorBorder.Opacity = Math.Clamp(progress * 1.35, 0.0, 1.0);
        var scale = 0.65 + 0.35 * progress;
        IndicatorBorder.ScaleX = scale;
        IndicatorBorder.ScaleY = scale;
        IndicatorBorder.Stroke = armed
            ? ThemeService.CurrentAccent
            : ThemeService.CurrentBorder;

        if (IconLabel != null)
            IconLabel.Rotation = rawPullDp * 3.0;
    }

    public void CancelPull()
    {
        _armedHapticSent = false;
        if (IndicatorBorder == null || _isRefreshing)
            return;
        _ = HideAsync();
    }

    public async void EndPull(double rawPullDp)
    {
        _armedHapticSent = false;
        if (_isRefreshing || _refreshAction == null)
            return;

        if (rawPullDp < Math.Max(40, ThresholdDp))
        {
            await HideAsync();
            return;
        }

        await TriggerRefreshAsync();
    }

    public async Task TriggerRefreshAsync()
    {
        if (_isRefreshing || _refreshAction == null)
            return;

        _isRefreshing = true;
        try
        {
            if (IndicatorBorder != null)
            {
                var topInsetDp = ResolveTopInsetDp();
                IndicatorBorder.IsVisible = true;
                IndicatorBorder.Opacity = 1;
                IndicatorBorder.ScaleX = 1;
                IndicatorBorder.ScaleY = 1;
                IndicatorBorder.Stroke = ThemeService.CurrentAccent;
                await IndicatorBorder.TranslateToAsync(0, topInsetDp + 8 + HoldTravelDp, 140, Easing.CubicOut);
            }

            if (IconLabel != null)
                IconLabel.IsVisible = false;
            if (Spinner != null)
            {
                Spinner.IsVisible = true;
                Spinner.IsRunning = true;
            }

            await _refreshAction();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PullToRefresh", "MALPLUS pull-to-refresh failed: " + ex.Message);
        }
        finally
        {
            _isRefreshing = false;
            await HideAsync();
        }
    }

    private async Task HideAsync()
    {
        try
        {
            if (IndicatorBorder == null)
                return;

            var topInsetDp = ResolveTopInsetDp();
            await Task.WhenAll(
                IndicatorBorder.FadeToAsync(0, 160, Easing.CubicIn),
                IndicatorBorder.TranslateToAsync(0, topInsetDp, 160, Easing.CubicIn));

            IndicatorBorder.IsVisible = false;
            IndicatorBorder.ScaleX = 1;
            IndicatorBorder.ScaleY = 1;
            if (Spinner != null)
            {
                Spinner.IsRunning = false;
                Spinner.IsVisible = false;
            }
            if (IconLabel != null)
            {
                IconLabel.Rotation = 0;
                IconLabel.IsVisible = true;
            }
        }
        catch { }
    }
}
