using Apace.DB.Models.Player;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class AdventureCrystals
{
    public const int SlotCap = 3;

    public static bool IsCrystal(Catalog.ItemsCatalogR.Item? item)
        => item is not null && item.Type == Catalog.ItemsCatalogR.Item.TypeE.ADVENTURE_SCROLL;

    public static int Room(int owned, int pending = 0)
        => Math.Max(0, SlotCap - owned - pending);

    public static int Room(Inventory inventory, string itemId, int pending = 0)
        => Room(inventory.GetItemCount(itemId), pending);

    public static int AddWithinRoom(Inventory inventory, string itemId, int count, Catalog.ItemsCatalogR catalog)
    {
        int added = IsCrystal(catalog.GetItem(itemId)) ? Math.Min(count, Room(inventory, itemId)) : count;
        if (added > 0)
        {
            inventory.AddItems(itemId, added);
        }

        return added;
    }
}
