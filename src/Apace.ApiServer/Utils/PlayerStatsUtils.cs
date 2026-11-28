using Serilog;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

public static class PlayerStatsUtils
{
    public static EarthDB.Query AddQuery(string playerId, Action<PlayerStats> change)
    {
        var getQuery = new EarthDB.Query(true);
        getQuery.Get("playerStats", playerId, typeof(PlayerStats));
        getQuery.Then(results =>
        {
            PlayerStats stats = results.Get<PlayerStats>("playerStats");
            change(stats);
            return new EarthDB.Query(true).Update("playerStats", playerId, stats);
        });
        return getQuery;
    }

    public static async Task AddAsync(string playerId, Action<PlayerStats> change, EarthDB earthDB)
    {
        try
        {
            await AddQuery(playerId, change).ExecuteAsync(earthDB);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, $"Could not update statistics of player {playerId}");
        }
    }

    public static EarthDB.Query SeedQuery(string playerId)
    {
        var query = new EarthDB.Query(true);
        query.Get("activityLog", playerId, typeof(ActivityLog));
        query.Get("playerStats", playerId, typeof(PlayerStats));
        query.Then(results =>
        {
            PlayerStats stats = results.Get<PlayerStats>("playerStats");
            if (stats.LogSeeded)
            {
                return new EarthDB.Query(true);
            }

            SeedFromActivityLog(stats, results.Get<ActivityLog>("activityLog"));
            return new EarthDB.Query(true).Update("playerStats", playerId, stats);
        });
        return query;
    }

    public static void SeedFromActivityLog(PlayerStats stats, ActivityLog activityLog)
    {
        if (stats.LogSeeded)
        {
            return;
        }

        int crafted = 0;
        int smelted = 0;
        foreach (ActivityLog.Entry entry in activityLog.Entries)
        {
            switch (entry)
            {
                case ActivityLog.CraftingCompletedEntry crafting:
                    crafted += CountRewardItems(crafting.Rewards);
                    break;
                case ActivityLog.SmeltingCompletedEntry smelting:
                    smelted += CountRewardItems(smelting.Rewards);
                    break;
            }
        }

        stats.ItemsCrafted = Math.Max(stats.ItemsCrafted, crafted);
        stats.ItemsSmelted = Math.Max(stats.ItemsSmelted, smelted);
        stats.LogSeeded = true;
    }

    public static int CountRewardItems(Apace.DB.Models.Common.Rewards rewards)
        => rewards.Items.Values.Sum(count => Math.Max(0, count ?? 0));

    public static bool IsReportedStat(string stat)
        => stat is "blocks_placed" or "tools_broken" or "mobs_killed";

    public static void ApplyReported(PlayerStats stats, string stat, int amount)
    {
        int added = Math.Max(0, amount);
        switch (stat)
        {
            case "blocks_placed":
                stats.BlocksPlaced += added;
                break;
            case "tools_broken":
                stats.ToolsBroken += added;
                break;
            case "mobs_killed":
                stats.MobsKilled += added;
                break;
        }
    }

    public static Dictionary<string, int> ToStatistics(PlayerStats stats)
        => new()
        {
            ["BlocksPlaced"] = stats.BlocksPlaced,
            ["Deaths"] = stats.Deaths,
            ["ItemsCrafted"] = stats.ItemsCrafted,
            ["ItemsSmelted"] = stats.ItemsSmelted,
            ["ToolsBroken"] = stats.ToolsBroken,
            ["MobsKilled"] = stats.MobsKilled,
            ["BuildplateSeconds"] = stats.BuildplateSeconds,
            ["SharedBuildplateViews"] = 0,
            ["AdventuresPlayed"] = stats.AdventuresPlayed,
        };
}
