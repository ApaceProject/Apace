using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

public static class ActivityLogUtils
{
    public const string PlayerAdventureGameplayMode = "PlayerAdventure";

    public static EarthDB.Query AddEntry(string playerId, ActivityLog.Entry entry)
        => Update(playerId, activityLog =>
        {
            activityLog.AddEntry(entry);
            activityLog.Prune();
        });

    public static EarthDB.Query AddAdventurePlayed(string playerId, long timestamp, string instanceId, string gameplayMode, IReadOnlyDictionary<string, int>? items)
        => Update(playerId, activityLog =>
        {
            ActivityLog.AdventurePlayedEntry? existing = activityLog.Entries
                .OfType<ActivityLog.AdventurePlayedEntry>()
                .FirstOrDefault(entry => entry.InstanceId == instanceId);

            Rewards rewards = existing is not null ? Rewards.FromDBRewardsModel(existing.Rewards) : new Rewards();
            if (items is not null)
            {
                foreach ((string itemId, int count) in items)
                {
                    rewards.AddItem(itemId, count);
                }
            }

            var entry = new ActivityLog.AdventurePlayedEntry(existing?.Timestamp ?? timestamp, instanceId, gameplayMode, rewards.ToDBRewardsModel());
            if (existing is null)
            {
                activityLog.AddEntry(entry);
                activityLog.Prune();
            }
            else
            {
                activityLog.ReplaceEntry(existing, entry);
            }
        });

    private static EarthDB.Query Update(string playerId, Action<ActivityLog> change)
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

            change(activityLog);
            updateQuery.Update("activityLog", playerId, activityLog);
            return updateQuery;
        });
        return getQuery;
    }
}
