using Microsoft.Data.Sqlite;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using InstanceInfo = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceInfo;
using InstanceType = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceType;
using NonStackableItemInstance = Apace.DB.Models.Common.NonStackableItemInstance;

namespace Apace.Tests;

[Collection("Database")]
public sealed class AdventureChestBackpackTests : IDisposable
{
    private const string PlayerId = "0a1b2c3d4e5f6071";
    private const string GuestId = "1b2c3d4e5f607182";
    private const string CommonCrystal = "4f16a053-4929-263a-c91a-29663e29df76";
    private const string Cookie = "fd595ab4-a2c8-b278-caf7-91021fd32811";
    private const string WoodenAxe = "7f99f866-55e9-8c16-463d-33ec18ccf535";
    private const string TutorialTemplate = "42c2d6a1-23a0-5d0b-961f-2ae40335c84f";

    private readonly TempStaticData _data = new();
    private readonly EarthDB _earthDB;
    private readonly AdventureBackpacks _backpacks = new();
    private readonly string _instanceId = Guid.NewGuid().ToString();

    public AdventureChestBackpackTests()
    {
        AdventureChestRewardsTests.WriteCatalog(_data);
        WriteLoot("common", $$"""{ "id": "{{Cookie}}", "chance": 100, "min": 2, "max": 2 }, { "id": "{{WoodenAxe}}", "chance": 100 }""");
        _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    public void Dispose()
    {
        AdventureDeathLoss.ForgetInstance(_instanceId);
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    [Fact]
    public async Task ChestLootIsGrantedAtOnceButEntersTheBackpackOnRedeem()
    {
        await SeedAsync(PlayerId, (Cookie, 5));
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());

        Assert.NotNull(await BreakChestAsync([PlayerId]));

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(7, inventory.GetItemCount(Cookie));
        NonStackableItemInstance axe = Assert.Single(inventory.GetItemInstances(WoodenAxe));
        AssertEmpty(_backpacks.GetContents(_instanceId, PlayerId, inventory)!);

        var (tokenId, token) = Assert.Single(await GetAdventureTokensAsync(PlayerId));
        Assert.True(token.Delivered);
        Assert.Equal(_instanceId, token.InstanceId);
        Assert.Equal(new Dictionary<string, int?> { [Cookie] = 2, [WoodenAxe] = 1 }, token.Rewards.Items);
        Assert.Equal(
            [new Tokens.AdventureRewardToken.BackpackItem(Cookie, 2, null), new Tokens.AdventureRewardToken.BackpackItem(WoodenAxe, 1, axe.InstanceId)],
            token.Backpack);

        Assert.NotNull(await RedeemAsync(PlayerId, tokenId));

        inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(7, inventory.GetItemCount(Cookie));
        Inventory backpack = _backpacks.GetContents(_instanceId, PlayerId, inventory)!;
        Assert.Equal(2, backpack.GetItemCount(Cookie));
        Assert.Equal([axe.InstanceId], backpack.GetItemInstances(WoodenAxe).Select(instance => instance.InstanceId));
    }

    [Fact]
    public async Task RedeemingADeliveredTokenGivesNothingAgain()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);
        string tokenId = Assert.Single(await GetAdventureTokensAsync(PlayerId)).Id;

        Assert.NotNull(await RedeemAsync(PlayerId, tokenId));
        Assert.Null(await RedeemAsync(PlayerId, tokenId));

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(2, inventory.GetItemCount(Cookie));
        Assert.Single(inventory.GetItemInstances(WoodenAxe));
        Assert.Equal(2, _backpacks.GetContents(_instanceId, PlayerId, inventory)!.GetItemCount(Cookie));
        Assert.Empty(await GetAdventureTokensAsync(PlayerId));
    }

    [Fact]
    public async Task TwoChestsBeforeOneRedeemPutBothIntoTheBackpack()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());

        await BreakChestAsync([PlayerId]);
        await BreakChestAsync([PlayerId]);

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(4, inventory.GetItemCount(Cookie));
        string[] axes = [.. inventory.GetItemInstances(WoodenAxe).Select(instance => instance.InstanceId)];
        Assert.Equal(2, axes.Length);
        AssertEmpty(_backpacks.GetContents(_instanceId, PlayerId, inventory)!);
        var (tokenId, token) = Assert.Single(await GetAdventureTokensAsync(PlayerId));
        Assert.Equal(new Dictionary<string, int?> { [Cookie] = 4, [WoodenAxe] = 2 }, token.Rewards.Items);
        Assert.Equal(4, token.Backpack.Length);

        await RedeemAsync(PlayerId, tokenId);

        inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(4, inventory.GetItemCount(Cookie));
        Inventory backpack = _backpacks.GetContents(_instanceId, PlayerId, inventory)!;
        Assert.Equal(4, backpack.GetItemCount(Cookie));
        Assert.Equal(axes.Order(), backpack.GetItemInstances(WoodenAxe).Select(instance => instance.InstanceId).Order());
    }

    [Fact]
    public async Task RedeemingAfterTheAdventureEndedOnlyKeepsTheInventory()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);
        _backpacks.CloseInstance(_instanceId);

        Assert.NotNull(await RedeemAsync(PlayerId, Assert.Single(await GetAdventureTokensAsync(PlayerId)).Id));

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(2, inventory.GetItemCount(Cookie));
        Assert.Single(inventory.GetItemInstances(WoodenAxe));
        Assert.Null(_backpacks.GetContents(_instanceId, PlayerId, inventory));
    }

    [Fact]
    public async Task ADeliveredTokenFromBeforeTheBackpackListRedeemsWithoutAddingAnything()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await SeedAsync(PlayerId, (Cookie, 2));
        await new EarthDB.Query(true)
            .Get("tokens", PlayerId, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                tokens.AddToken("old", new Tokens.AdventureRewardToken(_instanceId, new Rewards().AddItem(Cookie, 2).ToDBRewardsModel(), true));
                return new EarthDB.Query(true).Update("tokens", PlayerId, tokens);
            })
            .ExecuteAsync(_earthDB);

        Assert.NotNull(await RedeemAsync(PlayerId, "old"));

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(2, inventory.GetItemCount(Cookie));
        AssertEmpty(_backpacks.GetContents(_instanceId, PlayerId, inventory)!);
    }

    [Fact]
    public async Task SurvivingKeepsTheLootExactlyOnce()
    {
        await SeedAsync(PlayerId, (Cookie, 1));
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);

        _backpacks.Close(_instanceId, PlayerId);
        foreach (var (id, _) in await GetAdventureTokensAsync(PlayerId))
        {
            await RedeemAsync(PlayerId, id);
        }

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(3, inventory.GetItemCount(Cookie));
        Assert.Single(inventory.GetItemInstances(WoodenAxe));
    }

    [Fact]
    public async Task DyingLosesTheChestLootLikeEverythingElseInTheBackpack()
    {
        await SeedAsync(PlayerId, (Cookie, 1));
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);
        await RedeemAllAsync(PlayerId);

        Inventory lost = await DieAsync(PlayerId, keepBackpack: false);

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(1, inventory.GetItemCount(Cookie));
        Assert.Empty(inventory.GetItemInstances(WoodenAxe));
        Assert.Equal(2, lost.GetItemCount(Cookie));
        Assert.Single(lost.GetItemInstances(WoodenAxe));
    }

    [Fact]
    public async Task DyingBeforeTheRedeemKeepsTheChestLootOutOfTheBackpack()
    {
        await SeedAsync(PlayerId, (Cookie, 1));
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);

        Inventory lost = await DieAsync(PlayerId, keepBackpack: false);
        await RedeemAllAsync(PlayerId);

        Assert.Empty(lost.StackableItems);
        Assert.Empty(lost.NonStackableItems);
        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(3, inventory.GetItemCount(Cookie));
        Assert.Single(inventory.GetItemInstances(WoodenAxe));
        AssertEmpty(_backpacks.GetContents(_instanceId, PlayerId, inventory)!);
    }

    [Fact]
    public async Task BackpackRetentionKeepsTheChestLootOnDeath()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);
        await RedeemAllAsync(PlayerId);

        Inventory lost = await DieAsync(PlayerId, keepBackpack: true);

        Assert.Empty(lost.StackableItems);
        Assert.Empty(lost.NonStackableItems);
        Assert.Equal(2, (await GetInventoryAsync(PlayerId)).GetItemCount(Cookie));
    }

    [Fact]
    public async Task ADeadPlayerGetsTheOldTokenInstead()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await DieAsync(PlayerId, keepBackpack: false);

        await BreakChestAsync([PlayerId]);

        Assert.Equal(0, (await GetInventoryAsync(PlayerId)).GetItemCount(Cookie));
        var (tokenId, token) = Assert.Single(await GetAdventureTokensAsync(PlayerId));
        Assert.False(token.Delivered);

        await RedeemAsync(PlayerId, tokenId);

        Assert.Equal(2, (await GetInventoryAsync(PlayerId)).GetItemCount(Cookie));
    }

    [Fact]
    public async Task APlayerWithoutAnOpenBackpackGetsTheOldToken()
    {
        await BreakChestAsync([PlayerId]);

        Assert.Equal(0, (await GetInventoryAsync(PlayerId)).GetItemCount(Cookie));
        var (tokenId, token) = Assert.Single(await GetAdventureTokensAsync(PlayerId));
        Assert.False(token.Delivered);

        await RedeemAsync(PlayerId, tokenId);

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(2, inventory.GetItemCount(Cookie));
        Assert.Single(inventory.GetItemInstances(WoodenAxe));
    }

    [Fact]
    public async Task DisconnectingMidAdventureKeepsTheDeliveredLootAndLaterChestsUseTheToken()
    {
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        await BreakChestAsync([PlayerId]);
        _backpacks.Close(_instanceId, PlayerId);

        await BreakChestAsync([PlayerId]);

        Assert.Equal(2, (await GetInventoryAsync(PlayerId)).GetItemCount(Cookie));
        var tokens = await GetAdventureTokensAsync(PlayerId);
        Assert.Equal(2, tokens.Length);
        Assert.Single(tokens, token => token.Token.Delivered);
        Assert.Single(tokens, token => !token.Token.Delivered);

        foreach (var (id, _) in tokens)
        {
            await RedeemAsync(PlayerId, id);
        }

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(4, inventory.GetItemCount(Cookie));
        Assert.Equal(2, inventory.GetItemInstances(WoodenAxe).Length);
    }

    [Fact]
    public async Task EveryPlayerGetsTheLootOnceInTheirOwnBackpack()
    {
        const string AwayId = "2c3d4e5f60718293";
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());
        _backpacks.Open(_instanceId, GuestId, new Hotbar());

        var loot = await AdventureChestRewards.RollAndShareAsync(_earthDB, _data.Load(), new Random(1), [PlayerId, GuestId, AwayId], _instanceId, "common", 1_000, null, _backpacks);

        Assert.Equal(3, loot.Count);
        foreach (string playerId in new[] { PlayerId, GuestId })
        {
            Inventory inventory = await GetInventoryAsync(playerId);
            Assert.Equal(2, inventory.GetItemCount(Cookie));
            NonStackableItemInstance axe = Assert.Single(inventory.GetItemInstances(WoodenAxe));
            foreach (var (id, token) in await GetAdventureTokensAsync(playerId))
            {
                Assert.True(token.Delivered);
                await RedeemAsync(playerId, id);
            }

            inventory = await GetInventoryAsync(playerId);
            Assert.Equal(2, inventory.GetItemCount(Cookie));
            Inventory backpack = _backpacks.GetContents(_instanceId, playerId, inventory)!;
            Assert.Equal(2, backpack.GetItemCount(Cookie));
            Assert.Equal([axe.InstanceId], backpack.GetItemInstances(WoodenAxe).Select(instance => instance.InstanceId));
        }

        Assert.Equal(0, (await GetInventoryAsync(AwayId)).GetItemCount(Cookie));
        Assert.False(Assert.Single(await GetAdventureTokensAsync(AwayId)).Token.Delivered);
    }

    [Fact]
    public async Task TheBackpackIsFoundWhateverTheCaseOfThePlayerId()
    {
        _backpacks.Open(_instanceId, PlayerId.ToUpperInvariant(), new Hotbar());

        await BreakChestAsync([PlayerId]);
        await RedeemAllAsync(PlayerId);

        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(2, inventory.GetItemCount(Cookie));
        Assert.Equal(2, _backpacks.GetContents(_instanceId, PlayerId.ToUpperInvariant(), inventory)!.GetItemCount(Cookie));
    }

    [Fact]
    public async Task TheTutorialChestGoesIntoTheBackpackAndIsNotLostOnDeath()
    {
        WriteLoot("tutorial", $$"""{ "id": "{{Cookie}}", "chance": 100, "min": 3, "max": 3 }""");
        _data.Write("adventures/tutorial/tutorial-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{TutorialTemplate}}", "weight": 10 } ] }""");
        StaticData.StaticData staticData = _data.Load();
        _backpacks.Open(_instanceId, PlayerId, new Hotbar());

        var loot = await AdventureChestRewards.RollAndShareAsync(_earthDB, staticData, new Random(1), [PlayerId], _instanceId, "COMMON", 1_000, TutorialTemplate, _backpacks);

        Assert.Equal(new Dictionary<string, int> { [Cookie] = 3 }, loot[PlayerId]);
        await RedeemAllAsync(PlayerId);
        Assert.False(AdventureDeathLoss.LosesItems(staticData, new InstanceInfo(InstanceType.PLAYER_ADVENTURE, _instanceId, PlayerId, "adventure", TutorialTemplate, "127.0.0.1", 19132, true, false)));
        Inventory inventory = await GetInventoryAsync(PlayerId);
        Assert.Equal(3, inventory.GetItemCount(Cookie));
        Assert.Equal(3, _backpacks.GetContents(_instanceId, PlayerId, inventory)!.GetItemCount(Cookie));
    }

    [Fact]
    public void TheDeliveredMarkSurvivesTheDatabaseAndOldTokensAreUndelivered()
    {
        var tokens = new Tokens();
        Tokens.AdventureRewardToken.BackpackItem[] backpack = [new(Cookie, 2, null), new(WoodenAxe, 1, "axe-1")];
        tokens.AddToken("a", new Tokens.AdventureRewardToken("instance-a", new Rewards().AddItem(Cookie, 2).ToDBRewardsModel(), true, backpack));

        Tokens read = Json.Deserialize<Tokens>(Json.Serialize(tokens))!;
        Tokens old = Json.Deserialize<Tokens>($$"""{ "tokens": { "b": { "type": "ADVENTURE_REWARD", "instanceId": "instance-b", "rewards": { "rubies": 0, "experiencePoints": 0, "level": null, "items": { "{{Cookie}}": 2 }, "buildplates": [], "challenges": [] } } } }""")!;
        Tokens delivered = Json.Deserialize<Tokens>($$"""{ "tokens": { "c": { "type": "ADVENTURE_REWARD", "instanceId": "instance-c", "delivered": true, "rewards": { "rubies": 0, "experiencePoints": 0, "level": null, "items": { "{{Cookie}}": 2 }, "buildplates": [], "challenges": [] } } } }""")!;

        var readToken = Assert.IsType<Tokens.AdventureRewardToken>(Assert.Single(read.GetTokens()).Token);
        Assert.True(readToken.Delivered);
        Assert.Equal(backpack, readToken.Backpack);
        var oldToken = Assert.IsType<Tokens.AdventureRewardToken>(Assert.Single(old.GetTokens()).Token);
        Assert.False(oldToken.Delivered);
        Assert.Empty(oldToken.Backpack);
        var deliveredToken = Assert.IsType<Tokens.AdventureRewardToken>(Assert.Single(delivered.GetTokens()).Token);
        Assert.True(deliveredToken.Delivered);
        Assert.Empty(deliveredToken.Backpack);
    }

    private Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>> BreakChestAsync(IReadOnlyList<string> playerIds)
        => AdventureChestRewards.RollAndShareAsync(_earthDB, _data.Load(), new Random(1), playerIds, _instanceId, "common", 1_000, null, _backpacks);

    private async Task<Inventory> DieAsync(string playerId, bool keepBackpack)
    {
        AdventureDeathLoss.MarkDead(_instanceId, playerId);
        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", playerId, typeof(Inventory))
            .Get("hotbar", playerId, typeof(Hotbar))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                Hotbar hotbar = results1.Get<Hotbar>("hotbar");
                Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, _backpacks.GetContents(_instanceId, playerId, inventory)!, false, keepBackpack);
                return new EarthDB.Query(true)
                    .Update("inventory", playerId, inventory)
                    .Update("hotbar", playerId, hotbar)
                    .Extra("lost", lost);
            })
            .ExecuteAsync(_earthDB);
        _backpacks.Empty(_instanceId, playerId);
        return (Inventory)results.GetExtra("lost");
    }

    private async Task<Tokens.Token?> RedeemAsync(string playerId, string tokenId)
        => (await TokenUtils.RedeemTokenAsync(_earthDB, _data.Load(), _backpacks, playerId, tokenId, 1_000)).Token;

    private async Task RedeemAllAsync(string playerId)
    {
        foreach (var (id, _) in await GetAdventureTokensAsync(playerId))
        {
            await RedeemAsync(playerId, id);
        }
    }

    private static void AssertEmpty(Inventory inventory)
    {
        Assert.Empty(inventory.StackableItems);
        Assert.Empty(inventory.NonStackableItems);
    }

    private async Task SeedAsync(string playerId, params (string ItemId, int Count)[] items)
        => await new EarthDB.Query(true)
            .Get("inventory", playerId, typeof(Inventory))
            .Then(results =>
            {
                Inventory inventory = results.Get<Inventory>("inventory");
                foreach (var (itemId, count) in items)
                {
                    inventory.AddItems(itemId, count);
                }

                return new EarthDB.Query(true).Update("inventory", playerId, inventory);
            })
            .ExecuteAsync(_earthDB);

    private void WriteLoot(string rarity, string items)
        => _data.Write($"adventures/{rarity}/{rarity}-loot.json", $$"""{ "items": [ {{items}} ] }""");

    private async Task<Inventory> GetInventoryAsync(string playerId)
        => (await new EarthDB.Query(false).Get("inventory", playerId, typeof(Inventory)).ExecuteAsync(_earthDB)).Get<Inventory>("inventory");

    private async Task<(string Id, Tokens.AdventureRewardToken Token)[]> GetAdventureTokensAsync(string playerId)
        => [.. (await new EarthDB.Query(false).Get("tokens", playerId, typeof(Tokens)).ExecuteAsync(_earthDB)).Get<Tokens>("tokens").GetTokens()
            .Where(token => token.Token is Tokens.AdventureRewardToken)
            .Select(token => (token.Id, (Tokens.AdventureRewardToken)token.Token))];
}
