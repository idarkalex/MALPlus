#if DEBUG
using MALPlus.XShared.Comm.Discovery;

namespace MALPlus.Tests;

public class TodayPickSimulateTests
{
    private static List<DiscoveryItem> Candidates(int count) =>
        Enumerable.Range(1, count).Select(id => new DiscoveryItem { Id = id, Title = $"Show {id}" }).ToList();

    [Fact]
    public void Simulate_ProducesUniquePicksInCandidateOrder()
    {
        var picks = TodayPickCache.Simulate(Candidates(3), 3);
        Assert.Equal(new[] { 1, 2, 3 }, picks.Select(p => p.Id).ToArray());
    }

    [Fact]
    public void Simulate_ThirtyDaysThirtyUniquePicks()
    {
        var picks = TodayPickCache.Simulate(Candidates(30), 30);
        Assert.Equal(30, picks.Count);
        Assert.Equal(30, picks.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void Simulate_FallsBackToLeastRecentlyShownWhenAllSeen()
    {
        var picks = TodayPickCache.Simulate(Candidates(2), 3);
        Assert.Equal(new[] { 1, 2, 1 }, picks.Select(p => p.Id).ToArray());
    }

    [Fact]
    public void Simulate_EmptyInputs()
    {
        Assert.Empty(TodayPickCache.Simulate(new List<DiscoveryItem>(), 5));
        Assert.Empty(TodayPickCache.Simulate(Candidates(3), 0));
        Assert.Empty(TodayPickCache.Simulate(null, 5));
    }
}
#endif
