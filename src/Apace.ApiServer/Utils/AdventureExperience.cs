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

    public static async Task<int> AwardAsync(EarthDB earthDB, StaticData.StaticData staticData, string playerId, string itemId, int count, long currentTime)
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
            if (experiencePoints <= 0)
            {
                return 0;
            }

            await new Rewards().AddExperiencePoints(experiencePoints).ToRedeemQuery(playerId, currentTime, staticData).ExecuteAsync(earthDB);
            Log.Information("Awarded {ExperiencePoints} XP to {PlayerId} for {Count}x {ItemName} collected in an adventure", experiencePoints, playerId, count, item.Name);
            return experiencePoints;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Could not award adventure experience to {PlayerId} for item {ItemId}", playerId, itemId);
            return 0;
        }
    }
}
