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
        => Assert.Equal(ResourcePackController.DefaultVersion, ResourcePackController.Describe(version).ResourcePackVersion);

    [Fact]
    public void TheManifestVersionIsReadFromThePack()
    {
        string path = Path.Combine(Path.GetTempPath(), $"pack-{Guid.NewGuid():N}.zip");
        try
        {
            var inner = new MemoryStream();
            using (var mcpack = new System.IO.Compression.ZipArchive(inner, System.IO.Compression.ZipArchiveMode.Create, true))
            using (var writer = new StreamWriter(mcpack.CreateEntry("manifest.json").Open()))
            {
                writer.Write("{\"header\":{\"version\":[2026,1128,7]}}");
            }

            using (var outer = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            {
                inner.Position = 0;
                using var entry = outer.CreateEntry("genoa.mcpack").Open();
                inner.CopyTo(entry);
            }

            Assert.True(ResourcePackController.TryReadManifestVersion(path, out string version));
            Assert.Equal("2026.1128.07", version);
            Assert.True(File.Exists(path + ".version"));
            Assert.True(ResourcePackController.TryReadManifestVersion(path, out string cached));
            Assert.Equal("2026.1128.07", cached);
            Assert.False(ResourcePackController.TryReadManifestVersion(path + ".missing", out _));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".version");
        }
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
