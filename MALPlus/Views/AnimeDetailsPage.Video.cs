using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    private WebView VideoWebView => _videoWebView ??= EnsureVideoWebView();

    private WebView EnsureVideoWebView()
    {
        if (_videoWebView != null)
            return _videoWebView;

            _videoWebView = VideoWebViewHelper.CreatePlayerWebView();
            // Spans rows 0 and 1, so it covers the WHOLE overlay instead of only the area below
            // the button row. Row 0 is left empty precisely so the buttons can float over the
            // video; sizing the video to row 1 left a dead band across the top of the picture.
            Grid.SetRow(_videoWebView, 0);
            Grid.SetRowSpan(_videoWebView, 2);
            _videoWebView.ZIndex = 1;
            VideoOverlay.Add(_videoWebView);
#if ANDROID
        _videoWebView.HandlerChanged += OnVideoWebViewHandlerChanged;
        // Adding the view can make MAUI attach the handler immediately, and HandlerChanged does not
        // fire again for a handler that is already there. Configuring only from that event is why the
        // chrome client was sometimes never installed and the player reported nothing: no logging, no
        // error reporting, and a refused file looked like a broken screen. The handler is therefore
        // configured here as well, which is harmless when the event still arrives and the only thing
        // that works when it does not.
        try
        {
            VideoWebViewHelper.ConfigurePlatformView(
                _videoWebView.Handler?.PlatformView as global::Android.Views.View);
        }
        catch
        {
        }
#endif
        return _videoWebView;
    }

    /// <summary>
    ///     Opens the shared overlay. Direct WebM and YouTube both play in the WebView: Chromium
    ///     handles VP9, range requests and seeking natively, and a watch/embed page is HTML with
    ///     an iframe that only a WebView can load.
    /// </summary>
    private void ShowVideoOverlay(string url) => _player.Play(url);


    private void OnDirectControllerVisibilityChanged(object sender, bool visible)
    {
        if (OverlayControls == null)
            return;
        OverlayControls.InputTransparent = !visible;
        OverlayControls.Opacity = visible ? 1 : 0;
    }

    private void StopDirectMedia() => _player.Stop();

    private void ShowVideoLoading() => _player.ShowLoading();

    private void HideVideoLoading() => _player.Stop();

    private async void OnRandomFiltersTapped(object sender, TappedEventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try
        {
            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            await RandomDiscoveryService.EditFilterAsync(isManga);
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS RandomFilters failed: " + ex.Message);
        }
        finally
        {
            _randomBusy = false;
        }
    }

    private async void OnRandomRerollTapped(object sender, TappedEventArgs e)
    {
        if (_randomBusy)
            return;
        _randomBusy = true;
        try
        {
            var isManga = string.Equals(InitialIsManga, "true", StringComparison.OrdinalIgnoreCase);
            if (Vm != null)
                Vm.LoadingGlobal = true;

            var item = await RandomDiscoveryService.PickRandomAsync(isManga, excludeId: _initializedId);
            if (item == null)
            {
                if (Vm != null)
                    Vm.LoadingGlobal = false;
                await OptionsSheetHost.ConfirmAsync("", "Nothing matched those filters.", "OK");
                return;
            }

            AnimeTitle = item.Title ?? string.Empty;
            InitialTabIndex = 0;
            _lastTabIndex = 0;
            _pendingRandomId = item.Id;
            MalId = item.Id.ToString();
        }
        catch (Exception ex)
        {
            if (Vm != null)
                Vm.LoadingGlobal = false;
            AppLog.Warn("AnimeDetails", "MALPLUS RandomReroll failed: " + ex.Message);
        }
        finally
        {
            _randomBusy = false;
        }
    }

    private async void OnDesktopBackClicked(object sender, EventArgs e)
    {
        try
        {
            if (Navigation?.NavigationStack?.Count > 1)
                await Navigation.PopAsync();
            else
                await Shell.Current.GoToAsync("..");
        }
        catch { }
    }

    private void CloseVideoOverlay(object sender, EventArgs e) => _player.Close();

    /// <summary>
    ///     Opens the list filtered by the genre or studio of the chip that was tapped.
    ///     <para>
    ///     It goes to the "animelist" route rather than the "///anime" section on purpose. A section
    ///     route pops back down to the section root, so Back had nothing to return to and closed the
    ///     app; a registered route is pushed, and Back lands on this entry again.
    ///     </para>
    ///     <para>
    ///     Themes such as "Ensemble Cast" have no genre id and therefore no list to open, which is
    ///     why they are not navigable and never reach this handler.
    ///     </para>
    /// </summary>
    private async void OnChipTapped(object sender, TappedEventArgs e)
    {
        try
        {
            if ((sender as Border)?.BindingContext is not DetailChipViewModel chip || !chip.IsNavigable)
                return;

            var mode = chip.Genre.HasValue
                ? (int)AnimeListWorkModes.AnimeByGenre
                : (int)AnimeListWorkModes.AnimeByStudio;
            var type = chip.Genre.HasValue
                ? chip.Genre.Value.ToString()
                : chip.Studio?.ToString() ?? string.Empty;

            await Shell.Current.GoToAsync(
                $"animelist?mode={mode}&type={Uri.EscapeDataString(type)}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("AnimeDetails", "MALPLUS OnChipTapped failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Back gesture / back button while the player is up closes it and cancels navigation, so
    ///     the swipe drops you back onto the details page instead of leaving the entry. Neither a
    ///     SwipeGestureRecognizer (the WebView child eats the drag) nor Page.BackButtonPressed
    ///     (not in MAUI 7) works: this is routed through MainActivity.OnBackPressed.
    /// </summary>
    private bool OnVideoBackPressed() => _player.HandleBack();
}
