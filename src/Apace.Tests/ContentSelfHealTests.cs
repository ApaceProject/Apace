// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.IO.Compression;
using System.Text.Json.Nodes;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;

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

        // a file without the map biome takes the default's (winter in
        // December); the golden tappables and the wave items arrive too
        Assert.Equal("winter", healed.MapBiome);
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
