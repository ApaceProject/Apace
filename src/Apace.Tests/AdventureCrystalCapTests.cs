using System.Text.Json;
using Microsoft.Data.Sqlite;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.Tests;

[Collection(AdventureCrystalCapCollection.Name)]
public sealed class AdventureCrystalCapTests : IDisposable
{
    private const string PlayerId = "0a1b2c3d4e5f6071";
    private const string CommonCrystal = "4f16a053-4929-263a-c91a-29663e29df76";
    private const string RareCrystal = "d0b2a4c1-3f55-4a1b-9c3e-7a6e0f1d2b84";
    private const string Cookie = "fd595ab4-a2c8-b278-caf7-91021fd32811";
    private const string WoodenAxe = "7f99f866-55e9-8c16-463d-33ec18ccf535";

    private readonly TempStaticData _data = new();
    private readonly EarthDB _earthDB;

    public AdventureCrystalCapTests()
    {
        AdventureCrystals.Enabled = true;
        WriteCatalog(_data);
        _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    public void Dispose()
    {
        AdventureCrystals.Enabled = false;
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    [Fact]
    public void CapIsTheValueTheClientIsTold()
    {
        var response = new EnvironmentSettingsController().Settings();

        using JsonDocument document = JsonDocument.Parse(response.ResponseContent!);
        Assert.True(TryFindProperty(document.RootElement, "crystalslotcap", out JsonElement cap));
        Assert.Equal(3, cap.GetInt32());
    }

    private static bool TryFindProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name == name)
                {
                    value = property.Value;
                    return true;
                }

                if (TryFindProperty(property.Value, name, out value))
                {
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    [Fact]
    public async Task GrantBelowCapIsKept()
    {
        await SeedAsync((CommonCrystal, 2));

        Rewards rewards = new Rewards().AddItem(CommonCrystal, 1);
        await RedeemAsync(rewards);

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Equal(1, Assert.Single(rewards.ToApiResponse().Inventory).Amount);
    }

    [Fact]
    public async Task QuantityIsClampedToTheRoomLeft()
    {
        await SeedAsync((CommonCrystal, 1));

        Rewards rewards = new Rewards().AddItem(CommonCrystal, 5);
        await RedeemAsync(rewards);

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Equal(2, Assert.Single(rewards.ToApiResponse().Inventory).Amount);
    }

    [Fact]
    public async Task GrantAtCapIsDroppedFromInventoryAndResponse()
    {
        await SeedAsync((CommonCrystal, 3));

        Rewards rewards = new Rewards().AddItem(CommonCrystal, 1);
        await RedeemAsync(rewards);

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Empty(rewards.ToApiResponse().Inventory);
    }

    [Fact]
    public async Task HoldingsAboveCapAreKeptAndNotIncreased()
    {
        await SeedAsync((CommonCrystal, 5));

        await RedeemAsync(new Rewards().AddItem(CommonCrystal, 2));

        Assert.Equal(5, await CountAsync(CommonCrystal));
    }

    [Fact]
    public void TrimCutsCrystalStacksDownToTheCap()
    {
        var inventory = new Inventory();
        inventory.AddItems(CommonCrystal, 39);
        inventory.AddItems(RareCrystal, 2);
        inventory.AddItems(Cookie, 50);

        Assert.True(AdventureCrystals.Trim(inventory, _data.Load().Catalog.ItemsCatalog));

        Assert.Equal(3, inventory.GetItemCount(CommonCrystal));
        Assert.Equal(2, inventory.GetItemCount(RareCrystal));
        Assert.Equal(50, inventory.GetItemCount(Cookie));
    }

    [Fact]
    public void AddAndTrimReportsOnlyWhatWasKept()
    {
        Apace.StaticData.Catalog.ItemsCatalogR catalog = _data.Load().Catalog.ItemsCatalog;
        var inventory = new Inventory();
        inventory.AddItems(CommonCrystal, 2);

        Assert.Equal(1, AdventureCrystals.AddAndTrim(inventory, CommonCrystal, 4, catalog));
        Assert.Equal(0, AdventureCrystals.AddAndTrim(inventory, CommonCrystal, 1, catalog));
        Assert.Equal(3, inventory.GetItemCount(CommonCrystal));
        Assert.Equal(5, AdventureCrystals.AddAndTrim(inventory, Cookie, 5, catalog));
    }

    [Fact]
    public void ADiscardedCrystalPickupDoesNotCostAnOwnedCrystalOnDeath()
    {
        Apace.StaticData.Catalog.ItemsCatalogR catalog = _data.Load().Catalog.ItemsCatalog;
        const string instanceId = "c7b2e0b4-8f0e-4d2b-9f39-2d9b1f2b6a11";
        const string playerId = "6bd8769afeba7d52";
        var inventory = new Inventory();
        inventory.AddItems(CommonCrystal, 3);
        var backpacks = new AdventureBackpacks();
        backpacks.Open(instanceId, playerId, new Hotbar());

        int kept = AdventureCrystals.AddAndTrim(inventory, CommonCrystal, 1, catalog);
        backpacks.Add(instanceId, playerId, CommonCrystal, kept, null);
        AdventureDeathLoss.Apply(inventory, new Hotbar(), backpacks.GetContents(instanceId, playerId, inventory)!, false, false);

        Assert.Equal(3, inventory.GetItemCount(CommonCrystal));
    }

    [Fact]
    public async Task TheKeptCountSurvivesAJournalUnlockToken()
    {
        const string playerId = "6bd8769afeba7d52";

        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", playerId, typeof(Inventory))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                int kept = AdventureCrystals.AddAndTrim(inventory, Cookie, 2, _data.Load().Catalog.ItemsCatalog);
                return new EarthDB.Query(true)
                    .Update("inventory", playerId, inventory)
                    .Extra("kept", kept)
                    .Then(TokenUtils.AddToken(playerId, new Tokens.JournalItemUnlockedToken(Cookie)), false);
            })
            .ExecuteAsync(_earthDB);

        Assert.Equal(2, (int)results.GetExtra("kept"));
    }

    [Fact]
    public void TrimReportsNothingWhenEveryStackFits()
    {
        var inventory = new Inventory();
        inventory.AddItems(CommonCrystal, 3);
        inventory.AddItems(Cookie, 50);

        Assert.False(AdventureCrystals.Trim(inventory, _data.Load().Catalog.ItemsCatalog));

        Assert.Equal(3, inventory.GetItemCount(CommonCrystal));
    }

    [Fact]
    public async Task NothingIsCappedWhenTheOptionIsOff()
    {
        AdventureCrystals.Enabled = false;

        var inventory = new Inventory();
        inventory.AddItems(CommonCrystal, 39);
        Assert.False(AdventureCrystals.Trim(inventory, _data.Load().Catalog.ItemsCatalog));
        Assert.Equal(39, inventory.GetItemCount(CommonCrystal));

        await RedeemAsync(new Rewards().AddItem(CommonCrystal, 5));
        await RedeemAsync(new Rewards().AddItem(CommonCrystal, 5));

        Assert.Equal(10, await CountAsync(CommonCrystal));
    }

    [Fact]
    public async Task GrandfatheredPlayerGetsRoomAgainBelowCap()
    {
        await SeedAsync((CommonCrystal, 5));
        await TakeAsync(CommonCrystal, 3);

        await RedeemAsync(new Rewards().AddItem(CommonCrystal, 4));

        Assert.Equal(3, await CountAsync(CommonCrystal));
    }

    [Fact]
    public async Task CapIsPerCrystalType()
    {
        await SeedAsync((CommonCrystal, 3));

        await RedeemAsync(new Rewards().AddItem(RareCrystal, 1));

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Equal(1, await CountAsync(RareCrystal));
    }

    [Fact]
    public async Task OtherItemsAndRewardsAreUnaffected()
    {
        await SeedAsync((CommonCrystal, 3), (Cookie, 64));

        Rewards rewards = new Rewards()
            .AddItem(CommonCrystal, 1)
            .AddItem(Cookie, 10)
            .AddItem(WoodenAxe, 2)
            .AddRubies(5)
            .AddExperiencePoints(7);
        await RedeemAsync(rewards);

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Equal(74, await CountAsync(Cookie));
        Assert.Equal(2, (await GetInventoryAsync()).GetItemInstances(WoodenAxe).Length);
        Assert.Equal(5, rewards.ToApiResponse().Rubies);
        Assert.Equal(7, rewards.ToApiResponse().ExperiencePoints);
        Assert.Equal(2, rewards.ToApiResponse().Inventory.Length);
    }

    [Fact]
    public async Task LevelUpTokenIsCapped()
    {
        await SeedAsync((RareCrystal, 3));

        await RedeemTokenAsync(new Tokens.LevelUpToken(11, new Rewards().AddItem(RareCrystal, 1).ToDBRewardsModel()));

        Assert.Equal(3, await CountAsync(RareCrystal));
    }

    [Fact]
    public async Task OobeCrystalTokenIsCapped()
    {
        await SeedAsync((CommonCrystal, 3));

        await RedeemTokenAsync(new Tokens.OobeAdventureCrystalToken(CommonCrystal, new Rewards().AddItem(CommonCrystal, 1).ToDBRewardsModel()));

        Assert.Equal(3, await CountAsync(CommonCrystal));
    }

    [Fact]
    public async Task AdventureRewardTokenIsCapped()
    {
        await SeedAsync((CommonCrystal, 2), (Cookie, 1));

        await RedeemTokenAsync(new Tokens.AdventureRewardToken("instance-a", new Rewards().AddItem(CommonCrystal, 4).AddItem(Cookie, 2).ToDBRewardsModel()));

        Assert.Equal(3, await CountAsync(CommonCrystal));
        Assert.Equal(3, await CountAsync(Cookie));
    }

    [Fact]
    public async Task DailyLoginTokenIsCapped()
    {
        await SeedAsync((CommonCrystal, 3));

        await RedeemTokenAsync(new Tokens.DailyLoginToken("2026-11-28", new Rewards().AddItem(CommonCrystal, 1).ToDBRewardsModel(), "daily-login-1"));

        Assert.Equal(3, await CountAsync(CommonCrystal));
    }

    [Fact]
    public async Task ActivityLogEntryListsOnlyWhatWasGranted()
    {
        await SeedAsync((CommonCrystal, 3));

        await RedeemTokenAsync(new Tokens.DailyLoginToken("2026-11-28", new Rewards().AddItem(CommonCrystal, 1).AddItem(Cookie, 2).ToDBRewardsModel(), ChallengesController.DailyLoginChallengeIds[0]));

        ActivityLog log = (await new EarthDB.Query(false).Get("activityLog", PlayerId, typeof(ActivityLog)).ExecuteAsync(_earthDB)).Get<ActivityLog>("activityLog");
        var entry = Assert.IsType<ActivityLog.ChallengeCompletedEntry>(Assert.Single(log.Entries));
        Assert.Equal(new Dictionary<string, int?> { [Cookie] = 2 }, entry.Rewards.Items);
    }

    [Fact]
    public void BackpackReturnIsNotCapped()
    {
        var owned = new Inventory();
        owned.AddItems(CommonCrystal, 5);
        var hotbar = new Hotbar();
        hotbar.Items[0] = new Hotbar.Item(CommonCrystal, 5, null);
        var backpacks = new AdventureBackpacks();
        backpacks.Open("instance-a", PlayerId, hotbar);

        Inventory contents = backpacks.GetContents("instance-a", PlayerId, owned)!;

        Assert.Equal(5, contents.GetItemCount(CommonCrystal));
    }

    [Fact]
    public async Task ChestRollSkipsCrystalAtCap()
    {
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }, { "id": "{{Cookie}}", "chance": 100, "min": 2, "max": 2 }""");
        await SeedAsync((CommonCrystal, 3));

        IReadOnlyDictionary<string, int>? items = await RollAsync("instance-a", "common");

        Assert.Equal(new Dictionary<string, int> { [Cookie] = 2 }, items);
        var (_, token) = Assert.Single(await GetAdventureTokensAsync());
        Assert.Equal(new Dictionary<string, int?> { [Cookie] = 2 }, token.Rewards.Items);
    }

    [Fact]
    public async Task ChestRollKeepsCrystalWithRoom()
    {
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }""");
        await SeedAsync((CommonCrystal, 2));

        IReadOnlyDictionary<string, int>? items = await RollAsync("instance-a", "common");

        Assert.Equal(new Dictionary<string, int> { [CommonCrystal] = 1 }, items);
    }

    [Fact]
    public async Task ChestRollCountsCrystalsAlreadyPendingInTheInstance()
    {
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }, { "id": "{{Cookie}}", "chance": 100 }""");
        await SeedAsync((CommonCrystal, 2));

        Assert.NotNull(await RollAsync("instance-a", "common"));
        IReadOnlyDictionary<string, int>? second = await RollAsync("instance-a", "common");

        Assert.Equal(new Dictionary<string, int> { [Cookie] = 1 }, second);
        var (_, token) = Assert.Single(await GetAdventureTokensAsync());
        Assert.Equal(new Dictionary<string, int?> { [CommonCrystal] = 1, [Cookie] = 2 }, token.Rewards.Items);
    }

    [Fact]
    public async Task ChestWithOnlyAFullCrystalIsAnEmptyChest()
    {
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }""");
        await SeedAsync((CommonCrystal, 3));

        IReadOnlyDictionary<string, int>? items = await RollAsync("instance-a", "common");

        Assert.NotNull(items);
        Assert.Empty(items);
        Assert.Empty(await GetAdventureTokensAsync());
        Assert.True(await AdventureChestRewards.GiveAsync(_earthDB, _data.Load(), new Random(1), PlayerId, "instance-b", "common", 1_000));
    }

    [Fact]
    public async Task ChestRollCountsCrystalsPendingInOtherInstances()
    {
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }""");
        await SeedAsync((CommonCrystal, 2));

        Assert.NotNull(await RollAsync("instance-a", "common"));
        IReadOnlyDictionary<string, int>? second = await RollAsync("instance-b", "common");

        Assert.NotNull(second);
        Assert.Empty(second);
        Assert.Single(await GetAdventureTokensAsync());
    }

    [Fact]
    public async Task OnlyUndeliveredTokensHoldCrystalSlots()
    {
        string instanceId = Guid.NewGuid().ToString();
        var backpacks = new AdventureBackpacks();
        WriteLoot("common", $$"""{ "id": "{{CommonCrystal}}", "chance": 100, "group": "crystal" }""");
        await AdventureChestRewards.GiveAsync(_earthDB, _data.Load(), new Random(1), PlayerId, "elsewhere", "common", 1_000);
        backpacks.Open(instanceId, PlayerId, new Hotbar());

        for (int chest = 0; chest < 3; chest++)
        {
            await AdventureChestRewards.RollAndShareAsync(_earthDB, _data.Load(), new Random(1), [PlayerId], instanceId, "common", 1_000, null, backpacks);
        }

        Assert.Equal(2, await CountAsync(CommonCrystal));
        var tokens = await GetAdventureTokensAsync();
        Assert.Equal(2, tokens.Single(token => token.Token.Delivered).Token.Rewards.Items[CommonCrystal]);

        foreach (var (_, token) in tokens)
        {
            await RedeemTokenAsync(token);
        }

        Assert.Equal(AdventureCrystals.SlotCap, await CountAsync(CommonCrystal));
    }

    private Task<IReadOnlyDictionary<string, int>?> RollAsync(string instanceId, string rarity)
        => AdventureChestRewards.RollAndGiveAsync(_earthDB, _data.Load(), new Random(1), PlayerId, instanceId, rarity, 1_000);

    private Task RedeemAsync(Rewards rewards)
        => rewards.ToRedeemQuery(PlayerId, 1_000, _data.Load()).ExecuteAsync(_earthDB);

    private async Task RedeemTokenAsync(Tokens.Token token)
        => await TokenUtils.DoActionsOnRedeemedToken(token, PlayerId, 1_000, _data.Load()).ExecuteAsync(_earthDB);

    private async Task SeedAsync(params (string Id, int Count)[] items)
    {
        await new EarthDB.Query(true)
            .Get("inventory", PlayerId, typeof(Inventory))
            .Then(results =>
            {
                Inventory inventory = results.Get<Inventory>("inventory");
                foreach ((string id, int count) in items)
                {
                    inventory.AddItems(id, count);
                }

                return new EarthDB.Query(true).Update("inventory", PlayerId, inventory);
            }, false)
            .ExecuteAsync(_earthDB);
    }

    private async Task TakeAsync(string id, int count)
    {
        await new EarthDB.Query(true)
            .Get("inventory", PlayerId, typeof(Inventory))
            .Then(results =>
            {
                Inventory inventory = results.Get<Inventory>("inventory");
                inventory.TakeItems(id, count);
                return new EarthDB.Query(true).Update("inventory", PlayerId, inventory);
            }, false)
            .ExecuteAsync(_earthDB);
    }

    private async Task<int> CountAsync(string id)
        => (await GetInventoryAsync()).GetItemCount(id);

    private async Task<Inventory> GetInventoryAsync()
        => (await new EarthDB.Query(false).Get("inventory", PlayerId, typeof(Inventory)).ExecuteAsync(_earthDB)).Get<Inventory>("inventory");

    private async Task<(string Id, Tokens.AdventureRewardToken Token)[]> GetAdventureTokensAsync()
        => [.. (await new EarthDB.Query(false).Get("tokens", PlayerId, typeof(Tokens)).ExecuteAsync(_earthDB)).Get<Tokens>("tokens").GetTokens()
            .Where(token => token.Token is Tokens.AdventureRewardToken)
            .Select(token => (token.Id, (Tokens.AdventureRewardToken)token.Token))];

    private void WriteLoot(string rarity, string items)
        => _data.Write($"adventures/{rarity}/{rarity}-loot.json", $$"""{ "items": [ {{items}} ] }""");

    private static string Crystal(string id, string name, string rarity)
        => $$$"""{"id": "{{{id}}}", "name": "{{{name}}}", "aux": 0, "stackable": true, "type": "ADVENTURE_SCROLL", "category": "ITEMS", "rarity": "{{{rarity}}}", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}""";

    private static void WriteCatalog(TempStaticData data)
    {
        string cookie = $$$"""{"id": "{{{Cookie}}}", "name": "cookie", "aux": 0, "stackable": true, "type": "BOOST", "category": "EQUIPMENT", "rarity": "UNCOMMON", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": {"heal": 4, "returnItemId": null}, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": {"name": "cookie", "level": null, "type": "INVENTORY_ITEM", "canBeRemoved": false, "duration": 0, "triggeredOnDeath": false, "effects": [{"type": "HEALING", "value": 4, "applicableItemIds": [], "activation": "INSTANT"}]}, "journalEntry": {"group": "food", "order": 357, "biome": "NONE", "behavior": "NONE", "sound": null}, "experience": {"tappable": 1, "encounter": 0, "crafting": 0, "journal": 0}}""";
        string axe = $$$"""{"id": "{{{WoodenAxe}}}", "name": "wooden_axe", "aux": 0, "stackable": false, "type": "TOOL", "category": "EQUIPMENT", "rarity": "COMMON", "useType": "DESTROY", "alternativeUseType": "BUILD", "blockInfo": null, "toolInfo": {"blockDamage": 2, "mobDamage": 4, "maxWear": 528, "efficiencyCategory": "axe"}, "consumeInfo": null, "fuelInfo": {"burnTime": 30, "heatPerSecond": 50}, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": {"group": "wooden tools", "order": 271, "biome": "NONE", "behavior": "NONE", "sound": null}, "experience": {"tappable": 10, "encounter": 0, "crafting": 0, "journal": 0}}""";
        data.Write("catalog/items.json", "[" + string.Join(",\n", Crystal(CommonCrystal, "adventure_crystal_common", "COMMON"), Crystal(RareCrystal, "adventure_crystal_rare", "RARE"), cookie, axe) + "]");
        data.Write("catalog/itemEfficiencyCategories.json", "[]");
        data.Write("catalog/itemJournalGroups.json", "[]");
        data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
    }
}
