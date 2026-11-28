using System.Text.Json.Nodes;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Types.Journal;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.Data.Sqlite;

namespace Apace.Tests;

[Collection("Database")]
public sealed class ActivityLogTests : IDisposable
{
    private const string PlayerId = "6bd8769afeba7d52";
    private const string Today = "2026-11-28";
    private const string CommonCrystal = "4f16a053-4929-263a-c91a-29663e29df76";
    private const string Cookie = "a1bf49f9-1f1f-2a4d-5f7b-c0c5ba833068";
    private const string FinalSeasonReferenceId = "1e4899f5-039e-48f0-a1cc-bd1bda871e96";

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

    private static long Now => DateTimeOffset.Parse($"{Today}T12:00:00Z", null, System.Globalization.DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private EarthDB Open()
    {
        _data.Write("catalog/items.json", $$$"""
            [
              {"id": "{{{CommonCrystal}}}", "name": "adventure_crystal_common", "aux": 0, "stackable": true, "type": "ADVENTURE_SCROLL", "category": "ITEMS", "rarity": "COMMON", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 20, "encounter": 0, "crafting": 0, "journal": 0}},
              {"id": "{{{ChallengesController.MiningSpeedBoostId}}}", "name": "miningspeed_1", "aux": 0, "stackable": true, "type": "BOOST", "category": "BOOST_MINING_SPEED", "rarity": "COMMON", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}
            ]
            """);
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        return _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    private static JsonObject Render(ActivityLog.Entry entry)
        => JsonNode.Parse(Json.Serialize(Assert.IsType<JournalRecord.ActivityLogEntry>(JournalController.ActivityLogEntryToApiResponse(entry))))!.AsObject();

    private static DB.Models.Common.Rewards NoRewards()
        => new ApiServer.Utils.Rewards().ToDBRewardsModel();

    private static DB.Models.Common.Rewards RewardsOf(string itemId, int count)
        => new ApiServer.Utils.Rewards().AddItem(itemId, count).ToDBRewardsModel();

    private async Task<ActivityLog> LoadLogAsync()
        => (await new EarthDB.Query(false).Get("activityLog", PlayerId, typeof(ActivityLog)).ExecuteAsync(_earthDB!)).Get<ActivityLog>("activityLog");

    private Task<EarthDB.Results> RedeemAsync(Tokens.Token token)
        => new EarthDB.Query(true)
            .Get("tokens", PlayerId, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                string id = Guid.NewGuid().ToString();
                tokens.AddToken(id, token);
                Tokens.Token removed = tokens.RemoveToken(id)!;
                return new EarthDB.Query(true)
                    .Update("tokens", PlayerId, tokens)
                    .Then(TokenUtils.DoActionsOnRedeemedToken(removed, PlayerId, Now, _data.Load()), false);
            })
            .ExecuteAsync(_earthDB!);

    [Fact]
    public void ChallengeCompletedShape()
    {
        string dayId = ChallengesController.DailyLoginChallengeIds[2];
        JsonObject signIn = Render(new ActivityLog.ChallengeCompletedEntry(Now, dayId, "SignIn", 0, false, RewardsOf(CommonCrystal, 1)));
        Assert.Equal("ChallengeCompleted", signIn["scenario"]!.GetValue<string>());
        JsonObject properties = signIn["properties"]!.AsObject();
        Assert.Equal("SignIn", properties["duration"]!.GetValue<string>());
        Assert.Equal(dayId, properties["referenceId"]!.GetValue<string>());
        Assert.Null(properties["order"]);
        Assert.Null(properties["isFinalSeasonChallenge"]);
        Assert.Single(signIn["rewards"]!["inventory"]!.AsArray());
    }

    [Fact]
    public void SeasonChallengeCarriesOrderAndFinalFlagOnlyWhenFinal()
    {
        JsonObject regular = Render(new ActivityLog.ChallengeCompletedEntry(Now, "ref-a", "Season", 4, false, NoRewards()));
        Assert.Equal("Season", regular["properties"]!["duration"]!.GetValue<string>());
        Assert.Equal("4", regular["properties"]!["order"]!.GetValue<string>());
        Assert.Null(regular["properties"]!["isFinalSeasonChallenge"]);

        JsonObject final = Render(new ActivityLog.ChallengeCompletedEntry(Now, FinalSeasonReferenceId, "Season", 40, true, NoRewards()));
        Assert.Equal("true", final["properties"]!["isFinalSeasonChallenge"]!.GetValue<string>());
    }

    [Fact]
    public void ChallengeInfoCoversEveryChallengeFamily()
    {
        Assert.Equal((ChallengesController.DailyLoginChallengeIds[2], "SignIn", 3, false), ChallengesController.GetActivityLogChallengeInfo(ChallengesController.DailyLoginChallengeIds[2]));
        Assert.Equal("PersonalTimed", ChallengesController.GetActivityLogChallengeInfo(ChallengesController.DailyChallengeKeys.First())!.Value.Duration);
        Assert.Equal("PersonalContinuous", ChallengesController.GetActivityLogChallengeInfo(ChallengesController.ContinuousChallengeKeys.First())!.Value.Duration);
        Assert.Null(ChallengesController.GetActivityLogChallengeInfo("not-a-challenge"));
        Assert.Null(ChallengesController.GetActivityLogChallengeInfo(null));

        string[] seasonIds = [.. ChallengesController.SeasonChallengeIds()];
        Assert.NotEmpty(seasonIds);
        Assert.All(seasonIds, id => Assert.Equal("Season", ChallengesController.GetActivityLogChallengeInfo(id)!.Value.Duration));
        Assert.Contains(seasonIds, id => ChallengesController.GetActivityLogChallengeInfo(id)!.Value.IsFinalSeasonChallenge);
    }

    [Fact]
    public void AdventurePlayedShape()
    {
        JsonObject adventure = Render(new ActivityLog.AdventurePlayedEntry(Now, "instance-a", ActivityLogUtils.PlayerAdventureGameplayMode, RewardsOf(Cookie, 2)));
        Assert.Equal("AdventurePlayed", adventure["scenario"]!.GetValue<string>());
        Assert.Equal("PlayerAdventure", adventure["properties"]!["gameplayMode"]!.GetValue<string>());
        Assert.Null(adventure["properties"]!["instanceId"]);
        Assert.Equal(2, adventure["rewards"]!["inventory"]![0]!["amount"]!.GetValue<int>());

        JsonObject encounter = Render(new ActivityLog.AdventurePlayedEntry(Now, "instance-b", "Encounter", NoRewards()));
        Assert.Equal("Encounter", encounter["properties"]!["gameplayMode"]!.GetValue<string>());
    }

    [Fact]
    public void PlayerDiedShape()
    {
        JsonObject died = Render(new ActivityLog.PlayerDiedEntry(Now));
        Assert.Equal("PlayerDied", died["scenario"]!.GetValue<string>());
        Assert.Empty(died["properties"]!.AsObject());
        Assert.Empty(died["rewards"]!["inventory"]!.AsArray());
    }

    [Fact]
    public void ExistingTypesKeepTheirShape()
    {
        Assert.Equal("LevelUp", Render(new ActivityLog.LevelUpEntry(Now, 5))["scenario"]!.GetValue<string>());
        JsonObject boost = Render(new ActivityLog.BoostActivatedEntry(Now, "boost-1"));
        Assert.Equal("BoostActivated", boost["scenario"]!.GetValue<string>());
        Assert.Equal("boost-1", boost["properties"]!["boostId"]!.GetValue<string>());
    }

    [Fact]
    public async Task NewEntriesSurviveTheDatabase()
    {
        EarthDB db = Open();
        await ActivityLogUtils.AddEntry(PlayerId, new ActivityLog.PlayerDiedEntry(Now)).ExecuteAsync(db);
        await ActivityLogUtils.AddEntry(PlayerId, new ActivityLog.ChallengeCompletedEntry(Now + 1, "ref", "Season", 7, true, NoRewards())).ExecuteAsync(db);
        await ActivityLogUtils.AddAdventurePlayed(PlayerId, Now + 2, "instance-a", "Encounter", null).ExecuteAsync(db);

        ActivityLog.Entry[] entries = [.. (await LoadLogAsync()).Entries];
        Assert.IsType<ActivityLog.PlayerDiedEntry>(entries[0]);
        var challenge = Assert.IsType<ActivityLog.ChallengeCompletedEntry>(entries[1]);
        Assert.Equal(("ref", "Season", 7, true), (challenge.ReferenceId, challenge.Duration, challenge.Order, challenge.IsFinalSeasonChallenge));
        Assert.Equal("Encounter", Assert.IsType<ActivityLog.AdventurePlayedEntry>(entries[2]).GameplayMode);
    }

    [Fact]
    public async Task AdventurePlayedIsOneEntryPerInstanceAndMergesLoot()
    {
        EarthDB db = Open();
        await ActivityLogUtils.AddAdventurePlayed(PlayerId, Now, "instance-a", "PlayerAdventure", new Dictionary<string, int> { [Cookie] = 2 }).ExecuteAsync(db);
        await ActivityLogUtils.AddAdventurePlayed(PlayerId, Now + 5, "instance-a", "PlayerAdventure", new Dictionary<string, int> { [Cookie] = 1, [CommonCrystal] = 1 }).ExecuteAsync(db);
        await ActivityLogUtils.AddAdventurePlayed(PlayerId, Now + 9, "instance-b", "PlayerAdventure", null).ExecuteAsync(db);

        ActivityLog.AdventurePlayedEntry[] entries = [.. (await LoadLogAsync()).Entries.OfType<ActivityLog.AdventurePlayedEntry>()];
        Assert.Equal(2, entries.Length);
        Assert.Equal(Now, entries[0].Timestamp);
        Assert.Equal(new Dictionary<string, int?> { [Cookie] = 3, [CommonCrystal] = 1 }, entries[0].Rewards.Items);
        Assert.Empty(entries[1].Rewards.Items);
    }

    [Fact]
    public async Task LogStaysCappedAtFortyEntries()
    {
        EarthDB db = Open();
        for (int index = 0; index < 45; index++)
        {
            await ActivityLogUtils.AddEntry(PlayerId, new ActivityLog.PlayerDiedEntry(Now + index)).ExecuteAsync(db);
        }

        ActivityLog.Entry[] entries = [.. (await LoadLogAsync()).Entries];
        Assert.Equal(40, entries.Length);
        Assert.Equal(Now + 5, entries[0].Timestamp);
    }

    [Fact]
    public async Task ClaimingTheDailyLoginLogsOneSignInEntry()
    {
        Open();
        string dayId = ChallengesController.DailyLoginChallengeIds[0];
        var token = new Tokens.DailyLoginToken(Today, ChallengesController.DailyLoginRewards(1), dayId);

        await RedeemAsync(token);
        await RedeemAsync(token);

        var entry = Assert.IsType<ActivityLog.ChallengeCompletedEntry>(Assert.Single((await LoadLogAsync()).Entries));
        Assert.Equal("SignIn", entry.Duration);
        Assert.Equal(dayId, entry.ReferenceId);
        Assert.Equal(1, entry.Rewards.Items[CommonCrystal]);
    }

    [Fact]
    public async Task RedeemingACompletedChallengeLogsItOnce()
    {
        Open();
        string key = ChallengesController.DailyChallengeKeys.First();

        await RedeemAsync(new Tokens.ChallengeCompletedToken(key, "reference-a"));
        await RedeemAsync(new Tokens.ChallengeCompletedToken(key, "reference-a"));
        await RedeemAsync(new Tokens.ChallengeCompletedToken("not-a-challenge", "reference-b"));

        var entry = Assert.IsType<ActivityLog.ChallengeCompletedEntry>(Assert.Single((await LoadLogAsync()).Entries));
        Assert.Equal("PersonalTimed", entry.Duration);
        Assert.Equal(ChallengesController.GetActivityLogChallengeInfo(key)!.Value.ReferenceId, entry.ReferenceId);
    }

    [Fact]
    public async Task ClaimingThroughModifyStateLogsItAndALaterRedeemDoesNot()
    {
        EarthDB db = Open();
        string key = ChallengesController.DailyChallengeKeys.First();

        await ChallengeActionsController.ModifyStateQuery(PlayerId, key, Now, _data.Load()).ExecuteAsync(db);

        var entry = Assert.IsType<ActivityLog.ChallengeCompletedEntry>(Assert.Single((await LoadLogAsync()).Entries));
        Assert.Equal("PersonalTimed", entry.Duration);

        await RedeemAsync(new Tokens.ChallengeCompletedToken(key, entry.ReferenceId));
        await ChallengeActionsController.ModifyStateQuery(PlayerId, key, Now, _data.Load()).ExecuteAsync(db);

        Assert.Single((await LoadLogAsync()).Entries);
    }
}
