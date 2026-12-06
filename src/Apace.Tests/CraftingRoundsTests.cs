using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class CraftingRoundsTests : IDisposable
{
    private const long Start = 1_800_000_000_000;

    private readonly TempStaticData _data = new();

    public void Dispose()
        => _data.Dispose();

    private Catalog Load(int duration)
    {
        _data.Write("catalog/items.json", "[]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("catalog/recipes.json", $$"""
            {
              "crafting": [
                {"id": "planks", "duration": {{duration}}, "category": "CONSTRUCTION", "ingredients": [{"count": 1, "possibleItemIds": ["log"]}], "output": {"itemId": "planks", "count": 4}, "returnItems": []}
              ],
              "smelting": []
            }
            """);
        return _data.Load().Catalog;
    }

    private static CraftingSlot.ActiveJobR Job(int collectedRounds)
        => new("session", "planks", Start, [[new InputItem("log", 8, [])]], 8, collectedRounds, false);

    [Fact]
    public void RoundsFinishOneRecipeTimeApart()
    {
        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start + 20_000, Job(3), Load(5));

        Assert.Equal(4, state.CompletedRounds);
        Assert.Equal(1, state.AvailableRounds);
        Assert.Equal(4, Assert.Single(state.Input).Count);
    }

    [Fact]
    public void RoundsAlreadyCollectedStayCollectedWhenTheRecipeGetsALongerTime()
    {
        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start + 20_000, Job(3), Load(30));

        Assert.Equal(3, state.CompletedRounds);
        Assert.Equal(0, state.AvailableRounds);
        Assert.Equal(5, Assert.Single(state.Input).Count);
        Assert.Equal(Start + 120_000, state.NextCompletionTime);
        Assert.False(state.Completed);
    }
}
