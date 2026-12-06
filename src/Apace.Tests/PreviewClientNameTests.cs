using Apace.PreviewGenerator.Registry;

namespace Apace.Tests;

public class PreviewClientNameTests
{
    [Theory]
    [InlineData("minecraft:piston_arm_collision", "minecraft:pistonArmCollision")]
    [InlineData("minecraft:piston_arm_collision_sticky", "minecraft:pistonArmCollision")]
    [InlineData("minecraft:light_gray_glazed_terracotta", "minecraft:silver_glazed_terracotta")]
    [InlineData("minecraft:piston", "minecraft:piston")]
    [InlineData("minecraft:redstone_wire", "minecraft:redstone_wire")]
    public void PreviewsUseTheBlockNamesTheClientKnows(string registryName, string clientName)
    {
        Assert.Equal(clientName, BedrockBlocks.ClientName(registryName));
    }
}
