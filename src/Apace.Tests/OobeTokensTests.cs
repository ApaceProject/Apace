using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.Data.Sqlite;
using ApiToken = Apace.ApiServer.Types.Common.Token;

namespace Apace.Tests;

[Collection("Database")]
public sealed class OobeTokensTests : IDisposable
{
    private const string NewPlayer = "6bd8769afeba7d52";
    private const string OldPlayer = "0a0b0c0d0e0f1011";
    private const string Today = "2026-11-28";
    private const string Shovel = "b6dd1cb9-cd05-4a90-ba32-7b18246dd5f1";
    private const string Chicken = "20dbd5fc-06b7-1aa1-5943-7ddaa2061e6a";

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

    private static string Item(string id, string name, bool stackable)
        => $$$"""{"id": "{{{id}}}", "name": "{{{name}}}", "aux": 0, "stackable": {{{stackable.ToString().ToLowerInvariant()}}}, "type": "TOOL", "category": "ITEMS", "rarity": "COMMON", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}""";

    private EarthDB Open()
    {
        _data.Write("catalog/items.json", $"[{Item(Shovel, "wooden_shovel", false)},{Item(Chicken, "cooked_chicken", true)}]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("oobe/oobe-tokens.json", $$"""
            {
              "tokens": [
                { "clientType": "oobe.permissions" },
                { "clientType": "oobe.adventure.tappable_reward", "items": { "{{Shovel}}": 1, "{{Chicken}}": 2 } }
              ]
            }
            """);
        return _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    private static Task<EarthDB.Results> MarkEligible(EarthDB db, string playerId)
        => TokenUtils.MarkOobeEligibleQuery(playerId).ExecuteAsync(db);

    private Task<EarthDB.Results> Grant(EarthDB db, string playerId, bool forEveryone = false)
        => TokenUtils.EnsureOobeTokensQuery(playerId, _data.Load(), 1_700_000_000, forEveryone).ExecuteAsync(db);

    private static Task SaveData(EarthDB db, string playerId)
        => new EarthDB.Query(true)
            .Get("inventory", playerId, typeof(Inventory))
            .Then(results => new EarthDB.Query(true).Update("inventory", playerId, results.Get<Inventory>("inventory")))
            .ExecuteAsync(db);

    private static Task ResetTutorial(EarthDB db, string playerId)
        => TutorialReset.Query(playerId).ExecuteAsync(db);

    private static async Task<Tokens> TokensOf(EarthDB db, string playerId)
        => (await new EarthDB.Query(false).Get("tokens", playerId, typeof(Tokens)).ExecuteAsync(db)).Get<Tokens>("tokens");

    private static async Task<TokenClaims> ClaimsOf(EarthDB db, string playerId)
        => (await new EarthDB.Query(false).Get("tokenClaims", playerId, typeof(TokenClaims)).ExecuteAsync(db)).Get<TokenClaims>("tokenClaims");

    private async Task Redeem(EarthDB db, string playerId, string tokenId)
        => await new EarthDB.Query(true)
            .Get("tokens", playerId, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                Tokens.Token removed = tokens.RemoveToken(tokenId)!;
                return new EarthDB.Query(true)
                    .Update("tokens", playerId, tokens)
                    .Then(TokenUtils.DoActionsOnRedeemedToken(removed, playerId, 1_700_000_000_000, _data.Load()), false);
            })
            .ExecuteAsync(db);

    private static string ClientTypeOf(ApiToken token)
        => Json.Serialize(token.ClientType).Trim('"');

    [Fact]
    public async Task AccountsThatWereNotMarkedAtCreationNeverGetTokens()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);

        await Grant(db, OldPlayer);
        await Grant(db, NewPlayer);

        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());
        Assert.Equal(0, (await ClaimsOf(db, OldPlayer)).OobeVersion);
        Assert.Equal(2, (await TokensOf(db, NewPlayer)).GetTokens().Length);
    }

    [Fact]
    public async Task NewAccountGetsTheConfiguredTokensOnceWithTheClientTypesTheClientKnows()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);

        await Grant(db, NewPlayer);
        await Grant(db, NewPlayer);

        Assert.Equal(2, (await TokensOf(db, NewPlayer)).GetTokens().Length);
        TokenClaims claims = await ClaimsOf(db, NewPlayer);
        Assert.Equal(1, claims.OobeVersion);
        Assert.Equal(1_700_000_000, claims.OobeGrantedAtUtc);

        ApiToken[] served = [.. TokensController.ServedTokens(await TokensOf(db, NewPlayer), true).Select(token => TokensController.TokenToApiResponse(token.Token))];
        Assert.Equal(["oobe.adventure.tappable_reward", "oobe.permissions"], served.Select(ClientTypeOf).Order());
        foreach (ApiToken token in served)
        {
            Assert.Equal(ClientTokenTypes.OobeHashes[ClientTypeOf(token)], ClientTokenTypes.Fnv1a32(ClientTypeOf(token)));
            Assert.Equal(ApiToken.LifetimeE.PERSISTENT, token.Lifetime);
            Assert.Empty(token.ClientProperties);
        }

        ApiToken pack = served.Single(token => token.ClientType == ApiToken.Type.OOBE_TAPPABLE_REWARD);
        Assert.Equal(2, pack.Rewards.Inventory.Length);
    }

    [Fact]
    public async Task EachFakeTappableIsItsOwnTokenWithItsIconAndItem()
    {
        EarthDB db = Open();
        _data.Write("oobe/oobe-tokens.json", $$"""
            {
              "tokens": [
                { "clientType": "oobe.fake_tappable", "clientProperties": { "icon": "genoa:tree_oak_a_tappable_map" }, "items": { "{{Shovel}}": 1 } },
                { "clientType": "oobe.fake_tappable", "clientProperties": { "icon": "genoa:chicken_tappable_map" }, "items": { "{{Chicken}}": 1 } },
                { "clientType": "oobe.fake_tappable", "clientProperties": { "icon": "genoa:chicken_tappable_map" }, "items": { "{{Chicken}}": 1 } },
                { "clientType": "oobe.journal" },
                { "clientType": "oobe.journal" }
              ]
            }
            """);
        await MarkEligible(db, NewPlayer);

        await Grant(db, NewPlayer);

        ApiToken[] served = [.. TokensController.ServedTokens(await TokensOf(db, NewPlayer), true).Select(token => TokensController.TokenToApiResponse(token.Token))];
        ApiToken[] fake = [.. served.Where(token => ClientTypeOf(token) == "oobe.fake_tappable")];
        Assert.Equal(["genoa:chicken_tappable_map", "genoa:tree_oak_a_tappable_map"], fake.Select(token => token.ClientProperties["icon"]).Order());
        Assert.All(fake, token => Assert.Single(token.Rewards.Inventory));
        Assert.Single(served, token => ClientTypeOf(token) == "oobe.journal");

        Tokens.TokenWithId first = (await TokensOf(db, NewPlayer)).GetTokens().First(token => token.Token is Tokens.OobeToken { ClientType: "oobe.fake_tappable" });
        await Redeem(db, NewPlayer, first.Id);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.fake_tappable" });
    }

    private void WriteTutorialWithChallenges()
        => _data.Write("oobe/oobe-tokens.json", """
            {
              "tokens": [
                { "clientType": "oobe.adventure.in_ar" },
                { "clientType": "oobe.fake_tappable", "clientProperties": { "icon": "a" } },
                { "clientType": "oobe.fake_tappable", "clientProperties": { "icon": "b" } },
                { "clientType": "oobe.challenges" },
                { "clientType": "oobe.challenges.visible" },
                { "clientType": "oobe.complete" }
              ]
            }
            """);

    private async Task RedeemOobe(EarthDB db, string playerId, string clientType)
        => await Redeem(db, playerId, (await TokensOf(db, playerId)).GetTokens().First(token => token.Token is Tokens.OobeToken oobe && oobe.ClientType == clientType).Id);

    private static Tokens.TokenWithId[] TutorialChallengeTokens(Tokens tokens)
        => [.. tokens.GetTokens().Where(token => token.Token is Tokens.ChallengeCompletedToken completed && completed.ChallengeId == ChallengesController.TutorialChallengeId)];

    [Fact]
    public async Task TheTutorialChallengeCompletesWithTheLastFakeTappableAndPaysOnce()
    {
        EarthDB db = Open();
        WriteTutorialWithChallenges();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);

        TokenClaims claims = await ClaimsOf(db, NewPlayer);
        Assert.True(ChallengesController.ShowsTutorialChallenge(claims));
        Assert.False(ChallengesController.TutorialChallengeComplete(claims));
        Assert.Empty(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));

        await RedeemOobe(db, NewPlayer, "oobe.adventure.in_ar");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        Assert.False(ChallengesController.TutorialChallengeComplete(await ClaimsOf(db, NewPlayer)));
        Assert.Empty(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        Assert.True(ChallengesController.TutorialChallengeComplete(await ClaimsOf(db, NewPlayer)));
        Tokens.TokenWithId completed = Assert.Single(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));

        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.fake_tappable" });
        ApiToken servedChallenge = TokensController.TokenToApiResponse(completed.Token);
        Assert.Equal(ChallengesController.TutorialChallengeId, servedChallenge.ClientProperties["challengeid"]);
        Assert.Contains(TokensController.ServedTokens(await TokensOf(db, NewPlayer), true), token => token.Token is Tokens.OobeToken oobe && ClientTypeOf(TokensController.TokenToApiResponse(oobe)) == "oobe.challenges");

        await TokenUtils.RepairTutorialChallengeQuery(NewPlayer, _data.Load()).ExecuteAsync(db);
        Assert.Single(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));

        await Redeem(db, NewPlayer, completed.Id);
        claims = await ClaimsOf(db, NewPlayer);
        Assert.True(claims.OobeChallengeClaimed);
        Assert.False(ChallengesController.ShowsTutorialChallenge(claims));

        Assert.Contains((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges.visible" });
        await RedeemOobe(db, NewPlayer, "oobe.challenges");
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges.visible" });
        await RedeemOobe(db, NewPlayer, "oobe.complete");
        Assert.Empty(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));
    }

    [Fact]
    public async Task ACollectedTutorialChallengeDropsTheChallengesStepAtSignInAndAResetBringsItBack()
    {
        EarthDB db = Open();
        WriteTutorialWithChallenges();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        await RedeemOobe(db, NewPlayer, "oobe.adventure.in_ar");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        await Redeem(db, NewPlayer, TutorialChallengeTokens(await TokensOf(db, NewPlayer))[0].Id);

        await TokenUtils.RepairTutorialChallengeQuery(NewPlayer, _data.Load()).ExecuteAsync(db);
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges" });
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges.visible" });

        await ResetTutorial(db, NewPlayer);
        await Grant(db, NewPlayer);
        TokenClaims claims = await ClaimsOf(db, NewPlayer);
        Assert.False(claims.OobeChallengeClaimed);
        Assert.True(ChallengesController.ShowsTutorialChallenge(claims));
        Assert.Contains((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges" });
    }

    [Fact]
    public async Task AResetFromAStepGrantsOnlyThatStepAndTheOnesAfterIt()
    {
        EarthDB db = Open();
        _data.Write("oobe/oobe-tokens.json", """{ "tokens": [ { "clientType": "oobe.adventure.in_ar" }, { "clientType": "oobe.journal" }, { "clientType": "oobe.map_permissions" }, { "clientType": "oobe.complete" } ] }""");
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        foreach (string step in new[] { "oobe.adventure.in_ar", "oobe.journal", "oobe.map_permissions", "oobe.complete" })
        {
            await RedeemOobe(db, NewPlayer, step);
        }

        await TutorialReset.Query(NewPlayer, "oobe.journal").ExecuteAsync(db);
        await Grant(db, NewPlayer);
        Assert.Equal(["oobe.journal", "oobe.map_permissions", "oobe.complete"], OobeClientTypes(await TokensOf(db, NewPlayer)));
        Assert.Null((await ClaimsOf(db, NewPlayer)).OobeStartAt);

        await ResetTutorial(db, NewPlayer);
        await Grant(db, NewPlayer);
        Assert.Equal(["oobe.adventure.in_ar", "oobe.journal", "oobe.map_permissions", "oobe.complete"], OobeClientTypes(await TokensOf(db, NewPlayer)));
    }

    [Fact]
    public async Task AResetFromAStepTheTutorialDoesNotHaveGrantsTheWholeTutorial()
    {
        EarthDB db = Open();
        _data.Write("oobe/oobe-tokens.json", """{ "tokens": [ { "clientType": "oobe.adventure.in_ar" }, { "clientType": "oobe.complete" } ] }""");
        await MarkEligible(db, NewPlayer);
        await TutorialReset.Query(NewPlayer, "oobe.journal").ExecuteAsync(db);
        await Grant(db, NewPlayer);
        Assert.Equal(["oobe.adventure.in_ar", "oobe.complete"], OobeClientTypes(await TokensOf(db, NewPlayer)));
    }

    private static string[] OobeClientTypes(Tokens tokens)
        => [.. tokens.GetTokens().Select(token => token.Token).OfType<Tokens.OobeToken>().Select(token => token.ClientType)];

    [Fact]
    public async Task AResetRunDropsALeftoverTutorialChallengeTokenAndTheStepCanBeSwitchedOff()
    {
        EarthDB db = Open();
        WriteTutorialWithChallenges();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        await RedeemOobe(db, NewPlayer, "oobe.adventure.in_ar");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        Assert.Single(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));

        await ResetTutorial(db, NewPlayer);
        await Grant(db, NewPlayer);
        Assert.Empty(TutorialChallengeTokens(await TokensOf(db, NewPlayer)));

        _data.Write("oobe/oobe-tokens.json", """{ "tokens": [ { "clientType": "oobe.adventure.in_ar" }, { "clientType": "oobe.complete" } ] }""");
        await TokenUtils.RepairTutorialChallengeQuery(NewPlayer, _data.Load()).ExecuteAsync(db);
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges" });
    }

    [Fact]
    public async Task AChallengesStepThatNeverStartsIsDroppedAfterTheTimeout()
    {
        EarthDB db = Open();
        WriteTutorialWithChallenges();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");
        await RedeemOobe(db, NewPlayer, "oobe.fake_tappable");

        Tokens tokens = await TokensOf(db, NewPlayer);
        TokenClaims claims = await ClaimsOf(db, NewPlayer);
        long completedAt = claims.OobeChallengeCompletedAtUtc!.Value;
        Assert.False(TokenUtils.DropStalledTutorialChallengeStep(tokens, claims, completedAt + 60));
        Assert.True(TokenUtils.DropStalledTutorialChallengeStep(tokens, claims, completedAt + 601));
        Assert.DoesNotContain(tokens.GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges" });
        Assert.DoesNotContain(tokens.GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: "oobe.challenges.visible" });

        claims.OobeChallengeClaimed = true;
        Tokens fresh = await TokensOf(db, NewPlayer);
        Assert.False(TokenUtils.DropStalledTutorialChallengeStep(fresh, claims, completedAt + 60));
        Assert.True(TokenUtils.DropStalledTutorialChallengeStep(fresh, claims, completedAt + 601));
    }

    [Fact]
    public void EveryClientTypeHashesToTheClientTable()
    {
        Assert.Equal(12, ClientTokenTypes.OobeHashes.Count);
        foreach ((string clientType, uint hash) in ClientTokenTypes.OobeHashes)
        {
            Assert.Equal(hash, ClientTokenTypes.Fnv1a32(clientType));
            Assert.True(ClientTokenTypes.IsOobe(clientType));
        }

        Assert.False(ClientTokenTypes.IsOobe("oobe.adventure_crystal"));
    }

    [Fact]
    public async Task RedeemRemovesExactlyOneTokenRecordsTheStepAndPaysTheRewards()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        Tokens.TokenWithId pack = (await TokensOf(db, NewPlayer)).GetTokens().Single(token => ((Tokens.OobeToken)token.Token).ClientType == ClientTokenTypes.OobeTappableReward);

        await Redeem(db, NewPlayer, pack.Id);

        Tokens.TokenWithId left = Assert.Single((await TokensOf(db, NewPlayer)).GetTokens());
        Assert.Equal(ClientTokenTypes.OobePermissions, ((Tokens.OobeToken)left.Token).ClientType);
        Assert.Equal([ClientTokenTypes.OobeTappableReward], (await ClaimsOf(db, NewPlayer)).OobeRedeemed);
        Inventory inventory = (await new EarthDB.Query(false).Get("inventory", NewPlayer, typeof(Inventory)).ExecuteAsync(db)).Get<Inventory>("inventory");
        Assert.Equal(1, inventory.GetItemCount(Shovel));
        Assert.Equal(2, inventory.GetItemCount(Chicken));

        await Grant(db, NewPlayer);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens());
    }

    [Fact]
    public async Task SkipClearsTheTokensAndKeepsThemFromComingBack()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);

        await new EarthDB.Query(true)
            .Get("tokenClaims", NewPlayer, typeof(TokenClaims))
            .Get("tokens", NewPlayer, typeof(Tokens))
            .Then(results =>
            {
                TokenClaims claims = results.Get<TokenClaims>("tokenClaims");
                Tokens tokens = results.Get<Tokens>("tokens");
                claims.SkipOobe();
                Assert.Equal(2, tokens.RemoveOobeTokens());
                return new EarthDB.Query(true).Update("tokenClaims", NewPlayer, claims).Update("tokens", NewPlayer, tokens);
            })
            .ExecuteAsync(db);

        await Grant(db, NewPlayer);
        Assert.Empty((await TokensOf(db, NewPlayer)).GetTokens());
        Assert.True((await ClaimsOf(db, NewPlayer)).OobeSkipped);

        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, true).ExecuteAsync(db);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens());
    }

    [Fact]
    public async Task SkipBeforeTheFirstSignInStopsTheGrant()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await new EarthDB.Query(true)
            .Get("tokenClaims", NewPlayer, typeof(TokenClaims))
            .Then(results =>
            {
                TokenClaims claims = results.Get<TokenClaims>("tokenClaims");
                claims.SkipOobe();
                return new EarthDB.Query(true).Update("tokenClaims", NewPlayer, claims);
            })
            .ExecuteAsync(db);

        await Grant(db, NewPlayer);

        Assert.Empty((await TokensOf(db, NewPlayer)).GetTokens());
    }

    [Fact]
    public async Task FlagOffServesTheSameTokensAsBeforeAndDoesNotHoldBackTheDailyLogin()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);

        Tokens withTutorial = await TokensOf(db, NewPlayer);
        Assert.Empty(TokensController.ServedTokens(withTutorial, false));
        Assert.Equal(2, TokensController.ServedTokens(withTutorial, true).Count());

        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, false).ExecuteAsync(db);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);

        Tokens plain = new();
        plain.AddToken("a", new Tokens.DailyLoginToken(Today, ChallengesController.DailyLoginRewards(1)));
        Assert.Equal(plain.GetTokens(), TokensController.ServedTokens(plain, false));
        Assert.Equal(plain.GetTokens(), TokensController.ServedTokens(plain, true));
    }

    [Fact]
    public async Task DailyLoginIsHeldBackUntilTheTutorialIsDone()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);

        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, true, 1_700_000_100).ExecuteAsync(db);
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);

        foreach (Tokens.TokenWithId token in (await TokensOf(db, NewPlayer)).GetTokens())
        {
            await Redeem(db, NewPlayer, token.Id);
        }

        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, true, 1_700_000_100).ExecuteAsync(db);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);
    }

    [Fact]
    public async Task ExistingAccountsKeepTheirDailyLoginWithTheFlagOn()
    {
        EarthDB db = Open();

        await TokenUtils.EnsureDailyLoginTokenQuery(OldPlayer, Today, true).ExecuteAsync(db);

        Assert.Single((await TokensOf(db, OldPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);
    }

    [Fact]
    public async Task AccountWithSavedDataIsNeverMarkedOrGranted()
    {
        EarthDB db = Open();
        await new EarthDB.Query(true)
            .Get("inventory", OldPlayer, typeof(Inventory))
            .Then(results => new EarthDB.Query(true).Update("inventory", OldPlayer, results.Get<Inventory>("inventory")))
            .ExecuteAsync(db);

        await MarkEligible(db, OldPlayer);
        Assert.False((await ClaimsOf(db, OldPlayer)).OobeEligible);

        await new EarthDB.Query(true)
            .Get("tokenClaims", OldPlayer, typeof(TokenClaims))
            .Then(results =>
            {
                TokenClaims claims = results.Get<TokenClaims>("tokenClaims");
                claims.OobeEligible = true;
                return new EarthDB.Query(true).Update("tokenClaims", OldPlayer, claims);
            })
            .ExecuteAsync(db);

        await Grant(db, OldPlayer);

        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());
        TokenClaims after = await ClaimsOf(db, OldPlayer);
        Assert.False(after.OobeEligible);
        Assert.Equal(0, after.OobeVersion);
    }

    [Fact]
    public async Task ExistingAccountWithSavedDataGetsTheTokensWhenTheSettingIsOn()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);

        await Grant(db, OldPlayer, true);

        Assert.Equal(2, (await TokensOf(db, OldPlayer)).GetTokens().Length);
        TokenClaims claims = await ClaimsOf(db, OldPlayer);
        Assert.Equal(1, claims.OobeVersion);
        Assert.Equal(1_700_000_000, claims.OobeGrantedAtUtc);
        Inventory inventory = (await new EarthDB.Query(false).Get("inventory", OldPlayer, typeof(Inventory)).ExecuteAsync(db)).Get<Inventory>("inventory");
        Assert.Equal(0, inventory.GetItemCount(Shovel));
    }

    [Fact]
    public async Task EveryoneGrantHappensOnlyOnce()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await Grant(db, OldPlayer, true);
        Tokens.TokenWithId pack = (await TokensOf(db, OldPlayer)).GetTokens().Single(token => ((Tokens.OobeToken)token.Token).ClientType == ClientTokenTypes.OobeTappableReward);
        await Redeem(db, OldPlayer, pack.Id);

        await Grant(db, OldPlayer, true);
        await Grant(db, OldPlayer, true);

        Tokens.TokenWithId left = Assert.Single((await TokensOf(db, OldPlayer)).GetTokens());
        Assert.Equal(ClientTokenTypes.OobePermissions, ((Tokens.OobeToken)left.Token).ClientType);
    }

    [Fact]
    public async Task SkippedPlayersStaySkippedWithTheSettingOn()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await new EarthDB.Query(true)
            .Get("tokenClaims", OldPlayer, typeof(TokenClaims))
            .Then(results =>
            {
                TokenClaims claims = results.Get<TokenClaims>("tokenClaims");
                claims.SkipOobe();
                return new EarthDB.Query(true).Update("tokenClaims", OldPlayer, claims);
            })
            .ExecuteAsync(db);

        await Grant(db, OldPlayer, true);

        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());
        Assert.Equal(0, (await ClaimsOf(db, OldPlayer)).OobeVersion);
    }

    [Fact]
    public async Task SettingOffBehavesLikeBefore()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);

        await Grant(db, OldPlayer, false);

        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());
        Assert.False((await ClaimsOf(db, OldPlayer)).OobeEligible);
    }

    [Fact]
    public async Task EveryoneGrantDoesNotHoldBackTheDailyLoginOfAnExistingPlayer()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await Grant(db, OldPlayer, true);

        await TokenUtils.EnsureDailyLoginTokenQuery(OldPlayer, Today, true, 1_700_000_000 + 3600).ExecuteAsync(db);

        Assert.Single((await TokensOf(db, OldPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);
    }

    [Fact]
    public async Task RegrantDoesNotHoldBackTheDailyLoginOfAnExistingPlayer()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await ResetTutorial(db, OldPlayer);
        await Grant(db, OldPlayer);

        await TokenUtils.EnsureDailyLoginTokenQuery(OldPlayer, Today, true, 1_700_000_000 + 3600).ExecuteAsync(db);

        Assert.Single((await TokensOf(db, OldPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);
    }

    [Fact]
    public async Task ResetKeepsTheTokensThatAreNotTutorialTokens()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await Grant(db, OldPlayer, true);
        await new EarthDB.Query(true)
            .Get("tokens", OldPlayer, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                tokens.AddToken("11111111-1111-1111-1111-111111111111", new Tokens.DailyLoginToken(Today, ChallengesController.DailyLoginRewards(1), ChallengesController.DailyLoginChallengeIds[0]));
                return new EarthDB.Query(true).Update("tokens", OldPlayer, tokens);
            })
            .ExecuteAsync(db);

        await ResetTutorial(db, OldPlayer);

        Tokens.TokenWithId kept = Assert.Single((await TokensOf(db, OldPlayer)).GetTokens());
        Assert.IsType<Tokens.DailyLoginToken>(kept.Token);
    }

    [Fact]
    public async Task ResetGivesTheTutorialAgainToAnExistingPlayerEvenWithTheEveryoneSettingOff()
    {
        EarthDB db = Open();
        await SaveData(db, OldPlayer);
        await Grant(db, OldPlayer, true);
        foreach (Tokens.TokenWithId token in (await TokensOf(db, OldPlayer)).GetTokens())
        {
            await Redeem(db, OldPlayer, token.Id);
        }

        await Grant(db, OldPlayer, true);
        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());

        await ResetTutorial(db, OldPlayer);
        TokenClaims reset = await ClaimsOf(db, OldPlayer);
        Assert.Equal(0, reset.OobeVersion);
        Assert.Null(reset.OobeGrantedAtUtc);
        Assert.Empty(reset.OobeRedeemed);
        Assert.Empty((await TokensOf(db, OldPlayer)).GetTokens());

        await Grant(db, OldPlayer, false);
        Assert.Equal(2, (await TokensOf(db, OldPlayer)).GetTokens().Length);
        TokenClaims after = await ClaimsOf(db, OldPlayer);
        Assert.Equal(1, after.OobeVersion);
        Assert.False(after.OobeRegrant);

        await Grant(db, OldPlayer, false);
        Assert.Equal(2, (await TokensOf(db, OldPlayer)).GetTokens().Length);
    }

    [Fact]
    public async Task ResetBringsASkippedPlayerBackIntoTheTutorial()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);
        await new EarthDB.Query(true)
            .Get("tokenClaims", NewPlayer, typeof(TokenClaims))
            .Get("tokens", NewPlayer, typeof(Tokens))
            .Then(results =>
            {
                TokenClaims claims = results.Get<TokenClaims>("tokenClaims");
                Tokens tokens = results.Get<Tokens>("tokens");
                claims.SkipOobe();
                tokens.RemoveOobeTokens();
                return new EarthDB.Query(true).Update("tokenClaims", NewPlayer, claims).Update("tokens", NewPlayer, tokens);
            })
            .ExecuteAsync(db);

        await ResetTutorial(db, NewPlayer);
        await Grant(db, NewPlayer);

        Assert.Equal(2, (await TokensOf(db, NewPlayer)).GetTokens().Length);
        Assert.False((await ClaimsOf(db, NewPlayer)).OobeSkipped);
    }

    [Fact]
    public async Task EntriesWithItemsOutsideTheCatalogAreSkipped()
    {
        EarthDB db = Open();
        _data.Write("oobe/oobe-tokens.json", """
            {
              "tokens": [
                { "clientType": "oobe.permissions" },
                { "clientType": "oobe.permissions" },
                { "clientType": "oobe.adventure.tappable_reward", "items": { "00000000-0000-0000-0000-000000000000": 1 } },
                { "clientType": "oobe.adventure_crystal" }
              ]
            }
            """);
        Assert.Equal(3, _data.Load().OobeTokens.Tokens.Count);
        await MarkEligible(db, NewPlayer);

        await Grant(db, NewPlayer);

        Tokens.TokenWithId only = Assert.Single((await TokensOf(db, NewPlayer)).GetTokens());
        Assert.Equal(ClientTokenTypes.OobePermissions, ((Tokens.OobeToken)only.Token).ClientType);
    }

    [Fact]
    public async Task DailyLoginHoldBackEndsAfterFortyEightHours()
    {
        EarthDB db = Open();
        await MarkEligible(db, NewPlayer);
        await Grant(db, NewPlayer);

        long granted = 1_700_000_000;
        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, true, granted + 47 * 3600).ExecuteAsync(db);
        Assert.DoesNotContain((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);

        await TokenUtils.EnsureDailyLoginTokenQuery(NewPlayer, Today, true, granted + 49 * 3600).ExecuteAsync(db);
        Assert.Single((await TokensOf(db, NewPlayer)).GetTokens(), token => token.Token is Tokens.DailyLoginToken);
    }

    [Fact]
    public void UnknownClientTypeInTheDatabaseIsLeftOutInsteadOfFailingTheList()
    {
        Tokens tokens = new();
        tokens.AddToken("a", new Tokens.OobeToken("oobe.adventure_crystal", new DB.Models.Common.Rewards(0, 0, null, [], [], [])));
        tokens.AddToken("b", new Tokens.OobeToken(ClientTokenTypes.OobeJournal, new DB.Models.Common.Rewards(0, 0, null, [], [], [])));

        Tokens.TokenWithId served = Assert.Single(TokensController.ServedTokens(tokens, true));
        Assert.Equal("b", served.Id);
    }
}
