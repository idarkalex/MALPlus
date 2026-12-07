using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.Services;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using Microsoft.Maui.Controls;

namespace MALPlus.Views;

[QueryProperty(nameof(RouteYear), "year")]
[QueryProperty(nameof(RouteSeason), "season")]
public partial class SeasonThemesPage : ContentPage, INotifyPropertyChanged
{
    /// <summary>
    ///     Raised when a property this page binds changes.
    /// </summary>
    /// <remarks>
    ///     Declared and raised by hand rather than through BindableObject.OnPropertyChanged, which does
    ///     nothing at all for an ordinary property: it only notifies for something registered as a
    ///     BindableProperty. The list loaded its rows, the count went up, and the CollectionView stayed
    ///     invisible because the one binding that mattered was never notified of anything.
    /// </remarks>
    public new event PropertyChangedEventHandler PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool _loading;
    private bool _enrichingFallbacks;
    private WebView _videoWebView;
    private VideoOverlayController _player;
    private ICommand _themeRowCommand;
    private ThemeRequest _currentThemeRequest;

    public static SeasonThemesPage Instance { get; private set; }

    public SeasonThemesPage()
    {
        InitializeComponent();
        Instance = this;
        BindingContext = this;
        RowsList.ItemsSource = Rows;
        _player = new VideoOverlayController(EnsureVideoWebView, VideoOverlay, OverlayControls, FallbackNotice,
            onWebViewClosed: wv =>
            {
                if (_videoWebView != null)
                {
                    VideoOverlay.Remove(_videoWebView);
                    _videoWebView.Handler?.DisconnectHandler();
                    _videoWebView = null;
                }
            });
    }

    public ObservableCollection<SeasonThemeRow> Rows { get; } = new ObservableCollection<SeasonThemeRow>();

    public bool IsListVisible { get; private set; }

    /// <summary>
    ///     Whether the themes half of the last load failed, so the header offers a retry.
    /// </summary>
    public bool ShowRetry { get; private set; }

    public int RouteYear { get; set; }

    public string RouteSeason { get; set; }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (ReferenceEquals(Instance, this))
            Instance = null;
        _player.Stop();
        _player.Dispose();
        // Armed when the page appeared, so it has to be released when it goes: a callback left
        // registered would keep answering presses for a page nobody is looking at.
        MainActivity.DisarmMenuBackCallback();
        MainActivity.DisarmVideoBackCallback();
        // Same reasoning as closing the overlay by hand: a page that goes away still sideways stays
        // sideways, and the next page opens looking broken.
        FullscreenVideo.Exit();
        OrientationPolicy.SetVideoActive(false);
        VideoWebViewHelper.ActivePlatformWebView = null;
    }

    /// <summary>
    ///     Whether the route has been applied yet.
    /// </summary>
    /// <remarks>
    ///     Once, and only once. OnAppearing fires again every time this page comes back to the front,
    ///     and choosing a season pushes a modal page to ask: dismissing it raises OnAppearing here, so
    ///     re-applying the route on every appearance put the season the page was opened with back over
    ///     the one the reader had just picked. The reload that followed showed the original season and
    ///     the choice appeared to do nothing at all.
    /// </remarks>
    private bool _routeApplied;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        // Static events, so attached here and released on disappearing: a page that subscribed once
        // would go on answering for every overlay opened after it.
        _player.Attach();

        if (_loading || _routeApplied)
            return;
        _routeApplied = true;
        try
        {
            // Detached BEFORE the route is applied, not after. SeasonSelector's Season and Year setters
            // both raise SelectionChanged, so applying the route while the handler was still attached
            // fired it once per assignment and each of those started a load of its own. That is three
            // concurrent loads of the same season, each clearing and refilling Rows and each asking
            // AnimeThemes for every theme in the season: on a cold start one of the three came back
            // without themes, and because the panel only draws the rows that have any, whichever landed
            // last decided what the reader saw. Coming back a minute later worked because the response
            // was cached by then and all three returned the same thing.
            SeasonSelector.SelectionChanged -= OnSelectionChanged;

            // The route names what it wants. Arriving with nothing means whatever is airing now, which
            // is what the selector paints on its first appearance, so the route only overrides when it
            // actually says something.
            if (!string.IsNullOrWhiteSpace(RouteSeason))
                SeasonSelector.Season = Parse(RouteSeason);
            if (RouteYear > 0)
                SeasonSelector.Year = RouteYear;

            await LoadAsync(SeasonSelector.Year, SeasonSelector.Season);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus SeasonThemes", "load: " + ex.GetType().Name + " " + ex.Message);
        }
        finally
        {
            SeasonSelector.SelectionChanged += OnSelectionChanged;
            // Back leaves THIS page. The Shell's own handler treated the whole section as the thing to
            // leave, which dropped the reader back at the Discover hub instead of out of the season
            // they were reading, so the press is taken over for as long as the page is on screen.
            MainActivity.ArmMenuBackCallback(() => _ = Shell.Current.GoToAsync(".."));
        }
    }

    private static Season Parse(string season)
        => season?.Trim().ToLowerInvariant() switch
        {
            "winter" => Season.Winter,
            "spring" => Season.Spring,
            "summer" => Season.Summer,
            _ => Season.Fall
        };

    private async Task LoadAsync(int year, Season season)
    {
        // One load at a time. Anything else lets two of them run Rows.Clear() against each other and the
        // panel ends up showing whichever finished last, which is how the first opening came up empty:
        // the selector fired two loads of its own before this one even started.
        if (_loading)
            return;
        _loading = true;

        Busy.IsRunning = true;
        EmptyLabel.IsVisible = false;
        IsListVisible = false;
        Raise(nameof(IsListVisible));

        var failed = false;
        try
        {
            var result = await SeasonThemesQuery.GetSeasonRowsAsync(year, SeasonYearSelector.SeasonName(season));

            // Every entry of the season, themes or not. The panel used to drop the ones without
            // themes, so an AnimeThemes outage emptied it and the season read as if it had no
            // anime at all. The row already draws "No OP/ED in AnimeThemes" for that case, so the
            // season stays readable and the header offers a retry.
            Rows.Clear();
            foreach (var row in result.Rows)
                Rows.Add(row);

            ShowRetry = result.ThemesFailed;
            Raise(nameof(ShowRetry));
            _ = EnrichFallbackNamesAsync();
        }
        catch (Exception ex)
        {
            // Never a blank page. A load that dies here used to leave a spinner turning forever and
            // nothing else, which is indistinguishable on screen from having no data at all, so the
            // message goes where the reader is looking.
            global::Android.Util.Log.Warn("MALPlus SeasonThemes",
                "rows failed: " + ex.GetType().Name + " " + ex.Message);
            Rows.Clear();
            EmptyLabel.Text = "Could not load this season: " + ex.Message;
            failed = true;
            ShowRetry = true;
            Raise(nameof(ShowRetry));
        }

        // The error text is left alone when there is one: this line used to reset the label and
        // hide the very message the catch had just put on screen, which left a truly blank page.
        if (!failed)
            EmptyLabel.Text = "Nothing for this season.";
        EmptyLabel.IsVisible = Rows.Count == 0;
        IsListVisible = Rows.Count > 0;
        Raise(nameof(IsListVisible));
        Busy.IsRunning = false;
        _loading = false;
    }

    private async Task EnrichFallbackNamesAsync()
    {
        if (_enrichingFallbacks)
            return;
        _enrichingFallbacks = true;
        try
        {
            var targets = Rows.ToList();
            await SeasonThemesQuery.EnrichMissingThemeNamesAsync(
                targets,
                row => MainThread.BeginInvokeOnMainThread(() => RefreshSeasonRow(row)));
        }
        catch (Exception ex)
        {
            MALPlus.Services.AppLog.Warn("Themes", "season enrich: " + ex.GetType().Name);
        }
        finally
        {
            _enrichingFallbacks = false;
        }
    }

    private void RefreshSeasonRow(SeasonThemeRow row)
    {
        if (row == null)
            return;
        var index = Rows.IndexOf(row);
        if (index < 0)
            return;
        Rows.RemoveAt(index);
        Rows.Insert(index, row);
    }

    public ICommand ThemeRowCommand => _themeRowCommand ?? (_themeRowCommand =
        new Command<AnimeThemeRow>(async theme => await PlayThemeAsync(theme)));

    /// <summary>
    ///     Plays one OP or one ED, by the chain the details page uses.
    /// </summary>
    /// <remarks>
    ///     The video came with the row, so that is the first thing tried and nothing is spent looking
    ///     it up. Only a row that arrived without one goes looking, and then it goes exactly as far as
    ///     details goes: AnimeThemes by title, then a YouTube search, and failing both the YouTube app
    ///     so the query at least stays usable.
    /// </remarks>
    private async Task PlayThemeAsync(AnimeThemeRow theme)
    {
        if (theme == null)
            return;
        try
        {
            global::Android.Util.Log.Info("MALPlus SeasonThemes",
                $"play mal={theme.MalId} slot={theme.Slot} url={(string.IsNullOrEmpty(theme.VideoUrl) ? "-" : "si")} text={theme.Text}");

            if (string.IsNullOrEmpty(theme.VideoUrl) && string.IsNullOrWhiteSpace(theme.SongTitle))
            {
                var parent = Rows.FirstOrDefault(row => row.Themes != null && row.Themes.Contains(theme));
                if (parent != null)
                {
                    await SeasonThemesQuery.EnrichMissingThemeNamesAsync(new[] { parent });
                    RefreshSeasonRow(parent);
                    var updated = parent.Themes?.FirstOrDefault(t =>
                        t.IsOpening == theme.IsOpening && t.Sequence == theme.Sequence);
                    if (updated != null)
                        theme = updated;
                }
            }

            var title = !string.IsNullOrWhiteSpace(theme.AnimeName) ? theme.AnimeName : theme.Text;
            var query = AnimeThemesHelper.BuildOpEdSearchQuery(theme.Text);
            if (string.IsNullOrWhiteSpace(query))
                query = $"{title} {theme.Slot}".Trim();
            else if (!string.IsNullOrWhiteSpace(title) && !query.Contains(title))
                query = $"{query} {title} {theme.Slot}".Trim();

            var request = new ThemeRequest(
                theme.MalId,
                theme.IsOpening,
                theme.Sequence,
                query,
                AnimeThemesHelper.ExtractOpEdSong(theme.Text),
                theme.Text);
            _currentThemeRequest = request;
            _player.HideFallbackNotice();

            if (!string.IsNullOrEmpty(theme.VideoUrl) && !ThemeVideoResolver.ForceYouTubeFallback)
            {
                _player.Play(theme.VideoUrl, (failed, reason) => FallbackPlaybackAsync(request, failed, reason));
                return;
            }

            var resolution = await Task.Run(() => ThemeVideoResolver.ResolveAsync(request));
            if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
            {
                MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={theme.MalId} reason={resolution.Reason}");
                await Launcher.Default.OpenAsync(new Uri(resolution.Url));
                return;
            }

            if (!string.IsNullOrEmpty(resolution.Url))
            {
                _player.Play(resolution.Url, (failed, reason) => FallbackPlaybackAsync(request, failed, reason));
                if (resolution.IsFallback)
                    _player.ShowFallbackNotice(resolution.Source);
                return;
            }

            await Launcher.Default.OpenAsync(new Uri("https://www.youtube.com/results?search_query=" +
                                                     System.Net.WebUtility.UrlEncode(query)));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus SeasonThemes", "play: " + ex.GetType().Name);
        }
    }

    private async Task<(string Url, bool ShowNotice)> FallbackPlaybackAsync(ThemeRequest request, string failedUrl, string reason)
    {
        MALPlus.Services.AppLog.Warn("Themes", $"fallback malId={request.MalId} reason={reason}");

        var alternative = await ThemeVideoResolver.ResolveAlternativeAsync(request, failedUrl);
        if (!string.IsNullOrEmpty(alternative.Url))
        {
            MALPlus.Services.AppLog.Warn("Themes", $"alternative malId={request.MalId} reason={alternative.Reason}");
            return (alternative.Url, false);
        }

        var resolution = await ThemeVideoResolver.ResolveAsync(request, skipAnimeThemes: true);
        if (resolution.Source == ThemeSource.YouTubeSearch && !string.IsNullOrEmpty(resolution.Url))
        {
            _player.Close();
            await Launcher.Default.OpenAsync(new Uri(resolution.Url));
            return (null, false);
        }

        return (resolution.Url, resolution.IsFallback);
    }




    private WebView EnsureVideoWebView()
    {
        if (_videoWebView != null)
            return _videoWebView;

        _videoWebView = new WebView
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Black,
            ZIndex = 1
        };
#if WINDOWS
        VideoWebViewHelper.AttachWindowsMediaBehavior(_videoWebView);
#endif
        VideoOverlay.Add(_videoWebView);
#if ANDROID
        _videoWebView.HandlerChanged += (s, e) =>
        {
            var pv = _videoWebView?.Handler?.PlatformView as global::Android.Views.View;
            if (pv != null)
                VideoWebViewHelper.ConfigurePlatformView(pv);
        };
        // Adding the view can make MAUI attach the handler right away, and HandlerChanged does not
        // fire again for a handler that is already there. Configuring only from that event is why the
        // player sometimes reported nothing at all: no logging and no error reporting, so a refused
        // theme looked like a frozen screen. Configuring here as well is harmless when the event still
        // arrives, and the only thing that works when it does not.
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

    private void OnCloseVideoTapped(object sender, EventArgs e) => _player.Close();

    /// <summary>
    ///     The back gesture while a video is up: it closes the video, and only the video.
    /// </summary>
    /// <remarks>
    ///     Without this the press went to the Shell, which treated the whole page as the thing to
    ///     leave and dropped the reader out of the season instead of out of the video they were
    ///     watching. Returning true says the press was handled here and stops there.
    /// </remarks>
    private bool OnVideoBackPressed() => _player.HandleBack();

    private void OnCloseTapped(object sender, EventArgs e)
    {
        _ = Shell.Current.GoToAsync("..");
    }

    /// <summary>
    ///     Runs the load again, for the case where AnimeThemes was down and the season is fine.
    /// </summary>
    private async void OnRetryTapped(object sender, EventArgs e)
    {
        if (_loading)
            return;
        try
        {
            await LoadAsync(SeasonSelector.Year, SeasonSelector.Season);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus SeasonThemes", "retry: " + ex.GetType().Name);
        }
    }

    /// <summary>
    ///     Tapping an entry opens it, like every other surface in the app.
    /// </summary>
    /// <remarks>
    ///     The row itself is the target and not just the poster, so the recogniser sits on the panel
    ///     rather than on any one part of it. It carries the row with it through CommandParameter,
    ///     because a recogniser with no parameter has nothing to act on.
    ///     <para>
    ///     A tap on a theme row is claimed by that row first: the recogniser on it is a child of this
    ///     one and Android delivers the touch to the deepest view that wants it, so opening the video
    ///     does not also open the entry.
    ///     </para>
    /// </remarks>
    private async void OnRowTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is not SeasonThemeRow row || row.Id <= 0)
            return;
        try
        {
            await Shell.Current.GoToAsync(
                $"animedetails?id={row.Id}&title={Uri.EscapeDataString(row.Title ?? string.Empty)}");
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("MALPlus SeasonThemes", "row nav failed: " + ex.GetType().Name);
        }
    }

    private void OnSeasonRequested(object sender, EventArgs e)
    {
        // Labelled and kept in step with the value, so the answer comes back as a season rather than
        // as a string to be searched for in a list of labels.
        var choices = SeasonYearSelector.SeasonChoices(SeasonSelector.Season)
            .Select(choice => (
                Label: SeasonYearSelector.SeasonName(choice.Season) + (choice.IsNow ? " (Current)" : ""),
                choice.Season,
                choice.IsChosen))
            .ToList();
        _ = PickSeasonAsync(choices);
    }

    private async Task PickSeasonAsync(
        List<(string Label, Season Season, bool IsChosen)> choices)
    {
        var picked = await OptionsSheetHost.PickAsync("Season", null, choices.Select(choice =>
                new OptionsSheetItem(choice.Label, null, value: choice.IsChosen ? "shown" : null)).ToList(),
            null);

        var chosen = choices.FirstOrDefault(choice => choice.Label == picked);
        if (chosen != default)
            SeasonSelector.Season = chosen.Season;
    }

    private void OnYearRequested(object sender, EventArgs e)
    {
        _ = PickYearAsync();
    }

    private async Task PickYearAsync()
    {
        var years = await SeasonYearSelector.YearsAsync();
        var picked = await OptionsSheetHost.PickAsync("Year", null,
            years.Select(year => new OptionsSheetItem(year.ToString(), null,
                value: year == SeasonSelector.Year ? "shown" : null))
                .ToList(), null);
        if (int.TryParse(picked, out var year))
            SeasonSelector.Year = year;
    }

    private void OnSelectionChanged(object sender, EventArgs e)
    {
        _ = LoadAsync(SeasonSelector.Year, SeasonSelector.Season);
    }
}
