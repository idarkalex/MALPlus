using MALPlus.XShared.Utils;

namespace MALPlus.Tests;

public class DayNameTests
{
    [Theory]
    [InlineData("Mon", "Monday")]
    [InlineData("Tue", "Tuesday")]
    [InlineData("Wed", "Wednesday")]
    [InlineData("Thu", "Thursday")]
    [InlineData("Fri", "Friday")]
    [InlineData("Sat", "Saturday")]
    [InlineData("Sun", "Sunday")]
    [InlineData("Xyz", "")]
    public void ShortDayToFullDay_Cases(string input, string expected)
    {
        Assert.Equal(expected, Utilities.ShortDayToFullDay(input));
    }

    // DayToString is intentionally not covered: it reads Settings.AirDayOffset through the
    // DI-backed Settings singleton, which has no host in a unit-test process.
}
