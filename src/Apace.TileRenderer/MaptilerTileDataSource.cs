using System.Net;
using NetTopologySuite.IO.VectorTiles.Mapbox;
using Serilog;
using Apace.TileRenderer.Wkb;

namespace Apace.TileRenderer;

internal sealed class MaptilerTileDataSource : ITileDataSource
{
    private readonly string _apiKey;
    private readonly int _maxZoom;
    private readonly HttpClient _httpClient;
    private readonly PbfCache _cache;
    private readonly SemaphoreSlim _requestSlots;
    private readonly TimeSpan _retryDelay;

    private const int MaxRateLimitRetries = 4;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    public MaptilerTileDataSource(string apiKey, int maxZoom, HttpClient? httpClient, PbfCache? cache = null, int maxConcurrentRequests = 2, TimeSpan? retryDelay = null)
    {
        _apiKey = apiKey;
        _maxZoom = maxZoom;
        _httpClient = httpClient ?? new HttpClient();
        _cache = cache ?? new PbfCache(null);
        _requestSlots = new SemaphoreSlim(Math.Max(1, maxConcurrentRequests));
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
    }

    public string GetTagMapJson(StaticData.TileRenderer tileRenderer)
        => tileRenderer.TagMap2Json;

    public async Task<List<List<IWKBObject>>> GetTileAsync(RenderContext ctx, int zoom, int tileX, int tileY, CancellationToken cancellationToken = default)
    {
        if (zoom > _maxZoom)
        {
            tileX = tileX / (1 << (zoom - _maxZoom));
            tileY = tileY / (1 << (zoom - _maxZoom));

            zoom = _maxZoom;
        }

        int fetchZoom = zoom, fetchX = tileX, fetchY = tileY;
        byte[] pbf = await _cache.GetOrFetchAsync(zoom, tileX, tileY, () => FetchAsync(fetchZoom, fetchX, fetchY), cancellationToken);

        try
        {
            var reader = new MapboxTileReader();

            var tileDefinition = new NetTopologySuite.IO.VectorTiles.Tiles.Tile(tileX, tileY, zoom);

            var tile = reader.Read(new MemoryStream(pbf), tileDefinition);

            List<List<IWKBObject>> layers = [];
            for (int i = 0; i <= (int)RenderLayer.LAYER_NONE; i++)
            {
                layers.Add([]);
            }

            foreach (var layer in tile.Layers)
            {
                var features = layer.Features;
                foreach (var feature in features)
                {
                    string? featureClass = feature.Attributes.GetOptionalValue("class") as string;
                    if (!ctx.TryGetLayer(layer.Name, featureClass ?? "*", out var targetLayer))
                    {
                        if (layer.Name is "landcover" or /*"housenumber" or*/ "poi" or "transportation_name")
                        {
                            targetLayer = RenderLayer.LAYER_NONE;
                        }
                        else if (layer.Name is "housenumber")
                        {
                            targetLayer = RenderLayer.LAYER_BUILDING;
                        }
                        else
                        {
                            targetLayer = RenderLayer.LAYER_NONE;
                        }
                    }

                    if (layer.Name is "waterway" && feature.Attributes.GetOptionalValue("brunnel") is "tunnel")
                    {
                        targetLayer = RenderLayer.LAYER_NONE;
                    }

                    var geometry = feature.Geometry;
                    IWKBObject? obj = geometry switch
                    {
                        NetTopologySuite.Geometries.Point => null,
                        NetTopologySuite.Geometries.MultiPoint => null,
                        NetTopologySuite.Geometries.LineString lineString => new WKBLineString(BitConverter.IsLittleEndian, 2, (uint)lineString.SRID, [.. lineString.Coordinates.Select(CoordinateToPoint)]),
                        NetTopologySuite.Geometries.Polygon polygon => ConvertPolygon(polygon),
                        NetTopologySuite.Geometries.MultiLineString multiLineString => new WKBMultiLineString(BitConverter.IsLittleEndian, 5, (uint)multiLineString.SRID, [.. multiLineString.Geometries.Select(lineString => new WKBLineString(BitConverter.IsLittleEndian, 2, (uint)lineString.SRID, [.. lineString.Coordinates.Select(CoordinateToPoint)]))]),
                        NetTopologySuite.Geometries.MultiPolygon multiPolygon => new WKBMultiPolygon(BitConverter.IsLittleEndian, 6, (uint)multiPolygon.SRID, [.. multiPolygon.Geometries.Select(ConvertPolygon)]),
                        _ => throw new InvalidDataException($"Unknown type: {geometry.GetType().FullName}"),
                    };

                    if (obj is not null)
                    {
                        layers[(int)targetLayer].Add(obj);
                    }
                }
            }

            return layers;
        }
        catch (Exception ex)
        {
            Log.Error(ex.ToString());
            _cache.Invalidate(zoom, tileX, tileY);

            List<List<IWKBObject>> layers = [];
            for (int i = 0; i <= (int)RenderLayer.LAYER_NONE; i++)
            {
                layers.Add([]);
            }

            return layers;
        }
    }

    private async Task<byte[]> FetchAsync(int zoom, int tileX, int tileY)
    {
        string url = $"https://api.maptiler.com/tiles/v3/{zoom}/{tileX}/{tileY}.pbf?key={_apiKey}";

        await _requestSlots.WaitAsync();
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var response = await _httpClient.GetAsync(url);
                if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRateLimitRetries)
                {
                    TimeSpan delay = response.Headers.RetryAfter?.Delta ?? _retryDelay * Math.Pow(2, attempt);
                    delay = delay < MaxRetryDelay ? delay : MaxRetryDelay;
                    Log.Warning("Maptiler rate limit hit for tile {Zoom}/{TileX}/{TileY}, retrying in {Delay}", zoom, tileX, tileY, delay);
                    await Task.Delay(delay);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
        finally
        {
            _requestSlots.Release();
        }
    }

    private static WKBPolygon ConvertPolygon(NetTopologySuite.Geometries.Geometry gPolygon)
    {
        var polygon = (NetTopologySuite.Geometries.Polygon)gPolygon;
        //return new WKBPolygon(BitConverter.IsLittleEndian, 3, (uint)polygon.SRID, [.. polygon.InteriorRings.Select(ring => new LinearRing([.. ring.Coordinates.Select(CoordinateToPoint)])));
        return new WKBPolygon(BitConverter.IsLittleEndian, 3, (uint)polygon.SRID, [new LinearRing([.. polygon.ExteriorRing.Coordinates.Select(CoordinateToPoint)])]);
    }

    private static Point CoordinateToPoint(NetTopologySuite.Geometries.Coordinate coord)
    {
        double EarthRadius = 6378137;

        return new Point(double.DegreesToRadians(coord.X), double.Log(double.Tan(double.Pi / 4d + double.DegreesToRadians(coord.Y) / 2d))) * EarthRadius;
    }

    public void Dispose()
        => _httpClient.Dispose();
}
