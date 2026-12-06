using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.Data.Sqlite;
using ApiToken = Apace.ApiServer.Types.Common.Token;

namespace Apace.Tests;

[Collection(AdventureCrystalCapCollection.Name)]
public sealed class OobeCrystalTests : IDisposable
{
    private const string Player = "6bd8769afeba7d52";
    private const string Shovel = "b6dd1cb9-cd05-4a90-ba32-7b18246dd5f1";
    private const string CommonCrystal = "4f16a053-4929-263a-c91a-29663e29df76";
    private const string TutorialCrystalId = "b46ac8e2-6a31-5fb4-2217-cf9ff019d05c";
    private const string TutorialWorldTemplate = "42c2d6a1-23a0-5d0b-961f-2ae40335c84f";
    private const string Birch = "299f2c37-ddb8-a165-1b62-42a2100ef3b9";
    private const string OtherCommon = "5796a1ba-4a48-5241-9d36-ef149b1c491f";
    private const string Cluck = "e6e84ab3-7374-3445-e57a-14457f0aa51c";

    private readonly TempStaticData _data = new();
    private EarthDB? _earthDB;

    public OobeCrystalTests()
    {
        AdventureCrystals.Enabled = true;
    }

    public void Dispose()
    {
        AdventureCrystals.Enabled = false;
        _earthDB?.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private static string Item(string id, string name, string type, string rarity, bool stackable)
        => $$$"""{"id": "{{{id}}}", "name": "{{{name}}}", "aux": 0, "stackable": {{{stackable.ToString().ToLowerInvariant()}}}, "type": "{{{type}}}", "category": "ITEMS", "rarity": "{{{rarity}}}", "useType": "CONSUME", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}""";

    private EarthDB Open(string crystalTemplate = Birch, string crystalItem = TutorialCrystalId)
    {
        _data.Write("catalog/items.json", $"[{Item(Shovel, "wooden_shovel", "TOOL", "COMMON", false)},{Item(CommonCrystal, "adventure_crystal_common", "ADVENTURE_SCROLL", "COMMON", true)},{Item(TutorialCrystalId, "adventure_crystal_oobe", "ADVENTURE_SCROLL", "OOBE", true)}]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("adventures/common/common-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{Birch}}", "weight": 10 }, { "templateId": "{{OtherCommon}}", "weight": 10 } ] }""");
        _data.Write("adventures/oobe/oobe-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{Cluck}}", "weight": 10 } ] }""");
        _data.Write("oobe/oobe-tokens.json", $$"""
            {
              "tokens": [
                { "clientType": "oobe.permissions" },
                { "clientType": "oobe.adventure.tappable_reward", "items": { "{{Shovel}}": 1 } },
                { "clientType": "oobe.adventure.spawn_crystal", "itemsOnGrant": { "{{crystalItem}}": 1 } }
              ],
              "crystalAdventure": { "templateId": "{{crystalTemplate}}", "folder": "common", "rarity": "COMMON" }
            }
            """);
        return _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    private Task<EarthDB.Results> Grant(EarthDB db, bool forEveryone = false)
        => TokenUtils.EnsureOobeTokensQuery(Player, _data.Load(), 1_700_000_000, forEveryone).ExecuteAsync(db);

    private static Task<EarthDB.Results> MarkEligible(EarthDB db)
        => TokenUtils.MarkOobeEligibleQuery(Player).ExecuteAsync(db);

    private static async Task<Tokens> TokensOf(EarthDB db)
        => (await new EarthDB.Query(false).Get("tokens", Player, typeof(Tokens)).ExecuteAsync(db)).Get<Tokens>("tokens");

    private static async Task<Inventory> InventoryOf(EarthDB db)
        => (await new EarthDB.Query(false).Get("inventory", Player, typeof(Inventory)).ExecuteAsync(db)).Get<Inventory>("inventory");

    private static async Task<TokenClaims> ClaimsOf(EarthDB db)
        => (await new EarthDB.Query(false).Get("tokenClaims", Player, typeof(TokenClaims)).ExecuteAsync(db)).Get<TokenClaims>("tokenClaims");

    private static Task<EarthDB.Results> Seed(EarthDB db, string itemId, int count)
        => new EarthDB.Query(true)
            .Get("inventory", Player, typeof(Inventory))
            .Then(results =>
            {
                Inventory inventory = results.Get<Inventory>("inventory");
                inventory.AddItems(itemId, count);
                return new EarthDB.Query(true).Update("inventory", Player, inventory);
            }, false)
            .ExecuteAsync(db);

    private Task<EarthDB.Results> Redeem(EarthDB db, string tokenId)
        => new EarthDB.Query(true)
            .Get("tokens", Player, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                Tokens.Token removed = tokens.RemoveToken(tokenId)!;
                return new EarthDB.Query(true)
                    .Update("tokens", Player, tokens)
                    .Then(TokenUtils.DoActionsOnRedeemedToken(removed, Player, 1_700_000_000_000, _data.Load()), false);
            })
            .ExecuteAsync(db);

    private static Tokens.TokenWithId SpawnCrystalToken(Tokens tokens)
        => tokens.GetTokens().Single(token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeSpawnCrystal });

    private StaticData.Catalog.ItemsCatalogR.Item CatalogItem(string id)
        => _data.Load().Catalog.ItemsCatalog.GetItem(id)!;

    [Fact]
    public async Task GrantAddsTheCrystalStepAndPutsTheTutorialCrystalInTheInventory()
    {
        EarthDB db = Open();
        await MarkEligible(db);

        await Grant(db);

        Tokens tokens = await TokensOf(db);
        Assert.Equal(3, tokens.GetTokens().Length);
        ApiToken served = TokensController.TokenToApiResponse(SpawnCrystalToken(tokens).Token);
        Assert.Equal(ApiToken.Type.OOBE_SPAWN_CRYSTAL, served.ClientType);
        Assert.Equal("oobe.adventure.spawn_crystal", Json.Serialize(served.ClientType).Trim('"'));
        Assert.Equal(0x0525918cu, ClientTokenTypes.Fnv1a32("oobe.adventure.spawn_crystal"));
        Assert.Equal(ApiToken.LifetimeE.PERSISTENT, served.Lifetime);
        Assert.Empty(served.Rewards.Inventory);
        Assert.Contains(SpawnCrystalToken(tokens).Id, TokensController.ServedTokens(tokens, true).Select(token => token.Id));
        Assert.DoesNotContain(SpawnCrystalToken(tokens).Id, TokensController.ServedTokens(tokens, false).Select(token => token.Id));

        Inventory inventory = await InventoryOf(db);
        Assert.Equal(1, inventory.GetItemCount(TutorialCrystalId));
        Assert.Equal(0, inventory.GetItemCount(Shovel));

        await Grant(db);
        Assert.Equal(1, (await InventoryOf(db)).GetItemCount(TutorialCrystalId));
        Assert.Equal(3, (await TokensOf(db)).GetTokens().Length);
    }

    [Fact]
    public async Task RedeemingTheCrystalStepRecordsItAndPaysNothing()
    {
        EarthDB db = Open();
        await MarkEligible(db);
        await Grant(db);

        await Redeem(db, SpawnCrystalToken(await TokensOf(db)).Id);

        Assert.Equal(2, (await TokensOf(db)).GetTokens().Length);
        Assert.Equal([ClientTokenTypes.OobeSpawnCrystal], (await ClaimsOf(db)).OobeRedeemed);
        Assert.Equal(1, (await InventoryOf(db)).GetItemCount(TutorialCrystalId));
    }

    [Fact]
    public async Task CommonCrystalsAtTheCapDoNotBlockTheTutorialCrystal()
    {
        EarthDB db = Open();
        await Seed(db, CommonCrystal, AdventureCrystals.SlotCap);

        await Grant(db, forEveryone: true);

        Inventory inventory = await InventoryOf(db);
        Assert.Equal(1, inventory.GetItemCount(TutorialCrystalId));
        Assert.Equal(AdventureCrystals.SlotCap, inventory.GetItemCount(CommonCrystal));
    }

    [Fact]
    public async Task TutorialCrystalsAreCappedOnTheirOwnAndTheTokensStillCome()
    {
        EarthDB db = Open();
        await Seed(db, TutorialCrystalId, AdventureCrystals.SlotCap);

        await Grant(db, forEveryone: true);

        Assert.Equal(AdventureCrystals.SlotCap, (await InventoryOf(db)).GetItemCount(TutorialCrystalId));
        Assert.Equal(3, (await TokensOf(db)).GetTokens().Length);
    }

    [Fact]
    public async Task UnknownCrystalIdSkipsOnlyTheCrystalStep()
    {
        EarthDB db = Open(crystalItem: "00000000-0000-0000-0000-000000000000");
        await MarkEligible(db);

        await Grant(db);

        Tokens tokens = await TokensOf(db);
        Assert.Equal(2, tokens.GetTokens().Length);
        Assert.DoesNotContain(tokens.GetTokens(), token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeSpawnCrystal });
        Assert.Equal(0, (await InventoryOf(db)).GetItemCount(TutorialCrystalId));
    }

    [Fact]
    public void TutorialCrystalOpensTheConfiguredAdventureAsACommonOne()
    {
        Open();

        TutorialCrystal.Activation? activation = TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), true, _data.Load(), new Random(1));

        Assert.NotNull(activation);
        Assert.Equal(Birch, activation.TemplateId);
        Assert.Equal("COMMON", activation.Rarity);
    }

    [Fact]
    public void ATutorialCrystalLeftOverAfterTheTutorialAdventureOpensACommonAdventure()
    {
        Open(crystalTemplate: Cluck);

        for (int seed = 0; seed < 20; seed++)
        {
            TutorialCrystal.Activation? activation = TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), true, _data.Load(), new Random(seed), tutorialAdventurePending: false);
            Assert.NotNull(activation);
            Assert.Equal(_data.Load().AdventuresConfig.TryPickTemplateForCrystalItem("adventure_crystal_common", new Random(seed)), activation.TemplateId);
            Assert.NotEqual(Cluck, activation.TemplateId);
            Assert.Equal("COMMON", activation.Rarity);
        }

        Assert.Equal(Cluck, TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), true, _data.Load(), new Random(1), tutorialAdventurePending: true)?.TemplateId);
    }

    [Fact]
    public void TutorialCrystalFallsBackToTheFolderWhenTheTemplateIsMissing()
    {
        Open(crystalTemplate: "not-imported");

        for (int seed = 0; seed < 20; seed++)
        {
            TutorialCrystal.Activation? activation = TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), true, _data.Load(), new Random(seed));
            Assert.NotNull(activation);
            Assert.Contains(activation.TemplateId, new[] { Birch, OtherCommon });
        }
    }

    [Fact]
    public void FlagOffActivatesTheTutorialCrystalAsBefore()
    {
        Open();

        TutorialCrystal.Activation? activation = TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), false, _data.Load(), new Random(1));

        Assert.NotNull(activation);
        Assert.Equal(Cluck, activation.TemplateId);
        Assert.Equal("OOBE", activation.Rarity);
    }

    [Fact]
    public void FlagOffWithTheShippedExtrasOnTopOfTheBaseOobeFolderStillOpensTheBaseAdventure()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string extras = Path.Combine(dir.FullName, "staticdata-extras", "adventures");
        Assert.False(Directory.Exists(Path.Combine(extras, "oobe")));
        Open();
        foreach (string file in Directory.EnumerateFiles(extras, "*.json", SearchOption.AllDirectories).Where(file => file.Contains("tutorial", StringComparison.OrdinalIgnoreCase)))
        {
            _data.Write(Path.GetRelativePath(dir.FullName, file).Replace("staticdata-extras" + Path.DirectorySeparatorChar, ""), File.ReadAllText(file));
        }

        StaticData.StaticData data = _data.Load();
        Assert.Equal("tutorial", data.AdventuresConfig.GetBuildplateFolder(TutorialWorldTemplate));
        Assert.Equal("oobe", data.AdventuresConfig.GetBuildplateFolder(Cluck));

        TutorialCrystal.Activation? activation = TutorialCrystal.Resolve(CatalogItem(TutorialCrystalId), false, data, new Random(1));

        Assert.NotNull(activation);
        Assert.Equal(Cluck, activation.TemplateId);
        Assert.Equal("OOBE", activation.Rarity);
    }

    [Fact]
    public void OtherCrystalsAreNotChangedByTheFlag()
    {
        Open();
        StaticData.Catalog.ItemsCatalogR.Item common = CatalogItem(CommonCrystal);

        for (int seed = 0; seed < 20; seed++)
        {
            TutorialCrystal.Activation? on = TutorialCrystal.Resolve(common, true, _data.Load(), new Random(seed));
            string? before = _data.Load().AdventuresConfig.TryPickTemplateForCrystalItem(common.Name, new Random(seed));
            Assert.NotNull(on);
            Assert.Equal(before, on.TemplateId);
            Assert.Equal("COMMON", on.Rarity);
        }
    }

    [Fact]
    public void ShippedDataGivesTheTutorialCrystalWithTheCrystalStep()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        _data.Write("oobe/oobe-tokens.json", File.ReadAllText(Path.Combine(dir.FullName, "staticdata-extras", "oobe", "oobe-tokens.json")));
        StaticData.OobeTokens shipped = _data.Load().OobeTokens;

        Assert.Null(shipped.Error);
        StaticData.OobeTokens.Entry step = shipped.Tokens.Single(entry => entry.ClientType == ClientTokenTypes.OobeSpawnCrystal);
        Assert.Empty(step.Items!);
        Assert.Equal(new Dictionary<string, int> { [TutorialCrystalId] = 1 }, step.ItemsOnGrant);
        Assert.Equal(TutorialWorldTemplate, shipped.CrystalAdventure?.TemplateId);
        Assert.Equal("tutorial", shipped.CrystalAdventure?.Folder);
        Assert.Equal("COMMON", shipped.CrystalAdventure?.Rarity);
        Assert.Contains(shipped.Tokens, entry => entry.ClientType == ClientTokenTypes.OobeInAr);
        Assert.All(shipped.Tokens, entry => Assert.True(ClientTokenTypes.IsOobe(entry.ClientType)));
    }

    [Fact]
    public void ShippedTutorialWorldIsInTheTutorialFolderAndInNoPool()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string extras = Path.Combine(dir.FullName, "staticdata-extras");
        Assert.True(File.Exists(Path.Combine(extras, "buildplates", "adventures", $"{TutorialWorldTemplate}.zip")));
        Assert.Contains($"\"{TutorialWorldTemplate}\"", File.ReadAllText(Path.Combine(extras, "adventures", "footprints.json")));

        foreach (string folder in new[] { "common", "uncommon", "rare", "epic", "legendary" })
        {
            foreach (string root in new[] { extras, Path.Combine(dir.FullName, "staticdata") })
            {
                string pool = Path.Combine(root, "adventures", folder, $"{folder}-buildplates.json");
                if (File.Exists(pool))
                {
                    Assert.DoesNotContain(TutorialWorldTemplate, File.ReadAllText(pool));
                }
            }
        }

        Open();
        _data.Write("adventures/tutorial/tutorial-buildplates.json", File.ReadAllText(Path.Combine(extras, "adventures", "tutorial", "tutorial-buildplates.json")));
        _data.Write("adventures/tutorial/tutorial-loot.json", File.ReadAllText(Path.Combine(extras, "adventures", "tutorial", "tutorial-loot.json")));
        StaticData.StaticData shipped = _data.Load();
        Assert.Equal("tutorial", shipped.AdventuresConfig.GetBuildplateFolder(TutorialWorldTemplate));
        Assert.Equal("Tutorial Reconstruction", shipped.AdventuresConfig.GetBuildplateName(TutorialWorldTemplate));

        Assert.Empty(shipped.AdventureLoot.Errors);
        StaticData.AdventureLoot.Table table = shipped.AdventureLoot.GetTable("tutorial")!;
        for (int seed = 0; seed < 50; seed++)
        {
            Assert.Contains(table.RollDrops(new Random(seed)), drop => drop.Item.Id == CommonCrystal);
        }
    }
}
