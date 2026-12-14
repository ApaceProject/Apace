using Serilog;
using Apace.ApiServer;
using Apace.BuildplateImporter;
using Apace.DB;
using Apace.DB.Models.Global;
using Buildplates = Apace.DB.Models.Player.Buildplates;
using Apace.StaticData;

namespace Apace.Tests;

[Collection("Database")]
public sealed class ShopBuildplateSizesTests : IDisposable
{
    private const string SmallId = "e6e84ab3-7374-3445-e57a-14457f0aa51c";
    private const string MediumId = "012c761c-0000-0000-0000-000000000001";
    private const string LargeId = "ca3ecdc1-0000-0000-0000-000000000002";
    private const string OtherId = "11111111-1111-1111-1111-111111111111";

    private static readonly Dictionary<string, int> ClassSizes = new()
    {
        [SmallId] = ShopBuildplateSizes.Small,
        [MediumId] = ShopBuildplateSizes.Medium,
        [LargeId] = ShopBuildplateSizes.Large,
    };

    private readonly TempStaticData _data = new();
    private readonly EarthDB _db;

    public ShopBuildplateSizesTests()
    {
        _db = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    [Theory]
    [InlineData(Playfab.Item.BuidplateSize.Small, 8, 14)]
    [InlineData(Playfab.Item.BuidplateSize.Medium, 16, 33)]
    [InlineData(Playfab.Item.BuidplateSize.Large, 32, 64)]
    public void ClassMapsToSizeAndScale(Playfab.Item.BuidplateSize sizeClass, int size, int scale)
    {
        Assert.Equal(size, ShopBuildplateSizes.SizeFor(sizeClass));
        Assert.Equal(scale, Importer.ScaleFor(size));
    }

    [Fact]
    public void CatalogSizesCoverOnlyTheShopPlates()
    {
        Playfab.Item[] items = [Item(SmallId, Playfab.Item.BuidplateSize.Small), Item(LargeId, Playfab.Item.BuidplateSize.Large), Item(OtherId, Playfab.Item.BuidplateSize.Medium)];

        var sizes = ShopBuildplateSizes.FromCatalog(items, [SmallId, LargeId]);

        Assert.Equal(new Dictionary<string, int> { [SmallId] = 8, [LargeId] = 32 }, sizes);
    }

    private static Playfab.Item Item(string id, Playfab.Item.BuidplateSize size)
        => new(
            true,
            new Playfab.Item.BuildplateData(Guid.Parse(id), 1, size, 1, default, "1"),
            "t",
            "t",
            null,
            default,
            default,
            default,
            Guid.NewGuid(),
            null,
            "",
            "",
            [],
            new Dictionary<string, Playfab.Item.KeywordValues>(),
            [],
            [],
            new Dictionary<string, string>(),
            new Dictionary<string, string>());

    [Fact]
    public async Task MigrationKeepsACustomisedScale()
    {
        await StoreTemplateAsync(SmallId, 16, 20);
        await StoreTemplateAsync(MediumId, 16, 20);
        await StorePlayerAsync("p1", new()
        {
            ["a"] = Plate(SmallId, 16, 20),
            ["b"] = Plate(MediumId, 16, 20),
        });

        Assert.Equal((1, 1), await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger));

        Assert.Equal((8, 20), await TemplateAsync(SmallId));
        Assert.Equal((16, 20), await TemplateAsync(MediumId));
        var p1 = await PlayerAsync("p1");
        Assert.Equal((8, 20), (p1.GetBuildplate("a")!.Size, p1.GetBuildplate("a")!.Scale));
        Assert.Equal((16, 20), (p1.GetBuildplate("b")!.Size, p1.GetBuildplate("b")!.Scale));
        Assert.Equal((0, 0), await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger));
    }

    [Fact]
    public async Task MigrationFixesShopTemplatesAndPlayerCopiesOnly()
    {
        await StoreTemplateAsync(SmallId, 16, 33);
        await StoreTemplateAsync(MediumId, 16, 33);
        await StoreTemplateAsync(LargeId, 16, 33);
        await StoreTemplateAsync(OtherId, 16, 33);
        await StorePlayerAsync("p1", new()
        {
            ["a"] = Plate(SmallId, 16, 33),
            ["b"] = Plate(LargeId, 16, 33),
            ["c"] = Plate(OtherId, 16, 33),
            ["d"] = Plate(MediumId, 16, 33),
        });
        await StorePlayerAsync("p2", new() { ["e"] = Plate(SmallId, 16, 33) });

        var counts = await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger);

        Assert.Equal((2, 3), counts);
        Assert.Equal((8, 14), await TemplateAsync(SmallId));
        Assert.Equal((16, 33), await TemplateAsync(MediumId));
        Assert.Equal((32, 64), await TemplateAsync(LargeId));
        Assert.Equal((16, 33), await TemplateAsync(OtherId));

        var p1 = await PlayerAsync("p1");
        Assert.Equal((8, 14), (p1.GetBuildplate("a")!.Size, p1.GetBuildplate("a")!.Scale));
        Assert.Equal((32, 64), (p1.GetBuildplate("b")!.Size, p1.GetBuildplate("b")!.Scale));
        Assert.Equal((16, 33), (p1.GetBuildplate("c")!.Size, p1.GetBuildplate("c")!.Scale));
        Assert.Equal((16, 33), (p1.GetBuildplate("d")!.Size, p1.GetBuildplate("d")!.Scale));
        Assert.Equal(34, p1.GetBuildplate("a")!.Offset);
        Assert.Equal("world-a", p1.GetBuildplate("a")!.ServerDataObjectId);
        Assert.Equal((8, 14), ((await PlayerAsync("p2")).GetBuildplate("e")!.Size, (await PlayerAsync("p2")).GetBuildplate("e")!.Scale));
    }

    [Fact]
    public async Task MigrationIsIdempotent()
    {
        await StoreTemplateAsync(SmallId, 16, 33);
        await StorePlayerAsync("p1", new() { ["a"] = Plate(SmallId, 16, 33) });

        Assert.Equal((1, 1), await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger));
        Assert.Equal((0, 0), await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger));
    }

    [Fact]
    public async Task MigrationIgnoresMissingTemplatesAndEmptyDatabases()
        => Assert.Equal((0, 0), await ShopBuildplateSizes.MigrateAsync(_db, ClassSizes, Log.Logger));

    private static Buildplates.Buildplate Plate(string templateId, int size, int scale)
        => new(templateId, "plate", size, 34, scale, false, 1, "world-a", "preview-a");

    private async Task StoreTemplateAsync(string id, int size, int scale)
        => await new EarthDB.ObjectQuery(true)
            .UpdateBuildplate(id, new TemplateBuildplate("[SHOP] t", size, 34, scale, false, "world", "preview"))
            .ExecuteAsync(_db);

    private async Task StorePlayerAsync(string playerId, Dictionary<string, Buildplates.Buildplate> plates)
    {
        var buildplates = new Buildplates();
        foreach (var (id, plate) in plates)
        {
            buildplates.AddBuildplate(id, plate);
        }

        await new EarthDB.Query(true).Update("buildplates", playerId, buildplates).ExecuteAsync(_db);
    }

    private async Task<(int Size, int Scale)> TemplateAsync(string id)
    {
        var results = await new EarthDB.ObjectQuery(false).GetBuildplate(id).ExecuteAsync(_db);
        var template = results.GetBuildplate(id)!;
        return (template.Size, template.Scale);
    }

    private async Task<Buildplates> PlayerAsync(string playerId)
        => (await new EarthDB.Query(false).Get("buildplates", playerId, typeof(Buildplates)).ExecuteAsync(_db)).Get<Buildplates>("buildplates");
}
