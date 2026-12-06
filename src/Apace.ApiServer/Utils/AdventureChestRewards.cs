using Serilog;
using Apace.DB;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class AdventureChestRewards
{
    private static readonly HashSet<string> raritiesWithoutLoot = [];
    private static readonly Lock raritiesWithoutLootLock = new();

    public const string TutorialFolder = "tutorial";

    internal static string LootTableOf(StaticData.StaticData staticData, string? templateId, string rarity)
        => templateId is not null && staticData.AdventuresConfig.GetBuildplateFolder(templateId) == TutorialFolder && staticData.AdventureLoot.GetTable(TutorialFolder) is not null
            ? TutorialFolder
            : rarity;

    internal static Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> RollAndShareAsync(IReadOnlyList<string> playerIds, string instanceId, string rarity, long currentTime, string? templateId, AdventureBackpacks backpacks)
        => RollAndShareAsync(
            Program.DB,
            Program.staticData,
            Random.Shared,
            playerIds,
            instanceId,
            rarity,
            currentTime,
            templateId,
            backpacks);

    internal static async Task<bool> GiveAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, string playerId, string instanceId, string rarity, long currentTime, string? templateId = null)
        => await RollAndGiveAsync(earthDB, staticData, random, playerId, instanceId, rarity, currentTime, templateId) is not null;

    internal static async Task<IReadOnlyDictionary<string, int>?> RollAndGiveAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, string playerId, string instanceId, string rarity, long currentTime, string? templateId = null)
        => (await RollAndShareAsync(earthDB, staticData, random, [playerId], instanceId, rarity, currentTime, templateId)).GetValueOrDefault(playerId);

    internal static async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> RollAndShareAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, IReadOnlyList<string> playerIds, string instanceId, string rarity, long currentTime, string? templateId = null, AdventureBackpacks? backpacks = null)
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> given = new(StringComparer.OrdinalIgnoreCase);
        string[] recipients = [.. playerIds.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (recipients.Length == 0)
        {
            return given;
        }

        Dictionary<string, int>? items = Roll(staticData, random, recipients, instanceId, rarity, templateId);
        if (items is null)
        {
            return given;
        }

        foreach (string playerId in recipients)
        {
            IReadOnlyDictionary<string, int>? granted = await GiveRolledAsync(earthDB, staticData, playerId, instanceId, rarity, items, currentTime, backpacks);
            if (granted is not null)
            {
                given[playerId] = granted;
            }
        }

        return given;
    }

    private static Dictionary<string, int>? Roll(StaticData.StaticData staticData, Random random, string[] playerIds, string instanceId, string rarity, string? templateId)
    {
        try
        {
            AdventureLoot.Table? table = staticData.AdventureLoot.GetTable(LootTableOf(staticData, templateId, rarity));
            if (table is null)
            {
                bool firstTime;
                lock (raritiesWithoutLootLock)
                {
                    firstTime = raritiesWithoutLoot.Add(rarity.Trim().ToLowerInvariant());
                }

                if (firstTime)
                {
                    Log.Warning("No adventure loot for rarity {Rarity}, adventure chests of that rarity give nothing", rarity);
                }

                return null;
            }

            Catalog.ItemsCatalogR itemsCatalog = staticData.Catalog.ItemsCatalog;
            Dictionary<string, int> items = [];
            foreach (AdventureLoot.Drop drop in table.RollDrops(random))
            {
                // granting an item that is not in the catalog fails, so it is left out here rather than at redemption
                if (itemsCatalog.GetItem(drop.Item.Id) is null)
                {
                    Log.Warning("Adventure loot item {ItemId} ({Name}) is not in the item catalog", drop.Item.Id, drop.Item.Name);
                    continue;
                }

                items[drop.Item.Id] = items.GetValueOrDefault(drop.Item.Id) + drop.Count;
            }

            if (items.Count == 0)
            {
                Log.Warning("Adventure chest ({Rarity}) for {PlayerIds} in instance {InstanceId} gave nothing", rarity, playerIds, instanceId);
                return null;
            }

            string description = string.Join(", ", items.Select(item => $"{item.Value}x {Describe(itemsCatalog.GetItem(item.Key)!)}"));
            Log.Information("Adventure chest ({Rarity}) for {PlayerIds} in instance {InstanceId}: {Items}", rarity, playerIds, instanceId, description);

            return items;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Could not roll adventure chest loot for {PlayerIds} in instance {InstanceId}", playerIds, instanceId);
            return null;
        }
    }

    private static async Task<IReadOnlyDictionary<string, int>?> GiveRolledAsync(EarthDB earthDB, StaticData.StaticData staticData, string playerId, string instanceId, string rarity, IReadOnlyDictionary<string, int> items, long currentTime, AdventureBackpacks? backpacks)
    {
        try
        {
            bool deliver = !AdventureDeathLoss.IsDead(instanceId, playerId) && backpacks?.FindOpenPlayerId(instanceId, playerId) is not null;
            EarthDB.Results results = await TokenUtils.AddOrUpdateAdventureRewardToken(playerId, instanceId, items, staticData, deliver, currentTime).ExecuteAsync(earthDB);
            var granted = (Dictionary<string, int>)results.GetExtra("items");
            if (granted.Count == 0)
            {
                Log.Debug("Adventure chest ({Rarity}) for {PlayerId} in instance {InstanceId} held only crystals that do not fit, no reward issued", rarity, playerId, instanceId);
            }
            else if (deliver)
            {
                Log.Information("Adventure chest loot for instance {InstanceId} granted to {PlayerId}, token {TokenId} puts it in the backpack on redeem", instanceId, playerId, results.GetExtra("tokenId"));
            }
            else
            {
                Log.Information("Adventure reward token {TokenId} for instance {InstanceId} issued to {PlayerId}", results.GetExtra("tokenId"), instanceId, playerId);
            }

            return granted;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Could not give adventure chest loot to {PlayerId} for instance {InstanceId}", playerId, instanceId);
            return null;
        }
    }

    private static string Describe(Catalog.ItemsCatalogR.Item item)
        => item.Aux != 0 ? $"{item.Name}:{item.Aux}" : item.Name;
}
