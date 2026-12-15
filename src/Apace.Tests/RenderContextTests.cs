using Apace.TileRenderer;

namespace Apace.Tests;

public class RenderContextTests
{
    [Theory]
    [InlineData("highway", "motorway")]       // the OSM tag (database source)
    [InlineData("highway", "trunk")]
    [InlineData("transportation", "motorway")] // the MapTiler layer class
    [InlineData("transportation", "trunk")]
    public void BiggestRoadsDrawWithoutATagMapEntry(string tagName, string tagValue)
    {
        var ctx = new RenderContext(new(), new());

        bool found = ctx.TryGetLayer(tagName, tagValue, out var layer);

        Assert.True(found);
        Assert.Equal(RenderLayer.LAYER_HIGHWAY_MAJOR, layer);
    }

    [Fact]
    public void TagMapEntryWinsOverTheBuiltinRoadFallback()
    {
        var ctx = new RenderContext(new(), new()
        {
            ["highway"] = new() { ["motorway"] = RenderLayer.LAYER_WATER },
        });

        bool found = ctx.TryGetLayer("highway", "motorway", out var layer);

        Assert.True(found);
        Assert.Equal(RenderLayer.LAYER_WATER, layer);
    }

    [Fact]
    public void TagMapStarDefaultWinsOverTheBuiltinRoadFallback()
    {
        var ctx = new RenderContext(new(), new()
        {
            ["transportation"] = new() { ["*"] = RenderLayer.LAYER_HIGHWAY_MINOR },
        });

        bool found = ctx.TryGetLayer("transportation", "motorway", out var layer);

        Assert.True(found);
        Assert.Equal(RenderLayer.LAYER_HIGHWAY_MINOR, layer);
    }

    [Fact]
    public void OtherUnmappedClassesStillFallThrough()
    {
        var ctx = new RenderContext(new(), new());

        Assert.False(ctx.TryGetLayer("highway", "path", out _));
        Assert.False(ctx.TryGetLayer("landuse", "forest", out _));
    }
}
