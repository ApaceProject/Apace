using Apace.ApiServer.Utils;

namespace Apace.Tests;

public sealed class VisitedEncountersTests
{
    [Fact]
    public void UnknownEncounterIsPristine()
        => Assert.False(new VisitedEncounters().IsVisited("a", 0));

    [Fact]
    public void MarkedEncounterIsVisitedUntilItExpires()
    {
        VisitedEncounters visited = new();
        visited.Mark("a", 1_000);

        Assert.True(visited.IsVisited("A", 999));
        Assert.False(visited.IsVisited("a", 1_000));
        Assert.False(visited.IsVisited("a", 500));
    }

    [Fact]
    public void LaterExpiryWins()
    {
        VisitedEncounters visited = new();
        visited.Mark("a", 2_000);
        visited.Mark("a", 1_000);

        Assert.True(visited.IsVisited("a", 1_500));
    }
}
