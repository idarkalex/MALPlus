using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.BL;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeListPage
{
    private bool IsCurrentModeManga()
    {
        var wm = (AnimeListWorkModes)_lastMode;
        return wm == AnimeListWorkModes.Manga ||
               wm == AnimeListWorkModes.TopManga ||
               wm == AnimeListWorkModes.MangaAdapted;
    }

    internal void CloseQuickInspector()
    {
#if WINDOWS
        QuickInspector?.CollapseDrawer();
        if (QuickInspectorCol != null && QuickInspectorCol.Width.Value != 0)
            QuickInspectorCol.Width = new GridLength(0);
#endif
    }

    internal bool CloseQuickInspectorIfOpen()
    {
#if WINDOWS
        if (QuickInspector != null && QuickInspector.IsVisible)
        {
            CloseQuickInspector();
            return true;
        }
#endif
        return false;
    }

    bool ITabSwipeHost.TrySwipe(int direction)
    {
        if (direction == 0)
            return false;
        if (_lastMode != (int)AnimeListWorkModes.Anime && _lastMode != (int)AnimeListWorkModes.Manga)
            return false;
        if ((StatusDropdownOverlay?.IsVisible ?? false) || (PosterSheet?.IsVisible ?? false))
            return false;

        var order = new[] { 0, 1, 2, 3, 4, 5 };
        var pos = Array.IndexOf(order, _lastStatus);
        if (pos < 0)
            pos = 0;
        var next = pos + (direction > 0 ? 1 : -1);
        if (next < 0 || next >= order.Length)
            return false;

        OnStatusTabClicked(order[next]);
        return true;
    }

    private WebView _trailerWebView;
    private VideoOverlayController _player;

    private VideoOverlayController EnsureTrailerPlayer()
    {
        _player ??= new VideoOverlayController(
            () => _trailerWebView ??= CreateTrailerWebView(),
            TrailerOverlay, TrailerOverlayControls,
            onWebViewClosed: wv =>
            {
                TrailerOverlay.Remove(wv);
                wv.Handler?.DisconnectHandler();
                if (_trailerWebView == wv)
                    _trailerWebView = null;
            });
        return _player;
    }

    private WebView CreateTrailerWebView()
    {
        var webView = new WebView
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Black
        };
        Grid.SetRow(webView, 1);
#if WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(webView);
#endif
        TrailerOverlay.Add(webView);
        return webView;
    }

    private void ShowTrailerOverlay(string url)
    {
        if (TrailerOverlay == null || string.IsNullOrWhiteSpace(url))
            return;
        var player = EnsureTrailerPlayer();
        player.Attach();
        player.Play(url);
    }

    internal bool CloseTrailerOverlayIfOpen() =>
        _player != null && TrailerOverlay?.IsVisible == true && _player.HandleBack();

    private void CloseTrailerOverlay() => _player?.Stop();

    private void OnCloseTrailerOverlayTapped(object sender, TappedEventArgs e) => _player?.Close();

    private void WireDesktopInspector()
    {
        if (QuickInspector == null)
            return;

        QuickInspector.OpenDetailsRequested += async (_, vm) => await NavigateToDetailsAsync(vm);
        QuickInspector.ShareRequested += (_, vm) =>
        {
            var rows = BuildPosterShareRows(PosterSheet, vm, IsCurrentModeManga());
            PosterSheet.OpenCompact(rows);
        };
        QuickInspector.MoreOptionsRequested += (_, vm) => OnGridItemLongPressed(this, vm);
        QuickInspector.TrailerRequested += (_, url) => ShowTrailerOverlay(url);
        QuickInspector.ClosedRequested += (_, _) => CloseQuickInspector();
    }

    private bool? _desktopPillsBuiltForManga;
    private int _desktopPillsBuiltForStatus = int.MinValue;
    private long _desktopPillsBuiltForRevision = -1;

    private void RebuildDesktopStatusPills(bool manga)
    {
        if (DesktopStatusPills == null)
            return;

        // UpdateContextBars runs on every appearance; rebuilding six pills (with gesture
        // recognizers and resource lookups) only to draw the same state costs a visible
        // chunk of every Windows tab switch.
        if (_desktopPillsBuiltForManga == manga
            && _desktopPillsBuiltForStatus == _lastStatus
            && _desktopPillsBuiltForRevision == SettingsViewModelBase.SettingsRevision)
            return;
        _desktopPillsBuiltForManga = manga;
        _desktopPillsBuiltForStatus = _lastStatus;
        _desktopPillsBuiltForRevision = SettingsViewModelBase.SettingsRevision;

        DesktopStatusPills.Children.Clear();
        // Put the active watching/reading flow first, then Completed, On Hold, Dropped, Planned, All.
        var order = new[] { 0, 1, 2, 3, 4, 5 };
        var tabs = manga ? MangaStatusTabs : AnimeStatusTabs;
        foreach (var statusIndex in order)
        {
            var tab = tabs.FirstOrDefault(t => t.StatusSelectorIndex == statusIndex);
            var label = string.IsNullOrEmpty(tab.Label) ? "Watching" : tab.Label;
            var active = _lastStatus == statusIndex;
            var captured = statusIndex;

            var pill = new Border
            {
                StrokeThickness = active ? 0 : 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(8) },
                Padding = new Thickness(11, 0),
                HeightRequest = 30,
                VerticalOptions = LayoutOptions.Center,
                Content = new Label
                {
                    Text = label,
                    FontFamily = "InterSemiBold",
                    FontSize = 12,
                    TextColor = active
                        ? Colors.White
                        : (Application.Current?.Resources["TabChipInactiveText"] as Color ?? Color.FromArgb("#8FA8C0")),
                    VerticalOptions = LayoutOptions.Center
                }
            };
            pill.SetDynamicResource(Border.BackgroundColorProperty, active ? "EmAccent" : "TabChipInactiveBg");
            pill.SetDynamicResource(Border.StrokeProperty, "EmBorderBrush");
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => OnStatusTabClicked(captured);
            pill.GestureRecognizers.Add(tap);
            DesktopStatusPills.Children.Add(pill);
        }
    }
}
