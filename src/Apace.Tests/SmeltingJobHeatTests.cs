using System.Text.Json;
using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class SmeltingJobHeatTests : IDisposable
{
    private const long Start = 1_800_000_000_000;

    private readonly TempStaticData _data = new();

    public void Dispose()
        => _data.Dispose();

    private Catalog Load(int heatRequired)
    {
        _data.Write("catalog/items.json", "[]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("catalog/recipes.json", $$"""
            {
              "crafting": [],
              "smelting": [
                {"id": "iron", "heatRequired": {{heatRequired}}, "input": "iron_ore", "output": "iron_ingot", "returnItemId": null}
              ]
            }
            """);
        return _data.Load().Catalog;
    }

    private static SmeltingSlot.Fuel Coal(int count)
        => new(new InputItem("coal", count, []), 300, 125);

    [Fact]
    public void AJobRunsOnTheHeatItWasStartedWith()
    {
        var job = new SmeltingSlot.ActiveJobR("session", "iron", Start, new InputItem("iron_ore", 10, []), Coal(1), 10, 0, false, 625);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 60_000, job, null, Load(75_000));

        Assert.True(state.Completed);
        Assert.Equal(10, state.AvailableRounds);
        Assert.Equal(Start + 50_000, state.TotalCompletionTime);
        Assert.Equal(31_250, state.RemainingHeat);
    }

    [Fact]
    public void AJobStartedOnLongHeatKeepsItWhenTheRecipeGetsShorter()
    {
        var job = new SmeltingSlot.ActiveJobR("session", "iron", Start, new InputItem("iron_ore", 2, []), Coal(4), 2, 0, false, 75_000);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 60_000, job, null, Load(625));

        Assert.False(state.Completed);
        Assert.Equal(0, state.CompletedRounds);
        Assert.Equal(Start + 600_000, state.NextCompletionTime);
        Assert.Equal(Start + 1_200_000, state.TotalCompletionTime);
    }

    [Fact]
    public void AJobWithoutItsOwnHeatUsesTheRecipe()
    {
        var job = new SmeltingSlot.ActiveJobR("session", "iron", Start, new InputItem("iron_ore", 10, []), Coal(1), 10, 0, false);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 60_000, job, null, Load(625));

        Assert.True(state.Completed);
        Assert.Equal(Start + 50_000, state.TotalCompletionTime);
    }

    [Fact]
    public void AStoredJobFromBeforeTheHeatWasKeptStillLoads()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        const string stored = """{"sessionId":"session","recipeId":"iron","startTime":1800000000000,"input":{"id":"iron_ore","count":10,"instances":[]},"addedFuel":{"item":{"id":"coal","count":1,"instances":[]},"burnDuration":300,"heatPerSecond":125},"totalRounds":10,"collectedRounds":0,"finishedEarly":false}""";

        SmeltingSlot.ActiveJobR? job = JsonSerializer.Deserialize<SmeltingSlot.ActiveJobR>(stored, options);

        Assert.NotNull(job);
        Assert.Null(job.HeatRequired);
        Assert.Equal(10, job.TotalRounds);
        Assert.Contains("\"heatRequired\":75000", JsonSerializer.Serialize(job with { HeatRequired = 75_000 }, options));
    }
}
