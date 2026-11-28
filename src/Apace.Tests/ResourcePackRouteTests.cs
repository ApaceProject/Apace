using Apace.ApiServer.Controllers.EarthApi;

namespace Apace.Tests;

public sealed class ResourcePackRouteTests
{
    [Fact]
    public void TheDefaultVersionIsUnchanged()
    {
        var pack = ResourcePackController.Describe(ResourcePackController.DefaultVersion);

        Assert.Equal("2020.1214.04", pack.ResourcePackVersion);
        Assert.Equal([2020, 1214, 4], pack.ParsedResourcePackVersion);
        Assert.Equal("dba38e59-091a-4826-b76a-a08d7de5a9e2", pack.ResourcePackId);
    }

    [Fact]
    public void AConfiguredVersionIsAnnouncedAndParsed()
    {
        var pack = ResourcePackController.Describe("2026.1128.07");

        Assert.Equal("2026.1128.07", pack.ResourcePackVersion);
        Assert.Equal([2026, 1128, 7], pack.ParsedResourcePackVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2020.1214")]
    [InlineData("a.b.c")]
    [InlineData("2020.-1.4")]
    public void AMalformedVersionFallsBackToTheDefault(string version)
    {
        Assert.Equal(ResourcePackController.DefaultVersion, ResourcePackController.Describe(version).ResourcePackVersion);
    }

    [Fact]
    public void TheVersionedRouteIsServedWithAndWithoutTheLeadingSegment()
    {
        string[] templates = [.. typeof(ResourcePackController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), false)
            .Cast<Microsoft.AspNetCore.Mvc.RouteAttribute>()
            .Select(route => route.Template)];

        Assert.Contains("1/api/v{version:apiVersion}/resourcepacks/2020.1217.02/default", templates);
        Assert.Contains("api/v{version:apiVersion}/resourcepacks/2020.1217.02/default", templates);
    }
}
