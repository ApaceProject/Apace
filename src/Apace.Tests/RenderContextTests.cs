using Apace.TileRenderer;

namespace Apace.Tests;

public class RenderContextTests
{
    [Theory]
    [InlineData("highway", "motorway")]       // the OSM tag (database source)
    [InlineData("highway", "motorway_link")]
    [InlineData("highway", "trunk")]
    [InlineData("highway", "trunk_link")]
    [InlineData("highway", "primary")]
    [InlineData("highway", "primary_link")]
    [InlineData("highway", "secondary")]
    [InlineData("highway", "secondary_link")]
    [InlineData("transportation", "motorway")] // the MapTiler layer class
    [InlineData("transportation", "motorway_link")]
    [InlineData("transportation", "trunk")]
    [InlineData("transportation", "trunk_link")]
    [InlineData("transportation", "primary")]
    [InlineData("transportation", "primary_link")]
    [InlineData("transportation", "secondary")]
    [InlineData("transportation", "secondary_link")]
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
    public void EveryRoadClassHasABuiltinFallbackUnderBothTagNames()
    {
        var ctx = new RenderContext(new(), new());

        string[] highwayClasses =
        {
            "motorway", "motorway_link", "trunk", "trunk_link",
            "primary", "primary_link", "secondary", "secondary_link",
            "tertiary", "tertiary_link", "unclassified", "residential",
            "footway", "bridleway", "path", "cycleway",
        };
        foreach (string cls in highwayClasses)
        {
            Assert.True(ctx.TryGetLayer("highway", cls, out _), $"highway/{cls} lost");
        }

        Assert.True(ctx.TryGetLayer("highway", "tertiary", out var tertiary));
        Assert.Equal(RenderLayer.LAYER_HIGHWAY_MINOR, tertiary);
        Assert.True(ctx.TryGetLayer("highway", "unclassified", out var unclassified));
        Assert.Equal(RenderLayer.LAYER_HIGHWAY_SERVICE, unclassified);
        Assert.True(ctx.TryGetLayer("highway", "footway", out var footway));
        Assert.Equal(RenderLayer.LAYER_FOOTPATH, footway);
    }

    [Fact]
    public void OtherUnmappedClassesStillFallThrough()
    {
        var ctx = new RenderContext(new(), new());

        Assert.False(ctx.TryGetLayer("landuse", "forest", out _));
        Assert.False(ctx.TryGetLayer("building", "yes", out _));
    }
}
