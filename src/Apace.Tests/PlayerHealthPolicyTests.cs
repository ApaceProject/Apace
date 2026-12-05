using Apace.ApiServer.Utils;

namespace Apace.Tests;

public sealed class PlayerHealthPolicyTests
{
    private static readonly BuildplateInstancesManager.InstanceType[] HealthTypes =
    [
        BuildplateInstancesManager.InstanceType.PLAY,
        BuildplateInstancesManager.InstanceType.SHARED_PLAY,
        BuildplateInstancesManager.InstanceType.ENCOUNTER,
        BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE,
    ];

    private static readonly BuildplateInstancesManager.InstanceType[] NonHealthTypes =
    [
        BuildplateInstancesManager.InstanceType.BUILD,
        BuildplateInstancesManager.InstanceType.SHARED_BUILD,
    ];

    [Fact]
    public void SettingOffKeepsTheStoredHealth()
    {
        foreach (var type in HealthTypes)
        {
            Assert.Equal(7f, PlayerHealthPolicy.InitialHealth(false, type, 7, 20f));
            Assert.Equal(20f, PlayerHealthPolicy.InitialHealth(false, type, 35, 20f));
        }
    }

    [Fact]
    public void SettingOnStartsAtMaxIncludingTheBoost()
    {
        foreach (var type in HealthTypes)
        {
            Assert.Equal(20f, PlayerHealthPolicy.InitialHealth(true, type, 7, 20f));
            Assert.Equal(24f, PlayerHealthPolicy.InitialHealth(true, type, 7, 24f));
        }
    }

    [Fact]
    public void BuildSessionsIgnoreStoredHealthEitherWay()
    {
        foreach (var type in NonHealthTypes)
        {
            Assert.Equal(20f, PlayerHealthPolicy.InitialHealth(false, type, 3, 20f));
            Assert.Equal(20f, PlayerHealthPolicy.InitialHealth(true, type, 3, 20f));
        }
    }

    [Fact]
    public void DisconnectWriteBackOnlyWhenOffAndTheTypeUsesHealth()
    {
        foreach (var type in HealthTypes)
        {
            Assert.True(PlayerHealthPolicy.PersistsOnDisconnect(false, type));
            Assert.False(PlayerHealthPolicy.PersistsOnDisconnect(true, type));
        }

        foreach (var type in NonHealthTypes)
        {
            Assert.False(PlayerHealthPolicy.PersistsOnDisconnect(false, type));
            Assert.False(PlayerHealthPolicy.PersistsOnDisconnect(true, type));
        }
    }

    [Theory]
    [InlineData(6.2f, 7)]
    [InlineData(20f, 20)]
    [InlineData(0f, 10)]
    [InlineData(-3f, 10)]
    public void HealthAfterSessionKeepsDamageAndDeathLeavesHalf(float reported, int expected)
        => Assert.Equal(expected, PlayerHealthPolicy.HealthAfterSession(reported));

    [Theory]
    [InlineData(false, 7, 20, 7)]
    [InlineData(false, 35, 20, 20)]
    [InlineData(true, 7, 20, 20)]
    [InlineData(true, 7, 24, 24)]
    public void ProfileHealth(bool resets, int stored, int max, int expected)
        => Assert.Equal(expected, PlayerHealthPolicy.ProfileHealth(resets, stored, max));
}
