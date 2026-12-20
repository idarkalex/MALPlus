using System;
using System.Collections.Generic;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.BL;

namespace MALPlus.Tests;

public class LocalStatsCalculatorTests
{
    [Fact]
    public void ComputeFromData_ComputesExactWatchTime_Genres_Studios_Decades_And_CommunityBias()
    {
        var anime = new List<ILibraryData>
        {
            new AnimeLibraryItemData
            {
                Id = 1,
                Title = "Movie Hit",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 1,
                MyScore = 10,
                GlobalScore = 7.5f,
                AverageEpisodeDurationSeconds = 7200, // 2 hours
                AirStartDate = "1998-04-03",
                LastWatched = new DateTime(2026, 3, 15),
                Genres = new List<string> { "Sci-Fi", "Action" },
                Studios = new List<string> { "Sunrise" },
                Source = "original"
            },
            new AnimeLibraryItemData
            {
                Id = 2,
                Title = "TV Classic",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 10,
                MyScore = 5,
                GlobalScore = 8.6f,
                AverageEpisodeDurationSeconds = 0, // falls back to 24 min -> 4 hours
                AirStartDate = "2024-01-05",
                LastWatched = new DateTime(2026, 4, 1),
                Genres = new List<string> { "Action", "Drama" },
                Studios = new List<string> { "MAPPA" },
                Source = "manga"
            }
        };

        var manga = new List<ILibraryData>
        {
            new MangaLibraryItemData
            {
                Id = 100,
                Title = "Test Manga",
                MyStatus = AnimeStatus.Watching,
                MyEpisodes = 42,
                MyVolumes = 5,
                MyScore = 9,
                LastWatched = new DateTime(2026, 5, 2)
            }
        };

        var report = LocalStatsCalculator.ComputeFromData(
            "Tester",
            anime,
            manga,
            new Dictionary<DateTime, int>(),
            filterYear: 2026);

        Assert.True(report.IsYearFiltered);
        Assert.True(report.HasExactWatchTime);
        Assert.Equal(6, report.EstimatedHours); // 2h + 4h
        Assert.Equal("Action", report.TopGenres[0].Label);
        Assert.Equal(2, report.TopGenres[0].Count);
        Assert.Equal(2, report.TopStudios.Count);
        Assert.Equal(2, report.DecadeBreakdown.Count); // 1990s, 2020s
        Assert.Equal("Movie Hit", report.HiddenGem?.Title);
        Assert.Equal("TV Classic", report.HotTake?.Title);
        Assert.Equal(42, report.TotalChapters);
        Assert.Equal(5, report.TotalVolumes);
        Assert.Equal("Test Manga", report.TopMangaTitle);
    }

    [Fact]
    public void ComputeFromData_YearFilterExcludesOlderEntries_WhileAllTimeIncludesAll()
    {
        var anime = new List<ILibraryData>
        {
            new AnimeLibraryItemData
            {
                Id = 10,
                Title = "Recent Show",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 12,
                LastWatched = new DateTime(2026, 2, 10)
            },
            new AnimeLibraryItemData
            {
                Id = 11,
                Title = "Old Show",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 24,
                MyEndDate = "2021-08-20",
                LastWatched = new DateTime(2021, 8, 20)
            }
        };

        var yearReport = LocalStatsCalculator.ComputeFromData("Tester", anime, null, null, filterYear: 2026);
        var allReport = LocalStatsCalculator.ComputeFromData("Tester", anime, null, null, filterYear: null);

        Assert.True(yearReport.IsYearFiltered);
        Assert.Equal(1, yearReport.TotalAnime);
        Assert.Equal(12, yearReport.TotalEpisodes);

        Assert.False(allReport.IsYearFiltered);
        Assert.Equal(2, allReport.TotalAnime);
        Assert.Equal(36, allReport.TotalEpisodes);
        Assert.Contains(2026, allReport.AvailableYears);
        Assert.Contains(2021, allReport.AvailableYears);
    }

    [Theory]
    [InlineData("24 min per ep", 1440)]
    [InlineData("1 hr 55 min", 6900)]
    [InlineData("45 sec", 45)]
    public void ParseDurationSeconds_ParsesExpectedValues(string raw, int expectedSeconds)
    {
        Assert.Equal(expectedSeconds, LocalStatsCalculator.ParseDurationSeconds(raw));
    }

    [Fact]
    public void ComputeFromData_DoesNotCountEditedOldShows_OngoingOlderShows_OrPlanToWatch_InYearFilter()
    {
        var anime = new List<ILibraryData>
        {
            // Finished in 2021, score edited in 2026 -> must NOT dump 220 eps into 2026
            new AnimeLibraryItemData
            {
                Id = 1,
                Title = "Old Finished Edited",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 220,
                MyEndDate = "2021-05-10",
                LastWatched = new DateTime(2026, 2, 1)
            },
            // Started in 2018, still watching, updated in 2026 -> must NOT dump 1100 eps into 2026
            new AnimeLibraryItemData
            {
                Id = 2,
                Title = "Long Ongoing",
                MyStatus = AnimeStatus.Watching,
                MyEpisodes = 1100,
                MyStartDate = "2018-01-01",
                LastWatched = new DateTime(2026, 3, 1)
            },
            // Added to PlanToWatch in 2026 -> must NOT appear in 2026 stats
            new AnimeLibraryItemData
            {
                Id = 3,
                Title = "Planned",
                MyStatus = AnimeStatus.PlanToWatch,
                MyEpisodes = 0,
                LastWatched = new DateTime(2026, 4, 1)
            },
            // Actually finished in 2026 -> MUST count
            new AnimeLibraryItemData
            {
                Id = 4,
                Title = "Actual 2026",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 12,
                MyEndDate = "2026-06-15",
                LastWatched = new DateTime(2026, 6, 15)
            },
            // Duplicate of Id=4 -> must NOT double count
            new AnimeLibraryItemData
            {
                Id = 4,
                Title = "Actual 2026",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 12,
                MyEndDate = "2026-06-15",
                LastWatched = new DateTime(2026, 6, 15)
            }
        };

        var r2026 = LocalStatsCalculator.ComputeFromData("Tester", anime, null, null, filterYear: 2026);
        Assert.True(r2026.IsYearFiltered);
        Assert.False(r2026.YearFilterUsesUpdateFallback);
        Assert.Equal(1, r2026.TotalAnime);
        Assert.Equal(12, r2026.TotalEpisodes);
        Assert.True(r2026.HasAnime);
        Assert.False(r2026.HasManga);
        Assert.DoesNotContain(r2026.Achievements, a => a.Id.StartsWith("manga_", StringComparison.Ordinal));

        // Empty year must stay empty (no silent All-Time fallback)
        var r2020 = LocalStatsCalculator.ComputeFromData("Tester", anime, null, null, filterYear: 2020);
        Assert.True(r2020.IsYearFiltered);
        Assert.True(r2020.IsEmpty);
        Assert.Equal(0, r2020.TotalAnime);
        Assert.Equal(0, r2020.TotalEpisodes);
        Assert.Empty(r2020.Achievements);
        Assert.Equal("Getting Started", r2020.PersonaTitle);
    }

    [Fact]
    public void ComputeFromData_MangaOnlyUser_PopulatesMangaStatsAndOmitsAnimeAchievements()
    {
        var manga = new List<ILibraryData>
        {
            new MangaLibraryItemData
            {
                Id = 201,
                Title = "Berserk",
                MyStatus = AnimeStatus.Watching,
                MyEpisodes = 376,
                MyVolumes = 42,
                MyScore = 10,
                Genres = new List<string> { "Action", "Seinen" },
                LastWatched = new DateTime(2026, 5, 1)
            },
            new MangaLibraryItemData
            {
                Id = 202,
                Title = "Monster",
                MyStatus = AnimeStatus.Completed,
                MyEpisodes = 162,
                MyVolumes = 18,
                MyScore = 9,
                Genres = new List<string> { "Mystery", "Seinen" },
                MyEndDate = "2026-03-10"
            }
        };

        var report = LocalStatsCalculator.ComputeFromData("Reader", new List<ILibraryData>(), manga, null, filterYear: null);

        Assert.False(report.HasAnime);
        Assert.True(report.HasManga);
        Assert.False(report.IsEmpty);
        Assert.Equal(538, report.TotalChapters);
        Assert.Equal(60, report.TotalVolumes);
        Assert.Equal(1, report.CompletedManga);
        Assert.Equal(1, report.ReadingManga);
        Assert.Equal(1, report.MangaTensCount);
        Assert.Equal(9.5, report.MangaMeanScore);
        Assert.Equal("Seinen", report.MangaTopGenres[0].Label);
        Assert.Equal("Berserk", report.TopMangaEntries[0].Title);
        Assert.Equal("The Page Turner", report.PersonaTitle);
        Assert.DoesNotContain(report.Achievements, a => a.Id.StartsWith("ep_", StringComparison.Ordinal));
        Assert.Contains(report.Achievements, a => a.Id == "manga_100");
    }
}
