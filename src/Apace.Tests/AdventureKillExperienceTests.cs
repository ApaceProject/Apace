using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Apace.ApiServer.Utils;
using Apace.Buildplate.Connector.Model;
using Apace.Buildplate.Launcher;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.Tests;

[Collection("Database")]
public sealed partial class AdventureKillExperienceTests : IDisposable
{
    private const string PlayerId = "0a1b2c3d4e5f6071";
    private const string Elixir = "6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c0c03";
    private const string Line = "[18:02:11] [Server thread/INFO]: [Not Secure] [0a1b2c3d4e5f6071] ";

    private readonly TempStaticData _data = new();
    private readonly EarthDB _earthDB;

    public AdventureKillExperienceTests()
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

    [Theory]
    [InlineData("kill_zombie", 20)]
    [InlineData("kill_cow", 10)]
    [InlineData("kill_genoa_tropical_slime", 20)]
    [InlineData("kill_genoa_wooly_cow", 11)]
    public async Task EachMobGivesTheEncounterExperienceOfItsSpawnEgg(string stat, int expected)
    {
        int awarded = await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, stat, 1, 1_000);

        Assert.Equal(expected, awarded);
        Assert.Equal(expected, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task SeveralKillsMultiplyAndPlayerAdventuresCount()
        => Assert.Equal(60, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE, PlayerId, "kill_zombie", 3, 1_000));

    [Fact]
    public async Task TheAdventureExperienceBoostRaisesAKillAward()
    {
        var boosts = new Boosts();
        boosts.ActiveBoosts[0] = new Boosts.ActiveBoost("boost-instance", Elixir, 1_000, 60_000);
        await new EarthDB.Query(true).Update("boosts", PlayerId, boosts).ExecuteAsync(_earthDB);

        Assert.Equal(30, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 1, 2_000));
    }

    [Fact]
    public async Task NonAdventureInstancesAndUnknownStatsGiveNothing()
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
            Assert.Equal(0, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), type, PlayerId, "kill_zombie", 2, 1_000));
        }

        Assert.Equal(0, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_husk", 2, 1_000));
        Assert.Equal(0, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 0, 1_000));
        Assert.Equal(0, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task AMobWithoutACatalogEggValueGivesNothing()
        => Assert.Equal(0, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_ocelot", 1, 1_000));

    [Fact]
    public async Task AReportIsCappedSoASpoofedLineCannotMintExperience()
        => Assert.Equal(20 * AdventureMobs.MaxKillsPerReport, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 100000, 1_000));

    [Fact]
    public void KillLinesAreParsedAndSpoofedOnesRejected()
    {
        var line = PersistentProcessManager.ParseChallengeLine($"{Line}[apace-stat] kill_genoa_wooly_cow 2")!;
        Assert.Equal("playerStat", line.EventType);
        Assert.Equal(PlayerId, line.PlayerId);
        Assert.Equal("kill_genoa_wooly_cow", JsonDocument.Parse(line.Data).RootElement.GetProperty("stat").GetString());
        Assert.True(AdventureMobs.IsKillStat("kill_genoa_wooly_cow"));

        Assert.Null(PersistentProcessManager.ParseChallengeLine("[18:02:11] [Server thread/INFO]: [Not Secure] * attacker [0a1b2c3d4e5f6071] [apace-stat] kill_zombie 50"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine("[18:02:11] [Server thread/INFO]: [Not Secure] <attacker> [apace-stat] kill_zombie 50"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"{Line}[apace-stat] kill_Zombie 50"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"{Line}[apace-stat] kill_zombie -50"));
        Assert.Null(PersistentProcessManager.ParseChallengeLine($"{Line}[apace-stat] kill_zombie 50 60"));
        Assert.False(AdventureMobs.IsKillStat("kill_creative_player"));
        Assert.False(AdventureMobs.IsKillStat("mobs_killed"));
    }

    [Fact]
    public void EveryMobInTheTableHasADatapackObjectiveAndKillLine()
    {
        string functions = Path.Combine(PackDir(), "data", "apace_challenge_events", "functions");
        string load = File.ReadAllText(Path.Combine(functions, "load.mcfunction")).Replace("\r\n", "\n");
        string kills = File.ReadAllText(Path.Combine(functions, "stat", "kills.mcfunction")).Replace("\r\n", "\n");

        foreach (string entity in AdventureMobs.SpawnEggAuxByEntity.Keys)
        {
            string mob = AdventureMobs.StatName(entity)["kill_".Length..];
            Assert.Contains($"scoreboard objectives add ap_k_{mob} minecraft.killed:{entity.Replace(':', '.')}\n", load);
            Assert.Contains($"scores={{ap_k_{mob}=1..}}] run function apace_challenge_events:stat/kill_emit {{mob:\"{mob}\"}}", kills);
        }

        Assert.Equal(AdventureMobs.SpawnEggAuxByEntity.Count, ObjectiveRegex().Count(load));
        Assert.Equal(AdventureMobs.SpawnEggAuxByEntity.Count, kills.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("stat/kills", File.ReadAllText(Path.Combine(functions, "tick.mcfunction")));
    }

    [Fact]
    public void TheEmittedLineCarriesTheStatNameTheParserExpects()
    {
        string emit = File.ReadAllText(Path.Combine(PackDir(), "data", "apace_challenge_events", "functions", "stat", "kill_emit.mcfunction"));

        Assert.Contains("value \"kill_$(mob)\"", emit);
        Assert.Contains("ap_k_$(mob) 0", emit);
        foreach (string entity in AdventureMobs.SpawnEggAuxByEntity.Keys)
        {
            Assert.NotNull(PersistentProcessManager.ParseChallengeLine($"{Line}[apace-stat] {AdventureMobs.StatName(entity)} 1"));
        }
    }

    [Fact]
    public void EveryEggAuxIsTheRegistryIdOfItsEntity()
    {
        string registry = Path.Combine(AppContext.BaseDirectory, "registry", "entities.json");
        using var entities = JsonDocument.Parse(File.ReadAllText(registry));
        var idByName = entities.RootElement.EnumerateArray().ToDictionary(entity => entity.GetProperty("id").GetString()!, entity => entity.GetProperty("rid").GetInt32());

        foreach (var (entity, aux) in AdventureMobs.SpawnEggAuxByEntity)
        {
            string registryName = entity == "minecraft:tropical_fish" ? "minecraft:tropicalfish" : entity;
            Assert.True(idByName.TryGetValue(registryName, out int rid), entity);
            Assert.Equal(rid, aux);
        }
    }

    [Fact]
    public void TheExperienceEventCarriesTheInstanceTheAwardAndTheRunningTotal()
    {
        var totals = new AdventureExperienceTotals();

        Assert.Equal(new AdventureExperienceMessage("instance-a", PlayerId, 20, 20), totals.Record("instance-a", PlayerId, 20, false));
        Assert.Equal(new AdventureExperienceMessage("instance-a", PlayerId.ToUpperInvariant(), 30, 50), totals.Record("instance-a", PlayerId.ToUpperInvariant(), 30, true));
        Assert.Equal(new AdventureExperienceMessage("instance-b", PlayerId, 7, 7), totals.Record("instance-b", PlayerId, 7, false));
        Assert.Null(totals.Record("instance-b", PlayerId, 0, false));
        Assert.Equal(50, totals.Get("instance-a", PlayerId));

        totals.CloseInstance("instance-a");
        Assert.Equal(0, totals.Get("instance-a", PlayerId));
        Assert.Equal(7, totals.Get("instance-b", PlayerId));

        string json = Json.Serialize(new AdventureExperienceMessage("instance-a", PlayerId, 30, 50));
        Assert.Contains("\"instanceId\":\"instance-a\"", json);
        Assert.Contains("\"playerId\":", json);
        Assert.Contains("\"amount\":30", json);
        Assert.Contains("\"total\":50", json);
        Assert.Equal("adventureExperience", AdventureExperienceMessage.EventType);
        Assert.Equal(["buildplate_abc", "buildplate_default"], AdventureExperienceMessage.QueueNames("abc"));
    }

    [Fact]
    public void ConnectingAgainAnnouncesTheCurrentTotalOnlyWhenThereIsOne()
    {
        var totals = new AdventureExperienceTotals();

        Assert.Null(totals.Announcement("instance-a", PlayerId));

        totals.Record("instance-a", PlayerId, 20, false);
        totals.Record("instance-a", PlayerId, 10, true);

        Assert.Equal(new AdventureExperienceMessage("instance-a", PlayerId, 0, 30), totals.Announcement("instance-a", PlayerId));
        Assert.Null(totals.Announcement("instance-b", PlayerId));
    }

    [Fact]
    public void KillExperienceIsCappedPerInstanceAndPlayerButItemExperienceIsNot()
    {
        var totals = new AdventureExperienceTotals();
        const int cap = AdventureExperienceTotals.MaxKillExperiencePerInstance;

        Assert.Equal(cap, totals.RemainingKillExperience("instance-a", PlayerId));

        totals.Record("instance-a", PlayerId, cap - 10, true);
        Assert.Equal(10, totals.RemainingKillExperience("instance-a", PlayerId));

        totals.Record("instance-a", PlayerId, 500, false);
        Assert.Equal(10, totals.RemainingKillExperience("instance-a", PlayerId));

        totals.Record("instance-a", PlayerId, 10, true);
        Assert.Equal(0, totals.RemainingKillExperience("instance-a", PlayerId));
        Assert.Equal(cap, totals.RemainingKillExperience("instance-b", PlayerId));
        Assert.Equal(cap, totals.RemainingKillExperience("instance-a", "0123456789abcdef"));
    }

    [Fact]
    public async Task AKillAwardNeverExceedsTheRemainingKillBudget()
    {
        Assert.Equal(35, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 5, 1_000, requested => Math.Min(requested, 35)));
        Assert.Equal(0, await AdventureExperience.AwardKillsAsync(_earthDB, _data.Load(), BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 5, 1_000, _ => 0));
        Assert.Equal(35, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public void ReservationsAreTakenOutOfTheBudgetBeforeTheAwardIsSettled()
    {
        var totals = new AdventureExperienceTotals();
        const int cap = AdventureExperienceTotals.MaxKillExperiencePerInstance;

        int first = totals.ReserveKillExperience("instance-a", PlayerId, cap - 100);
        int second = totals.ReserveKillExperience("instance-a", PlayerId, 500);

        Assert.Equal(cap - 100, first);
        Assert.Equal(100, second);
        Assert.Equal(0, totals.ReserveKillExperience("instance-a", PlayerId, 1));

        Assert.Equal(new AdventureExperienceMessage("instance-a", PlayerId, 40, 40), totals.SettleKillExperience("instance-a", PlayerId, first, 40));
        Assert.Null(totals.SettleKillExperience("instance-a", PlayerId, second, 0));
        Assert.Equal(cap - 40, totals.RemainingKillExperience("instance-a", PlayerId));
    }

    [Fact]
    public void ConcurrentReservationsNeverGrantMoreThanTheBudget()
    {
        var totals = new AdventureExperienceTotals();
        int granted = 0;

        Parallel.For(0, 200, _ => Interlocked.Add(ref granted, totals.ReserveKillExperience("instance-a", PlayerId, 100)));

        Assert.Equal(AdventureExperienceTotals.MaxKillExperiencePerInstance, granted);
        Assert.Equal(0, totals.RemainingKillExperience("instance-a", PlayerId));
    }

    [Fact]
    public async Task ConcurrentKillReportsTogetherStayWithinTheBudget()
    {
        var totals = new AdventureExperienceTotals();
        var staticData = _data.Load();

        int[] awards = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            int reserved = 0;
            int points = await AdventureExperience.AwardKillsAsync(_earthDB, staticData, BuildplateInstancesManager.InstanceType.ENCOUNTER, PlayerId, "kill_zombie", 100, 1_000, requested => reserved = totals.ReserveKillExperience("instance-a", PlayerId, requested));
            totals.SettleKillExperience("instance-a", PlayerId, reserved, points);
            return points;
        }));

        Assert.Equal(AdventureExperienceTotals.MaxKillExperiencePerInstance, awards.Sum());
        Assert.Equal(AdventureExperienceTotals.MaxKillExperiencePerInstance, totals.Get("instance-a", PlayerId));
        Assert.Equal(AdventureExperienceTotals.MaxKillExperiencePerInstance, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public async Task AKillGivesEveryPlayerInTheInstanceTheExperience()
    {
        const string guestId = "0123456789abcdef";
        var totals = new AdventureExperienceTotals();
        totals.Record("instance-a", guestId, 15, false);

        IReadOnlyList<AdventureExperienceMessage> messages = await AdventureExperience.AwardSharedKillsAsync(_earthDB, _data.Load(), totals, BuildplateInstancesManager.InstanceType.ENCOUNTER, "instance-a", [PlayerId, guestId], "kill_zombie", 2, 1_000);

        Assert.Equal(
            [
                new AdventureExperienceMessage("instance-a", PlayerId, 40, 40),
                new AdventureExperienceMessage("instance-a", guestId, 40, 55),
            ],
            messages);
        Assert.Equal(40, (await GetProfileAsync()).Experience);
        Assert.Equal(40, (await GetProfileAsync(guestId)).Experience);
    }

    [Fact]
    public async Task EachPlayerHasTheirOwnKillExperienceBudget()
    {
        const string guestId = "0123456789abcdef";
        var totals = new AdventureExperienceTotals();
        totals.Record("instance-a", guestId, AdventureExperienceTotals.MaxKillExperiencePerInstance, true);

        IReadOnlyList<AdventureExperienceMessage> messages = await AdventureExperience.AwardSharedKillsAsync(_earthDB, _data.Load(), totals, BuildplateInstancesManager.InstanceType.ENCOUNTER, "instance-a", [PlayerId, guestId], "kill_zombie", 1, 1_000);

        Assert.Equal([new AdventureExperienceMessage("instance-a", PlayerId, 20, 20)], messages);
        Assert.Equal(20, (await GetProfileAsync()).Experience);
        Assert.Equal(0, (await GetProfileAsync(guestId)).Experience);
    }

    [Fact]
    public async Task AKillGivesNothingToPlayersWhoAreNotInTheInstance()
    {
        var totals = new AdventureExperienceTotals();

        Assert.Empty(await AdventureExperience.AwardSharedKillsAsync(_earthDB, _data.Load(), totals, BuildplateInstancesManager.InstanceType.ENCOUNTER, "instance-a", [], "kill_zombie", 1, 1_000));
        Assert.Empty(await AdventureExperience.AwardSharedKillsAsync(_earthDB, _data.Load(), totals, BuildplateInstancesManager.InstanceType.BUILD, "instance-a", [PlayerId], "kill_zombie", 1, 1_000));
        Assert.Equal(0, (await GetProfileAsync()).Experience);
    }

    [Fact]
    public void AKillIsAttributedToTheInstanceTheBackpackIsOpenIn()
    {
        var backpacks = new AdventureBackpacks();

        Assert.Null(backpacks.FindInstanceId(PlayerId));

        backpacks.Open("instance-a", PlayerId, new Hotbar());
        Assert.Equal("instance-a", backpacks.FindInstanceId(PlayerId.ToUpperInvariant()));

        backpacks.Close("instance-a", PlayerId);
        Assert.Null(backpacks.FindInstanceId(PlayerId));
    }

    [Fact]
    public void AKillCountsOnlyWhileThePlayerHasAnOpenSessionInThatInstance()
    {
        var sessions = new PlayerStatsSessions();

        Assert.False(sessions.IsOpen("instance-a", PlayerId));

        sessions.Open("instance-a", PlayerId, 1_000);
        Assert.True(sessions.IsOpen("instance-a", PlayerId.ToUpperInvariant()));
        Assert.False(sessions.IsOpen("instance-b", PlayerId));

        sessions.Close("instance-a", PlayerId, 2_000);
        Assert.False(sessions.IsOpen("instance-a", PlayerId));
    }

    [Fact]
    public void ABackpackSurvivesTwoHoursOfSilenceWhileOpenAndFindsItsInstance()
    {
        long now = 0;
        var backpacks = new AdventureBackpacks(TimeSpan.FromHours(2), () => now);
        backpacks.Open("instance-a", PlayerId, new Hotbar());

        now = TimeSpan.FromHours(3).Ticks / TimeSpan.TicksPerMillisecond;
        backpacks.Open("instance-b", "0123456789abcdef", new Hotbar());

        Assert.Equal("instance-a", backpacks.FindInstanceId(PlayerId));
    }

    private static string PackDir()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "staticdata-extras", "server_template_dir", "datapacks", "apace_challenge_events");
    }

    [GeneratedRegex(@"scoreboard objectives add ap_k_")]
    private static partial Regex ObjectiveRegex();

    private async Task<Profile> GetProfileAsync(string playerId = PlayerId)
    {
        EarthDB.Results results = await new EarthDB.Query(false).Get("profile", playerId, typeof(Profile)).ExecuteAsync(_earthDB);
        return results.Get<Profile>("profile");
    }

    private static string Egg(string id, int aux, int encounter)
        => $$$"""{"id": "{{{id}}}", "name": "spawn_egg", "aux": {{{aux}}}, "stackable": true, "type": "MOB", "category": "MOBS", "rarity": "COMMON", "useType": "BUILD", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": {"health": 4}, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": {{{encounter}}}, "crafting": 0, "journal": 0}}""";

    private static string ElixirItem()
        => $$$"""{"id": "{{{Elixir}}}", "name": "adventure_xp_elixir", "aux": 0, "stackable": true, "type": "BOOST", "category": "EQUIPMENT", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": {"name": "adventure_xp_elixir", "level": null, "type": "INVENTORY_ITEM", "canBeRemoved": false, "duration": 60000, "triggeredOnDeath": false, "effects": [{"type": "ADVENTURE_XP", "value": 50, "applicableItemIds": [], "activation": "TIMED"}]}, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}""";

    private static void WriteCatalog(TempStaticData data)
    {
        data.Write("catalog/items.json", $"[{string.Join(",\n", [
            Egg("6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c1032", 32, 20),
            Egg("6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c100b", 11, 10),
            Egg("6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c1389", 5013, 20),
            Egg("6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c138a", 5005, 11),
            Egg("6c6d3e2e-5f0a-4b52-a0de-1a0a0c0c1016", 22, 0),
            ElixirItem(),
        ])}]");
        data.Write("catalog/itemEfficiencyCategories.json", "[]");
        data.Write("catalog/itemJournalGroups.json", "[]");
        data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
    }
}
