using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class MalImageUrlTests
{
    [Theory]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060t.jpg",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060.jpg",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060l.jpg",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060m.jpg",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060s.webp",
        "https://cdn.myanimelist.net/images/anime/101060l.webp")]
    [InlineData("https://cdn.myanimelist.net/r/50x50/images/anime/101060t.jpg",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    [InlineData("https://cdn.myanimelist.net/images/anime/101060t.jpg?v=1720000000",
        "https://cdn.myanimelist.net/images/anime/101060l.jpg")]
    public void Normalize_Cases(string url, string expected)
    {
        Assert.Equal(expected, MalImageUrl.Normalize(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_Passthrough(string url)
    {
        Assert.Equal(url, MalImageUrl.Normalize(url));
    }
}
