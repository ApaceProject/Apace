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
    public void ThePackCarriesBothMobsWithDefinitionsAdaptedToTheOldClient()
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

        foreach (string mob in new[] { "sniffer", "camel" })
        {
            Assert.Contains($"entity/{mob}.entity.json", entries);
            Assert.Contains($"models/entity/{mob}.geo.json", entries);
            Assert.Contains($"textures/entity/{mob}/{mob}.png", entries);
            Assert.Contains($"animations/{mob}.animation.json", entries);
            Assert.Contains($"animation_controllers/{mob}.animation_controllers.json", entries);
            Assert.Contains($"render_controllers/{mob}.render_controllers.json", entries);
        }

        string snifferJson = ReadEntry(mcpack, "entity/sniffer.entity.json");
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        JsonNode description = sniffer["minecraft:client_entity"]!["description"]!;

        // the sniffer material does not exist on the 1.16-era engine
        Assert.Equal("default", description["materials"]!["default"]!.GetValue<string>());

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

        Assert.Equal(12, mcpack.Entries.Count);

        string snifferJson = ReadEntry(mcpack, "entity/sniffer.entity.json");
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        JsonNode description = sniffer["minecraft:client_entity"]!["description"]!;
        Assert.Equal("default", description["materials"]!["default"]!.GetValue<string>());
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
        Assert.Contains("\"default\": \"default\"", baseEntity);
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
    {
        Directory.CreateDirectory(target.FullName);
        foreach (FileInfo file in source.GetFiles())
        {
            file.CopyTo(Path.Combine(target.FullName, file.Name));
        }
        foreach (DirectoryInfo sub in source.GetDirectories())
        {
            if (sub.Name.StartsWith('.'))
            {
                continue;
            }
            CopyDirectory(sub, new DirectoryInfo(Path.Combine(target.FullName, sub.Name)));
        }
    }

    private static int ReadManifestPatch(string pack)
    {
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "manifest.json")))!;
        return manifest["header"]!["version"]![2]!.GetValue<int>();
    }

    /// <summary>A minimal extracted genoa pack with the cow tappable to clone from.</summary>
    private string WriteGenoaPackFixture()
    {
        string pack = Path.Combine(_dir, "genoa-pack");
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "cow", "map"));
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "cow", "sequence"));
        Directory.CreateDirectory(Path.Combine(pack, "entity"));
        Directory.CreateDirectory(Path.Combine(pack, "textures", "entity"));

        File.WriteAllText(Path.Combine(pack, "manifest.json"), """
            {
              "format_version": 2,
              "header": { "name": "genoa", "uuid": "6b5e8d8e-3f6e-4f7f-b5aa-7cd7d7a6f2f5", "version": [2020, 12, 14] }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", "cow_tap_map.ent.json"), """
            {
              "format_version": "1.8.0",
              "minecraft:client_entity": {
                "description": {
                  "identifier": "genoa:cow_tappable_map",
                  "materials": { "default": "genoa_map_actor_alphatest", "outline": "genoa_map_actor_outline" },
                  "textures": { "default": "tappables/cow/cow_tappable" },
                  "geometry": { "default": "geometry.cow_tappable_map" },
                  "animations": { "idle": "animation.cow.tappable.mapIdle" },
                  "animation_controllers": [ { "idle_controller": "controller.animation.tappable.map.idle" } ],
                  "render_controllers": [ "controller.render.tappable" ]
                }
              }
            }
            """);

        foreach (string anim in new[] { "cow_tappable_mapIdle", "cow_tappable_mapSpawn", "cow_tappable_mapDespawn", "cow_tappable_tapped", "cow_tappable_awardTransition" })
        {
            File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", $"{anim}.anim.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "animations": { "animation.cow.tappable.{{anim}}": { "loop": true, "bones": { "head": { "rotation": { "0": [0, 0, 0] } } } } }
                }
                """);
        }

        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "sequence", "cow_tap_seq.ent.json"), """
            {
              "format_version": "1.8.0",
              "minecraft:client_entity": {
                "description": {
                  "identifier": "genoa:cow_tappable_sequence",
                  "materials": { "default": "entity" },
                  "textures": { "default": "tappables/cow/cow_tappable" },
                  "geometry": { "default": "geometry.cow_tappable_sequence" },
                  "animations": { "tap_1": "animation.cow_tappable_tap_1" },
                  "animation_controllers": [ { "tappable": "controller.animation.genoa_tappable_sequence_setup" } ],
                  "render_controllers": [ "controller.render.genoa_tappable_sequence" ]
                }
              }
            }
            """);

        foreach (string anim in new[] { "cow_tap_seq_award", "cow_tap_seq_award_loop", "cow_tap_seq_award_transition", "cow_tap_seq_enter", "cow_tap_seq_idle",
                                           "cow_tap_seq_tap_1", "cow_tap_seq_tap_2", "cow_tap_seq_tap_3", "cow_tap_seq_tap_4", "cow_tap_seq_tap_5",
                                           "cow_tap_seq_tap_6", "cow_tap_seq_tap_7" })
        {
            File.WriteAllText(Path.Combine(pack, "tappables", "cow", "sequence", $"{anim}.anim.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "animations": { "animation.{{anim}}": { "loop": false, "bones": { "head": { "rotation": { "0": [21, 0, 0] } } } } }
                }
                """);
        }

        foreach (string vig in new[] { "cow_tap_seq", "cow_tap_seq_rare", "cow_tap_seq_epic" })
        {
            string suffix = vig == "cow_tap_seq" ? "" : "_" + vig["cow_tap_seq".Length..];
            File.WriteAllText(Path.Combine(pack, "tappables", "cow", "sequence", $"{vig}.vig.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "vignette": {
                    "name": "genoa:cow_tappable_sequence{{suffix}}_vignette",
                    "loop": false,
                    "entities": [ { "name": "cow", "entity_definition": "genoa:cow_tappable_sequence" } ]
                  }
                }
                """);
        }

        File.WriteAllText(Path.Combine(pack, "entity", "tappable_cow.ent.json"), """
            {
              "format_version": "1.8.0",
              "minecraft:client_entity": {
                "description": {
                  "identifier": "genoa:tappable_cow",
                  "materials": { "default": "genoa_map_actor_alphatest", "outline": "genoa_map_actor_outline" },
                  "textures": { "default": "textures/entity/cow_tappable" },
                  "geometry": { "default": "geometry.cow_tappable" },
                  "render_controllers": [ "controller.render.tappable" ]
                }
              }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "cow_tappable.png"), "cow-png");
        File.WriteAllText(Path.Combine(pack, "textures", "entity", "cow_tappable.png"), "cow-png");

        File.WriteAllText(Path.Combine(pack, "tappables", "tappable_metadata.json"), """
            {
              "tags": {
                // Default tappable - used if a tag cannot be found below
                "Default": [ "genoa:dummy_tappable_map" ],
                "Cow": [ "genoa:cow_tappable_map" ]
              },
              "vignettes": {
                // Default vignette - used if a vignette cannot be found below
                "genoa:cow_tappable_map": [
                  "genoa:cow_tappable_sequence_vignette",
                  "genoa:cow_tappable_sequence_rare_vignette",
                  "genoa:cow_tappable_sequence_epic_vignette"
                ]
              }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "contents.json"), "{ \"content\": [] }");
        File.WriteAllText(Path.Combine(pack, "textures", "textures_list.json"), "[]");
        return pack;
    }

    private const string CowItemId = "214103ec-f98b-4d7a-3dea-a69b696cefc2";
    private const string WheatSeedsItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098";

    private static string ReadEntry(ZipArchive archive, string entryName)
    {
        using var reader = new StreamReader(archive.GetEntry(entryName)!.Open());
        return reader.ReadToEnd();
    }

    /// <summary>A minimal bedrock-samples resource_pack folder for both mobs.</summary>
    private string WriteSamplesFixture()
    {
        string root = Path.Combine(_dir, "resource_pack");
        Directory.CreateDirectory(root);

        foreach (string mob in new[] { "sniffer", "camel" })
        {
            Directory.CreateDirectory(Path.Combine(root, "entity"));
            Directory.CreateDirectory(Path.Combine(root, "models", "entity"));
            Directory.CreateDirectory(Path.Combine(root, "textures", "entity", mob));
            Directory.CreateDirectory(Path.Combine(root, "animations"));
            Directory.CreateDirectory(Path.Combine(root, "animation_controllers"));
            Directory.CreateDirectory(Path.Combine(root, "render_controllers"));

            string scripts = mob == "camel"
                ? """
                    "scripts": {
                      "pre_animation": [
                        "variable.dash_cooldown = (!(variable.last_dash_cooldown ?? true) && query.has_dash_cooldown) ? 2.75 : (variable.dash_cooldown ?? 0);",
                        "variable.moving = query.modified_move_speed > 0.05;"
                      ]
                    }
                  """
                : """
                    "scripts": {
                      "pre_animation": [
                        "variable.moving = math.min(1.0, query.modified_move_speed * 10);"
                      ]
                    }
                  """;

            File.WriteAllText(Path.Combine(root, "entity", $"{mob}.entity.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "minecraft:client_entity": {
                    "description": {
                      "identifier": "minecraft:{{mob}}",
                      "materials": { "default": "{{mob}}" },
                      "textures": { "default": "textures/entity/{{mob}}/{{mob}}" },
                      {{scripts}},
                      "geometry": { "default": "geometry.{{mob}}" },
                      "animations": { "walk": "animation.{{mob}}.walk" },
                      "animation_controllers": [ { "general": "controller.animation.{{mob}}.general" } ],
                      "render_controllers": [ "controller.render.{{mob}}" ],
                      "sound_effects": { "dig": "mob.{{mob}}.dig" },
                      "particle_effects": { "digging": "mob.{{mob}}.digging" },
                      "spawn_egg": { "base_color": "#871E09", "overlay_color": "#25AB70" }
                    }
                  }
                }
                """);

            File.WriteAllText(Path.Combine(root, "models", "entity", $"{mob}.geo.json"), $$"""
                {
                  "format_version": "1.12.0",
                  "minecraft:geometry": [
                    {
                      "description": { "identifier": "geometry.{{mob}}", "texture_width": 64, "texture_height": 64 }
                    }
                  ]
                }
                """);

            File.WriteAllText(Path.Combine(root, "textures", "entity", mob, $"{mob}.png"), "png-bytes");
            File.WriteAllText(Path.Combine(root, "animations", $"{mob}.animation.json"), "{}");
            File.WriteAllText(Path.Combine(root, "animation_controllers", $"{mob}.animation_controllers.json"), "{}");
            File.WriteAllText(Path.Combine(root, "render_controllers", $"{mob}.render_controllers.json"), "{}");
        }

        return root;
    }
}
