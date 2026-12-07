using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using Microsoft.Maui.ApplicationModel;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class VideosPage : ContentPage
{
    private bool _initialized;
    private bool _overlayVisible;
    private VideoOverlayController _player;
    private PopularVideosViewModel Vm => (PopularVideosViewModel)BindingContext;

    public bool VideoOverlayVisibility
    {
        get => _overlayVisible;
        set { _overlayVisible = value; OnPropertyChanged(); }
    }

    public VideosPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.PopularVideos;
        _player = new VideoOverlayController(() => VideoWebView, VideoOverlay, OverlayControls,
            onClosed: () => { VideoOverlayVisibility = false; VideoListRoot.IsVisible = true; });
#if ANDROID
        VideoWebView.HandlerChanged += OnVideoWebViewHandlerChanged;
#elif WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(VideoWebView);
#endif
    }

#if ANDROID
    private void OnVideoWebViewHandlerChanged(object sender, EventArgs e)
    {
        try
        {
            var pv = VideoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (pv != null)
            {
                MALPlus.Services.VideoWebViewHelper.ConfigurePlatformView(pv);
                MALPlus.Services.VideoWebViewHelper.Resume(pv);
            }
        }
        catch { }
    }

#else
    private void ResumeVideoWebView() { }
    private static void SetSystemBars(bool video) { }
#endif

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _player.Attach();
        if (_initialized) return;
        _initialized = true;
        try
        {
            Vm.Init();
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(200);
                // Watches the page-in-flight flag rather than Loading. Polling Loading raced the
                // RefreshView writing it back to true, and the loop then waited on a spinner nobody
                // was ever going to clear.
                if (!Vm.Loading && Vm.HasLoadedOnce)
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Videos", "MALPLUS VideosPage Init failed: " + ex.Message);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (VideoOverlayVisibility)
            _player.Close();
        _player.Dispose();
    }

    private void OnRefreshing(object sender, EventArgs e)
    {
        // Refreshing is set here rather than trusting the binding: RefreshView has already written true
        // into it to start its own spinner, and clearing it from the page is what keeps the two from
        // disagreeing. The gesture itself drives the reload; this only ends the gesture.
        try { Vm.Refreshing = true; Vm.Init(); } catch { }
    }

    /// <summary>
    ///     Asks for the next page when the reader nears the end of the list.
    /// </summary>
    private async void OnLoadMore(object sender, EventArgs e)
    {
        try
        {
            await Vm.LoadMore();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "load more failed: " + ex.GetType().Name);
        }
    }

    private void OnVideoTapped(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.CurrentSelection.FirstOrDefault() is AnimeVideoData video && !string.IsNullOrEmpty(video.YtLink))
            {
                ((CollectionView)sender).SelectedItem = null;
                VideoOverlayVisibility = true;
                VideoListRoot.IsVisible = false;
                _player.Play(video.YtLink);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Videos", "MALPLUS video play failed: " + ex.Message);
        }
    }


    private void OnCloseVideo(object sender, EventArgs e) => _player.Close();

    /// <summary>
    ///     Back gesture while the player is up drops it and stays on the promo list instead of
    ///     popping the page. Routed through MainActivity.OnBackPressed: MAUI 7 has no
    ///     Page.BackButtonPressed and the WebView child swallows a swipe recognizer.
    /// </summary>
    private bool OnVideoBackPressed() => _player.HandleBack();
}
