using Serilog;
using Apace.Buildplate.Model;
using Apace.StaticData;

namespace Apace.ApiServer.Services;

// Recommended items → catalog item references: the .buildplate carries bare
// Minecraft item ids (an optional minecraft: namespace), and the game's plate
// details show the referenced catalog items. An id the catalog does not know
// is skipped with a warning — one unknown item must never break the whole
// shop offer. Standalone (no controller state) so it stays unit-testable.
internal static class RecommendedItemReferences
{
    public static IReadOnlyList<Playfab.Item.ItemReference> Map(
        IEnumerable<StaticData.Catalog.ItemsCatalogR.Item> catalogItems,
        IReadOnlyList<RecommendedItemR>? recommended)
    {
        if (recommended is null || recommended.Count == 0)
        {
            return [];
        }

        List<Playfab.Item.ItemReference> references = [];
        foreach (RecommendedItemR item in recommended)
        {
            string name = item.Id.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase)
                ? item.Id["minecraft:".Length..]
                : item.Id;
            StaticData.Catalog.ItemsCatalogR.Item? match = catalogItems.FirstOrDefault(
                catalogItem => string.Equals(catalogItem.Name, name, StringComparison.OrdinalIgnoreCase));
            if (match is null || !Guid.TryParse(match.Id, out Guid id))
            {
                Log.Warning("Recommended item {ItemId} is not in the item catalog; left out of the shop offer", item.Id);
                continue;
            }

            references.Add(new Playfab.Item.ItemReference(id, Math.Max(1, item.Count)));
        }

        return references;
    }
}
