using Apace.ApiServer.Utils;
using InstanceInfo = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceInfo;
using InstanceType = Apace.ApiServer.Utils.BuildplateInstancesManager.InstanceType;

namespace Apace.Tests;

[Collection(AdventureDeathLossCollection.Name)]
public sealed class AdventureDeathLossOptionTests : IDisposable
{
    private const string Player = "0a1b2c3d4e5f6071";
    private const string TutorialTemplate = "42c2d6a1-23a0-5d0b-961f-2ae40335c84f";
    private const string CommonTemplate = "299f2c37-ddb8-a165-1b62-42a2100ef3b9";

    private readonly TempStaticData _data = new();
    private readonly StaticData.StaticData _staticData;

    public AdventureDeathLossOptionTests()
    {
        _data.Write("adventures/tutorial/tutorial-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{TutorialTemplate}}", "weight": 10 } ] }""");
        _data.Write("adventures/common/common-buildplates.json", $$"""{ "buildplates": [ { "templateId": "{{CommonTemplate}}", "weight": 10 } ] }""");
        _staticData = _data.Load();
    }

    public void Dispose()
    {
        AdventureDeathLoss.Enabled = false;
        _data.Dispose();
    }

    private static InstanceInfo Instance(InstanceType type, string? adventureId, string template)
        => new(type, Guid.NewGuid().ToString(), Player, adventureId, template, "127.0.0.1", 19132, true, false);

    [Fact]
    public void TheOptionIsOffByDefault()
        => Assert.False(AdventureDeathLoss.Enabled);

    [Theory]
    [InlineData(InstanceType.ENCOUNTER, null)]
    [InlineData(InstanceType.PLAYER_ADVENTURE, "adventure")]
    public void ADeathInAnAdventureIsNotRecordedWhenTheOptionIsOff(InstanceType type, string? adventureId)
    {
        AdventureDeathLoss.Enabled = false;
        InstanceInfo instance = Instance(type, adventureId, CommonTemplate);

        Assert.False(AdventureDeathLoss.RecordDeath(_staticData, instance, Player));
        Assert.False(AdventureDeathLoss.IsDead(instance.InstanceId, Player));
        Assert.Equal([Player], BuildplateInstancesManager.ConnectedPlayers(Player, [], null, playerId => !AdventureDeathLoss.IsDead(instance.InstanceId, playerId)));
    }

    [Theory]
    [InlineData(InstanceType.ENCOUNTER, null)]
    [InlineData(InstanceType.PLAYER_ADVENTURE, "adventure")]
    public void ADeathInAnAdventureIsRecordedOnceWhenTheOptionIsOn(InstanceType type, string? adventureId)
    {
        AdventureDeathLoss.Enabled = true;
        InstanceInfo instance = Instance(type, adventureId, CommonTemplate);

        Assert.True(AdventureDeathLoss.RecordDeath(_staticData, instance, Player));
        Assert.False(AdventureDeathLoss.RecordDeath(_staticData, instance, Player));
        Assert.True(AdventureDeathLoss.IsDead(instance.InstanceId, Player));
        Assert.True(AdventureDeathLoss.LosesItems(_staticData, instance));

        AdventureDeathLoss.ForgetInstance(instance.InstanceId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeathOutsideAnAdventureIsNeverRecorded(bool enabled)
    {
        AdventureDeathLoss.Enabled = enabled;

        foreach (InstanceType type in new[] { InstanceType.BUILD, InstanceType.PLAY, InstanceType.SHARED_BUILD, InstanceType.SHARED_PLAY })
        {
            InstanceInfo instance = Instance(type, null, CommonTemplate);
            Assert.False(AdventureDeathLoss.RecordDeath(_staticData, instance, Player));
            Assert.False(AdventureDeathLoss.IsDead(instance.InstanceId, Player));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeathInTheTutorialIsRecordedSoItRestartsAndKeepsTheItems(bool enabled)
    {
        AdventureDeathLoss.Enabled = enabled;
        InstanceInfo instance = Instance(InstanceType.PLAYER_ADVENTURE, "adventure", TutorialTemplate);

        Assert.True(AdventureDeathLoss.RecordDeath(_staticData, instance, Player));
        Assert.True(AdventureDeathLoss.IsDead(instance.InstanceId, Player));
        Assert.True(TutorialAdventure.RestartsAfterDeath(_staticData, instance));
        Assert.False(AdventureDeathLoss.LosesItems(_staticData, instance));

        AdventureDeathLoss.ForgetInstance(instance.InstanceId);
    }
}
