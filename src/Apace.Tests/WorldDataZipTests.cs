using Apace.Buildplate.Model;
using Serilog;

namespace Apace.Tests;

// Creator Mod exports carry a preview.png at the ZIP root next to region/
// entities/buildplate_metadata.json. The importer must load such ZIPs fine and
// simply ignore the image (and any other extra entries) — it only consumes the
// metadata and the region/entities .mca files.
public sealed class WorldDataZipTests
{
    private static readonly (string Dir, string Name)[] McaFiles =
    [
        ("region", "r.0.0.mca"), ("region", "r.0.-1.mca"), ("region", "r.-1.0.mca"), ("region", "r.-1.-1.mca"),
        ("entities", "r.0.0.mca"), ("entities", "r.0.-1.mca"), ("entities", "r.-1.0.mca"), ("entities", "r.-1.-1.mca"),
    ];

    private const string Metadata = """{"version":1,"size":16,"offset":63,"night":false}""";

    private static MemoryStream BuildZip(bool withPreviewImage)
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (dir, name) in McaFiles)
            {
                var entry = zip.CreateEntry($"{dir}/{name}");
                using (var entryStream = entry.Open())
                {
                    entryStream.Write([1, 2, 3, 4]);
                }
            }

            var metadataEntry = zip.CreateEntry("buildplate_metadata.json");
            using (var metadataStream = metadataEntry.Open())
            {
                metadataStream.Write(System.Text.Encoding.UTF8.GetBytes(Metadata));
            }

            if (withPreviewImage)
            {
                var previewEntry = zip.CreateEntry("preview.png");
                using (var previewStream = previewEntry.Open())
                {
                    previewStream.Write([137, 80, 78, 71, 13, 10, 26, 10]);
                }

                var junkEntry = zip.CreateEntry("extra/junk.txt");
                using (var junkStream = junkEntry.Open())
                {
                    junkStream.Write([106, 117, 110, 107]);
                }
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task ZipWithPreviewImageImportsAndIgnoresTheImage()
    {
        using var zip = BuildZip(withPreviewImage: true);

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(16, worldData.Size);
        Assert.Equal(63, worldData.Offset);
        Assert.False(worldData.Night);
        Assert.NotEmpty(worldData.ServerData);
    }

    [Fact]
    public async Task ZipWithoutPreviewImageImports()
    {
        using var zip = BuildZip(withPreviewImage: false);

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(16, worldData.Size);
    }
}
