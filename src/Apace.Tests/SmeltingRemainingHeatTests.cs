using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class SmeltingRemainingHeatTests : IDisposable
{
    private const long Start = 1_800_000_000_000;

    private readonly TempStaticData _data = new();

    public void Dispose()
        => _data.Dispose();

    private Catalog Load()
    {
        _data.Write("catalog/items.json", "[]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("catalog/recipes.json", """
            {
              "crafting": [],
              "smelting": [
                {"id": "glass", "heatRequired": 625, "input": "sand", "output": "glass", "returnItemId": null}
              ]
            }
            """);
        return _data.Load().Catalog;
    }

    private static SmeltingSlot.Fuel Coal(int count)
        => new(new InputItem("coal", count, []), 300, 125);

    private static SmeltingSlot.ActiveJobR Job(int rounds, SmeltingSlot.Fuel? fuel)
        => new("session", "glass", Start, new InputItem("sand", rounds, []), fuel, rounds, 0, false);

    [Fact]
    public void FreshCoalHasLostOnlyWhatItBurnedSoFar()
    {
        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 2_000, Job(10, Coal(1)), null, Load());

        Assert.False(state.Completed);
        Assert.Equal(37_250, state.RemainingHeat);
    }

    [Fact]
    public void FuelLeftBurningFromAnEarlierJobKeepsLosingHeatAtItsOwnRate()
    {
        var burning = new SmeltingSlot.BurningR(Coal(1), 10_000);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 2_000, Job(10, null), burning, Load());

        Assert.False(state.Completed);
        Assert.Equal(9_750, state.RemainingHeat);
    }

    [Fact]
    public void TheSecondPieceOfFuelStartsFullWhenTheFirstHasBurnedOut()
    {
        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 312_000, Job(100, Coal(2)), null, Load());

        Assert.False(state.Completed);
        Assert.Equal(62, state.CompletedRounds);
        Assert.Equal(36_000, state.RemainingHeat);
    }

    [Fact]
    public void AFinishedJobLeavesTheHeatItDidNotUse()
    {
        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 60_000, Job(10, Coal(1)), null, Load());

        Assert.True(state.Completed);
        Assert.Equal(31_250, state.RemainingHeat);
    }
}
