// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Serilog;
using SkiaSharp;
using Apace.Common;
using Apace.Common.Utils;

namespace Apace.TappablesGenerator;

/// <summary>
/// Where a tappable may spawn, resolved against the terrain the map tiles
/// paint. The rendered tile is the terrain truth: the tile renderer paints
/// every map feature as a grayscale area type (the resource pack's own
/// encoding - water, roads, sand, buildings, background grass), so the
/// generator reads the very tile the player sees and places tappables on
/// ground that exists on the map.
/// </summary>
public enum TerrainKind
{
    /// <summary>Anything that is not water, a carriable road or a restricted area.</summary>
    LAND,

    /// <summary>Water pixels only (the tadpole, the axolotl).</summary>
    WATER,

    /// <summary>Nowhere in the overworld - reserved for the nether event's lava.</summary>
    LAVA,

    /// <summary>Sand pixels only (the suspicious sand).</summary>
    SAND,

    /// <summary>No terrain requirement.</summary>
    ANY,
}

/// <summary>
/// The area types the tile renderer paints, in the resource pack's own
/// encoding (the tile renderer's AreaType, replicated here so the
/// generator does not depend on the rendering project).
/// </summary>
public static class AreaTypes
{
    public const byte RestrictedArea = 0x00;
    public const byte HighwayMajor = 0x11;
    public const byte HighwayMinor = 0x22;
    public const byte HighwayService = 0x33;
    public const byte CyclePath = 0x44;
    public const byte Mountain = 0x55;
    public const byte Sand = 0x66;
    public const byte Pier = 0x77;
    public const byte Footpath = 0x88;
    public const byte Water = 0x99;
    public const byte AthleticField = 0xAA;
    public const byte OpenPrivateArea = 0xBB;
    public const byte OpenPublicArea = 0xCC;
    public const byte Forest = 0xDD;
    public const byte Building = 0xEE;
    public const byte Background = 0xFF;
}

/// <summary>
/// The biome names the spawn-weight maps key on - one per painted area
/// type, lowercase like the content definition's biome keys (forest,
/// mountain, sand, water...). The biome-weighted pick looks the spawn
/// point's area name up in the entry's map.
/// </summary>
public static class TerrainAreas
{
    public static string? Name(byte areaType)
        => areaType switch
        {
            AreaTypes.RestrictedArea => "restricted_area",
            AreaTypes.HighwayMajor => "highway_major",
            AreaTypes.HighwayMinor => "highway_minor",
            AreaTypes.HighwayService => "highway_service",
            AreaTypes.CyclePath => "cycle_path",
            AreaTypes.Mountain => "mountain",
            AreaTypes.Sand => "sand",
            AreaTypes.Pier => "pier",
            AreaTypes.Footpath => "footpath",
            AreaTypes.Water => "water",
            AreaTypes.AthleticField => "athletic_field",
            AreaTypes.OpenPrivateArea => "open_private_area",
            AreaTypes.OpenPublicArea => "open_public_area",
            AreaTypes.Forest => "forest",
            AreaTypes.Building => "building",
            AreaTypes.Background => "background",
            _ => null,
        };
}

/// <summary>
/// Terrain rules: which map pixels a tappable of each kind accepts, and how
/// a pool entry's terrain field resolves to a kind (the classic pool's
/// water-bound entries that predate the field - the squid - resolve by
/// icon).
/// </summary>
public static class TerrainRules
{
    /// <summary>
    /// The classic pool icons that spawn on water when the entry carries no
    /// terrain field (the hand-maintained staticdata JSONs never had one).
    /// </summary>
    private static readonly HashSet<string> ClassicWaterIcons = ["genoa:squid_tappable_map"];

    /// <summary>
    /// The nether event's reserved icons: the strider is lava's own, and the
    /// ICON says so - whatever a served pool entry's terrain field claims.
    /// A stale served file from before the nether wave (or a hand-edited,
    /// terrain-less one) must not leak the strider into the overworld pool
    /// outside the window; the icon check runs BEFORE the field, so a wrong
    /// "land" cannot un-reserve it. The golden variant rides the same
    /// reservation (a gilded strider is still the nether's).
    /// </summary>
    private static readonly HashSet<string> NetherReservedIcons =
        ["genoa:strider_tappable_map", "genoa:strider_golden_tappable_map"];

    public static TerrainKind Resolve(string? terrain, string icon)
        => NetherReservedIcons.Contains(icon) ? TerrainKind.LAVA
        : terrain?.ToLowerInvariant() switch
        {
            "water" => TerrainKind.WATER,
            "lava" => TerrainKind.LAVA,
            "sand" => TerrainKind.SAND,
            "any" => TerrainKind.ANY,
            "land" => TerrainKind.LAND,
            null => ClassicWaterIcons.Contains(icon) ? TerrainKind.WATER : TerrainKind.LAND,
            _ => TerrainKind.LAND,
        };

    /// <summary>
    /// Whether a spawn point painted with this area type satisfies the kind:
    /// water mobs stand on water, land mobs avoid water, roads and
    /// restricted areas, sand tappables sit on sand pixels, lava mobs spawn
    /// nowhere in the overworld (the nether event owns them), and "any"
    /// mobs do not care.
    /// </summary>
    public static bool Accepts(TerrainKind kind, byte areaType)
        => kind switch
        {
            TerrainKind.WATER => areaType == AreaTypes.Water,
            TerrainKind.LAVA => false,
            TerrainKind.SAND => areaType == AreaTypes.Sand,
            TerrainKind.ANY => true,
            TerrainKind.LAND => areaType is not (AreaTypes.Water or AreaTypes.HighwayMajor
                or AreaTypes.HighwayMinor or AreaTypes.HighwayService or AreaTypes.RestrictedArea),
            _ => true,
        };
}

/// <summary>
/// Reads the terrain of a map tile: asks the tile renderer (over the event
/// bus, the same renderTile request the ApiServer serves clients from) for
/// the zoom-16 tile PNG and decodes the grayscale area types. Tiles are
/// cached in a small LRU; a tile that cannot be rendered (renderer down,
/// timeout, bad data) is cached as missing for a short while, and point
/// checks against it report null - the caller then treats terrain as
/// unavailable and places freely, exactly like the terrain feature is off.
/// </summary>
public sealed class TerrainClassifier : IDisposable
{
    private const int TileSize = 128;
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MissingRetryDelay = TimeSpan.FromMinutes(2);
    private const int CacheCapacity = 128;

    private readonly Func<int, int, CancellationToken, Task<byte[]?>> _tileFetcher;

    private readonly object _lock = new();
    private readonly Dictionary<(int TileX, int TileY), Entry> _cache = [];
    private readonly LinkedList<(int TileX, int TileY)> _lru = [];

    public TerrainClassifier(Func<int, int, CancellationToken, Task<byte[]?>> tileFetcher)
    {
        _tileFetcher = tileFetcher;
    }

    private sealed class Entry
    {
        public byte[]? AreaTypes;
        public long FetchedAt;
        public Task<byte[]?>? InFlight;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _cache.Clear();
            _lru.Clear();
        }
    }

    /// <summary>
    /// The area types of the tile (128x128 grid, row-major), or null when
    /// the terrain is unknown (not rendered in time): the caller falls back
    /// to free placement, like the terrain feature is off.
    /// </summary>
    public async Task<byte[]?> GetAreaTypesAsync(int tileX, int tileY, CancellationToken cancellationToken = default)
    {
        Task<byte[]?> task;
        lock (_lock)
        {
            if (!_cache.TryGetValue((tileX, tileY), out Entry? entry))
            {
                entry = new Entry();
                _cache[(tileX, tileY)] = entry;
                _lru.AddFirst((tileX, tileY));
            }

            if (entry.InFlight is { } inFlight)
            {
                task = inFlight;
            }
            else if (entry.AreaTypes is not null)
            {
                TouchLru(tileX, tileY);
                return entry.AreaTypes;
            }
            else if (U.CurrentTimeMillis() - entry.FetchedAt < (long)MissingRetryDelay.TotalMilliseconds)
            {
                // recently failed and still within the retry delay: no fetch
                return null;
            }
            else
            {
                task = entry.InFlight = FetchAndStoreAsync(tileX, tileY, entry, cancellationToken);
            }
        }

        try
        {
            return await task.WaitAsync(FetchTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            Log.Warning("Terrain tile fetch timed out for tile {TileX},{TileY} - placing without terrain", tileX, tileY);
            return null;
        }
    }

    /// <summary>
    /// The area type a lat/lon point of the tile is painted with, or null
    /// when the terrain is unknown for the tile. The pixel interpolates in
    /// web-mercator space (x linear in longitude, y in mercator latitude).
    /// </summary>
    public async Task<byte?> AreaTypeAtAsync(int tileX, int tileY, double lat, double lon, CancellationToken cancellationToken = default)
    {
        byte[]? types = await GetAreaTypesAsync(tileX, tileY, cancellationToken);
        return types is null ? null : AreaAt(types, tileX, tileY, lat, lon);
    }

    /// <summary>
    /// The pure point-to-pixel mapping of a decoded tile: the same mercator
    /// math the generator samples spawn points with, mapping the point to
    /// the area type of the pixel the map paints it on.
    /// </summary>
    public static byte? AreaAt(byte[] types, int tileX, int tileY, double lat, double lon)
    {
        if (types.Length != TileSize * TileSize)
        {
            return null;
        }

        double west = XToLon(tileX);
        double east = XToLon(tileX + 1);
        double north = YToLat(tileY);
        double south = YToLat(tileY + 1);

        double fx = (lon - west) / (east - west);
        double mercNorth = LatToY(north);
        double mercSouth = LatToY(south);
        double mercPoint = LatToY(lat);
        double fy = (mercPoint - mercNorth) / (mercSouth - mercNorth);

        int px = Math.Clamp((int)Math.Floor(fx * TileSize), 0, TileSize - 1);
        int py = Math.Clamp((int)Math.Floor(fy * TileSize), 0, TileSize - 1);
        return types[py * TileSize + px];
    }

    private async Task<byte[]?> FetchAndStoreAsync(int tileX, int tileY, Entry entry, CancellationToken cancellationToken)
    {
        byte[]? types = null;
        try
        {
            byte[]? png = await _tileFetcher(tileX, tileY, cancellationToken);
            types = png is null ? null : DecodeAreaTypes(png);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not read the terrain of tile {TileX},{TileY}", tileX, tileY);
        }

        lock (_lock)
        {
            entry.AreaTypes = types;
            entry.FetchedAt = U.CurrentTimeMillis();
            entry.InFlight = null;
            TouchLru(tileX, tileY);
            while (_cache.Count > CacheCapacity)
            {
                (int oldX, int oldY) = _lru.Last!.Value;
                _lru.RemoveLast();
                _cache.Remove((oldX, oldY));
            }
        }

        return types;
    }

    private void TouchLru(int tileX, int tileY)
    {
        _lru.Remove((tileX, tileY));
        _lru.AddFirst((tileX, tileY));
    }

    /// <summary>
    /// Decodes the renderer's zoom-16 tile PNG into the 128x128 area type
    /// grid: the tile paints every layer as a grayscale intensity that IS
    /// the area type byte, so the red channel of each pixel is the terrain
    /// the map shows at that spot.
    /// </summary>
    internal static byte[]? DecodeAreaTypes(byte[] png)
    {
        try
        {
            using SKBitmap bitmap = SKBitmap.Decode(png);
            if (bitmap.Width != TileSize || bitmap.Height != TileSize)
            {
                Log.Warning("The tile renderer produced a {Width}x{Height} tile, expected 128x128", bitmap.Width, bitmap.Height);
                return null;
            }

            byte[] types = new byte[TileSize * TileSize];
            for (int y = 0; y < TileSize; y++)
            {
                for (int x = 0; x < TileSize; x++)
                {
                    types[y * TileSize + x] = bitmap.GetPixel(x, y).Red;
                }
            }

            return types;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not decode the tile PNG");
            return null;
        }
    }

    private static double XToLon(double x)
        => MathE.ToDegrees((x / (1 << 16) * 2.0d - 1.0d) * double.Pi);

    private static double YToLat(double y)
        => MathE.ToDegrees(double.Atan(double.Sinh((1.0d - y / (1 << 16) * 2.0d) * double.Pi)));

    private static double LatToY(double lat)
    {
        double radians = MathE.ToRadians(lat);
        return (1.0d - double.Log(double.Tan(radians) + 1.0d / double.Cos(radians)) / double.Pi) / 2.0d;
    }
}
