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

    private void ResumeVideoWebView()
    {
        try
        {
            var pv = VideoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (pv != null) MALPlus.Services.VideoWebViewHelper.Resume(pv);
        }
        catch { }
    }

    private static void SetSystemBars(bool video)
    {
        try
        {
            var window = Platform.CurrentActivity?.Window;
            if (window == null) return;
            window.SetStatusBarColor(video
                ? global::Android.Graphics.Color.Black
                : global::Android.Graphics.Color.ParseColor("#051522"));
            window.SetNavigationBarColor(global::Android.Graphics.Color.Black);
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
            Console.WriteLine("MALPLUS VideosPage Init failed: " + ex.Message);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (VideoOverlayVisibility)
            OnCloseVideo(this, EventArgs.Empty);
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
                ResumeVideoWebView();
                VideoOverlayVisibility = true;
                VideoOverlay.IsVisible = true;
                VideoListRoot.IsVisible = false;
                VideoWebViewHelper.AttachDesktopAutoHideControls(VideoOverlay, OverlayControls, VideoWebView);
                VideoWebViewHelper.ShowDesktopControlsTemporarily(OverlayControls);
                // MAUI re-applies MediaPlaybackRequiresUserGesture on every source update and puts
                // it back to true, so LoadSource re-applies media settings right after (and serves
                // a real https://myanimelist.net origin on Windows to avoid YouTube Error 153).
                MALPlus.Services.VideoWebViewHelper.LoadSource(VideoWebView, video.YtLink);
                MALPlus.Services.VideoWebViewHelper.BackHandler = OnVideoBackPressed;
                // Registered here rather than once at startup: OnBackPressedDispatcher runs the
                // most recently added callback first and the Shell adds its own after
                // MainActivity.OnCreate, so a callback added back then never sees the press.
                MainActivity.ArmVideoBackCallback();
                SetSystemBars(true);
                OrientationPolicy.SetVideoActive(true);
                VideoWebViewHelper.ActivePlatformWebView = VideoWebView?.Handler?.PlatformView as global::Android.Webkit.WebView;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("MALPLUS video play failed: " + ex.Message);
        }
    }


    private void OnCloseVideo(object sender, EventArgs e)
    {
        try
        {
            if (FullscreenVideo.IsActive)
            {
                if (MALPlus.Services.VideoWebViewHelper.TryExitCustomView())
                    return;
                FullscreenVideo.Exit();
                return;
            }

            // Leaving full screen belongs to closing: an overlay that went away while the activity
            // was still landscape left the whole app sideways.
            FullscreenVideo.Exit();
            OrientationPolicy.SetVideoActive(false);
            MALPlus.Services.VideoWebViewHelper.ActivePlatformWebView = null;
            MALPlus.Services.VideoWebViewHelper.BackHandler = null;
              MainActivity.DisarmVideoBackCallback();
              // Not Source = null on its own: that unloads the document but leaves the media element
              // running, so the overlay disappeared and the audio carried on. This pauses the element
              // and navigates the WebView away, which is what actually ends playback.
              MALPlus.Services.VideoWebViewHelper.StopMediaAndClear(VideoWebView);
            VideoOverlay.IsVisible = false;
            VideoOverlayVisibility = false;
            VideoListRoot.IsVisible = true;
            SetSystemBars(false);
        }
        catch { }
    }

    /// <summary>
    ///     Back gesture while the player is up drops it and stays on the promo list instead of
    ///     popping the page. Routed through MainActivity.OnBackPressed: MAUI 7 has no
    ///     Page.BackButtonPressed and the WebView child swallows a swipe recognizer.
    /// </summary>
    private bool OnVideoBackPressed()
    {
        if (VideoOverlay == null || !VideoOverlay.IsVisible)
            return false;
        OnCloseVideo(this, EventArgs.Empty);
        return true;
    }
}
