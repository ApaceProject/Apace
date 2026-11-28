using Apace.ApiServer.Utils;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class LevelRewardsTests
{
    private static PlayerLevels.Level Level(params string[] buildplates)
        => new(1000, 0, [], buildplates);

    [Fact]
    public void PlaceholderBuildplateIdsAreLeftOutOfLevelRewards()
    {
        var rewards = LevelUtils.MakeLevelRewards(Level("TODO"));

        Assert.Empty(rewards.ToApiResponse().Buildplates);
        Assert.Empty(rewards.ToDBRewardsModel().Buildplates);
    }

    [Fact]
    public void RealBuildplateIdsStayInLevelRewards()
    {
        string id = "5c94ce7b-de22-4fd4-8c4c-f3a47cd8b1e6";

        var rewards = LevelUtils.MakeLevelRewards(Level("TODO", id));

        Assert.Equal([id], rewards.ToApiResponse().Buildplates);
    }
}
