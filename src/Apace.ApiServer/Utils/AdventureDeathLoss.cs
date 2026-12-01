using Apace.DB.Models.Common;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

public static class AdventureDeathLoss
{
    public static Inventory Apply(Inventory inventory, Hotbar hotbar, Inventory backpack, bool keepHotbar, bool keepBackpack)
    {
        Dictionary<string, int> hotbarCounts = [];
        Dictionary<string, HashSet<string>> hotbarInstances = [];
        foreach (Hotbar.Item? item in hotbar.Items)
        {
            if (item is null || item.Count <= 0)
            {
                continue;
            }

            if (item.InstanceId is not null)
            {
                if (!hotbarInstances.TryGetValue(item.Uuid, out HashSet<string>? instances))
                {
                    instances = [];
                    hotbarInstances[item.Uuid] = instances;
                }

                instances.Add(item.InstanceId);
            }
            else
            {
                hotbarCounts[item.Uuid] = hotbarCounts.GetValueOrDefault(item.Uuid) + item.Count;
            }
        }

        var lost = new Inventory();
        foreach (Inventory.StackableItem item in backpack.StackableItems)
        {
            int count = item.Count ?? 0;
            if (count <= 0)
            {
                continue;
            }

            int onHotbar = Math.Min(count, hotbarCounts.GetValueOrDefault(item.Id));
            int lose = (keepHotbar ? 0 : onHotbar) + (keepBackpack ? 0 : count - onHotbar);
            lose = Math.Min(lose, inventory.GetItemCount(item.Id));
            if (lose > 0 && inventory.TakeItems(item.Id, lose))
            {
                lost.AddItems(item.Id, lose);
            }
        }

        foreach (Inventory.NonStackableItem item in backpack.NonStackableItems)
        {
            foreach (NonStackableItemInstance instance in item.Instances)
            {
                bool onHotbar = hotbarInstances.TryGetValue(item.Id, out HashSet<string>? instances) && instances.Contains(instance.InstanceId);
                if (onHotbar ? keepHotbar : keepBackpack)
                {
                    continue;
                }

                NonStackableItemInstance[]? taken = inventory.TakeItems(item.Id, [instance.InstanceId]);
                if (taken is not null)
                {
                    lost.AddItems(item.Id, taken);
                }
            }
        }

        if (keepHotbar)
        {
            hotbar.LimitToInventory(inventory);
        }
        else
        {
            Array.Clear(hotbar.Items);
        }

        return lost;
    }
}
