using Apace.Buildplate.Launcher;

namespace Apace.Tests;

public sealed class HostFirstRuleTests
{
    [Fact]
    public void GuestWaitsForHostOnUntimedInstance()
        => Assert.True(Instance.MustWaitForHost("host", false, null, "guest"));

    [Fact]
    public void GuestJoinsTimedInstanceBeforeHost()
        => Assert.False(Instance.MustWaitForHost("host", false, 1_000L, "guest"));

    [Fact]
    public void HostIsNeverMadeToWait()
        => Assert.False(Instance.MustWaitForHost("host", false, null, "host"));

    [Fact]
    public void GuestJoinsOnceHostConnected()
        => Assert.False(Instance.MustWaitForHost("host", true, null, "guest"));

    [Fact]
    public void InstanceWithoutHostLetsAnyoneIn()
        => Assert.False(Instance.MustWaitForHost(null, false, null, "guest"));
}
