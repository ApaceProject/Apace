using System.Text.Json;
using Apace.ApiServer.Utils;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class RecipeDurationsTests : IDisposable
{
    private const string Planks = "5214749f-ac31-431c-a98e-efbefba4c014";
    private const string DiamondPickaxe = "a2a30a4e-e16d-45e6-b1e6-419dc573b6d3";

    private readonly TempStaticData _data = new();

    public void Dispose()
        => _data.Dispose();

    private Catalog.RecipesCatalogR Load(string? durations)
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
              "smelting": []
            }
            """);
        if (durations is not null)
        {
            _data.Write("catalog/recipeDurations.json", durations);
        }

        return _data.Load().Catalog.RecipesCatalog;
    }

    private static string Durations(string id, int seconds)
        => $$"""{"crafting": {"{{id}}": {"item": "x", "duration": {{seconds}}, "source": "guess", "basis": "test"} } }""";

    [Fact]
    public void WithoutADurationFileRecipesKeepTheirOwnTime()
    {
        Catalog.RecipesCatalogR recipes = Load(null);

        Assert.Equal(5, recipes.GetCraftingRecipe(Planks)!.Duration);
        Assert.Equal(5, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
    }

    [Fact]
    public void TheDurationFileSetsTheTimeOfTheRecipesItNames()
    {
        Catalog.RecipesCatalogR recipes = Load(Durations(DiamondPickaxe, 28800));

        Assert.Equal(5, recipes.GetCraftingRecipe(Planks)!.Duration);
        Assert.Equal(28800, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
        Assert.Equal(28800, recipes.Crafting.Single(recipe => recipe.Id == DiamondPickaxe).Duration);
    }

    [Fact]
    public void ADurationForARecipeThatDoesNotExistIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Durations("no-such-recipe", 30)));

    [Fact]
    public void ADurationBelowOneSecondIsRefused()
        => Assert.Throws<StaticDataException>(() => Load(Durations(Planks, 0)));

    [Fact]
    public void AStackOfEightHourJobsCountsDownInWholeRounds()
    {
        Catalog.RecipesCatalogR recipes = Load(Durations(DiamondPickaxe, 28800));
        Catalog catalog = _data.Load().Catalog;
        const long start = 1_800_000_000_000;
        const long round = 28_800_000;
        var job = new CraftingSlot.ActiveJobR("session", DiamondPickaxe, start, [[new InputItem("diamond", 192, [])], [new InputItem("stick", 128, [])]], 64, 0, false);

        CraftingCalculator.State state = CraftingCalculator.CalculateState(start + round * 2 + 1, job, catalog);

        Assert.Equal(28800, recipes.GetCraftingRecipe(DiamondPickaxe)!.Duration);
        Assert.Equal(2, state.CompletedRounds);
        Assert.Equal(start + round * 3, state.NextCompletionTime);
        Assert.Equal(start + round * 64, state.TotalCompletionTime);
        Assert.False(state.Completed);
        Assert.Equal(30_240, CraftingCalculator.CalculateFinishPrice((int)(state.TotalCompletionTime - (start + round))).Price);
    }

    [Fact]
    public void TheShippedFileKeepsTheDocumentedTimesAndNamesTheSourceOfEveryTime()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "staticdata-extras", "catalog", "recipeDurations.json")));
        JsonElement crafting = document.RootElement.GetProperty("crafting");

        Dictionary<string, int> documented = new()
        {
            ["5214749f-ac31-431c-a98e-efbefba4c014"] = 30,
            ["eb2e917a-5f8c-46fe-894c-aa9395c185a0"] = 30,
            ["ae537c6b-70f3-466b-93cf-daf470cc9622"] = 3600,
            ["d7cd66ee-d966-46c6-8ab4-0447e4b6ea6a"] = 3600,
            ["ab408ddb-a5f8-47c9-b01e-2eed0ea04fab"] = 9600,
            ["353b0c32-db72-4ad9-9a50-5165697a3b57"] = 19200,
            ["830b00a2-f0d6-420c-b530-0eeab4ad555e"] = 19200,
            ["d63709e8-47a7-4af1-8836-73e4c74f3d25"] = 28800,
            ["a2a30a4e-e16d-45e6-b1e6-419dc573b6d3"] = 28800,
        };
        foreach ((string id, int seconds) in documented)
        {
            JsonElement entry = crafting.GetProperty(id);
            Assert.Equal(seconds, entry.GetProperty("duration").GetInt32());
            Assert.Equal("wiki", entry.GetProperty("source").GetString());
        }

        foreach (JsonProperty entry in crafting.EnumerateObject())
        {
            Assert.InRange(entry.Value.GetProperty("duration").GetInt32(), 1, 28800);
            Assert.Contains(entry.Value.GetProperty("source").GetString(), new[] { "wiki", "guess" });
            Assert.False(string.IsNullOrWhiteSpace(entry.Value.GetProperty("basis").GetString()));
        }
    }
}
