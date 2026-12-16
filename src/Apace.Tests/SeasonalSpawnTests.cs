// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;
using Apace.StaticData;
using Apace.TappablesGenerator;

namespace Apace.Tests;

/// <summary>
/// The field-feedback spawn contract: the nether pool exists ONLY inside
/// the nether event window (a lava entry never walks the overworld, with
/// the terrain feature on OR off), the biome map GATES an entry to the
/// grounds it names (the camel on sand, the goat on the painted rock,
/// the sniffer in the forest - MCE's own biome contract) while the
/// season map still biases the months, and the mob's own egg rides
/// every tap's award.
/// </summary>
public sealed class SeasonalSpawnTests : IDisposable
{
    private readonly string _dir;

    public SeasonalSpawnTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-seasonal-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
        }
    }

    private static readonly string NeutralItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098"; // wheat seeds

    private void WritePool(params (string Icon, string? Terrain, Dictionary<string, int>? Biomes, Dictionary<string, int>? Seasons)[] entries)
    {
        string tappablesDir = Path.Combine(_dir, "staticdata", "tappables");
        Directory.CreateDirectory(tappablesDir);
        foreach ((string icon, string? terrain, var biomes, var seasons) in entries)
        {
            JsonObject? biomeNode = biomes is null
                ? null
                : new JsonObject(biomes.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, JsonValue.Create(kv.Value))));
            JsonObject? seasonNode = seasons is null
                ? null
                : new JsonObject(seasons.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, JsonValue.Create(kv.Value))));

            string file = Path.Combine(tappablesDir, $"{icon.Replace("genoa:", "").Replace(":", "_")}.json");
            File.WriteAllText(file, new JsonObject
            {
                ["icon"] = icon,
                ["terrain"] = terrain,
                ["biomeWeights"] = biomeNode,
                ["seasonWeights"] = seasonNode,
                ["dropSets"] = new JsonArray(new JsonObject
                {
                    ["items"] = new JsonArray(NeutralItemId),
                    ["chance"] = 100,
                }),
                ["itemCounts"] = new JsonObject
                {
                    [NeutralItemId] = new JsonObject { ["min"] = 1, ["max"] = 1 },
                },
            }.ToJsonString());
        }
    }

    private TappableGenerator Generator()
    {
        var staticData = new StaticData.StaticData(Path.Combine(_dir, "staticdata"));
        return new TappableGenerator(staticData);
    }

    [Fact]
    public void TheNetherPoolSpawnsOnlyInsideTheEventWindow()
    {
        WritePool(
            ("genoa:cow_tappable_map", "land", null, null),
            ("genoa:strider_tappable_map", "lava", null, null));

        TappableGenerator generator = Generator();

        // outside the window the strider is a candidate NOWHERE - not on
        // land, not on the background, not even with the terrain unknown
        // (free placement): a strider in the overworld is the exact bug.
        // A null candidate list (the area fits no entry - e.g. the water
        // pixel for a land-only pool) is the strongest form of "not here":
        // nothing spawns on that ground at all.
        foreach (byte area in new[] { AreaTypes.Background, AreaTypes.Forest, AreaTypes.Sand, AreaTypes.Water, AreaTypes.Building, AreaTypes.Mountain })
        {
            IReadOnlyList<TappablesConfig.TappableConfig>? candidates = generator.CandidatesFor(area, netherWindow: false);
            Assert.True(
                candidates is null || candidates.All(c => c.Icon != "genoa:strider_tappable_map"),
                $"the strider must not candidate on area 0x{area:X} outside the nether window");
            if (area != AreaTypes.Water)
            {
                Assert.NotNull(candidates);
            }
        }

        IReadOnlyList<TappablesConfig.TappableConfig>? free = generator.CandidatesFor(null, netherWindow: false);
        Assert.DoesNotContain(free!, c => c.Icon == "genoa:strider_tappable_map");
        Assert.Contains(free!, c => c.Icon == "genoa:cow_tappable_map");

        // during the window the lava gate opens: the strider walks land and
        // the background, and stays out of the water (the water pixel fits
        // no overworld entry at all - the null list)
        IReadOnlyList<TappablesConfig.TappableConfig>? landInWindow = generator.CandidatesFor(AreaTypes.Background, netherWindow: true);
        Assert.Contains(landInWindow!, c => c.Icon == "genoa:strider_tappable_map");
        IReadOnlyList<TappablesConfig.TappableConfig>? waterInWindow = generator.CandidatesFor(AreaTypes.Water, netherWindow: true);
        Assert.True(
            waterInWindow is null || waterInWindow.All(c => c.Icon != "genoa:strider_tappable_map"),
            "the strider must not candidate on water during the nether window");
        Assert.NotSame(landInWindow, waterInWindow);
    }

    [Fact]
    public void TheBiomeMapGatesTheMobToItsOwnGround()
    {
        WritePool(
            ("genoa:cow_tappable_map", "land", null, null),
            ("genoa:camel_tappable_map", "land", new Dictionary<string, int> { ["sand"] = 8 }, null),
            ("genoa:goat_tappable_map", "land", new Dictionary<string, int> { ["mountain"] = 8 }, null),
            ("genoa:sniffer_tappable_map", "land", new Dictionary<string, int> { ["forest"] = 8 }, null));

        TappableGenerator generator = Generator();

        // the hard gate: a biome-gated entry candidates ONLY on the ground
        // its map names - the camel on the sand pixel, the goat on the
        // painted rock, the sniffer in the forest. "Everything walks
        // everywhere" was the field report; the 8x bias let the camel
        // wander every grass pixel at weight 1 - the gate closes that.
        IReadOnlyList<TappablesConfig.TappableConfig>? sand = generator.CandidatesFor(AreaTypes.Sand, netherWindow: false);
        Assert.Contains(sand!, c => c.Icon == "genoa:camel_tappable_map");
        IReadOnlyList<TappablesConfig.TappableConfig>? rock = generator.CandidatesFor(AreaTypes.Mountain, netherWindow: false);
        Assert.Contains(rock!, c => c.Icon == "genoa:goat_tappable_map");
        IReadOnlyList<TappablesConfig.TappableConfig>? forest = generator.CandidatesFor(AreaTypes.Forest, netherWindow: false);
        Assert.Contains(forest!, c => c.Icon == "genoa:sniffer_tappable_map");

        // and NOWHERE else - not the background grass, not the buildings,
        // not the parks: a gated entry off its ground is not a candidate
        // at all, so a tile that paints none of its ground spawns none
        // of it that cycle
        foreach (byte area in new[] { AreaTypes.Background, AreaTypes.Building, AreaTypes.OpenPublicArea, AreaTypes.OpenPrivateArea, AreaTypes.Footpath, AreaTypes.AthleticField })
        {
            IReadOnlyList<TappablesConfig.TappableConfig>? candidates = generator.CandidatesFor(area, netherWindow: false);
            Assert.DoesNotContain(candidates ?? [], c => c.Icon == "genoa:camel_tappable_map");
            Assert.DoesNotContain(candidates ?? [], c => c.Icon == "genoa:goat_tappable_map");
            Assert.DoesNotContain(candidates ?? [], c => c.Icon == "genoa:sniffer_tappable_map");
        }

        // the ungated cow still walks every land ground
        foreach (byte area in new[] { AreaTypes.Background, AreaTypes.Forest, AreaTypes.Sand, AreaTypes.Mountain })
        {
            IReadOnlyList<TappablesConfig.TappableConfig>? candidates = generator.CandidatesFor(area, netherWindow: false);
            Assert.Contains(candidates!, c => c.Icon == "genoa:cow_tappable_map");
        }

        // the map's weights still order the pick among the permitted
        // grounds: a map naming both the forest (8) and the park (2)
        // candidates on both and prefers the forest four to one
        Assert.True(TappableGenerator.BiomePermits(
            new TappablesConfig.TappableConfig("genoa:x_tappable_map", [], [], null, null, new Dictionary<string, int> { ["forest"] = 8, ["open_public_area"] = 2 }, null),
            AreaTypes.OpenPublicArea));
        Assert.False(TappableGenerator.BiomePermits(
            new TappablesConfig.TappableConfig("genoa:x_tappable_map", [], [], null, null, new Dictionary<string, int> { ["forest"] = 8 }, null),
            AreaTypes.Background));
    }

    [Fact]
    public void TheSeasonOfATimestampFollowsTheCalendar()
    {
        Assert.Equal("winter", TappableGenerator.SeasonFor(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("winter", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("winter", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 2, 28, 23, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("spring", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("spring", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 5, 31, 23, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("summer", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("summer", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 8, 31, 23, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("autumn", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 9, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.Equal("autumn", TappableGenerator.SeasonFor(new DateTimeOffset(2027, 11, 30, 23, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()));
    }

    [Fact]
    public void TheSpawnWeightMultipliesBiomeAndSeason()
    {
        var config = new TappablesConfig.TappableConfig(
            "genoa:sniffer_tappable_map",
            [],
            [],
            null,
            null,
            new Dictionary<string, int> { ["forest"] = 8 },
            new Dictionary<string, int> { ["spring"] = 8 });

        // neutral ground off-season: 1
        Assert.Equal(1, TappableGenerator.SpawnWeight(config, "background", "winter"));
        // the forest alone: 8
        Assert.Equal(8, TappableGenerator.SpawnWeight(config, "forest", "winter"));
        // the season alone: 8
        Assert.Equal(8, TappableGenerator.SpawnWeight(config, "background", "spring"));
        // forest in spring: 64 - common in its home, in its season
        Assert.Equal(64, TappableGenerator.SpawnWeight(config, "forest", "spring"));
        // no biome knowledge (the terrain feature off): the season still weighs
        Assert.Equal(8, TappableGenerator.SpawnWeight(config, null, "spring"));
    }

    [Fact]
    public void TheTreesFlushThreefoldOverTheGreensInSpringAndSummer()
    {
        var tree = new TappablesConfig.TappableConfig("genoa:tree_oak_a_tappable_map", [], [], null, null);
        var cow = new TappablesConfig.TappableConfig("genoa:cow_tappable_map", [], [], null, null);

        // the flush: the tree triples over the greens in spring and summer
        Assert.Equal(3, TappableGenerator.SpawnWeight(tree, "forest", "spring"));
        Assert.Equal(3, TappableGenerator.SpawnWeight(tree, "open_public_area", "summer"));
        Assert.Equal(3, TappableGenerator.SpawnWeight(tree, "open_private_area", "spring"));
        // outside the flush - the winter forest, the autumn park - the tree
        // keeps its normal weight
        Assert.Equal(1, TappableGenerator.SpawnWeight(tree, "forest", "winter"));
        Assert.Equal(1, TappableGenerator.SpawnWeight(tree, "open_public_area", "autumn"));
        // off the greens - the asphalt - the tree never flushes
        Assert.Equal(1, TappableGenerator.SpawnWeight(tree, "highway_major", "spring"));
        // a non-tree entry on the green in spring: no flush
        Assert.Equal(1, TappableGenerator.SpawnWeight(cow, "forest", "spring"));
        // the flush stacks with the entry's own maps: the tree at forest x8
        // in spring comes out 24
        var weighted = new TappablesConfig.TappableConfig("genoa:tree_oak_b_tappable_map", [], [], null, null,
            new Dictionary<string, int> { ["forest"] = 8 }, null);
        Assert.Equal(24, TappableGenerator.SpawnWeight(weighted, "forest", "spring"));
    }

    [Fact]
    public void TheMobEggIsTheSignatureDropOfItsTap()
    {
        // the camel drops the camel on EVERY tap: the egg rides every drop
        // set, so whichever themed table the roll picks, the camel itself
        // comes with it - "instead of a mob, sand drops; from the camel
        // should drop literally the camel, as it is in MCE" was the field
        // report
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-file.json"));
        MobDefinition camel = fallback.Mobs.Single(mob => mob.Id == "camel");
        string camelEgg = ContentInjector.ItemUuid("camel");

        Assert.NotEmpty(camel.Tappable!.DropSets);
        Assert.All(
            camel.Tappable.DropSets,
            set => Assert.Contains(camelEgg, set.Items));
        Assert.Equal((1, 1), (camel.Tappable.ItemCounts[camelEgg].Min, camel.Tappable.ItemCounts[camelEgg].Max));

        // every collection mob's egg rides its every drop set, and no set
        // carries a foreign egg
        foreach (MobDefinition mob in fallback.Mobs.Where(m => m.Collection is not null))
        {
            string egg = ContentInjector.ItemUuid(mob.Id);
            Assert.NotEmpty(mob.Tappable!.DropSets);
            Assert.All(mob.Tappable.DropSets, set => Assert.Contains(egg, set.Items));
            Assert.Equal(1, mob.Tappable.ItemCounts[egg].Min);
            Assert.Equal(1, mob.Tappable.ItemCounts[egg].Max);
        }
    }

    [Fact]
    public void TheStriderIsLavaPinnedByItsIconWhateverTheServedEntrySays()
    {
        // the field report: "the strider walks WITHOUT the nether event".
        // The strider's served pool entry says "lava" in a healthy install
        // - but a data directory served by an older injector (from before
        // the nether wave, when the strider was wave-two plain land), or a
        // hand-edited entry with no terrain at all, must not leak the
        // strider into the overworld either. The ICON is the reservation:
        // the resolve pins every strider icon to lava before the terrain
        // field gets a word in, so the stale "land" and the missing field
        // both stay inside the nether window.
        Assert.Equal(TerrainKind.LAVA, TerrainRules.Resolve("land", "genoa:strider_tappable_map"));
        Assert.Equal(TerrainKind.LAVA, TerrainRules.Resolve(null, "genoa:strider_tappable_map"));
        Assert.Equal(TerrainKind.LAVA, TerrainRules.Resolve("land", "genoa:strider_golden_tappable_map"));
        Assert.Equal(TerrainKind.LAND, TerrainRules.Resolve("land", "genoa:cow_tappable_map"));

        // the stale shapes end to end: a land-terrain strider entry and a
        // terrain-less one sit in the served pool next to a healthy cow -
        // outside the window neither strider candidates anywhere; inside
        // the window the lava gate opens and they join the land backgrounds
        WritePool(
            ("genoa:cow_tappable_map", "land", null, null),
            ("genoa:strider_tappable_map", "land", null, null),
            ("genoa:strider_golden_tappable_map", null, null, null));
        TappableGenerator generator = Generator();

        foreach (byte area in new[] { AreaTypes.Background, AreaTypes.Forest, AreaTypes.Sand, AreaTypes.Building, AreaTypes.Mountain })
        {
            IReadOnlyList<TappablesConfig.TappableConfig>? candidates = generator.CandidatesFor(area, netherWindow: false);
            Assert.True(
                candidates is null || candidates.All(c => !c.Icon.StartsWith("genoa:strider")),
                $"a stale land-terrain strider must not candidate on area 0x{area:X} outside the window");
        }
        IReadOnlyList<TappablesConfig.TappableConfig>? free = generator.CandidatesFor(null, netherWindow: false);
        Assert.DoesNotContain(free!, c => c.Icon.StartsWith("genoa:strider"));

        IReadOnlyList<TappablesConfig.TappableConfig>? landInWindow = generator.CandidatesFor(AreaTypes.Background, netherWindow: true);
        Assert.Contains(landInWindow!, c => c.Icon == "genoa:strider_tappable_map");
    }
}
