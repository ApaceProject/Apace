using System.IO.Compression;
using System.Text.Json.Nodes;
using Apace.LauncherUI.Services;
using Apace.StaticData;

namespace Apace.Tests;

public sealed class ClientContentPackTests : IDisposable
{
    private readonly string _dir;

    public ClientContentPackTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-contentpack-{Guid.NewGuid():N}");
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

    [Fact]
    public void ThePackCarriesEveryDefaultDefinitionMobAdaptedToTheOldClient()
    {
        string samples = WriteSamplesFixture();
        string output = Path.Combine(_dir, "resourcepack-1.20.4.zip");

        ClientContentPackBuilder.Build(samples, output);

        Assert.True(File.Exists(output));

        using var resourcePack = ZipFile.OpenRead(output);
        ZipArchiveEntry? wrapper = resourcePack.GetEntry("genoa.mcpack");
        Assert.NotNull(wrapper);

        using var mcpackStream = wrapper!.Open();
        using var mcpack = new ZipArchive(mcpackStream, ZipArchiveMode.Read);
        HashSet<string> entries = [.. mcpack.Entries.Select(entry => entry.FullName)];

        // the default definition's mobs: the first two waves, with the
        // texture at the fixed-skin path (the frog's temperate, the
        // axolotl's lucy) and no animation_controllers entry for the
        // controller-less strider
        foreach ((string mob, string texture) in new[]
                 {
                     ("sniffer", "sniffer"), ("camel", "camel"), ("goat", "goat"),
                     ("allay", "allay"), ("tadpole", "tadpole"), ("hoglin", "hoglin"),
                     ("zoglin", "zoglin"), ("piglin", "piglin"), ("piglin_brute", "piglin_brute"),
                     ("frog", "temperate_frog"), ("axolotl", "axolotl_lucy"), ("strider", "strider"),
                 })
        {
            Assert.Contains($"entity/{mob}.entity.json", entries);
            Assert.Contains($"models/entity/{mob}.geo.json", entries);
            Assert.Contains($"textures/entity/{mob}/{texture}.png", entries);
            Assert.Contains($"animations/{mob}.animation.json", entries);
            Assert.Contains($"render_controllers/{mob}.render_controllers.json", entries);
            if (mob != "strider")
            {
                Assert.Contains($"animation_controllers/{mob}.animation_controllers.json", entries);
            }
        }

        string snifferJson = ReadEntry(mcpack, "entity/sniffer.entity.json");
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        JsonNode description = sniffer["minecraft:client_entity"]!["description"]!;

        // the sniffer material does not exist on the 1.16-era engine, and its
        // texture carries transparent texels with black RGB underneath - the
        // alpha-tested vanilla material renders them correctly
        Assert.Equal("entity_alphatest", description["materials"]!["default"]!.GetValue<string>());

        // sounds and particles the old engine has no definitions for
        Assert.Null(description["sound_effects"]);
        Assert.Null(description["particle_effects"]);

        // only Molang the old engine knows - the camel's dash-cooldown lines
        // call query.has_dash_cooldown (a 1.20 query) and must not survive
        Assert.Equal(
            "variable.moving = query.modified_move_speed > 0.0;",
            description["scripts"]!["pre_animation"]![0]!.GetValue<string>());

        // the geometry and identifiers survive verbatim
        Assert.Equal("geometry.sniffer", description["geometry"]!["default"]!.GetValue<string>());
        Assert.Equal("minecraft:sniffer", description["identifier"]!.GetValue<string>());
    }

    [Fact]
    public void ThePackBuildsVerbatimGeometryFiles()
    {
        string samples = WriteSamplesFixture();
        string output = Path.Combine(_dir, "resourcepack-1.20.4.zip");

        ClientContentPackBuilder.Build(samples, output);

        using var resourcePack = ZipFile.OpenRead(output);
        using var mcpackStream = resourcePack.GetEntry("genoa.mcpack")!.Open();
        using var mcpack = new ZipArchive(mcpackStream, ZipArchiveMode.Read);

        // geometry is copied byte for byte from the official samples
        string geo = ReadEntry(mcpack, "models/entity/sniffer.geo.json");
        Assert.Contains("\"minecraft:geometry\"", geo);
        Assert.Contains("geometry.sniffer", geo);
    }

    [Fact]
    public void ModernTappablesJoinThePoolOnlyWhenTheOperatorOptsIn()
    {
        string tappablesDir = Path.Combine(_dir, "tappables");
        Directory.CreateDirectory(tappablesDir);
        Directory.CreateDirectory(Path.Combine(tappablesDir, "modern"));

        File.WriteAllText(Path.Combine(tappablesDir, "cow_tappable_map.json"), $$"""
            {
              "icon": "genoa:cow_tappable_map",
              "dropSets": [ { "items": [ "{{CowItemId}}"], "chance": 1 } ],
              "itemCounts": { "{{CowItemId}}": { "min": 1, "max": 1 } }
            }
            """);
        File.WriteAllText(Path.Combine(tappablesDir, "modern", "sniffer_tappable_map.json"), $$"""
            {
              "icon": "genoa:sniffer_tappable_map",
              "dropSets": [ { "items": [ "{{WheatSeedsItemId}}"], "chance": 1 } ],
              "itemCounts": { "{{WheatSeedsItemId}}": { "min": 1, "max": 1 } }
            }
            """);

        var withoutModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: false);
        var withModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: true);

        Assert.Single(withoutModern.Tappables);
        Assert.Equal("genoa:cow_tappable_map", withoutModern.Tappables[0].Icon);

        Assert.Equal(2, withModern.Tappables.Length);
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:sniffer_tappable_map");
    }

    /// <summary>
    /// Local smoke test against real bedrock-samples (set
    /// APACE_BEDROCK_SAMPLES to the extracted resource_pack folder); a no-op
    /// when the variable is absent so CI never needs the download.
    /// </summary>
    [Fact]
    public void RealBedrockSamplesBuildThePack()
    {
        string? samples = Environment.GetEnvironmentVariable("APACE_BEDROCK_SAMPLES");
        if (samples is null)
        {
            return;
        }

        string output = Path.Combine(_dir, "resourcepack-1.20.4.zip");
        ClientContentPackBuilder.Build(samples, output);

        Assert.True(File.Exists(output));
        Assert.True(new FileInfo(output).Length > 10_000);

        using var resourcePack = ZipFile.OpenRead(output);
        using var mcpackStream = resourcePack.GetEntry("genoa.mcpack")!.Open();
        using var mcpack = new ZipArchive(mcpackStream, ZipArchiveMode.Read);

        // 6 entries per mob (the adapted entity plus the five verbatim
        // files), for the twelve mobs of the default definition, minus the
        // rig files the two reuse mobs share with their siblings (the
        // zoglin and the piglin brute render with the hoglin's and the
        // piglin's geometry, animations and controllers) and minus the
        // strider's animation_controllers entry (it ships none - its
        // animations play through scripts.animate): 72 - 3 - 3 - 1
        Assert.Equal(65, mcpack.Entries.Count);

        string snifferJson = ReadEntry(mcpack, "entity/sniffer.entity.json");
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        JsonNode description = sniffer["minecraft:client_entity"]!["description"]!;
        Assert.Equal("entity_alphatest", description["materials"]!["default"]!.GetValue<string>());
        Assert.Null(description["sound_effects"]);
        Assert.Equal("minecraft:sniffer", description["identifier"]!.GetValue<string>());
    }

    /// <summary>
    /// The injection core against a minimal extracted genoa pack: the cow
    /// tappable templates get cloned per mob, the real geometry from the
    /// samples lands under the three tappable geometry identifiers, the
    /// metadata gains the entries, the manifest version moves and the pack
    /// indexes are regenerated with the new files.
    /// </summary>
    [Fact]
    public void InjectingTappablesExtendsTheServedGenoaPack()
    {
        string samples = WriteSamplesFixture();
        string pack = WriteGenoaPackFixture();
        int originalVersion = ReadManifestPatch(pack);

        ClientContentPackBuilder.InjectTappables(pack, samples);

        // the map actor: cloned from the cow, fully renamed, real geometry
        string mapEntity = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json"));
        Assert.Contains("genoa:sniffer_tappable_map", mapEntity);
        Assert.Contains("geometry.sniffer_tappable_map", mapEntity);
        Assert.Contains("tappables/sniffer/sniffer_tappable", mapEntity);
        Assert.DoesNotContain("cow", mapEntity);

        string mapGeo = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.geo.json"));
        Assert.Contains("geometry.sniffer_tappable_map", mapGeo);
        Assert.Contains("minecraft:geometry", mapGeo);

        // the plain entity definition - adapted for the old engine, with its
        // own geometry identifier, animations and texture
        string baseEntity = File.ReadAllText(Path.Combine(pack, "entity", "sniffer.entity.json"));
        Assert.Contains("minecraft:sniffer", baseEntity);
        Assert.Contains("\"default\": \"entity_alphatest\"", baseEntity);
        Assert.DoesNotContain("sound_effects", baseEntity);
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "sniffer.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "animations", "sniffer.animation.json")));
        Assert.True(File.Exists(Path.Combine(pack, "animation_controllers", "sniffer.animation_controllers.json")));
        Assert.True(File.Exists(Path.Combine(pack, "render_controllers", "sniffer.render_controllers.json")));
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "sniffer", "sniffer.png")));

        // the tap sequence and the AR entity
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "sequence", "sniffer_tap_seq.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "sequence", "sniffer_tap_seq_tap_1.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "sequence", "sniffer_tap_seq_rare.vig.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "tappable_sniffer.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "camel_tappable.png")));
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "camel_tappable.png")));

        // the metadata: tags + vignettes for both mobs, comments stripped
        string metadata = File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json"));
        Assert.DoesNotContain("//", metadata);
        Assert.Contains("\"genoa:sniffer_tappable_map\"", metadata);
        Assert.Contains("\"genoa:camel_tappable_map\"", metadata);
        Assert.Contains("\"Sniffer\"", metadata);
        Assert.Contains("genoa:sniffer_tappable_sequence_vignette", metadata);

        // the manifest version moved so clients redownload
        Assert.Equal(originalVersion + 1, ReadManifestPatch(pack));

        // the indexes cover the new files
        string contents = File.ReadAllText(Path.Combine(pack, "contents.json"));
        Assert.Contains("tappables/sniffer/map/sniffer_tap_map.ent.json", contents);
        Assert.Contains("textures/entity/sniffer_tappable.png", contents);
        // the textures list covers the textures/ tree only - the tappables/
        // textures are referenced straight from the entity definitions, and
        // the original pack's list has no tappables/ entries either
        string textures = File.ReadAllText(Path.Combine(pack, "textures", "textures_list.json"));
        Assert.Contains("textures/entity/sniffer_tappable", textures);
        Assert.DoesNotContain("tappables/", textures);
    }

    /// <summary>
    /// Local smoke test against the real community genoa pack and the real
    /// bedrock-samples (set APACE_GENOA_PACK to the extracted pack folder and
    /// APACE_BEDROCK_SAMPLES to the extracted resource_pack folder); a no-op
    /// when the variables are absent.
    /// </summary>
    [Fact]
    public void RealCommunityPackGainsTheTappables()
    {
        string? pack = Environment.GetEnvironmentVariable("APACE_GENOA_PACK");
        string? samples = Environment.GetEnvironmentVariable("APACE_BEDROCK_SAMPLES");
        if (pack is null || samples is null)
        {
            return;
        }

        // work on a copy - the source folder must stay pristine
        string copy = Path.Combine(_dir, "real-pack");
        CopyDirectory(new DirectoryInfo(pack), new DirectoryInfo(copy));

        int originalVersion = ReadManifestPatch(copy);
        ClientContentPackBuilder.InjectTappables(copy, samples);

        Assert.True(File.Exists(Path.Combine(copy, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(copy, "tappables", "sniffer", "sequence", "sniffer_tap_seq_tap_7.anim.json")));
        Assert.True(File.Exists(Path.Combine(copy, "tappables", "camel", "camel_tappable.png")));
        Assert.True(File.Exists(Path.Combine(copy, "models", "entity", "sniffer_tappable.geo.json")));
        Assert.True(File.Exists(Path.Combine(copy, "entity", "sniffer.entity.json")));
        Assert.True(File.Exists(Path.Combine(copy, "animations", "sniffer.animation.json")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "sniffer", "sniffer.png")));

        // the wave-two variants land their fixed skins only - one texture
        // each, nothing dangling - and the strider keeps its scripts
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "frog", "temperate_frog.png")));
        Assert.False(File.Exists(Path.Combine(copy, "textures", "entity", "frog", "warm_frog.png")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "axolotl", "axolotl_lucy.png")));
        Assert.False(File.Exists(Path.Combine(copy, "textures", "entity", "axolotl", "axolotl_blue.png")));
        Assert.False(File.Exists(Path.Combine(copy, "animation_controllers", "strider.animation_controllers.json")));

        Assert.Equal(originalVersion + 1, ReadManifestPatch(copy));

        string metadata = File.ReadAllText(Path.Combine(copy, "tappables", "tappable_metadata.json"));
        Assert.Contains("genoa:sniffer_tappable_map", metadata);
        Assert.Contains("genoa:camel_tappable_map", metadata);

        // every JSON we produced or rewrote parses (the pack's own untouched
        // files may carry the Bedrock-typical // comments, which are fine for
        // the game but not for a strict parser - so validate only ours)
        string[] ours =
        [
            "tappables/tappable_metadata.json",
            "manifest.json",
            "contents.json",
            "textures/textures_list.json",
            "entity/tappable_sniffer.ent.json",
            "entity/tappable_camel.ent.json",
            "entity/sniffer.entity.json",
            "entity/camel.entity.json",
            "models/entity/sniffer_tappable.geo.json",
            "models/entity/camel_tappable.geo.json",
            "tappables/sniffer/map/sniffer_tap_map.ent.json",
            "tappables/camel/map/camel_tap_map.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq_tap_7.anim.json",
            "tappables/camel/sequence/camel_tap_seq_idle.anim.json",
            "entity/frog.entity.json",
            "entity/axolotl.entity.json",
            "entity/strider.entity.json",
            "render_controllers/frog.render_controllers.json",
            "render_controllers/axolotl.render_controllers.json",
            "render_controllers/strider.render_controllers.json",
            "tappables/frog/map/frog_tap_map.ent.json",
            "tappables/strider/map/strider_tap_map.ent.json",
        ];
        foreach (string file in ours)
        {
            try
            {
                JsonNode.Parse(File.ReadAllText(Path.Combine(copy, file)));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Invalid JSON produced at {file}: {ex.Message}", ex);
            }
        }
    }

    private static void CopyDirectory(DirectoryInfo source, DirectoryInfo target)
        => ContentPackFixtures.CopyDirectory(source, target);

    private static int ReadManifestPatch(string pack)
        => ContentPackFixtures.ReadManifestPatch(pack);

    private string WriteGenoaPackFixture()
        => ContentPackFixtures.WriteGenoaPackFixture(_dir);

    private const string CowItemId = "214103ec-f98b-4d7a-3dea-a69b696cefc2";
    private const string WheatSeedsItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098";

    /// <summary>
    /// The operator icons must be found in BOTH layout shapes: a deployment's
    /// publish flattens staticdata-extras onto staticdata (publish.ps1) - the
    /// docker image's only copy - while a dev checkout keeps them at
    /// staticdata-extras/item_icons above the binaries. The field report was
    /// the deployment shape: "Background pack re-injection failed:
    /// bedrock-samples has no item icon for 'music_disc_pigstep' ... and no
    /// custom icon directory was given" - the pack froze at the wave-two
    /// state and every later wave looked like "nothing changed".
    /// </summary>
    [Fact]
    public void TheOperatorIconsResolveInBothTheOverlayAndTheCheckoutShape()
    {
        // the deployment shape: staticdata/item_icons next to the binary's
        // great-grandparent (publish.ps1's flattened overlay)
        string deployRoot = Path.Combine(_dir, "deploy");
        string deployIcons = Path.Combine(deployRoot, "staticdata", "item_icons");
        string deployBinary = Path.Combine(deployRoot, "launcher");
        Directory.CreateDirectory(deployIcons);
        Directory.CreateDirectory(deployBinary);
        Assert.Equal(deployIcons, ClientContentPackBuilder.ExtrasIconsDir(deployBinary));

        // the checkout shape: staticdata-extras/item_icons above the binary
        string repoRoot = Path.Combine(_dir, "repo");
        string checkoutIcons = Path.Combine(repoRoot, "staticdata-extras", "item_icons");
        string checkoutBinary = Path.Combine(repoRoot, "src", "Apace.LauncherUI", "bin", "Release", "net10.0");
        Directory.CreateDirectory(checkoutIcons);
        Directory.CreateDirectory(checkoutBinary);
        Assert.Equal(checkoutIcons, ClientContentPackBuilder.ExtrasIconsDir(checkoutBinary));

        // nothing above: null (the icons genuinely absent, the injection
        // would fail loudly with the item's id in the message)
        string bareRoot = Path.Combine(_dir, "bare");
        Directory.CreateDirectory(bareRoot);
        Assert.Null(ClientContentPackBuilder.ExtrasIconsDir(bareRoot));
    }

    private static string ReadEntry(ZipArchive archive, string entryName)
    {
        using var reader = new StreamReader(archive.GetEntry(entryName)!.Open());
        return reader.ReadToEnd();
    }

    private string WriteSamplesFixture()
        => ContentPackFixtures.WriteSamplesFixture(_dir);
}
