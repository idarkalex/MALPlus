using MALPlus.Models.Models.Anime;
using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class AirTimeUtilsTests
{
    [Theory]
    [InlineData("Currently Airing", true)]
    [InlineData("Airing", true)]
    [InlineData("currently_airing", true)]
    [InlineData("Finished Airing", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsCurrentlyAiringStatus_Cases(string status, bool expected)
    {
        Assert.Equal(expected, AirTimeUtils.IsCurrentlyAiringStatus(status));
    }

    [Fact]
    public void IsInAiringWindow_OneHourBlock()
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(AirTimeUtils.IsInAiringWindow(now.AddMinutes(-30), now));
        Assert.True(AirTimeUtils.IsInAiringWindow(now, now));
        Assert.False(AirTimeUtils.IsInAiringWindow(now.AddHours(-2), now));
        Assert.False(AirTimeUtils.IsInAiringWindow(now.AddMinutes(5), now));
    }

    [Theory]
    [InlineData(2, 3, 0, "2D")]
    [InlineData(0, 5, 0, "5H")]
    [InlineData(0, 0, 30, "30M")]
    public void FormatAirCountdown_Future(int days, int hours, int minutes, string expected)
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var air = now.AddDays(days).AddHours(hours).AddMinutes(minutes);
        Assert.Equal(expected, AirTimeUtils.FormatAirCountdown(air, now));
    }

    [Theory]
    [InlineData(2, 3, 15, 0, "2D")]
    [InlineData(2, 3, 15, 1, "2D 3H")]
    [InlineData(2, 0, 15, 1, "2D")]
    [InlineData(0, 5, 25, 1, "5H")]
    [InlineData(0, 0, 30, 1, "30M")]
    [InlineData(2, 3, 15, 2, "2D 3H 15M")]
    [InlineData(2, 0, 15, 2, "2D 15M")]
    [InlineData(0, 5, 25, 2, "5H 25M")]
    [InlineData(0, 0, 30, 2, "30M")]
    [InlineData(0, 0, 0, 2, "Airing")]
    public void FormatAirCountdown_Granularity(int days, int hours, int minutes, int granularity, string expected)
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var air = now.AddDays(days).AddHours(hours).AddMinutes(minutes);
        Assert.Equal(expected, AirTimeUtils.FormatAirCountdown(air, now, granularity));
    }

    [Fact]
    public void FormatAirCountdown_Past()
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Airing", AirTimeUtils.FormatAirCountdown(now.AddMinutes(-30), now));
        Assert.Equal("", AirTimeUtils.FormatAirCountdown(now.AddHours(-2), now));
    }

    [Fact]
    public void ComputeNextAirDate_Monday25HourSlotIsTuesday1AmJst()
    {
        // Broadcast "Monday 25:00" is Tuesday 01:00 JST. The DayOfWeek overload
        // takes the shifted values the string overload produces (Monday -> Sunday).
        var nowUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc); // Monday 09:00 JST
        var next = AirTimeUtils.ComputeNextAirDate(DayOfWeek.Sunday, TimeSpan.FromHours(25), nowUtc);
        Assert.Equal(new DateTime(2024, 1, 1, 16, 0, 0, DateTimeKind.Utc), next);
    }

    [Fact]
    public void ComputeNextAirDate_PastSlotRollsOneWeek()
    {
        var nowUtc = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var next = AirTimeUtils.ComputeNextAirDate(DayOfWeek.Sunday, TimeSpan.FromHours(1), nowUtc);
        Assert.Equal(new DateTime(2024, 1, 7, 16, 0, 0, DateTimeKind.Utc), next);
    }

    [Fact]
    public void ComputeNextAirDate_AllowAiringNowKeepsCurrentSlot()
    {
        var nowUtc = new DateTime(2024, 1, 1, 0, 30, 0, DateTimeKind.Utc); // Monday 09:30 JST
        var slot = AirTimeUtils.ComputeNextAirDate(DayOfWeek.Sunday, TimeSpan.FromHours(9), nowUtc, allowAiringNow: true);
        Assert.Equal(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), slot);

        var nextWeek = AirTimeUtils.ComputeNextAirDate(DayOfWeek.Sunday, TimeSpan.FromHours(9), nowUtc, allowAiringNow: false);
        Assert.Equal(new DateTime(2024, 1, 8, 0, 0, 0, DateTimeKind.Utc), nextWeek);
    }

    private static AnimeEpisode Ep(int y, int m, int d) =>
        new() { AiredDate = new DateTime(y, m, d, 12, 0, 0, DateTimeKind.Utc) };

    [Fact]
    public void ComputeNextAirFromEpisodes_WeeklyCadence()
    {
        var episodes = new List<AnimeEpisode> { Ep(2024, 1, 1), Ep(2024, 1, 8), Ep(2024, 1, 15) };
        var now = new DateTime(2024, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        var next = AirTimeUtils.ComputeNextAirFromEpisodes(episodes, now);
        Assert.Equal(new DateTime(2024, 1, 22, 12, 0, 0, DateTimeKind.Utc), next);
    }

    [Fact]
    public void ComputeNextAirFromEpisodes_LongSilenceStopsExtrapolation()
    {
        var episodes = new List<AnimeEpisode> { Ep(2024, 1, 1), Ep(2024, 1, 8), Ep(2024, 1, 15) };
        var now = new DateTime(2024, 2, 15, 0, 0, 0, DateTimeKind.Utc);
        Assert.Null(AirTimeUtils.ComputeNextAirFromEpisodes(episodes, now));
    }

    [Fact]
    public void ComputeNextAirFromEpisodes_EmptyReturnsNull()
    {
        var now = new DateTime(2024, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        Assert.Null(AirTimeUtils.ComputeNextAirFromEpisodes(new List<AnimeEpisode>(), now));
    }

    [Fact]
    public void CacheTtl_Cases()
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(TimeSpan.Zero, AirTimeUtils.CacheTtl(null, now));
        Assert.Equal(TimeSpan.FromMinutes(15), AirTimeUtils.CacheTtl(now.AddMinutes(30), now));
        Assert.Equal(TimeSpan.FromHours(3) + TimeSpan.FromMinutes(1),
            AirTimeUtils.CacheTtl(now.AddDays(2).AddHours(3), now));
        Assert.Equal(TimeSpan.FromMinutes(30), AirTimeUtils.CacheTtl(now.AddMinutes(-30), now));
        Assert.Equal(TimeSpan.Zero, AirTimeUtils.CacheTtl(now.AddHours(-2), now));
    }

    [Fact]
    public void NeedsRefresh_Cases()
    {
        var now = new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(AirTimeUtils.NeedsRefresh(now.AddHours(2), null, now));
        Assert.False(AirTimeUtils.NeedsRefresh(now.AddHours(2), now, now));
        Assert.True(AirTimeUtils.NeedsRefresh(now.AddHours(-2), now, now));
    }
}
