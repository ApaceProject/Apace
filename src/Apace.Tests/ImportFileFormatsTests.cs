using Apace.BuildplateImporter;

namespace Apace.Tests;

// The import accepts the Apace .buildplate format (Apace Creator Mod
// exports) next to the existing .zip (Apace/Vienna) and .json (Project
// Earth) files; everything else stays rejected.
public sealed class ImportFileFormatsTests
{
    [Theory]
    [InlineData("my-plate.buildplate")]
    [InlineData("MY-PLATE.BUILDPLATE")]
    public void ApaceBuildplateFilesAreAccepted(string fileName)
    {
        Assert.True(ImportFileFormats.IsApaceBuildplate(fileName));
        Assert.True(ImportFileFormats.IsWorldDataZip(fileName));
        Assert.True(ImportFileFormats.IsAccepted(fileName));
    }

    [Fact]
    public void ExistingFormatsStayAccepted()
    {
        Assert.True(ImportFileFormats.IsZip("world.zip"));
        Assert.True(ImportFileFormats.IsWorldDataZip("world.zip"));
        Assert.True(ImportFileFormats.IsAccepted("world.zip"));

        Assert.True(ImportFileFormats.IsProjectEarthJson("plate.json"));
        Assert.True(ImportFileFormats.IsAccepted("plate.json"));
        Assert.False(ImportFileFormats.IsWorldDataZip("plate.json"));
    }

    [Theory]
    [InlineData("preview.png")]
    [InlineData("archive.tar.gz")]
    [InlineData("noextension")]
    [InlineData("")]
    public void UnknownFormatsAreRejected(string fileName)
    {
        Assert.False(ImportFileFormats.IsAccepted(fileName));
    }
}
