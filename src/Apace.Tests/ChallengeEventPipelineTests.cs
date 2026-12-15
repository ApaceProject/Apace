using System.Text.Json.Nodes;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.Buildplate.Launcher;
using Apace.DB.Models.Player;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

public sealed class ChallengeEventPipelineTests
{
    private const string PlayerId = "6bd8769afeba7d52";
    private const string SuperPrizesId = "971864f1-a56c-4004-a2c3-4eb2039690e4";
    private const string Prefix = "[18:02:11] [Server thread/INFO]: [Not Secure] ";

    private static long At(string utc)
        => DateTimeOffset.Parse(utc, null, System.Globalization.DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private static JsonObject Data(PersistentProcessManager.ChallengeLine line)
        => JsonNode.Parse(line.Data)!.AsObject();

    [Fact]
    public void AnEventLineNamesThePlayerAndTheEvent()
    {
        var line = PersistentProcessManager.ParseChallengeLine($"{Prefix}[{PlayerId}] [apace-event] gold_ore\r")!;

        Assert.Equal("challengeEvent", line.EventType);
        Assert.Equal(PlayerId, line.PlayerId);
        Assert.Equal(PlayerId, Data(line)["playerId"]!.GetValue<string>());
        Assert.Equal("gold_ore", Data(line)["event"]!.GetValue<string>());
    }

    [Fact]
    public void AnimalLinesAreRecognised()
    {
        var chicken = PersistentProcessManager.ParseChallengeLine($"{Prefix}[{PlayerId}] [apace-placed-chicken]")!;
        var cow = PersistentProcessManager.ParseChallengeLine($"[{PlayerId}] [apace-placed-cow]")!;

        Assert.Equal("mobPlaced", chicken.EventType);
        Assert.Equal("chicken", Data(chicken)["mob"]!.GetValue<string>());
        Assert.Equal("cow", Data(cow)["mob"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("blocks_placed", 14)]
    [InlineData("tools_broken", 1)]
    [InlineData("mobs_killed", 100000)]
    public void AStatLineNamesThePlayerTheStatAndTheAmount(string stat, int amount)
    {
        var line = PersistentProcessManager.ParseChallengeLine($"{Prefix}[{PlayerId}] [apace-stat] {stat} {amount}")!;

        Assert.Equal("playerStat", line.EventType);
        Assert.Equal(PlayerId, line.PlayerId);
        Assert.Equal(PlayerId, Data(line)["playerId"]!.GetValue<string>());
        Assert.Equal(stat, Data(line)["stat"]!.GetValue<string>());
        Assert.Equal(amount, Data(line)["amount"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed 0")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed -3")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed 100001")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed 99999999999")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] Blocks 4")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-stat] blocks_placed 4 5")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] <someone> [6bd8769afeba7d52] [apace-stat] blocks_placed 4")]
    [InlineData("[18:02:11] [Server thread/INFO]: <someone> [apace-stat] blocks_placed 4")]
    [InlineData("[18:02:11] [Server thread/INFO]: [apace-stat] blocks_placed 4")]
    public void MalformedStatLinesAreIgnored(string line)
        => Assert.Null(PersistentProcessManager.ParseChallengeLine(line));

    [Theory]
    [InlineData("[apace-event] gold_ore")]
    [InlineData("[apace-stat] mobs_killed 100000")]
    public void OnlyTheSayFormatNamesAPlayer(string marker)
    {
        Assert.NotNull(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] [{PlayerId}] {marker}"));
        Assert.NotNull(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] * attacker [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: * <attacker> [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] <attacker> [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] [attacker] [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] <attacker> ]: [Not Secure] [{PlayerId}] {marker}"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"[18:02:11] [Server thread/INFO]: [Not Secure] [{PlayerId}] [other] {marker}"));
    }

    [Theory]
    [InlineData("[18:02:11] [Server thread/INFO]: <someone> [apace-event] gold_ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] <someone> [6bd8769afeba7d52] [apace-event] gold_ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: <someone> [apace-placed-cow]")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-event] Gold_Ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-event] gold ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769afeba7d52] [apace-event] ")]
    [InlineData("[18:02:11] [Server thread/INFO]: [Not Secure] [6bd8769a:feba] [apace-event] gold_ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: [apace-event] gold_ore")]
    [InlineData("[18:02:11] [Server thread/INFO]: Done (3.2s)! For help, type \"help\"")]
    public void OtherLinesAreIgnored(string line)
        => Assert.Null(PersistentProcessManager.ParseChallengeLine(line));

    [Theory]
    [InlineData("spider_sword", "8d81e197-1767-46ee-970e-1eda90c8065d", 2, false, false, false)]
    [InlineData("spider_kill", "30330af0-c67c-4df8-82f8-fe394319dd6d", 3, false, false, false)]
    [InlineData("gold_ore", "0b5629e3-2c15-4c1a-afa7-c35d63db3fde", 8, false, false, true)]
    [InlineData("oak_log", "af0ce4d5-06b6-43b2-b996-d4daf5f7723d", 8, false, false, true)]
    [InlineData("creeper_flint", "b9b2dc74-31ec-443c-bbcf-84614278f83a", 1, true, false, true)]
    [InlineData("collect_salmon", "01d5da25-3690-48ef-b193-0eddc42a4fc4", 2, false, true, false)]
    [InlineData("placed_glow_squid", "547ab9d5-3210-478f-8331-d2a1e71f0eea", 2, true, true, false)]
    [InlineData("placed_parrot", "38a2a012-def8-4a5b-9eb7-1e372757410f", 3, true, true, false)]
    [InlineData("placed_uncommon", "f3191ef5-b54d-4f42-92c5-3eb12f73424d", 1, true, true, false)]
    [InlineData("placed_rare", "78957d96-5bd9-425e-9e31-abdf9ed58ee0", 2, false, true, false)]
    [InlineData("hostile_tnt", "649d1b82-f5c8-4084-be8b-e99cdcf37a21", 5, false, false, false)]
    [InlineData("hostile_gold_pickaxe", "caec4847-19e2-40ae-b573-16249b9711a1", 4, false, false, false)]
    [InlineData("dark_oak_slab", "a8aae94f-6b50-47fd-a9db-23bdce408ddc", 6, false, false, false)]
    [InlineData("terracotta_light_blue", "2b241c56-362d-4508-bd31-809250149f9b", 3, true, false, false)]
    [InlineData("glazed_terracotta_black", "2b241c56-362d-4508-bd31-809250149f9b", 3, true, false, false)]
    [InlineData("sapling_dark_oak", "57850a23-b7fe-4745-b1f2-901125804aa4", 2, true, true, false)]
    [InlineData("leaves_birch", "ad8ee327-9cbc-45ec-b92c-489a98fdfda4", 2, true, false, false)]
    [InlineData("adventure_rare_chest", "ee34d4f5-acb4-4ced-9989-6557d3acb12f", 1, false, false, true)]
    public void EventRulesPointAtTheirSeasonChallenge(string eventName, string challengeId, int threshold, bool unique, bool ownBuildplate, bool adventure)
    {
        ChallengeEvents.EventRule rule = ChallengeEvents.GetEventRule(eventName)!;

        Assert.Equal(challengeId, rule.ChallengeId);
        Assert.Equal(ChallengesController.GetSeasonChallengeReferenceId(challengeId), rule.ReferenceId);
        Assert.Equal(ChallengesController.GetSeasonChallengeThreshold(challengeId), rule.Threshold);
        Assert.Equal(threshold, rule.Threshold);
        Assert.Equal(unique, rule.Unique);
        Assert.Equal(ownBuildplate, rule.RequiresOwnBuildplate);
        Assert.Equal(adventure, rule.RequiresAdventure);
    }

    [Theory]
    [InlineData("terracotta_mauve")]
    [InlineData("sapling_cherry")]
    [InlineData("leaves_")]
    [InlineData("placed_chicken")]
    [InlineData("nonsense")]
    public void UnknownEventsHaveNoRule(string eventName)
        => Assert.Null(ChallengeEvents.GetEventRule(eventName));

    private static InstanceInfo Instance(InstanceType type, string? playerId)
        => new(type, Guid.NewGuid().ToString(), playerId, null, "plate", "127.0.0.1", 19132, true, false);

    [Fact]
    public void BuildplateOnlyEventsNeedThePlayersOwnBuildplate()
    {
        var rule = ChallengeEvents.GetEventRule("placed_parrot")!;

        Assert.True(ShouldCountChallengeEvent([Instance(InstanceType.BUILD, PlayerId)], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([Instance(InstanceType.BUILD, "someone-else")], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([Instance(InstanceType.PLAYER_ADVENTURE, PlayerId)], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([], PlayerId, rule));
    }

    [Fact]
    public void AdventureOnlyEventsNeedThePlayerInAnAdventure()
    {
        var rule = ChallengeEvents.GetEventRule("gold_ore")!;

        Assert.True(ShouldCountChallengeEvent([Instance(InstanceType.PLAYER_ADVENTURE, PlayerId)], PlayerId, rule));
        Assert.True(ShouldCountChallengeEvent([Instance(InstanceType.ENCOUNTER, PlayerId)], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([Instance(InstanceType.ENCOUNTER, null)], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([Instance(InstanceType.BUILD, PlayerId)], PlayerId, rule));
    }

    [Fact]
    public void AdventureOnlyEventsCountForAGuestInTheAdventure()
    {
        var rule = ChallengeEvents.GetEventRule("creeper_flint")!;
        InstanceInfo adventure = Instance(InstanceType.ENCOUNTER, "host");
        InstanceInfo buildplate = Instance(InstanceType.SHARED_BUILD, "host");

        Assert.True(ShouldCountChallengeEvent([buildplate, adventure], PlayerId, rule, adventure.InstanceId));
        Assert.False(ShouldCountChallengeEvent([buildplate, adventure], PlayerId, rule));
        Assert.False(ShouldCountChallengeEvent([buildplate, adventure], PlayerId, rule, buildplate.InstanceId));
        Assert.False(ShouldCountChallengeEvent([buildplate], PlayerId, rule, adventure.InstanceId));
    }

    [Fact]
    public void UngatedEventsCountAnywhere()
        => Assert.True(ShouldCountChallengeEvent([], PlayerId, ChallengeEvents.GetEventRule("spider_kill")!));

    [Fact]
    public void AStatLineIsNotTiedToAChallengeRule()
    {
        var line = PersistentProcessManager.ParseChallengeLine($"{Prefix}[{PlayerId}] [apace-stat] mobs_killed 3")!;

        Assert.Equal("playerStat", line.EventType);
        Assert.False(ChallengeEvents.GetEventRule("mobs_killed") is not null);
    }

    private static ChallengeProgressVersion ActiveOn(params string[] challengeIds)
    {
        var progress = new ChallengeProgressVersion();
        progress.ClaimedChallengeIds.UnionWith(ChallengesController.SeasonChallengeIds().Where(id => !challengeIds.Contains(id)));
        progress.ActiveSeasonChallengeId = challengeIds[0];
        return progress;
    }

    [Fact]
    public void ALockedChallengeDoesNotCountEvenWhenSelected()
    {
        long now = At("2026-11-25T12:00:00Z");
        var progress = new ChallengeProgressVersion();
        var tokens = new Tokens();
        var rule = ChallengeEvents.GetEventRule("sapling_oak")!;
        progress.ActiveSeasonChallengeId = rule.ChallengeId;
        Assert.False(ChallengesController.GetSeasonChallengeStatus(progress, rule.ChallengeId).Unlocked);

        Assert.False(ChallengeEvents.ApplyChallengeEvent(progress, tokens, now, "sapling_oak", rule));

        Assert.Equal(0, progress.GetSeasonChallengeProgress(rule.ChallengeId));
        Assert.Empty(progress.SeasonEventFlags);
        Assert.Empty(tokens.GetTokens());
    }

    [Fact]
    public void AUniqueEventCountsOnce()
    {
        long now = At("2026-11-25T12:00:00Z");
        var tokens = new Tokens();
        var rule = ChallengeEvents.GetEventRule("sapling_oak")!;
        var progress = ActiveOn(rule.ChallengeId);

        Assert.True(ChallengeEvents.ApplyChallengeEvent(progress, tokens, now, "sapling_oak", rule));
        Assert.False(ChallengeEvents.ApplyChallengeEvent(progress, tokens, now, "sapling_oak", rule));
        Assert.True(ChallengeEvents.ApplyChallengeEvent(progress, tokens, now, "sapling_birch", rule));

        Assert.Equal(2, progress.GetSeasonChallengeProgress(rule.ChallengeId));
        Assert.Equal(2, tokens.GetTokens().Length);
        Assert.IsType<Tokens.ChallengeCompletedToken>(tokens.GetTokens().Last().Token);
    }

    [Fact]
    public void AChickenAndACowCompleteThePlaceAnimalsChallenge()
    {
        long now = At("2026-11-25T12:00:00Z");
        var progress = new ChallengeProgressVersion { ActiveSeasonChallengeId = "341b47c2-62f4-45b3-b126-a065c9ddedd7" };
        var tokens = new Tokens();

        Assert.True(ChallengeEvents.ApplyMobPlaced(progress, tokens, now, "chicken"));
        Assert.False(ChallengeEvents.ApplyMobPlaced(progress, tokens, now, "chicken"));
        Assert.False(ChallengeEvents.ApplyMobPlaced(progress, tokens, now, "pig"));
        Assert.True(ChallengeEvents.ApplyMobPlaced(progress, tokens, now, "cow"));

        Assert.Equal(2, progress.GetSeasonChallengeProgress("341b47c2-62f4-45b3-b126-a065c9ddedd7"));
    }

    [Fact]
    public void TheGoldPickaxeCheckpointAlsoCompletesSuperPrizes()
    {
        long now = At("2026-11-25T12:00:00Z");
        var rule = ChallengeEvents.GetEventRule("hostile_gold_pickaxe")!;
        var progress = ActiveOn(rule.ChallengeId, SuperPrizesId);
        var tokens = new Tokens();
        Assert.True(ChallengesController.GetSeasonChallengeStatus(progress, SuperPrizesId).Unlocked);

        for (int kill = 0; kill < 4; kill++)
        {
            ChallengeEvents.ApplyChallengeEvent(progress, tokens, now, "hostile_gold_pickaxe", rule);
        }

        Assert.Equal(1, progress.GetSeasonChallengeProgress(SuperPrizesId));
        Assert.True(ChallengesController.GetSeasonChallengeStatus(progress, SuperPrizesId).Complete);
        Assert.Contains(tokens.GetTokens(), token => token.Token is Tokens.ChallengeCompletedToken { ChallengeId: SuperPrizesId });
    }

    [Fact]
    public void TwoCompletedAdventuresCompleteThePlayAdventuresChallenge()
    {
        long now = At("2026-11-25T12:00:00Z");
        var progress = new ChallengeProgressVersion { ActiveSeasonChallengeId = "ad8ee327-9cbc-45ec-b92c-489a98fdfda4" };
        var tokens = new Tokens();

        ChallengeEvents.ApplyAdventureCompleted(progress, tokens, now);
        ChallengeEvents.ApplyAdventureCompleted(progress, tokens, now);

        Assert.Equal(2, progress.GetSeasonChallengeProgress("ad8ee327-9cbc-45ec-b92c-489a98fdfda4"));
    }
}
