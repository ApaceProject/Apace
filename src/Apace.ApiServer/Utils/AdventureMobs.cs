namespace Apace.ApiServer.Utils;

public static class AdventureMobs
{
    public const string KillStatPrefix = "kill_";
    public const int MaxKillsPerReport = 100;

    public static readonly IReadOnlyDictionary<string, int> SpawnEggAuxByEntity = new Dictionary<string, int>
    {
        ["minecraft:chicken"] = 10,
        ["minecraft:cow"] = 11,
        ["minecraft:pig"] = 12,
        ["minecraft:sheep"] = 13,
        ["minecraft:ocelot"] = 22,
        ["minecraft:polar_bear"] = 28,
        ["minecraft:parrot"] = 30,
        ["minecraft:zombie"] = 32,
        ["minecraft:creeper"] = 33,
        ["minecraft:skeleton"] = 34,
        ["minecraft:spider"] = 35,
        ["minecraft:slime"] = 37,
        ["minecraft:witch"] = 45,
        ["minecraft:rabbit"] = 18,
        ["minecraft:salmon"] = 109,
        ["minecraft:tropical_fish"] = 111,
        ["genoa:albino_cow"] = 5014,
        ["genoa:amber_chicken"] = 5028,
        ["genoa:ashen_cow"] = 5015,
        ["genoa:bold_striped_rabbit"] = 5051,
        ["genoa:bronzed_chicken"] = 5029,
        ["genoa:cookie_cow"] = 5017,
        ["genoa:cream_cow"] = 5016,
        ["genoa:dairy_cow"] = 5018,
        ["genoa:flecked_sheep"] = 5041,
        ["genoa:freckled_rabbit"] = 5046,
        ["genoa:gold_crested_chicken"] = 5030,
        ["genoa:harelequin_rabbit"] = 5050,
        ["genoa:inky_sheep"] = 5042,
        ["genoa:long_nosed_sheep"] = 5045,
        ["genoa:midnight_chicken"] = 5031,
        ["genoa:mottled_pig"] = 5021,
        ["genoa:muddy_foot_rabbit"] = 5047,
        ["genoa:pale_pig"] = 5022,
        ["genoa:patched_sheep"] = 5043,
        ["genoa:piebald_pig"] = 5023,
        ["genoa:pink_footed_pig"] = 5024,
        ["genoa:pinto_cow"] = 5019,
        ["genoa:rainbow_sheep"] = 5027,
        ["genoa:rocky_sheep"] = 5040,
        ["genoa:skewbald_chicken"] = 5032,
        ["genoa:sooty_pig"] = 5025,
        ["genoa:spotted_pig"] = 5026,
        ["genoa:stormy_chicken"] = 5033,
        ["genoa:sunset_cow"] = 5020,
        ["genoa:tropical_slime"] = 5013,
        ["genoa:umbra_cow"] = 5034,
        ["genoa:vested_rabbit"] = 5049,
        ["genoa:wooly_cow"] = 5005,
    };

    private static readonly IReadOnlyDictionary<string, string> EntityByStat = SpawnEggAuxByEntity.Keys.ToDictionary(StatName);

    public static string StatName(string entityId)
    {
        int separator = entityId.IndexOf(':');
        string path = entityId[(separator + 1)..];
        return entityId[..separator] is "minecraft" ? KillStatPrefix + path : KillStatPrefix + entityId[..separator] + "_" + path;
    }

    public static bool IsKillStat(string stat)
        => EntityByStat.ContainsKey(stat);

    public static bool TryGetSpawnEggAux(string stat, out int aux)
    {
        aux = 0;
        return EntityByStat.TryGetValue(stat, out string? entityId) && SpawnEggAuxByEntity.TryGetValue(entityId, out aux);
    }
}
