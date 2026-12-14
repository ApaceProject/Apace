using System.Text.Json;
using Apace.StaticData;

using SData = Apace.StaticData.StaticData;

namespace Apace.Tests;

public sealed class WorkshopBoostDataTests : IDisposable
{
    private static readonly Dictionary<string, (string Name, int Value, long Duration)> Boosts = new()
    {
        ["77103bc4-d7ba-4d1b-8e5e-16e6f61ef2f1"] = ("crafting_1", 100, 600_000),
        ["bbc49cb2-7fc3-4a28-896c-53738333e9be"] = ("crafting_2", 300, 900_000),
        ["d125871c-11d0-4868-8d0b-fe2d5bf5b0f8"] = ("crafting_3", 700, 1_800_000),
        ["b0633e20-bc3c-4b5f-a0e4-b5b3b20eb38e"] = ("smelting_1", 100, 600_000),
        ["cc576bfd-8ad5-4ae2-a05b-75e9a1805593"] = ("smelting_2", 300, 900_000),
        ["0dc51b5f-945b-4c24-b0e0-cc3b13a7361a"] = ("smelting_3", 700, 1_800_000),
    };

    private readonly List<TempStaticData> _data = [];

    public void Dispose()
    {
        foreach (TempStaticData data in _data)
        {
            data.Dispose();
        }
    }

    private static string Repo(params string[] path)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine([dir.FullName, .. path]);
    }

    private static void Copy(TempStaticData data, string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*.json"))
        {
            data.Write($"{to}/{Path.GetFileName(file)}", File.ReadAllText(file));
        }
    }

    private SData Load(bool boostFiles = true, bool workshopBoosts = true)
    {
        TempStaticData data = new();
        _data.Add(data);

        data.Write("catalog/items.json", File.ReadAllText(Repo("staticdata", "catalog", "items.json")));
        data.Write("catalog/itemEfficiencyCategories.json", "[]");
        data.Write("catalog/itemJournalGroups.json", "[]");
        data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        data.Write("playfab/shop_tabs/2.json", File.ReadAllText(Repo("staticdata", "playfab", "shop_tabs", "2.json")));
        data.Write("playfab/shop_not_search_query_tags.txt", "");
        Copy(data, Repo("staticdata", "playfab", "items"), "playfab/items");
        data.Write("tappables/chest_tappable_map.json", File.ReadAllText(Repo("staticdata", "tappables", "chest_tappable_map.json")));
        foreach (string rarity in new[] { "common", "uncommon", "rare", "epic" })
        {
            data.Write($"adventures/{rarity}/{rarity}-loot.json", File.ReadAllText(Repo("staticdata-extras", "adventures", rarity, $"{rarity}-loot.json")));
        }

        if (boostFiles)
        {
            Copy(data, Repo("staticdata-extras", "playfab", "workshop_boosts", "items"), "playfab/workshop_boosts/items");
            Copy(data, Repo("staticdata-extras", "playfab", "workshop_boosts", "shop_tabs"), "playfab/workshop_boosts/shop_tabs");
            Copy(data, Repo("staticdata-extras", "tappables", "workshop_boosts"), "tappables/workshop_boosts");
        }

        return data.Load(workshopBoosts: workshopBoosts);
    }

    private static Playfab.Tab BoostsTab(SData staticData)
        => staticData.Playfab.ShopTabs.Single(tab => tab.TabId == "boosts");

    [Fact]
    public void TheHiddenItemsAreTheCatalogsCraftingAndSmeltingBoosts()
    {
        string[] boosts = [.. Load().Catalog.ItemsCatalog.Items
            .Where(item => item.BoostInfo is not null && item.BoostInfo.Effects.Any(effect => effect.Type is Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE.CRAFTING or Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE.SMELTING))
            .Select(item => item.Id)];

        Assert.Equal(WorkshopBoosts.ItemIds.Order(), boosts.Order());
    }

    [Fact]
    public void WithTheOptionOffTheShopAndTheChestsAreTheBaseOnes()
    {
        SData staticData = Load(workshopBoosts: false);
        SData baseData = Load(boostFiles: false);

        Assert.DoesNotContain(staticData.Playfab.Items.Values, item => item.Data is Playfab.Item.InventoryItemData data && Boosts.ContainsKey(data.Id.ToString()));
        Assert.Equal(baseData.Playfab.Items.Keys.Order(), staticData.Playfab.Items.Keys.Order());
        Assert.Equal(JsonSerializer.Serialize(baseData.Playfab.ShopTabs), JsonSerializer.Serialize(staticData.Playfab.ShopTabs));
        Playfab.Item.QueryManifestData manifest = staticData.Playfab.Items.Values.Select(item => item.Data).OfType<Playfab.Item.QueryManifestData>().Single();
        Assert.Equal(JsonSerializer.Serialize(baseData.Playfab.ShopTabs), JsonSerializer.Serialize(manifest.Tabs));

        Assert.Equal(JsonSerializer.Serialize(baseData.TappablesConfig.Tappables), JsonSerializer.Serialize(staticData.TappablesConfig.Tappables));

        Assert.Empty(staticData.AdventureLoot.Errors);
        foreach (string rarity in new[] { "common", "uncommon", "rare", "epic" })
        {
            Assert.DoesNotContain(staticData.AdventureLoot.GetTable(rarity)!.Items, item => Boosts.ContainsKey(item.Id));
        }
    }

    [Fact]
    public void TheCatalogKeepsTheOriginalSpeedsAndDurations()
    {
        Catalog.ItemsCatalogR items = Load().Catalog.ItemsCatalog;

        foreach ((string id, (string name, int value, long duration)) in Boosts)
        {
            Catalog.ItemsCatalogR.Item item = items.GetItem(id)!;
            Assert.Equal(name, item.Name);
            Assert.Equal(duration, item.BoostInfo!.Duration);
            Assert.Equal(value, Assert.Single(item.BoostInfo.Effects).Value);
        }
    }

    [Fact]
    public void EveryBoostCanBeBoughtFromTheBoostsTab()
    {
        Playfab playfab = Load().Playfab;

        Playfab.Item.InventoryItemData[] offers = [.. playfab.Items.Values
            .Select(item => item.Data)
            .OfType<Playfab.Item.InventoryItemData>()
            .Where(data => Boosts.ContainsKey(data.Id.ToString()))];
        string[] listed = [.. playfab.ShopTabs.Single(tab => tab.TabId == "boosts").ScreenLayoutQueries.SelectMany(query => query.Queries).SelectMany(query => query.ProductIds)];

        Assert.Equal(6, offers.Length);
        foreach (Playfab.Item.InventoryItemData offer in offers)
        {
            int level = Boosts[offer.Id.ToString()].Name[^1] - '0';
            Assert.Equal(level switch { 1 => (2, 1), 2 => (19, 5), _ => (25, 3) }, (offer.Cost, offer.Amount));
        }

        foreach (Playfab.Item item in playfab.Items.Values.Where(item => item.Data is Playfab.Item.InventoryItemData data && Boosts.ContainsKey(data.Id.ToString())))
        {
            Assert.Contains(item.Id.ToString(), listed);
        }
    }

    [Fact]
    public void TheBoostOffersSitInTheMiddleOfTheBoostsTab()
    {
        Playfab.Tab tab = BoostsTab(Load());
        Playfab.Tab baseTab = BoostsTab(Load(boostFiles: false));

        Assert.Equal(baseTab.ScreenLayoutQueries.Count + 4, tab.ScreenLayoutQueries.Count);
        Assert.Equal(JsonSerializer.Serialize(baseTab.ScreenLayoutQueries), JsonSerializer.Serialize(tab.ScreenLayoutQueries.Take(14).Concat(tab.ScreenLayoutQueries.Skip(18))));
        Assert.Equal(
            ["987f451b-2750-4339-8560-09a7e3cf6a40", "974afac0-0e17-449c-97f3-cba0ede1f36b", "79ae09ed-2888-438e-8c85-81e01d64b154", "67999e9e-69a2-4552-a812-1bac213491e7", "cfbb3842-2195-4420-9711-f2c8f962cb9d", "469acc92-a8a4-4cf6-a068-70f36b5ec0a6"],
            tab.ScreenLayoutQueries.Skip(14).Take(4).SelectMany(query => query.Queries).SelectMany(query => query.ProductIds));
    }

    [Fact]
    public void ChestTappablesSometimesHoldALevelOneOrTwoBoost()
    {
        TappablesConfig.TappableConfig chest = Assert.Single(Load().TappablesConfig.Tappables);
        TappablesConfig.TappableConfig baseChest = Assert.Single(Load(boostFiles: false).TappablesConfig.Tappables);

        string[] boostDrops = [.. chest.DropSets.SelectMany(dropSet => dropSet.Items).Where(Boosts.ContainsKey).Distinct()];

        Assert.Equal(718, chest.DropSets.Sum(dropSet => dropSet.Chance));
        Assert.Equal(baseChest.DropSets.Length + 4, chest.DropSets.Length);
        Assert.Equal(JsonSerializer.Serialize(baseChest.DropSets), JsonSerializer.Serialize(chest.DropSets.Take(baseChest.DropSets.Length)));
        Assert.All(baseChest.ItemCounts, count => Assert.Equal(count.Value, chest.ItemCounts[count.Key]));
        Assert.Equal(["77103bc4-d7ba-4d1b-8e5e-16e6f61ef2f1", "b0633e20-bc3c-4b5f-a0e4-b5b3b20eb38e", "bbc49cb2-7fc3-4a28-896c-53738333e9be", "cc576bfd-8ad5-4ae2-a05b-75e9a1805593"], boostDrops);
    }

    [Fact]
    public void AdventureChestsGiveAtMostOneBoost()
    {
        AdventureLoot loot = Load().AdventureLoot;

        Assert.Empty(loot.Errors);
        foreach (string rarity in new[] { "common", "uncommon", "rare", "epic" })
        {
            AdventureLoot.Item[] boosts = [.. loot.GetTable(rarity)!.Items.Where(item => Boosts.ContainsKey(item.Id))];
            Assert.NotEmpty(boosts);
            Assert.All(boosts, item => Assert.Equal("workshop_boost", item.Group));
            Assert.All(boosts, item => Assert.Equal(Boosts[item.Id].Name, item.Name));
        }
    }
}
