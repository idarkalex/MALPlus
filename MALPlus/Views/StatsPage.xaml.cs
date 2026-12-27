using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Services;
using MALPlus.XShared.BL;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace MALPlus.Views;

public partial class StatsPage : ContentPage, IPullToRefreshHost
{
    private LocalStatsReport _report;
    private int? _selectedYear;

    public PullToRefreshIndicator PullRefreshHost => PullRefresh;

    public StatsPage()
    {
        InitializeComponent();
        PullRefresh?.Attach(StatsScroll, RefreshFromPullAsync, topInsetProvider: () => 0);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_report != null && (_report.TotalAnime > 0 || _report.TotalManga > 0))
            return;

        await LoadStatsAsync(_selectedYear, forceRefresh: false);
    }

    private async Task<bool> LoadStatsAsync(int? year, bool forceRefresh, bool fromPullRefresh = false)
    {
        bool succeeded = false;
        try
        {
            if (!fromPullRefresh)
            {
                LoadingIndicator.IsVisible = true;
                EmptyStateCard.IsVisible = false;
                ContentStack.IsVisible = false;
            }

            _selectedYear = year;
            _report = await LocalStatsCalculator.ComputeAsync(year, forceRefresh);
            if (_report != null && !_report.IsEmpty)
                _ = WrappedPage.PreloadThemeAudioAsync(_report);
            BuildScopeChips(_report);
            BindReport(_report);
            succeeded = true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("StatsPage", "ComputeAsync failed: " + ex.Message);
        }
        finally
        {
            LoadingIndicator.IsVisible = false;
            bool isEmpty = _report == null || _report.IsEmpty;
            EmptyStateCard.IsVisible = isEmpty;
            ContentStack.IsVisible = !isEmpty;
        }
        return succeeded;
    }

    private async Task RefreshFromPullAsync()
    {
        if (await LoadStatsAsync(_selectedYear, forceRefresh: true, fromPullRefresh: true))
            ResourceLocator.SnackbarProvider?.ShowText("Stats updated");
    }

    private void BuildScopeChips(LocalStatsReport r)
    {
        ScopeChipsStack.Children.Clear();
        var scopes = new List<(int? Year, string Label)> { (null, "All-Time") };
        if (r?.AvailableYears != null)
        {
            foreach (var y in r.AvailableYears)
                scopes.Add((y, y.ToString()));
        }

        foreach (var scope in scopes)
        {
            bool selected = _selectedYear == scope.Year;
            var btn = new Button
            {
                Text = scope.Label,
                HeightRequest = 32,
                Padding = new Thickness(14, 0),
                FontSize = 12,
                FontFamily = selected ? "InterBold" : "InterMedium",
                CornerRadius = 16
            };
            TabChipHelper.ApplyStyle(btn, selected);
            btn.Clicked += async (_, _) =>
            {
                if (_selectedYear == scope.Year) return;
                await LoadStatsAsync(scope.Year, forceRefresh: false);
            };
            ScopeChipsStack.Children.Add(btn);
        }
    }

    private static Color GetThemeColor(string key, Color fallback)
    {
        if (Application.Current?.Resources != null &&
            Application.Current.Resources.TryGetValue(key, out var val) &&
            val is Color c)
            return c;
        return fallback;
    }

    private void BindReport(LocalStatsReport r)
    {
        if (r == null)
            return;

        var scopePrefix = r.IsYearFiltered ? $"{r.Year} · " : "All-Time · ";
        var countsPart = r.IsEmpty
            ? "Empty"
            : r.HasAnime && r.HasManga
                ? $"{r.TotalAnime} anime · {r.TotalManga} manga"
                : r.HasAnime
                    ? $"{r.TotalAnime} anime"
                    : $"{r.TotalManga} manga";
        SubtitleLabel.Text = $"{scopePrefix}{countsPart}";
        OpenRecapButton.Text = r.IsYearFiltered ? $"{r.Year} Wrapped" : "Wrapped";
        OpenRecapButton.IsEnabled = !r.IsEmpty;
        OpenRecapButton.Opacity = r.IsEmpty ? 0.45 : 1.0;

        if (r.IsEmpty)
        {
            EmptyStateTitle.Text = r.IsYearFiltered
                ? $"No activity in {r.Year}"
                : "No library data yet";
            EmptyStateMessage.Text = r.IsYearFiltered
                ? "No anime or manga entries matched this year based on finish, start, or last-updated dates."
                : "Add anime or manga to your list to unlock stats and your Wrapped recap.";
            EmptySwitchAllTimeButton.IsVisible = r.IsYearFiltered;
            return;
        }

        bool mangaOnly = !r.HasAnime && r.HasManga;
        var textColor = GetThemeColor("BrushText", Colors.White);
        var secondaryColor = GetThemeColor("BrushTextSecondary", Color.FromArgb("#99FFFFFF"));

        if (mangaOnly)
        {
            EpisodesValueLabel.Text = r.TotalChapters.ToString("N0");
            EpisodesCaptionLabel.Text = "Chapters read";
            HoursValueLabel.Text = r.TotalVolumes.ToString("N0");
            HoursSubtitleLabel.Text = "Volumes read";
            CompletedValueLabel.Text = r.CompletedManga.ToString("N0");
            CompletedCaptionLabel.Text = "Completed manga";
            MeanScoreValueLabel.Text = r.MangaMeanScore > 0 ? r.MangaMeanScore.ToString("0.00") : "—";
            MeanScoreCaptionLabel.Text = "Mean score";
            CommunityBiasLabel.Text = r.MangaScoredCount > 0 ? $"{r.MangaScoredCount} rated" : string.Empty;
            CommunityBiasLabel.IsVisible = r.MangaScoredCount > 0;

            CompletionRateLabel.Text = (r.CompletedManga + r.DroppedManga) > 0 ? $"{r.MangaCompletionRatePercent}%" : "—";
            OnHoldValueLabel.Text = r.OnHoldManga.ToString("N0");
            RewatchedValueLabel.Text = r.ReadingManga.ToString("N0");
            ThirdSummaryCaptionLabel.Text = "Reading";
            MangaStatsCard.IsVisible = false;
        }
        else
        {
            EpisodesValueLabel.Text = r.TotalEpisodes.ToString("N0");
            EpisodesCaptionLabel.Text = "Episodes watched";
            HoursValueLabel.Text = $"{r.EstimatedHours:N0} h";
            HoursSubtitleLabel.Text = r.IsFullyExactWatchTime
                ? $"Watch time · {r.EstimatedDays:0.#} d"
                : $"Est. watch time · {r.EstimatedDays:0.#} d";
            CompletedValueLabel.Text = r.CompletedAnime.ToString("N0");
            CompletedCaptionLabel.Text = "Completed anime";
            MeanScoreValueLabel.Text = r.MeanScore > 0 ? r.MeanScore.ToString("0.00") : "—";
            MeanScoreCaptionLabel.Text = "Mean score";
            if (r.CommunityMeanScore > 0 && r.MeanScore > 0)
            {
                var sign = r.CommunityBias >= 0 ? "+" : "";
                CommunityBiasLabel.Text = $"{sign}{r.CommunityBias:0.00} vs MAL ({r.CommunityMeanScore:0.00})";
                CommunityBiasLabel.IsVisible = true;
            }
            else
            {
                CommunityBiasLabel.Text = string.Empty;
                CommunityBiasLabel.IsVisible = false;
            }

            CompletionRateLabel.Text = (r.CompletedAnime + r.DroppedAnime) > 0 ? $"{r.CompletionRatePercent}%" : "—";
            OnHoldValueLabel.Text = r.OnHoldAnime.ToString("N0");
            RewatchedValueLabel.Text = r.RewatchedTotal.ToString("N0");
            ThirdSummaryCaptionLabel.Text = "Rewatches";

            MangaStatsCard.IsVisible = true;
            if (r.HasManga)
            {
                var volPart = r.TotalVolumes > 0 ? $" · {r.TotalVolumes:N0} vol" : string.Empty;
                var scorePart = r.MangaMeanScore > 0 ? $" · ★ {r.MangaMeanScore:0.00}" : string.Empty;
                MangaSummaryLabel.Text = $"{r.TotalManga} manga · {r.TotalChapters:N0} chapters{volPart}{scorePart}";
                MangaMetaLabel.Text = !string.IsNullOrWhiteSpace(r.TopMangaTitle)
                    ? $"Top: {r.TopMangaTitle}"
                    : $"{r.TotalManga} series";
                MangaMetaLabel.IsVisible = true;
            }
            else
            {
                MangaSummaryLabel.Text = "No manga logged";
                MangaMetaLabel.Text = r.IsYearFiltered
                    ? $"No manga activity recorded in {r.Year}"
                    : "Add manga to your list to track reading stats";
                MangaMetaLabel.IsVisible = true;
            }
        }

        YearEstimateNoteLabel.IsVisible = r.IsYearFiltered && r.YearFilterUsesUpdateFallback;
        if (YearEstimateNoteLabel.IsVisible)
        {
            YearEstimateNoteLabel.Text = $"Entries without finish/start dates on MAL are grouped by last-updated date for {r.Year}.";
        }

        // Hidden Gem & Hot Take
        HiddenGemCard.IsVisible = r.HiddenGem != null;
        if (r.HiddenGem != null)
        {
            HiddenGemTitle.Text = r.HiddenGem.Title;
            HiddenGemMeta.Text = $"{r.HiddenGem.MyScore:0.#} vs {r.HiddenGem.GlobalScore:0.00} (+{r.HiddenGem.Diff:0.0})";
        }
        HotTakeCard.IsVisible = r.HotTake != null;
        if (r.HotTake != null)
        {
            HotTakeTitle.Text = r.HotTake.Title;
            HotTakeMeta.Text = $"{r.HotTake.MyScore:0.#} vs {r.HotTake.GlobalScore:0.00} ({r.HotTake.Diff:0.0})";
        }
        if (HiddenGemCard.IsVisible && !HotTakeCard.IsVisible)
        {
            Grid.SetColumn(HiddenGemCard, 0);
            Grid.SetColumnSpan(HiddenGemCard, 2);
        }
        else if (!HiddenGemCard.IsVisible && HotTakeCard.IsVisible)
        {
            Grid.SetColumn(HotTakeCard, 0);
            Grid.SetColumnSpan(HotTakeCard, 2);
        }
        else
        {
            Grid.SetColumn(HiddenGemCard, 0);
            Grid.SetColumnSpan(HiddenGemCard, 1);
            Grid.SetColumn(HotTakeCard, 1);
            Grid.SetColumnSpan(HotTakeCard, 1);
        }
        CommunitySection.IsVisible = HiddenGemCard.IsVisible || HotTakeCard.IsVisible;

        // Top Genres bars (stacked label + count above full-width rounded bar)
        var genres = mangaOnly ? r.MangaTopGenres : r.TopGenres;
        GenresHeaderLabel.Text = mangaOnly ? "TOP MANGA GENRES" : "TOP GENRES";
        GenresStack.Children.Clear();
        GenresSection.IsVisible = genres.Count > 0;
        if (genres.Count > 0)
        {
            int maxG = Math.Max(1, genres.Max(g => g.Count));
            var trackColor = Color.FromArgb("#1FFFFFFF");
            foreach (var g in genres.Take(6))
            {
                double ratio = Math.Clamp((double)g.Count / maxG, 0.03, 1.0);
                var container = new VerticalStackLayout { Spacing = 5 };
                var topRow = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitionCollection(
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto)),
                    ColumnSpacing = 8
                };
                topRow.Add(new Label
                {
                    Text = g.Label,
                    FontFamily = "InterMedium",
                    FontSize = 13,
                    TextColor = textColor,
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    VerticalOptions = LayoutOptions.Center
                }, 0);
                topRow.Add(new Label
                {
                    Text = $"{g.Count} ({g.Percent}%)",
                    FontFamily = "InterSemiBold",
                    FontSize = 12,
                    TextColor = secondaryColor,
                    VerticalOptions = LayoutOptions.Center,
                    HorizontalTextAlignment = TextAlignment.End
                }, 1);

                var track = new Border
                {
                    HeightRequest = 6,
                    BackgroundColor = trackColor,
                    StrokeThickness = 0,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 3 },
                    Padding = 0
                };
                var barGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitionCollection(
                        new ColumnDefinition(new GridLength(ratio, GridUnitType.Star)),
                        new ColumnDefinition(new GridLength(Math.Max(0.0001, 1.0 - ratio), GridUnitType.Star)))
                };
                barGrid.Add(new BoxView
                {
                    Color = ThemeService.CurrentAccent,
                    CornerRadius = 3,
                    HeightRequest = 6
                }, 0);
                track.Content = barGrid;

                container.Add(topRow);
                container.Add(track);
                GenresStack.Children.Add(container);
            }
        }

        // Top Studios (anime only)
        StudiosStack.Children.Clear();
        StudiosSection.IsVisible = r.HasAnime && r.TopStudios.Count > 0;
        if (StudiosSection.IsVisible)
        {
            for (int i = 0; i < r.TopStudios.Count; i++)
            {
                var st = r.TopStudios[i];
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitionCollection(
                        new ColumnDefinition(new GridLength(28)),
                        new ColumnDefinition(GridLength.Star),
                        new ColumnDefinition(GridLength.Auto)),
                    ColumnSpacing = 8
                };
                row.Add(new Label { Text = $"#{i + 1}", FontFamily = "InterBold", FontSize = 13, TextColor = ThemeService.CurrentAccent, VerticalOptions = LayoutOptions.Center }, 0);
                row.Add(new Label { Text = st.Name, FontFamily = "InterSemiBold", FontSize = 13, TextColor = textColor, VerticalOptions = LayoutOptions.Center, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation }, 1);
                var meta = st.MeanScore > 0 ? $"{st.Count} titles · ★ {st.MeanScore:0.00}" : $"{st.Count} titles";
                row.Add(new Label { Text = meta, FontFamily = "Inter", FontSize = 12, TextColor = secondaryColor, VerticalOptions = LayoutOptions.Center }, 2);
                StudiosStack.Children.Add(row);
            }
        }

        // Release Decades & Favorite Season (anime only)
        DecadesSection.IsVisible = r.HasAnime && r.DecadeBreakdown.Count > 0;
        FavoriteSeasonLabel.IsVisible = r.HasAnime && !string.IsNullOrWhiteSpace(r.FavoriteSeasonLabel);
        if (FavoriteSeasonLabel.IsVisible)
            FavoriteSeasonLabel.Text = $"Fav season: {r.FavoriteSeasonLabel}";

        CurrentStreakLabel.Text = $"{r.CurrentStreakDays} d";
        LongestStreakLabel.Text = $"{r.LongestStreakDays} d";
        ActiveDaysLabel.Text = r.ActiveDaysCount.ToString("N0");
        bool pastYearHeatmap = r.IsYearFiltered && r.Year < DateTime.Today.Year;
        HeatmapCaptionLabel.Text = pastYearHeatmap
            ? $"{r.Year} library & history activity"
            : (r.IsYearFiltered ? $"{r.Year} · last 26 weeks of activity" : "Last 26 weeks of library & history activity");

        // Score distribution (anime scores, or manga scores when manga-only)
        var scores = mangaOnly ? r.MangaScoreCounts : r.ScoreCounts;
        int totalRated = scores != null ? scores.Skip(1).Sum() : 0;
        bool hasScores = totalRated > 0;
        ScoreHeaderLabel.Text = mangaOnly ? "MANGA SCORE DISTRIBUTION (1–10)" : "SCORE DISTRIBUTION (1–10)";
        ScoreCountLabel.Text = hasScores ? $"{totalRated} rated" : string.Empty;
        ScoreCountLabel.IsVisible = hasScores;
        ScoreChartCanvas.IsVisible = hasScores;
        ScoreEmptyLabel.IsVisible = !hasScores;

        // Formats & Sources (rendered as full-width bar rows so counts never truncate)
        FormatsGroup.IsVisible = r.FormatBreakdown.Count > 0;
        PopulateBarRows(FormatsStack, r.FormatBreakdown, textColor, secondaryColor);
        SourcesGroup.IsVisible = r.SourceBreakdown.Count > 0;
        PopulateBarRows(SourcesStack, r.SourceBreakdown, textColor, secondaryColor);
        FormatsSourcesDivider.IsVisible = FormatsGroup.IsVisible && SourcesGroup.IsVisible;
        FormatsSourcesSection.IsVisible = FormatsGroup.IsVisible || SourcesGroup.IsVisible;

        HeatmapCanvas.InvalidateSurface();
        if (hasScores) ScoreChartCanvas.InvalidateSurface();
        if (DecadesSection.IsVisible) DecadeChartCanvas.InvalidateSurface();
    }

    private static void PopulateBarRows(VerticalStackLayout stack, List<StatBucket> buckets, Color textColor, Color secondaryColor)
    {
        stack.Children.Clear();
        if (buckets == null || buckets.Count == 0)
            return;

        int maxCount = Math.Max(1, buckets.Max(b => b.Count));
        var trackColor = Color.FromArgb("#1FFFFFFF");
        foreach (var bucket in buckets)
        {
            double ratio = Math.Clamp((double)bucket.Count / maxCount, 0.03, 1.0);
            var container = new VerticalStackLayout { Spacing = 4 };
            var topRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection(
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)),
                ColumnSpacing = 8
            };
            topRow.Add(new Label
            {
                Text = bucket.Label,
                FontFamily = "InterMedium",
                FontSize = 13,
                TextColor = textColor,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalOptions = LayoutOptions.Center
            }, 0);
            topRow.Add(new Label
            {
                Text = bucket.Percent > 0 ? $"{bucket.Count} ({bucket.Percent}%)" : bucket.Count.ToString("N0"),
                FontFamily = "InterSemiBold",
                FontSize = 12,
                TextColor = secondaryColor,
                VerticalOptions = LayoutOptions.Center,
                HorizontalTextAlignment = TextAlignment.End
            }, 1);

            var track = new Border
            {
                HeightRequest = 6,
                BackgroundColor = trackColor,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 3 },
                Padding = 0
            };
            var barGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitionCollection(
                    new ColumnDefinition(new GridLength(ratio, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(Math.Max(0.0001, 1.0 - ratio), GridUnitType.Star)))
            };
            barGrid.Add(new BoxView
            {
                Color = ThemeService.CurrentAccent,
                CornerRadius = 3,
                HeightRequest = 6
            }, 0);
            track.Content = barGrid;

            container.Add(topRow);
            container.Add(track);
            stack.Children.Add(container);
        }
    }

    private void OnPaintDecadeChart(object sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_report == null || _report.DecadeBreakdown.Count == 0)
            return;

        float w = e.Info.Width;
        float h = e.Info.Height;
        int n = _report.DecadeBreakdown.Count;
        int maxCount = Math.Max(1, _report.DecadeBreakdown.Max(d => d.Count));

        var accent = ThemeService.CurrentAccent;
        var skAccent = new SKColor((byte)(accent.Red * 255), (byte)(accent.Green * 255), (byte)(accent.Blue * 255));
        using var barPaint = new SKPaint { Color = skAccent, IsAntialias = true };
        using var bgBarPaint = new SKPaint { Color = new SKColor(255, 255, 255, 22), IsAntialias = true };
        using var textPaint = new SKPaint { Color = new SKColor(210, 214, 222), IsAntialias = true };
        using var labelFont = new SKFont(SKTypeface.Default, Math.Max(14f, h * 0.092f));

        float slotW = w / n;
        float barW = Math.Min(90f, slotW * 0.56f);
        float bottomPad = Math.Max(22f, labelFont.Size + 12f);
        float topPad = Math.Max(22f, labelFont.Size + 12f);
        float usableH = Math.Max(10f, h - bottomPad - topPad);

        for (int i = 0; i < n; i++)
        {
            var b = _report.DecadeBreakdown[i];
            float cx = i * slotW + slotW / 2f;
            float bx = cx - barW / 2f;
            canvas.DrawRoundRect(new SKRoundRect(new SKRect(bx, topPad, bx + barW, topPad + usableH), 8f, 8f), bgBarPaint);

            if (b.Count > 0)
            {
                float barH = Math.Max(6f, usableH * b.Count / maxCount);
                float by = topPad + (usableH - barH);
                canvas.DrawRoundRect(new SKRoundRect(new SKRect(bx, by, bx + barW, topPad + usableH), 8f, 8f), barPaint);
                canvas.DrawText(b.Count.ToString(), cx, by - 6f, SKTextAlign.Center, labelFont, textPaint);
            }
            canvas.DrawText(b.Label, cx, h - 6f, SKTextAlign.Center, labelFont, textPaint);
        }
    }

    private void OnPaintHeatmap(object sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_report == null)
            return;

        bool pastYear = _report.IsYearFiltered && _report.Year < DateTime.Today.Year;
        int weeks = pastYear ? 53 : 26;
        const int rows = 7;
        float w = e.Info.Width;
        float h = e.Info.Height;
        float gap = pastYear ? Math.Max(2f, w * 0.003f) : Math.Max(3f, w * 0.006f);
        float cellW = (w - gap * (weeks - 1)) / weeks;
        float cellH = (h - gap * (rows - 1)) / rows;
        float size = Math.Min(cellW, cellH);
        float offsetX = (w - (size * weeks + gap * (weeks - 1))) / 2f;
        float offsetY = (h - (size * rows + gap * (rows - 1))) / 2f;

        var accent = ThemeService.CurrentAccent;
        var skAccent = new SKColor((byte)(accent.Red * 255), (byte)(accent.Green * 255), (byte)(accent.Blue * 255));

        DateTime rangeEnd;
        DateTime startDay;
        if (pastYear)
        {
            var jan1 = new DateTime(_report.Year, 1, 1);
            startDay = jan1.AddDays(-(int)jan1.DayOfWeek);
            rangeEnd = new DateTime(_report.Year, 12, 31);
        }
        else
        {
            rangeEnd = DateTime.Today;
            startDay = rangeEnd.AddDays(-((weeks - 1) * 7 + (int)rangeEnd.DayOfWeek));
        }
        int maxCount = _report.DailyActivity.Count > 0 ? Math.Max(1, _report.DailyActivity.Values.Max()) : 1;

        using var emptyPaint = new SKPaint { Color = new SKColor(255, 255, 255, 22), IsAntialias = true };
        using var fillPaint = new SKPaint { IsAntialias = true };

        for (int col = 0; col < weeks; col++)
        {
            for (int row = 0; row < rows; row++)
            {
                var day = startDay.AddDays(col * 7 + row);
                if (day > rangeEnd || (pastYear && day.Year < _report.Year))
                    continue;

                var x = offsetX + col * (size + gap);
                var y = offsetY + row * (size + gap);
                var rect = new SKRoundRect(new SKRect(x, y, x + size, y + size), 3f, 3f);

                if (_report.DailyActivity.TryGetValue(day, out var count) && count > 0)
                {
                    var ratio = Math.Min(1.0, (double)count / Math.Min(4, maxCount));
                    var alpha = (byte)(80 + ratio * 175);
                    fillPaint.Color = skAccent.WithAlpha(alpha);
                    canvas.DrawRoundRect(rect, fillPaint);
                }
                else
                {
                    canvas.DrawRoundRect(rect, emptyPaint);
                }
            }
        }
    }

    private void OnPaintScoreChart(object sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (_report == null)
            return;

        var scores = (!_report.HasAnime && _report.HasManga) ? _report.MangaScoreCounts : _report.ScoreCounts;
        if (scores == null)
            return;

        float w = e.Info.Width;
        float h = e.Info.Height;
        int maxCount = 1;
        for (int i = 1; i <= 10; i++)
            if (scores[i] > maxCount) maxCount = scores[i];

        var accent = ThemeService.CurrentAccent;
        var skAccent = new SKColor((byte)(accent.Red * 255), (byte)(accent.Green * 255), (byte)(accent.Blue * 255));

        using var barPaint = new SKPaint { Color = skAccent, IsAntialias = true };
        using var bgBarPaint = new SKPaint { Color = new SKColor(255, 255, 255, 22), IsAntialias = true };
        using var textPaint = new SKPaint { Color = new SKColor(210, 214, 222), IsAntialias = true };
        using var labelFont = new SKFont(SKTypeface.Default, Math.Max(14f, h * 0.088f));

        float slotW = w / 10f;
        float barW = slotW * 0.56f;
        float bottomPad = Math.Max(22f, labelFont.Size + 12f);
        float topPad = Math.Max(22f, labelFont.Size + 12f);
        float usableH = Math.Max(10f, h - bottomPad - topPad);

        for (int score = 1; score <= 10; score++)
        {
            int count = scores[score];
            float cx = (score - 1) * slotW + slotW / 2f;
            float bx = cx - barW / 2f;

            canvas.DrawRoundRect(new SKRoundRect(new SKRect(bx, topPad, bx + barW, topPad + usableH), 6f, 6f), bgBarPaint);

            if (count > 0)
            {
                float barH = Math.Max(6f, usableH * count / maxCount);
                float by = topPad + (usableH - barH);
                canvas.DrawRoundRect(new SKRoundRect(new SKRect(bx, by, bx + barW, topPad + usableH), 6f, 6f), barPaint);
                canvas.DrawText(count.ToString(), cx, by - 6f, SKTextAlign.Center, labelFont, textPaint);
            }

            canvas.DrawText(score.ToString(), cx, h - 6f, SKTextAlign.Center, labelFont, textPaint);
        }
    }

    private async void OnViewAllTimeClicked(object sender, EventArgs e)
    {
        if (_selectedYear == null) return;
        await LoadStatsAsync(null, forceRefresh: false);
    }

    private void OnHiddenGemTapped(object sender, TappedEventArgs e)
    {
        if (_report?.HiddenGem != null)
            NavigateToAnime(_report.HiddenGem.MalId, _report.HiddenGem.Title);
    }

    private void OnHotTakeTapped(object sender, TappedEventArgs e)
    {
        if (_report?.HotTake != null)
            NavigateToAnime(_report.HotTake.MalId, _report.HotTake.Title);
    }

    private static void NavigateToAnime(int id, string title)
    {
        try
        {
            if (id <= 0) return;
            ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeDetails,
                new AnimeDetailsPageNavigationArgs(id, title, null, null) { AnimeMode = true });
        }
        catch { }
    }

    private async void OnShareWrappedClicked(object sender, EventArgs e)
    {
        try
        {
            if (_report != null && _report.IsEmpty)
                return;
            int targetYear = _selectedYear ?? DateTime.Now.Year;
            var yearReport = (_report != null && _report.IsYearFiltered && _report.Year == targetYear)
                ? _report
                : await LocalStatsCalculator.ComputeAsync(targetYear);
            if (Shell.Current != null)
                await Shell.Current.Navigation.PushAsync(new WrappedPage(yearReport));
        }
        catch (Exception ex)
        {
            AppLog.Warn("StatsPage", "Open WrappedPage failed: " + ex.Message);
        }
    }
}
