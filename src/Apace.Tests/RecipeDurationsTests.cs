using System.Text.Json;
using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class RecipeDurationsTests : IDisposable
{
    private const string Planks = "5214749f-ac31-431c-a98e-efbefba4c014";
    private const string DiamondPickaxe = "a2a30a4e-e16d-45e6-b1e6-419dc573b6d3";
    private const string IronIngot = "4cf90212-9c97-42bf-8c21-8ca34a4eec79";
    private const long Start = 1_800_000_000_000;

    private readonly TempStaticData _data = new();

    public void Dispose()
        => _data.Dispose();

    private Catalog Load(string? durations, bool enabled = true)
    {
        _data.Write("catalog/items.json", "[]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("catalog/recipes.json", $$"""
            {
              "crafting": [
                {"id": "{{Planks}}", "duration": 5, "category": "CONSTRUCTION", "ingredients": [{"count": 1, "possibleItemIds": ["log"]}], "output": {"itemId": "planks", "count": 4}, "returnItems": []},
                {"id": "{{DiamondPickaxe}}", "duration": 5, "category": "EQUIPMENT", "ingredients": [{"count": 3, "possibleItemIds": ["diamond"]}, {"count": 2, "possibleItemIds": ["stick"]}], "output": {"itemId": "diamond_pickaxe", "count": 1}, "returnItems": []}
              ],
              "smelting": [
                {"id": "{{IronIngot}}", "heatRequired": 625, "input": "iron_ore", "output": "iron_ingot", "returnItemId": null}
              ]
            }
            """);
        if (durations is not null)
        {
            _data.Write("catalog/recipeDurations.json", durations);
        }

        return _data.Load(enabled).Catalog;
    }

    private static string Durations(string id, int seconds)
        => $$"""{"crafting": {"{{id}}": {"item": "x", "duration": {{seconds}}, "source": "guess", "basis": "test"} } }""";

    private static string Heat(string id, int heat)
        => $$"""{"smelting": {"{{id}}": {"item": "x", "from": "y", "heatRequired": {{heat}}, "secondsOnCoal": 1, "source": "guess", "basis": "test"} } }""";

    private static SmeltingSlot.Fuel Coal(int count)
        => new(new InputItem("coal", count, []), 300, 125);

    [Fact]
    public void WithoutADurationFileRecipesKeepTheirOwnTime()
    {
        Catalog.RecipesCatalogR recipes = Load(null).RecipesCatalog;

        Assert.Equal(5, recipes.GetCraftingRecipe(Planks)!.Duration);
        Assert.Equal(5, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
        Assert.Equal(625, recipes.GetSmeltingRecipe(IronIngot)!.HeatRequired);
        Assert.Equal(625, recipes.GetSmeltingRecipe(IronIngot)!.CatalogHeatRequired);
    }

    [Fact]
    public void WithTheSwitchOffTheDurationFileIsNotRead()
    {
        Catalog.RecipesCatalogR recipes = Load("""{"crafting": {"no-such-recipe": {"duration": 0} }, "smelting": {"no-such-recipe": {"heatRequired": 0} } }""", false).RecipesCatalog;

        Assert.Equal(5, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
        Assert.Equal(625, recipes.GetSmeltingRecipe(IronIngot)!.HeatRequired);
    }

    [Fact]
    public void TheDurationFileSetsTheTimeOfTheRecipesItNames()
    {
        Catalog.RecipesCatalogR recipes = Load(Durations(DiamondPickaxe, 28800)).RecipesCatalog;

        Assert.Equal(5, recipes.GetCraftingRecipe(Planks)!.Duration);
        Assert.Equal(28800, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
        Assert.Equal(28800, recipes.Crafting.Single(recipe => recipe.Id == DiamondPickaxe).Duration);
        Assert.Equal(625, recipes.GetSmeltingRecipe(IronIngot)!.HeatRequired);
    }

    [Fact]
    public void TheDurationFileSetsTheHeatOfTheSmeltingRecipesItNames()
    {
        Catalog.RecipesCatalogR recipes = Load(Heat(IronIngot, 75_000)).RecipesCatalog;

        Assert.Equal(75_000, recipes.GetSmeltingRecipe(IronIngot)!.HeatRequired);
        Assert.Equal(75_000, recipes.Smelting.Single(recipe => recipe.Id == IronIngot).HeatRequired);
        Assert.Equal(625, recipes.GetSmeltingRecipe(IronIngot)!.CatalogHeatRequired);
        Assert.Equal(5, recipes.GetCraftingRecipe(Planks)!.Duration);
    }

    [Fact]
    public void ADurationForARecipeThatDoesNotExistIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Durations("no-such-recipe", 30)));

    [Fact]
    public void ADurationBelowOneSecondIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Durations(Planks, 0)));

    [Fact]
    public void HeatForASmeltingRecipeThatDoesNotExistIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Heat("no-such-recipe", 3750)));

    [Fact]
    public void HeatBelowOneIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Heat(IronIngot, 0)));

    [Fact]
    public void AStackOfEightHourJobsCountsDownInWholeRounds()
    {
        Catalog catalog = Load(Durations(DiamondPickaxe, 28800));
        const long round = 28_800_000;
        var job = new CraftingSlot.ActiveJobR("session", DiamondPickaxe, Start, [[new InputItem("diamond", 192, [])], [new InputItem("stick", 128, [])]], 64, 0, false);

        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start + round * 2 + 1, job, catalog);

        Assert.Equal(2, state.CompletedRounds);
        Assert.Equal(Start + round * 3, state.NextCompletionTime);
        Assert.Equal(Start + round * 64, state.TotalCompletionTime);
        Assert.False(state.Completed);
    }

    [Fact]
    public void AFurnaceFilledBeforeTheHeatFileStillFinishesOnTheOldHeat()
    {
        Catalog catalog = Load(Heat(IronIngot, 75_000));
        var job = new SmeltingSlot.ActiveJobR("session", IronIngot, Start, new InputItem("iron_ore", 10, []), Coal(1), 10, 0, false);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 3_600_000, job, null, catalog);

        Assert.True(state.Completed);
        Assert.Equal(10, state.AvailableRounds);
        Assert.Equal(Start + 50_000, state.TotalCompletionTime);
        Assert.Equal(31_250, state.RemainingHeat);
    }

    [Fact]
    public void TenIronIngotsTakeTwentyCoalAndAnHourAndFortyMinutes()
    {
        Catalog catalog = Load(Heat(IronIngot, 75_000));
        var job = new SmeltingSlot.ActiveJobR("session", IronIngot, Start, new InputItem("iron_ore", 10, []), Coal(20), 10, 0, false, 75_000);

        SmeltingCalculator.State state = SmeltingCalculator.CalculateState(Start + 1_500_000, job, null, catalog);

        Assert.Equal(2, state.CompletedRounds);
        Assert.Equal(Start + 1_800_000, state.NextCompletionTime);
        Assert.Equal(Start + 6_000_000, state.TotalCompletionTime);
        Assert.Equal(15, state.RemainingAddedFuel!.Item.Count);
        Assert.Equal(0, state.RemainingHeat);
        Assert.Throws<InvalidOperationException>(() => SmeltingCalculator.CalculateState(Start, job with { AddedFuel = Coal(19) }, null, catalog));
    }

    [Fact]
    public void TheShippedFileKeepsTheDocumentedTimesAndNamesTheSourceOfEveryValue()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "staticdata-extras", "catalog", "recipeDurations.json")));
        JsonElement crafting = document.RootElement.GetProperty("crafting");
        JsonElement smelting = document.RootElement.GetProperty("smelting");
        string[] sources = ["screenshot", "wiki", "guess"];

        Dictionary<string, (int Seconds, string Source)> documented = new()
        {
            ["5214749f-ac31-431c-a98e-efbefba4c014"] = (30, "wiki"),
            ["eb2e917a-5f8c-46fe-894c-aa9395c185a0"] = (30, "wiki"),
            ["ae537c6b-70f3-466b-93cf-daf470cc9622"] = (3600, "wiki"),
            ["d7cd66ee-d966-46c6-8ab4-0447e4b6ea6a"] = (3600, "wiki"),
            ["ab408ddb-a5f8-47c9-b01e-2eed0ea04fab"] = (9600, "wiki"),
            ["353b0c32-db72-4ad9-9a50-5165697a3b57"] = (19200, "wiki"),
            ["830b00a2-f0d6-420c-b530-0eeab4ad555e"] = (19200, "wiki"),
            ["d63709e8-47a7-4af1-8836-73e4c74f3d25"] = (28800, "wiki"),
            ["a2a30a4e-e16d-45e6-b1e6-419dc573b6d3"] = (28800, "wiki"),
            ["18dce5cd-c429-43d6-83fa-ff8dc3361b0f"] = (570, "screenshot"),
            ["a6d72668-8ac4-48f0-9826-91c4d575ec13"] = (570, "screenshot"),
        };
        foreach ((string id, (int seconds, string source)) in documented)
        {
            JsonElement entry = crafting.GetProperty(id);
            Assert.Equal(seconds, entry.GetProperty("duration").GetInt32());
            Assert.Equal(source, entry.GetProperty("source").GetString());
        }

        foreach (JsonProperty entry in crafting.EnumerateObject())
        {
            Assert.InRange(entry.Value.GetProperty("duration").GetInt32(), 1, 28800);
            Assert.Contains(entry.Value.GetProperty("source").GetString(), sources);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.GetProperty("basis").GetString()));
        }

        JsonElement diamond = smelting.GetProperty("bf82dccd-8701-d042-0f77-08660896d3a0");
        Assert.Equal(450_000, diamond.GetProperty("heatRequired").GetInt32());
        Assert.Equal("wiki", diamond.GetProperty("source").GetString());
        Assert.Equal(75_000, smelting.GetProperty(IronIngot).GetProperty("heatRequired").GetInt32());

        const int coalHeatPerSecond = 125;
        const int charcoalHeat = 250 * 100;
        foreach (JsonProperty entry in smelting.EnumerateObject())
        {
            int heat = entry.Value.GetProperty("heatRequired").GetInt32();
            Assert.InRange(heat, 1, 450_000);
            Assert.Equal(heat, entry.Value.GetProperty("secondsOnCoal").GetInt32() * coalHeatPerSecond);
            Assert.Contains(entry.Value.GetProperty("source").GetString(), sources);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.GetProperty("basis").GetString()));
            if (entry.Value.GetProperty("item").GetString() == "coal:1")
            {
                Assert.True(heat < charcoalHeat);
            }
        }
    }
}
