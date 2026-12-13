using MALPlus.XShared.Comm.Search;
using MALPlus.XShared.Utils;
using Xunit;

namespace MALPlus.Tests;

public class YouTubeSearchScraperTests
{
    private const string SampleHtml = """
        {"videoId":"AAAAAAAAAAA","thumbnail":{},"title":{"runs":[{"text":"Naruto Movie 6 Road to Ninja Trailer"}]}}
        {"videoId":"BBBBBBBBBBB","thumbnail":{},"title":{"runs":[{"text":"Naruto Main Theme - Toshiro Masuda"}]}}
        {"videoId":"CCCCCCCCCCC","thumbnail":{},"title":{"runs":[{"text":"Random AMV compilation 2024"}]}}
        """;

    [Fact]
    public void ExtractVerified_SkipsRandomFirstHitAndPicksMatchingTitle()
    {
        var id = YouTubeSearchScraper.ExtractVerifiedVideoId(SampleHtml, "Naruto Main Theme Toshiro Masuda");
        Assert.Equal("BBBBBBBBBBB", id);
    }

    [Fact]
    public void ExtractVerified_ReturnsNullWhenNoCandidateMatches()
    {
        var id = YouTubeSearchScraper.ExtractVerifiedVideoId(SampleHtml, "Bleach Ichigo getsuga tenshou");
        Assert.Null(id);
    }

    [Fact]
    public void ExtractCandidates_DedupesAndDecodesTitles()
    {
        const string html = """
            {"videoId":"AAAAAAAAAAA","title":{"runs":[{"text":"Tom \u0026 Jerry OP"}]}}
            {"videoId":"AAAAAAAAAAA","title":{"runs":[{"text":"duplicate"}]}}
            """;
        var candidates = YouTubeSearchScraper.ExtractCandidates(html);
        Assert.Single(candidates);
        Assert.Equal("Tom & Jerry OP", candidates[0].Title);
    }

    [Fact]
    public void OrderByRelevance_ExactAnimeTitleFirstThenScore()
    {
        var items = new List<ThemeSearchResultItem>
        {
            new() { AnimeId = 1, AnimeTitle = "Naruto: Takigakure no Shitou", ThemeType = "ED", SongText = "\"Naruto Main Theme\" by Toshiro Masuda", Score = 7.5 },
            new() { AnimeId = 2, AnimeTitle = "Naruto: Shippuden", ThemeType = "OP", SongText = "\"Hero\" by defspiral", Score = 8.3 },
            new() { AnimeId = 3, AnimeTitle = "Naruto", ThemeType = "OP", SongText = "\"Rocks\" by Hound Dog", Score = 8.0 },
        };

        var ordered = ThemeSearchQuery.OrderByRelevance(items, "naruto");

        Assert.Equal(new[] { 3, 2, 1 }, ordered.Select(i => i.AnimeId).ToArray());
    }
}
