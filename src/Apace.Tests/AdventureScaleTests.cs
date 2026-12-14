using Apace.ApiServer;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Types.Buildplates;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

public sealed class AdventureScaleTests
{
    private const double FourThirds = 4.0 / 3.0;

    [Theory]
    [InlineData(InstanceType.ENCOUNTER)]
    [InlineData(InstanceType.PLAYER_ADVENTURE)]
    public void AdventuresUseTheConfiguredScale(InstanceType type)
    {
        Assert.Equal(1.0, BuildplatesController.InstanceBlocksPerMeter(type, true, 1, 4, 1.0));
        Assert.Equal(FourThirds, BuildplatesController.InstanceBlocksPerMeter(type, true, 1, 4, FourThirds));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(FourThirds)]
    public void PlayAndBuildIgnoreTheAdventureScale(double adventureScale)
    {
        Assert.Equal(4, BuildplatesController.InstanceBlocksPerMeter(InstanceType.PLAY, true, 1, 4, adventureScale));
        Assert.Equal(1, BuildplatesController.InstanceBlocksPerMeter(InstanceType.BUILD, true, 1, 4, adventureScale));
        Assert.Equal(33, BuildplatesController.InstanceBlocksPerMeter(InstanceType.BUILD, false, 33, 4, adventureScale));
    }

    [Fact]
    public void FloorClearanceScalesWithTheAdventureScale()
    {
        var offset = BuildplatesController.InstanceOffset(InstanceType.ENCOUNTER, "00000000-0000-0000-0000-000000000000", 35, null, FourThirds);
        Assert.Equal(35 + 0.1 * FourThirds, offset.Y, 10);
    }

    [Theory]
    [InlineData(1.0, "\"blocksPerMeter\":1,")]
    [InlineData(FourThirds, "\"blocksPerMeter\":1.3333333333333333,")]
    [InlineData(4.0, "\"blocksPerMeter\":4,")]
    public void ScaleSerializesAsAJsonNumber(double value, string expected)
    {
        var json = Apace.Common.Json.Serialize(new { blocksPerMeter = value, isFullSize = true });
        Assert.Contains(expected, json);
    }

    [Fact]
    public void ConfiguredScaleIsClamped()
    {
        Assert.Equal(1.0, Program.ClampAdventureBlocksPerMeter(double.NaN));
        Assert.Equal(0.25, Program.ClampAdventureBlocksPerMeter(0));
        Assert.Equal(32, Program.ClampAdventureBlocksPerMeter(100));
        Assert.Equal(FourThirds, Program.ClampAdventureBlocksPerMeter(FourThirds));
    }
}
