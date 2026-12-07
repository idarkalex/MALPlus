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
    public new event PropertyChangedEventHandler PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private ICommand _themeRowCommand;

    public RandomThemePage()
    {
        InitializeComponent();
        BindingContext = this;
        _overlayPlayer = new VideoOverlayController(() => ThemeVideo, VideoFrame, null, FallbackNotice, isOverlay: false,
            onClosed: () => { _ = Shell.Current.GoToAsync(".."); },
            onGiveUp: () => { if (!_openedExternalSearch && VideoFailed != null) VideoFailed.IsVisible = true; _openedExternalSearch = false; });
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
        _overlayPlayer.Attach();
        PlayMediaUrl(Url);
    }

    private void PlayMediaUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            VideoFailed.IsVisible = true;
            return;
        }

        VideoFrame.IsVisible = true;
        VideoFailed.IsVisible = false;
        _overlayPlayer.Play(url,
            (failed, reason) => FallbackPlaybackAsync(_currentThemeRequest, failed, reason));
    }

    private VideoOverlayController _overlayPlayer;
    private bool _openedExternalSearch;
    private ThemeRequest _currentThemeRequest;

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
    private bool OnVideoBackPressed() => _overlayPlayer.HandleBack();



    private async Task<(string Url, bool ShowNotice)> FallbackPlaybackAsync(ThemeRequest request, string failedUrl, string reason)
    {
        MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={request?.MalId ?? 0} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(request, failedUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            MALPlus.Services.AppLog.Warn("Themes", $"alternative malId={request?.MalId ?? 0} reason={alternative.Reason}");
            return (alternative.Url, false);
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(request, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            _openedExternalSearch = true;
            await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return (null, false);
        }

        return (resolution.Url, resolution.IsFallback);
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
            _overlayPlayer.HideFallbackNotice();

            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={MalId} reason={resolution.Reason}");
                await global::Microsoft.Maui.ApplicationModel.Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                PlayMediaUrl(resolution.Url);
                if (resolution.IsFallback)
                    _overlayPlayer.ShowFallbackNotice(resolution.Source);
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
            _overlayPlayer.Stop();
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

            _overlayPlayer.Stop();
            _overlayPlayer.Stop();
            if (VideoFailed != null)
                VideoFailed.IsVisible = false;
            _overlayPlayer.HideFallbackNotice();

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
        VideoWebViewHelper.BackHandler = null;
        MainActivity.DisarmVideoBackCallback();
        _overlayPlayer.Stop();
        _overlayPlayer.Dispose();
        _overlayPlayer.HideFallbackNotice();
    }


    private void OnCloseTapped(object sender, EventArgs e)
    {
        if (_overlayPlayer.IsOpen)
        {
            _overlayPlayer.Close();
            return;
        }
        _ = Shell.Current.GoToAsync("..");
    }
}
