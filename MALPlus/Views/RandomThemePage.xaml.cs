using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows.Input;
using MALPlus.Services;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Utils;
using Microsoft.Maui.Controls;

namespace MALPlus.Views;

/// <summary>
///     One theme, shown with the entry it belongs to.
/// </summary>
/// <remarks>
///     Its own page rather than a row in the shared results list, because what is shown here is a single
///     thing with a video under it, and a list of one item is a list pretending there could have been
///     more. The hero is the details page's own so the entry reads as the entry, and its name opens the
///     entry, which is where the rest of it lives.
/// </remarks>
[QueryProperty(nameof(Slug), "slug")]
[QueryProperty(nameof(Anime), "anime")]
[QueryProperty(nameof(Song), "song")]
[QueryProperty(nameof(Slot), "slot")]
[QueryProperty(nameof(Url), "url")]
public partial class RandomThemePage : ContentPage, INotifyPropertyChanged
{
    /// <summary>
    ///     Raised when a property this page binds changes.
    /// </summary>
    /// <remarks>
    ///     Declared and raised by hand. BindableObject.OnPropertyChanged only notifies for something
    ///     registered as a BindableProperty, so calling it for an ordinary property does nothing at all:
    ///     the entry's details arrived, the poster URL was set, and the hero never repainted because the
    ///     binding was never told.
    /// </remarks>
    public event PropertyChangedEventHandler PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private ICommand _themeRowCommand;

    public RandomThemePage()
    {
        InitializeComponent();
        BindingContext = this;
#if WINDOWS
        HookWindowsWheelBridge();
#endif
    }

#if WINDOWS
    private Microsoft.UI.Xaml.Controls.WebView2 _hookedWinWebView;

    private void HookWindowsWheelBridge()
    {
        if (ThemeVideo == null)
            return;
        ThemeVideo.HandlerChanged += (_, _) => AttachWindowsWebViewWheel();
        AttachWindowsWebViewWheel();
    }

    private void AttachWindowsWebViewWheel()
    {
        if (ThemeVideo?.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 wv2 || ReferenceEquals(_hookedWinWebView, wv2))
            return;
        _hookedWinWebView = wv2;
        if (wv2.CoreWebView2 != null)
        {
            wv2.CoreWebView2.WebMessageReceived -= OnCoreWebMessageReceived;
            wv2.CoreWebView2.WebMessageReceived += OnCoreWebMessageReceived;
            VideoWebViewHelper.AttachWindowsMediaBehavior(ThemeVideo);
        }
        else
        {
            wv2.CoreWebView2Initialized += (_, _) =>
            {
                if (wv2.CoreWebView2 == null)
                    return;
                wv2.CoreWebView2.WebMessageReceived -= OnCoreWebMessageReceived;
                wv2.CoreWebView2.WebMessageReceived += OnCoreWebMessageReceived;
                VideoWebViewHelper.AttachWindowsMediaBehavior(ThemeVideo);
            };
        }
    }

    private void OnCoreWebMessageReceived(Microsoft.Web.WebView2.Core.CoreWebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var msg = args.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(msg) || !msg.StartsWith("WHEEL:", StringComparison.Ordinal))
                return;
            if (double.TryParse(msg.Substring(6), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var deltaY) &&
                MainScrollView != null)
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        var targetY = Math.Max(0, MainScrollView.ScrollY + deltaY);
                        await MainScrollView.ScrollToAsync(0, targetY, false);
                    }
                    catch { }
                });
            }
        }
        catch { }
    }
#endif

    public string Slug { get; set; }

    public string Anime { get; set; }

    public string Song { get; set; }

    public string Slot { get; set; }

    public string Url { get; set; }

    public string AnimeName => string.IsNullOrWhiteSpace(Anime)
        ? (Slug ?? "Theme").Replace('_', ' ')
        : Anime;

    public string AnimeYear => _year > 0 ? _year.ToString() : string.Empty;

    public bool HasYear => _year > 0;

    public string AnimeSynopsis => _synopsis ?? string.Empty;

    public string MediaFormat => _mediaFormat ?? string.Empty;

    public bool HasMediaFormat => !string.IsNullOrWhiteSpace(_mediaFormat);

    public bool IsOpening => (Slot ?? string.Empty).StartsWith("OP", StringComparison.OrdinalIgnoreCase);

    public string SongLine
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(Slot))
                parts.Add(Slot);
            if (!string.IsNullOrWhiteSpace(Song))
                parts.Add("\"" + Song + "\"");
            return parts.Count == 0 ? "Theme" : string.Join("  ", parts);
        }
    }

    private int _year;
    private string _synopsis;
    private string _mediaFormat;

    public string HeroImage { get; private set; }

    public ICommand ThemeRowCommand => _themeRowCommand ?? (_themeRowCommand =
        new Command(async () => await LookUpAsync()));

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        foreach (var name in new[] { nameof(AnimeName), nameof(AnimeYear), nameof(HasYear),
                    nameof(AnimeSynopsis), nameof(MediaFormat), nameof(HasMediaFormat),
                    nameof(IsOpening), nameof(SongLine) })
            Raise(name);

        // The slug is the only thing the random theme carries about the entry, and it is not something
        // to show anybody. One request turns it into the name, the year, the synopsis and the format,
        // which is everything the hero puts on screen.
        await LoadAnimeAsync();

        _currentThemeRequest = new ThemeRequest(
            MalId,
            IsOpening,
            1,
            AnimeThemesHelper.BuildOpEdSearchQuery(SongLine),
            AnimeThemesHelper.ExtractOpEdSong(SongLine),
            SongLine);
        _themeFallbackAttempted = false;
        HideFallbackNotice();
        PlayMediaUrl(Url);
    }

    private void PlayMediaUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            VideoFailed.IsVisible = true;
            return;
        }

        _currentVideoUrl = url;
        VideoFrame.IsVisible = true;
        VideoFailed.IsVisible = false;

        CancelPendingRetries();
        VideoWebViewHelper.BackHandler = OnVideoBackPressed;
        MainActivity.ArmVideoBackCallback();

        StopDirectMedia();
        ThemeVideo.IsVisible = true;
        _player ??= new VideoPlayerSession(ThemeVideo, OnVideoBackPressed);
        _player.Attach();
        _player.OnPlaybackError(OnVideoPlaybackError);
        _player.OnPlaybackStarted(OnVideoPlaybackStarted);
        _player.Open(url);
    }

    private void StopDirectMedia()
    {
        if (DirectVideoPlayer != null)
        {
            DirectVideoPlayer.Source = null;
            DirectVideoPlayer.IsVisible = false;
        }
    }

    private void OnDirectVideoFailed(object sender, string reason)
    {
        MALPlus.Services.AppLog.Warn("Themes", $"direct playback failed malId={(_currentThemeRequest?.MalId ?? 0)} reason={reason}");
        StopDirectMedia();
        _ = FallbackToYouTubeAsync($"direct:{reason}");
    }

    private VideoPlayerSession _player;
    private ThemeRequest _currentThemeRequest;
    private bool _themeFallbackAttempted;
    private CancellationTokenSource _fallbackNoticeCts;

    /// <summary>
    ///     Keeps the player box at 16:9, which is the shape of every one of these files.
    /// </summary>
    /// <remarks>
    ///     A fixed height could only be right for one screen width. This is a percent rather than a
    ///     number so it survives a font scale and a tablet, and it is set after the fact because a
    ///     binding cannot ask the layout how wide it ended up.
    /// </remarks>
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (VideoFrame == null || width <= 0 || double.IsNaN(width))
            return;

        var videoWidth = OperatingSystem.IsWindows() ? Math.Min(width, 960d) : width;
        if (OperatingSystem.IsWindows())
        {
            VideoFrame.HorizontalOptions = LayoutOptions.Center;
            VideoFrame.WidthRequest = videoWidth;
        }
        var wanted = videoWidth * 9d / 16d;
        if (double.IsNaN(VideoFrame.HeightRequest) || Math.Abs(VideoFrame.HeightRequest - wanted) > 0.5)
            VideoFrame.HeightRequest = wanted;
    }

    /// <summary>
    ///     Back gesture while a theme is playing: it closes the video and stays on the page instead of
    ///     leaving it.
    /// </summary>
    private bool OnVideoBackPressed()
    {
        if (VideoFrame == null || !VideoFrame.IsVisible)
            return false;
        OnCloseTapped(this, EventArgs.Empty);
        return true;
    }

    private string _currentVideoUrl;

    private readonly VideoRetryPolicy _videoRetry = new();

    private void ShowFallbackNotice(ThemeSource source)
    {
        if (FallbackNotice == null)
            return;
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = new CancellationTokenSource();
        var token = _fallbackNoticeCts.Token;
        FallbackNotice.Text = source == ThemeSource.YouTubeSearch
            ? "AnimeThemes is unavailable. Showing YouTube search results."
            : "AnimeThemes is unavailable. Using YouTube instead.";
        FallbackNotice.IsVisible = true;
        _ = HideFallbackNoticeAfterDelayAsync(token);
    }

    private async Task HideFallbackNoticeAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(5000, token);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (!token.IsCancellationRequested && FallbackNotice != null)
                    FallbackNotice.IsVisible = false;
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HideFallbackNotice()
    {
        try { _fallbackNoticeCts?.Cancel(); _fallbackNoticeCts?.Dispose(); } catch { }
        _fallbackNoticeCts = null;
        if (FallbackNotice != null)
            FallbackNotice.IsVisible = false;
    }

    private async Task FallbackToYouTubeAsync(string reason)
    {
        if (_themeFallbackAttempted || _currentThemeRequest == null)
            return;
        _themeFallbackAttempted = true;
        MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={_currentThemeRequest.MalId} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(_currentThemeRequest, _currentVideoUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            MALPlus.Services.AppLog.Warn("Themes", $"alternative malId={_currentThemeRequest.MalId} reason={alternative.Reason}");
            PlayMediaUrl(alternative.Url);
            return;
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(_currentThemeRequest, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return;
        }

        if (!string.IsNullOrEmpty(resolution.Url))
        {
            if (resolution.IsFallback)
                ShowFallbackNotice(resolution.Source);
            PlayMediaUrl(resolution.Url);
            return;
        }

        VideoFailed.IsVisible = true;
    }

    /// <summary>
    ///     A theme was refused. Asked for again after a wait, so a temporary refusal from the origin
    ///     resolves itself instead of leaving an empty frame behind a random theme.
    /// </summary>
    private void OnVideoPlaybackError(string url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                url = _currentVideoUrl;
            if (string.IsNullOrWhiteSpace(url) || url != _currentVideoUrl)
                return;

            _videoRetry.NoteFailed(url);
            var delay = _videoRetry.DelayFor(url);
            if (!delay.HasValue)
            {
                if (VideoWebViewHelper.IsDirectMedia(url))
                {
                    _ = FallbackToYouTubeAsync($"webview:{url}");
                    return;
                }

                VideoFailed.IsVisible = true;
                return;
            }

            global::Android.Util.Log.Warn("MALPlus Video",
                $"refused, retrying in {delay.Value.TotalSeconds}s: {url}");
            CancelPendingRetries();
            _retryTokenSource = new CancellationTokenSource();
            var token = _retryTokenSource.Token;
            _ = RetryVideoAsync(url, delay.Value, token);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "OnVideoPlaybackError: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Stops a retry that has not fired yet, which otherwise wakes up after the page was closed and
    ///     puts the theme back on screen.
    /// </summary>
    private void CancelPendingRetries()
    {
        try
        {
            _retryTokenSource?.Cancel();
            _retryTokenSource?.Dispose();
        }
        catch
        {
        }

        _retryTokenSource = null;
    }

    private CancellationTokenSource _retryTokenSource;

    private void OnVideoPlaybackStarted(string url)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(url) && url == _currentVideoUrl)
                _videoRetry.NotePlaying(url);
        }
        catch
        {
        }
    }

    private async Task RetryVideoAsync(string url, TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token);
            // The page may have been closed or moved on while this waited.
            if (token.IsCancellationRequested || _currentVideoUrl != url || VideoFrame == null ||
                !VideoFrame.IsVisible)
                return;
            _player?.Open(url);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus Video", "RetryVideo: " + ex.GetType().Name);
        }
    }

    private async Task LoadAnimeAsync()
    {
        try
        {
            var meta = await AnimeThemesHelper.GetAnimeMetadataBySlugAsync(Slug ?? string.Empty);
            if (meta != null)
            {
                if (!string.IsNullOrEmpty(meta.Name))
                    Anime = meta.Name;
                if (meta.Year > 0)
                    _year = meta.Year;
                if (!string.IsNullOrEmpty(meta.Synopsis))
                    _synopsis = meta.Synopsis;
                if (!string.IsNullOrEmpty(meta.MediaFormat))
                    _mediaFormat = meta.MediaFormat;
                if (meta.MalId > 0)
                    MalId = meta.MalId;
            }

            foreach (var changed in new[] { nameof(AnimeName), nameof(AnimeYear), nameof(HasYear),
                        nameof(AnimeSynopsis), nameof(MediaFormat), nameof(HasMediaFormat) })
                Raise(changed);

            // The artwork is MAL's and it is read by the id, not by the name.
            HeroImage = string.Empty;
            if (MalId > 0)
            {
                try
                {
                    var details = await new MALPlus.XShared.Comm.Anime.AnimeGeneralDetailsQuery()
                        .GetAnimeDetails(false, MalId.ToString(), AnimeName, true);
                    HeroImage = details?.ImgUrl ?? string.Empty;
                }
                catch
                {
                }
            }

            Raise(nameof(HeroImage));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus RandomTheme", "anime: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Looks the theme up, for when nothing came with it.
    /// </summary>
    /// <remarks>
    ///     Same chain the details page uses, and the same one the season themes page uses: AnimeThemes
    ///     by MAL id first, then a YouTube search, and failing both the YouTube app. The chain ends
    ///     there because it has to end somewhere, and a query the reader can still use beats nothing.
    /// </remarks>
    private async Task LookUpAsync()
    {
        try
        {
            var request = new ThemeRequest(
                MalId,
                IsOpening,
                1,
                AnimeThemesHelper.BuildOpEdSearchQuery(SongLine),
                AnimeThemesHelper.ExtractOpEdSong(SongLine),
                SongLine);
            _currentThemeRequest = request;
            _themeFallbackAttempted = false;
            HideFallbackNotice();

            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={MalId} reason={resolution.Reason}");
                await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                if (resolution.IsFallback)
                    ShowFallbackNotice(resolution.Source);
                PlayMediaUrl(resolution.Url);
                return;
            }

            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(
                new Uri("https://www.youtube.com/results?search_query=" +
                        System.Net.WebUtility.UrlEncode(SongLine)));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus RandomTheme", "lookup: " + ex.GetType().Name);
        }
    }

    private void OnAnimeTapped(object sender, EventArgs e)
    {
        try
        {
            if (MalId <= 0)
                return;
            // The player stops with the page: a WebView left decoding behind a popped page keeps
            // spending on a surface nobody is looking at, and its audio keeps playing.
            StopDirectMedia();
            _player?.Close();
            _ = Shell.Current.GoToAsync(
                $"animedetails?id={MalId}&title={Uri.EscapeDataString(AnimeName ?? string.Empty)}");
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus RandomTheme", "open: " + ex.GetType().Name);
        }
    }

    /// <summary>MAL id of the entry, 0 when the search never found one.</summary>
    public int MalId { get; private set; }

    private bool _rerolling;

    private async void OnRerollTapped(object sender, TappedEventArgs e)
    {
        if (_rerolling)
            return;
        _rerolling = true;
        try
        {
            if (RerollSpinner != null)
            {
                RerollSpinner.IsVisible = true;
                RerollSpinner.IsRunning = true;
            }
            if (RerollGlyph != null)
                RerollGlyph.IsVisible = false;

            CancelPendingRetries();
            StopDirectMedia();
            _player?.Close();
            if (VideoFailed != null)
                VideoFailed.IsVisible = false;
            HideFallbackNotice();

            var theme = await AnimeThemesHelper.GetRandomThemeAsync();
            if (string.IsNullOrEmpty(theme?.Url))
            {
                await OptionsSheetHost.ConfirmAsync("", "AnimeThemes returned no theme.", "OK");
                return;
            }

            var animeName = await AnimeThemesHelper.GetAnimeNameAsync(theme.AnimeSlug);

            Slug = theme.AnimeSlug ?? string.Empty;
            Anime = animeName ?? string.Empty;
            Song = theme.SongTitle ?? string.Empty;
            Slot = (theme.Type + " " + theme.Sequence).Trim();
            Url = theme.Url;

            _year = 0;
            _synopsis = null;
            _mediaFormat = null;
            MalId = 0;
            HeroImage = string.Empty;

            foreach (var name in new[] { nameof(AnimeName), nameof(AnimeYear), nameof(HasYear),
                        nameof(AnimeSynopsis), nameof(MediaFormat), nameof(HasMediaFormat),
                        nameof(IsOpening), nameof(SongLine), nameof(HeroImage) })
                Raise(name);

            await LoadAnimeAsync();
            _currentThemeRequest = new ThemeRequest(
                MalId,
                IsOpening,
                1,
                AnimeThemesHelper.BuildOpEdSearchQuery(SongLine),
                AnimeThemesHelper.ExtractOpEdSong(SongLine),
                SongLine);
            _themeFallbackAttempted = false;
            PlayMediaUrl(Url);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus RandomTheme", "reroll failed: " + ex.GetType().Name);
        }
        finally
        {
            if (RerollSpinner != null)
            {
                RerollSpinner.IsRunning = false;
                RerollSpinner.IsVisible = false;
            }
            if (RerollGlyph != null)
                RerollGlyph.IsVisible = true;
            _rerolling = false;
        }
    }

    private void OnCloseTapped(object sender, EventArgs e)
    {
        if (FullscreenVideo.IsActive)
        {
            if (VideoWebViewHelper.TryExitCustomView())
                return;
            FullscreenVideo.Exit();
            return;
        }

        // Leaving the page ends any retry still waiting, or it would wake up afterwards and reopen the
        // theme the reader just closed.
        CancelPendingRetries();
        StopDirectMedia();
        _player?.Close();
        HideFallbackNotice();
        _ = Shell.Current.GoToAsync("..");
    }

    /// <summary>
    ///     Releases the player when the page goes away without its close button having been used.
    /// </summary>
    /// <remarks>
    ///     The bottom navigation and a deep link both leave this page without going near
    ///     <see cref="OnCloseTapped" />, and a WebView left behind keeps decoding video and playing it
    ///     for as long as the process lives. Closing it here is what stops one visit from making the
    ///     next one slower. The static playback subscriptions go with it, or a page still in the
    ///     navigation stack keeps answering for a theme it is no longer showing.
    /// </remarks>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (FullscreenVideo.IsActive)
            FullscreenVideo.Exit();
        CancelPendingRetries();
        VideoWebViewHelper.BackHandler = null;
        MainActivity.DisarmVideoBackCallback();
        StopDirectMedia();
        _player?.Close();
        _player?.Dispose();
        HideFallbackNotice();
    }
}
