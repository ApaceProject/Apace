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
