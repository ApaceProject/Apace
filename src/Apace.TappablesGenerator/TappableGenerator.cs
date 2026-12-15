using Serilog;
using Apace.Common;
using Apace.Common.Utils;
using Apace.StaticData;

namespace Apace.TappablesGenerator;

public class TappableGenerator
{
    // TODO: make these configurable
    private static readonly int MIN_COUNT = 1;
    private static readonly int MAX_COUNT = 3;
    private static readonly long MIN_DURATION = 2 * 60 * 1000;
    private static readonly long MAX_DURATION = 5 * 60 * 1000;
    private static readonly long MIN_DELAY = 1 * 60 * 1000;
    private static readonly long MAX_DELAY = 2 * 60 * 1000;

    // how many random points to try before giving up on placing a tappable
    // whose terrain requirement the tile does not satisfy anywhere it was
    // sampled (the tappable simply does not spawn that cycle)
    private const int TerrainPlacementTries = 10;

    private readonly StaticData.StaticData _staticData;

    private readonly TerrainClassifier? _terrainClassifier;

    private readonly Random _random;

    // the spawn pool without the golden marker entry, and the marker itself
    // (the jackpot table + the per-mille roll) when the definition wrote one
    private readonly TappablesConfig.TappableConfig[] _pool;
    private readonly TappablesConfig.TappableConfig? _goldenPool;

    public TappableGenerator(StaticData.StaticData staticData, TerrainClassifier? terrainClassifier = null)
    {
        _staticData = staticData;
        _terrainClassifier = terrainClassifier;

        if (_staticData.TappablesConfig.Tappables.Length == 0)
        {
            Log.Warning("No tappable configs provided");
        }

        _pool = [.. _staticData.TappablesConfig.Tappables.Where(config => config.Icon != TappablesConfig.GoldenIcon)];
        _goldenPool = _staticData.TappablesConfig.Tappables.FirstOrDefault(config => config.Icon == TappablesConfig.GoldenIcon);
        if (_goldenPool is not null)
        {
            Log.Information("Golden tappables are on - {ChancePerMille} per mille of spawns come out golden", _goldenPool.Chance ?? 0);
        }

        _random = new Random();
    }

    public static long GetMaxTappableLifetime()
        => MAX_DELAY + MAX_DURATION + 30 * 1000;

    /// <summary>
    /// Generates the tappables of one spawn cycle for the tile. When a
    /// terrain classifier is attached, each tappable is placed on a random
    /// point whose painted area type satisfies the entry's terrain
    /// requirement (water mobs on water, land mobs off water and roads);
    /// when the tile's terrain is unavailable (renderer down, timeout) the
    /// placement falls back to the free random point, and when the tile
    /// never satisfies the requirement the tappable does not spawn that
    /// cycle at all (the strider's lava, reserved for the nether event).
    /// </summary>
    public async Task<Tappable[]> GenerateTappablesAsync(int tileX, int tileY, long currentTime, CancellationToken cancellationToken = default)
    {
        if (_pool.Length == 0)
        {
            return [];
        }

        // the tile's terrain, fetched once for every tappable this cycle
        // places on it (a classifier miss renders the terrain unknown and
        // every check passes - the free placement of the terrain feature
        // being off)
        byte[]? terrain = _terrainClassifier is null
            ? null
            : await _terrainClassifier.GetAreaTypesAsync(tileX, tileY, cancellationToken);

        LinkedList<Tappable> tappables = new();
        Span<float> tileBounds = stackalloc float[4];
        for (int count = _random.Next(MIN_COUNT, MAX_COUNT + 1); count > 0; count--)
        {
            long spawnDelay = _random.NextInt64(MIN_DELAY, MAX_DELAY + 1);
            long duration = _random.NextInt64(MIN_DURATION, MAX_DURATION + 1);

            TappablesConfig.TappableConfig tappableConfig = _pool[_random.Next(0, _pool.Length)];

            // the terrain requirement resolves from the base icon BEFORE the
            // golden roll (the squid's golden variant is still a water mob)
            TerrainKind terrainKind = TerrainRules.Resolve(tappableConfig.Terrain, tappableConfig.Icon);

            // the nether event window: while it runs the lava gate opens -
            // the piglins, the hoglins, the strider and the nether blocks
            // (all lava-terrain) walk the overworld's land
            if (terrainKind == TerrainKind.LAVA && NetherEvent.Active(U.CurrentTimeMillis()))
            {
                terrainKind = TerrainKind.LAND;
            }

            // the golden roll: a gilded spawn swaps the map pin for its
            // golden variant (the injector gilds every tappable in the pack)
            // and digs the golden marker's jackpot table instead
            if (_goldenPool is { } goldenPool && tappableConfig.Icon.EndsWith("_tappable_map", StringComparison.Ordinal)
                && _random.Next(1000) < (goldenPool.Chance ?? 0))
            {
                tappableConfig = tappableConfig with
                {
                    Icon = tappableConfig.Icon.Replace("_tappable_map", "_golden_tappable_map"),
                    DropSets = goldenPool.DropSets,
                    ItemCounts = goldenPool.ItemCounts,
                };
            }


            // place the tappable on ground the map actually paints
            (float Lat, float Lon, byte? AreaType)? placed = null;
            for (int attempt = 0; attempt < TerrainPlacementTries; attempt++)
            {
                GetTileBounds(tileX, tileY, tileBounds);
                float candLat = _random.NextSingle(tileBounds[1], tileBounds[0]);
                float candLon = _random.NextSingle(tileBounds[2], tileBounds[3]);

                if (terrain is null)
                {
                    // terrain unknown: free placement, like the feature is off
                    placed = (candLat, candLon, null);
                    break;
                }

                byte? areaType = TerrainClassifier.AreaAt(terrain, tileX, tileY, candLat, candLon);
                if (areaType is null || TerrainRules.Accepts(terrainKind, areaType.Value))
                {
                    placed = (candLat, candLon, areaType);
                    break;
                }
            }

            if (placed is null)
            {
                Log.Debug(
                    "Tile {TileX},{TileY} never satisfied the terrain of {Icon} in {Tries} samples - not spawning this cycle",
                    tileX, tileY, tappableConfig.Icon, TerrainPlacementTries);
                continue;
            }

            (float lat, float lon, byte? area) = placed.Value;

            int dropSetIndex = _random.Next(0, tappableConfig.DropSets.Select(dropSet => dropSet.Chance).Sum());
            TappablesConfig.TappableConfig.DropSetR? dropSet = null;

            foreach (TappablesConfig.TappableConfig.DropSetR dropSet1 in tappableConfig.DropSets)
            {
                dropSet = dropSet1;
                dropSetIndex -= dropSet1.Chance;
                if (dropSetIndex <= 0)
                {
                    break;
                }
            }

            if (dropSet is null)
            {
                throw new InvalidOperationException();
            }

            LinkedList<Tappable.Item> items = new();

            foreach (string itemId in dropSet.Items)
            {
                TappablesConfig.TappableConfig.ItemCount itemCount = tappableConfig.ItemCounts[itemId];
                items.AddLast(new Tappable.Item(itemId, _random.Next(itemCount.Min, itemCount.Max + 1)));
            }

            Tappable.RarityE rarity = Enum.Parse<Tappable.RarityE>(items.Select(item => _staticData.Catalog.ItemsCatalog.GetItem(item.Id)!.Rarity).Max().ToString());

            var tappable = new Tappable(
                U.RandomUuid().ToString(),
                lat,
                lon,
                currentTime + spawnDelay,
                duration,
                tappableConfig.Icon,
                rarity,
                [.. items]
            );

            // Every spawned tappable gets a line: when a mob "does not
            // appear", the icon list is the first thing to check (a genoa:
            // icon here means it DID spawn; absence means the pool lacks it
            // - see the startup pool log). The terrain verdict rides along:
            // which area type the point landed on, or that the terrain was
            // unknown and placement was free.
            Log.Information(
                "Spawning tappable {Icon} (rarity {Rarity}, {StackCount} item stacks) at lat {Lat:F5}, lon {Lon:F5} (tile {TileX},{TileY}, terrain {Terrain}), lifetime {Duration}ms",
                tappableConfig.Icon, rarity, items.Count, lat, lon, tileX, tileY, area is byte type ? $"area 0x{type:X2} fits {terrainKind}" : "unknown - placed freely", duration);
            tappables.AddLast(tappable);
        }

        return [.. tappables];
    }

    private static void GetTileBounds(int tileX, int tileY, Span<float> dest)
    {
        dest[0] = YToLat((float)tileY / (1 << 16));
        dest[1] = YToLat((float)(tileY + 1) / (1 << 16));
        dest[2] = XToLon((float)tileX / (1 << 16));
        dest[3] = XToLon((float)(tileX + 1) / (1 << 16));
    }

    private static float XToLon(float x)
        => (float)MathE.ToDegrees((x * 2.0d - 1.0d) * double.Pi);

    private static float YToLat(float y)
        => (float)MathE.ToDegrees(double.Atan(double.Sinh((1.0d - y * 2.0d) * double.Pi)));
}
