using Apace.ApiServer.Utils;

namespace Apace.Tests;

public sealed class InstanceStoppedListenerTests
{
    [Fact]
    public void AListenerThatThrowsDoesNotSkipTheOnesAfterIt()
    {
        var seen = new List<string>();
        Action<string>? listeners = id => seen.Add("first " + id);
        listeners += _ => throw new InvalidOperationException();
        listeners += id => seen.Add("third " + id);

        BuildplateInstancesManager.InvokeStopListeners(listeners, "instance-a");

        Assert.Equal(["first instance-a", "third instance-a"], seen);
    }

    [Fact]
    public void NoListenersIsFine()
        => BuildplateInstancesManager.InvokeStopListeners(null, "instance-a");
}
