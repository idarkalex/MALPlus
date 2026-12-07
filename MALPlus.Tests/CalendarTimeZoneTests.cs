using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class CalendarTimeZoneTests
{
    [Theory]
    [InlineData("Europe/Madrid", "Europe/Madrid")]
    [InlineData("Asia/Tokyo", "Asia/Tokyo")]
    [InlineData("UTC", "UTC")]
    public void ResolveIanaId_ReturnsConfiguredZoneWhenProvided(string configured, string expected)
    {
        Assert.Equal(expected, CalendarTimeZone.ResolveIanaId(configured));
    }

    [Fact]
    public void ResolveIanaId_EmptyConfiguredFallsBackToNonEmptyIanaOrUtc()
    {
        var resolved = CalendarTimeZone.ResolveIanaId("");
        Assert.False(string.IsNullOrWhiteSpace(resolved));
        Assert.True(resolved == "UTC" || resolved.Contains('/'), $"Expected IANA id or UTC, got '{resolved}'");
    }
}
