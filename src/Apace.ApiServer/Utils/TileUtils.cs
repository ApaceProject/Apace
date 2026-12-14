using Serilog;
using Apace.Common;
using Apace.EventBus.Client;

namespace Apace.ApiServer.Utils;

internal static class TileUtils
{
    private static EventBusClient eventBus => Program.eventBus;
    private const string ConcurrencyEnvVar = "APACE_TILE_CONCURRENCY";
    private const int DefaultConcurrency = 4;
    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(8);

    // A request sender serialises its requests, so each concurrent render gets its own.
    private static readonly System.Collections.Concurrent.ConcurrentBag<RequestSender> _idleSenders = new();

    private static readonly TileService _service = new(TryRenderTile, GetConfiguredConcurrency());

    public static TileService.CachedTileHit? LookupCachedTile(int tileX, int tileY)
        => _service.LookupCachedTile(tileX, tileY);

    public static Task<(string ETag, byte[] Png)> GetTileAsync(int tileX, int tileY, CancellationToken cancellationToken)
        => _service.GetTileAsync(tileX, tileY, cancellationToken);

    private static int GetConfiguredConcurrency()
        => int.TryParse(Environment.GetEnvironmentVariable(ConcurrencyEnvVar), out int value) && value > 0 ? value : DefaultConcurrency;

    private static async Task<byte[]?> TryRenderTile(int tileX, int tileY)
    {
        string? response;

        RequestSender? sender = null;
        try
        {
            if (!_idleSenders.TryTake(out sender))
            {
                sender = await eventBus.AddRequestSenderAsync();
            }

            Task<string?> responseTask = sender.RequestAsync("tile", "renderTile", Json.Serialize(new RenderTileRequest(tileX, tileY, 16)));
            try
            {
                response = await responseTask.WaitAsync(RenderTimeout);
            }
            catch (TimeoutException)
            {
                Log.Warning("Tile render timed out for tile {TileX},{TileY}", tileX, tileY);
                await CloseSenderAsync(sender);
                sender = null;
                return null;
            }

            _idleSenders.Add(sender);
            sender = null;
        }
        catch (Exception ex) when (ex is EventBusClientException or InvalidOperationException)
        {
            Log.Warning(ex, "Tile render request failed for tile {TileX},{TileY}", tileX, tileY);
            if (sender is not null)
            {
                await CloseSenderAsync(sender);
            }

            return null;
        }

        if (string.IsNullOrWhiteSpace(response))
        {
            Log.Warning("Tile renderer returned no data for tile {TileX},{TileY}", tileX, tileY);
            return null;
        }

        try
        {
            return Convert.FromBase64String(response);
        }
        catch (FormatException ex)
        {
            Log.Warning(ex, "Tile renderer returned invalid base64 for tile {TileX},{TileY}", tileX, tileY);
            return null;
        }
    }

    private static async Task CloseSenderAsync(RequestSender sender)
    {
        try
        {
            await sender.CloseAsync();
        }
        catch
        {
            // The connection is already broken; the next request will create a new sender.
        }
    }

    private sealed record RenderTileRequest(int TileX, int TileY, int Zoom);
}
