using System.Text.Json;
using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Comm.Discovery;

namespace MALPlus.Tests;

public class DiscoveryImageQualityTests
{
    [Fact]
    public void ParseCatalogEntry_PrefersLargeAndNormalizesBothUrls()
    {
        const string json = """
        {
            "mal_id": 52991,
            "title": "Sousou no Frieren",
            "type": "TV",
            "score": 9.3,
            "images": {
                "jpg": {
                    "image_url": "https://cdn.myanimelist.net/images/anime/1015/138006.jpg",
                    "large_image_url": "https://cdn.myanimelist.net/images/anime/1015/138006l.jpg"
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var item = DiscoveryRandomQuery.ParseCatalogEntry(doc.RootElement, manga: false);

        Assert.NotNull(item);
        Assert.Equal("https://cdn.myanimelist.net/images/anime/1015/138006l.jpg", item.ImgUrl);
        Assert.Equal("https://cdn.myanimelist.net/images/anime/1015/138006l.jpg", item.LargeImgUrl);
    }

    [Fact]
    public void ParseCatalogEntry_WithoutLargeUrl_NormalizesSmallImageUrl()
    {
        const string json = """
        {
            "mal_id": 101,
            "title": "Sample Title",
            "type": "TV",
            "images": {
                "jpg": {
                    "image_url": "https://cdn.myanimelist.net/r/50x50/images/anime/10/101060t.jpg"
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var item = DiscoveryRandomQuery.ParseCatalogEntry(doc.RootElement, manga: false);

        Assert.NotNull(item);
        Assert.Equal("https://cdn.myanimelist.net/images/anime/10/101060l.jpg", item.ImgUrl);
        Assert.Equal("https://cdn.myanimelist.net/images/anime/10/101060l.jpg", item.LargeImgUrl);
    }

    [Fact]
    public void MergeFullMetadata_UpgradesBothImgUrlAndLargeImgUrl()
    {
        var target = new DiscoveryItem
        {
            Id = 52991,
            Title = "Sousou no Frieren",
            ImgUrl = "https://cdn.myanimelist.net/images/anime/1015/138006.jpg",
            LargeImgUrl = "https://cdn.myanimelist.net/images/anime/1015/138006.jpg"
        };

        var full = new AnimeGeneralDetailsData
        {
            Id = 52991,
            ImgUrl = "https://cdn.myanimelist.net/images/anime/1015/138006.jpg"
        };

        HomeDiscoveryService.MergeFullMetadata(target, full);

        Assert.Equal("https://cdn.myanimelist.net/images/anime/1015/138006l.jpg", target.ImgUrl);
        Assert.Equal("https://cdn.myanimelist.net/images/anime/1015/138006l.jpg", target.LargeImgUrl);
    }
}
