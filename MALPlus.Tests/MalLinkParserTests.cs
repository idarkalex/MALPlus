using MALPlus.Models.Enums;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class MalLinkParserTests
{
    [Theory]
    [InlineData("https://myanimelist.net/forum/?subboard=1", PageIndex.PageForumIndex)]
    [InlineData("http://myanimelist.net/forum/?animeid=5114", PageIndex.PageForumIndex)]
    [InlineData("https://myanimelist.net/forum/?mangaid=2", PageIndex.PageForumIndex)]
    public void GetNavigationParametersForUrl_ResolvesForumLinks(string url, PageIndex expectedPage)
    {
        var result = MalLinkParser.GetNavigationParametersForUrl(url);

        Assert.NotNull(result);
        Assert.Equal(expectedPage, result.Item1);
        Assert.IsType<ForumsBoardNavigationArgs>(result.Item2);
    }

    [Fact]
    public void GetNavigationParametersForUrl_ReturnsNullForUnknownUrl()
    {
        var result = MalLinkParser.GetNavigationParametersForUrl("https://example.com/unknown");
        Assert.Null(result);
    }
}
