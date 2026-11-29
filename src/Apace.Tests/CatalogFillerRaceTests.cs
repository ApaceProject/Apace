using System.Reflection;
using System.Text.Json;
using Apace.ApiServer;
using Apace.ApiServer.Controllers.PlayfabApi;
using Apace.ApiServer.Services;

namespace Apace.Tests;

[Collection("LiveCatalog")]
public sealed class CatalogFillerRaceTests : IDisposable
{
    private const int PieceCount = 400;
    private const string SkinId = "6f1c0a52-8d0b-4a5e-9a52-3a0c1f6d7e11";

    private readonly TempStaticData _data = new();
    private readonly string _assets = Path.Combine(Path.GetTempPath(), $"apace-livecat-{Guid.NewGuid():N}");
    private readonly string _previousAssets;
    private readonly object? _previousStaticData;

    public CatalogFillerRaceTests()
    {
        _previousAssets = Program.MojangAssetsDir;
        _previousStaticData = typeof(Program).GetField("staticData", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        SetAssetsDir(_assets);
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "shop_tabs"));
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "items"));
        _data.Write("playfab/shop_not_search_query_tags.txt", "");
        Program.staticData = _data.Load();

        string catalogDir = LivePersonaCatalog.CatalogDir;
        Directory.CreateDirectory(LivePersonaCatalog.BinariesDir);
        File.WriteAllText(Path.Combine(catalogDir, "packs.json"), JsonSerializer.Serialize(new { defaultPacks = Array.Empty<string>(), categoryLimit = 50, onlySupported = false, fillBlankSlots = true }));

        var items = new List<LivePersonaCatalog.LiveIndexItem>();
        for (int i = 0; i < PieceCount; i++)
        {
            string id = Guid.NewGuid().ToString();
            File.WriteAllBytes(LivePersonaCatalog.BinaryPath(id), [1]);
            items.Add(new LivePersonaCatalog.LiveIndexItem(
                id, $"Piece {i}", "", null, ["tag"], i % 2 == 0 ? "persona_hat" : "persona_back",
                Guid.NewGuid(), "1.0.0", "common", "Someone", null, null, [], null, null,
                DateTime.UtcNow, DateTime.UtcNow, null, false));
        }

        File.WriteAllBytes(LivePersonaCatalog.BinaryPath(SkinId), [1]);
        items.Add(new LivePersonaCatalog.LiveIndexItem(
            SkinId, "Skin", "", null, ["tag"], "persona_skin",
            Guid.NewGuid(), "1.0.0", "common", "Someone", null, null, [], null, null,
            DateTime.UtcNow, DateTime.UtcNow, null, false));

        var index = new LivePersonaCatalog.LiveIndex(DateTimeOffset.UtcNow, items.Count, 0, items, []);
        File.WriteAllText(LivePersonaCatalog.IndexPath, JsonSerializer.Serialize(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        LivePersonaCatalog.Enabled = true;
    }

    public void Dispose()
    {
        LivePersonaCatalog.Enabled = false;
        SetAssetsDir(_previousAssets);
        Program.staticData = (StaticData.StaticData)_previousStaticData!;
        _data.Dispose();
        Directory.Delete(_assets, true);
    }

    private static void SetAssetsDir(string path)
        => typeof(Program).GetProperty("MojangAssetsDir", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, path);

    private static readonly MethodInfo LiveOfferItemsFor = typeof(CatalogController).GetMethod("LiveOfferItemsFor", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static async Task<Guid[]> OfferIds(string? playerId)
    {
        object result = LiveOfferItemsFor.Invoke(null, [playerId, CancellationToken.None])!;
        await (Task)result;
        var items = (System.Collections.IEnumerable)result.GetType().GetProperty("Result")!.GetValue(result)!;
        return [.. items.Cast<object>().Select(item => (Guid)item.GetType().GetProperty("Id")!.GetValue(item)!)];
    }

    [Fact]
    public async Task ParallelLiveOfferSearchesDoNotThrowAndAgree()
    {
        Guid[] expected = await OfferIds(null);
        Assert.NotEmpty(expected);

        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(async () =>
        {
            var tasks = new List<Task<Guid[]>>();
            for (int i = 0; i < 8; i++)
            {
                tasks.Add(OfferIds(null));
            }

            return await Task.WhenAll(tasks);
        })));

        foreach (Guid[] ids in results.SelectMany(batch => batch))
        {
            Assert.Equal(expected, ids);
        }
    }

    [Fact]
    public async Task ParallelFillerRebuildsKeepTheExemptionSetConsistent()
    {
        await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 50; i++)
            {
                IReadOnlySet<string> ids = CatalogController.FillerItemIds;
                Assert.Equal(PieceCount, ids.Count);
                Assert.Contains(ids.First(), PersonaPackGate.FillerExemptItemIds);
                Assert.Equal(PieceCount, PersonaPackGate.FillerExemptItemIds.Count);
            }
        })));
    }

    [Fact]
    public async Task FillerRebuildsRacingTheExemptionLookupNeverThrow()
    {
        var exempt = PersonaPackGate.FillerExemptItemIds;
        using var cts = new CancellationTokenSource();
        Task reader = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                PersonaPackGate.FillerExemptItemIds.Contains(Guid.NewGuid().ToString());
            }
        });

        string packs = Path.Combine(LivePersonaCatalog.CatalogDir, "packs.json");
        for (int round = 0; round < 40; round++)
        {
            File.SetLastWriteTimeUtc(packs, DateTime.UtcNow.AddSeconds(round + 1));
            await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => CatalogController.FillerItemIds)));
        }

        cts.Cancel();
        await reader;
        Assert.NotNull(exempt);
    }

    [Fact]
    public async Task ProbeStateReadsStayCorrectWhileProbesAreRecorded()
    {
        MethodInfo recordProbe = typeof(LivePersonaCatalog).GetMethod("RecordProbe", BindingFlags.Static | BindingFlags.NonPublic)!;
        void Record(string id) => recordProbe.Invoke(null, [id, "live", null, "test", Serilog.Log.Logger]);

        Record(SkinId);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var stop = new CancellationTokenSource();
        Task writer = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Record(Guid.NewGuid().ToString());
            }
        });

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (int i = 0; i < 2000; i++)
            {
                if (!await LivePersonaCatalog.TryEnsureBinaryAsync(SkinId, Serilog.Log.Logger, cts.Token))
                {
                    return false;
                }
            }

            return true;
        })));

        stop.Cancel();
        await writer;
        Assert.All(results, Assert.True);
    }
}
