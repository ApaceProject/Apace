using Apace.EventBus.Client;
using Apace.TileRenderer;
using Apace.TileRenderer.Wkb;
using BusNetworkServer = Apace.EventBus.Server.NetworkServer;
using BusServer = Apace.EventBus.Server.Server;

namespace Apace.Tests;

public sealed class TileRendererConnectionLossTests
{
    [Fact]
    public async Task RendererStopsWhenTheEventBusDropsItsConnection()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        EventBusClient client = await EventBusClient.ConnectAsync($"127.0.0.1:{port}");
        using System.Net.Sockets.Socket busSide = await listener.AcceptSocketAsync();
        DirectoryInfo staticData = Directory.CreateTempSubdirectory("apace-tiles-");
        string tagMaps = staticData.CreateSubdirectory("tile_renderer").FullName;
        await File.WriteAllTextAsync(Path.Combine(tagMaps, "tagMap1.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(tagMaps, "tagMap2.json"), "{}");
        var renderer = new EventBusTileRenderer(new EmptyTileDataSource(), client, new StaticData.StaticData(staticData.FullName));
        staticData.Delete(true);

        Task run = renderer.RunAsync();
        await Task.Delay(200);
        Assert.False(run.IsCompleted);

        busSide.Close(0);

        await run.WaitAsync(TimeSpan.FromSeconds(5));
        await renderer.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        listener.Stop();
    }

    private sealed class EmptyTileDataSource : ITileDataSource
    {
        public string GetTagMapJson(StaticData.TileRenderer tileRenderer) => "{}";

        public Task<List<List<IWKBObject>>> GetTileAsync(RenderContext ctx, int zoom, int tileX, int tileY, CancellationToken cancellationToken = default)
            => Task.FromResult<List<List<IWKBObject>>>([]);

        public void Dispose()
        {
        }
    }
}
