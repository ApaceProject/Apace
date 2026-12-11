using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB.Models.Player;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

using BoostEffectType = Apace.StaticData.Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE;

namespace Apace.Tests;

[Collection(WorkshopBoostCollection.Name)]
public sealed class WorkshopBoostTests : IDisposable
{
    private const long Start = 1_800_000_000_000;
    private const string CraftingBoost1 = "77103bc4-d7ba-4d1b-8e5e-16e6f61ef2f1";
    private const string CraftingBoost3 = "d125871c-11d0-4868-8d0b-fe2d5bf5b0f8";
    private const string SmeltingBoost2 = "cc576bfd-8ad5-4ae2-a05b-75e9a1805593";

    private readonly TempStaticData _data = new();

    public WorkshopBoostTests()
    {
        WorkshopSpeed.Enabled = true;
    }

    public void Dispose()
    {
        WorkshopSpeed.Enabled = false;
        _data.Dispose();
    }

    private Catalog Load()
    {
        _data.Write("catalog/items.json", $"[{BoostItem(CraftingBoost1, "crafting", 1, "CRAFTING", 50, 900_000)}, {BoostItem(CraftingBoost3, "crafting", 3, "CRAFTING", 100, 3_600_000)}, {BoostItem(SmeltingBoost2, "smelting", 2, "SMELTING", 75, 1_800_000)}]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        _data.Write("catalog/recipes.json", """
            {
              "crafting": [
                {"id": "planks", "duration": 10, "category": "CONSTRUCTION", "ingredients": [{"count": 1, "possibleItemIds": ["log"]}], "output": {"itemId": "planks", "count": 4}, "returnItems": []}
              ],
              "smelting": [
                {"id": "glass", "heatRequired": 625, "input": "sand", "output": "glass", "returnItemId": null}
              ]
            }
            """);
        return _data.Load().Catalog;
    }

    private static string BoostItem(string id, string name, int level, string effectType, int value, long duration)
        => $$$"""
            {"id": "{{{id}}}", "name": "{{{name}}}_{{{level}}}", "aux": 0, "stackable": true, "type": "BOOST", "category": "BOOST_{{{effectType}}}", "rarity": "COMMON", "useType": "CONSUME", "alternativeUseType": "NONE",
             "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null,
             "boostInfo": {"name": "{{{name}}}", "level": {{{level}}}, "type": "POTION", "canBeRemoved": true, "duration": {{{duration}}}, "triggeredOnDeath": false,
               "effects": [{"type": "{{{effectType}}}", "value": {{{value}}}, "applicableItemIds": [], "activation": "TIMED"}]},
             "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}
            """;

    private static CraftingSlot.ActiveJobR CraftingJob(SpeedWindow[]? windows = null)
        => new("session", "planks", Start, [[new InputItem("log", 8, [])]], 8, 0, false, windows);

    private static SmeltingSlot.ActiveJobR SmeltingJob(SpeedWindow[]? windows = null)
        => new("session", "glass", Start, new InputItem("sand", 10, []), new SmeltingSlot.Fuel(new InputItem("coal", 1, []), 300, 125), 10, 0, false, null, windows);

    private static CraftingSlots CraftingSlotsWith(CraftingSlot.ActiveJobR job)
    {
        var slots = new CraftingSlots();
        slots.Slots[0].ActiveJob = job;
        return slots;
    }

    [Fact]
    public void TimeRunsAtTheWindowsSpeedAndTheInverseFindsTheSameMoment()
    {
        SpeedWindow[] windows = [new(Start + 10_000, WorkshopSpeed.UntilJobEnds, 200)];

        Assert.Equal(50_000, WorkshopSpeed.EffectiveElapsed(Start, Start + 30_000, windows));
        Assert.Equal(Start + 25_000, WorkshopSpeed.RealTime(Start, 40_000, windows));
        Assert.Equal(Start + 12_500, WorkshopSpeed.RealTime(Start, 15_000, windows));
        Assert.Equal(Start + 5_000, WorkshopSpeed.RealTime(Start, 5_000, windows));
    }

    [Fact]
    public void TheInverseRoundsUpSoTheShownTimeIsNeverEarly()
    {
        CraftingSlot.ActiveJobR job = CraftingJob([new(Start, Start + 600_000, 175)]);
        Catalog catalog = Load();

        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start, job, catalog);

        Assert.Equal(Start + 5_715, state.NextCompletionTime);
        Assert.Equal(0, CraftingCalculator.CalculateState(state.NextCompletionTime - 1, job, catalog).CompletedRounds);
        Assert.Equal(1, CraftingCalculator.CalculateState(state.NextCompletionTime, job, catalog).CompletedRounds);
    }

    [Fact]
    public void AJobWithoutWindowsIsUnchanged()
    {
        Catalog catalog = Load();

        CraftingCalculator.State plain = CraftingCalculator.CalculateState(Start + 25_000, CraftingJob(), catalog);
        CraftingCalculator.State empty = CraftingCalculator.CalculateState(Start + 25_000, CraftingJob([]), catalog);

        Assert.Equal(2, plain.CompletedRounds);
        Assert.Equal(Start + 30_000, plain.NextCompletionTime);
        Assert.Equal(Start + 80_000, plain.TotalCompletionTime);
        Assert.Equal(plain with { Input = empty.Input }, empty);
    }

    [Fact]
    public void AnOldJobWithoutTheFieldStillReads()
    {
        string json = """{"sessionId":"session","recipeId":"planks","startTime":1800000000000,"input":[[{"id":"log","count":8,"instances":[]}]],"totalRounds":8,"collectedRounds":0,"finishedEarly":false}""";

        CraftingSlot.ActiveJobR? job = Json.Deserialize<CraftingSlot.ActiveJobR>(json);

        Assert.NotNull(job);
        Assert.Null(job.SpeedWindows);
        Assert.Equal(Start + 80_000, CraftingCalculator.CalculateState(Start, job, Load()).TotalCompletionTime);
    }

    [Fact]
    public void ABoostSpeedsUpNothingWhenTheOptionIsOff()
    {
        WorkshopSpeed.Enabled = false;
        Catalog catalog = Load();
        var boosts = new Boosts();
        boosts.ActiveBoosts[0] = new Boosts.ActiveBoost("instance", CraftingBoost3, Start - 3_560_000, 3_600_000);
        CraftingSlots slots = CraftingSlotsWith(CraftingJob());

        Assert.Empty(WorkshopSpeed.ForActiveBoosts(boosts, Start, catalog.ItemsCatalog, BoostEffectType.CRAFTING));
        Assert.False(WorkshopSpeed.AddToRunningJobs(slots, WorkshopSpeed.ForBoost(catalog.ItemsCatalog.GetItem(CraftingBoost1)!, Start, WorkshopSpeed.UntilJobEnds, BoostEffectType.CRAFTING), Start, catalog));
        Assert.Null(slots.Slots[0].ActiveJob!.SpeedWindows);
    }

    [Fact]
    public void AJobStartedWithABoostRunsFasterUntilItEnds()
    {
        Catalog catalog = Load();
        var boosts = new Boosts();
        boosts.ActiveBoosts[0] = new Boosts.ActiveBoost("instance", CraftingBoost3, Start - 3_560_000, 3_600_000);

        SpeedWindow[] windows = WorkshopSpeed.ForActiveBoosts(boosts, Start, catalog.ItemsCatalog, BoostEffectType.CRAFTING);
        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start + 20_000, CraftingJob(windows), catalog);

        Assert.Equal([new SpeedWindow(Start, WorkshopSpeed.UntilJobEnds, 200)], windows);
        Assert.Empty(WorkshopSpeed.ForActiveBoosts(boosts, Start, catalog.ItemsCatalog, BoostEffectType.SMELTING));
        Assert.Equal(4, state.CompletedRounds);
        Assert.Equal(Start + 25_000, state.NextCompletionTime);
        Assert.Equal(Start + 40_000, state.TotalCompletionTime);
    }

    [Fact]
    public void ABoostActivatedMidJobSpeedsUpTheRest()
    {
        Catalog catalog = Load();
        CraftingSlots slots = CraftingSlotsWith(CraftingJob());
        SpeedWindow[] added = WorkshopSpeed.ForBoost(catalog.ItemsCatalog.GetItem(CraftingBoost1)!, Start + 10_000, WorkshopSpeed.UntilJobEnds, BoostEffectType.CRAFTING);

        Assert.True(WorkshopSpeed.AddToRunningJobs(slots, added, Start + 10_000, catalog));
        CraftingCalculator.State state = CraftingCalculator.CalculateState(Start + 30_000, slots.Slots[0].ActiveJob!, catalog);

        Assert.Equal(4, state.CompletedRounds);
        Assert.Equal(Start + 56_667, state.TotalCompletionTime);
    }

    [Fact]
    public void AWindowSavedWithAnEndTimeStillLastsUntilTheJobEnds()
    {
        SpeedWindow[] windows = [new(Start, Start + 10_000, 200)];

        Assert.Equal(Start + 40_000, WorkshopSpeed.RealTime(Start, 80_000, windows));
    }

    [Fact]
    public void ABoostedJobReportsItsRateSoTheClientShowsTheBolt()
    {
        SpeedWindow[] windows = [new(Start, WorkshopSpeed.UntilJobEnds, 150), new(Start + 10_000, WorkshopSpeed.UntilJobEnds, 200)];

        Assert.Null(WorkshopSpeed.ToBoostState(null, Start, Start + 40_000));
        Assert.Null(WorkshopSpeed.ToBoostState([new(Start + 10_000, WorkshopSpeed.UntilJobEnds, 200)], Start, Start + 40_000));

        Apace.ApiServer.Types.Workshop.BoostState? state = WorkshopSpeed.ToBoostState(windows, Start + 20_000, Start + 40_000);

        Assert.NotNull(state);
        Apace.ApiServer.Types.Workshop.BoostState.TimedRate rate = Assert.Single(state.Rates);
        Assert.Equal(2.0, rate.Rate);
        Assert.Equal(TimeFormatter.FormatTime(Start + 10_000), rate.StartTime);
        Assert.Equal(TimeFormatter.FormatTime(Start + 40_000), rate.EndTime);
    }

    [Fact]
    public void AnExpiredBoostDoesNotSpeedUpANewJob()
    {
        Catalog catalog = Load();
        var boosts = new Boosts();
        boosts.ActiveBoosts[0] = new Boosts.ActiveBoost("instance", CraftingBoost3, Start - 3_600_000, 3_600_000);

        Assert.Empty(WorkshopSpeed.ForActiveBoosts(boosts, Start, catalog.ItemsCatalog, BoostEffectType.CRAFTING));
    }

    [Fact]
    public void AFinishedJobIsLeftAlone()
    {
        Catalog catalog = Load();
        CraftingSlots slots = CraftingSlotsWith(CraftingJob());
        SpeedWindow[] added = WorkshopSpeed.ForBoost(catalog.ItemsCatalog.GetItem(CraftingBoost1)!, Start + 90_000, WorkshopSpeed.UntilJobEnds, BoostEffectType.CRAFTING);

        Assert.False(WorkshopSpeed.AddToRunningJobs(slots, added, Start + 90_000, catalog));
        Assert.Null(slots.Slots[0].ActiveJob!.SpeedWindows);
    }

    [Fact]
    public void OverlappingLevelsUseTheFastest()
    {
        SpeedWindow[] windows = [new(Start, WorkshopSpeed.UntilJobEnds, 150), new(Start + 10_000, WorkshopSpeed.UntilJobEnds, 200)];

        Assert.Equal(55_000, WorkshopSpeed.EffectiveElapsed(Start, Start + 30_000, windows));
        Assert.Equal(Start + 42_500, WorkshopSpeed.RealTime(Start, 80_000, windows));
    }

    [Fact]
    public void SmeltingWithABoostBurnsTheSameFuelFaster()
    {
        Catalog catalog = Load();
        SpeedWindow[] windows = [new(Start, WorkshopSpeed.UntilJobEnds, 200)];

        SmeltingCalculator.State plain = SmeltingCalculator.CalculateState(Start + 11_000, SmeltingJob(), null, catalog);
        SmeltingCalculator.State boosted = SmeltingCalculator.CalculateState(Start + 11_000, SmeltingJob(windows), null, catalog);

        Assert.Equal(2, plain.CompletedRounds);
        Assert.Equal(36_125, plain.RemainingHeat);
        Assert.Equal(4, boosted.CompletedRounds);
        Assert.Equal(34_750, boosted.RemainingHeat);
        Assert.Equal(Start + 12_500, boosted.NextCompletionTime);
        Assert.Equal(Start + 25_000, boosted.TotalCompletionTime);
        Assert.Equal(Start, boosted.BurnStartTime);
        Assert.Equal(Start + 150_000, boosted.BurnEndTime);

        SmeltingCalculator.State done = SmeltingCalculator.CalculateState(Start + 26_000, SmeltingJob(windows), null, catalog);
        Assert.True(done.Completed);
        Assert.Equal(31_250, done.RemainingHeat);
    }

    [Fact]
    public void SmeltingJobsGetTheSmeltingBoostOnly()
    {
        Catalog catalog = Load();
        var slots = new SmeltingSlots();
        slots.Slots[0].ActiveJob = SmeltingJob();
        Catalog.ItemsCatalogR.Item smelting = catalog.ItemsCatalog.GetItem(SmeltingBoost2)!;
        Catalog.ItemsCatalogR.Item crafting = catalog.ItemsCatalog.GetItem(CraftingBoost1)!;

        Assert.False(WorkshopSpeed.AddToRunningJobs(slots, WorkshopSpeed.ForBoost(crafting, Start, Start + 900_000, BoostEffectType.SMELTING), Start, catalog));
        Assert.True(WorkshopSpeed.AddToRunningJobs(slots, WorkshopSpeed.ForBoost(smelting, Start, Start + 1_800_000, BoostEffectType.SMELTING), Start, catalog));

        Assert.Equal([new SpeedWindow(Start, Start + 1_800_000, 175)], slots.Slots[0].ActiveJob!.SpeedWindows!);
    }
}
