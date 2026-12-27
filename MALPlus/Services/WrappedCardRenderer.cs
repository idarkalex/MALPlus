using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using MALPlus.XShared.BL;
using SkiaSharp;

namespace MALPlus.Services;

public static class WrappedCardRenderer
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static async Task<string> RenderWrappedCardAsync(LocalStatsReport report)
    {
        if (report == null)
            return null;

        bool mangaOnly = !report.HasAnime && report.HasManga;
        var primaryEntries = mangaOnly ? report.TopMangaEntries : report.TopRatedEntries;

        SKBitmap topPoster = null;
        var topUrl = primaryEntries.Count > 0 ? primaryEntries[0].ImgUrl : null;
        if (!string.IsNullOrWhiteSpace(topUrl))
        {
            try
            {
                var cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(topUrl);
                if (string.IsNullOrEmpty(cachedPath))
                {
                    await MALPlus.Converters.StringToImageSourceConverter.PrewarmUrlAsync(topUrl).ConfigureAwait(false);
                    cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(topUrl);
                }
                var bytes = !string.IsNullOrEmpty(cachedPath)
                    ? await File.ReadAllBytesAsync(cachedPath).ConfigureAwait(false)
                    : await Client.GetByteArrayAsync(topUrl).ConfigureAwait(false);
                if (bytes != null && bytes.Length > 0)
                    topPoster = SKBitmap.Decode(bytes);
            }
            catch { }
        }

        return await Task.Run(() =>
        {
            try
            {
                const int width = 1080;
                const int height = 1920; // 9:16 Stories / Instagram / Spotify Wrapped format

                using var surface = SKSurface.Create(new SKImageInfo(width, height));
                var canvas = surface.Canvas;

                // Blurred #1 anime artwork backdrop
                if (topPoster != null)
                {
                    using var blurFilter = SKImageFilter.CreateBlur(28, 28);
                    using var blurPaint = new SKPaint
                    {
                        ImageFilter = blurFilter,
                        FilterQuality = SKFilterQuality.Medium
                    };
                    canvas.DrawBitmap(topPoster, new SKRect(-40, -40, width + 40, height + 40), blurPaint);
                }

                // Vibrant Spotify-Wrapped style multi-stop gradient scrim
                using (var bgShader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(width, height),
                        new[]
                        {
                            new SKColor(18, 12, 48, 225),
                            new SKColor(78, 22, 138, 200),
                            new SKColor(214, 48, 118, 195),
                            new SKColor(14, 14, 34, 235)
                        },
                        new[] { 0f, 0.38f, 0.72f, 1f },
                        SKShaderTileMode.Clamp))
                using (var bgPaint = new SKPaint { Shader = bgShader })
                {
                    canvas.DrawRect(0, 0, width, height, bgPaint);
                }

                // Bold geometric Spotify-style ribbons / circles
                using (var blob1 = new SKPaint { Color = new SKColor(0, 232, 198, 55), IsAntialias = true })
                    canvas.DrawCircle(940, 240, 320, blob1);
                using (var blob2 = new SKPaint { Color = new SKColor(255, 205, 56, 45), IsAntialias = true })
                    canvas.DrawCircle(110, 1480, 280, blob2);
                using (var ring = new SKPaint { Color = new SKColor(255, 255, 255, 30), Style = SKPaintStyle.Stroke, StrokeWidth = 28, IsAntialias = true })
                    canvas.DrawCircle(940, 240, 410, ring);

                using var boldTfOwned = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold);
                using var normTfOwned = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Normal);
                var boldTf = boldTfOwned ?? SKTypeface.Default;
                var normTf = normTfOwned ?? SKTypeface.Default;

                using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var cream = new SKPaint { Color = new SKColor(255, 244, 214), IsAntialias = true };
                using var mint = new SKPaint { Color = new SKColor(80, 250, 210), IsAntialias = true };
                using var darkText = new SKPaint { Color = new SKColor(18, 12, 42), IsAntialias = true };
                using var cardBg = new SKPaint { Color = new SKColor(12, 10, 28, 185), IsAntialias = true };
                using var pillBg = new SKPaint { Color = new SKColor(80, 250, 210), IsAntialias = true };

                using var brandFont = new SKFont(boldTf, 34);
                using var yearFont = new SKFont(boldTf, 96);
                using var userFont = new SKFont(normTf, 32);
                using var pillFont = new SKFont(boldTf, 26);
                using var bigNumFont = new SKFont(boldTf, 82);
                using var lblFont = new SKFont(normTf, 26);
                using var secFont = new SKFont(boldTf, 34);
                using var rowFont = new SKFont(boldTf, 30);

                // Top header
                canvas.DrawText("MAL+ RECAP", 72, 118, brandFont, mint);
                canvas.DrawText(report.IsYearFiltered ? report.Year.ToString() : "ALL-TIME", 72, 214, yearFont, white);
                canvas.DrawText($"@{report.UserName}", 72, 262, userFont, cream);

                // Persona Pill
                var persona = (report.PersonaTitle ?? "The Explorer").ToUpperInvariant();
                var pillW = Math.Min(width - 144, pillFont.MeasureText(persona) + 56);
                using (var pillRect = new SKRoundRect(new SKRect(72, 296, 72 + pillW, 352), 28, 28))
                    canvas.DrawRoundRect(pillRect, pillBg);
                canvas.DrawText(persona, 100, 333, pillFont, darkText);

                // Hero #1 Top Anime Card with real Poster
                float heroY = 400f;
                using (var heroRect = new SKRoundRect(new SKRect(72, heroY, width - 72, heroY + 390), 32, 32))
                    canvas.DrawRoundRect(heroRect, cardBg);

                if (topPoster != null)
                {
                    var pRect = new SKRect(104, heroY + 32, 104 + 226, heroY + 358);
                    canvas.Save();
                    using (var posterClip = new SKRoundRect(pRect, 20, 20))
                        canvas.ClipRoundRect(posterClip);
                    using (var posterPaint = new SKPaint { FilterQuality = SKFilterQuality.High })
                        canvas.DrawBitmap(topPoster, pRect, posterPaint);
                    canvas.Restore();
                }

                float tx = topPoster != null ? 364f : 108f;
                canvas.DrawText(mangaOnly ? "YOUR #1 MANGA" : "YOUR #1 ANIME", tx, heroY + 86, pillFont, mint);
                var topTitle = primaryEntries.Count > 0 ? primaryEntries[0].Title : (mangaOnly ? "No manga yet" : "No anime yet");
                if (topTitle.Length > 24)
                {
                    var split = topTitle.LastIndexOf(' ', 24);
                    if (split > 8)
                    {
                        canvas.DrawText(topTitle[..split], tx, heroY + 148, secFont, white);
                        var line2 = topTitle[(split + 1)..];
                        if (line2.Length > 24) line2 = line2[..21] + "...";
                        canvas.DrawText(line2, tx, heroY + 194, secFont, white);
                    }
                    else
                    {
                        canvas.DrawText(topTitle[..21] + "...", tx, heroY + 148, secFont, white);
                    }
                }
                else
                {
                    canvas.DrawText(topTitle, tx, heroY + 148, secFont, white);
                }

                if (primaryEntries.Count > 0)
                {
                    var top = primaryEntries[0];
                    var unit = mangaOnly ? "ch" : "eps";
                    var sub = top.Score > 0 ? $"{top.Score:0.#}/10  ·  {top.Episodes} {unit}" : $"{top.Episodes} {unit}";
                    canvas.DrawText(sub, tx, heroY + 258, userFont, cream);
                }

                // Big Stats Grid (2x2)
                float gridY = 832f;
                var stats = mangaOnly
                    ? new (string Val, string Lbl)[]
                    {
                        (report.TotalChapters.ToString("N0"), "CHAPTERS"),
                        (report.TotalVolumes.ToString("N0"), "VOLUMES"),
                        (report.MangaMeanScore > 0 ? report.MangaMeanScore.ToString("0.00") : "—", "MEAN SCORE"),
                        ($"{report.LongestStreakDays}d", "BEST STREAK")
                    }
                    : new (string Val, string Lbl)[]
                    {
                        ($"{report.EstimatedHours:N0}h", "WATCH TIME"),
                        (report.TotalEpisodes.ToString("N0"), "EPISODES"),
                        (report.MeanScore > 0 ? report.MeanScore.ToString("0.00") : "—", "MEAN SCORE"),
                        ($"{report.LongestStreakDays}d", "BEST STREAK")
                    };

                float cw = (width - 72 * 2 - 28) / 2f;
                float ch = 200f;
                for (int i = 0; i < 4; i++)
                {
                    float cx = 72 + (i % 2) * (cw + 28);
                    float cy = gridY + (i / 2) * (ch + 24);
                    using (var statCard = new SKRoundRect(new SKRect(cx, cy, cx + cw, cy + ch), 28, 28))
                        canvas.DrawRoundRect(statCard, cardBg);
                    canvas.DrawText(stats[i].Val, cx + 32, cy + 108, bigNumFont, white);
                    canvas.DrawText(stats[i].Lbl, cx + 32, cy + 156, lblFont, mint);
                }

                // Top 5 List
                float listY = 1296f;
                using (var listCard = new SKRoundRect(new SKRect(72, listY, width - 72, listY + 420), 32, 32))
                    canvas.DrawRoundRect(listCard, cardBg);
                canvas.DrawText(report.IsYearFiltered ? "TOP RATED THIS YEAR" : "TOP RATED ALL-TIME", 108, listY + 66, pillFont, mint);

                float rightEdge = width - 108f;
                for (int i = 0; i < Math.Min(5, primaryEntries.Count); i++)
                {
                    var entry = primaryEntries[i];
                    float rowY = listY + 132 + i * 58;
                    string scoreText = entry.Score > 0 ? $"{entry.Score:0.#}/10" : string.Empty;
                    float scoreW = !string.IsNullOrEmpty(scoreText) ? rowFont.MeasureText(scoreText) : 0f;
                    float maxTitleW = (rightEdge - 108f) - scoreW - (scoreW > 0f ? 28f : 0f);

                    var titleText = $"{i + 1}   {entry.Title ?? string.Empty}";
                    while (titleText.Length > 5 && rowFont.MeasureText(titleText) > maxTitleW)
                        titleText = titleText[..^4] + "...";
                    canvas.DrawText(titleText, 108, rowY, rowFont, white);

                    if (!string.IsNullOrEmpty(scoreText))
                        canvas.DrawText(scoreText, rightEdge, rowY, SKTextAlign.Right, rowFont, mint);
                }

                // Footer
                var genreStudio = mangaOnly
                    ? (report.MangaTopGenres.Count > 0 ? $"{report.MangaTopGenres[0].Label} ({report.MangaTopGenres[0].Percent}%) · {report.CompletedManga} Completed" : $"{report.CompletedManga} Completed · {report.MangaTensCount}× 10/10")
                    : (!string.IsNullOrEmpty(report.TopGenreLabel) || !string.IsNullOrEmpty(report.TopStudioLabel)
                        ? $"{report.TopGenreLabel ?? ""} · {report.TopStudioLabel ?? ""}".Trim(' ', '·')
                        : $"{report.CompletedAnime} Completed · {report.TensCount}× 10/10");
                canvas.DrawText($"{genreStudio} · Peak: {report.PeakMonthLabel}", 72, 1800, userFont, cream);
                canvas.DrawText($"malplus.app  ·  @{report.UserName}", 72, 1852, lblFont, mint);

                var outPath = Path.Combine(FileSystem.CacheDirectory, $"malplus_wrapped_{report.Year}.png");
                using var image = surface.Snapshot();
                using var data = image.Encode(SKEncodedImageFormat.Png, 95);
                using var fs = File.Create(outPath);
                data.SaveTo(fs);
                return outPath;
            }
            finally
            {
                topPoster?.Dispose();
            }
        });
    }

    public static async Task<System.Collections.Generic.List<string>> RenderAllSlidesAsync(LocalStatsReport report)
    {
        return await WrappedSlideRenderer.RenderAllSlidesPngAsync(report).ConfigureAwait(false);
    }
}
