using Apace.ApiServer.Utils;
using Apace.Buildplate.Connector.Model;

namespace Apace.Tests;

public sealed class DiscardInventoriesTests
{
    private const string Lapis = "lapis";
    private const string Pickaxe = "pickaxe";

    private static InventoryResponse Initial()
        => new(
            [new InventoryResponse.Item(Lapis, 2, null, 0), new InventoryResponse.Item(Pickaxe, 1, "p1", 5)],
            [new InventoryResponse.HotbarItem(Lapis, 2, null), new InventoryResponse.HotbarItem(Pickaxe, 1, "p1"), null, null, null, null, null]);

    private static int Count(InventoryResponse contents, string id)
        => contents.Items.Where(item => item.Id == id).Sum(item => item.Count);

    [Fact]
    public void ItemsPickedUpStayInTheSession()
    {
        var inventories = new DiscardInventories();
        inventories.Open("i", "p", Initial());

        inventories.Get("i", "p")!.Add(Lapis, 1, null, 0);
        inventories.Get("i", "p")!.Add(Lapis, 1, null, 0);

        Assert.Equal(4, Count(inventories.Get("i", "p")!.Contents(), Lapis));
    }

    [Fact]
    public void ReconnectingStartsFromTheGivenContentsAgain()
    {
        var inventories = new DiscardInventories();
        inventories.Open("i", "p", Initial());
        inventories.Get("i", "p")!.Add(Lapis, 2, null, 0);
        inventories.Close("i", "p");

        Assert.Null(inventories.Get("i", "p"));

        inventories.Open("i2", "p", Initial());
        Assert.Equal(2, Count(inventories.Get("i2", "p")!.Contents(), Lapis));
    }

    [Fact]
    public void RemovingMoreThanHeldReturnsWhatWasTaken()
    {
        var session = new DiscardInventories.Session(Initial());

        Assert.Equal(1, session.Remove(Lapis, 1, null));
        Assert.Equal(1, session.Remove(Lapis, 3, null));
        Assert.Equal(0, Count(session.Contents(), Lapis));
        Assert.Null(session.Contents().Hotbar[0]);
    }

    [Fact]
    public void RemovingAToolByInstance()
    {
        var session = new DiscardInventories.Session(Initial());

        Assert.Equal(false, session.Remove(Pickaxe, 1, "other"));
        Assert.Equal(true, session.Remove(Pickaxe, 1, "p1"));
        Assert.Equal(0, Count(session.Contents(), Pickaxe));
    }

    [Fact]
    public void WearAndHotbarChangesStayInTheSession()
    {
        var session = new DiscardInventories.Session(Initial());

        session.UpdateWear(Pickaxe, "p1", 9);
        session.SetHotbar(new InventorySetHotbarMessage("p", [null!, new InventorySetHotbarMessage.Item(Lapis, 5, null)]));

        InventoryResponse contents = session.Contents();
        Assert.Equal(9, contents.Items.Single(item => item.Id == Pickaxe).Wear);
        Assert.Null(contents.Hotbar[0]);
        Assert.Equal(new InventoryResponse.HotbarItem(Lapis, 2, null), contents.Hotbar[1]);
    }

    [Fact]
    public void StoppingTheInstanceDropsItsSessions()
    {
        var inventories = new DiscardInventories();
        inventories.Open("i", "a", Initial());
        inventories.Open("i", "b", Initial());
        inventories.Open("j", "a", Initial());

        inventories.CloseInstance("i");

        Assert.Null(inventories.Get("i", "a"));
        Assert.Null(inventories.Get("i", "b"));
        Assert.NotNull(inventories.Get("j", "a"));
    }

    [Theory]
    [InlineData(BuildplateInstancesManager.InstanceType.BUILD, false)]
    [InlineData(BuildplateInstancesManager.InstanceType.PLAY, true)]
    [InlineData(BuildplateInstancesManager.InstanceType.SHARED_BUILD, true)]
    [InlineData(BuildplateInstancesManager.InstanceType.SHARED_PLAY, true)]
    [InlineData(BuildplateInstancesManager.InstanceType.ENCOUNTER, false)]
    [InlineData(BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE, false)]
    public void MatchesTheLauncherInventoryType(BuildplateInstancesManager.InstanceType type, bool discard)
        => Assert.Equal(discard, DiscardInventories.UsesDiscard(type));
}
