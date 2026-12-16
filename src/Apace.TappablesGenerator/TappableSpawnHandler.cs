// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.StaticData;

namespace Apace.TappablesGenerator;

/// <summary>
/// Builds the tappable the panel's "spawn next to the player" trigger asks
/// for: the pool entry looked up by icon, placed at the exact coordinates
/// for the asked minutes, with a rolled drop set - the same rolling the
/// generator's own tile spawns use, so a triggered tappable behaves
/// exactly like one the map grew by itself.
/// </summary>
public static class TappableSpawnHandler
{
    /// <summary>
    /// Builds the triggered tappable, or null when the icon names no pool
    /// entry (the pool may have changed since the panel read it) or the
    /// entry carries no drop table.
    /// </summary>
    public static Tappable? Build(StaticData.StaticData staticData, TappableSpawnRequest request, long now, Random random)
    {
        TappablesConfig.TappableConfig? entry = staticData.TappablesConfig.Tappables
            .FirstOrDefault(config => config.Icon == request.Icon);
        if (entry is null || entry.DropSets.Length == 0)
        {
            return null;
        }

        // the drop-set roll mirrors the generator's own: weighted by the
        // sets' chances, then each item's count rolled between its min and max
        int dropSetIndex = random.Next(0, entry.DropSets.Select(dropSet => dropSet.Chance).Sum());
        TappablesConfig.TappableConfig.DropSetR? dropSet = null;
        foreach (TappablesConfig.TappableConfig.DropSetR candidate in entry.DropSets)
        {
            dropSet = candidate;
            dropSetIndex -= candidate.Chance;
            if (dropSetIndex <= 0)
            {
                break;
            }
        }

        if (dropSet is null)
        {
            return null;
        }

        LinkedList<Tappable.Item> items = new();
        foreach (string itemId in dropSet.Items)
        {
            TappablesConfig.TappableConfig.ItemCount itemCount = entry.ItemCounts[itemId];
            items.AddLast(new Tappable.Item(itemId, random.Next(itemCount.Min, itemCount.Max + 1)));
        }

        Tappable.RarityE rarity = Enum.Parse<Tappable.RarityE>(
            items.Select(item => staticData.Catalog.ItemsCatalog.GetItem(item.Id)!.Rarity).Max().ToString());

        return new Tappable(
            U.RandomUuid().ToString(),
            (float)request.Lat,
            (float)request.Lon,
            now,
            request.Minutes * 60_000L,
            entry.Icon,
            rarity,
            [.. items]);
    }
}
