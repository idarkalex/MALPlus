using System.Text.Json;
using MALPlus.XShared.Comm.Anime;
using MALPlus.XShared.Comm.Discovery;
using MALPlus.XShared.Comm.MalSpecific;
using MALPlus.XShared.Comm.Manga;
using MALPlus.XShared.Comm.Search;
using Xunit;

namespace MALPlus.Tests;

public class TenraiApiAdditionsTests
{
    [Fact]
    public void ParseEpisodeCredits_ParsesCharactersAndStaff()
    {
        const string json = """
        {
          "mal_id": 1,
          "title": "The Journey's End",
          "characters": [
            {
              "character": {
                "mal_id": 176754,
                "name": "Frieren",
                "images": { "webp": { "image_url": "https://cdn.example/frieren.webp" } }
              },
              "role": "Main",
              "voice_actors": [
                { "person": { "mal_id": 1, "name": "Mallorie Rodak" }, "language": "English" },
                { "person": { "mal_id": 17215, "name": "Atsumi Tanezaki" }, "language": "Japanese" }
              ]
            }
          ],
          "staff": [
            {
              "person": {
                "mal_id": 200,
                "name": "Keiichiro Saito",
                "images": { "jpg": { "image_url": "https://cdn.example/saito.jpg" } }
              },
              "positions": ["Episode Director", "Storyboard"]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var credits = AnimeEpisodesQuery.ParseEpisodeCredits(doc.RootElement);

        Assert.True(credits.HasAny);
        Assert.Single(credits.Characters);
        Assert.Equal("Frieren", credits.Characters[0].Name);
        Assert.Equal("Main", credits.Characters[0].Role);
        Assert.Equal("Atsumi Tanezaki", credits.Characters[0].VoiceActorName);
        Assert.Equal("https://cdn.example/frieren.webp", credits.Characters[0].ImageUrl);

        Assert.Single(credits.Staff);
        Assert.Equal("Keiichiro Saito", credits.Staff[0].Name);
        Assert.Equal("Episode Director, Storyboard", credits.Staff[0].PositionsSummary);
        Assert.Equal("https://cdn.example/saito.jpg", credits.Staff[0].ImageUrl);
    }

    [Fact]
    public void ParseEpisodeCredits_ReturnsEmptyWhenMissing()
    {
        using var doc = JsonDocument.Parse("""{"mal_id": 1, "characters": [], "staff": []}""");
        var credits = AnimeEpisodesQuery.ParseEpisodeCredits(doc.RootElement);

        Assert.False(credits.HasAny);
        Assert.Empty(credits.Characters);
        Assert.Empty(credits.Staff);
    }

    [Fact]
    public void BuildTenraiEndpoint_RespectsOrderByAndPage()
    {
        Assert.Equal("top/videos?page=1", PopularVideosQuery.BuildTenraiEndpoint(0, null));
        Assert.Equal("top/videos?page=2", PopularVideosQuery.BuildTenraiEndpoint(2, "  "));
        Assert.Equal("top/videos?page=1&order_by=views_gained_7d", PopularVideosQuery.BuildTenraiEndpoint(1, "views_gained_7d"));
    }

    [Fact]
    public void BuildTrendingEndpoint_SupportsAnimeMangaModesAndExcludeIds()
    {
        Assert.Equal(
            "anime/trending?page=1&limit=25&filter=trending&period=7d",
            DiscoveryTrendingQuery.BuildTrendingEndpoint(25));

        Assert.Equal(
            "manga/trending?page=1&limit=10&filter=breakout&period=7d&exclude_ids=1,2",
            DiscoveryTrendingQuery.BuildTrendingEndpoint(10, "breakout", "7d", new[] { 1, 2, 1, -5 }, isManga: true));
    }

    [Fact]
    public void ParseTrendingEntries_ReadsTrendMetadataAndFiltersPromoTypes()
    {
        const string json = """
        [
          {
            "mal_id": 64459,
            "title": "Fool Night",
            "type": "ONA",
            "status": "Finished Airing",
            "score": 8.1,
            "members": 50000,
            "images": { "jpg": { "large_image_url": "https://cdn.example/fool.jpg" } },
            "trend": { "filter": "trending", "period": "7d", "value": 7891 }
          },
          {
            "mal_id": 99999,
            "title": "Promo MV",
            "type": "Music",
            "images": { "jpg": { "large_image_url": "https://cdn.example/mv.jpg" } },
            "trend": { "filter": "trending", "period": "7d", "value": 500 }
          },
          {
            "mal_id": 12345,
            "title": "Breakout Show",
            "type": "TV",
            "images": { "jpg": { "large_image_url": "https://cdn.example/show.jpg" } },
            "trend": { "filter": "breakout", "period": "7d", "value": 3.4 }
          }
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var items = DiscoveryTrendingQuery.ParseTrendingEntries(doc.RootElement, limit: 10, isManga: false);

        Assert.Equal(2, items.Count);
        Assert.Equal(64459, items[0].Id);
        Assert.Equal("#1 Trending · +7.9k members (this week)", items[0].Subtitle);
        Assert.Equal(12345, items[1].Id);
        Assert.Equal("#2 Breakout · 3.4x usual pace", items[1].Subtitle);
    }

    [Fact]
    public void BuildTenraiCharactersEndpoint_RespectsRoleAndMinFavorites()
    {
        Assert.Equal("anime/21/characters", AnimeCharactersStaffQuery.BuildTenraiCharactersEndpoint(21));
        Assert.Equal("anime/21/characters?role=main&min_favorites=1",
            AnimeCharactersStaffQuery.BuildTenraiCharactersEndpoint(21, anime: true, role: "Main", minFavorites: 1));
        Assert.Equal("manga/2/characters?role=supporting",
            AnimeCharactersStaffQuery.BuildTenraiCharactersEndpoint(2, anime: false, role: "supporting", minFavorites: 0));
    }

    [Fact]
    public void MangaSearchBuildTenraiEndpoint_IncludesAdaptedAndUnknownLengthParams()
    {
        Assert.Equal(
            "manga?q=berserk&order_by=popularity&sort=asc&adapted=true&unknown_chapters=false&unknown_volumes=false",
            MangaSearchQuery.BuildTenraiEndpoint("berserk", adapted: true, unknownChapters: false, unknownVolumes: false));
    }

    [Fact]
    public void ThemeSearchQuery_BuildsEndpointsAndParsesBatchThemes()
    {
        Assert.Equal(
            "anime?theme_artist=Aimer&order_by=popularity&sort=asc&limit=20&theme_type=opening",
            ThemeSearchQuery.BuildAnimeThemeSearchEndpoint("Aimer", byTitle: false, themeType: "opening", limit: 20));
        Assert.Equal(
            "anime?theme_title=Idol&order_by=popularity&sort=asc&limit=15",
            ThemeSearchQuery.BuildAnimeThemeSearchEndpoint("Idol", byTitle: true, themeType: null, limit: 15));
        Assert.Equal(
            "anime/38000/full?ids=40748,51009",
            ThemeSearchQuery.BuildBatchFullEndpoint(new[] { 38000, 40748, 51009, 38000 }));

        const string json = """
        [
          {
            "mal_id": 47778,
            "title": "Kimetsu no Yaiba: Yuukaku-hen",
            "score": 8.72,
            "images": { "jpg": { "large_image_url": "https://cdn.example/kny.jpg" } },
            "theme": {
              "openings": ["1: \"Zankyosanka (残響散歌)\" by Aimer"],
              "endings": ["1: \"Asa ga Kuru (朝が来る)\" by Aimer"]
            }
          }
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var results = ThemeSearchQuery.ParseBatchFullThemes(doc.RootElement, "Aimer", "opening");
        Assert.Single(results);
        Assert.Equal(47778, results[0].AnimeId);
        Assert.Equal("OP", results[0].ThemeType);
        Assert.Equal("\"Zankyosanka (残響散歌)\" by Aimer", results[0].SongText);

        const string envelopeJson = """
        {
          "data": {
            "mal_id": 16498,
            "title": "Shingeki no Kyojin",
            "theme": { "openings": ["1: \"Guren no Yumiya\" by Linked Horizon"], "endings": [] }
          },
          "included": [
            {
              "mal_id": 48583,
              "title": "Shingeki no Kyojin: The Final Season Part 2",
              "theme": { "openings": ["\"The Rumbling\" by SiM"], "endings": [] }
            }
          ]
        }
        """;
        using var envDoc = JsonDocument.Parse(envelopeJson);
        var envResults = ThemeSearchQuery.ParseBatchFullEnvelope(envDoc.RootElement, "shingeki");
        Assert.Equal(2, envResults.Count);
        Assert.Equal(16498, envResults[0].AnimeId);
        Assert.Equal(48583, envResults[1].AnimeId);
    }

    [Fact]
    public void CharactersSearchQuery_BuildsCharacterAndPeopleFilterEndpoints()
    {
        var filters = new CharacterSearchFilters
        {
            Birthday = "today",
            Zodiac = "leo",
            BloodType = "o",
            MinAge = 15,
            MaxAge = 25,
            Birthplace = "Tokyo"
        };

        Assert.Equal(
            "characters?q=levi&birthday=today&zodiac=leo&blood_type=O&min_age=15&max_age=25",
            CharactersSearchQuery.BuildTenraiEndpoint("levi", filters));
        Assert.Equal(
            "people?birthday=today&zodiac=leo&blood_type=O&birthplace=Tokyo",
            CharactersSearchQuery.BuildTenraiPeopleEndpoint(null, filters));
    }
}
