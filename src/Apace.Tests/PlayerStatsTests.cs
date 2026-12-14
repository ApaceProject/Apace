using Apace.ApiServer.Utils;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.Data.Sqlite;

namespace Apace.Tests;

[Collection("Database")]
public sealed class PlayerStatsTests : IDisposable
{
    private const string PlayerId = "a4b1c2d3e4f50617";

    private readonly TempStaticData _data = new();
    private EarthDB? _earthDB;

    public void Dispose()
    {
        _earthDB?.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private EarthDB Open()
        => _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));

    private static async Task<PlayerStats> Read(EarthDB db)
        => (await new EarthDB.Query(false).Get("playerStats", PlayerId, typeof(PlayerStats)).ExecuteAsync(db)).Get<PlayerStats>("playerStats");

    [Fact]
    public async Task CountersAccumulateAcrossUpdates()
    {
        EarthDB db = Open();

        await PlayerStatsUtils.AddQuery(PlayerId, stats => stats.ItemsCrafted += 3).ExecuteAsync(db);
        await PlayerStatsUtils.AddQuery(PlayerId, stats => { stats.ItemsCrafted += 2; stats.Deaths++; }).ExecuteAsync(db);

        PlayerStats stats = await Read(db);
        Assert.Equal(5, stats.ItemsCrafted);
        Assert.Equal(1, stats.Deaths);
        Assert.Equal(0, stats.ItemsSmelted);
    }

    [Fact]
    public async Task ACountingQueryChainsOntoAnotherQuery()
    {
        EarthDB db = Open();

        await new EarthDB.Query(true)
            .Get("profile", PlayerId, typeof(Profile))
            .Then(PlayerStatsUtils.AddQuery(PlayerId, stats => stats.ItemsSmelted += 4))
            .ExecuteAsync(db);

        Assert.Equal(4, (await Read(db)).ItemsSmelted);
    }

    [Fact]
    public void ItemsAreCountedByQuantity()
    {
        var rewards = new Apace.ApiServer.Utils.Rewards();
        rewards.AddItem("a", 3);
        rewards.AddItem("b", 2);

        Assert.Equal(5, PlayerStatsUtils.CountRewardItems(rewards.ToDBRewardsModel()));
    }

    [Fact]
    public void ASessionCountsSecondsFromConnectToDisconnect()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("inst-1", PlayerId, 1_000_000);

        Assert.Equal(90, sessions.Close("inst-1", PlayerId, 1_090_400));
        Assert.Equal(0, sessions.Close("inst-1", PlayerId, 1_200_000));
    }

    [Fact]
    public void ASessionClosesWhateverTheCaseOfThePlayerId()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("inst-1", "ABCDEF0123456789", 1_000_000);

        Assert.True(sessions.IsOpen("inst-1", "abcdef0123456789"));
        Assert.Equal(30, sessions.Close("inst-1", "abcdef0123456789", 1_030_000));
        Assert.False(sessions.IsOpen("inst-1", "ABCDEF0123456789"));
        Assert.False(sessions.IsOpen("inst-1", "abcdef0123456789"));
    }

    [Fact]
    public void ReopeningWithADifferentCaseKeepsOneSession()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("inst-1", "ABCDEF0123456789", 1_000_000);
        sessions.Open("inst-1", "abcdef0123456789", 1_010_000);

        Assert.Equal(20, sessions.Close("inst-1", "ABCDEF0123456789", 1_030_000));
        Assert.False(sessions.IsOpen("inst-1", "abcdef0123456789"));
    }

    [Fact]
    public void ASessionNeverRunsBackwardsOrPastADay()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("inst-2", PlayerId, 5_000);
        Assert.Equal(0, sessions.Close("inst-2", PlayerId, 1_000));

        sessions.Open("inst-3", PlayerId, 0);
        Assert.Equal(86400, sessions.Close("inst-3", PlayerId, 10L * 24 * 3600 * 1000));
    }

    [Fact]
    public void AnAdventureIsCountedOncePerPlayerAndInstance()
    {
        var sessions = new PlayerStatsSessions();
        Assert.True(sessions.FirstAdventureVisit("adv-1", PlayerId));
        Assert.False(sessions.FirstAdventureVisit("adv-1", PlayerId));
        Assert.True(sessions.FirstAdventureVisit("adv-1", "someone-else"));
        Assert.True(sessions.FirstAdventureVisit("adv-2", PlayerId));
    }

    [Fact]
    public void StoppingAnInstanceDropsItsSessionsAndAdventureMarks()
    {
        var sessions = new PlayerStatsSessions();
        sessions.Open("inst-a", PlayerId, 0);
        sessions.Open("inst-b", PlayerId, 0);
        sessions.FirstAdventureVisit("inst-a", PlayerId);

        sessions.CloseInstance("inst-a");

        Assert.Equal(1, sessions.Count);
        Assert.Equal(0, sessions.Close("inst-a", PlayerId, 60_000));
        Assert.True(sessions.FirstAdventureVisit("inst-a", PlayerId));
        Assert.Equal(60, sessions.Close("inst-b", PlayerId, 60_000));
    }

    [Fact]
    public void ServedStatisticsAreTheCountersWithUnreportedOnesAtZero()
    {
        var stats = new PlayerStats { ItemsCrafted = 2, Deaths = 4, BuildplateSeconds = 600, AdventuresPlayed = 7 };

        var served = PlayerStatsUtils.ToStatistics(stats);

        Assert.Equal(2, served["ItemsCrafted"]);
        Assert.Equal(0, served["ItemsSmelted"]);
        Assert.Equal(4, served["Deaths"]);
        Assert.Equal(600, served["BuildplateSeconds"]);
        Assert.Equal(7, served["AdventuresPlayed"]);
        Assert.Equal(0, served["BlocksPlaced"]);
        Assert.Equal(0, served["ToolsBroken"]);
        Assert.Equal(0, served["MobsKilled"]);
        Assert.Equal(0, served["SharedBuildplateViews"]);
    }

    [Fact]
    public void ReportedStatsAddToTheirOwnCounter()
    {
        var stats = new PlayerStats();

        PlayerStatsUtils.ApplyReported(stats, "blocks_placed", 12);
        PlayerStatsUtils.ApplyReported(stats, "blocks_placed", 3);
        PlayerStatsUtils.ApplyReported(stats, "tools_broken", 2);
        PlayerStatsUtils.ApplyReported(stats, "mobs_killed", 5);
        PlayerStatsUtils.ApplyReported(stats, "mobs_killed", -4);
        PlayerStatsUtils.ApplyReported(stats, "deaths", 9);

        Assert.Equal(15, stats.BlocksPlaced);
        Assert.Equal(2, stats.ToolsBroken);
        Assert.Equal(5, stats.MobsKilled);
        Assert.Equal(0, stats.Deaths);
        Assert.True(PlayerStatsUtils.IsReportedStat("mobs_killed"));
        Assert.False(PlayerStatsUtils.IsReportedStat("deaths"));

        var served = PlayerStatsUtils.ToStatistics(stats);
        Assert.Equal(15, served["BlocksPlaced"]);
        Assert.Equal(2, served["ToolsBroken"]);
        Assert.Equal(5, served["MobsKilled"]);
    }

    [Fact]
    public async Task ReportedStatsAccumulateInTheDatabase()
    {
        EarthDB db = Open();

        await PlayerStatsUtils.AddAsync(PlayerId, stats => PlayerStatsUtils.ApplyReported(stats, "blocks_placed", 7), db);
        await PlayerStatsUtils.AddAsync(PlayerId, stats => PlayerStatsUtils.ApplyReported(stats, "blocks_placed", 5), db);

        Assert.Equal(12, (await Read(db)).BlocksPlaced);
    }

    private static ActivityLog LogWithCrafts(int entries)
    {
        var log = new ActivityLog();
        for (int i = 0; i < entries; i++)
        {
            var rewards = new Apace.ApiServer.Utils.Rewards();
            rewards.AddItem("a", 1);
            log.AddEntry(new ActivityLog.CraftingCompletedEntry(i, rewards.ToDBRewardsModel()));
        }

        return log;
    }

    [Fact]
    public async Task PruningBeforeTheFirstSeedNeverLowersTheServedValue()
    {
        EarthDB db = Open();
        await new EarthDB.Query(true).Update("activityLog", PlayerId, LogWithCrafts(40)).ExecuteAsync(db);

        for (int i = 0; i < 45; i++)
        {
            await ActivityLogUtils.AddEntry(PlayerId, new ActivityLog.TappableEntry(200 + i, new Apace.ApiServer.Utils.Rewards().ToDBRewardsModel())).ExecuteAsync(db);
        }

        Assert.Equal(40, (await Read(db)).ItemsCrafted);
        ActivityLog log = (await new EarthDB.Query(false).Get("activityLog", PlayerId, typeof(ActivityLog)).ExecuteAsync(db)).Get<ActivityLog>("activityLog");
        Assert.Empty(log.Entries.OfType<ActivityLog.CraftingCompletedEntry>());
    }

    [Fact]
    public async Task SeedingTakesTheLogTotalOnceAndNeverAgain()
    {
        EarthDB db = Open();
        ActivityLog log = LogWithCrafts(30);
        await new EarthDB.Query(true).Update("activityLog", PlayerId, log).ExecuteAsync(db);

        await PlayerStatsUtils.SeedQuery(PlayerId).ExecuteAsync(db);
        Assert.Equal(30, (await Read(db)).ItemsCrafted);

        await PlayerStatsUtils.SeedQuery(PlayerId).ExecuteAsync(db);
        Assert.Equal(30, (await Read(db)).ItemsCrafted);
    }

    [Fact]
    public async Task PruningTheLogNeverLowersTheServedValue()
    {
        EarthDB db = Open();
        ActivityLog log = LogWithCrafts(40);
        await new EarthDB.Query(true).Update("activityLog", PlayerId, log).ExecuteAsync(db);
        await PlayerStatsUtils.SeedQuery(PlayerId).ExecuteAsync(db);
        int before = PlayerStatsUtils.ToStatistics(await Read(db))["ItemsCrafted"];

        for (int i = 0; i < 25; i++)
        {
            var rewards = new Apace.ApiServer.Utils.Rewards();
            rewards.AddItem("a", 1);
            log.AddEntry(new ActivityLog.SmeltingCompletedEntry(100 + i, rewards.ToDBRewardsModel()));
            log.Prune();
        }

        await new EarthDB.Query(true).Update("activityLog", PlayerId, log).ExecuteAsync(db);
        await PlayerStatsUtils.SeedQuery(PlayerId).ExecuteAsync(db);

        Assert.Equal(40, before);
        Assert.Equal(40, PlayerStatsUtils.ToStatistics(await Read(db))["ItemsCrafted"]);
    }

    [Fact]
    public void SeedingKeepsACounterThatIsAlreadyAheadOfTheLog()
    {
        var stats = new PlayerStats { ItemsCrafted = 50 };

        PlayerStatsUtils.SeedFromActivityLog(stats, LogWithCrafts(10));

        Assert.Equal(50, stats.ItemsCrafted);
        Assert.True(stats.LogSeeded);
    }
}
