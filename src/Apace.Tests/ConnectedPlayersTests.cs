using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

public sealed class ConnectedPlayersTests
{
    private static IReadOnlyList<string> Players(string? hostId, string[] guestIds, string? breakerId, params string[] connected)
        => ConnectedPlayers(hostId, guestIds, breakerId, playerId => connected.Contains(playerId, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void ASinglePlayerIsTheOnlyOne()
        => Assert.Equal(["host"], Players("host", [], "host", "host"));

    [Fact]
    public void HostAndGuestsWhoAreConnectedAreIncluded()
        => Assert.Equal(["host", "guest-a", "guest-b"], Players("host", ["guest-b", "guest-a"], "guest-b", "host", "guest-a", "guest-b"));

    [Fact]
    public void AGuestWhoLeftIsLeftOut()
        => Assert.Equal(["host", "guest-a"], Players("host", ["guest-a", "guest-b"], "guest-a", "host", "guest-a"));

    [Fact]
    public void AnAbsentHostIsLeftOut()
        => Assert.Equal(["guest-a"], Players("host", ["guest-a"], "guest-a", "guest-a"));

    [Fact]
    public void TheBreakerIsIncludedWhenNotKnownAsHostOrGuest()
        => Assert.Equal(["host", "stranger"], Players("host", [], "stranger", "host", "stranger"));

    [Fact]
    public void TheBreakerIsLeftOutWhenNotConnected()
        => Assert.Equal(["host"], Players("host", [], "stranger", "host"));

    [Fact]
    public void APlayerIsListedOnceWhateverTheCase()
        => Assert.Equal(["host", "guest"], Players("host", ["guest"], "GUEST", "host", "guest"));

    [Fact]
    public void AnInstanceWithoutHostListsItsGuests()
        => Assert.Equal(["guest"], Players(null, ["guest"], null, "guest"));

    [Fact]
    public void NobodyConnectedGivesNoPlayers()
        => Assert.Empty(Players("host", ["guest"], "guest"));
}
