using Apace.ApiServer.Services;
using Apace.Buildplate.Model;
using Apace.StaticData;

namespace Apace.Tests;

// The shop offer's recommended-items mapping: bare Minecraft item ids from a
// .buildplate's metadata become the catalog item references the game's plate
// details show — the minecraft: namespace is optional, matching is by item
// name (case-insensitive), and an unknown id is skipped, never fatal.
public sealed class RecommendedItemReferencesTests
{
    private static Catalog.ItemsCatalogR.Item CatalogItem(string id, string name)
        => new(
            id,
            name,
            0,
            true,
            Catalog.ItemsCatalogR.Item.TypeE.BLOCK,
            Catalog.ItemsCatalogR.Item.CategoryE.CONSTRUCTION,
            Catalog.ItemsCatalogR.Item.RarityE.COMMON,
            Catalog.ItemsCatalogR.Item.UseTypeE.NONE,
            Catalog.ItemsCatalogR.Item.UseTypeE.NONE,
            null, null, null, null, null, null, null, null,
            new Catalog.ItemsCatalogR.Item.ExperienceR(0, 0, 0, 0));

    private static readonly Guid StoneId = Guid.Parse("393d90c3-4968-72ab-22c9-dff5d0ec3861");
    private static readonly Guid TorchId = Guid.Parse("b1cbd470-8f64-4c72-b346-4b6e2f0d0d6c");

    [Fact]
    public void MapsNamesToCatalogReferencesWithOptionalNamespace()
    {
        Catalog.ItemsCatalogR.Item[] catalog =
        [
            CatalogItem(StoneId.ToString(), "stone"),
            CatalogItem(TorchId.ToString(), "torch"),
        ];

        var references = RecommendedItemReferences.Map(
            catalog, [new RecommendedItemR("Stone", 3), new RecommendedItemR("minecraft:torch", 8)]);

        Assert.Equal(
        [
            new Playfab.Item.ItemReference(StoneId, 3),
            new Playfab.Item.ItemReference(TorchId, 8),
        ], references);
    }

    [Fact]
    public void UnknownItemsAreSkippedNotFatal()
    {
        Catalog.ItemsCatalogR.Item[] catalog = [CatalogItem(StoneId.ToString(), "stone")];

        var references = RecommendedItemReferences.Map(
            catalog, [new RecommendedItemR("stone", 2), new RecommendedItemR("not_in_any_catalog", 1)]);

        Assert.Equal([new Playfab.Item.ItemReference(StoneId, 2)], references);
    }

    [Fact]
    public void NullOrEmptyRecommendedIsEmpty()
    {
        Catalog.ItemsCatalogR.Item[] catalog = [CatalogItem(StoneId.ToString(), "stone")];

        Assert.Empty(RecommendedItemReferences.Map(catalog, null));
        Assert.Empty(RecommendedItemReferences.Map(catalog, []));
    }
}
