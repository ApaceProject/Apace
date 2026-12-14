using Apace.StaticData;

namespace Apace.Tests;

public sealed class ShopStockTests
{
    private static readonly Guid WithWorld = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid WithoutWorld = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private static Playfab.Item Item(Playfab.Item.ItemData data)
        => new(true, data, "Item", "Item", null, DateTime.UnixEpoch, DateTime.UnixEpoch, DateTime.UnixEpoch, Guid.NewGuid(), null, "", "", [], new Dictionary<string, Playfab.Item.KeywordValues>(), [], [], new Dictionary<string, string>(), new Dictionary<string, string>());

    private static Playfab.Item Buildplate(Guid id)
        => Item(new Playfab.Item.BuildplateData(id, 10, Playfab.Item.BuidplateSize.Medium, 0, Playfab.Item.Rarity.Common, "1.0.0"));

    [Fact]
    public void BuildplateWithAWorldZipIsStocked()
    {
        using var data = new TempStaticData();
        data.Write($"buildplates/shop/{WithWorld}.zip", "");

        Assert.True(data.Load().IsStocked(Buildplate(WithWorld)));
    }

    [Fact]
    public void BuildplateWithoutAWorldZipIsNotStocked()
    {
        using var data = new TempStaticData();
        data.Write($"buildplates/shop/{WithWorld}.zip", "");

        Assert.False(data.Load().IsStocked(Buildplate(WithoutWorld)));
    }

    [Fact]
    public void BuildplateIsNotStockedWhenTheShopFolderIsEmpty()
    {
        using var data = new TempStaticData();

        Assert.False(data.Load().IsStocked(Buildplate(WithWorld)));
    }

    [Fact]
    public void ZipNameMatchIgnoresCase()
    {
        using var data = new TempStaticData();
        data.Write($"buildplates/shop/{WithWorld.ToString().ToUpperInvariant()}.zip", "");

        Assert.True(data.Load().IsStocked(Buildplate(WithWorld)));
    }

    [Fact]
    public void AdventureWorldDoesNotCountAsAShopWorld()
    {
        using var data = new TempStaticData();
        data.Write($"buildplates/adventures/{WithWorld}.zip", "");

        Assert.False(data.Load().IsStocked(Buildplate(WithWorld)));
    }

    [Fact]
    public void ItemsThatAreNotBuildplatesAreAlwaysStocked()
    {
        using var data = new TempStaticData();

        Assert.True(data.Load().IsStocked(Item(new Playfab.Item.InventoryItemData(Guid.NewGuid(), 5, 1, Playfab.Item.Rarity.Common, "1.0.0"))));
    }

    [Fact]
    public void ProductIdsDropUnstockedBuildplatesAndKeepTheRest()
    {
        using var data = new TempStaticData();
        data.Write($"buildplates/shop/{WithWorld}.zip", "");
        data.Write("playfab/shop_tabs/.keep", "");
        data.Write("playfab/shop_not_search_query_tags.txt", "");
        Guid other = Guid.NewGuid();
        Guid unknown = Guid.NewGuid();
        WritePlayfabItem(data, Buildplate(WithWorld) with { Id = WithWorld });
        WritePlayfabItem(data, Buildplate(WithoutWorld) with { Id = WithoutWorld });
        WritePlayfabItem(data, Item(new Playfab.Item.InventoryItemData(other, 5, 1, Playfab.Item.Rarity.Common, "1.0.0")) with { Id = other });

        string[] result = [.. data.Load().StockedProductIds([WithWorld.ToString(), WithoutWorld.ToString(), other.ToString(), unknown.ToString(), "not-a-guid"])];

        Assert.Equal([WithWorld.ToString(), other.ToString(), unknown.ToString(), "not-a-guid"], result);
    }

    private static void WritePlayfabItem(TempStaticData data, Playfab.Item item)
        => data.Write($"playfab/items/{item.Id}.json", System.Text.Json.JsonSerializer.Serialize(item));
}
