using Serilog;
using Apace.DB;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class AdventureChestRewards
{
    private static readonly HashSet<string> raritiesWithoutLoot = [];
    private static readonly Lock raritiesWithoutLootLock = new();

    public static Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> RollAndShareAsync(IReadOnlyList<string> playerIds, string instanceId, string rarity, long currentTime)
        => RollAndShareAsync(
            Program.DB,
            Program.staticData,
            Random.Shared,
            playerIds,
            instanceId,
            rarity,
            currentTime);

    internal static async Task<bool> GiveAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, string playerId, string instanceId, string rarity, long currentTime)
        => await RollAndGiveAsync(earthDB, staticData, random, playerId, instanceId, rarity, currentTime) is not null;

    internal static async Task<IReadOnlyDictionary<string, int>?> RollAndGiveAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, string playerId, string instanceId, string rarity, long currentTime)
        => (await RollAndShareAsync(earthDB, staticData, random, [playerId], instanceId, rarity, currentTime)).GetValueOrDefault(playerId);

    internal static async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> RollAndShareAsync(EarthDB earthDB, StaticData.StaticData staticData, Random random, IReadOnlyList<string> playerIds, string instanceId, string rarity, long currentTime)
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> given = new(StringComparer.OrdinalIgnoreCase);
        string[] recipients = [.. playerIds.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (recipients.Length == 0)
        {
            return given;
        }

        Dictionary<string, int>? items = Roll(staticData, random, recipients, instanceId, rarity);
        if (items is null)
        {
            return given;
        }

        foreach (string playerId in recipients)
        {
            IReadOnlyDictionary<string, int>? granted = await GiveRolledAsync(earthDB, playerId, instanceId, items);
            if (granted is not null)
            {
                given[playerId] = granted;
            }
        }

        return given;
    }

    private static Dictionary<string, int>? Roll(StaticData.StaticData staticData, Random random, string[] playerIds, string instanceId, string rarity)
    {
        try
        {
            AdventureLoot.Table? table = staticData.AdventureLoot.GetTable(rarity);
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

    private static async Task<IReadOnlyDictionary<string, int>?> GiveRolledAsync(EarthDB earthDB, string playerId, string instanceId, IReadOnlyDictionary<string, int> items)
    {
        try
        {
            EarthDB.Results results = await TokenUtils.AddOrUpdateAdventureRewardToken(playerId, instanceId, items).ExecuteAsync(earthDB);
            Log.Information("Adventure reward token {TokenId} for instance {InstanceId} issued to {PlayerId}", results.GetExtra("tokenId"), instanceId, playerId);

            return items;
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
