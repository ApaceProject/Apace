using Microsoft.Data.Sqlite;
using Apace.ApiServer.Utils;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.Tests;

[Collection("Database")]
public sealed class AdventureExperienceTests : IDisposable
{
    private const string PlayerId = "0a1b2c3d4e5f6071";
    private const string IronOre = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c01";
    private const string Dirt = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c02";
    private const string Elixir = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c03";
    private const string Coal = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c05";
    private const string IronElixir = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c04";

    private readonly TempStaticData _data = new();
    private readonly EarthDB _earthDB;

    public AdventureExperienceTests()
    {
        WriteCatalog(_data);
        _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    public void Dispose()
    {
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    [Fact]
    public async Task IronOreCollectedInAnAdventureGivesItsEncounterExperience()
    {
        int awarded = await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 2, 1_000);

        Assert.Equal(20, awarded);
        Assert.Equal(20, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task BuildplateInstancesAreNotAwardedExperience()
    {
        Assert.True(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.ENCOUNTER));
        Assert.True(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE));
        Assert.False(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.BUILD));
        Assert.False(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.PLAY));
        Assert.False(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.SHARED_BUILD));
        Assert.False(AdventureExperience.AppliesTo(BuildplateInstancesManager.InstanceType.SHARED_PLAY));
        Assert.Equal(0, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task AnItemWithoutEncounterExperienceGivesNothing()
    {
        int awarded = await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, Dirt, 5, 1_000);

        Assert.Equal(0, awarded);
        Assert.Equal(0, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task AnUnknownItemGivesNothing()
    {
        Assert.Equal(0, await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, "not-an-item", 1, 1_000));
    }

    [Fact]
    public async Task TheAdventureExperienceBoostRaisesTheAward()
    {
        await GiveBoostAsync(Elixir);

        int awarded = await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 2, 2_000);

        Assert.Equal(30, awarded);
        Assert.Equal(30, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task ABoostForOneItemDoesNotApplyToOthers()
    {
        await GiveBoostAsync(IronElixir);

        Assert.Equal(30, await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 2, 2_000));
        Assert.Equal(10, await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, Coal, 2, 2_000));
    }

    [Fact]
    public async Task AnExpiredBoostDoesNotApply()
    {
        await GiveBoostAsync(Elixir);

        Assert.Equal(20, await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 2, 10_000_000));
    }

    [Fact]
    public async Task ReachingTheNextLevelGivesALevelUpToken()
    {
        _data.Write("levels/2.json", """{ "experienceRequired": 25, "rubies": 5, "items": [], "buildplates": [] }""");

        await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 2, 1_000);
        Assert.Equal(1, (await GetProfileAsync()).Level);

        await AdventureExperience.AwardAsync(_earthDB, _data.Load(), PlayerId, IronOre, 1, 1_000);

        Assert.Equal(2, (await GetProfileAsync()).Level);
        EarthDB.Results results = await new EarthDB.Query(false).Get("tokens", PlayerId, typeof(Tokens)).ExecuteAsync(_earthDB);
        Assert.Contains(results.Get<Tokens>("tokens").GetTokens(), token => token.Token is Tokens.LevelUpToken);
    }

    [Fact]
    public async Task BuildplateInstancesAndUnknownInstancesGiveNoExperience()
    {
        foreach (BuildplateInstancesManager.InstanceType? type in new BuildplateInstancesManager.InstanceType?[]
        {
            BuildplateInstancesManager.InstanceType.BUILD,
            BuildplateInstancesManager.InstanceType.PLAY,
            BuildplateInstancesManager.InstanceType.SHARED_BUILD,
            BuildplateInstancesManager.InstanceType.SHARED_PLAY,
            null,
        })
        {
            Assert.Equal(0, await AdventureExperience.AwardCollectedAsync(_earthDB, _data.Load(), type, PlayerId, IronOre, 3, 1_000));
        }

        Assert.Equal(0, (await GetProfileAsync()).Experience);
        Assert.Equal(30, await AdventureExperience.AwardCollectedAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, IronOre, 3, 1_000));
    }

    private async Task GiveBoostAsync(string itemId)
    {
        var boosts = new Boosts();
        boosts.ActiveBoosts[0] = new Boosts.ActiveBoost("boost-instance", itemId, 1_000, 60_000);
        await new EarthDB.Query(true).Update("boosts", PlayerId, boosts).ExecuteAsync(_earthDB);
    }

    private async Task<Profile> GetProfileAsync()
    {
        EarthDB.Results results = await new EarthDB.Query(false).Get("profile", PlayerId, typeof(Profile)).ExecuteAsync(_earthDB);
        return results.Get<Profile>("profile");
    }

    private static string Item(string id, string name, int encounter, string boostInfo = "null")
        => $$$"""{"id": "{{{id}}}", "name": "{{{name}}}", "aux": 0, "stackable": true, "type": "{{{(boostInfo == "null" ? "ITEM" : "BOOST")}}}", "category": "{{{(boostInfo == "null" ? "CONSTRUCTION" : "EQUIPMENT")}}}", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": {{{boostInfo}}}, "journalEntry": null, "experience": {"tappable": 0, "encounter": {{{encounter}}}, "crafting": 0, "journal": 0}}""";

    private static string Boost(string name, string applicable)
        => $$"""{"name": "{{name}}", "level": null, "type": "INVENTORY_ITEM", "canBeRemoved": false, "duration": 60000, "triggeredOnDeath": false, "effects": [{"type": "ADVENTURE_XP", "value": 50, "applicableItemIds": [{{applicable}}], "activation": "TIMED"}]}""";

    private static void WriteCatalog(TempStaticData data)
    {
        data.Write("catalog/items.json", $"[{string.Join(",\n", [
            Item(IronOre, "iron_ore", 10),
            Item(Dirt, "dirt", 0),
            Item(Coal, "coal", 5),
            Item(Elixir, "adventure_xp_elixir", 0, Boost("adventure_xp_elixir", "")),
            Item(IronElixir, "iron_xp_elixir", 0, Boost("iron_xp_elixir", $"\"{IronOre}\"")),
        ])}]");
        data.Write("catalog/itemEfficiencyCategories.json", "[]");
        data.Write("catalog/itemJournalGroups.json", "[]");
        data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
    }
}
