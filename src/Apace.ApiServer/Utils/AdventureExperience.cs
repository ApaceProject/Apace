using Apace.Buildplate.Connector.Model;
using Apace.DB;
using Apace.DB.Models.Player;
using Apace.StaticData;
using Serilog;
using CICIBIEType = Apace.StaticData.Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE;

namespace Apace.ApiServer.Utils;

public static class AdventureExperience
{
    public static bool AppliesTo(BuildplateInstancesManager.InstanceType type)
        => type is BuildplateInstancesManager.InstanceType.ENCOUNTER or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE;

    public static async Task<int> AwardCollectedAsync(EarthDB earthDB, StaticData.StaticData staticData, BuildplateInstancesManager.InstanceType? type, string playerId, string itemId, int newlyCollected, long currentTime)
    {
        if (type is null || !AppliesTo(type.Value) || newlyCollected <= 0)
        {
            return 0;
        }

        return await AwardAsync(earthDB, staticData, playerId, itemId, newlyCollected, currentTime);
    }

    public static async Task<int> AwardKillsAsync(EarthDB earthDB, StaticData.StaticData staticData, BuildplateInstancesManager.InstanceType? type, string playerId, string stat, int kills, long currentTime, Func<int, int>? limit = null)
    {
        if (type is null || !AppliesTo(type.Value) || kills <= 0 || !AdventureMobs.TryGetSpawnEggAux(stat, out int aux))
        {
            return 0;
        }

        Catalog.ItemsCatalogR.Item? spawnEgg = staticData.Catalog.ItemsCatalog.Items.FirstOrDefault(item => item.Type is Catalog.ItemsCatalogR.Item.TypeE.MOB && item.Name == "spawn_egg" && item.Aux == aux);
        return spawnEgg is null ? 0 : await AwardAsync(earthDB, staticData, playerId, spawnEgg.Id, Math.Min(kills, AdventureMobs.MaxKillsPerReport), currentTime, "killed", limit);
    }

    internal static async Task<IReadOnlyList<AdventureExperienceMessage>> AwardSharedKillsAsync(EarthDB earthDB, StaticData.StaticData staticData, AdventureExperienceTotals totals, BuildplateInstancesManager.InstanceType? type, string instanceId, IReadOnlyList<string> playerIds, string stat, int kills, long currentTime)
    {
        List<AdventureExperienceMessage> messages = [];
        foreach (string playerId in playerIds)
        {
            int reserved = 0;
            int points = 0;
            try
            {
                points = await AwardKillsAsync(earthDB, staticData, type, playerId, stat, kills, currentTime, requested => reserved = totals.ReserveKillExperience(instanceId, playerId, requested));
            }
            finally
            {
                AdventureExperienceMessage? message = totals.SettleKillExperience(instanceId, playerId, reserved, points);
                if (message is not null)
                {
                    messages.Add(message);
                }
            }
        }

        return messages;
    }

    public static int Calculate(Catalog.ItemsCatalogR.Item item, int count, Boosts boosts, long currentTime, Catalog.ItemsCatalogR itemsCatalog)
    {
        int perItem = item.Experience.Encounter;
        if (perItem <= 0 || count <= 0)
        {
            return 0;
        }

        int multiplier = 0;
        foreach (var effect in BoostUtils.GetActiveEffects(boosts, currentTime, itemsCatalog))
        {
            if (effect.Type is not CICIBIEType.ADVENTURE_XP)
            {
                continue;
            }

            if (effect.ApplicableItemIds is null || effect.ApplicableItemIds.Length == 0 || effect.ApplicableItemIds.Contains(item.Id))
            {
                multiplier += effect.Value;
            }
        }

        if (multiplier > 0)
        {
            perItem = perItem * (multiplier + 100) / 100;
        }

        return perItem * count;
    }

    public static async Task<int> AwardAsync(EarthDB earthDB, StaticData.StaticData staticData, string playerId, string itemId, int count, long currentTime, string action = "collected", Func<int, int>? limit = null)
    {
        try
        {
            Catalog.ItemsCatalogR.Item? item = staticData.Catalog.ItemsCatalog.GetItem(itemId);
            if (item is null || item.Experience.Encounter <= 0 || count <= 0)
            {
                return 0;
            }

            EarthDB.Results results = await new EarthDB.Query(false)
                .Get("boosts", playerId, typeof(Boosts))
                .ExecuteAsync(earthDB);
            int experiencePoints = Calculate(item, count, results.Get<Boosts>("boosts"), currentTime, staticData.Catalog.ItemsCatalog);
            experiencePoints = limit?.Invoke(experiencePoints) ?? experiencePoints;
            if (experiencePoints <= 0)
            {
                return 0;
            }

            await new Rewards().AddExperiencePoints(experiencePoints).ToRedeemQuery(playerId, currentTime, staticData).ExecuteAsync(earthDB);
            Log.Information("Awarded {ExperiencePoints} XP to {PlayerId} for {Count}x {ItemName} {Action} in an adventure", experiencePoints, playerId, count, item.Name, action);
            return experiencePoints;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Could not award adventure experience to {PlayerId} for item {ItemId}", playerId, itemId);
            return 0;
        }
    }
}
