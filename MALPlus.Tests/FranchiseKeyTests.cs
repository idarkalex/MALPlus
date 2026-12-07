using MALPlus.XShared.Comm.Discovery;

namespace MALPlus.Tests;

public class FranchiseKeyTests
{
    [Theory]
    [InlineData("Mushoku Tensei II", "mushoku tensei")]
    [InlineData("Overlord IV", "overlord")]
    [InlineData("3-gatsu no Lion 2nd Season", "3-gatsu no lion")]
    [InlineData("Tensei Shitara Ken Deshita 2nd Season", "tensei shitara ken deshita")]
    [InlineData("86 Part 2", "86")]
    [InlineData("Re:Zero kara Hajimeru Isekai Seikatsu", "re")]
    [InlineData("One Piece", "one piece")]
    [InlineData("Some Show - Extra", "some show")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void GetFranchiseKey_Cases(string title, string expected)
    {
        Assert.Equal(expected, HomeDiscoveryService.GetFranchiseKey(title));
    }
}
