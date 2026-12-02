using Apace.ApiServer.Utils;
using Apace.DB.Models.Common;
using Apace.DB.Models.Player;

namespace Apace.Tests;

public sealed class AdventureDeathLossTests
{
    private const string InstanceId = "8c521fee-6a8b-475e-8784-3ee9183e5c28";
    private const string PlayerId = "6bd8769afeba7d52";
    private const string OtherPlayerId = "0123456789abcdef";
    private const string Cobblestone = "cobblestone";
    private const string Dirt = "dirt";
    private const string Coal = "coal";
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

    private static Hotbar StartingHotbar()
        => HotbarWith(new Hotbar.Item(Cobblestone, 8, null), new Hotbar.Item(Pickaxe, 1, "p1"));

    private static (Inventory Inventory, Inventory Backpack) PlayOneAdventure(AdventureBackpacks backpacks, string playerId)
    {
        Inventory owned = Owned();
        backpacks.Open(InstanceId, playerId, StartingHotbar());

        owned.AddItems(Coal, 5);
        backpacks.Add(InstanceId, playerId, Coal, 5, null);
        owned.AddItems(Dirt, 4);
        backpacks.Add(InstanceId, playerId, Dirt, 4, null);
        owned.AddItems(Sword, [new NonStackableItemInstance("s2", 0)]);
        backpacks.Add(InstanceId, playerId, Sword, 1, "s2");
        owned.TakeItems(Cobblestone, 3);
        backpacks.Remove(InstanceId, playerId, Cobblestone, 3, null);

        Inventory backpack = backpacks.GetContents(InstanceId, playerId, owned)!;
        backpacks.Empty(InstanceId, playerId);
        return (owned, backpack);
    }

    [Fact]
    public void DyingLosesTheHotbarAndEverythingCollected()
    {
        var (inventory, backpack) = PlayOneAdventure(new AdventureBackpacks(), PlayerId);
        Hotbar hotbar = HotbarWith(new Hotbar.Item(Cobblestone, 5, null), new Hotbar.Item(Pickaxe, 1, "p1"), new Hotbar.Item(Coal, 5, null));

        Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, backpack, false, false);

        Assert.Equal(56, inventory.GetItemCount(Cobblestone));
        Assert.Equal(30, inventory.GetItemCount(Dirt));
        Assert.Equal(0, inventory.GetItemCount(Coal));
        Assert.Equal(["p2"], inventory.GetItemInstances(Pickaxe).Select(instance => instance.InstanceId));
        Assert.Equal(["s1"], inventory.GetItemInstances(Sword).Select(instance => instance.InstanceId));

        Assert.Equal(5, lost.GetItemCount(Cobblestone));
        Assert.Equal(4, lost.GetItemCount(Dirt));
        Assert.Equal(5, lost.GetItemCount(Coal));
        Assert.Equal(["p1"], lost.GetItemInstances(Pickaxe).Select(instance => instance.InstanceId));
        Assert.Equal(["s2"], lost.GetItemInstances(Sword).Select(instance => instance.InstanceId));
    }

    [Fact]
    public void TheHotbarIsEmptiedEvenWhenMoreOfTheSameItemIsOwned()
    {
        var (inventory, backpack) = PlayOneAdventure(new AdventureBackpacks(), PlayerId);
        Hotbar hotbar = HotbarWith(new Hotbar.Item(Cobblestone, 5, null), new Hotbar.Item(Pickaxe, 1, "p1"));

        AdventureDeathLoss.Apply(inventory, hotbar, backpack, false, false);

        Assert.All(hotbar.Items, Assert.Null);
        Assert.Equal(56, inventory.GetItemCount(Cobblestone));
    }

    [Fact]
    public void HotbarRetentionKeepsWhatIsOnTheHotbar()
    {
        var (inventory, backpack) = PlayOneAdventure(new AdventureBackpacks(), PlayerId);
        Hotbar hotbar = HotbarWith(new Hotbar.Item(Cobblestone, 5, null), new Hotbar.Item(Pickaxe, 1, "p1"), new Hotbar.Item(Coal, 2, null));

        Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, backpack, true, false);

        Assert.Equal(61, inventory.GetItemCount(Cobblestone));
        Assert.Equal(2, inventory.GetItemCount(Coal));
        Assert.Equal(30, inventory.GetItemCount(Dirt));
        Assert.NotNull(inventory.GetItemInstance(Pickaxe, "p1"));
        Assert.Null(inventory.GetItemInstance(Sword, "s2"));
        Assert.Equal(3, lost.GetItemCount(Coal));
        Assert.Equal(0, lost.GetItemCount(Cobblestone));
        Assert.Equal(hotbar.Items, HotbarWith(new Hotbar.Item(Cobblestone, 5, null), new Hotbar.Item(Pickaxe, 1, "p1"), new Hotbar.Item(Coal, 2, null)).Items);
    }

    [Fact]
    public void BackpackRetentionKeepsWhatIsNotOnTheHotbar()
    {
        var (inventory, backpack) = PlayOneAdventure(new AdventureBackpacks(), PlayerId);
        Hotbar hotbar = HotbarWith(new Hotbar.Item(Cobblestone, 5, null), new Hotbar.Item(Pickaxe, 1, "p1"), new Hotbar.Item(Coal, 2, null));

        Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, backpack, false, true);

        Assert.Equal(56, inventory.GetItemCount(Cobblestone));
        Assert.Equal(3, inventory.GetItemCount(Coal));
        Assert.Equal(34, inventory.GetItemCount(Dirt));
        Assert.Null(inventory.GetItemInstance(Pickaxe, "p1"));
        Assert.NotNull(inventory.GetItemInstance(Sword, "s2"));
        Assert.Equal(2, lost.GetItemCount(Coal));
        Assert.All(hotbar.Items, Assert.Null);
    }

    [Fact]
    public void BothRetentionsKeepEverything()
    {
        var (inventory, backpack) = PlayOneAdventure(new AdventureBackpacks(), PlayerId);
        Hotbar hotbar = HotbarWith(new Hotbar.Item(Cobblestone, 5, null));

        Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, backpack, true, true);

        Assert.Empty(lost.StackableItems);
        Assert.Empty(lost.NonStackableItems);
        Assert.Equal(61, inventory.GetItemCount(Cobblestone));
        Assert.Equal(5, inventory.GetItemCount(Coal));
    }

    [Fact]
    public void NeverTakesMoreThanIsOwned()
    {
        var backpack = new Inventory();
        backpack.AddItems(Coal, 10);
        backpack.AddItems(Pickaxe, [new NonStackableItemInstance("gone", 0)]);
        var inventory = new Inventory();
        inventory.AddItems(Coal, 4);

        Inventory lost = AdventureDeathLoss.Apply(inventory, new Hotbar(), backpack, false, false);

        Assert.Equal(0, inventory.GetItemCount(Coal));
        Assert.Equal(4, lost.GetItemCount(Coal));
        Assert.Empty(lost.GetItemInstances(Pickaxe));
    }

    [Fact]
    public void OnlyTheDeadPlayerLosesAnything()
    {
        var backpacks = new AdventureBackpacks();
        Inventory otherOwned = Owned();
        backpacks.Open(InstanceId, OtherPlayerId, StartingHotbar());
        otherOwned.AddItems(Coal, 5);
        backpacks.Add(InstanceId, OtherPlayerId, Coal, 5, null);

        var (inventory, backpack) = PlayOneAdventure(backpacks, PlayerId);
        AdventureDeathLoss.Apply(inventory, StartingHotbar(), backpack, false, false);

        Inventory otherBackpack = backpacks.GetContents(InstanceId, OtherPlayerId, otherOwned)!;
        Assert.Equal(5, otherBackpack.GetItemCount(Coal));
        Assert.Equal(8, otherBackpack.GetItemCount(Cobblestone));
        Assert.Equal(5, otherOwned.GetItemCount(Coal));
    }

    [Fact]
    public void DyingTwiceLosesNothingMore()
    {
        var backpacks = new AdventureBackpacks();
        var (inventory, backpack) = PlayOneAdventure(backpacks, PlayerId);
        AdventureDeathLoss.Apply(inventory, StartingHotbar(), backpack, false, false);
        int cobblestone = inventory.GetItemCount(Cobblestone);

        Inventory again = backpacks.GetContents(InstanceId, PlayerId, inventory)!;
        Inventory lost = AdventureDeathLoss.Apply(inventory, new Hotbar(), again, false, false);

        Assert.Empty(lost.StackableItems);
        Assert.Empty(lost.NonStackableItems);
        Assert.Equal(cobblestone, inventory.GetItemCount(Cobblestone));
    }

    [Fact]
    public void ADeathIsRecordedOncePerPlayerAndInstance()
    {
        string instanceId = Guid.NewGuid().ToString();

        Assert.False(AdventureDeathLoss.IsDead(instanceId, PlayerId));
        Assert.True(AdventureDeathLoss.MarkDead(instanceId, PlayerId));
        Assert.False(AdventureDeathLoss.MarkDead(instanceId, PlayerId));

        Assert.True(AdventureDeathLoss.IsDead(instanceId, PlayerId));
        Assert.True(AdventureDeathLoss.IsDead(instanceId, PlayerId.ToUpperInvariant()));
        Assert.False(AdventureDeathLoss.IsDead(instanceId, OtherPlayerId));
        Assert.False(AdventureDeathLoss.IsDead(Guid.NewGuid().ToString(), PlayerId));
    }

    [Fact]
    public void RejoiningOrStoppingTheInstanceForgetsTheDeath()
    {
        string instanceId = Guid.NewGuid().ToString();
        AdventureDeathLoss.MarkDead(instanceId, PlayerId);
        AdventureDeathLoss.MarkDead(instanceId, OtherPlayerId);

        Assert.True(AdventureDeathLoss.Revive(instanceId, PlayerId));
        Assert.False(AdventureDeathLoss.Revive(instanceId, PlayerId));
        Assert.False(AdventureDeathLoss.IsDead(instanceId, PlayerId));
        Assert.True(AdventureDeathLoss.IsDead(instanceId, OtherPlayerId));

        AdventureDeathLoss.ForgetInstance(instanceId);

        Assert.False(AdventureDeathLoss.IsDead(instanceId, OtherPlayerId));
    }

    [Fact]
    public void ARemoveForADeadPlayerReportsSuccessWithoutTouchingTheInventory()
    {
        Assert.Equal(true, AdventureDeathLoss.RemovedFromDeadPlayer("p1", 1));
        Assert.Equal(4, AdventureDeathLoss.RemovedFromDeadPlayer(null, 4));
    }
}
