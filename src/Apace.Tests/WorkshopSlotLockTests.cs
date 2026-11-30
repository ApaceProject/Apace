using System.Text.Json;
using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;

namespace Apace.Tests;

public sealed class WorkshopSlotLockTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public void NewPlayersStartWithOnlyTheFirstSlotsOpen()
    {
        var crafting = new CraftingSlots();
        var smelting = new SmeltingSlots();

        Assert.Equal([false, true, true], crafting.Slots.Select(slot => slot.Locked));
        Assert.Equal([false, true, true], smelting.Slots.Select(slot => slot.Locked));
    }

    [Fact]
    public void SlotsSavedBeforeTheLocksAreLockedWhenRead()
    {
        const string saved = """{"slots":[{"activeJob":null,"locked":false},{"activeJob":null,"locked":false},{"activeJob":null,"locked":false}]}""";

        CraftingSlots crafting = JsonSerializer.Deserialize<CraftingSlots>(saved, Options)!;

        Assert.Equal([false, true, true], crafting.Slots.Select(slot => slot.Locked));
        Assert.Equal(CraftingSlots.CurrentLockRevision, crafting.LockRevision);
    }

    [Fact]
    public void ASlotWithAJobRunningIsLeftOpen()
    {
        const string saved = """{"slots":[{"activeJob":null,"locked":false},{"activeJob":{"sessionId":"s","recipeId":"r","startTime":1,"input":[],"totalRounds":1,"collectedRounds":0,"finishedEarly":false},"locked":false},{"activeJob":null,"locked":false}]}""";

        CraftingSlots crafting = JsonSerializer.Deserialize<CraftingSlots>(saved, Options)!;

        Assert.Equal([false, false, true], crafting.Slots.Select(slot => slot.Locked));
    }

    [Fact]
    public void ABoughtSlotStaysOpenAfterSaving()
    {
        var smelting = new SmeltingSlots();
        smelting.Unlock(1);

        SmeltingSlots reread = JsonSerializer.Deserialize<SmeltingSlots>(JsonSerializer.Serialize(smelting, Options), Options)!;

        Assert.Equal([false, false, true], reread.Slots.Select(slot => slot.Locked));
    }

    [Fact]
    public void MigratedSlotsAreNotLockedAgainAfterBuying()
    {
        const string saved = """{"slots":[{"activeJob":null,"locked":false},{"activeJob":null,"locked":false},{"activeJob":null,"locked":false}]}""";
        CraftingSlots crafting = JsonSerializer.Deserialize<CraftingSlots>(saved, Options)!;
        crafting.Unlock(1);

        CraftingSlots reread = JsonSerializer.Deserialize<CraftingSlots>(JsonSerializer.Serialize(crafting, Options), Options)!;

        Assert.Equal([false, false, true], reread.Slots.Select(slot => slot.Locked));
    }

    [Theory]
    [InlineData(2, 380)]
    [InlineData(3, 630)]
    public void CraftingSlotsCostTheOriginalPrice(int slotIndex, int price)
        => Assert.Equal(price, CraftingCalculator.CalculateUnlockPrice(slotIndex));

    [Theory]
    [InlineData(2, 260)]
    [InlineData(3, 480)]
    public void SmeltingSlotsCostTheOriginalPrice(int slotIndex, int price)
        => Assert.Equal(price, SmeltingCalculator.CalculateUnlockPrice(slotIndex));
}
