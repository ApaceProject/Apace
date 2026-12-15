using Microsoft.Data.Sqlite;
using Serilog;
using Apace.Buildplate.Model;
using Apace.BuildplateImporter;
using Apace.DB;
using Apace.DB.Models.Global;
using Apace.ObjectStore.Client;
using Apace.ObjectStore.Server;

namespace Apace.Tests;

// Metadata v2 (spec §2): the optional name/description/tags/type/price/author
// fields ride along in the same buildplate_metadata.json that carries the v1
// size/offset/night (the file keeps "version": 1). The import must store
// them, and — the hard rule — unknown/future metadata properties must never
// break an import (a v1-only consumer keeps working on v2 files).
[Collection("Database")]
public sealed class BuildplateMetadataV2Tests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-metadata-v2-" + Guid.NewGuid().ToString("N")));
    private readonly int _port;
    private readonly NetworkServer _server;
    private readonly Task _runTask;
    private readonly EarthDB _earthDB;

    private static readonly (string Dir, string Name)[] McaFiles =
    [
        ("region", "r.0.0.mca"), ("region", "r.0.-1.mca"), ("region", "r.-1.0.mca"), ("region", "r.-1.-1.mca"),
        ("entities", "r.0.0.mca"), ("entities", "r.0.-1.mca"), ("entities", "r.-1.0.mca"), ("entities", "r.-1.-1.mca"),
    ];

    // The v2 metadata with EXTRA unknown future properties — exactly the
    // forward-compatibility case the spec demands an importer survives.
    private const string V2MetadataWithUnknownFields = """
        {"version":1,"size":16,"offset":63,"night":false,
         "name":"The Ruined Shrine","description":"A short atmospheric adventure in an overgrown shrine.",
         "tags":["parkour","pvp"],"type":"adventure","price":120,
         "author":{"name":"KotPasztet","discordId":"123456789012345678","avatarUrl":"https://cdn.discordapp.com/avatars/a.png","futureAuthorField":true},
         "recommendedItems":[{"id":"stone_sword","count":2},{"id":"minecraft:torch"}],
         "someFutureField":{"nested":["unknown"]},"anotherFutureOne":42}
        """;

    private const string V1Metadata = """{"version":1,"size":16,"offset":63,"night":false}""";

    public BuildplateMetadataV2Tests()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        _port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _server = new NetworkServer(new Server(new DataStore(Directory.CreateDirectory(Path.Combine(_root.FullName, "object_store")))), _port);
        _runTask = _server.RunAsync();

        _earthDB = EarthDB.Open(Path.Combine(_root.FullName, "earth.db"));
    }

    public void Dispose()
    {
        _server.Dispose();
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _root.Delete(true);
    }

    private static MemoryStream BuildZip(string metadata, bool withPreviewImage = false)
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
                metadataStream.Write(System.Text.Encoding.UTF8.GetBytes(metadata));
            }

            if (withPreviewImage)
            {
                var previewEntry = zip.CreateEntry(WorldData.PreviewImageFileName);
                using var previewStream = previewEntry.Open();
                previewStream.Write([137, 80, 78, 71, 13, 10, 26, 10]);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private async Task<ObjectStoreClient> ConnectAsync()
    {
        var client = await ObjectStoreClient.ConnectAsync($"127.0.0.1:{_port}");

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                string? ping = await client.StoreAsync("ping"u8.ToArray());
                if (ping is not null)
                {
                    return client;
                }
            }
            catch (Exception) when (attempt < 20)
            {
            }

            if (attempt >= 20)
            {
                throw new InvalidOperationException("ObjectStore test server never became reachable");
            }

            await Task.Delay(50);
        }
    }

    private async Task<TemplateBuildplate?> GetStoredTemplateAsync(string templateId)
        => (await new EarthDB.ObjectQuery(false)
            .GetBuildplate(templateId)
            .ExecuteAsync(_earthDB))
            .GetBuildplate(templateId);

    [Fact]
    public async Task ImportSucceedsWithV2MetadataAndUnknownFutureProperties()
    {
        ObjectStoreClient objectStore = await ConnectAsync();
        await using var importer = new Importer(_earthDB, null, objectStore, Log.Logger);

        string templateId = Guid.NewGuid().ToString();
        using var zip = BuildZip(V2MetadataWithUnknownFields, withPreviewImage: true);

        var result = await importer.ImportTemplateAsync(templateId, "file-name-fallback", zip, shopPrice: 120);

        Assert.True(result.Stored);

        TemplateBuildplate? template = await GetStoredTemplateAsync(templateId);

        Assert.NotNull(template);

        // The metadata name wins over the file-name fallback (spec §2).
        Assert.Equal("The Ruined Shrine", template!.Name);
        Assert.Equal("A short atmospheric adventure in an overgrown shrine.", template.Description);
        Assert.Equal(["parkour", "pvp"], template.Tags);
        Assert.Equal("adventure", template.Type);
        Assert.Equal("KotPasztet", template.Author?.Name);
        Assert.Equal("123456789012345678", template.Author?.DiscordId);
        Assert.Equal("https://cdn.discordapp.com/avatars/a.png", template.Author?.AvatarUrl);
        Assert.Equal(120, template.ShopPrice);
        Assert.NotNull(template.RecommendedItems);
        Assert.Equal(
        [
            new RecommendedItemR("stone_sword", 2),
            new RecommendedItemR("minecraft:torch", 1),
        ], template.RecommendedItems);

        // The thumbnail rides along in the stored world data (nothing is lost).
        byte[]? serverData = await objectStore.GetAsync(template.ServerDataObjectId);
        Assert.NotNull(serverData);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], WorldData.ReadPreviewImage(new MemoryStream(serverData!)));
    }

    [Fact]
    public async Task PlainV1ImportStaysValidWithoutV2Fields()
    {
        ObjectStoreClient objectStore = await ConnectAsync();
        await using var importer = new Importer(_earthDB, null, objectStore, Log.Logger);

        string templateId = Guid.NewGuid().ToString();
        using var zip = BuildZip(V1Metadata);

        var result = await importer.ImportTemplateAsync(templateId, "plain-v1-fallback", zip);

        Assert.True(result.Stored);

        TemplateBuildplate? template = await GetStoredTemplateAsync(templateId);

        Assert.NotNull(template);
        Assert.Equal("plain-v1-fallback", template!.Name);
        Assert.Null(template.Description);
        Assert.Null(template.Tags);
        Assert.Null(template.Type);
        Assert.Null(template.Author);
        Assert.Null(template.ShopPrice);
        Assert.Null(template.RecommendedItems);
    }

    [Fact]
    public async Task PriceComesOnlyFromThePanelFieldNotTheFileSuggestion()
    {
        // The file suggests 120 (spec §2), but the panel's price field is the
        // authoritative one (spec §8): a shop price of null = not on the shop.
        ObjectStoreClient objectStore = await ConnectAsync();
        await using var importer = new Importer(_earthDB, null, objectStore, Log.Logger);

        string templateId = Guid.NewGuid().ToString();
        using var zip = BuildZip(V2MetadataWithUnknownFields);

        var result = await importer.ImportTemplateAsync(templateId, "no-shop-price", zip, shopPrice: null);

        Assert.True(result.Stored);

        TemplateBuildplate? template = await GetStoredTemplateAsync(templateId);

        Assert.NotNull(template);
        Assert.Null(template!.ShopPrice);
        // The v2 name still wins.
        Assert.Equal("The Ruined Shrine", template.Name);
    }

    [Fact]
    public async Task LoadFromZipParsesTheV2Fields()
    {
        using var zip = BuildZip(V2MetadataWithUnknownFields);

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(16, worldData!.Size);
        Assert.Equal(63, worldData.Offset);
        Assert.False(worldData.Night);

        Assert.NotNull(worldData.Metadata);
        Assert.Equal("The Ruined Shrine", worldData.Metadata!.Name);
        Assert.Equal(["parkour", "pvp"], worldData.Metadata.Tags);
        Assert.Equal("adventure", worldData.Metadata.Type);
        Assert.Equal(120, worldData.Metadata.Price);
        Assert.Equal("KotPasztet", worldData.Metadata.Author?.Name);
    }

    [Fact]
    public async Task AMalformedV2SectionNeverBreaksTheV1Import()
    {
        // "tags" with a wrong type is unreadable as v2 — the v1 values must
        // still import (the v2 section is dropped instead).
        using var zip = BuildZip("""{"version":1,"size":32,"offset":50,"night":true,"tags":"not-a-list"}""");

        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);

        Assert.NotNull(worldData);
        Assert.Equal(32, worldData!.Size);
        Assert.Equal(50, worldData.Offset);
        Assert.True(worldData.Night);
        Assert.Null(worldData.Metadata);
    }

    [Fact]
    public async Task ReadMetadataReadsOnlyTheMetadataWithoutWorldValidation()
    {
        await using var withMetadata = BuildZip(V2MetadataWithUnknownFields);
        Assert.Equal(120, (await WorldData.ReadMetadataAsync(withMetadata, Log.Logger))?.Price);

        // A zip without metadata has no suggestion.
        await using var withoutMetadata = BuildZipWithoutMetadata();
        Assert.Null(await WorldData.ReadMetadataAsync(withoutMetadata, Log.Logger));
    }

    private static MemoryStream BuildZipWithoutMetadata()
    {
        var stream = new MemoryStream();
        using var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true);
        var entry = zip.CreateEntry("anything.txt");
        using var entryStream = entry.Open();
        entryStream.Write([1, 2, 3]);

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void ReadPreviewImageReturnsTheEntryOrNull()
    {
        using var withPreview = BuildZip(V1Metadata, withPreviewImage: true);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], WorldData.ReadPreviewImage(withPreview));

        using var withoutPreview = BuildZip(V1Metadata);
        Assert.Null(WorldData.ReadPreviewImage(withoutPreview));
    }
}
