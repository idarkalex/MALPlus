using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.Views;

public partial class WrappedPage : ContentPage, IPullToRefreshHost
{
#if ANDROID
    private Android.Media.MediaPlayer _androidPlayer;
#elif WINDOWS
    private Windows.Media.Playback.MediaPlayer _windowsPlayer;
#endif
    private LocalStatsReport _report;

    public PullToRefreshIndicator PullRefreshHost => PullRefresh;
    private int _slideIndex;
    private int _slideDirection = 1;
    private bool _muted;
    private bool _paused;
    private readonly System.Collections.Generic.List<(ProgressBar Bar, double Target)> _genreBars = new();
    private string _lastBackdropUrl;
    private string _directThemeUrl;
    private string _pendingYoutubeUrl;
    private bool _youtubeStarted;
    private bool _audioStopped;
    private static readonly System.Net.Http.HttpClient AudioHttpClient = new() { Timeout = TimeSpan.FromSeconds(35) };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Task<string>> InFlightAudioDownloads = new();
    private CancellationTokenSource _storyCts;
    private const int TotalSlides = 8;
    private const uint SlideDurationMs = 14000;

    private static readonly (Color C1, Color C2, Color C3)[] SlidePalettes =
    {
        (Color.FromArgb("#77120C30"), Color.FromArgb("#AA2A1258"), Color.FromArgb("#ED0A0818")),
        (Color.FromArgb("#770E1640"), Color.FromArgb("#AA1A4C8A"), Color.FromArgb("#ED080E1E")),
        (Color.FromArgb("#77180E3E"), Color.FromArgb("#AA8C1A62"), Color.FromArgb("#ED10081C")),
        (Color.FromArgb("#770B2234"), Color.FromArgb("#AA12606E"), Color.FromArgb("#ED06141A")),
        (Color.FromArgb("#77121030"), Color.FromArgb("#AA4E168A"), Color.FromArgb("#ED0A0818")),
        (Color.FromArgb("#77220C2C"), Color.FromArgb("#AAA82A5C"), Color.FromArgb("#ED140616")),
        (Color.FromArgb("#77092028"), Color.FromArgb("#AA126858"), Color.FromArgb("#ED061214")),
        (Color.FromArgb("#77120C30"), Color.FromArgb("#AA581884"), Color.FromArgb("#ED0A0818"))
    };

    private static readonly (Color Top, Color Bottom, double TopX, double TopY, double BotX, double BotY)[] OrbPresets =
    {
        (Color.FromArgb("#F59E0B"), Color.FromArgb("#8B5CF6"),  90, -90, -110, 110),
        (Color.FromArgb("#38BDF8"), Color.FromArgb("#6366F1"), -40, -110, 120, 80),
        (Color.FromArgb("#EC4899"), Color.FromArgb("#F59E0B"), 100, -40, -90, 90),
        (Color.FromArgb("#2DD4BF"), Color.FromArgb("#3B82F6"), -60, -80, 100, 110),
        (Color.FromArgb("#A855F7"), Color.FromArgb("#F59E0B"),  80, -100, -100, 80),
        (Color.FromArgb("#F43F5E"), Color.FromArgb("#A855F7"), -50, -60, 110, 100),
        (Color.FromArgb("#34D399"), Color.FromArgb("#0EA5E9"),  70, -80, -110, 100),
        (Color.FromArgb("#F59E0B"), Color.FromArgb("#7C3AED"),  80, -90, -90, 100)
    };

    public WrappedPage(LocalStatsReport report)
    {
        InitializeComponent();
        MALPlus.Services.AppUpdateService.MarkWhatsNewSeen();
        _report = report ?? new LocalStatsReport { Year = DateTime.Now.Year, UserName = "User" };
        PullRefresh?.Attach(
            isAtTopProvider: () => true,
            refreshAsync: RefreshReportAsync,
            topInsetProvider: () => 0,
            maxStartYProvider: () => Height > 0 ? Height * 0.6 : 480);
        ConfigureAudioWebView();
        BindReport();
        ShowSlide(0);
        _ = StartTopAnimeThemeAsync();
    }

    private void ConfigureAudioWebView()
    {
#if ANDROID
        ThemeAudioWebView.HandlerChanged += (_, _) =>
        {
            if (ThemeAudioWebView.Handler?.PlatformView is global::Android.Views.View platformView)
                VideoWebViewHelper.ConfigurePlatformView(platformView);
        };
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _storyCts?.Cancel();
        StopThemeAudio();
    }

    private static readonly MALPlus.Converters.StringToImageSourceConverter SharedImageConverter = new();

    private static ImageSource BuildCachedImageSource(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        return SharedImageConverter.Convert(url, typeof(ImageSource), null, System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
    }

    private void BindReport()
    {
        var r = _report;
        bool mangaOnly = !r.HasAnime && r.HasManga;
        var primaryEntries = mangaOnly ? r.TopMangaEntries : r.TopRatedEntries;
        var primaryGenres = mangaOnly ? r.MangaTopGenres : r.TopGenres;
        StoryBrandLabel.Text = r.IsYearFiltered ? $"MAL+ {r.Year} RECAP" : "MAL+ ALL-TIME RECAP";

        var accent = MALPlus.Services.ThemeService.CurrentAccent;
        var accentLuma = 0.299 * accent.Red + 0.587 * accent.Green + 0.114 * accent.Blue;
        var accentFg = accentLuma > 0.55 ? Color.FromArgb("#120C2A") : Colors.White;
        if (Slide5Persona != null) Slide5Persona.TextColor = accentFg;
        if (ShareVideoButton != null) ShareVideoButton.TextColor = accentFg;

        // Slide 0: Intro Hook + Top 3 poster collage
        Border[] collageBorders = { Collage0, Collage1, Collage2 };
        Image[] collageImages = { CollageImg0, CollageImg1, CollageImg2 };
        var collageCount = Math.Min(3, primaryEntries.Count(e => !string.IsNullOrWhiteSpace(e.ImgUrl)));
        for (int i = 0; i < 3; i++)
        {
            if (i < primaryEntries.Count && !string.IsNullOrWhiteSpace(primaryEntries[i].ImgUrl))
            {
                collageBorders[i].IsVisible = true;
                collageBorders[i].Rotation = collageCount == 1 ? 0 : (i == 0 ? -8 : (i == 2 ? 8 : 0));
                collageBorders[i].TranslationY = collageCount == 1 ? 0 : (i == 1 ? -6 : (i == 2 ? 4 : 0));
                collageImages[i].Source = BuildCachedImageSource(primaryEntries[i].ImgUrl);
            }
            else
            {
                collageBorders[i].IsVisible = false;
            }
        }
        Slide0IntroKicker.Text = $"@{r.UserName.ToUpperInvariant()} · WELCOME TO YOUR";
        if (r.IsEmpty)
        {
            Slide0IntroYear.Text = r.IsYearFiltered ? $"{r.Year} EMPTY" : "NO ACTIVITY";
            Slide0IntroSub.Text = r.IsYearFiltered
                ? $"No anime or manga activity matched {r.Year}. Try another year or All-Time."
                : "Add anime or manga to your list to generate your recap.";
        }
        else if (mangaOnly)
        {
            Slide0IntroYear.Text = r.IsYearFiltered ? $"{r.Year} RECAP" : "MANGA RECAP";
            Slide0IntroSub.Text = r.IsYearFiltered
                ? $"Let's look back at the manga and genres that defined your {r.Year}."
                : "Let's look back at the manga and genres across your library.";
        }
        else
        {
            Slide0IntroYear.Text = r.IsYearFiltered ? $"{r.Year} RECAP" : "ANIME RECAP";
            Slide0IntroSub.Text = r.IsYearFiltered
                ? $"Let's look back at the studios, genres, and obsessions that defined your {r.Year}."
                : "Let's look back at the studios, genres, and obsessions across your library.";
        }

        // Slide 1: Real Watch Time (or Manga reading volume for manga-only)
        if (r.IsEmpty)
        {
            Slide1Kicker.Text = "NOTHING RECORDED";
            Slide1Hours.Text = "—";
            Slide1Sub.Text = "No episodes or chapters logged in this period";
            Slide1Movies.Text = "No data yet";
            Slide1Library.Text = "Switch to All-Time or add entries on MAL";
        }
        else if (mangaOnly)
        {
            Slide1Kicker.Text = r.IsYearFiltered ? "CHAPTERS READ" : "TOTAL CHAPTERS READ";
            Slide1Hours.Text = $"{r.TotalChapters:N0} CH.";
            Slide1Sub.Text = r.TotalVolumes > 0
                ? $"{r.TotalVolumes:N0} volumes · {r.CompletedManga} completed"
                : $"{r.CompletedManga} completed · {r.ReadingManga} reading";
            Slide1Movies.Text = $"Across {r.TotalManga} manga series";
            Slide1Library.Text = r.MangaScoredCount > 0 ? $"Mean score ★ {r.MangaMeanScore:0.00}" : "No manga scores yet";
        }
        else
        {
            Slide1Kicker.Text = r.IsYearFiltered
                ? "WATCH TIME"
                : (r.IsFullyExactWatchTime ? "EXACT WATCH TIME" : "WATCH TIME");
            Slide1Hours.Text = $"{r.EstimatedHours:N0} HOURS";
            Slide1Sub.Text = r.IsYearFiltered
                ? $"{r.TotalEpisodes:N0} eps across titles active in {r.Year}"
                : $"{r.TotalEpisodes:N0} episodes · ~{r.EstimatedDays:0.#} days non-stop";
            Slide1Movies.Text = $"≈ {r.MoviesEquivalent:N0} feature films";
            Slide1Library.Text = r.HasManga
                ? $"Across {r.TotalAnime} anime & {r.TotalManga} manga"
                : $"Across {r.TotalAnime} anime in your list";
        }

        // Slide 2: Top Genres & Sources
        Slide2Kicker.Text = mangaOnly ? "YOUR TOP MANGA GENRES" : "YOUR TOP GENRES";
        Slide2TopGenre.Text = primaryGenres.Count > 0 ? primaryGenres[0].Label : "No genre data yet";
        Slide2GenresStack.Children.Clear();
        _genreBars.Clear();
        if (primaryGenres.Count > 0)
        {
            var barColors = new[]
            {
                ThemeService.CurrentAccent,
                Color.FromArgb("#7C9BFF"),
                Color.FromArgb("#FF76A8"),
                Color.FromArgb("#FFCD56"),
                Color.FromArgb("#86EFAC")
            };
            int maxG = Math.Max(1, primaryGenres.Max(g => g.Count));
            for (int g = 0; g < Math.Min(5, primaryGenres.Count); g++)
            {
                var genre = primaryGenres[g];
                var card = new Border
                {
                    BackgroundColor = Color.FromArgb("#B80C0A1C"),
                    StrokeThickness = 0,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
                    Padding = new Thickness(12, 9)
                };
                var v = new VerticalStackLayout { Spacing = 5 };
                var topRow = new Grid { ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)) };
                topRow.Add(new Label { Text = $"{g + 1}. {genre.Label}", FontFamily = "InterBold", FontSize = 14, TextColor = Colors.White }, 0);
                topRow.Add(new Label { Text = $"{genre.Count} ({genre.Percent}%)", FontFamily = "InterSemiBold", FontSize = 12, TextColor = Color.FromArgb("#FFF4D6") }, 1);
                v.Add(topRow);
                double targetProgress = (double)genre.Count / maxG;
                var pb = new ProgressBar { Progress = 0, ProgressColor = barColors[g % barColors.Length], HeightRequest = 6 };
                _genreBars.Add((pb, targetProgress));
                v.Add(pb);
                card.Content = v;
                Slide2GenresStack.Children.Add(card);
            }
        }
        Slide2SourceLabel.Text = !mangaOnly && r.SourceBreakdown.Count > 0
            ? $"TOP SOURCE: {r.SourceBreakdown[0].Label.ToUpperInvariant()} ({r.SourceBreakdown[0].Percent}%)"
            : string.Empty;

        // Slide 3: #1 Studio, Top Studios & Era (or Reading Summary for manga-only)
        Slide3StudiosStack.Children.Clear();
        if (mangaOnly)
        {
            Slide3Kicker.Text = "READING PROGRESS";
            Slide3Studio.Text = $"{r.CompletedManga} Completed";
            Slide3StudioMeta.Text = $"{r.ReadingManga} reading · {r.OnHoldManga} on hold · {r.DroppedManga} dropped";
            Slide3TopStudiosCard.IsVisible = false;
            Slide3EraKicker.Text = "COMPLETION RATE";
            Slide3Decade.Text = (r.CompletedManga + r.DroppedManga) > 0 ? $"{r.MangaCompletionRatePercent}%" : "—";
        }
        else
        {
            var studio = r.TopStudios.Count > 0 ? r.TopStudios[0] : null;
            Slide3Kicker.Text = "YOUR #1 STUDIO";
            Slide3Studio.Text = studio?.Name ?? "—";
            Slide3StudioMeta.Text = studio != null
                ? (studio.MeanScore > 0 ? $"{studio.Count} titles watched · ★ {studio.MeanScore:0.00} mean" : $"{studio.Count} titles watched")
                : (r.IsEmpty ? "No studio data yet" : "Refresh stats from MAL to load studio metadata");

            var maxStudioCount = r.TopStudios.Count > 0 ? Math.Max(1, r.TopStudios[0].Count) : 1;
            var shownStudios = Math.Min(4, r.TopStudios.Count);
            Slide3TopStudiosCard.IsVisible = shownStudios > 1;
            for (int s = 0; s < shownStudios; s++)
            {
                var st = r.TopStudios[s];
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitionCollection(
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto)),
                    ColumnSpacing = 8
                };
                row.Add(new Label
                {
                    Text = $"{s + 1}. {st.Name}",
                    FontFamily = "InterSemiBold",
                    FontSize = 13,
                    TextColor = Colors.White,
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation
                }, 0);
                row.Add(new Label
                {
                    Text = st.MeanScore > 0 ? $"{st.Count} · ★ {st.MeanScore:0.#}" : $"{st.Count} titles",
                    FontFamily = "InterBold",
                    FontSize = 12,
                    TextColor = s == 0 ? ThemeService.CurrentAccent : Color.FromArgb("#CCFFFFFF")
                }, 1);

                var frac = Math.Clamp((double)st.Count / maxStudioCount, 0.08, 1.0);
                var bar = new Grid
                {
                    HeightRequest = 4,
                    ColumnDefinitions = new ColumnDefinitionCollection(
                        new ColumnDefinition(new GridLength(frac, GridUnitType.Star)),
                        new ColumnDefinition(new GridLength(1 - frac, GridUnitType.Star))),
                    BackgroundColor = Color.FromArgb("#26FFFFFF")
                };
                bar.Add(new BoxView { BackgroundColor = s == 0 ? ThemeService.CurrentAccent : Color.FromArgb("#7C9CFF"), HeightRequest = 4 }, 0);

                var itemStack = new VerticalStackLayout { Spacing = 3 };
                itemStack.Add(row);
                itemStack.Add(bar);
                Slide3StudiosStack.Children.Add(itemStack);
            }

            Slide3EraKicker.Text = "FAVORITE ERA";
            Slide3Decade.Text = string.IsNullOrWhiteSpace(r.FavoriteDecadeLabel) ? "—" : r.FavoriteDecadeLabel;
        }

        // Slide 4: #1 Anime / Manga & Top 5 with mini-posters
        Slide4Kicker.Text = mangaOnly
            ? (r.IsYearFiltered ? "YOUR MANGA OF THE YEAR" : "YOUR #1 MANGA")
            : (r.IsYearFiltered ? "YOUR ANIME OF THE YEAR" : "YOUR #1 ANIME");
        if (primaryEntries.Count > 0)
        {
            var top = primaryEntries[0];
            Slide4TopTitle.Text = top.Title ?? (mangaOnly ? "Your #1 Manga" : "Your #1 Anime");
            var unit = mangaOnly ? "ch" : "eps";
            Slide4TopMeta.Text = top.Score > 0 ? $"★ {top.Score:0.#} · {top.Episodes} {unit}" : $"{top.Episodes} {unit}";
            if (!string.IsNullOrWhiteSpace(top.ImgUrl))
            {
                Slide4Poster.Source = BuildCachedImageSource(top.ImgUrl);
                BackdropPoster.Source = BuildCachedImageSource(top.ImgUrl);
            }
        }
        else
        {
            Slide4TopTitle.Text = mangaOnly ? "No manga logged yet" : "No anime logged yet";
            Slide4TopMeta.Text = string.Empty;
        }

        Slide4Top5Stack.Children.Clear();
        var unitShort = mangaOnly ? "ch" : "ep";
        for (int i = 0; i < Math.Min(5, primaryEntries.Count); i++)
        {
            var e = primaryEntries[i];
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection(
                    new ColumnDefinition(new GridLength(30)),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)),
                ColumnSpacing = 10
            };
            var thumbBorder = new Border
            {
                WidthRequest = 28,
                HeightRequest = 40,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 }
            };
            if (!string.IsNullOrWhiteSpace(e.ImgUrl))
                thumbBorder.Content = new Image { Source = BuildCachedImageSource(e.ImgUrl), Aspect = Aspect.AspectFill };
            row.Add(thumbBorder, 0);
            row.Add(new Label
            {
                Text = $"{i + 1}. {e.Title}",
                FontFamily = "InterSemiBold",
                FontSize = 13,
                TextColor = Colors.White,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalOptions = LayoutOptions.Center
            }, 1);
            row.Add(new Label
            {
                Text = e.Score > 0 ? $"★ {e.Score:0.#}" : $"{e.Episodes} {unitShort}",
                FontFamily = "InterBold",
                FontSize = 12,
                TextColor = ThemeService.CurrentAccent,
                VerticalOptions = LayoutOptions.Center
            }, 2);
            Slide4Top5Stack.Children.Add(row);
        }

        // Slide 5: Persona, Bias, Hidden Gem & Hot Take
        Slide5Kicker.Text = mangaOnly ? "YOUR READER PERSONA" : "YOUR ANIME PERSONA";
        Slide5Persona.Text = (r.PersonaTitle ?? "The Explorer").ToUpperInvariant();
        Slide5Tagline.Text = r.PersonaTagline ?? "Always chasing the next great story.";
        if (mangaOnly)
        {
            Slide5MeanScore.Text = r.MangaMeanScore > 0 ? r.MangaMeanScore.ToString("0.00") : "—";
            Slide5BiasLabel.Text = r.MangaScoredCount > 0 ? $"{r.MangaScoredCount} RATED" : "MEAN SCORE";
            Slide5Tens.Text = r.MangaTensCount.ToString("N0");
            Slide5GemCard.IsVisible = false;
            Slide5HotCard.IsVisible = false;
        }
        else
        {
            Slide5MeanScore.Text = r.MeanScore > 0 ? r.MeanScore.ToString("0.00") : "—";
            Slide5BiasLabel.Text = r.CommunityMeanScore > 0
                ? $"{(r.CommunityBias >= 0 ? "+" : "")}{r.CommunityBias:0.00} VS MAL"
                : "MEAN SCORE";
            Slide5Tens.Text = r.TensCount.ToString("N0");

            Slide5GemCard.IsVisible = r.HiddenGem != null;
            if (r.HiddenGem != null)
                Slide5GemText.Text = $"{r.HiddenGem.Title} (You {r.HiddenGem.MyScore:0.#} vs MAL {r.HiddenGem.GlobalScore:0.00})";

            Slide5HotCard.IsVisible = r.HotTake != null;
            if (r.HotTake != null)
                Slide5HotText.Text = $"{r.HotTake.Title} (You {r.HotTake.MyScore:0.#} vs MAL {r.HotTake.GlobalScore:0.00})";
        }

        // Slide 6: Rhythm & Manga
        Slide6Kicker.Text = mangaOnly ? "YOUR READING RHYTHM" : "YOUR WATCHING RHYTHM";
        Slide6Streak.Text = $"{r.LongestStreakDays} DAYS";
        Slide6Sub.Text = $"Longest streak · {r.ActiveDaysCount} active days";
        Slide6PeakMonth.Text = string.IsNullOrWhiteSpace(r.PeakMonthLabel) ? "—" : r.PeakMonthLabel;
        Slide6PeakDay.Text = string.IsNullOrWhiteSpace(r.PeakWeekdayLabel) ? "—" : r.PeakWeekdayLabel;
        if (!r.HasManga)
        {
            Slide6MangaHero.Text = "No manga logged";
            Slide6TopManga.Text = r.IsYearFiltered ? $"No manga activity in {r.Year}" : "Add manga to track reading stats";
        }
        else
        {
            Slide6MangaHero.Text = r.TotalChapters > 0
                ? $"{r.TotalChapters:N0} chapters ({r.TotalManga} series)"
                : (r.TotalVolumes > 0 ? $"{r.TotalVolumes:N0} volumes ({r.TotalManga} series)" : $"{r.TotalManga} manga series");
            Slide6TopManga.Text = string.IsNullOrWhiteSpace(r.TopMangaTitle) ? "No manga rated yet" : $"Top Manga: {r.TopMangaTitle}";
        }

        // Slide 7: Final Recap shareable visual card
        Slide7Title.Text = r.IsYearFiltered
            ? $"@{r.UserName}'s {r.Year} Recap"
            : $"@{r.UserName}'s All-Time Recap";
        if (primaryEntries.Count > 0 && !string.IsNullOrWhiteSpace(primaryEntries[0].ImgUrl))
            Slide7Poster.Source = BuildCachedImageSource(primaryEntries[0].ImgUrl);
        Slide7CardKicker.Text = mangaOnly ? "TOP MANGA" : "TOP ANIME";
        Slide7TopTitle.Text = primaryEntries.Count > 0 ? primaryEntries[0].Title : "—";
        Slide7PersonaLabel.Text = string.IsNullOrWhiteSpace(r.PersonaTitle) ? string.Empty : r.PersonaTitle;
        if (mangaOnly)
        {
            Slide7Stat1Val.Text = r.TotalChapters.ToString("N0");
            Slide7Stat1Lbl.Text = "CHAPTERS";
            Slide7Stat2Val.Text = r.TotalVolumes.ToString("N0");
            Slide7Stat2Lbl.Text = "VOLUMES";
            Slide7Stat3Val.Text = primaryGenres.Count > 0 ? primaryGenres[0].Label : "—";
            Slide7Stat3Lbl.Text = "TOP GENRE";
            Slide7Stat4Val.Text = r.CompletedManga.ToString("N0");
            Slide7Stat4Lbl.Text = "COMPLETED";
        }
        else
        {
            Slide7Stat1Val.Text = r.EstimatedHours.ToString("N0");
            Slide7Stat1Lbl.Text = "HOURS";
            Slide7Stat2Val.Text = r.TotalEpisodes.ToString("N0");
            Slide7Stat2Lbl.Text = "EPISODES";
            Slide7Stat3Val.Text = r.TopGenres.Count > 0 ? r.TopGenres[0].Label : "—";
            Slide7Stat3Lbl.Text = "TOP GENRE";
            Slide7Stat4Val.Text = !string.IsNullOrWhiteSpace(r.TopStudioLabel) ? r.TopStudioLabel : "—";
            Slide7Stat4Lbl.Text = "TOP STUDIO";
        }

        ShareVideoButton.IsEnabled = !r.IsEmpty;
        ShareRecapButton.IsEnabled = !r.IsEmpty;
        ShareAllSlidesButton.IsEnabled = !r.IsEmpty;
        ShareVideoButton.Opacity = r.IsEmpty ? 0.45 : 1.0;
        ShareRecapButton.Opacity = r.IsEmpty ? 0.45 : 1.0;
        ShareAllSlidesButton.Opacity = r.IsEmpty ? 0.45 : 1.0;
    }

    /// <summary>
    ///     Pre-resolves and caches the top anime theme audio (.ogg) in the background so opening
    ///     Wrapped plays immediately from local disk without stalling on a.animethemes.moe.
    /// </summary>
    public static Task PreloadThemeAudioAsync(LocalStatsReport report)
    {
        if (report == null || report.TopRatedEntries == null || report.TopRatedEntries.Count == 0)
            return Task.CompletedTask;

        return Task.Run(async () =>
        {
            try
            {
                var (picked, directUrl, _) = await ResolveThemeCandidateAsync(report, allowFallback: false).ConfigureAwait(false);
                if (picked != null && !string.IsNullOrWhiteSpace(directUrl))
                    await EnsureLocalAudioFileAsync(picked.MalId, directUrl).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLog.Warn("WrappedPage", "PreloadThemeAudioAsync failed: " + ex.Message);
            }
        });
    }

    private static async Task<(TopAnimeEntry Picked, string DirectUrl, ThemeResolution Fallback)> ResolveThemeCandidateAsync(
        LocalStatsReport report,
        bool allowFallback)
    {
        var candidates = report.TopRatedEntries
            .Take(5)
            .Where(c => c.MalId > 0)
            .ToList();

        foreach (var candidate in candidates)
        {
            try
            {
                var lookup = await AnimeThemesHelper.GetThemesDetailedAsync(candidate.MalId).ConfigureAwait(false);
                var themes = lookup?.Themes;
                if (themes != null && themes.Count > 0)
                {
                    var op = themes
                        .Where(t => !string.IsNullOrWhiteSpace(t.AudioUrl) || !string.IsNullOrWhiteSpace(t.Url))
                        .OrderByDescending(t => string.Equals(t.Type, "OP", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(t => t.Sequence)
                        .ThenByDescending(t => !string.IsNullOrWhiteSpace(t.AudioUrl))
                        .ThenBy(t => t.Size > 0 ? t.Size : long.MaxValue)
                        .FirstOrDefault();
                    if (op != null)
                        return (candidate, !string.IsNullOrWhiteSpace(op.AudioUrl) ? op.AudioUrl : op.Url, null);
                }
            }
            catch { }
        }

        if (allowFallback)
        {
            foreach (var candidate in candidates)
            {
                try
                {
                    var req = new ThemeRequest(candidate.MalId, IsOpening: true, Sequence: 1, Query: $"{candidate.Title} OP 1", Song: null, Text: $"{candidate.Title} OP 1");
                    var res = await ThemeVideoResolver.ResolveAsync(req).ConfigureAwait(false);
                    if (res != null && !string.IsNullOrWhiteSpace(res.Url))
                        return (candidate, null, res);
                }
                catch { }
            }
        }

        return (null, null, null);
    }

    private async Task StartTopAnimeThemeAsync()
    {
        try
        {
            if (_report.TopRatedEntries.Count == 0)
            {
                MainThread.BeginInvokeOnMainThread(() => NowPlayingLabel.Text = string.Empty);
                return;
            }

            var (picked, directThemeUrl, fallbackRes) = await ResolveThemeCandidateAsync(_report, allowFallback: true).ConfigureAwait(false);

            if (picked == null || (string.IsNullOrWhiteSpace(directThemeUrl) && fallbackRes == null))
            {
                MainThread.BeginInvokeOnMainThread(() => NowPlayingLabel.Text = string.Empty);
                return;
            }

            string localAudioPath = null;
            if (!string.IsNullOrWhiteSpace(directThemeUrl))
            {
                localAudioPath = await EnsureLocalAudioFileAsync(picked.MalId, directThemeUrl).ConfigureAwait(false);
                if (_audioStopped)
                    return;
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_audioStopped)
                    return;
                _directThemeUrl = directThemeUrl;
                NowPlayingLabel.Text = $"♪ {picked.Title} — OP 1";
                if (!string.IsNullOrWhiteSpace(directThemeUrl))
                {
                    StartNativeAudio(localAudioPath ?? directThemeUrl);
                }
                else if (fallbackRes != null)
                {
                    _pendingYoutubeUrl = fallbackRes.Url;
                    ThemeAudioWebView.Source = VideoWebViewHelper.BuildSource(fallbackRes.Url, autoplay: true);
                }
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "StartTopAnimeThemeAsync failed: " + ex.Message);
        }
    }

    private static Task<string> EnsureLocalAudioFileAsync(int malId, string url)
    {
        var ext = url.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? ".ogg" : ".webm";
        var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"wrapped_theme_{malId}{ext}");
        if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 32 * 1024)
            return Task.FromResult(path);

        return InFlightAudioDownloads.GetOrAdd(malId, _ => DownloadAudioCoreAsync(malId, url, path));
    }

    private static async Task<string> DownloadAudioCoreAsync(int malId, string url, string path)
    {
        try
        {
            var bytes = await AudioHttpClient.GetByteArrayAsync(url).ConfigureAwait(false);
            if (bytes == null || bytes.Length < 1024)
                return null;

            var tmp = path + ".tmp";
            await System.IO.File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            System.IO.File.Move(tmp, path, overwrite: true);
            return path;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "Audio cache download failed, streaming directly: " + ex.Message);
            return null;
        }
        finally
        {
            InFlightAudioDownloads.TryRemove(malId, out _);
        }
    }

    private void EnsureYoutubeGestureStart()
    {
        if (_youtubeStarted || string.IsNullOrWhiteSpace(_pendingYoutubeUrl))
            return;
        _youtubeStarted = true;
        try
        {
            _ = ThemeAudioWebView.EvaluateJavaScriptAsync(
                "var f=document.querySelector('iframe');if(f&&f.contentWindow)f.contentWindow.postMessage('{\"event\":\"command\",\"func\":\"playVideo\"}','*');");
        }
        catch { }
    }

    private void StartNativeAudio(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
#if ANDROID
        try
        {
            ReleasePlayers();
            var player = new Android.Media.MediaPlayer();
            player.Looping = true;
            player.SetAudioAttributes(new Android.Media.AudioAttributes.Builder()
                .SetContentType(Android.Media.AudioContentType.Music)
                .SetUsage(Android.Media.AudioUsageKind.Media)
                .Build());
            player.Prepared += (_, _) =>
            {
                try
                {
                    if (_audioStopped) return;
                    if (_muted) player.SetVolume(0f, 0f);
                    player.Start();
                }
                catch { }
            };
            player.SetDataSource(url);
            player.PrepareAsync();
            _androidPlayer = player;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "Android MediaPlayer failed: " + ex.Message);
        }
#elif WINDOWS
        try
        {
            ReleasePlayers();
            var player = new Windows.Media.Playback.MediaPlayer
            {
                IsLoopingEnabled = true,
                IsMuted = _muted,
                Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(url))
            };
            player.Play();
            _windowsPlayer = player;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "Windows MediaPlayer failed: " + ex.Message);
        }
#endif
    }

    private void StopThemeAudio()
    {
        _audioStopped = true;
        ReleasePlayers();
    }

    private void ReleasePlayers()
    {
#if ANDROID
        try
        {
            if (_androidPlayer != null)
            {
                if (_androidPlayer.IsPlaying)
                    _androidPlayer.Stop();
                _androidPlayer.Release();
                _androidPlayer.Dispose();
                _androidPlayer = null;
            }
        }
        catch { }
#elif WINDOWS
        try
        {
            _windowsPlayer?.Pause();
            _windowsPlayer?.Dispose();
            _windowsPlayer = null;
        }
        catch { }
#endif
        try
        {
            ThemeAudioWebView.Source = new HtmlWebViewSource { Html = "<html></html>" };
        }
        catch { }
    }

    private async void OnToggleMuteTapped(object sender, TappedEventArgs e)
    {
        EnsureYoutubeGestureStart();
        _muted = !_muted;
        MuteIconLabel.Text = _muted ? "\uf026" : "\uf028";
#if ANDROID
        try { _androidPlayer?.SetVolume(_muted ? 0f : 1f, _muted ? 0f : 1f); } catch { }
#elif WINDOWS
        try { if (_windowsPlayer != null) _windowsPlayer.IsMuted = _muted; } catch { }
#endif
        try
        {
            var js = _muted
                ? "document.querySelectorAll('video,audio').forEach(e=>e.muted=true);"
                : "document.querySelectorAll('video,audio').forEach(e=>{e.muted=false;e.play().catch(()=>{});});";
            await ThemeAudioWebView.EvaluateJavaScriptAsync(js);
        }
        catch { }
    }

    private void OnTogglePauseTapped(object sender, TappedEventArgs e)
    {
        _paused = !_paused;
        PauseIconLabel.Text = _paused ? "\uf04b" : "\uf04c";
        BoxView[] segFills = { SegFill0, SegFill1, SegFill2, SegFill3, SegFill4, SegFill5, SegFill6, SegFill7 };
        var currentFill = segFills[_slideIndex];
        if (_paused)
        {
            _storyCts?.Cancel();
            currentFill.CancelAnimations();
            BackdropPoster.CancelAnimations();
        }
        else
        {
            _storyCts?.Cancel();
            _storyCts = new CancellationTokenSource();
            var remaining = Math.Max(100u, (uint)(SlideDurationMs * (1.0 - Math.Clamp(currentFill.ScaleX, 0.0, 1.0))));
            _ = BackdropPoster.ScaleToAsync(1.07, remaining, Easing.Linear);
            _ = RunStoryProgressAsync(currentFill, _slideIndex, _storyCts.Token, remaining);
        }
    }

    private void ShowSlide(int index)
    {
        if (index < 0) index = 0;
        if (index >= TotalSlides) index = TotalSlides - 1;
        int prevIndex = _slideIndex;
        _slideIndex = index;

        _storyCts?.Cancel();
        _storyCts = new CancellationTokenSource();
        var token = _storyCts.Token;
        _paused = false;
        PauseIconLabel.Text = "\uf04c";

        VerticalStackLayout[] slides = { Slide0, Slide1, Slide2, Slide3, Slide4, Slide5, Slide6, Slide7 };
        BoxView[] segFills = { SegFill0, SegFill1, SegFill2, SegFill3, SegFill4, SegFill5, SegFill6, SegFill7 };

        for (int i = 0; i < TotalSlides; i++)
        {
            segFills[i].CancelAnimations();
            segFills[i].ScaleX = i < index ? 1.0 : 0.0;
        }

        // Smooth exit fade on previous slide instead of instant cut
        if (prevIndex != index && prevIndex >= 0 && prevIndex < TotalSlides && slides[prevIndex].IsVisible)
        {
            var outgoing = slides[prevIndex];
            _ = outgoing.FadeToAsync(0, 140, Easing.CubicIn).ContinueWith(_ =>
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_slideIndex != prevIndex)
                        outgoing.IsVisible = false;
                }));
        }
        for (int i = 0; i < TotalSlides; i++)
        {
            if (i != index && i != prevIndex)
                slides[i].IsVisible = false;
        }
        slides[index].Opacity = 1;
        slides[index].IsVisible = true;

        var entries = (!_report.HasAnime && _report.HasManga) ? _report.TopMangaEntries : _report.TopRatedEntries;
        if (entries.Count > 0)
        {
            var posterIdx = index % Math.Min(5, entries.Count);
            var url = entries[posterIdx].ImgUrl;
            if (!string.IsNullOrWhiteSpace(url) && !string.Equals(_lastBackdropUrl, url, StringComparison.Ordinal))
            {
                _lastBackdropUrl = url;
                BackdropPoster.Source = BuildCachedImageSource(url);
                BackdropPoster.Opacity = 0.25;
                _ = BackdropPoster.FadeToAsync(0.65, 520, Easing.CubicOut);
            }
        }
        // Subtle Ken Burns slow zoom while the slide plays
        BackdropPoster.CancelAnimations();
        BackdropPoster.Scale = 1.0;
        _ = BackdropPoster.ScaleToAsync(1.07, SlideDurationMs, Easing.Linear);

        var pal = SlidePalettes[index];
        SlideBgBrush.GradientStops.Clear();
        SlideBgBrush.GradientStops.Add(new GradientStop(pal.C1, 0f));
        SlideBgBrush.GradientStops.Add(new GradientStop(pal.C2, 0.5f));
        SlideBgBrush.GradientStops.Add(new GradientStop(pal.C3, 1f));

        var orb = OrbPresets[index];
        OrbTopStop.Color = index == 0 ? ThemeService.CurrentAccent : orb.Top;
        OrbBottomStop.Color = orb.Bottom;
        _ = OrbTop.TranslateToAsync(orb.TopX, orb.TopY, 900, Easing.CubicOut);
        _ = OrbBottom.TranslateToAsync(orb.BotX, orb.BotY, 900, Easing.CubicOut);

        SlideCounterLabel.Text = $"{index + 1} / {TotalSlides}";

        _ = AnimateSlideEntranceAsync(slides[index], _slideDirection, token);
        _ = AnimateSlideSpecificsAsync(index, token);
        _ = RunStoryProgressAsync(segFills[index], index, token, SlideDurationMs);
    }

    private async Task AnimateSlideSpecificsAsync(int index, CancellationToken token)
    {
        try
        {
            bool mangaOnly = !_report.HasAnime && _report.HasManga;
            if (index == 1 && !_report.IsEmpty)
            {
                int target = mangaOnly ? _report.TotalChapters : _report.EstimatedHours;
                string suffix = mangaOnly ? " CH." : " HOURS";
                if (target > 0)
                    await CountUpLabelAsync(Slide1Hours, target, suffix, 1100, token);
            }
            else if (index == 2 && _genreBars.Count > 0)
            {
                foreach (var (bar, target) in _genreBars)
                {
                    if (token.IsCancellationRequested) return;
                    bar.Progress = 0;
                    _ = bar.ProgressTo(target, 850, Easing.CubicOut);
                    await Task.Delay(85, token).ConfigureAwait(true);
                }
            }
            else if (index == 6 && _report.LongestStreakDays > 0)
            {
                await CountUpLabelAsync(Slide6Streak, _report.LongestStreakDays, " DAYS", 950, token);
            }
        }
        catch (TaskCanceledException) { }
    }

    private static async Task CountUpLabelAsync(Label label, int target, string suffix, int durationMs, CancellationToken token)
    {
        const int steps = 28;
        int delay = Math.Max(16, durationMs / steps);
        for (int s = 1; s <= steps; s++)
        {
            if (token.IsCancellationRequested) return;
            double t = (double)s / steps;
            double eased = 1.0 - Math.Pow(1.0 - t, 3);
            int val = (int)Math.Round(target * eased);
            label.Text = $"{val:N0}{suffix}";
            await Task.Delay(delay, token).ConfigureAwait(true);
        }
        label.Text = $"{target:N0}{suffix}";
    }

    private static async Task AnimateSlideEntranceAsync(VerticalStackLayout slide, int direction, CancellationToken token)
    {
        try
        {
            double startX = direction >= 0 ? 24 : -24;
            foreach (var child in slide.Children)
            {
                if (child is VisualElement ve)
                {
                    ve.Opacity = 0;
                    ve.TranslationX = startX;
                    ve.TranslationY = 18;
                    ve.Scale = 0.97;
                }
            }

            foreach (var child in slide.Children)
            {
                if (token.IsCancellationRequested)
                    return;
                if (child is VisualElement ve)
                {
                    _ = ve.FadeToAsync(1, 440, Easing.CubicOut);
                    _ = ve.TranslateToAsync(0, 0, 480, Easing.CubicOut);
                    _ = ve.ScaleToAsync(1, 520, Easing.CubicOut);
                    await Task.Delay(95, token).ConfigureAwait(true);
                }
            }
        }
        catch (TaskCanceledException) { }
    }

    private async Task RunStoryProgressAsync(BoxView fill, int slideIdx, CancellationToken token, uint durationMs)
    {
        try
        {
            _ = fill.ScaleXToAsync(1.0, durationMs, Easing.Linear);
            await Task.Delay((int)durationMs, token).ConfigureAwait(true);
            if (!token.IsCancellationRequested && !_paused && slideIdx < TotalSlides - 1)
                ShowSlide(slideIdx + 1);
        }
        catch (TaskCanceledException) { }
    }

    private void OnPrevSlideTapped(object sender, TappedEventArgs e)
    {
        EnsureYoutubeGestureStart();
        if (_slideIndex > 0)
        {
            _slideDirection = -1;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
            ShowSlide(_slideIndex - 1);
        }
    }

    private void OnNextSlideTapped(object sender, TappedEventArgs e)
    {
        EnsureYoutubeGestureStart();
        if (_slideIndex < TotalSlides - 1)
        {
            _slideDirection = 1;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
            ShowSlide(_slideIndex + 1);
        }
    }

    private async void OnShareVideoClicked(object sender, EventArgs e)
    {
        _storyCts?.Cancel();
        try
        {
            ShareVideoButton.IsEnabled = false;
            ShareVideoButton.Text = "Encoding 1080p MP4...";
            var mp4Path = await WrappedVideoExporter.ExportMp4Async(_report, _directThemeUrl);
            if (!string.IsNullOrEmpty(mp4Path))
            {
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = $"MAL+ {_report.Year} Recap Video",
                    File = new ShareFile(mp4Path)
                });
            }
            else
            {
                var pngPath = await WrappedCardRenderer.RenderWrappedCardAsync(_report);
                if (!string.IsNullOrEmpty(pngPath))
                {
                    await Share.Default.RequestAsync(new ShareFileRequest
                    {
                        Title = $"MAL+ Recap {_report.Year}",
                        File = new ShareFile(pngPath)
                    });
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "OnShareVideoClicked failed: " + ex.Message);
        }
        finally
        {
            ShareVideoButton.IsEnabled = true;
            ShareVideoButton.Text = "Share Video Recap (1080p MP4)";
        }
    }

    private async void OnShareRecapClicked(object sender, EventArgs e)
    {
        _storyCts?.Cancel();
        try
        {
            ShareRecapButton.IsEnabled = false;
            ShareRecapButton.Text = "Rendering poster...";
            var path = await WrappedCardRenderer.RenderWrappedCardAsync(_report);
            if (!string.IsNullOrEmpty(path))
            {
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = $"MAL+ Recap {_report.Year}",
                    File = new ShareFile(path)
                });
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "OnShareRecapClicked failed: " + ex.Message);
        }
        finally
        {
            ShareRecapButton.IsEnabled = true;
            ShareRecapButton.Text = "Share Recap Poster";
        }
    }

    private async void OnShareAllSlidesClicked(object sender, EventArgs e)
    {
        _storyCts?.Cancel();
        try
        {
            ShareAllSlidesButton.IsEnabled = false;
            ShareAllSlidesButton.Text = "Rendering 8 slides...";
            var paths = await WrappedCardRenderer.RenderAllSlidesAsync(_report);
            if (paths != null && paths.Count > 0)
            {
                var files = new System.Collections.Generic.List<ShareFile>();
                foreach (var p in paths)
                    files.Add(new ShareFile(p));

                await Share.Default.RequestAsync(new ShareMultipleFilesRequest
                {
                    Title = $"MAL+ {_report.Year} Recap",
                    Files = files
                });
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "OnShareAllSlidesClicked failed: " + ex.Message);
        }
        finally
        {
            ShareAllSlidesButton.IsEnabled = true;
            ShareAllSlidesButton.Text = "Share All 8 Slides";
        }
    }

    private async Task RefreshReportAsync()
    {
        try
        {
            int? year = _report != null && _report.IsYearFiltered ? _report.Year : null;
            int prevTopId = _report?.TopRatedEntries?.FirstOrDefault()?.MalId ?? 0;
            var fresh = await LocalStatsCalculator.ComputeAsync(year, forceRefresh: true);
            if (fresh == null || _audioStopped)
                return;

            _report = fresh;
            _lastBackdropUrl = null;
            BindReport();
            ShowSlide(_slideIndex);

            int newTopId = _report.TopRatedEntries?.FirstOrDefault()?.MalId ?? 0;
            if (newTopId != prevTopId)
            {
                _youtubeStarted = false;
                _pendingYoutubeUrl = null;
                _directThemeUrl = null;
                ReleasePlayers();
                _ = StartTopAnimeThemeAsync();
            }

            ResourceLocator.SnackbarProvider?.ShowText("Wrapped updated");
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedPage", "RefreshReportAsync failed: " + ex.Message);
        }
    }
}
