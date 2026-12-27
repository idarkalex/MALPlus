using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using MALPlus.XShared.BL;
using SkiaSharp;

namespace MALPlus.Services;

public static class WrappedSlideRenderer
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static async Task<List<SKBitmap>> RenderSlideBitmapsAsync(LocalStatsReport r, int width = 1080, int height = 1920)
    {
        var result = new List<SKBitmap>();
        if (r == null)
            return result;

        bool mangaOnly = !r.HasAnime && r.HasManga;
        var primaryEntries = mangaOnly ? r.TopMangaEntries : r.TopRatedEntries;
        var primaryGenres = mangaOnly ? r.MangaTopGenres : r.TopGenres;

        var posters = new SKBitmap[5];
        for (int i = 0; i < Math.Min(5, primaryEntries.Count); i++)
        {
            var url = primaryEntries[i].ImgUrl;
            if (string.IsNullOrWhiteSpace(url)) continue;
            try
            {
                var cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
                if (string.IsNullOrEmpty(cachedPath))
                {
                    await MALPlus.Converters.StringToImageSourceConverter.PrewarmUrlAsync(url).ConfigureAwait(false);
                    cachedPath = MALPlus.Converters.StringToImageSourceConverter.TryGetCachedFilePath(url);
                }
                var bytes = !string.IsNullOrEmpty(cachedPath)
                    ? await File.ReadAllBytesAsync(cachedPath).ConfigureAwait(false)
                    : await Client.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes != null && bytes.Length > 0)
                    posters[i] = SKBitmap.Decode(bytes);
            }
            catch { }
        }

        return await Task.Run(() =>
        {
            try
            {
                var dynamicAccent = ExtractVibrantAccent(posters[0]) ?? new SKColor(80, 250, 210);
                float sx = width / 1080f;
                float sy = height / 1920f;

                using var boldTfOwned = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold);
                using var normTfOwned = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Normal);
                var boldTf = boldTfOwned ?? SKTypeface.Default;
                var normTf = normTfOwned ?? SKTypeface.Default;

                using var kickerFont = new SKFont(boldTf, 30 * sx);
                using var heroFont = new SKFont(boldTf, 98 * sx);
                using var medHeroFont = new SKFont(boldTf, 74 * sx);
                using var titleFont = new SKFont(boldTf, 46 * sx);
                using var subFont = new SKFont(normTf, 34 * sx);
                using var rowFont = new SKFont(boldTf, 32 * sx);
                using var cardValFont = new SKFont(boldTf, 56 * sx);
                using var cardLblFont = new SKFont(boldTf, 22 * sx);
                using var footFont = new SKFont(normTf, 26 * sx);

                using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var mint = new SKPaint { Color = dynamicAccent, IsAntialias = true };
                using var cream = new SKPaint { Color = new SKColor(255, 244, 214), IsAntialias = true };
                using var darkText = new SKPaint { Color = new SKColor(14, 10, 34), IsAntialias = true };
                using var cardBg = new SKPaint { Color = new SKColor(12, 10, 28, 200), IsAntialias = true };
                using var borderP = new SKPaint { Color = new SKColor(255, 255, 255, 45), Style = SKPaintStyle.Stroke, StrokeWidth = 2 * sx, IsAntialias = true };
                using var pillBg = new SKPaint { Color = dynamicAccent, IsAntialias = true };
                using var posterPaint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
                using var hotPaint = new SKPaint { Color = new SKColor(252, 165, 165), IsAntialias = true };

                var palettes = new (SKColor C1, SKColor C2)[]
                {
                    (new SKColor(18, 12, 48), new SKColor(58, 20, 118)),
                    (new SKColor(14, 22, 64), new SKColor(26, 76, 138)),
                    (new SKColor(24, 14, 62), new SKColor(140, 26, 98)),
                    (new SKColor(11, 34, 52), new SKColor(18, 96, 110)),
                    (new SKColor(18, 16, 48), new SKColor(78, 22, 138)),
                    (new SKColor(34, 12, 44), new SKColor(168, 42, 92)),
                    (new SKColor(9, 32, 40), new SKColor(18, 104, 88)),
                    (new SKColor(18, 12, 48), new SKColor(88, 24, 132))
                };

                var barPalette = new[]
                {
                    dynamicAccent,
                    new SKColor(124, 155, 255),
                    new SKColor(255, 118, 168),
                    new SKColor(255, 205, 86),
                    new SKColor(134, 239, 172)
                };

                var topTitle = primaryEntries.Count > 0 ? primaryEntries[0].Title : (mangaOnly ? "No manga logged" : "No anime logged");
                var mangaHero = !r.HasManga
                    ? "NO MANGA LOGGED"
                    : (r.TotalChapters > 0 ? $"{r.TotalChapters:N0} CHAPTERS" : (r.TotalVolumes > 0 ? $"{r.TotalVolumes:N0} VOLUMES" : $"{r.TotalManga} SERIES"));

                for (int i = 0; i < 8; i++)
                {
                    var bmp = new SKBitmap(width, height);
                    using (var c = new SKCanvas(bmp))
                    {
                        var bgPoster = posters[i % 5] ?? posters[0];
                        if (bgPoster != null)
                        {
                            using var blurFilter = SKImageFilter.CreateBlur(18 * sx, 18 * sx);
                            using var blurP = new SKPaint
                            {
                                ImageFilter = blurFilter,
                                FilterQuality = SKFilterQuality.Medium
                            };
                            c.DrawBitmap(bgPoster, new SKRect(-30 * sx, -30 * sy, width + 30 * sx, height + 30 * sy), blurP);
                        }

                        using var scrimShader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height),
                                new[] { palettes[i].C1.WithAlpha(135), palettes[i].C2.WithAlpha(180), new SKColor(10, 8, 24, 240) },
                                null, SKShaderTileMode.Clamp);
                        using var scrim = new SKPaint { Shader = scrimShader };
                        c.DrawRect(0, 0, width, height, scrim);

                        // Top 8-segment progress bar
                        float barW = (width - 144 * sx - 7 * 9 * sx) / 8f;
                        for (int b = 0; b < 8; b++)
                        {
                            using var segP = new SKPaint { Color = b <= i ? SKColors.White : new SKColor(255, 255, 255, 70), IsAntialias = true };
                            using var segRr = new SKRoundRect(new SKRect(72 * sx + b * (barW + 9 * sx), 64 * sy, 72 * sx + b * (barW + 9 * sx) + barW, 71 * sy), 3 * sx, 3 * sx);
                            c.DrawRoundRect(segRr, segP);
                        }

                        c.DrawText(r.IsYearFiltered ? $"MAL+ {r.Year} RECAP" : "MAL+ ALL-TIME RECAP", 72 * sx, 130 * sy, kickerFont, mint);

                        if (i == 0) // Intro Hook
                        {
                            for (int k = 0; k < 3; k++)
                            {
                                if (posters[k] == null) continue;
                                float px = (84 + k * 140) * sx;
                                float py = (410 + (k == 1 ? -18 : (k == 2 ? 14 : 0))) * sy;
                                c.Save();
                                c.RotateDegrees(k == 0 ? -8 : (k == 2 ? 8 : 0), px + 100 * sx, py + 140 * sy);
                                var pr = new SKRect(px, py, px + 200 * sx, py + 285 * sy);
                                using var pClip = new SKRoundRect(pr, 20 * sx, 20 * sx);
                                c.ClipRoundRect(pClip);
                                c.DrawBitmap(posters[k], pr, posterPaint);
                                c.Restore();
                            }
                            c.DrawText($"@{r.UserName.ToUpperInvariant()} · WELCOME TO YOUR", 72 * sx, 830 * sy, kickerFont, mint);
                            c.DrawText(r.IsEmpty ? "NO ACTIVITY" : (r.IsYearFiltered ? $"{r.Year} RECAP" : (mangaOnly ? "MANGA RECAP" : "ANIME RECAP")), 72 * sx, 955 * sy, heroFont, white);
                            c.DrawText(mangaOnly ? "Manga, genres & reading milestones" : "Stories, studios, genres & obsessions", 72 * sx, 1030 * sy, subFont, cream);
                        }
                        else if (i == 1) // Real Watch Time / Chapters Read
                        {
                            if (mangaOnly)
                            {
                                c.DrawText(r.IsYearFiltered ? "CHAPTERS READ" : "TOTAL CHAPTERS READ", 72 * sx, 560 * sy, kickerFont, mint);
                                c.DrawText($"{r.TotalChapters:N0} CH.", 72 * sx, 686 * sy, heroFont, white);
                                c.DrawText(r.TotalVolumes > 0 ? $"{r.TotalVolumes:N0} volumes · {r.CompletedManga} completed" : $"{r.CompletedManga} completed · {r.ReadingManga} reading", 72 * sx, 764 * sy, subFont, cream);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 840 * sy, width - 72 * sx, 1040 * sy), 28 * sx, 28 * sx), cardBg);
                                c.DrawText($"Across {r.TotalManga} manga series", 108 * sx, 926 * sy, titleFont, white);
                                c.DrawText(r.MangaScoredCount > 0 ? $"Mean score {r.MangaMeanScore:0.00}/10" : "No manga scores yet", 108 * sx, 990 * sy, subFont, mint);
                            }
                            else
                            {
                                c.DrawText(r.IsYearFiltered ? "WATCH TIME" : (r.IsFullyExactWatchTime ? "EXACT WATCH TIME" : "WATCH TIME"), 72 * sx, 560 * sy, kickerFont, mint);
                                c.DrawText($"{r.EstimatedHours:N0} HOURS", 72 * sx, 686 * sy, heroFont, white);
                                c.DrawText(r.IsYearFiltered ? $"{r.TotalEpisodes:N0} eps across titles active in {r.Year}" : $"{r.TotalEpisodes:N0} episodes · ~{r.EstimatedDays:0.#} days non-stop", 72 * sx, 764 * sy, subFont, cream);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 840 * sy, width - 72 * sx, 1040 * sy), 28 * sx, 28 * sx), cardBg);
                                c.DrawText($"≈ {r.MoviesEquivalent:N0} feature films", 108 * sx, 926 * sy, titleFont, white);
                                c.DrawText(r.HasManga ? $"Across {r.TotalAnime} anime & {r.TotalManga} manga" : $"Across {r.TotalAnime} anime in your list", 108 * sx, 990 * sy, subFont, mint);
                            }
                        }
                        else if (i == 2) // Top Genres & Source
                        {
                            c.DrawText(mangaOnly ? "YOUR TOP MANGA GENRES" : "YOUR TOP GENRES", 72 * sx, 290 * sy, kickerFont, mint);
                            c.DrawText(primaryGenres.Count > 0 ? primaryGenres[0].Label : "No genre data", 72 * sx, 388 * sy, medHeroFont, white);
                            c.DrawText("% of your titles · multi-genre", 72 * sx, 434 * sy, footFont, cream);

                            int maxG = primaryGenres.Count > 0 ? Math.Max(1, primaryGenres.Max(g => g.Count)) : 1;
                            float gy = 486 * sy;
                            for (int g = 0; g < Math.Min(5, primaryGenres.Count); g++)
                            {
                                var genre = primaryGenres[g];
                                float rowY = gy + g * 145 * sy;
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, rowY, width - 72 * sx, rowY + 118 * sy), 22 * sx, 22 * sx), cardBg);
                                c.DrawText($"{g + 1}. {genre.Label}", 104 * sx, rowY + 52 * sy, rowFont, white);
                                c.DrawText($"{genre.Count} titles ({genre.Percent}%)", width - 104 * sx, rowY + 52 * sy, SKTextAlign.Right, footFont, cream);

                                float barTotalW = width - 208 * sx;
                                float fillW = Math.Max(40 * sx, barTotalW * genre.Count / maxG);
                                using var bp = new SKPaint { Color = barPalette[g % barPalette.Length], IsAntialias = true };
                                c.DrawRoundRect(new SKRoundRect(new SKRect(104 * sx, rowY + 74 * sy, 104 * sx + fillW, rowY + 92 * sy), 9 * sx, 9 * sx), bp);
                            }

                            if (!mangaOnly && r.SourceBreakdown.Count > 0)
                            {
                                c.DrawText($"TOP SOURCE: {r.SourceBreakdown[0].Label.ToUpperInvariant()} ({r.SourceBreakdown[0].Percent}%)",
                                    72 * sx, 1300 * sy, kickerFont, mint);
                            }
                        }
                        else if (i == 3) // #1 Studio & Era
                        {
                            if (mangaOnly)
                            {
                                c.DrawText("READING PROGRESS", 72 * sx, 440 * sy, kickerFont, mint);
                                c.DrawText($"{r.CompletedManga} Completed", 72 * sx, 540 * sy, medHeroFont, white);
                                c.DrawText($"{r.ReadingManga} reading · {r.OnHoldManga} on hold · {r.DroppedManga} dropped", 72 * sx, 610 * sy, subFont, cream);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 720 * sy, width - 72 * sx, 940 * sy), 28 * sx, 28 * sx), cardBg);
                                c.DrawText("COMPLETION RATE", 108 * sx, 788 * sy, cardLblFont, mint);
                                c.DrawText((r.CompletedManga + r.DroppedManga) > 0 ? $"{r.MangaCompletionRatePercent}%" : "—", 108 * sx, 876 * sy, heroFont, white);
                            }
                            else
                            {
                                var studio = r.TopStudios.Count > 0 ? r.TopStudios[0] : null;
                                c.DrawText("YOUR #1 STUDIO", 72 * sx, 320 * sy, kickerFont, mint);
                                c.DrawText(Truncate(studio?.Name ?? "—", 20), 72 * sx, 418 * sy, medHeroFont, white);
                                if (studio != null)
                                {
                                    var smeta = studio.MeanScore > 0 ? $"{studio.Count} titles watched · {studio.MeanScore:0.00}/10 mean" : $"{studio.Count} titles watched";
                                    c.DrawText(smeta, 72 * sx, 480 * sy, subFont, cream);
                                }

                                int shownStudios = Math.Min(4, r.TopStudios.Count);
                                float eraY = 560 * sy;
                                if (shownStudios > 1)
                                {
                                    float cardH = (96 + shownStudios * 124) * sy;
                                    c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 540 * sy, width - 72 * sx, 540 * sy + cardH), 28 * sx, 28 * sx), cardBg);
                                    c.DrawText("TOP STUDIOS", 108 * sx, 608 * sy, cardLblFont, mint);

                                    int maxSt = Math.Max(1, r.TopStudios[0].Count);
                                    for (int sIdx = 0; sIdx < shownStudios; sIdx++)
                                    {
                                        var st = r.TopStudios[sIdx];
                                        float rowY = (650 + sIdx * 120) * sy;
                                        c.DrawText($"{sIdx + 1}. {Truncate(st.Name, 22)}", 108 * sx, rowY + 34 * sy, rowFont, white);
                                        var rightLbl = st.MeanScore > 0 ? $"{st.Count} · {st.MeanScore:0.#}/10" : $"{st.Count} titles";
                                        c.DrawText(rightLbl, width - 108 * sx, rowY + 34 * sy, SKTextAlign.Right, footFont, sIdx == 0 ? mint : cream);

                                        float barTotalW = width - 216 * sx;
                                        float fillW = Math.Max(40 * sx, barTotalW * st.Count / maxSt);
                                        using var sbp = new SKPaint { Color = barPalette[sIdx % barPalette.Length], IsAntialias = true };
                                        c.DrawRoundRect(new SKRoundRect(new SKRect(108 * sx, rowY + 54 * sy, 108 * sx + fillW, rowY + 68 * sy), 7 * sx, 7 * sx), sbp);
                                    }
                                    eraY = 540 * sy + cardH + 36 * sy;
                                }

                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, eraY, width - 72 * sx, eraY + 132 * sy), 24 * sx, 24 * sx), cardBg);
                                c.DrawText("FAVORITE ERA", 108 * sx, eraY + 78 * sy, cardLblFont, mint);
                                c.DrawText(r.FavoriteDecadeLabel ?? "—", width - 108 * sx, eraY + 84 * sy, SKTextAlign.Right, titleFont, white);
                            }
                        }
                        else if (i == 4) // #1 Anime / Manga + Top 5 with mini-posters
                        {
                            var unit = mangaOnly ? "ch" : "eps";
                            c.DrawText(mangaOnly ? (r.IsYearFiltered ? "YOUR MANGA OF THE YEAR" : "YOUR #1 MANGA") : (r.IsYearFiltered ? "YOUR ANIME OF THE YEAR" : "YOUR #1 ANIME"), 72 * sx, 260 * sy, kickerFont, mint);
                            var heroRect = new SKRoundRect(new SKRect(72 * sx, 300 * sy, width - 72 * sx, 630 * sy), 28 * sx, 28 * sx);
                            c.DrawRoundRect(heroRect, cardBg);
                            c.DrawRoundRect(heroRect, borderP);

                            if (posters[0] != null)
                            {
                                var pr = new SKRect(104 * sx, 332 * sy, 294 * sx, 598 * sy);
                                c.Save();
                                c.ClipRoundRect(new SKRoundRect(pr, 18 * sx, 18 * sx));
                                c.DrawBitmap(posters[0], pr, posterPaint);
                                c.Restore();
                            }

                            float tx = posters[0] != null ? 326 * sx : 108 * sx;
                            c.DrawText(Truncate(topTitle, 20), tx, 420 * sy, titleFont, white);
                            if (primaryEntries.Count > 0)
                            {
                                var top = primaryEntries[0];
                                c.DrawText(top.Score > 0 ? $"{top.Score:0.#}/10  ·  {top.Episodes} {unit}" : $"{top.Episodes} {unit}", tx, 490 * sy, subFont, mint);
                            }

                            c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 680 * sy, width - 72 * sx, 1520 * sy), 28 * sx, 28 * sx), cardBg);
                            c.DrawText("YOUR TOP 5", 108 * sx, 748 * sy, kickerFont, mint);

                            for (int k = 0; k < Math.Min(5, primaryEntries.Count); k++)
                            {
                                float ry = (792 + k * 140) * sy;
                                if (posters[k] != null)
                                {
                                    var mpr = new SKRect(108 * sx, ry, 182 * sx, ry + 106 * sy);
                                    c.Save();
                                    c.ClipRoundRect(new SKRoundRect(mpr, 10 * sx, 10 * sx));
                                    c.DrawBitmap(posters[k], mpr, posterPaint);
                                    c.Restore();
                                }
                                var e = primaryEntries[k];
                                float rx = posters[k] != null ? 206 * sx : 108 * sx;
                                c.DrawText($"{k + 1}. {Truncate(e.Title, 28)}", rx, ry + 48 * sy, rowFont, white);
                                c.DrawText(e.Score > 0 ? $"{e.Score:0.#}/10 · {e.Episodes} {unit}" : $"{e.Episodes} {unit}", rx, ry + 88 * sy, footFont, mint);
                            }
                        }
                        else if (i == 5) // Persona + Community Bias + Hidden Gem / Hot Take
                        {
                            c.DrawText(mangaOnly ? "YOUR READER PERSONA" : "YOUR ANIME PERSONA", 72 * sx, 340 * sy, kickerFont, mint);
                            var persona = (r.PersonaTitle ?? "THE EXPLORER").ToUpperInvariant();
                            float pw = Math.Min(width - 144 * sx, kickerFont.MeasureText(persona) + 72 * sx);
                            c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 372 * sy, 72 * sx + pw, 444 * sy), 34 * sx, 34 * sx), pillBg);
                            c.DrawText(persona, 108 * sx, 419 * sy, kickerFont, darkText);
                            c.DrawText(Truncate(r.PersonaTagline ?? "", 44), 72 * sx, 512 * sy, subFont, white);

                            float cw = (width - 144 * sx - 24 * sx) / 2f;
                            var biasStr = mangaOnly
                                ? (r.MangaScoredCount > 0 ? $"{r.MangaScoredCount} RATED" : "MEAN SCORE")
                                : (r.CommunityMeanScore > 0 ? $"{(r.CommunityBias >= 0 ? "+" : "")}{r.CommunityBias:0.00} vs MAL" : "Mean Score");
                            var meanVal = mangaOnly
                                ? (r.MangaMeanScore > 0 ? r.MangaMeanScore.ToString("0.00") : "—")
                                : (r.MeanScore > 0 ? r.MeanScore.ToString("0.00") : "—");
                            var tensVal = mangaOnly ? r.MangaTensCount : r.TensCount;
                            var cards = new (string V, string L)[]
                            {
                                (meanVal, biasStr),
                                (tensVal.ToString("N0"), "10/10 MASTERPIECES")
                            };
                            for (int g = 0; g < 2; g++)
                            {
                                float gx = 72 * sx + g * (cw + 24 * sx);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(gx, 580 * sy, gx + cw, 780 * sy), 24 * sx, 24 * sx), cardBg);
                                c.DrawText(cards[g].V, gx + 32 * sx, 676 * sy, cardValFont, white);
                                c.DrawText(cards[g].L, gx + 32 * sx, 734 * sy, cardLblFont, mint);
                            }

                            if (!mangaOnly && r.HiddenGem != null)
                            {
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 830 * sy, width - 72 * sx, 1020 * sy), 24 * sx, 24 * sx), cardBg);
                                c.DrawText("HIDDEN GEM (+ABOVE MAL)", 108 * sx, 886 * sy, cardLblFont, mint);
                                c.DrawText(Truncate(r.HiddenGem.Title, 30), 108 * sx, 944 * sy, titleFont, white);
                                c.DrawText($"You gave {r.HiddenGem.MyScore:0.#} · MAL avg {r.HiddenGem.GlobalScore:0.00}", 108 * sx, 992 * sy, footFont, cream);
                            }

                            if (!mangaOnly && r.HotTake != null)
                            {
                                c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 1060 * sy, width - 72 * sx, 1250 * sy), 24 * sx, 24 * sx), cardBg);
                                c.DrawText("HOT TAKE (TOUGHEST RATING)", 108 * sx, 1116 * sy, cardLblFont, hotPaint);
                                c.DrawText(Truncate(r.HotTake.Title, 30), 108 * sx, 1174 * sy, titleFont, white);
                                c.DrawText($"You gave {r.HotTake.MyScore:0.#} · MAL avg {r.HotTake.GlobalScore:0.00}", 108 * sx, 1222 * sy, footFont, cream);
                            }
                        }
                        else if (i == 6) // Rhythm & Manga
                        {
                            c.DrawText(mangaOnly ? "YOUR READING RHYTHM" : "YOUR WATCHING RHYTHM", 72 * sx, 380 * sy, kickerFont, mint);
                            c.DrawText($"{r.LongestStreakDays} DAYS", 72 * sx, 496 * sy, heroFont, white);
                            c.DrawText($"Longest streak · {r.ActiveDaysCount} active days", 72 * sx, 564 * sy, subFont, cream);

                            float cw = (width - 144 * sx - 24 * sx) / 2f;
                            c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 640 * sy, 72 * sx + cw, 820 * sy), 24 * sx, 24 * sx), cardBg);
                            c.DrawText(r.PeakMonthLabel ?? "—", 104 * sx, 730 * sy, titleFont, white);
                            c.DrawText("PEAK MONTH", 104 * sx, 782 * sy, cardLblFont, mint);

                            c.DrawRoundRect(new SKRoundRect(new SKRect(96 * sx + cw, 640 * sy, width - 72 * sx, 820 * sy), 24 * sx, 24 * sx), cardBg);
                            c.DrawText(r.PeakWeekdayLabel ?? "—", 128 * sx + cw, 730 * sy, titleFont, white);
                            c.DrawText("FAVORITE DAY", 128 * sx + cw, 782 * sy, cardLblFont, mint);

                            c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 880 * sy, width - 72 * sx, 1140 * sy), 24 * sx, 24 * sx), cardBg);
                            c.DrawText("MANGA & READING", 108 * sx, 940 * sy, cardLblFont, mint);
                            c.DrawText(mangaHero, 108 * sx, 1020 * sy, cardValFont, white);
                            c.DrawText(r.HasManga ? $"Top Manga: {Truncate(r.TopMangaTitle ?? "—", 32)}" : "No manga activity in this period", 108 * sx, 1090 * sy, footFont, cream);
                        }
                        else // Slide 7: Final Wrap Summary
                        {
                            c.DrawText("THAT'S A WRAP", 72 * sx, 360 * sy, kickerFont, mint);
                            c.DrawText(r.IsYearFiltered ? $"@{r.UserName}'s {r.Year}" : $"@{r.UserName}'s All-Time", 72 * sx, 468 * sy, medHeroFont, white);
                            c.DrawRoundRect(new SKRoundRect(new SKRect(72 * sx, 540 * sy, width - 72 * sx, 1340 * sy), 30 * sx, 30 * sx), cardBg);

                            var summaryLines = mangaOnly
                                ? new[]
                                {
                                    $"•  {r.TotalChapters:N0} chapters ({r.TotalVolumes:N0} volumes)",
                                    $"•  #1 Manga: {Truncate(topTitle, 28)}",
                                    $"•  Top Genre: {(primaryGenres.Count > 0 ? $"{primaryGenres[0].Label} ({primaryGenres[0].Percent}%)" : "—")}",
                                    $"•  Completed: {r.CompletedManga} / {r.TotalManga} series",
                                    $"•  Persona: {r.PersonaTitle}",
                                    $"•  Mean: {(r.MangaMeanScore > 0 ? r.MangaMeanScore.ToString("0.00") : "—")} ({r.MangaTensCount}× 10/10)",
                                    $"•  Peak: {r.PeakMonthLabel} · {r.PeakWeekdayLabel}"
                                }
                                : new[]
                                {
                                    $"•  {r.EstimatedHours:N0} hours ({r.TotalEpisodes:N0} episodes)",
                                    $"•  #1 Anime: {Truncate(topTitle, 28)}",
                                    $"•  Top Genre: {r.TopGenreLabel ?? "—"}",
                                    $"•  #1 Studio: {r.TopStudioLabel ?? "—"}",
                                    $"•  Persona: {r.PersonaTitle}",
                                    $"•  Mean: {(r.MeanScore > 0 ? r.MeanScore.ToString("0.00") : "—")} ({r.TensCount}× 10/10)",
                                    $"•  Peak: {r.PeakMonthLabel} · {r.PeakWeekdayLabel}"
                                };
                            for (int s = 0; s < summaryLines.Length; s++)
                                c.DrawText(summaryLines[s], 112 * sx, (630 + s * 84) * sy, rowFont, s == 2 || s == 3 ? mint : white);
                        }

                        c.DrawText($"malplus.app  ·  @{r.UserName}", 72 * sx, height - 64 * sy, footFont, mint);
                    }
                    result.Add(bmp);
                }

                return result;
            }
            finally
            {
                foreach (var p in posters) p?.Dispose();
            }
        }).ConfigureAwait(false);
    }

    public static async Task<List<string>> RenderAllSlidesPngAsync(LocalStatsReport report)
    {
        var paths = new List<string>();
        var bitmaps = await RenderSlideBitmapsAsync(report, 1080, 1920).ConfigureAwait(false);
        try
        {
            for (int i = 0; i < bitmaps.Count; i++)
            {
                var p = Path.Combine(FileSystem.CacheDirectory, $"malplus_wrapped_{report.Year}_slide{i}.png");
                using var img = SKImage.FromBitmap(bitmaps[i]);
                using var data = img.Encode(SKEncodedImageFormat.Png, 92);
                using var fs = File.Create(p);
                data.SaveTo(fs);
                paths.Add(p);
            }
        }
        finally
        {
            foreach (var b in bitmaps) b?.Dispose();
        }
        return paths;
    }

    private static SKColor? ExtractVibrantAccent(SKBitmap bmp)
    {
        if (bmp == null) return null;
        try
        {
            long r = 0, g = 0, b = 0, n = 0;
            int stepX = Math.Max(1, bmp.Width / 20);
            int stepY = Math.Max(1, bmp.Height / 20);
            for (int y = 0; y < bmp.Height; y += stepY)
            {
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    var px = bmp.GetPixel(x, y);
                    int max = Math.Max(px.Red, Math.Max(px.Green, px.Blue));
                    int min = Math.Min(px.Red, Math.Min(px.Green, px.Blue));
                    if (max > 90 && (max - min) > 45)
                    {
                        r += px.Red; g += px.Green; b += px.Blue; n++;
                    }
                }
            }
            if (n == 0) return null;
            byte rr = (byte)Math.Clamp(r / n + 40, 90, 255);
            byte gg = (byte)Math.Clamp(g / n + 40, 120, 255);
            byte bb = (byte)Math.Clamp(b / n + 40, 120, 255);
            return new SKColor(rr, gg, bb);
        }
        catch
        {
            return null;
        }
    }

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..(max - 2)] + "..");
}
