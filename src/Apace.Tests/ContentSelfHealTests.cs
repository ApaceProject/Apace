// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.IO.Compression;
using System.Text.Json.Nodes;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;
using Apace.StaticData;
using Apace.TappablesGenerator;

namespace Apace.Tests;

/// <summary>
/// The content self-heal contract: the pack stamp that makes a stale served
/// pack re-inject (the allay-hover fix that never reached the field server is
/// the reason the stamp exists), the definition heal that upgrades a stored
/// content-update.json against the built-in defaults, and the map biome
/// palettes (the snow-covered winter tiles, the nether event's crimson).
/// </summary>
public sealed class ContentSelfHealTests : IDisposable
{
    private readonly string _dir;

    public ContentSelfHealTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-selfheal-{Guid.NewGuid():N}");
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

    private static ContentDefinition Definition(string mapBiome = "winter") => new()
    {
        MapBiome = mapBiome,
        Mobs =
        [
            new MobDefinition
            {
                Id = "allay",
                Animations = "auto",
                Fly = 2,
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = ["051081b4-0e56-33c6-23db-1fab31aa7143"], Chance = 100 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { "051081b4-0e56-33c6-23db-1fab31aa7143", new TappableItemCount(1, 2) },
                    },
                },
            },
        ],
    };

    /// <summary>Wraps an injected pack directory into the served-pack shape: a zip holding genoa.mcpack.</summary>
    private string WrapServedPack(string packDir)
    {
        string mcpack = Path.Combine(_dir, $"genoa-{Guid.NewGuid():N}.mcpack");
        ZipFile.CreateFromDirectory(packDir, mcpack);
        string served = Path.Combine(_dir, $"vanilla-{Guid.NewGuid():N}.zip");
        using FileStream output = File.Create(served);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(mcpack, "genoa.mcpack");
        return served;
    }

    [Fact]
    public void TheInjectedPackCarriesTheStampOfThePipelineAndDefinition()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        ContentDefinition definition = Definition();

        ContentInjector.Inject(definition, pack, samples);

        JsonNode stamp = JsonNode.Parse(
            File.ReadAllText(Path.Combine(pack, "tappables", "apace_stamp.json")))!;
        Assert.Equal(ContentInjector.PipelineVersion, stamp["pipeline"]!.GetValue<int>());
        Assert.Equal(ContentInjector.ComputeStamp(definition), stamp["stamp"]!.GetValue<string>());
        Assert.Equal("winter", stamp["map"]!.GetValue<string>());

        // a served pack built from it passes the completeness check: the
        // per-entry checks see the mob, the stamp layer sees the exact bytes
        string served = WrapServedPack(pack);
        Assert.True(ClientContentPackBuilder.ServedPackHasContent(definition, served));
    }

    [Fact]
    public void APackInjectedByAnOlderPipelineFailsTheStampCheckAndReinjects()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        ContentDefinition definition = Definition();

        ContentInjector.Inject(definition, pack, samples);

        // the pre-stamp era: an injected pack with no stamp at all (the
        // per-entry checks pass, the pack still lags the pipeline)
        File.Delete(Path.Combine(pack, "apace_stamp.json"));
        File.Delete(Path.Combine(pack, "tappables", "apace_stamp.json"));

        string served = WrapServedPack(pack);
        Assert.False(ClientContentPackBuilder.ServedPackHasContent(definition, served));
    }

    [Fact]
    public void ADefinitionChangeMovesTheStampAndFailsTheCheck()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        // the pack as the field server carries it: injected with the
        // allay at fly height 2
        ContentDefinition asInjected = Definition();
        ContentInjector.Inject(asInjected, pack, samples);
        string served = WrapServedPack(pack);
        Assert.True(ClientContentPackBuilder.ServedPackHasContent(asInjected, served));

        // the same mob list, the same ids in the metadata - only the fly
        // height moved: the shallow per-entry checks alone would pass, the
        // stamp catches it and the pack re-injects
        ContentDefinition changed = asInjected with { Mobs = [.. asInjected.Mobs.Select(m => m with { Fly = 3 })] };
        Assert.False(ClientContentPackBuilder.ServedPackHasContent(changed, served));
    }

    [Fact]
    public void TheWinterPaletteCoversTheMapInSnowAndRestoresExactly()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        string original = File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json"));

        ContentInjector.Inject(Definition("winter"), pack, samples);

        JsonNode palette = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")))!;
        JsonNode biome = palette["biomes"]![0]!;

        // snow-covered tiles: the greens wash into snow, the water freezes
        // pale, the beaches whiten - and the structures' heights are
        // geometry, untouched
        Assert.Equal([0.85f, 0.88f, 0.94f], ReadRgb(biome["base_background"]!["base_color"]!));
        Assert.Equal([0.62f, 0.76f, 0.88f], ReadRgb(biome["water"]!["base_color"]!));
        Assert.Equal([0.96f, 0.96f, 0.98f], ReadRgb(biome["beaches"]!["base_color"]!));
        Assert.Equal([0.16f, 0.3f, 0.2f], ReadRgb(biome["forests"]!["base_color"]!));
        Assert.NotNull(palette["structures"]);

        // the pack's own palette is preserved beside the themed one
        Assert.True(File.Exists(Path.Combine(pack, "map", "biome_palette.plains.json")));

        // switching back restores the original palette byte for byte
        ContentInjector.ApplyBiomePalette("plains", pack);
        Assert.Equal(original, File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")));
    }

    [Fact]
    public void TheNetherPaletteTurnsTheGreensCrimsonAndTheWaterToLava()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(Definition("nether"), pack, samples);

        JsonNode biome = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")))!["biomes"]![0]!;
        Assert.Equal([0.5f, 0.12f, 0.1f], ReadRgb(biome["base_background"]!["base_color"]!));
        Assert.Equal([0.85f, 0.25f, 0.05f], ReadRgb(biome["water"]!["base_color"]!));
        Assert.Equal([0.78f, 0.68f, 0.42f], ReadRgb(biome["beaches"]!["base_color"]!));
    }

    [Fact]
    public void TheSeasonalBiomeFollowsTheCalendar()
    {
        long Stamp(int year, int month, int day)
            => new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        // the calendar's own mapping: December-February winter, March-May
        // spring green, June-August summer green, September-November gold
        Assert.Equal("winter", ContentInjector.SeasonalTheme(Stamp(2026, 12, 16)));
        Assert.Equal("winter", ContentInjector.SeasonalTheme(Stamp(2027, 1, 31)));
        Assert.Equal("winter", ContentInjector.SeasonalTheme(Stamp(2027, 2, 28)));
        Assert.Equal("verdant", ContentInjector.SeasonalTheme(Stamp(2027, 3, 1)));
        Assert.Equal("verdant", ContentInjector.SeasonalTheme(Stamp(2027, 5, 31)));
        Assert.Equal("verdant", ContentInjector.SeasonalTheme(Stamp(2027, 7, 15)));
        Assert.Equal("verdant", ContentInjector.SeasonalTheme(Stamp(2027, 8, 31)));
        Assert.Equal("autumn", ContentInjector.SeasonalTheme(Stamp(2027, 9, 1)));
        Assert.Equal("autumn", ContentInjector.SeasonalTheme(Stamp(2027, 10, 31)));
        Assert.Equal("autumn", ContentInjector.SeasonalTheme(Stamp(2027, 11, 30)));

        // "seasonal" resolves to the calendar's concrete choice; a pinned
        // concrete theme never follows the calendar; null stays plains
        Assert.Equal("winter", ContentInjector.ResolveMapTheme("seasonal", Stamp(2026, 12, 16)));
        Assert.Equal("autumn", ContentInjector.ResolveMapTheme("seasonal", Stamp(2027, 10, 31)));
        Assert.Equal("verdant", ContentInjector.ResolveMapTheme("seasonal", Stamp(2027, 7, 15)));
        Assert.Equal("winter", ContentInjector.ResolveMapTheme("winter", Stamp(2027, 7, 15)));
        Assert.Equal("nether", ContentInjector.ResolveMapTheme("nether", Stamp(2026, 12, 16)));
        Assert.Equal("plains", ContentInjector.ResolveMapTheme(null, Stamp(2026, 12, 16)));
    }

    [Fact]
    public void TheAutumnPaletteTurnsTheGreensGoldAndTheWaterTeal()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        string original = File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json"));

        ContentInjector.Inject(Definition("autumn"), pack, samples);

        JsonNode biome = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")))!["biomes"]![0]!;
        Assert.Equal([0.78f, 0.6f, 0.24f], ReadRgb(biome["base_background"]!["base_color"]!));
        Assert.Equal([0.55f, 0.3f, 0.08f], ReadRgb(biome["forests"]!["base_color"]!));
        Assert.Equal([0.42f, 0.56f, 0.62f], ReadRgb(biome["water"]!["base_color"]!));
        Assert.True(File.Exists(Path.Combine(pack, "map", "biome_palette.plains.json")));

        // the roads stay plowed: the highways keep the pack's own asphalt
        Assert.Equal(ReadRgb(JsonNode.Parse(original)!["biomes"]![0]!["highway_major"]!["base_color"]!.DeepClone()),
            ReadRgb(biome["highway_major"]!["base_color"]!));

        ContentInjector.ApplyBiomePalette("plains", pack);
        Assert.Equal(original, File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")));
    }

    [Fact]
    public void TheVerdantPalettePaintsEveryAreaItsOwnGreen()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        string original = File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json"));

        ContentInjector.Inject(Definition("verdant"), pack, samples);

        JsonNode biome = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")))!["biomes"]![0]!;
        // the dark spruce forests, the light park green, the pitch fields
        Assert.Equal([0.1f, 0.26f, 0.12f], ReadRgb(biome["forests"]!["base_color"]!));
        Assert.Equal([0.56f, 0.72f, 0.32f], ReadRgb(biome["open_public_areas"]!["base_color"]!));
        Assert.Equal([0.16f, 0.42f, 0.22f], ReadRgb(biome["athletic_fields"]!["base_color"]!));
        // the olive fields, the blue water, the earth paths, the gray buildings
        Assert.Equal([0.45f, 0.5f, 0.26f], ReadRgb(biome["base_background"]!["base_color"]!));
        Assert.Equal([0.28f, 0.48f, 0.72f], ReadRgb(biome["water"]!["base_color"]!));
        Assert.Equal([0.45f, 0.36f, 0.25f], ReadRgb(biome["footpaths"]!["base_color"]!));
        Assert.Equal([0.55f, 0.53f, 0.5f], ReadRgb(biome["buildings"]!["base_color"]!));
        Assert.True(File.Exists(Path.Combine(pack, "map", "biome_palette.plains.json")));

        // the roads stay asphalt: the highways keep the pack's own color
        Assert.Equal(ReadRgb(JsonNode.Parse(original)!["biomes"]![0]!["highway_major"]!["base_color"]!.DeepClone()),
            ReadRgb(biome["highway_major"]!["base_color"]!));

        // an explicit plains is still the original palette byte for byte
        ContentInjector.ApplyBiomePalette("plains", pack);
        Assert.Equal(original, File.ReadAllText(Path.Combine(pack, "map", "biome_palette.json")));
    }

    [Fact]
    public void ASeasonalDefinitionStampsTheConcreteSeasonalTheme()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(Definition("seasonal"), pack, samples);

        // the pack and its stamp carry the CONCRETE theme the calendar
        // picked (mid-December: the snow) - the served-pack completeness
        // check compares concrete themes, never the "seasonal" alias
        JsonNode stamp = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "tappables", "apace_stamp.json")))!;
        Assert.Contains(stamp["map"]!.GetValue<string>(), new[] { "winter", "plains", "autumn", "verdant", "nether" });
        Assert.NotEqual("seasonal", stamp["map"]!.GetValue<string>());
    }

    [Fact]
    public void TheEndWaveRidesTheDefaults()
    {
        // the end wave rides the built-in defaults: the enderman, the
        // endermite, the shulker and the floating ender crystal file under
        // THE_END in the bestiary (the hostile trio hostile, the crystal
        // neutral), the crystal hovers (its vanilla float above the frame),
        // and the end items (pearl, eye, chorus, popped chorus, shell) plus
        // the end adventure crystal land in the catalog
        ContentDefinition healed = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));

        MobDefinition enderman = healed.Mobs.Single(mob => mob.Id == "enderman");
        MobDefinition endermite = healed.Mobs.Single(mob => mob.Id == "endermite");
        MobDefinition shulker = healed.Mobs.Single(mob => mob.Id == "shulker");
        MobDefinition crystal = healed.Mobs.Single(mob => mob.Id == "ender_crystal");

        Assert.All(new[] { enderman, endermite, shulker, crystal }, mob => Assert.Equal("THE_END", mob.Collection!.Biome));
        Assert.All(new[] { enderman, endermite, shulker }, mob => Assert.Equal("HOSTILE", mob.Collection!.Behavior));
        Assert.Equal("NEUTRAL", crystal.Collection!.Behavior);
        Assert.Equal(1f, crystal.Fly);
        Assert.Null(enderman.Fly);

        // the end drops resolve to shipped registry items (the pearl, the
        // eye, the chorus chain, the shells, the end crystal - every uuid
        // the end mobs may roll)
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        string registry = Path.Combine(dir!.FullName, "src", "Apace.Buildplate", "registry", "items_catalog.json");
        HashSet<string> registryUuids = [.. JsonNode.Parse(File.ReadAllText(registry))!.AsArray()
            .Select(item => item!["uuid"]!.GetValue<string>())];
        Assert.All(
            new[] { enderman, endermite, shulker, crystal }.SelectMany(mob => mob.Tappable!.DropSets.SelectMany(set => set.Items)),
            item => Assert.Contains(item, registryUuids));

        // the end items ride the defaults too: the pearl, the eye, the
        // chorus pair, the shell and the end adventure crystal
        Assert.Contains(healed.Items, item => item.Id == "ender_pearl");
        Assert.Contains(healed.Items, item => item.Id == "ender_eye");
        Assert.Contains(healed.Items, item => item.Id == "popped_chorus_fruit");
        Assert.Contains(healed.Items, item => item.Id == "shulker_shell");
        Assert.Contains(healed.Items, item => item.Id == "adventure_crystal_end");
    }

    [Fact]
    public void ThePortWaveRidesTheDefaults()
    {
        // the port wave rides the built-in defaults: the modern mobs (the
        // armadillo, the breeze, the creaking and the happy ghast) join the
        // bestiary with their vanilla behaviors, the happy ghast HOVERS
        // (three blocks up, the allay's hover at ghast height), and the
        // modern items (the scute, the breeze rod, the mace, the trial key,
        // the ominous bottle, the resin) land in the catalog
        ContentDefinition healed = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));

        MobDefinition armadillo = healed.Mobs.Single(mob => mob.Id == "armadillo");
        MobDefinition breeze = healed.Mobs.Single(mob => mob.Id == "breeze");
        MobDefinition creaking = healed.Mobs.Single(mob => mob.Id == "creaking");
        MobDefinition ghast = healed.Mobs.Single(mob => mob.Id == "happy_ghast");

        Assert.Equal("MESA", armadillo.Collection!.Biome);
        Assert.Equal("PASSIVE", armadillo.Collection!.Behavior);
        Assert.Equal("OVERWORLD", breeze.Collection!.Biome);
        Assert.Equal("HOSTILE", breeze.Collection!.Behavior);
        Assert.Equal("ROOFED_FOREST", creaking.Collection!.Biome);
        Assert.Equal("HOSTILE", creaking.Collection!.Behavior);
        Assert.Equal("OVERWORLD", ghast.Collection!.Biome);
        Assert.Equal("PASSIVE", ghast.Collection!.Behavior);
        Assert.Equal(3f, ghast.Fly);
        Assert.Null(armadillo.Fly);

        // the port drops resolve to shipped registry items
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
        {
            dir = dir.Parent;
        }

        string registry = Path.Combine(dir!.FullName, "src", "Apace.Buildplate", "registry", "items_catalog.json");
        HashSet<string> registryUuids = [.. JsonNode.Parse(File.ReadAllText(registry))!.AsArray()
            .Select(item => item!["uuid"]!.GetValue<string>())];
        Assert.All(
            new[] { armadillo, breeze, creaking, ghast }.SelectMany(mob => mob.Tappable!.DropSets.SelectMany(set => set.Items)),
            item => Assert.Contains(item, registryUuids));

        // the port items ride the defaults too
        Assert.Contains(healed.Items, item => item.Id == "armadillo_scute");
        Assert.Contains(healed.Items, item => item.Id == "breeze_rod");
        Assert.Contains(healed.Items, item => item.Id == "mace");
        Assert.Contains(healed.Items, item => item.Id == "trial_key");
        Assert.Contains(healed.Items, item => item.Id == "ominous_bottle");
        Assert.Contains(healed.Items, item => item.Id == "resin_clump");
    }

    private static float[] ReadRgb(JsonNode color)
        => [.. color.AsArray().Take(3).Select(channel => channel!.GetValue<float>())];

    [Fact]
    public void AStoredDefinitionPredatingTheDefaultsIsHealed()
    {
        // a content-update.json frozen at the wave-one era: the allay without
        // its fly height, no goat, no map biome - and a hand-customized
        // camel whose drops must never be touched by the heal
        string stale = Path.Combine(_dir, "content-update.json");
        File.WriteAllText(stale, """
            {
              "Mobs": [
                {
                  "Id": "allay",
                  "Animations": "auto",
                  "Tappable": {
                    "DropSets": [ { "Items": [ "051081b4-0e56-33c6-23db-1fab31aa7143" ], "Chance": 100 } ],
                    "ItemCounts": { "051081b4-0e56-33c6-23db-1fab31aa7143": { "Min": 1, "Max": 2 } }
                  }
                },
                {
                  "Id": "camel",
                  "Animations": "verbatim",
                  "Tappable": {
                    "DropSets": [ { "Items": [ "127aa17d-3087-564d-718f-568b4a695e30" ], "Chance": 100 } ],
                    "ItemCounts": { "127aa17d-3087-564d-718f-568b4a695e30": { "Min": 1, "Max": 2 } }
                  }
                }
              ]
            }
            """);

        ContentDefinition healed = ClientContentPackBuilder.LoadContentDefinition(stale);

        // the allay gained its fly height from the newer default - the
        // heal the field server's allay was waiting for
        MobDefinition allay = healed.Mobs.Single(mob => mob.Id == "allay");
        Assert.Equal(2, allay.Fly);

        // the default entries the file predates are appended
        Assert.Contains(healed.Mobs, mob => mob.Id == "goat");
        Assert.Contains(healed.Mobs, mob => mob.Id == "sniffer");

        // a file without the map biome takes the default's (the calendar
        // - seasonal - so the map follows the seasons); the golden
        // tappables and the wave items arrive too
        Assert.Equal("seasonal", healed.MapBiome);
        Assert.NotNull(healed.Golden);
        Assert.NotEmpty(healed.Items);

        // the hand-customized camel keeps its exact drop table as written
        MobDefinition camel = healed.Mobs.Single(mob => mob.Id == "camel");
        Assert.Equal("verbatim", camel.Animations);
        TappableDropSet camelDrop = Assert.Single(camel.Tappable!.DropSets);
        Assert.Equal(100, camelDrop.Chance);
        Assert.Equal(["127aa17d-3087-564d-718f-568b4a695e30"], camelDrop.Items);
    }

    [Fact]
    public void AStoredDefinitionEqualToTheDefaultsIsHealedIntoThemExactly()
    {
        // a file that round-trips the current defaults heals into exactly
        // the defaults (no drift, no duplicates)
        string stored = Path.Combine(_dir, "content-update.json");
        ClientContentPackBuilder.DefaultContentDefinition().Save(stored);

        ContentDefinition healed = ClientContentPackBuilder.LoadContentDefinition(stored);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(ClientContentPackBuilder.SerializeDefinition(ClientContentPackBuilder.DefaultContentDefinition())),
            JsonNode.Parse(ClientContentPackBuilder.SerializeDefinition(healed))));
    }

    [Fact]
    public void TheWriterPinsTheOwnEggIntoEveryDropSetOfACollectionMob()
    {
        // 17.12 field report: "tadpoles don't drop tadpoles" - the operator's
        // stored definition predates the eggs, the merge heal preserves drop
        // sets verbatim by design, so the served pool rolled forever without
        // the mob's own egg. The writer now pins the egg into every drop set
        // of every collection mob, whatever the stored definition says.
        string tappablesDir = Path.Combine(_dir, "tappables");
        string egg = ContentInjector.ItemUuid("tadpole");

        ContentDefinition definition = new()
        {
            Mobs =
            [
                new MobDefinition
                {
                    Id = "tadpole",
                    Terrain = "water",
                    Tappable = new TappableDefinition
                    {
                        // the pre-egg shape: themed loot, no own egg anywhere
                        DropSets =
                        [
                            new TappableDropSet { Items = ["051081b4-0e56-33c6-23db-1fab31aa7143"], Chance = 60 },
                            new TappableDropSet { Items = ["6f27b4c0-4b16-4f7f-b7ff-7d16cd5d0e11"], Chance = 40 },
                        ],
                        ItemCounts = new Dictionary<string, TappableItemCount>
                        {
                            { "051081b4-0e56-33c6-23db-1fab31aa7143", new TappableItemCount(1, 2) },
                        },
                    },
                    Collection = new MobCollectionDefinition { EggTint = "#1c9dc9", Biome = "NONE" },
                },
            ],
        };

        TappableWriter.WriteAll(definition, tappablesDir);

        string written = Path.Combine(tappablesDir, "modern", "tadpole_tappable_map.json");
        Assert.True(File.Exists(written));
        JsonNode root = JsonNode.Parse(File.ReadAllText(written))!;

        // every drop set carries the mob's own egg, the counts pin it 1-1
        foreach (JsonNode? dropSet in (JsonArray)root["dropSets"]!)
        {
            Assert.Contains(egg, ((JsonArray)dropSet!["items"]!).Select(node => node!.GetValue<string>()));
        }

        Assert.NotNull(root["itemCounts"]![egg]);
        Assert.Equal(1, (int)root["itemCounts"]![egg]!["min"]!);
        Assert.Equal(1, (int)root["itemCounts"]![egg]!["max"]!);

        // idempotent: rewriting the same definition does not duplicate the egg
        string first = File.ReadAllText(written);
        TappableWriter.WriteAll(definition, tappablesDir);
        string second = File.ReadAllText(written);
        Assert.Equal(first, second);
    }

    [Fact]
    public void TheRefreshWritesTheCatalogEvenWhenThePoolStepDies()
    {
        // 18.12 field report: frogs tapped clay and the bestiary showed only
        // OG mobs on the NEWEST image - the panel's single heal call died
        // mid-way, and whatever step threw took every LATER step down with
        // it (the pool landing while the catalog died), with nothing left
        // retrying it. The refresh is per-step now, and the serving
        // processes (the tappable generator, the ApiServer) heal themselves
        // - so a failing pool write must not cost the catalog its bestiary
        // cards.
        string stored = Path.Combine(_dir, "content-update.json");
        ClientContentPackBuilder.DefaultContentDefinition().Save(stored);

        // a file where the tappables DIRECTORY belongs: the pool step dies on it
        string poolBlocker = Path.Combine(_dir, "tappables");
        File.WriteAllText(poolBlocker, "not a directory");

        var errors = new List<string>();
        ContentDefinitionHeal.RefreshDefinitionData(stored, _dir, null, errors.Add);

        // the pool step failed - loudly, and without taking the rest down
        Assert.Contains(errors, error => error.Contains("Could not refresh the tappable pool"));

        // the catalog steps still landed: the bestiary cards (the journal
        // groups are all vanilla names now - the content journal-group file
        // is NOT written, and the loader's own groups carry the entries)
        string items = Path.Combine(_dir, "catalog", "items_content.json");
        Assert.True(File.Exists(items));
        Assert.Contains("journalEntry", File.ReadAllText(items));
        Assert.False(File.Exists(Path.Combine(_dir, "catalog", "itemJournalGroups_content.json")));

        // the blocker file is untouched - the failed step wrote nothing
        Assert.Equal("not a directory", File.ReadAllText(poolBlocker));
    }

    [Fact]
    public void TheRefreshIsSafeToRunAtEveryProcessStart()
    {
        // the generator, the ApiServer and the panel all run the heal now -
        // the second (and third) run must leave byte-identical files
        // (idempotent writes, the named mutex serializing concurrent boots)
        string stored = Path.Combine(_dir, "content-update.json");
        ClientContentPackBuilder.DefaultContentDefinition().Save(stored);

        ContentDefinitionHeal.RefreshDefinitionData(stored, _dir, null, null);
        string firstItems = File.ReadAllText(Path.Combine(_dir, "catalog", "items_content.json"));
        string firstPool = File.ReadAllText(Path.Combine(_dir, "tappables", "modern", "frog_tappable_map.json"));

        ContentDefinitionHeal.RefreshDefinitionData(stored, _dir, null, null);
        Assert.Equal(firstItems, File.ReadAllText(Path.Combine(_dir, "catalog", "items_content.json")));
        Assert.Equal(firstPool, File.ReadAllText(Path.Combine(_dir, "tappables", "modern", "frog_tappable_map.json")));

        // and the pool carries the frog's own egg after the heal - the
        // collection mob's tap can roll its own item again
        string egg = ContentInjector.ItemUuid("frog");
        JsonNode root = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "tappables", "modern", "frog_tappable_map.json")))!;
        Assert.All((JsonArray)root["dropSets"]!, set =>
            Assert.Contains(egg, ((JsonArray)set!["items"]!).Select(node => node!.GetValue<string>())));
    }

    [Fact]
    public void TheHealedRuntimeRollsTheMobsOwnEggFromTheOldEraDefinition()
    {
        // the 18.12 field report, END TO END: the operator's stored
        // content-update.json is from the pre-collection era (clay-only drop
        // sets, no Collection anywhere - the exact shape the field carried),
        // the runtime heals at start, and the very next frog/tadpole taps
        // must roll the mob's own egg alongside the clay - with the bestiary
        // cards landing in the served catalog. The whole chain, no seams
        // skipped: stored file -> heal -> pool files -> the real pool loader
        // -> the real drop-set roll (the panel-trigger's roll mirrors the
        // generator's own) -> the award's items.
        string staticdata = Path.Combine(_dir, "staticdata");
        string stored = Path.Combine(_dir, "content-update.json");

        // the deployment's staticdata carries the game's own catalog (the
        // staticdata submodule's files) beside the content the heal writes
        string repoCatalog = FindRepoCatalog();
        foreach (string file in Directory.GetFiles(repoCatalog, "*.json"))
        {
            Directory.CreateDirectory(Path.Combine(staticdata, "catalog"));
            File.Copy(file, Path.Combine(staticdata, "catalog", Path.GetFileName(file)));
        }

        string clay = "538fb01a-61f7-9513-d991-a416641ae037";        // minecraft:clay
        string clayBall = "4165940c-458f-e81c-b694-9446460ef9f5";    // minecraft:clay_ball
        new ContentDefinition
        {
            MapBiome = "winter",
            Mobs =
            [
                new MobDefinition
                {
                    Id = "frog",
                    Animations = "auto",
                    Tappable = new TappableDefinition
                    {
                        // the pre-egg, pre-collection era: clay only
                        DropSets = [new TappableDropSet { Items = [clay], Chance = 120 }],
                        ItemCounts = new Dictionary<string, TappableItemCount> { { clay, new TappableItemCount(1, 2) } },
                    },
                },
                new MobDefinition
                {
                    Id = "tadpole",
                    Animations = "auto",
                    Terrain = "water",
                    Tappable = new TappableDefinition
                    {
                        DropSets = [new TappableDropSet { Items = [clayBall], Chance = 80 }],
                        ItemCounts = new Dictionary<string, TappableItemCount> { { clayBall, new TappableItemCount(1, 2) } },
                    },
                },
            ],
        }.Save(stored);

        // the generator's own start step, verbatim
        ContentDefinitionHeal.RefreshDefinitionData(stored, staticdata, null, null);

        // the healed pool file carries the mob's own egg in EVERY set
        string frogEgg = ContentInjector.ItemUuid("frog");
        string tadpoleEgg = ContentInjector.ItemUuid("tadpole");
        JsonNode frogFile = JsonNode.Parse(File.ReadAllText(Path.Combine(staticdata, "tappables", "modern", "frog_tappable_map.json")))!;
        JsonNode tadpoleFile = JsonNode.Parse(File.ReadAllText(Path.Combine(staticdata, "tappables", "modern", "tadpole_tappable_map.json")))!;
        Assert.All((JsonArray)frogFile["dropSets"]!, set => Assert.Contains(frogEgg, ((JsonArray)set!["items"]!).Select(node => node!.GetValue<string>())));
        Assert.All((JsonArray)tadpoleFile["dropSets"]!, set => Assert.Contains(tadpoleEgg, ((JsonArray)set!["items"]!).Select(node => node!.GetValue<string>())));

        // the generator boots on the healed files (the real loader, modern
        // mobs on) and the ROLL hands the egg out with the clay
        var staticData = new StaticData.StaticData(staticdata, workshopBoosts: false, modernMobs: true);
        Assert.Contains(staticData.TappablesConfig.Tappables, entry => entry.Icon == "genoa:frog_tappable_map");

        var request = new TappableSpawnRequest("genoa:frog_tappable_map", 52.0, 21.0, 5);
        var random = new Random(20261218);
        for (int i = 0; i < 100; i++)
        {
            var rolled = TappableSpawnHandler.Build(staticData, request, 1_000_000L, random);
            Assert.NotNull(rolled);
            Assert.Contains(rolled!.Items, item => item.Id == frogEgg);
        }

        // the bestiary cards landed in the SERVED catalog - through the real
        // loader's merge: the frog's own MOB record carries its journal entry
        // under a VANILLA group name ("turtle" - the 2019 client resolves the
        // group against its own universe; "1.20.4 mobs" made it drop the
        // whole catalog response), and the game's own groups are untouched
        Assert.DoesNotContain(staticData.Catalog.ItemJournalGroupsCatalog.Groups, group => group.Name == "1.20.4 mobs");
        Assert.Contains(staticData.Catalog.ItemJournalGroupsCatalog.Groups, group => group.Name == "turtle");
        Assert.Equal("turtle", staticData.Catalog.ItemsCatalog.GetItem(frogEgg)?.JournalEntry?.Group);
        Assert.Equal("fish", staticData.Catalog.ItemsCatalog.GetItem(tadpoleEgg)?.JournalEntry?.Group);
        Assert.NotNull(staticData.Catalog.ItemsCatalog.GetItem(frogEgg)?.JournalEntry);
        Assert.NotNull(staticData.Catalog.ItemsCatalog.GetItem(tadpoleEgg)?.JournalEntry);
    }

    /// <summary>Locates the repo's checked-out staticdata submodule catalog
    /// (the CI checkouts carry the submodule; the local discipline does too).
    /// </summary>
    private static string FindRepoCatalog()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string candidate = Path.Combine(dir, "staticdata", "catalog");
            if (File.Exists(Path.Combine(candidate, "items.json")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The staticdata submodule's catalog is not checked out - init the submodule to run this test");
    }

    [Fact]
    public void TheNetherWindowStatePersistsAndReadsBack()
    {
        string dir = Path.Combine(_dir, "staticdata");
        Directory.CreateDirectory(dir);

        Assert.Null(NetherWindowState.TryRead(dir));

        NetherWindowState.Write(dir, end: 1234567890, steady: "winter");
        (long end, string steady) = NetherWindowState.TryRead(dir)!.Value;
        Assert.Equal(1234567890, end);
        Assert.Equal("winter", steady);
        Assert.True(NetherWindowState.IsActive((end, steady), now: end - 1));
        Assert.False(NetherWindowState.IsActive((end, steady), now: end));

        NetherWindowState.Clear(dir);
        Assert.Null(NetherWindowState.TryRead(dir));
    }
}
