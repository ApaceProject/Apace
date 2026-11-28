using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

public static class ActivityLogUtils
{
    public static EarthDB.Query AddEntry(string playerId, ActivityLog.Entry entry)
    {
        var getQuery = new EarthDB.Query(true);
        getQuery.Get("activityLog", playerId, typeof(ActivityLog));
        getQuery.Get("playerStats", playerId, typeof(PlayerStats));
        getQuery.Then(results =>
        {
            ActivityLog activityLog = results.Get<ActivityLog>("activityLog");
            PlayerStats playerStats = results.Get<PlayerStats>("playerStats");
            var updateQuery = new EarthDB.Query(true);
            if (!playerStats.LogSeeded)
            {
                PlayerStatsUtils.SeedFromActivityLog(playerStats, activityLog);
                updateQuery.Update("playerStats", playerId, playerStats);
            }

            activityLog.AddEntry(entry);
            activityLog.Prune();
            updateQuery.Update("activityLog", playerId, activityLog);
            return updateQuery;
        });
        return getQuery;
    }
}
