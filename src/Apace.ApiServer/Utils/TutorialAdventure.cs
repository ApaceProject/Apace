using Serilog;
using Apace.Common.Utils;
using Apace.DB.Models.Common;
using Apace.DB.Models.Player;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class TutorialAdventure
{
    public static bool IsTutorialTemplate(StaticData.StaticData staticData, string? templateId)
        => templateId is not null && staticData.AdventuresConfig.GetBuildplateFolder(templateId) == AdventureChestRewards.TutorialFolder;

    public static IReadOnlyDictionary<string, int> StarterKit(StaticData.StaticData staticData)
        => staticData.OobeTokens.Tokens.FirstOrDefault(entry => entry.ClientType == ClientTokenTypes.OobeTappableReward)?.Items ?? [];

    public static Hotbar FillWithStarterKit(Inventory inventory, IReadOnlyDictionary<string, int> kit, Func<string, bool?> isStackable)
    {
        var hotbar = new Hotbar();
        int slot = 0;
        foreach ((string itemId, int count) in kit)
        {
            bool? stackable = isStackable(itemId);
            if (stackable is null || count <= 0 || slot >= hotbar.Items.Length)
            {
                continue;
            }

            if (stackable.Value)
            {
                int missing = count - inventory.GetItemCount(itemId);
                if (missing > 0)
                {
                    inventory.AddItems(itemId, missing);
                }

                hotbar.Items[slot++] = new Hotbar.Item(itemId, count, null);
                continue;
            }

            List<NonStackableItemInstance> instances = [.. inventory.GetItemInstances(itemId).OrderBy(instance => instance.Wear)];
            while (instances.Count < count)
            {
                var fresh = new NonStackableItemInstance(U.RandomUuid().ToString(), 0);
                inventory.AddItems(itemId, [fresh]);
                instances.Add(fresh);
            }

            foreach (NonStackableItemInstance instance in instances.Take(count))
            {
                if (slot < hotbar.Items.Length)
                {
                    hotbar.Items[slot++] = new Hotbar.Item(itemId, 1, instance.InstanceId);
                }
            }
        }

        return hotbar;
    }

    public static bool RestartsAfterDeath(StaticData.StaticData staticData, BuildplateInstancesManager.InstanceInfo instanceInfo)
        => instanceInfo.Type is BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE &&
            instanceInfo.EncounterId is not null &&
            IsTutorialTemplate(staticData, instanceInfo.BuildplateId);

    public static void RestartAfterDeath(StaticData.StaticData staticData, BuildplateInstancesManager.InstanceInfo instanceInfo, Func<IEnumerable<string>, Task> stopAdventureInstances)
    {
        if (!RestartsAfterDeath(staticData, instanceInfo))
        {
            return;
        }

        string adventureId = instanceInfo.EncounterId!;
        Log.Information("Player {PlayerId} died in tutorial instance {InstanceId}; it is stopped so the tutorial starts in a fresh world", instanceInfo.PlayerId, instanceInfo.InstanceId);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                await stopAdventureInstances([adventureId]);
            }
            catch (Exception exception)
            {
                Log.Warning(exception, "Could not stop tutorial instance {InstanceId} after a death", instanceInfo.InstanceId);
            }
        });
    }

    public static bool EndAfterChest(TappablesManager tappablesManager, StaticData.StaticData staticData, BuildplateInstancesManager.InstanceInfo instanceInfo)
    {
        if (instanceInfo.Type is not BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE ||
            instanceInfo.PlayerId is null ||
            instanceInfo.EncounterId is null ||
            !IsTutorialTemplate(staticData, instanceInfo.BuildplateId))
        {
            return false;
        }

        if (!tappablesManager.EndPlayerAdventure(instanceInfo.PlayerId, instanceInfo.EncounterId))
        {
            return false;
        }

        Log.Information("Tutorial adventure {AdventureId} of {PlayerId} ended with its chest in instance {InstanceId}", instanceInfo.EncounterId, instanceInfo.PlayerId, instanceInfo.InstanceId);
        return true;
    }
}
