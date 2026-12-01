using Apace.ApiServer.Utils;
using Apace.DB.Models.Common;
using Apace.DB.Models.Player;

namespace Apace.Tests;

public sealed class AdventureBackpacksTests
{
    private const string InstanceId = "8c521fee-6a8b-475e-8784-3ee9183e5c28";
    private const string PlayerId = "6bd8769afeba7d52";
    private const string Cobblestone = "cobblestone";
    private const string Dirt = "dirt";
    private const string Pickaxe = "stone_pickaxe";
    private const string Sword = "stone_sword";

    private static Inventory Owned()
    {
        var inventory = new Inventory();
        inventory.AddItems(Cobblestone, 64);
        inventory.AddItems(Dirt, 30);
        inventory.AddItems(Pickaxe, [new NonStackableItemInstance("p1", 10), new NonStackableItemInstance("p2", 0)]);
        inventory.AddItems(Sword, [new NonStackableItemInstance("s1", 0)]);
        return inventory;
    }

    private static Hotbar HotbarWith(params Hotbar.Item?[] items)
    {
        var hotbar = new Hotbar();
        for (int index = 0; index < items.Length; index++)
        {
            hotbar.Items[index] = items[index];
        }

        return hotbar;
    }

    [Fact]
    public void OnlyCountsAboveTheHighestCollectedValueGiveExperience()
    {
        var backpacks = new AdventureBackpacks();
        const string other = "0123456789abcdef";
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Dirt, 5, null)));
        backpacks.Open(InstanceId, other, HotbarWith());

        Assert.Equal(3, backpacks.Add(InstanceId, PlayerId, Cobblestone, 3, null));

        backpacks.Remove(InstanceId, PlayerId, Cobblestone, 3, null);
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Cobblestone, 3, null));

        Assert.Equal(2, backpacks.Add(InstanceId, PlayerId, Cobblestone, 2, null));

        backpacks.Remove(InstanceId, PlayerId, Cobblestone, 5, null);
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Cobblestone, 6, null));

        backpacks.Remove(InstanceId, PlayerId, Dirt, 5, null);
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Dirt, 5, null));
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Dirt, 1, null));

        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Pickaxe, 1, "p1"));
        backpacks.Remove(InstanceId, PlayerId, Pickaxe, 1, "p1");
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Pickaxe, 1, "p1"));
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Pickaxe, 1, "p2"));
    }

    [Fact]
    public void PassingAnItemBackAndForthOnlyPaysEachPlayerOnce()
    {
        var backpacks = new AdventureBackpacks();
        const string other = "0123456789abcdef";
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        backpacks.Open(InstanceId, other, HotbarWith());

        int paid = backpacks.Add(InstanceId, PlayerId, Cobblestone, 1, null);
        for (int round = 0; round < 3; round++)
        {
            backpacks.Remove(InstanceId, PlayerId, Cobblestone, 1, null);
            paid += backpacks.Add(InstanceId, other, Cobblestone, 1, null);
            backpacks.Remove(InstanceId, other, Cobblestone, 1, null);
            paid += backpacks.Add(InstanceId, PlayerId, Cobblestone, 1, null);
        }

        Assert.Equal(2, paid);
    }

    [Fact]
    public void LeavingAndRejoiningDoesNotResetTheCollectedMarks()
    {
        long now = 1_000;
        var backpacks = new AdventureBackpacks(TimeSpan.FromHours(2), () => now);
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        Assert.Equal(2, backpacks.Add(InstanceId, PlayerId, Cobblestone, 2, null));
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Pickaxe, 1, "p1"));

        backpacks.Close(InstanceId, PlayerId);
        now += 60_000;
        backpacks.Open(InstanceId, PlayerId, HotbarWith());

        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Cobblestone, 2, null));
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Pickaxe, 1, "p1"));
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Cobblestone, 1, null));
    }

    [Fact]
    public void MarksAreForgottenOnceTheInstanceHasBeenQuietForTheExpiry()
    {
        long now = 1_000;
        var backpacks = new AdventureBackpacks(TimeSpan.FromHours(2), () => now);
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        backpacks.Add(InstanceId, PlayerId, Cobblestone, 2, null);
        backpacks.Close(InstanceId, PlayerId);

        now += (long)TimeSpan.FromHours(2).TotalMilliseconds;
        backpacks.Open(InstanceId, PlayerId, HotbarWith());

        Assert.Equal(2, backpacks.Add(InstanceId, PlayerId, Cobblestone, 2, null));
    }

    [Fact]
    public void ItemsAddedWithoutAnOpenBackpackGiveNothing()
    {
        Assert.Equal(0, new AdventureBackpacks().Add(InstanceId, PlayerId, Cobblestone, 4, null));
    }

    [Fact]
    public void BackpackHoldsOnlyTheHotbar()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null), new Hotbar.Item(Pickaxe, 1, "p1"), new Hotbar.Item(Cobblestone, 4, null)));

        Inventory contents = backpacks.GetContents(InstanceId, PlayerId, Owned())!;

        Assert.Equal(12, contents.GetItemCount(Cobblestone));
        Assert.Equal(0, contents.GetItemCount(Dirt));
        Assert.Equal(["p1"], contents.GetItemInstances(Pickaxe).Select(instance => instance.InstanceId));
        Assert.Equal(10, contents.GetItemInstance(Pickaxe, "p1")!.Wear);
        Assert.Empty(contents.GetItemInstances(Sword));
    }

    [Fact]
    public void PickedUpItemsAreAddedAndUsedItemsRemoved()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null)));
        Inventory owned = Owned();

        owned.AddItems(Dirt, 3);
        backpacks.Add(InstanceId, PlayerId, Dirt, 3, null);
        owned.AddItems(Sword, [new NonStackableItemInstance("s2", 0)]);
        backpacks.Add(InstanceId, PlayerId, Sword, 1, "s2");
        owned.TakeItems(Cobblestone, 5);
        backpacks.Remove(InstanceId, PlayerId, Cobblestone, 5, null);

        Inventory contents = backpacks.GetContents(InstanceId, PlayerId, owned)!;

        Assert.Equal(3, contents.GetItemCount(Cobblestone));
        Assert.Equal(3, contents.GetItemCount(Dirt));
        Assert.Equal(["s2"], contents.GetItemInstances(Sword).Select(instance => instance.InstanceId));
    }

    [Fact]
    public void BackpackNeverShowsMoreThanIsOwned()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null), new Hotbar.Item(Pickaxe, 1, "p1")));
        backpacks.Remove(InstanceId, PlayerId, Cobblestone, 20, null);
        var owned = new Inventory();
        owned.AddItems(Cobblestone, 2);

        Inventory contents = backpacks.GetContents(InstanceId, PlayerId, owned)!;

        Assert.Equal(0, contents.GetItemCount(Cobblestone));
        Assert.Empty(contents.GetItemInstances(Pickaxe));
    }

    [Fact]
    public void NoBackpackWithoutOpen()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Add(InstanceId, PlayerId, Dirt, 3, null);

        Assert.Null(backpacks.GetContents(InstanceId, PlayerId, Owned()));
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        Assert.Null(backpacks.GetContents("f50bd1d7-1cb5-4ef2-b548-568f48e13e24", PlayerId, Owned()));
        Assert.Null(backpacks.GetContents(InstanceId, "another", Owned()));
    }

    [Fact]
    public void OpeningAgainKeepsTheBackpackAndCloseForgetsIt()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null)));
        backpacks.Add(InstanceId, PlayerId, Dirt, 3, null);
        backpacks.Open(InstanceId, PlayerId, HotbarWith());

        Assert.Equal(3, backpacks.GetContents(InstanceId, PlayerId, Owned())!.GetItemCount(Dirt));

        backpacks.Close(InstanceId, PlayerId);

        Assert.Null(backpacks.GetContents(InstanceId, PlayerId, Owned()));
    }

    [Fact]
    public void AnOpenBackpackKeepsItsMarksPastTheExpiryAndStillCountsCollectedItems()
    {
        long now = 0;
        var backpacks = new AdventureBackpacks(TimeSpan.FromHours(2), () => now);
        const string other = "0123456789abcdef";
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        Assert.Equal(3, backpacks.Add(InstanceId, PlayerId, Cobblestone, 3, null));

        now = TimeSpan.FromHours(3).Ticks / TimeSpan.TicksPerMillisecond;
        backpacks.Open(InstanceId, other, HotbarWith());

        backpacks.Remove(InstanceId, PlayerId, Cobblestone, 3, null);
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Cobblestone, 3, null));
        Assert.Equal(1, backpacks.Add(InstanceId, PlayerId, Cobblestone, 1, null));
    }

    [Fact]
    public void DyingEmptiesTheBackpackButKeepsTheCollectedMarks()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null)));
        backpacks.Add(InstanceId, PlayerId, Dirt, 3, null);

        Inventory taken = backpacks.TakeOnDeath(InstanceId, PlayerId, Owned())!;

        Assert.Equal(8, taken.GetItemCount(Cobblestone));
        Assert.Equal(3, taken.GetItemCount(Dirt));
        Assert.True(backpacks.IsDead(InstanceId, PlayerId));
        Assert.Empty(backpacks.GetContents(InstanceId, PlayerId, Owned())!.StackableItems);

        backpacks.Close(InstanceId, PlayerId);
        backpacks.Open(InstanceId, PlayerId, HotbarWith());

        Assert.False(backpacks.IsDead(InstanceId, PlayerId));
        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Dirt, 3, null));
    }

    [Fact]
    public void RejoiningBeforeTheDisconnectReplacesTheDeadBackpack()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Cobblestone, 8, null)));
        backpacks.TakeOnDeath(InstanceId, PlayerId, Owned());

        backpacks.Open(InstanceId, PlayerId, HotbarWith(new Hotbar.Item(Dirt, 2, null)));

        Assert.False(backpacks.IsDead(InstanceId, PlayerId));
        Assert.Equal(2, backpacks.GetContents(InstanceId, PlayerId, Owned())!.GetItemCount(Dirt));
    }

    [Fact]
    public void NoDeathWithoutABackpack()
    {
        var backpacks = new AdventureBackpacks();

        Assert.Null(backpacks.TakeOnDeath(InstanceId, PlayerId, Owned()));
        Assert.False(backpacks.IsDead(InstanceId, PlayerId));
    }

    [Fact]
    public void StoppingAnInstanceRemovesItsBackpacks()
    {
        var backpacks = new AdventureBackpacks();
        backpacks.Open(InstanceId, PlayerId, HotbarWith());
        backpacks.Open("another-instance", PlayerId, HotbarWith());

        backpacks.CloseInstance(InstanceId);

        Assert.Equal(0, backpacks.Add(InstanceId, PlayerId, Cobblestone, 3, null));
        Assert.Equal(3, backpacks.Add("another-instance", PlayerId, Cobblestone, 3, null));
    }
}
