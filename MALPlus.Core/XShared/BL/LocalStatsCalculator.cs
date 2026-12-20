using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Comm.Profile;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    public sealed class StatBucket
    {
        public string Label { get; set; }
        public int Count { get; set; }
        public int Percent { get; set; }
    }

    public sealed class StudioStat
    {
        public string Name { get; set; }
        public int Count { get; set; }
        public double MeanScore { get; set; }
    }

    public sealed class ScoreComparisonEntry
    {
        public int MalId { get; set; }
        public string Title { get; set; }
        public string ImgUrl { get; set; }
        public float MyScore { get; set; }
        public float GlobalScore { get; set; }
        public double Diff => Math.Round(MyScore - GlobalScore, 2);
    }

    public sealed class TopAnimeEntry
    {
        public int MalId { get; set; }
        public string Title { get; set; }
        public string ImgUrl { get; set; }
        public float Score { get; set; }
        public int Episodes { get; set; }
    }

    public sealed class AchievementItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool Unlocked { get; set; }
        public int Current { get; set; }
        public int Target { get; set; }
        public double Progress => Target <= 0 ? 1.0 : Math.Min(1.0, (double)Current / Target);
        public string BadgeGlyph => Unlocked ? "✓" : "○";
        public string ProgressLabel => Unlocked ? $"{Target:N0}/{Target:N0}" : $"{Current:N0}/{Target:N0}";
    }

    public sealed class LocalStatsReport
    {
        public string UserName { get; set; }
        public int Year { get; set; }
        public bool IsYearFiltered { get; set; }
        public bool YearFilterUsesUpdateFallback { get; set; }
        public List<int> AvailableYears { get; set; } = new List<int>();

        public bool HasAnime => TotalAnime > 0;
        public bool HasManga => TotalManga > 0;
        public bool IsEmpty => TotalAnime == 0 && TotalManga == 0;

        public int TotalAnime { get; set; }
        public int CompletedAnime { get; set; }
        public int WatchingAnime { get; set; }
        public int PlanToWatchAnime { get; set; }
        public int OnHoldAnime { get; set; }
        public int DroppedAnime { get; set; }
        public int DropRatePercent => TotalAnime > 0 ? (int)Math.Round(100.0 * DroppedAnime / TotalAnime) : 0;
        public int CompletionRatePercent => (CompletedAnime + DroppedAnime) > 0
            ? (int)Math.Round(100.0 * CompletedAnime / (CompletedAnime + DroppedAnime))
            : 0;
        public int RewatchedTotal { get; set; }
        public int TotalEpisodes { get; set; }
        public int EstimatedHours { get; set; }
        public bool HasExactWatchTime { get; set; }
        public bool IsFullyExactWatchTime { get; set; }
        public double EstimatedDays => Math.Round(EstimatedHours / 24.0, 1);
        public int MoviesEquivalent => Math.Max(0, EstimatedHours / 2);

        public double MeanScore { get; set; }
        public double CommunityMeanScore { get; set; }
        public double CommunityBias => (MeanScore > 0 && CommunityMeanScore > 0) ? Math.Round(MeanScore - CommunityMeanScore, 2) : 0;
        public int ScoredCount { get; set; }
        public int TensCount { get; set; }
        public ScoreComparisonEntry HiddenGem { get; set; }
        public ScoreComparisonEntry HotTake { get; set; }

        public int TotalManga { get; set; }
        public int CompletedManga { get; set; }
        public int ReadingManga { get; set; }
        public int OnHoldManga { get; set; }
        public int DroppedManga { get; set; }
        public int PlanToReadManga { get; set; }
        public int MangaCompletionRatePercent => (CompletedManga + DroppedManga) > 0
            ? (int)Math.Round(100.0 * CompletedManga / (CompletedManga + DroppedManga))
            : 0;
        public int TotalChapters { get; set; }
        public int TotalVolumes { get; set; }
        public double MangaMeanScore { get; set; }
        public int MangaScoredCount { get; set; }
        public int MangaTensCount { get; set; }
        public string TopMangaTitle { get; set; }
        public int[] MangaScoreCounts { get; set; } = new int[11];
        public List<StatBucket> MangaTopGenres { get; set; } = new List<StatBucket>();
        public List<TopAnimeEntry> TopMangaEntries { get; set; } = new List<TopAnimeEntry>();

        public string TopFormatLabel { get; set; }
        public string TopGenreLabel { get; set; }
        public string TopStudioLabel { get; set; }
        public string FavoriteDecadeLabel { get; set; }
        public string FavoriteSeasonLabel { get; set; }
        public string PeakMonthLabel { get; set; }
        public string PeakWeekdayLabel { get; set; }
        public string PersonaTitle { get; set; }
        public string PersonaTagline { get; set; }

        public int[] ScoreCounts { get; set; } = new int[11]; // index 1..10
        public List<StatBucket> FormatBreakdown { get; set; } = new List<StatBucket>();
        public List<StatBucket> TopGenres { get; set; } = new List<StatBucket>();
        public List<StudioStat> TopStudios { get; set; } = new List<StudioStat>();
        public List<StatBucket> DecadeBreakdown { get; set; } = new List<StatBucket>();
        public List<StatBucket> SourceBreakdown { get; set; } = new List<StatBucket>();
        public List<string> TopRatedTitles { get; set; } = new List<string>();
        public List<TopAnimeEntry> TopRatedEntries { get; set; } = new List<TopAnimeEntry>();

        public Dictionary<DateTime, int> DailyActivity { get; set; } = new Dictionary<DateTime, int>();
        public int ActiveDaysCount { get; set; }
        public int CurrentStreakDays { get; set; }
        public int LongestStreakDays { get; set; }

        public List<AchievementItem> Achievements { get; set; } = new List<AchievementItem>();
        public int UnlockedAchievementsCount => Achievements.Count(a => a.Unlocked);
    }

    public static class LocalStatsCalculator
    {
        public static async Task<LocalStatsReport> ComputeAsync(int? filterYear = null, bool forceRefresh = false)
        {
            var storage = ResourceLocator.AnimeLibraryDataStorage;
            var user = Credentials.UserName ?? "Guest";

            List<ILibraryData> animeRaw = forceRefresh
                ? null
                : storage?.AllLoadedAuthAnimeItems?
                    .Where(x => x?.EntryData != null)
                    .Select(x => x.EntryData)
                    .ToList();

            List<ILibraryData> mangaRaw = forceRefresh
                ? null
                : storage?.AllLoadedAuthMangaItems?
                    .Where(x => x?.EntryData != null)
                    .Select(x => x.EntryData)
                    .ToList();

            if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName))
            {
                if (animeRaw == null || animeRaw.Count == 0)
                {
                    try
                    {
                        animeRaw = await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime)
                            .GetLibrary(forceRefresh).ConfigureAwait(false);
                    }
                    catch { }
                }

                // Self-heal once if cached library was saved before genres/studios/duration were fetched
                if (!forceRefresh && animeRaw != null && animeRaw.Count > 0 &&
                    !animeRaw.Any(x => x.Genres != null && x.Genres.Count > 0) &&
                    ResourceLocator.ConnectionInfoProvider?.HasInternetConnection == true)
                {
                    try
                    {
                        var fresh = await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Anime)
                            .GetLibrary(true, silentOnFailure: true).ConfigureAwait(false);
                        if (fresh != null && fresh.Count > 0)
                            animeRaw = fresh;
                    }
                    catch { }
                }

                if (mangaRaw == null || mangaRaw.Count == 0)
                {
                    try
                    {
                        mangaRaw = await new LibraryListQuery(Credentials.UserName, AnimeListWorkModes.Manga)
                            .GetLibrary(forceRefresh).ConfigureAwait(false);
                    }
                    catch { }
                }
            }

            animeRaw ??= new List<ILibraryData>();
            mangaRaw ??= new List<ILibraryData>();

            // Supplement missing metadata from locally cached AnimeDetails (zero network calls)
            var detailCache = new Dictionary<int, AnimeGeneralDetailsData>();
            foreach (var item in animeRaw)
            {
                if (item == null || item.Id <= 0) continue;
                bool needsDetails = (item.Genres == null || item.Genres.Count == 0) ||
                                    (item.Studios == null || item.Studios.Count == 0) ||
                                    item.AverageEpisodeDurationSeconds <= 0;
                if (!needsDetails) continue;
                try
                {
                    var cached = await DataCache.RetrieveAnimeSearchResultsDataStale(item.Id.ToString(), true).ConfigureAwait(false);
                    if (cached != null)
                        detailCache[item.Id] = cached;
                }
                catch { }
            }

            var historyActivity = new Dictionary<DateTime, int>();
            if (Credentials.Authenticated && !string.IsNullOrWhiteSpace(Credentials.UserName))
            {
                try
                {
                    var history = await new ProfileHistoryQuery(Credentials.UserName).GetProfileHistory().ConfigureAwait(false);
                    if (history != null)
                    {
                        foreach (var kv in history)
                        {
                            if (kv.Value == null) continue;
                            foreach (var entry in kv.Value)
                            {
                                if (entry != null && TryParseHistoryDate(entry.Date, out var hDate))
                                {
                                    var d = hDate.Date;
                                    historyActivity[d] = historyActivity.TryGetValue(d, out var c) ? c + 1 : 1;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            var report = ComputeFromData(
                user,
                animeRaw,
                mangaRaw,
                historyActivity,
                filterYear,
                id => detailCache.TryGetValue(id, out var d) ? d : null);

            CoreLog.Info("LocalStats",
                $"ComputeAsync user={user} year={report.Year} filtered={report.IsYearFiltered} anime={report.TotalAnime} manga={report.TotalManga} genres={report.TopGenres.Count} studios={report.TopStudios.Count}");

            return report;
        }

        public static LocalStatsReport ComputeFromData(
            string userName,
            List<ILibraryData> rawAnime,
            List<ILibraryData> rawManga,
            Dictionary<DateTime, int> historyActivity,
            int? filterYear = null,
            Func<int, AnimeGeneralDetailsData> cachedDetailsResolver = null)
        {
            var allAnime = DeduplicateById((rawAnime ?? new List<ILibraryData>()).Where(x => x != null));
            var allManga = DeduplicateById((rawManga ?? new List<ILibraryData>()).Where(x => x != null));

            var availableYears = ExtractAvailableYears(allAnime, allManga);
            var targetYear = filterYear ?? DateTime.Now.Year;
            var isYearFiltered = filterYear.HasValue;
            bool usedUpdateFallback = false;

            List<ILibraryData> animeItems;
            List<ILibraryData> mangaItems;

            if (isYearFiltered)
            {
                animeItems = new List<ILibraryData>();
                foreach (var x in allAnime)
                {
                    if (MatchesYear(x, targetYear, out bool viaUpdate))
                    {
                        animeItems.Add(x);
                        if (viaUpdate) usedUpdateFallback = true;
                    }
                }

                mangaItems = new List<ILibraryData>();
                foreach (var x in allManga)
                {
                    if (MatchesYear(x, targetYear, out bool viaUpdate))
                    {
                        mangaItems.Add(x);
                        if (viaUpdate) usedUpdateFallback = true;
                    }
                }
            }
            else
            {
                animeItems = allAnime;
                mangaItems = allManga;
            }

            // Exclude untouched PlanToWatch/PlanToRead entries from watched/read analytics
            var watchedAnime = animeItems
                .Where(x => x.MyStatus != AnimeStatus.PlanToWatch || x.MyEpisodes > 0)
                .ToList();
            var readManga = mangaItems
                .Where(x => x.MyStatus != AnimeStatus.PlanToWatch || x.MyEpisodes > 0 || (x is MangaLibraryItemData m && m.MyVolumes > 0))
                .ToList();

            var report = new LocalStatsReport
            {
                UserName = string.IsNullOrWhiteSpace(userName) ? "Guest" : userName,
                Year = targetYear,
                IsYearFiltered = isYearFiltered,
                YearFilterUsesUpdateFallback = isYearFiltered && usedUpdateFallback,
                AvailableYears = availableYears,
                TotalAnime = animeItems.Count,
                CompletedAnime = animeItems.Count(x => x.MyStatus == AnimeStatus.Completed),
                WatchingAnime = animeItems.Count(x => x.MyStatus == AnimeStatus.Watching),
                PlanToWatchAnime = animeItems.Count(x => x.MyStatus == AnimeStatus.PlanToWatch),
                OnHoldAnime = animeItems.Count(x => x.MyStatus == AnimeStatus.OnHold),
                DroppedAnime = animeItems.Count(x => x.MyStatus == AnimeStatus.Dropped),
                RewatchedTotal = watchedAnime.Sum(x => Math.Max(0, x.RewatchingCount)),
                TotalEpisodes = watchedAnime.Sum(x => Math.Max(0, x.MyEpisodes)),
                TotalManga = mangaItems.Count,
                CompletedManga = mangaItems.Count(x => x.MyStatus == AnimeStatus.Completed),
                ReadingManga = mangaItems.Count(x => x.MyStatus == AnimeStatus.Watching),
                OnHoldManga = mangaItems.Count(x => x.MyStatus == AnimeStatus.OnHold),
                DroppedManga = mangaItems.Count(x => x.MyStatus == AnimeStatus.Dropped),
                PlanToReadManga = mangaItems.Count(x => x.MyStatus == AnimeStatus.PlanToWatch),
                TotalChapters = readManga.Sum(x => Math.Max(0, x.MyEpisodes)),
                TotalVolumes = readManga.OfType<MangaLibraryItemData>().Sum(x => Math.Max(0, x.MyVolumes))
            };

            // Watch time using actual average episode duration when present
            double totalSeconds = 0;
            bool anyExactDuration = false;
            int epEntries = 0;
            int exactEpEntries = 0;
            var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var studioGroups = new Dictionary<string, (int Count, double ScoreSum, int ScoreCount)>(StringComparer.OrdinalIgnoreCase);
            var decadeCounts = new Dictionary<string, int>();
            var seasonCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var sourceCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in watchedAnime)
            {
                var details = cachedDetailsResolver?.Invoke(item.Id);

                int epSeconds = item.AverageEpisodeDurationSeconds;
                if (epSeconds <= 0 && details != null)
                    epSeconds = ParseDurationSeconds(details.Duration);

                if (item.MyEpisodes > 0)
                    epEntries++;

                if (epSeconds > 0)
                {
                    anyExactDuration = true;
                    if (item.MyEpisodes > 0) exactEpEntries++;
                }
                else
                {
                    epSeconds = 24 * 60;
                }

                totalSeconds += Math.Max(0, item.MyEpisodes) * (double)epSeconds;

                var genres = (item.Genres != null && item.Genres.Count > 0)
                    ? item.Genres
                    : details?.Genres;
                if (genres != null)
                {
                    foreach (var g in genres.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
                        genreCounts[g] = genreCounts.TryGetValue(g, out var gc) ? gc + 1 : 1;
                }

                var studios = (item.Studios != null && item.Studios.Count > 0)
                    ? item.Studios
                    : details?.Studios;
                if (studios != null)
                {
                    foreach (var st in studios.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        studioGroups.TryGetValue(st, out var cur);
                        cur.Count++;
                        if (item.MyScore > 0)
                        {
                            cur.ScoreSum += item.MyScore;
                            cur.ScoreCount++;
                        }
                        studioGroups[st] = cur;
                    }
                }

                var airDate = !string.IsNullOrWhiteSpace(item.AirStartDate) ? item.AirStartDate : details?.StartDate;
                var decade = ResolveDecadeLabel(airDate);
                if (!string.IsNullOrEmpty(decade))
                    decadeCounts[decade] = decadeCounts.TryGetValue(decade, out var dc) ? dc + 1 : 1;

                if (TryParseMalDate(airDate, out var airDt))
                {
                    var season = airDt.Month switch
                    {
                        1 or 2 or 3 => "Winter",
                        4 or 5 or 6 => "Spring",
                        7 or 8 or 9 => "Summer",
                        _ => "Fall"
                    };
                    seasonCounts[season] = seasonCounts.TryGetValue(season, out var sc2) ? sc2 + 1 : 1;
                }

                var src = FormatSourceName(item.Source);
                if (!string.IsNullOrEmpty(src))
                    sourceCounts[src] = sourceCounts.TryGetValue(src, out var sc) ? sc + 1 : 1;
            }

            report.HasExactWatchTime = anyExactDuration;
            report.IsFullyExactWatchTime = epEntries > 0 && exactEpEntries == epEntries;
            report.EstimatedHours = (int)Math.Round(totalSeconds / 3600.0);

            var mangaGenreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in readManga)
            {
                if (item.Genres == null) continue;
                foreach (var g in item.Genres.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
                    mangaGenreCounts[g] = mangaGenreCounts.TryGetValue(g, out var gc) ? gc + 1 : 1;
            }

            var scoredManga = readManga.Where(x => x.MyScore > 0).ToList();
            report.MangaScoredCount = scoredManga.Count;
            report.MangaTensCount = scoredManga.Count(x => x.MyScore >= 9.5f);
            report.MangaMeanScore = scoredManga.Count > 0 ? Math.Round(scoredManga.Average(x => (double)x.MyScore), 2) : 0.0;
            foreach (var item in scoredManga)
            {
                var bucket = (int)Math.Round(item.MyScore);
                if (bucket >= 1 && bucket <= 10)
                    report.MangaScoreCounts[bucket]++;
            }

            int totalMangaForPct = Math.Max(1, readManga.Count);
            report.MangaTopGenres = mangaGenreCounts
                .OrderByDescending(kv => kv.Value)
                .Take(8)
                .Select(kv => new StatBucket
                {
                    Label = kv.Key,
                    Count = kv.Value,
                    Percent = (int)Math.Round(100.0 * kv.Value / totalMangaForPct)
                })
                .ToList();

            var topMangaOrdered = scoredManga
                .OrderByDescending(x => x.MyScore)
                .ThenByDescending(x => x.MyEpisodes)
                .Take(5)
                .ToList();
            if (topMangaOrdered.Count == 0)
            {
                topMangaOrdered = readManga
                    .OrderByDescending(x => x.MyEpisodes)
                    .Take(5)
                    .ToList();
            }
            report.TopMangaEntries = topMangaOrdered.Select(x => new TopAnimeEntry
            {
                MalId = x.Id,
                Title = x.Title,
                ImgUrl = MalImageUrl.Normalize(x.ImgUrl),
                Score = x.MyScore,
                Episodes = x.MyEpisodes
            }).ToList();
            report.TopMangaTitle = topMangaOrdered.FirstOrDefault()?.Title;

            // Scores + Community Bias + Hidden Gem / Hot Take
            var scored = watchedAnime.Where(x => x.MyScore > 0).ToList();
            report.ScoredCount = scored.Count;
            report.TensCount = scored.Count(x => x.MyScore >= 9.5f);
            report.MeanScore = scored.Count > 0 ? scored.Average(x => (double)x.MyScore) : 0.0;

            var scoredWithGlobal = scored.Where(x => x.GlobalScore > 0).ToList();
            report.CommunityMeanScore = scoredWithGlobal.Count > 0 ? scoredWithGlobal.Average(x => (double)x.GlobalScore) : 0.0;

            if (scoredWithGlobal.Count > 0)
            {
                var gem = scoredWithGlobal.OrderByDescending(x => x.MyScore - x.GlobalScore).First();
                if (gem.MyScore - gem.GlobalScore > 0.25)
                {
                    report.HiddenGem = new ScoreComparisonEntry
                    {
                        MalId = gem.Id,
                        Title = gem.Title,
                        ImgUrl = MalImageUrl.Normalize(gem.ImgUrl),
                        MyScore = gem.MyScore,
                        GlobalScore = gem.GlobalScore
                    };
                }

                var hot = scoredWithGlobal.OrderBy(x => x.MyScore - x.GlobalScore).First();
                if (hot.MyScore - hot.GlobalScore < -0.25)
                {
                    report.HotTake = new ScoreComparisonEntry
                    {
                        MalId = hot.Id,
                        Title = hot.Title,
                        ImgUrl = MalImageUrl.Normalize(hot.ImgUrl),
                        MyScore = hot.MyScore,
                        GlobalScore = hot.GlobalScore
                    };
                }
            }

            foreach (var item in scored)
            {
                var bucket = (int)Math.Round(item.MyScore);
                if (bucket >= 1 && bucket <= 10)
                    report.ScoreCounts[bucket]++;
            }

            int totalForPct = Math.Max(1, watchedAnime.Count);
            report.FormatBreakdown = watchedAnime
                .GroupBy(x => FormatTypeName(x.Type))
                .Select(g => new StatBucket
                {
                    Label = g.Key,
                    Count = g.Count(),
                    Percent = (int)Math.Round(100.0 * g.Count() / totalForPct)
                })
                .OrderByDescending(b => b.Count)
                .ToList();

            if (report.FormatBreakdown.Count > 0 && watchedAnime.Count > 0)
                report.TopFormatLabel = $"{report.FormatBreakdown[0].Label} ({report.FormatBreakdown[0].Percent}%)";

            // Percent = share of anime entries tagged with each genre.
            report.TopGenres = genreCounts
                .OrderByDescending(kv => kv.Value)
                .Take(8)
                .Select(kv => new StatBucket
                {
                    Label = kv.Key,
                    Count = kv.Value,
                    Percent = (int)Math.Round(100.0 * kv.Value / totalForPct)
                })
                .ToList();
            if (report.TopGenres.Count > 0)
                report.TopGenreLabel = $"{report.TopGenres[0].Label} ({report.TopGenres[0].Percent}%)";

            report.TopStudios = studioGroups
                .OrderByDescending(kv => kv.Value.Count)
                .ThenByDescending(kv => kv.Value.ScoreCount > 0 ? kv.Value.ScoreSum / kv.Value.ScoreCount : 0)
                .Take(6)
                .Select(kv => new StudioStat
                {
                    Name = kv.Key,
                    Count = kv.Value.Count,
                    MeanScore = kv.Value.ScoreCount > 0 ? Math.Round(kv.Value.ScoreSum / kv.Value.ScoreCount, 2) : 0
                })
                .ToList();
            if (report.TopStudios.Count > 0)
                report.TopStudioLabel = report.TopStudios[0].Name;

            var decadeOrder = new[] { "<1990", "1990s", "2000s", "2010s", "2020s" };
            report.DecadeBreakdown = decadeOrder
                .Where(d => decadeCounts.ContainsKey(d))
                .Select(d => new StatBucket
                {
                    Label = d,
                    Count = decadeCounts[d],
                    Percent = (int)Math.Round(100.0 * decadeCounts[d] / totalForPct)
                })
                .ToList();
            if (decadeCounts.Count > 0)
                report.FavoriteDecadeLabel = decadeCounts.OrderByDescending(kv => kv.Value).First().Key;
            if (seasonCounts.Count > 0)
                report.FavoriteSeasonLabel = seasonCounts.OrderByDescending(kv => kv.Value).First().Key;

            report.SourceBreakdown = sourceCounts
                .OrderByDescending(kv => kv.Value)
                .Take(6)
                .Select(kv => new StatBucket
                {
                    Label = kv.Key,
                    Count = kv.Value,
                    Percent = (int)Math.Round(100.0 * kv.Value / totalForPct)
                })
                .ToList();

            var topOrdered = scored
                .OrderByDescending(x => x.MyScore)
                .ThenByDescending(x => x.MyEpisodes)
                .Take(5)
                .ToList();

            if (topOrdered.Count == 0)
            {
                topOrdered = watchedAnime
                    .OrderByDescending(x => x.MyEpisodes)
                    .Take(5)
                    .ToList();
            }

            report.TopRatedEntries = topOrdered.Select(x => new TopAnimeEntry
            {
                MalId = x.Id,
                Title = x.Title,
                ImgUrl = MalImageUrl.Normalize(x.ImgUrl),
                Score = x.MyScore,
                Episodes = x.MyEpisodes
            }).ToList();

            report.TopRatedTitles = topOrdered
                .Select(x => x.MyScore > 0 ? $"{x.Title} ({x.MyScore:0.#})" : x.Title)
                .ToList();

            // Build daily activity map from History + Library dates
            var activity = new Dictionary<DateTime, int>();
            void AddDay(DateTime dt, int weight = 1)
            {
                var d = dt.Date;
                if (d.Year < 2005 || d > DateTime.Today.AddDays(1))
                    return;
                if (isYearFiltered && d.Year != targetYear)
                    return;
                activity[d] = activity.TryGetValue(d, out var c) ? c + weight : weight;
            }

            foreach (var item in watchedAnime.Concat(readManga))
            {
                bool hasEnd = TryParseMalDate(item.MyEndDate, out var ed);
                bool hasStart = TryParseMalDate(item.MyStartDate, out var sd);
                if (hasEnd)
                    AddDay(ed, 1);
                if (hasStart)
                    AddDay(sd, 1);
                if (!hasEnd && !hasStart && item.LastWatched > DateTime.MinValue.AddYears(1))
                    AddDay(item.LastWatched, 1);
            }

            if (historyActivity != null)
            {
                foreach (var kv in historyActivity)
                    AddDay(kv.Key, kv.Value);
            }

            report.DailyActivity = activity;
            report.ActiveDaysCount = activity.Count;
            ComputeStreaks(activity, out var currentStreak, out var longestStreak);
            report.CurrentStreakDays = currentStreak;
            report.LongestStreakDays = longestStreak;

            if (activity.Count > 0)
            {
                var peakMonth = activity
                    .GroupBy(kv => kv.Key.Month)
                    .OrderByDescending(g => g.Sum(x => x.Value))
                    .First().Key;
                report.PeakMonthLabel = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(peakMonth);

                var peakDay = activity
                    .GroupBy(kv => kv.Key.DayOfWeek)
                    .OrderByDescending(g => g.Sum(x => x.Value))
                    .First().Key;
                report.PeakWeekdayLabel = peakDay.ToString() + "s";
            }
            else
            {
                report.PeakMonthLabel = "—";
                report.PeakWeekdayLabel = "—";
            }

            report.Achievements = BuildAchievements(report, genreCounts.Count, decadeCounts.Count);
            AssignPersona(report);
            return report;
        }

        private static List<ILibraryData> DeduplicateById(IEnumerable<ILibraryData> items)
        {
            var seen = new HashSet<int>();
            var result = new List<ILibraryData>();
            foreach (var item in items)
            {
                if (item.Id > 0)
                {
                    if (!seen.Add(item.Id))
                        continue;
                }
                result.Add(item);
            }
            return result;
        }

        private static List<int> ExtractAvailableYears(List<ILibraryData> anime, List<ILibraryData> manga)
        {
            var years = new HashSet<int>();
            int currentYear = DateTime.Now.Year;
            years.Add(currentYear);

            foreach (var item in anime.Concat(manga))
            {
                if (item.MyStatus == AnimeStatus.PlanToWatch && item.MyEpisodes <= 0)
                    continue;
                if (TryParseMalDate(item.MyEndDate, out var ed))
                {
                    if (ed.Year >= 2006 && ed.Year <= currentYear)
                        years.Add(ed.Year);
                }
                else if (TryParseMalDate(item.MyStartDate, out var sd))
                {
                    if (sd.Year >= 2006 && sd.Year <= currentYear)
                        years.Add(sd.Year);
                }
                else if (item.LastWatched.Year >= 2006 && item.LastWatched.Year <= currentYear)
                {
                    years.Add(item.LastWatched.Year);
                }
            }

            return years.OrderByDescending(y => y).Take(6).ToList();
        }

        private static bool MatchesYear(ILibraryData item, int year, out bool viaUpdateFallback)
        {
            viaUpdateFallback = false;
            if (item == null)
                return false;
            if (item.MyStatus == AnimeStatus.PlanToWatch)
                return false;

            // Explicit finish date takes priority over updated_at so editing an older show
            // (score/tag/comment) never dumps its episodes into the current year.
            if (TryParseMalDate(item.MyEndDate, out var ed))
                return ed.Year == year;

            // Explicit start date without finish date avoids attributing multi-year ongoing
            // shows' entire episode history to later years.
            if (TryParseMalDate(item.MyStartDate, out var sd))
                return sd.Year == year;

            if (item.LastWatched.Year == year)
            {
                viaUpdateFallback = true;
                return true;
            }
            return false;
        }

        public static int ParseDurationSeconds(string rawDuration)
        {
            if (string.IsNullOrWhiteSpace(rawDuration))
                return 0;

            int hours = 0;
            int mins = 0;
            int secs = 0;

            var hrMatch = Regex.Match(rawDuration, @"(\d+)\s*hr", RegexOptions.IgnoreCase);
            if (hrMatch.Success) int.TryParse(hrMatch.Groups[1].Value, out hours);

            var minMatch = Regex.Match(rawDuration, @"(\d+)\s*min", RegexOptions.IgnoreCase);
            if (minMatch.Success) int.TryParse(minMatch.Groups[1].Value, out mins);

            var secMatch = Regex.Match(rawDuration, @"(\d+)\s*sec", RegexOptions.IgnoreCase);
            if (secMatch.Success) int.TryParse(secMatch.Groups[1].Value, out secs);

            return hours * 3600 + mins * 60 + secs;
        }

        private static string ResolveDecadeLabel(string airStartDate)
        {
            if (!TryParseMalDate(airStartDate, out var dt))
                return null;
            int y = dt.Year;
            if (y < 1990) return "<1990";
            if (y < 2000) return "1990s";
            if (y < 2010) return "2000s";
            if (y < 2020) return "2010s";
            return "2020s";
        }

        private static string FormatSourceName(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return null;
            return source.ToLowerInvariant() switch
            {
                "manga" => "Manga",
                "light_novel" => "Light Novel",
                "original" => "Original",
                "visual_novel" => "Visual Novel",
                "web_manga" => "Web Manga",
                "4_koma_manga" => "4-Koma",
                "novel" => "Novel",
                "game" => "Game",
                "web_novel" => "Web Novel",
                "other" => "Other",
                _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(source.Replace('_', ' '))
            };
        }

        private static void AssignPersona(LocalStatsReport r)
        {
            if (r.IsEmpty)
            {
                r.PersonaTitle = "Getting Started";
                r.PersonaTagline = "Add anime or manga to unlock your recap.";
                return;
            }

            if (!r.HasAnime && r.HasManga)
            {
                if (r.TotalChapters >= 500)
                {
                    r.PersonaTitle = "The Page Turner";
                    r.PersonaTagline = "You don't just read manga — you devour worlds.";
                }
                else if (r.CompletedManga >= 10 && (double)r.CompletedManga / r.TotalManga >= 0.6)
                {
                    r.PersonaTitle = "The Completionist";
                    r.PersonaTagline = "No volume left unfinished on your shelf.";
                }
                else if (r.MangaScoredCount >= 10 && r.MangaMeanScore > 0 && r.MangaMeanScore < 7.2)
                {
                    r.PersonaTitle = "The Manga Critic";
                    r.PersonaTagline = "Sharp taste. Only masterpieces earn a 10.";
                }
                else if (r.LongestStreakDays >= 7)
                {
                    r.PersonaTitle = "The Daily Ritual";
                    r.PersonaTagline = "Consistency is your superpower.";
                }
                else
                {
                    r.PersonaTitle = "The Avid Reader";
                    r.PersonaTagline = "Always chasing the next great chapter.";
                }
                return;
            }

            if (r.TotalEpisodes >= 500)
            {
                r.PersonaTitle = "The Marathoner";
                r.PersonaTagline = "You don't just watch anime — you live in it.";
            }
            else if (r.CompletedAnime >= 20 && r.TotalAnime > 0 && (double)r.CompletedAnime / r.TotalAnime >= 0.6)
            {
                r.PersonaTitle = "The Completionist";
                r.PersonaTagline = "No cliffhanger left unfinished on your watch.";
            }
            else if (r.ScoredCount >= 15 && r.MeanScore > 0 && r.MeanScore < 7.2)
            {
                r.PersonaTitle = "The Connoisseur";
                r.PersonaTagline = "High standards. Only masterpieces earn a 10.";
            }
            else if (r.LongestStreakDays >= 7)
            {
                r.PersonaTitle = "The Daily Ritual";
                r.PersonaTagline = "Consistency is your superpower.";
            }
            else
            {
                r.PersonaTitle = "The Season Explorer";
                r.PersonaTagline = "Always chasing the next great story.";
            }
        }

        private static string FormatTypeName(int type)
        {
            return ((AnimeType)type) switch
            {
                AnimeType.TV => "TV",
                AnimeType.Movie => "Movie",
                AnimeType.OVA => "OVA",
                AnimeType.ONA => "ONA",
                AnimeType.Special => "Special",
                AnimeType.Music => "Music",
                _ => "Other"
            };
        }

        private static bool TryParseMalDate(string raw, out DateTime dt)
        {
            dt = default;
            if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("0000", StringComparison.Ordinal))
                return false;
            if (raw.EndsWith("-00-00", StringComparison.Ordinal) && int.TryParse(raw.Substring(0, 4), out int yr))
            {
                dt = new DateTime(yr, 1, 1);
                return true;
            }
            if (raw.EndsWith("-00", StringComparison.Ordinal) && raw.Length >= 7 &&
                int.TryParse(raw.Substring(0, 4), out int y2) && int.TryParse(raw.Substring(5, 2), out int m2))
            {
                dt = new DateTime(y2, Math.Clamp(m2, 1, 12), 1);
                return true;
            }
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt);
        }

        private static bool TryParseHistoryDate(string raw, out DateTime dt)
        {
            dt = default;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            if (raw.Contains("Today", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("hour", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("minute", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("second", StringComparison.OrdinalIgnoreCase))
            {
                dt = DateTime.Today;
                return true;
            }
            if (raw.Contains("Yesterday", StringComparison.OrdinalIgnoreCase))
            {
                dt = DateTime.Today.AddDays(-1);
                return true;
            }
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt);
        }

        private static void ComputeStreaks(Dictionary<DateTime, int> activity, out int current, out int longest)
        {
            current = 0;
            longest = 0;
            if (activity.Count == 0)
                return;

            var orderedDays = activity.Keys.OrderBy(d => d).ToList();
            var run = 1;
            longest = 1;
            for (int i = 1; i < orderedDays.Count; i++)
            {
                if ((orderedDays[i] - orderedDays[i - 1]).TotalDays == 1)
                {
                    run++;
                    if (run > longest) longest = run;
                }
                else
                {
                    run = 1;
                }
            }

            var cursor = activity.ContainsKey(DateTime.Today)
                ? DateTime.Today
                : (activity.ContainsKey(DateTime.Today.AddDays(-1)) ? DateTime.Today.AddDays(-1) : DateTime.MinValue);

            if (cursor != DateTime.MinValue)
            {
                while (activity.ContainsKey(cursor))
                {
                    current++;
                    cursor = cursor.AddDays(-1);
                }
            }
        }

        private static List<AchievementItem> BuildAchievements(LocalStatsReport r, int distinctGenres, int distinctDecades)
        {
            if (r.IsEmpty)
                return new List<AchievementItem>();

            var list = new List<AchievementItem>();

            if (r.HasAnime)
            {
                int maxStudio = r.TopStudios.Count > 0 ? r.TopStudios[0].Count : 0;
                int gemDiffTenths = r.HiddenGem != null ? (int)Math.Max(0, Math.Round((r.HiddenGem.MyScore - r.HiddenGem.GlobalScore) * 10)) : 0;

                list.Add(new AchievementItem { Id = "ep_10", Title = "First Steps", Description = "Watch 10 anime episodes", Current = r.TotalEpisodes, Target = 10, Unlocked = r.TotalEpisodes >= 10 });
                list.Add(new AchievementItem { Id = "ep_100", Title = "Century Club", Description = "Watch 100 anime episodes", Current = r.TotalEpisodes, Target = 100, Unlocked = r.TotalEpisodes >= 100 });
                list.Add(new AchievementItem { Id = "ep_1000", Title = "Otaku Veteran", Description = "Watch 1,000 anime episodes", Current = r.TotalEpisodes, Target = 1000, Unlocked = r.TotalEpisodes >= 1000 });
                list.Add(new AchievementItem { Id = "comp_25", Title = "Completionist", Description = "Complete 25 anime series", Current = r.CompletedAnime, Target = 25, Unlocked = r.CompletedAnime >= 25 });
                list.Add(new AchievementItem { Id = "score_20", Title = "Series Critic", Description = "Score 20 anime titles", Current = r.ScoredCount, Target = 20, Unlocked = r.ScoredCount >= 20 });
                list.Add(new AchievementItem { Id = "genre_10", Title = "Genre Explorer", Description = "Watch anime across 10 different genres", Current = distinctGenres, Target = 10, Unlocked = distinctGenres >= 10 });
                list.Add(new AchievementItem { Id = "studio_5", Title = "Studio Loyalist", Description = "Watch 5+ anime from one studio", Current = maxStudio, Target = 5, Unlocked = maxStudio >= 5 });
                list.Add(new AchievementItem { Id = "decade_3", Title = "Time Traveler", Description = "Watch anime from 3+ release decades", Current = distinctDecades, Target = 3, Unlocked = distinctDecades >= 3 });
                list.Add(new AchievementItem { Id = "hidden_gem", Title = "Against the Grain", Description = "Rate a show +2.0 above MAL community", Current = gemDiffTenths, Target = 20, Unlocked = gemDiffTenths >= 20 });
            }

            list.Add(new AchievementItem { Id = "streak_7", Title = "Streak Master", Description = "Reach a 7-day activity streak", Current = r.LongestStreakDays, Target = 7, Unlocked = r.LongestStreakDays >= 7 });

            if (r.HasManga)
            {
                list.Add(new AchievementItem { Id = "manga_100", Title = "Page Turner", Description = "Read 100 manga chapters", Current = r.TotalChapters, Target = 100, Unlocked = r.TotalChapters >= 100 });
                list.Add(new AchievementItem { Id = "manga_10", Title = "Shelf Curator", Description = "Read 10 manga series", Current = r.TotalManga - r.PlanToReadManga, Target = 10, Unlocked = (r.TotalManga - r.PlanToReadManga) >= 10 });
                list.Add(new AchievementItem { Id = "manga_score_10", Title = "Manga Critic", Description = "Score 10 manga titles", Current = r.MangaScoredCount, Target = 10, Unlocked = r.MangaScoredCount >= 10 });
            }

            return list;
        }
    }
}
