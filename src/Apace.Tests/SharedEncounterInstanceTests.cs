using Apace.ApiServer.Utils;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

public sealed class SharedEncounterInstanceTests
{
    private static InstanceInfo Instance(string instanceId, InstanceType type, string? playerId, string? encounterId, bool ready = true, bool shuttingDown = false)
        => new(type, instanceId, playerId, encounterId, "template", "localhost", 19132, ready, shuttingDown);

    private static string? Find(IEnumerable<InstanceInfo> instances, string playerId = "joiner", string encounterId = "encounter-1", Func<string, bool>? open = null)
        => FindSharedEncounterInstance(instances, playerId, encounterId, open ?? (_ => true));

    [Fact]
    public void JoinsTheRunningInstanceOfTheSameEncounter()
        => Assert.Equal("host-instance", Find([Instance("host-instance", InstanceType.ENCOUNTER, "host", "encounter-1")]));

    [Fact]
    public void DoesNotJoinAnotherEncounter()
        => Assert.Null(Find([Instance("host-instance", InstanceType.ENCOUNTER, "host", "encounter-2")]));

    [Fact]
    public void DoesNotJoinItsOwnInstanceAsAGuest()
        => Assert.Null(Find([Instance("own-instance", InstanceType.ENCOUNTER, "JOINER", "encounter-1")]));

    [Fact]
    public void DoesNotJoinCrystalAdventures()
        => Assert.Null(Find([Instance("crystal", InstanceType.PLAYER_ADVENTURE, "host", "encounter-1")]));

    [Fact]
    public void DoesNotJoinAnInstanceThatIsShuttingDown()
        => Assert.Null(Find([Instance("stopping", InstanceType.ENCOUNTER, "host", "encounter-1", shuttingDown: true)]));

    [Fact]
    public void JoinsAnInstanceThatIsStillStarting()
        => Assert.Equal("starting", Find([Instance("starting", InstanceType.ENCOUNTER, "host", "encounter-1", ready: false)]));

    [Fact]
    public void DoesNotJoinAnInstanceEveryoneHasLeft()
        => Assert.Null(Find([Instance("left", InstanceType.ENCOUNTER, "host", "encounter-1")], open: _ => false));

    [Fact]
    public void SkipsClosedInstancesAndJoinsAnOpenOne()
        => Assert.Equal("open", Find(
            [
                Instance("left", InstanceType.ENCOUNTER, "first", "encounter-1"),
                Instance("open", InstanceType.ENCOUNTER, "second", "encounter-1"),
            ],
            open: instanceId => instanceId == "open"));

    [Fact]
    public void APlayerWhoWasInAnInstanceEveryoneHasLeftReturnsToIt()
        => Assert.Equal("left", FindSharedEncounterInstance(
            [Instance("left", InstanceType.ENCOUNTER, "host", "encounter-1")],
            "joiner",
            "encounter-1",
            _ => false,
            instanceId => instanceId == "left"));

    [Fact]
    public void AReturningPlayerPrefersTheInstanceTheyWereIn()
        => Assert.Equal("visited", FindSharedEncounterInstance(
            [
                Instance("other", InstanceType.ENCOUNTER, "stranger", "encounter-1"),
                Instance("visited", InstanceType.ENCOUNTER, "host", "encounter-1"),
            ],
            "joiner",
            "encounter-1",
            _ => true,
            instanceId => instanceId == "visited"));

    [Fact]
    public void AReturningPlayerDoesNotReturnToAnInstanceThatIsShuttingDown()
        => Assert.Null(FindSharedEncounterInstance(
            [Instance("stopping", InstanceType.ENCOUNTER, "host", "encounter-1", shuttingDown: true)],
            "joiner",
            "encounter-1",
            _ => false,
            _ => true));

    [Fact]
    public void AReturningHostReusesTheirInstanceEvenWhenNobodyIsInIt()
        => Assert.True(CanReuseInstance(Instance("own", InstanceType.ENCOUNTER, "host", "encounter-1"), "host", "encounter-1", InstanceType.ENCOUNTER));

    [Fact]
    public void OnlyPlayersWhoWereInAnInstanceAreRememberedAsVisitors()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("instance", "guest", 0);
        sessions.FirstAdventureVisit("instance", "guest");
        sessions.Close("instance", "guest", 1000);

        Assert.True(sessions.HasVisited("instance", "GUEST"));
        Assert.False(sessions.HasVisited("instance", "stranger"));
        Assert.False(sessions.HasVisited("another-instance", "guest"));

        sessions.CloseInstance("instance");
        Assert.False(sessions.HasVisited("instance", "guest"));
    }

    [Fact]
    public void AnInstanceIsOpenWhileSomeoneIsInItOrBeforeAnyoneArrived()
    {
        var sessions = new PlayerStatsSessions();
        Assert.True(sessions.IsOccupiedOrUnvisited("instance"));

        sessions.Open("instance", "host", 0);
        sessions.FirstAdventureVisit("instance", "host");
        Assert.True(sessions.IsOccupiedOrUnvisited("instance"));

        sessions.Close("instance", "host", 1000);
        Assert.False(sessions.IsOccupiedOrUnvisited("instance"));
        Assert.True(sessions.IsOccupiedOrUnvisited("another-instance"));
    }
}
