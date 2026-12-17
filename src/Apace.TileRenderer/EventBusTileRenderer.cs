using Serilog;
using SkiaSharp;
using Apace.Common;
using Apace.EventBus.Client;

namespace Apace.TileRenderer;

internal sealed class EventBusTileRenderer : IAsyncDisposable
{
    private readonly ITileDataSource _dataSource;
    private readonly EventBusClient _eventBus;
    private readonly TileRenderer _renderer;

    public EventBusTileRenderer(ITileDataSource dataSource, EventBusClient eventBus, StaticData.StaticData staticData)
    {
        _dataSource = dataSource;
        _eventBus = eventBus;
        _renderer = TileRenderer.Create(dataSource.GetTagMapJson(staticData.TileRenderer), Log.Logger);
    }

    /// <summary>
    /// Serves render requests and returns when the event bus connection is lost.
    /// </summary>
    public async Task RunAsync()
    {
        var connectionLost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await _eventBus.AddRequestHandlerAsync("tile", new RequestHandlerLister(async request =>
        {
            if (request.Type == "renderTile")
            {
                RenderTileRequest getTile;
                try
                {
                    getTile = Json.Deserialize<RenderTileRequest>(request.Data)!;
                }
                catch (Exception ex)
                {
                    Log.Error($"Could not deserialise renderTile request: {ex}");
                    return null;
                }

                Log.Information($"Rendering tile ({getTile.TileX}, {getTile.TileY}, {getTile.Zoom})");

                using (var bitmap = new SKBitmap(128, 128))
                using (var canvas = new SKCanvas(bitmap))
                {
                    await _renderer.RenderAsync(_dataSource, canvas, getTile.TileX, getTile.TileY, getTile.Zoom, Log.Logger);

                    // TODO: higher/lower quality?
                    using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 80))
                    using (var stream = new MemoryStream())
                    {
                        data.SaveTo(stream);

                        Log.Information("Sending rendered tile");
                        return Convert.ToBase64String(stream.ToArray());
                    }
                }
            }
            else
            {
                return null;
            }
        }, () =>
        {
            connectionLost.TrySetResult();
            return Task.CompletedTask;
        }));

        Log.Information("Started");

        await connectionLost.Task;
    }

    public async ValueTask DisposeAsync()
        => await _eventBus.DisposeAsync();
}
