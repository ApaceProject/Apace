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

    // every distinct area type byte the tile renderer paints (see Terrain.cs
    // AreaTypes) - the pool is indexed by each of them at construction
    private static readonly byte[] AllAreaTypes =
    [
        AreaTypes.RestrictedArea, AreaTypes.HighwayMajor, AreaTypes.HighwayMinor, AreaTypes.HighwayService,
        AreaTypes.CyclePath, AreaTypes.Mountain, AreaTypes.Sand, AreaTypes.Pier,
        AreaTypes.Footpath, AreaTypes.Water, AreaTypes.AthleticField, AreaTypes.OpenPrivateArea,
        AreaTypes.OpenPublicArea, AreaTypes.Forest, AreaTypes.Building, AreaTypes.Background,
    ];

    private readonly StaticData.StaticData _staticData;

    private readonly TerrainClassifier? _terrainClassifier;

    private readonly Random _random;

    // the spawn pool without the golden marker entry, and the marker itself
    // (the jackpot table + the per-mille roll) when the definition wrote one
    private readonly TappablesConfig.TappableConfig[] _pool;
    private readonly TappablesConfig.TappableConfig? _goldenPool;

    // the pool indexed by the painted area type of the spawn point: the
    // entries whose terrain the area satisfies, precomputed once (the lava
    // entries sit in NONE of them - the nether event owns them - and the
    // nether variant adds them to the land areas while the window runs).
    // The entries also resolve their area-name once for the biome weighting.
    private readonly Dictionary<byte, List<TappablesConfig.TappableConfig>> _candidatesByArea = [];
    private readonly Dictionary<byte, List<TappablesConfig.TappableConfig>> _netherCandidatesByArea = [];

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

        // index the pool per painted area type: every distinct area byte the
        // renderer paints gets the entries that may spawn there. The lava
        // entries never join (the nether event opens their gate separately).
        // An entry with a biome map joins ONLY the areas the map names -
        // MCE's own biome contract (the camel walks the sand, the goat the
        // painted rock, the sniffer the forest), instead of the 8x bias
        // that still let every mob wander every ground.
        foreach (TappablesConfig.TappableConfig config in _pool)
        {
            TerrainKind kind = TerrainRules.Resolve(config.Terrain, config.Icon);
            if (kind == TerrainKind.LAVA)
            {
                continue;
            }

            foreach (byte areaType in AllAreaTypes)
            {
                if (TerrainRules.Accepts(kind, areaType) && BiomePermits(config, areaType))
                {
                    if (!_candidatesByArea.TryGetValue(areaType, out List<TappablesConfig.TappableConfig>? areaList))
                    {
                        _candidatesByArea[areaType] = areaList = [];
                    }

                    areaList.Add(config);
                }
            }
        }

        // while the nether window runs the lava entries walk the overworld's
        // land - precompute the augmented lists once instead of per spawn
        // (the same biome gate applies: a gated lava entry still honors its
        // map, although the nether pool carries none today)
        TappablesConfig.TappableConfig[] lavaEntries = [.. _pool.Where(config => TerrainRules.Resolve(config.Terrain, config.Icon) == TerrainKind.LAVA)];
        if (lavaEntries.Length > 0)
        {
            foreach (byte areaType in AllAreaTypes)
            {
                if (TerrainRules.Accepts(TerrainKind.LAND, areaType))
                {
                    if (lavaEntries.Any(config => BiomePermits(config, areaType)))
                    {
                        _netherCandidatesByArea[areaType] = [.. (_candidatesByArea.TryGetValue(areaType, out var baseList) ? baseList : []), .. lavaEntries.Where(config => BiomePermits(config, areaType))];
                    }
                }
            }

            Log.Information("Nether pool of {Count} lava-gated entr(y/ies) joins the overworld while the nether event window runs", lavaEntries.Length);
        }

        _random = new Random();
    }

    public static long GetMaxTappableLifetime()
        => MAX_DELAY + MAX_DURATION + 30 * 1000;

    /// <summary>
    /// Generates the tappables of one spawn cycle for the tile. The spawn
    /// point is sampled FIRST (up to <see cref="TerrainPlacementTries"/>
    /// tries), and its painted area type picks the candidate entries: the
    /// entries whose terrain the area satisfies (water mobs on water, land
    /// mobs off water and roads) - so every spawn finds ground the map
    /// actually paints - and, since the biome gate, ONLY the areas an
    /// entry's biome map names when it carries one (the camel on sand,
    /// the goat on the painted rock, the sniffer in the forest - MCE's
    /// own biome contract instead of the old 8x bias that let every mob
    /// wander every ground). Among the candidates the pick is weighted:
    /// an entry's biome map orders it among its permitted grounds and
    /// its season map multiplies it during the matching months (spring).
    /// The lava-terrain entries (the nether pool: piglins, strider, the
    /// nether blocks) are candidates ONLY while the nether event window
    /// runs - never in the plain overworld, with the terrain feature on
    /// OR off. When the tile's terrain is unavailable (renderer down,
    /// timeout, the feature off) the placement is free and every
    /// non-lava entry is a candidate.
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

        bool netherWindow = NetherEvent.Active(U.CurrentTimeMillis());
        string season = SeasonFor(U.CurrentTimeMillis());

        LinkedList<Tappable> tappables = new();
        Span<float> tileBounds = stackalloc float[4];
        GetTileBounds(tileX, tileY, tileBounds);
        for (int count = _random.Next(MIN_COUNT, MAX_COUNT + 1); count > 0; count--)
        {
            long spawnDelay = _random.NextInt64(MIN_DELAY, MAX_DELAY + 1);
            long duration = _random.NextInt64(MIN_DURATION, MAX_DURATION + 1);

            // sample the spawn point first: its painted area type decides
            // which entries may spawn there (and weights them). A point
            // whose area fits no entry at all is re-sampled, up to the
            // placement tries; a tile that never fits anything spawns
            // nothing that cycle
            float lat = 0, lon = 0;
            byte? area = null;
            List<TappablesConfig.TappableConfig>? candidates = null;
            for (int attempt = 0; attempt < TerrainPlacementTries; attempt++)
            {
                float candLat = _random.NextSingle(tileBounds[1], tileBounds[0]);
                float candLon = _random.NextSingle(tileBounds[2], tileBounds[3]);
                byte? areaType = terrain is null ? null : TerrainClassifier.AreaAt(terrain, tileX, tileY, candLat, candLon);

                List<TappablesConfig.TappableConfig>? fitting = CandidatesFor(areaType, netherWindow);
                if (fitting is { Count: > 0 })
                {
                    lat = candLat;
                    lon = candLon;
                    area = areaType;
                    candidates = fitting;
                    break;
                }
            }

            if (candidates is null)
            {
                Log.Debug(
                    "Tile {TileX},{TileY} fits no tappable in {Tries} samples - not spawning this cycle",
                    tileX, tileY, TerrainPlacementTries);
                continue;
            }

            // the weighted pick: the biome map prefers the entry on the
            // matching ground, the season map prefers it in the matching
            // months (both absent = the neutral 1)
            TappablesConfig.TappableConfig tappableConfig = PickWeighted(candidates, area, season);

            // the terrain requirement resolves from the base icon BEFORE the
            // golden roll (the squid's golden variant is still a water mob)
            TerrainKind terrainKind = TerrainRules.Resolve(tappableConfig.Terrain, tappableConfig.Icon);
            if (terrainKind == TerrainKind.LAVA && netherWindow)
            {
                // the candidates already restricted the lava entries to
                // the window; the kind flips for the log below only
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

    /// <summary>
    /// The candidate entries for a spawn point painted with this area type:
    /// the precomputed list for the area (the lava entries join only while
    /// the nether window runs). An unknown area (terrain unavailable, the
    /// feature off) admits every entry but the lava ones outside the
    /// window - the free placement of the terrain feature being off.
    /// </summary>
    internal List<TappablesConfig.TappableConfig>? CandidatesFor(byte? areaType, bool netherWindow)
    {
        if (areaType is null)
        {
            // free placement: the whole pool (lava only inside the window)
            return netherWindow
                ? _pool.ToList()
                : [.. _pool.Where(config => TerrainRules.Resolve(config.Terrain, config.Icon) != TerrainKind.LAVA)];
        }

        Dictionary<byte, List<TappablesConfig.TappableConfig>> index = netherWindow ? _netherCandidatesByArea : _candidatesByArea;
        return index.TryGetValue(areaType.Value, out List<TappablesConfig.TappableConfig>? fitting)
            ? fitting
            : null;
    }

    /// <summary>
    /// Whether a biome-gated entry may spawn on this painted area: an entry
    /// without a biome map does not care; an entry with one spawns ONLY on
    /// the areas its map names (the camel's sand, the goat's mountain, the
    /// sniffer's forest) - the map's weights still order the pick among the
    /// permitted grounds.
    /// </summary>
    internal static bool BiomePermits(TappablesConfig.TappableConfig config, byte areaType)
        => config.BiomeWeights is not { } biomes
            || (TerrainAreas.Name(areaType) is { } name && biomes.ContainsKey(name));

    /// <summary>
    /// The weighted pick among the candidates: an entry's weight is its
    /// biome map's value for the spawn point's area name (absent = 1)
    /// times its season map's value for the current season (absent = 1).
    /// </summary>
    internal TappablesConfig.TappableConfig PickWeighted(List<TappablesConfig.TappableConfig> candidates, byte? area, string season)
    {
        string? biome = area is null ? null : TerrainAreas.Name(area.Value);
        int totalWeight = 0;
        foreach (TappablesConfig.TappableConfig candidate in candidates)
        {
            totalWeight += SpawnWeight(candidate, biome, season);
        }

        int roll = _random.Next(totalWeight);
        foreach (TappablesConfig.TappableConfig candidate in candidates)
        {
            roll -= SpawnWeight(candidate, biome, season);
            if (roll < 0)
            {
                return candidate;
            }
        }

        return candidates[^1];
    }

    /// <summary>
    /// An entry's spawn weight on this ground in this season: the biome map
    /// times the season map, both neutral 1 - and the foliage flush: the
    /// trees (the pool's tree tappables) flush threefold over the greens
    /// (the forests and the parks) in spring and summer, stacking with the
    /// entry's own maps. Outside the flush the trees keep their normal
    /// weight.
    /// </summary>
    internal static int SpawnWeight(TappablesConfig.TappableConfig candidate, string? biome, string season)
    {
        int biomeWeight = biome is not null
            && candidate.BiomeWeights is { } biomes
            && biomes.TryGetValue(biome, out int biomeValue)
            ? biomeValue
            : 1;

        int seasonWeight = candidate.SeasonWeights is { } seasons && seasons.TryGetValue(season, out int seasonMultiplier)
            ? seasonMultiplier
            : 1;

        int weight = Math.Max(1, biomeWeight * seasonWeight);

        // the foliage flush: the spring/summer trees triple over the green
        // areas - the forests, the parks and the yards
        if (biome is "forest" or "open_public_area" or "open_private_area"
            && season is "spring" or "summer"
            && candidate.Icon.Contains("tree_", StringComparison.Ordinal))
        {
            weight *= FoliageFlushMultiplier;
        }

        return weight;
    }

    /// <summary>The foliage flush multiplier: the trees triple over the greens in spring and summer.</summary>
    private const int FoliageFlushMultiplier = 3;

    /// <summary>The real season of a timestamp: December-February winter, March-May spring, June-August summer, September-November autumn.</summary>
    internal static string SeasonFor(long timestamp)
        => DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime.Month switch
        {
            12 or 1 or 2 => "winter",
            3 or 4 or 5 => "spring",
            6 or 7 or 8 => "summer",
            _ => "autumn",
        };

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
