using System.Text.Json;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Library;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class StartupDiscoveryOptimizationsTests
{
    [Fact]
    public void BuildFastAnchorsFromEntries_UsesLibraryGenresAndFiltersInvalidEntries()
    {
        var entries = new List<AnimeLibraryItemData>
        {
            new()
            {
                MalId = 1,
                Title = "Frieren",
                MyStatus = AnimeStatus.Completed,
                MyScore = 10,
                Genres = new List<string> { "Adventure", "Drama" }
            },
            new()
            {
                MalId = 2,
                Title = "Frieren Season 2",
                MyStatus = AnimeStatus.Completed,
                MyScore = 9,
                Genres = new List<string> { "Adventure" }
            },
            new()
            {
                MalId = 3,
                Title = "Planned Show",
                MyStatus = AnimeStatus.PlanToWatch,
                MyScore = 0,
                Genres = new List<string> { "Action" }
            },
            new()
            {
                MalId = 4,
                Title = "Dropped Show",
                MyStatus = AnimeStatus.Dropped,
                MyScore = 3,
                Genres = new List<string> { "Comedy" }
            },
            new()
            {
                MalId = 5,
                Title = "Monster",
                MyStatus = AnimeStatus.Completed,
                MyScore = 9,
                Genres = new List<string> { "Mystery" }
            }
        };

        var anchors = HomeDiscoveryService.BuildFastAnchorsFromEntries(entries, out var primaryGenres);

        Assert.Equal(2, anchors.Count);
        Assert.Equal(1, anchors[0].MalId);
        Assert.Equal(5, anchors[1].MalId);
        Assert.Equal("Adventure", primaryGenres[1]);
        Assert.Equal("Mystery", primaryGenres[5]);
    }

    [Fact]
    public void FilterEligiblePickCandidates_ExcludesLibraryAndNonWatchable()
    {
        var pool = new List<DiscoveryItem>
        {
            new() { Id = 10, Title = "In Library", Type = "TV" },
            new() { Id = 11, Title = "Music Clip", Type = "Music" },
            new() { Id = 12, Title = "Upcoming", Type = "TV", Status = "Not yet aired" },
            new() { Id = 13, Title = "Valid Candidate", Type = "TV", Score = 8.4 }
        };

        var exclude = new HashSet<int> { 10 };
        var eligible = HomeDiscoveryService.FilterEligiblePickCandidates(pool, exclude, DiscoverySequelGate.Empty);

        Assert.Single(eligible);
        Assert.Equal(13, eligible[0].Id);
    }

    [Fact]
    public void AppJson_TryGetTypeInfo_CoversStartupCacheTypesAndRoundTrips()
    {
        var tiAnime = AppJson.TryGetTypeInfo<Tuple<DateTime, List<AnimeLibraryItemData>>>();
        var tiManga = AppJson.TryGetTypeInfo<Tuple<DateTime, List<MangaLibraryItemData>>>();
        var tiDates = AppJson.TryGetTypeInfo<Dictionary<int, DateTime>>();
        var tiEps = AppJson.TryGetTypeInfo<Dictionary<int, int>>();

        Assert.NotNull(tiAnime);
        Assert.NotNull(tiManga);
        Assert.NotNull(tiDates);
        Assert.NotNull(tiEps);

        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var payload = Tuple.Create(now, new List<AnimeLibraryItemData>
        {
            new() { MalId = 42, Title = "Test Anime", Genres = new List<string> { "Sci-Fi" } }
        });

        var json = JsonSerializer.Serialize(payload, tiAnime);
        var restored = JsonSerializer.Deserialize(json, tiAnime);

        Assert.NotNull(restored);
        Assert.Equal(now, restored.Item1);
        Assert.Single(restored.Item2);
        Assert.Equal(42, restored.Item2[0].MalId);
        Assert.Equal("Sci-Fi", restored.Item2[0].Genres[0]);
    }
}
