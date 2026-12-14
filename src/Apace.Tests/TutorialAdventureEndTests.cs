using System.Reflection;
using Apace.ApiServer.Utils;
using Apace.EventBus.Client;
using InstanceInfo = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceInfo;
using InstanceType = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceType;

namespace Apace.Tests;

public sealed class TutorialAdventureEndTests : IDisposable
{
    private const string Player = "player";
    private const string OtherPlayer = "other-player";
    private const string TutorialTemplate = "42c2d6a1-23a0-5d0b-961f-2ae40335c84f";
    private const string CommonTemplate = "299f2c37-ddb8-a165-1b62-42a2100ef3b9";
    private const float Lat = 10.0f;
    private const float Lon = 20.0f;
    private const long Start = 1_000_000;

    private readonly TempStaticData _data = new();
    private readonly StaticData.StaticData _staticData;

    public TutorialAdventureEndTests()
    {
        _data.Write("adventures/tutorial/tutorial-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{TutorialTemplate}}", "weight": 10 } ] }""");
        _data.Write("adventures/common/common-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{CommonTemplate}}", "weight": 10 } ] }""");
        _staticData = _data.Load();
    }

    public void Dispose()
        => _data.Dispose();

    private static TappablesManager NewManager()
        => (TappablesManager)typeof(TappablesManager)
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(EventBusClient)])!
            .Invoke([null]);

    private static TappablesManager.Adventure Place(TappablesManager manager, string playerId, string template, long time = Start)
        => manager.PlacePlayerAdventure(playerId, Lat, Lon, time, 60 * 60 * 1000, "icon", TappablesManager.Adventure.RarityE.COMMON, template, []);

    private static InstanceInfo Instance(InstanceType type, string? playerId, string? adventureId, string template)
        => new(type, "instance-a", playerId, adventureId, template, "127.0.0.1", 19132, true, false);

    [Fact]
    public void TheStarterKitRefillsTheHotbarAndTopsUpWhatWasUsed()
    {
        var inventory = new Apace.DB.Models.Player.Inventory();
        inventory.AddItems("pickaxe", [new Apace.DB.Models.Common.NonStackableItemInstance("worn", 90), new Apace.DB.Models.Common.NonStackableItemInstance("fresh", 5)]);
        inventory.AddItems("dirt", 40);
        Dictionary<string, int> kit = new() { ["shovel"] = 1, ["pickaxe"] = 1, ["chicken"] = 2 };

        Apace.DB.Models.Player.Hotbar hotbar = TutorialAdventure.FillWithStarterKit(inventory, kit, id => id is "chicken" or "dirt");

        Assert.Equal("shovel", hotbar.Items[0]!.Uuid);
        Assert.Equal(("pickaxe", "fresh"), (hotbar.Items[1]!.Uuid, hotbar.Items[1]!.InstanceId));
        Assert.Equal(("chicken", 2), (hotbar.Items[2]!.Uuid, hotbar.Items[2]!.Count));
        Assert.All(hotbar.Items.Skip(3), Assert.Null);
        Assert.Single(inventory.GetItemInstances("shovel"));
        Assert.Equal(2, inventory.GetItemCount("chicken"));
        Assert.Equal(40, inventory.GetItemCount("dirt"));

        Apace.DB.Models.Player.Hotbar again = TutorialAdventure.FillWithStarterKit(inventory, kit, id => id is "chicken" or "dirt");
        Assert.Single(inventory.GetItemInstances("shovel"));
        Assert.Equal(2, inventory.GetItemCount("chicken"));
        Assert.Equal(hotbar.Items[0]!.InstanceId, again.Items[0]!.InstanceId);
    }

    [Fact]
    public void OnlyTheTutorialAdventureRestartsAfterADeath()
    {
        Assert.True(TutorialAdventure.RestartsAfterDeath(_staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, "adventure", TutorialTemplate)));
        Assert.False(TutorialAdventure.RestartsAfterDeath(_staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, "adventure", CommonTemplate)));
        Assert.False(TutorialAdventure.RestartsAfterDeath(_staticData, Instance(InstanceType.ENCOUNTER, null, "encounter", TutorialTemplate)));
        Assert.False(TutorialAdventure.RestartsAfterDeath(_staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, null, TutorialTemplate)));
    }

    [Fact]
    public void DyingInTheTutorialKeepsTheItems()
    {
        Assert.False(AdventureDeathLoss.LosesItems(_staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, "adventure", TutorialTemplate)));
        Assert.False(AdventureDeathLoss.LosesItems(_staticData, Instance(InstanceType.ENCOUNTER, null, "encounter", TutorialTemplate)));
    }

    [Fact]
    public void DyingInAnOrdinaryAdventureLosesTheItems()
    {
        Assert.True(AdventureDeathLoss.LosesItems(_staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, "adventure", CommonTemplate)));
        Assert.True(AdventureDeathLoss.LosesItems(_staticData, Instance(InstanceType.ENCOUNTER, null, "encounter", CommonTemplate)));
        Assert.False(AdventureDeathLoss.LosesItems(_staticData, Instance(InstanceType.PLAY, Player, null, CommonTemplate)));
    }

    [Fact]
    public void TutorialChestTakesTheAdventureOffTheScrollsList()
    {
        var manager = NewManager();
        var adventure = Place(manager, Player, TutorialTemplate);

        bool ended = TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, adventure.Id, TutorialTemplate));

        Assert.True(ended);
        Assert.Empty(manager.GetAllPlayerAdventures(Player));
        Assert.Null(manager.GetAdventureWithId(adventure.Id));
        Assert.Null(manager.GetPlayerAdventureWithId(Player, adventure.Id));
    }

    [Fact]
    public void ChestOfAnOrdinaryAdventureLeavesItListed()
    {
        var manager = NewManager();
        var adventure = Place(manager, Player, CommonTemplate);

        bool ended = TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, adventure.Id, CommonTemplate));

        Assert.False(ended);
        Assert.Equal(adventure.Id, Assert.Single(manager.GetAllPlayerAdventures(Player)).Id);
    }

    [Fact]
    public void TutorialWorldAsAnEncounterIsLeftAlone()
    {
        var manager = NewManager();
        var adventure = Place(manager, Player, TutorialTemplate);

        bool ended = TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.ENCOUNTER, null, adventure.Id, TutorialTemplate));

        Assert.False(ended);
        Assert.Single(manager.GetAllPlayerAdventures(Player));
    }

    [Fact]
    public void AnotherPlayersAdventureIsNotEnded()
    {
        var manager = NewManager();
        var adventure = Place(manager, OtherPlayer, TutorialTemplate);

        bool ended = TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, adventure.Id, TutorialTemplate));

        Assert.False(ended);
        Assert.Single(manager.GetAllPlayerAdventures(OtherPlayer));
    }

    [Fact]
    public void SecondChestDoesNothing()
    {
        var manager = NewManager();
        var adventure = Place(manager, Player, TutorialTemplate);
        InstanceInfo instance = Instance(InstanceType.PLAYER_ADVENTURE, Player, adventure.Id, TutorialTemplate);

        Assert.True(TutorialAdventure.EndAfterChest(manager, _staticData, instance));
        Assert.False(TutorialAdventure.EndAfterChest(manager, _staticData, instance));
    }

    [Fact]
    public void OtherAdventuresOfThePlayerStayListed()
    {
        var manager = NewManager();
        var tutorial = Place(manager, Player, TutorialTemplate);
        var other = Place(manager, OtherPlayer, CommonTemplate);

        TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, tutorial.Id, TutorialTemplate));

        Assert.Equal(other.Id, Assert.Single(manager.GetAllPlayerAdventures(OtherPlayer)).Id);
    }

    [Fact]
    public void ACrystalRightAfterTheEndPlacesANewAdventure()
    {
        var manager = NewManager();
        var tutorial = Place(manager, Player, TutorialTemplate);
        TutorialAdventure.EndAfterChest(manager, _staticData, Instance(InstanceType.PLAYER_ADVENTURE, Player, tutorial.Id, TutorialTemplate));

        var next = Place(manager, Player, CommonTemplate, Start + 10_000);

        Assert.NotEqual(tutorial.Id, next.Id);
        Assert.Equal(next.Id, Assert.Single(manager.GetAllPlayerAdventures(Player)).Id);
    }
}
