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
