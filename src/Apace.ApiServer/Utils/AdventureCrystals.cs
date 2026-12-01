using Apace.DB.Models.Player;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class AdventureCrystals
{
    public const int SlotCap = 3;

    public static bool Enabled { get; set; }

    public static bool IsCrystal(Catalog.ItemsCatalogR.Item? item)
        => item is not null && item.Type == Catalog.ItemsCatalogR.Item.TypeE.ADVENTURE_SCROLL;

    public static int Room(int owned, int pending = 0)
        => Enabled ? Math.Max(0, SlotCap - owned - pending) : int.MaxValue;

    public static int Room(Inventory inventory, string itemId, int pending = 0)
        => Room(inventory.GetItemCount(itemId), pending);

    public static bool Trim(Inventory inventory, Catalog.ItemsCatalogR catalog)
    {
        if (!Enabled)
        {
            return false;
        }

        bool trimmed = false;
        foreach (Inventory.StackableItem item in inventory.StackableItems.ToArray())
        {
            int excess = (item.Count ?? 0) - SlotCap;
            if (excess > 0 && IsCrystal(catalog.GetItem(item.Id)))
            {
                inventory.TakeItems(item.Id, excess);
                trimmed = true;
            }
        }

        return trimmed;
    }

    public static int AddAndTrim(Inventory inventory, string itemId, int count, Catalog.ItemsCatalogR catalog)
    {
        int before = inventory.GetItemCount(itemId);
        inventory.AddItems(itemId, count);
        Trim(inventory, catalog);
        return Math.Max(0, inventory.GetItemCount(itemId) - before);
    }
}
