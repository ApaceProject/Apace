using Apace.Buildplate.Model;
using Serilog;

namespace Apace.Tests;

// Creator Mod exports carry a preview.png at the ZIP root next to region/
// entities/buildplate_metadata.json. The .buildplate format allows additional
// entries (extra data, future improvements — e.g. a future adventure JSON), and
// the importer must not lose any of them: extra entries are carried over into
// the stored world data, byte-identical (the import only consumes the
// metadata and the region/entities .mca files).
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
                using var entryStream = entry.Open();
                entryStream.Write([1, 2, 3, 4]);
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

                var adventureEntry = zip.CreateEntry("adventure.json");
                using (var adventureStream = adventureEntry.Open())
                {
                    adventureStream.Write(System.Text.Encoding.UTF8.GetBytes("""{"future":true}"""));
                }
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task ZipWithPreviewImageImportsAndKeepsEveryExtraEntry()
    {
        using var zip = BuildZip(withPreviewImage: true);

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(16, worldData!.Size);
        Assert.Equal(63, worldData.Offset);
        Assert.False(worldData.Night);
        Assert.NotEmpty(worldData.ServerData);

        // The stored world data keeps every unknown entry byte-identical — the
        // import consumes only the metadata and the .mca files, but it loses
        // nothing (extra data and a future adventure JSON included).
        using var serverData = new MemoryStream(worldData.ServerData);
        using var serverDataZip = new System.IO.Compression.ZipArchive(serverData);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], ReadEntry(serverDataZip, "preview.png"));
        Assert.Equal([106, 117, 110, 107], ReadEntry(serverDataZip, "extra/junk.txt"));
        Assert.Equal("""{"future":true}""", System.Text.Encoding.UTF8.GetString(ReadEntry(serverDataZip, "adventure.json")));
        Assert.Equal(Metadata, System.Text.Encoding.UTF8.GetString(ReadEntry(serverDataZip, "buildplate_metadata.json")));
        Assert.Equal([1, 2, 3, 4], ReadEntry(serverDataZip, "region/r.0.0.mca"));

        // Loading the stored world data again (the preview regeneration path)
        // is idempotent: the same entries round-trip and the metadata parses.
        WorldData? reloaded = await WorldData.LoadFromZipAsync(new MemoryStream(worldData.ServerData), Log.Logger);
        Assert.NotNull(reloaded);
        Assert.Equal(16, reloaded!.Size);
    }

    [Fact]
    public async Task ZipWithoutPreviewImageImports()
    {
        using var zip = BuildZip(withPreviewImage: false);

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(16, worldData!.Size);
    }

    // The Creator Mod export carries an authoring/ part (the plate as built:
    // command blocks, barrier markers, the chest as placed) for re-importing
    // into the mod — that copy is the mod's, not the panel's. The panel plays
    // the clean plate: an import stores the top-level world only, and the
    // authoring part never reaches the stored world data.
    [Fact]
    public async Task ZipWithAnAuthoringPartStoresOnlyTheCleanWorld()
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (dir, name) in McaFiles)
            {
                var entry = zip.CreateEntry($"{dir}/{name}");
                using var entryStream = entry.Open();
                entryStream.Write([1, 2, 3, 4]);
            }

            var metadataEntry = zip.CreateEntry("buildplate_metadata.json");
            using (var metadataStream = metadataEntry.Open())
            {
                metadataStream.Write(System.Text.Encoding.UTF8.GetBytes(Metadata));
            }

            var authoringRegion = zip.CreateEntry("authoring/region/r.0.0.mca");
            using (var authoringRegionStream = authoringRegion.Open())
            {
                authoringRegionStream.Write([9, 9, 9, 9]);
            }

            var authoringEntities = zip.CreateEntry("authoring/entities/r.0.0.mca");
            using (var authoringEntitiesStream = authoringEntities.Open())
            {
                authoringEntitiesStream.Write([7, 7, 7, 7]);
            }
        }

        stream.Position = 0;
        WorldData? worldData = await WorldData.LoadFromZipAsync(stream, Log.Logger);

        Assert.NotNull(worldData);
        using var serverData = new MemoryStream(worldData!.ServerData);
        using var serverDataZip = new System.IO.Compression.ZipArchive(serverData);
        Assert.DoesNotContain(serverDataZip.Entries, entry => entry.FullName.StartsWith("authoring/", StringComparison.Ordinal));
        Assert.Equal(8 + 1, serverDataZip.Entries.Count); // the .mca files + metadata, no authoring part
        Assert.Equal([1, 2, 3, 4], ReadEntry(serverDataZip, "region/r.0.0.mca"));
    }

    private static byte[] ReadEntry(System.IO.Compression.ZipArchive zip, string name)
    {
        using var ms = new MemoryStream();
        using var entryStream = zip.GetEntry(name)!.Open();
        entryStream.CopyTo(ms);
        return ms.ToArray();
    }
}
