using Microsoft.Data.Sqlite;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.Tests;

[Collection("Database")]
public sealed class AdventureChallengeCreditTests : IDisposable
{
    private const string PlayerId = "0a1b2c3d4e5f6071";
    private const string PlayAdventuresId = "ad8ee327-9cbc-45ec-b92c-489a98fdfda4";
    private const string RareChestId = "ee34d4f5-acb4-4ced-9989-6557d3acb12f";
    private const string SpiderKillsId = "30330af0-c67c-4df8-82f8-fe394319dd6d";

    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-adventure-credit-" + Guid.NewGuid().ToString("N")));
    private readonly EarthDB _earthDB;

    public AdventureChallengeCreditTests()
    {
        _earthDB = EarthDB.Open(Path.Combine(_root.FullName, "earth.db"));
    }

    public void Dispose()
    {
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _root.Delete(true);
    }

    private async Task<(ChallengeProgressVersion Progress, Tokens Tokens)> LoadAsync()
    {
        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("challenges", PlayerId, typeof(ChallengeProgressVersion))
            .Get("tokens", PlayerId, typeof(Tokens))
            .ExecuteAsync(_earthDB);
        return (results.Get<ChallengeProgressVersion>("challenges"), results.Get<Tokens>("tokens"));
    }

    private static int Season(ChallengeProgressVersion progress, string challengeId)
        => progress.GetSeasonChallengeProgress(challengeId);

    private async Task ActivateAsync(string challengeId, bool unlockAll = false)
    {
        var progress = new ChallengeProgressVersion { ActiveSeasonChallengeId = challengeId };
        if (unlockAll)
        {
            progress.ClaimedChallengeIds.UnionWith(ChallengesController.SeasonChallengeIds().Where(id => id != challengeId));
        }

        await new EarthDB.Query(true)
            .Update("challenges", PlayerId, progress)
            .ExecuteAsync(_earthDB);
    }

    [Fact]
    public async Task TwoBrokenAdventureChestsCompleteThePlayAdventuresChallenge()
    {
        await ActivateAsync(PlayAdventuresId);
        Assert.True(await ChallengeEvents.RecordAdventureCompletedAsync(PlayerId, _earthDB));
        Assert.True(await ChallengeEvents.RecordAdventureCompletedAsync(PlayerId, _earthDB));

        var (progress, tokens) = await LoadAsync();

        Assert.Equal(2, Season(progress, PlayAdventuresId));
        Assert.Contains(tokens.GetTokens(), token => token.Token is Tokens.ChallengeCompletedToken);
    }

    [Fact]
    public async Task ALockedSeasonChallengeDoesNotCount()
    {
        ChallengeEvents.EventRule rule = ChallengeEvents.GetEventRule("spider_kill")!;
        await ActivateAsync(SpiderKillsId);
        var (progress, _) = await LoadAsync();
        Assert.False(ChallengesController.GetSeasonChallengeStatus(progress, SpiderKillsId).Unlocked);

        Assert.True(await ChallengeEvents.RecordChallengeEventAsync(PlayerId, "spider_kill", rule, _earthDB));

        var (after, tokens) = await LoadAsync();
        Assert.Equal(0, Season(after, SpiderKillsId));
        Assert.DoesNotContain(tokens.GetTokens(), token => token.Token is Tokens.ChallengeProgressToken or Tokens.ChallengeCompletedToken);
    }

    [Fact]
    public async Task AnAdventureDoesNotCountWhileAnotherChallengeIsActive()
    {
        await ActivateAsync("274c30d4-231f-46a3-96c3-b588ec37ee7c");

        Assert.True(await ChallengeEvents.RecordAdventureCompletedAsync(PlayerId, _earthDB));

        var (progress, tokens) = await LoadAsync();
        Assert.Equal(0, Season(progress, PlayAdventuresId));
        Assert.Empty(tokens.GetTokens());
    }

    [Fact]
    public async Task ARareChestCountsForTheRareChestChallenge()
    {
        ChallengeEvents.EventRule rule = ChallengeEvents.GetEventRule("adventure_rare_chest")!;
        await ActivateAsync(RareChestId, unlockAll: true);

        Assert.True(await ChallengeEvents.RecordChallengeEventAsync(PlayerId, "adventure_rare_chest", rule, _earthDB));

        var (progress, _) = await LoadAsync();
        Assert.Equal(1, Season(progress, RareChestId));
    }
}
