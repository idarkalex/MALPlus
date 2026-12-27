using System.Text.Json;
using MALPlus.XShared.Comm.Discovery;

namespace MALPlus.Tests;

public class InterestStacksQueryTests
{
    [Fact]
    public void ParseSummaries_ExtractsFieldsAndMetaLine()
    {
        const string json = """
        [
          {
            "mal_id": 95557,
            "url": "https://myanimelist.net/stacks/95557",
            "stack_type": "anime",
            "title": "New to anime",
            "description": "Great starter picks",
            "author_username": "BlackPreto",
            "is_official": true,
            "restack_count": 3,
            "entry_count": 27,
            "created_at": "2026-12-22T20:05:00+00:00"
          }
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var items = InterestStacksQuery.ParseSummaries(doc.RootElement.EnumerateArray());

        var stack = Assert.Single(items);
        Assert.Equal(95557, stack.MalId);
        Assert.Equal("New to anime", stack.Title);
        Assert.True(stack.IsOfficial);
        Assert.True(stack.HasBadge);
        Assert.Equal("Official", stack.BadgeText);
        Assert.Equal("by BlackPreto · 27 entries · 3 restacks", stack.MetaLine);
    }

    [Fact]
    public void ParseDetail_ExtractsEntriesNotesAndScores()
    {
        const string json = """
        {
          "mal_id": 95557,
          "stack_type": "anime",
          "title": "Starter List",
          "author_username": "Curator",
          "entry_count": 1,
          "restack_count": 0,
          "entries": [
            {
              "position": 1,
              "mal_id": 32998,
              "title": "91 Days",
              "title_english": "91 Days",
              "type": "TV",
              "author_score": 8,
              "note": "Tight revenge drama.",
              "episodes": 12,
              "aired_from_year": 2016,
              "images": {
                "webp": { "large_image_url": "https://cdn.example/91days.webp" }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var detail = InterestStacksQuery.ParseDetail(doc.RootElement);

        Assert.Equal(95557, detail.MalId);
        var entry = Assert.Single(detail.Entries);
        Assert.Equal(32998, entry.MalId);
        Assert.Equal("91 Days", entry.DisplayTitle);
        Assert.Equal("https://cdn.example/91days.webp", entry.ImageUrl);
        Assert.True(entry.HasAuthorScore);
        Assert.Equal("★ 8", entry.AuthorScoreText);
        Assert.True(entry.HasNote);
        Assert.Equal("Tight revenge drama.", entry.Note);
        Assert.Equal("TV · 2016 · 12 ep", entry.SubtitleLine);
    }
}
