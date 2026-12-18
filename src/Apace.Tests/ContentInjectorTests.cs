// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;
using Apace.StaticData;

namespace Apace.Tests;

/// <summary>
/// Fixture tests for the definition-driven content injector: the mob
/// tappable sets (one "auto" animations mob, one "verbatim"), the item
/// files with deterministic catalog UUIDs, the tappables pool entries, the
/// catalog merge, the sniffer/camel + wave-one default-definition fallback,
/// and an env-gated smoke test against the real community genoa pack and
/// bedrock-samples.
/// </summary>
public sealed class ContentInjectorTests : IDisposable
{
    private const string WheatSeedsItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098";
    private const string BoneMealItemId = "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9";
    private const string CactusItemId = "5b81110c-1152-d4d4-a7c6-849fe93795d8";

    // UUID v5 of the fixed item namespace + the id string (computed once,
    // pinned here so the derivation cannot silently change)
    private const string TorchflowerSeedsItemUuid = "d63d43d4-494f-5cd4-b442-e5e28d2b53cd";
    private const string SnifferEggItemUuid = "7ad6ca7e-67e3-59d9-b994-5920065e1209";

    private readonly string _dir;

    public ContentInjectorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-contentinjector-{Guid.NewGuid():N}");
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

    private static ContentDefinition TestDefinition() => new()
    {
        Mobs =
        [
            new MobDefinition
            {
                Id = "sniffer",
                Animations = "auto",
                Tappable = new TappableDefinition
                {
                    DropSets =
                    [
                        new TappableDropSet { Items = [WheatSeedsItemId], Chance = 140 },
                        new TappableDropSet { Items = [WheatSeedsItemId, BoneMealItemId], Chance = 60 },
                    ],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { WheatSeedsItemId, new TappableItemCount(1, 3) },
                        { BoneMealItemId, new TappableItemCount(1, 2) },
                    },
                },
            },
            new MobDefinition
            {
                Id = "camel",
                Animations = "verbatim",
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = [CactusItemId], Chance = 150 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { CactusItemId, new TappableItemCount(1, 3) },
                    },
                },
            },
            // no tappable: still a plain entity, never in the spawn pool
            new MobDefinition { Id = "goat" },
            // the wave-two shapes: the variant frog ("auto" - its render
            // controller pins the temperate skin), the variant axolotl
            // ("verbatim"), and the controller-less strider ("auto", its
            // scripts.animate kept)
            new MobDefinition
            {
                Id = "frog",
                Animations = "auto",
                Tappable = new TappableDefinition
                {
                    DropSets =
                    [
                        new TappableDropSet { Items = [WheatSeedsItemId], Chance = 140 },
                        new TappableDropSet { Items = [WheatSeedsItemId, BoneMealItemId], Chance = 60 },
                    ],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { WheatSeedsItemId, new TappableItemCount(1, 3) },
                        { BoneMealItemId, new TappableItemCount(1, 2) },
                    },
                },
            },
            new MobDefinition
            {
                Id = "axolotl",
                Animations = "verbatim",
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = [CactusItemId], Chance = 150 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { CactusItemId, new TappableItemCount(1, 3) },
                    },
                },
            },
            new MobDefinition
            {
                Id = "strider",
                Animations = "auto",
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = [CactusItemId], Chance = 90 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { CactusItemId, new TappableItemCount(1, 2) },
                    },
                },
            },
        ],
        Items =
        [
            new ItemDefinition { Id = "torchflower_seeds", Category = "Nature", Rarity = "COMMON" },
            new ItemDefinition { Id = "sniffer_egg", Category = "Equipment", Rarity = "EPIC" },
        ],
    };

    /// <summary>
    /// The definition-driven injection produces the complete tappable sets
    /// for both mobs - cow clones with the id renamed, the four renamed
    /// geometry copies, the adapted plain entity - with "auto" animations
    /// taking the rewritten controllers and pre_animation lines, and
    /// "verbatim" keeping the samples' files unchanged.
    /// </summary>
    [Fact]
    public void DefinitionDrivenInjectionProducesTappableSetsForAutoAndVerbatimMobs()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        int originalVersion = ContentPackFixtures.ReadManifestPatch(pack);

        ContentInjector.Inject(TestDefinition(), pack, samples);

        // the map actor: cloned from the cow, fully renamed, real geometry
        string mapEntity = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json"));
        Assert.Contains("genoa:sniffer_tappable_map", mapEntity);
        Assert.Contains("geometry.sniffer_tappable_map", mapEntity);
        Assert.DoesNotContain("cow", mapEntity);

        string mapGeo = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.geo.json"));
        Assert.Contains("geometry.sniffer_tappable_map", mapGeo);
        Assert.Contains("minecraft:geometry", mapGeo);

        // the map idle is the mob's own animation, not the cow clone: the
        // sniffer's samples entity maps no "idle" short name, so its
        // signature sniffing becomes the map idle - the nose bone matches
        // the real geometry by construction - under the name the map actor
        // references, with the loop forced on
        string mapIdle = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tappable_mapIdle.anim.json"));
        JsonNode idle = JsonNode.Parse(mapIdle)!["animations"]!["animation.sniffer.tappable.mapIdle"]!;
        Assert.True(idle["loop"]!.GetValue<bool>());
        Assert.Contains("\"nose\"", mapIdle);
        Assert.DoesNotContain("leg0", mapIdle);
        Assert.DoesNotContain("\"body\"", mapIdle);

        // the map FX animations retarget onto the mob's own skeleton: the
        // cow's whole-model bones (world/root/body - the tappable cow hangs
        // every limb under body) collapse onto the sniffer's root bone
        // ("bone"), the head maps onto the sniffer's head, and the cow-only
        // legs drop out - no cow curve can land on a half-model bone and
        // tear the mob apart anymore
        string mapSpawn = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tappable_mapSpawn.anim.json"));
        JsonObject spawnBones = JsonNode.Parse(mapSpawn)!["animations"]!.AsObject()
            .First().Value!["bones"]!.AsObject();
        Assert.Equal(["bone", "head"], spawnBones.Select(bone => bone.Key).OrderBy(name => name).ToArray());
        Assert.Equal(
            [0.0, 55.8, 0.0],
            spawnBones["bone"]!["position"]!["0.2"]!.AsArray().Select(value => value!.GetValue<double>()).ToArray());

        // the camel's whole-model FX land on its own "root" bone instead of
        // tearing the torso away from the standing legs, and the sequence
        // award holds the whole camel at the cow's collect turn instead of
        // swinging the sniffer's neck around its standing legs
        string camelAwardLoop = File.ReadAllText(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_award_loop.anim.json"));
        JsonObject awardBones = JsonNode.Parse(camelAwardLoop)!["animations"]!.AsObject()
            .First().Value!["bones"]!.AsObject();
        Assert.Equal(["head", "root"], awardBones.Select(bone => bone.Key).OrderBy(name => name).ToArray());
        Assert.Equal(
            [0.0, -45.0, 0.0],
            awardBones["root"]!["rotation"]!["0"]!.AsArray().Select(value => value!.GetValue<double>()).ToArray());

        // the tap sequence entity renders the real mob texture alpha-tested:
        // the cow clone's opaque "entity" material painted the transparent
        // texels (black RGB underneath) black - the black camel when tapped
        string sequenceEntity = File.ReadAllText(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq.ent.json"));
        Assert.Equal(
            "entity_alphatest",
            JsonNode.Parse(sequenceEntity)!["minecraft:client_entity"]!["description"]!["materials"]!["default"]!.GetValue<string>());

        // the goat's skeleton has no single root (its legs and body are all
        // parentless in the samples geometry): the tappable geometry copies
        // gain the synthetic root every top-level bone re-parents under,
        // while the plain entity copy stays exactly the samples' geometry,
        // and the goat's map idle falls back to its own idle-named animation
        string goatMapGeo = File.ReadAllText(Path.Combine(pack, "tappables", "goat", "map", "goat_tap_map.geo.json"));
        Assert.Contains("\"tappable_root\"", goatMapGeo);
        Assert.Contains("\"parent\": \"tappable_root\"", goatMapGeo);
        Assert.DoesNotContain("tappable_root", File.ReadAllText(Path.Combine(pack, "models", "entity", "goat.geo.json")));
        Assert.Contains(
            "\"animation.goat.tappable.mapIdle\"",
            File.ReadAllText(Path.Combine(pack, "tappables", "goat", "map", "goat_tappable_mapIdle.anim.json")));

        // the four renamed geometry copies, the sequence files, the AR entity
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "sniffer.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "sequence", "sniffer_tap.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "sniffer_tappable.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_tap_7.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_rare.vig.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "tappable_sniffer.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "goat", "map", "goat_tap_map.ent.json")));

        // the textures land for both mobs
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "sniffer", "sniffer.png")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "camel_tappable.png")));
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "camel_tappable.png")));

        // "auto" (sniffer): the rewritten controllers replace the samples'
        // verbatim ones, and the entity takes the idle-cycle pre_animation
        Assert.Equal(
            AnimationControllerRewriter.Rewrite(
                File.ReadAllText(Path.Combine(samples, "animation_controllers", "sniffer.animation_controllers.json")), "sniffer"),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "sniffer.animation_controllers.json")));

        string snifferEntityJson = File.ReadAllText(Path.Combine(pack, "entity", "sniffer.entity.json"));
        JsonNode snifferDescription = JsonNode.Parse(snifferEntityJson)!["minecraft:client_entity"]!["description"]!;
        Assert.Contains("\"default\": \"entity_alphatest\"", snifferEntityJson);
        Assert.DoesNotContain("sound_effects", snifferEntityJson);
        Assert.Equal(
            AnimationControllerRewriter.PreAnimationFor("sniffer").Replace("\r", "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            snifferDescription["scripts"]!["pre_animation"]!.AsArray().Select(line => line!.GetValue<string>()).ToArray());

        // "verbatim" (camel): byte-identical controllers and the single
        // variable.moving pre_animation line, exactly like the first wave
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animation_controllers", "camel.animation_controllers.json")),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "camel.animation_controllers.json")));
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animations", "sniffer.animation.json")),
            File.ReadAllText(Path.Combine(pack, "animations", "sniffer.animation.json")));

        string camelEntityJson = File.ReadAllText(Path.Combine(pack, "entity", "camel.entity.json"));
        JsonNode camelDescription = JsonNode.Parse(camelEntityJson)!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            "variable.moving = query.modified_move_speed > 0.0;",
            camelDescription["scripts"]!["pre_animation"]![0]!.GetValue<string>());

        // the metadata: tags + vignettes for all three mobs, comments stripped
        string metadata = File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json"));
        Assert.DoesNotContain("//", metadata);
        Assert.Contains("\"genoa:sniffer_tappable_map\"", metadata);
        Assert.Contains("\"genoa:camel_tappable_map\"", metadata);
        Assert.Contains("\"Sniffer\"", metadata);
        Assert.Contains("genoa:sniffer_tappable_sequence_vignette", metadata);

        // the manifest version moved so clients redownload, and the indexes
        // cover the new files
        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(pack));
        Assert.Contains("tappables/sniffer/map/sniffer_tap_map.ent.json", File.ReadAllText(Path.Combine(pack, "contents.json")));
        Assert.Contains("textures/entity/sniffer_tappable", File.ReadAllText(Path.Combine(pack, "textures", "textures_list.json")));

        // re-running the injection stays idempotent (overwrite, no
        // duplicated entries) and bumps the version again
        ContentInjector.Inject(TestDefinition(), pack, samples);
        Assert.Equal(originalVersion + 2, ContentPackFixtures.ReadManifestPatch(pack));
        JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json")));
        JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json")));
    }

    /// <summary>
    /// The wave-two mob shapes: the variant mobs (the frog's three skins,
    /// the axolotl's five, the strider's four) render one fixed skin - the
    /// render controller's dynamic expressions pin to Texture.default, its
    /// texture arrays drop away, the entity definition's texture map
    /// collapses to the single skin the pack carries (the frog's temperate,
    /// the axolotl's lucy - the render controller array's first entry, not
    /// the first declared texture - and the strider's own default key) -
    /// and the controller-less strider keeps its entity definition's own
    /// scripts: the pre_animation lines the old client can compute in front
    /// of the pseudo-brain lines, and the animate list filtered to the
    /// strider's own animation file. The tappable clones keep the plain
    /// genoa tappable render controller, so they need no variant handling
    /// at all.
    /// </summary>
    [Fact]
    public void VariantMobsRenderOneFixedSkinAndControllerlessMobsKeepTheirScripts()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(TestDefinition(), pack, samples);

        // the frog: the render controller no longer selects through
        // query.variant, the arrays are gone, and the part_visibility
        // block survives untouched
        string frogRc = File.ReadAllText(Path.Combine(pack, "render_controllers", "frog.render_controllers.json"));
        JsonNode frogController = JsonNode.Parse(frogRc)!["render_controllers"]!["controller.render.frog"]!;
        Assert.Equal("Texture.default", frogController["textures"]![0]!.GetValue<string>());
        Assert.Null(frogController["arrays"]);
        Assert.NotNull(frogController["part_visibility"]);
        Assert.DoesNotContain("query.variant", frogRc);
        Assert.DoesNotContain("Array.", frogRc);

        // the entity's texture map collapsed to the temperate skin, and the
        // pack carries exactly that texture (plus the tappable copies)
        JsonNode frogDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "frog.entity.json")))!["minecraft:client_entity"]!["description"]!;
        JsonObject frogTextures = frogDescription["textures"]!.AsObject();
        Assert.Equal(["default"], frogTextures.Select(pair => pair.Key));
        Assert.Equal("textures/entity/frog/temperate_frog", frogTextures["default"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "frog", "temperate_frog.png")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "frog", "frog_tappable.png")));

        // the axolotl: same pinning, and the fixed skin is lucy - the
        // render controller array's first entry, not the first declared
        // texture of the definition
        string axolotlRc = File.ReadAllText(Path.Combine(pack, "render_controllers", "axolotl.render_controllers.json"));
        JsonNode axolotlController = JsonNode.Parse(axolotlRc)!["render_controllers"]!["controller.render.axolotl"]!;
        Assert.Equal("Texture.default", axolotlController["textures"]![0]!.GetValue<string>());
        Assert.Null(axolotlController["arrays"]);
        Assert.NotNull(axolotlController["materials"]); // the limbs material survives

        JsonNode axolotlDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "axolotl.entity.json")))!["minecraft:client_entity"]!["description"]!;
        JsonObject axolotlTextures = axolotlDescription["textures"]!.AsObject();
        Assert.Equal(["default"], axolotlTextures.Select(pair => pair.Key));
        Assert.Equal("textures/entity/axolotl/axolotl_lucy", axolotlTextures["default"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "axolotl", "axolotl_lucy.png")));

        // the strider: its four-skin map collapses to the default key, and
        // the shaking/saddled conditional pins the same way
        string striderRc = File.ReadAllText(Path.Combine(pack, "render_controllers", "strider.render_controllers.json"));
        JsonNode striderController = JsonNode.Parse(striderRc)!["render_controllers"]!["controller.render.strider"]!;
        Assert.Equal("Texture.default", striderController["textures"]![0]!.GetValue<string>());
        Assert.Null(striderController["arrays"]);
        Assert.DoesNotContain("query.is_shaking", striderRc);

        JsonNode striderDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "strider.entity.json")))!["minecraft:client_entity"]!["description"]!;
        JsonObject striderTextures = striderDescription["textures"]!.AsObject();
        Assert.Equal(["default"], striderTextures.Select(pair => pair.Key));
        Assert.Equal("textures/entity/strider/strider", striderTextures["default"]!.GetValue<string>());

        // the controller-less strider keeps its own scripts: the bristle
        // and walk pre_animation lines the old client can compute survive
        // in front of the pseudo-brain lines, and the animate list survives
        // filtered to the strider's own animation file
        JsonObject striderScripts = striderDescription["scripts"]!.AsObject();
        string[] preAnimation = striderScripts["pre_animation"]!.AsArray()
            .Select(line => line!.GetValue<string>()).ToArray();
        Assert.Equal("variable.animation_speed = Math.min(query.modified_move_speed, 0.25);", preAnimation[0]);
        Assert.Contains("variable.bristle_flow=Math.cos(query.modified_distance_moved * variable.speed + 180) * variable.animation_speed;", preAnimation);
        Assert.Contains("variable.strider_idle_at", string.Join('\n', preAnimation));
        Assert.Equal(
            ["look_at_target", "walk", "bristle_flow"],
            striderScripts["animate"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToArray());

        // no animation controllers file at all - the pack carries none for
        // the strider, and its tappable skeleton gains the synthetic root
        // (its body and legs are all parentless in the samples geometry)
        Assert.False(File.Exists(Path.Combine(pack, "animation_controllers", "strider.animation_controllers.json")));
        string striderMapGeo = File.ReadAllText(Path.Combine(pack, "tappables", "strider", "map", "strider_tap_map.geo.json"));
        Assert.Contains("\"tappable_root\"", striderMapGeo);

        // the frog's tappable set still lands: its map idle is the frog's
        // own first animation - the croak, its signature - and the tappable
        // renders through the plain genoa tappable controller, no variant
        // handling involved
        string frogMapIdle = File.ReadAllText(Path.Combine(pack, "tappables", "frog", "map", "frog_tappable_mapIdle.anim.json"));
        Assert.Contains("animation.frog.tappable.mapIdle", frogMapIdle);
        Assert.Contains("croaking_body", frogMapIdle);
        string frogMapEntity = File.ReadAllText(Path.Combine(pack, "tappables", "frog", "map", "frog_tap_map.ent.json"));
        Assert.Contains("controller.render.tappable", frogMapEntity);
        Assert.Contains("tappables/frog/frog_tappable", frogMapEntity);
    }

    /// <summary>
    /// The variant render controller rewrite on its own: the two dynamic
    /// selection shapes the wave-two mobs ship - the frog/axolotl
    /// <c>Array.skins[query.variant]</c> indexing and the strider's
    /// <c>query.is_shaking ? Array.suffocated[query.is_saddled] :
    /// Array.base[query.is_saddled]</c> conditional - pin to
    /// <c>Texture.default</c> with the drained texture arrays dropped, while
    /// everything that is not a texture expression (part_visibility, the
    /// limbs materials) survives. A statically-selecting controller (every
    /// wave-one mob's) comes back as the same string instance, so the caller
    /// keeps the plain file copy for it.
    /// </summary>
    [Fact]
    public void FixVariantRenderControllerSkinsPinsDynamicTextureExpressionsOnly()
    {
        const string variant = """
            {
              "format_version": "1.8.0",
              "render_controllers": {
                "controller.render.frog": {
                  "arrays": { "textures": { "Array.skins": [ "Texture.temperate", "Texture.cold" ] } },
                  "geometry": "Geometry.default",
                  "part_visibility": [ { "croaking_body": "!query.is_eating_mob" } ],
                  "materials": [ { "*": "Material.default" } ],
                  "textures": [ "Array.skins[query.variant]" ]
                }
              }
            }
            """;
        string pinned = ContentInjector.FixVariantRenderControllerSkins(variant);
        JsonNode controller = JsonNode.Parse(pinned)!["render_controllers"]!["controller.render.frog"]!;
        Assert.Equal("Texture.default", controller["textures"]![0]!.GetValue<string>());
        Assert.Null(controller["arrays"]);
        Assert.NotNull(controller["part_visibility"]);
        Assert.DoesNotContain("query.variant", pinned);
        Assert.DoesNotContain("Array.", pinned);

        const string strider = """
            {
              "format_version": "1.8.0",
              "render_controllers": {
                "controller.render.strider": {
                  "arrays": {
                    "textures": {
                      "Array.base": [ "Texture.default", "Texture.saddled" ],
                      "Array.suffocated": [ "Texture.suffocated", "Texture.suffocated_saddled" ]
                    }
                  },
                  "geometry": "Geometry.default",
                  "materials": [ { "*": "Material.default" } ],
                  "textures": [ "query.is_shaking ? Array.suffocated[query.is_saddled] : Array.base[query.is_saddled]" ]
                }
              }
            }
            """;
        pinned = ContentInjector.FixVariantRenderControllerSkins(strider);
        JsonNode striderController = JsonNode.Parse(pinned)!["render_controllers"]!["controller.render.strider"]!;
        Assert.Equal("Texture.default", striderController["textures"]![0]!.GetValue<string>());
        Assert.Null(striderController["arrays"]);
        Assert.DoesNotContain("query.is_shaking", pinned);

        // a static selector is untouched - the same string instance, so the
        // injection takes the plain file-copy branch for it
        const string @static = """
            {
              "format_version": "1.8.0",
              "render_controllers": {
                "controller.render.goat": {
                  "geometry": "Geometry.default",
                  "materials": [ { "*": "Material.default" } ],
                  "textures": [ "Texture.default" ]
                }
              }
            }
            """;
        Assert.True(ReferenceEquals(@static, ContentInjector.FixVariantRenderControllerSkins(@static)));
    }

    /// <summary>
    /// A variant mob on "verbatim" animations keeps its samples'
    /// animation controllers byte-identical - the variant pinning only
    /// touches the render controller, never the animation machinery - while
    /// the variant mob on "auto" (the frog) gets the rewritten pseudo-brain
    /// at its own path, with the entity pre_animation carrying the wave-two
    /// croak timer line the behavior vocabulary prescribes.
    /// </summary>
    [Fact]
    public void VerbatimVariantMobsKeepTheirSamplesAnimationControllers()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(TestDefinition(), pack, samples);

        // the axolotl: "verbatim" - the samples' controllers file, byte for
        // byte, even though the mob is a five-skin variant
        string axolotlSamples = File.ReadAllText(Path.Combine(samples, "animation_controllers", "axolotl.animation_controllers.json"));
        string axolotlPack = File.ReadAllText(Path.Combine(pack, "animation_controllers", "axolotl.animation_controllers.json"));
        Assert.Equal(axolotlSamples, axolotlPack);

        // and its entity definition takes the plain walk-blending line, not
        // the pseudo-brain timer vocabulary - verbatim mobs get no croak
        // timers, no idle cycles
        JsonNode axolotlDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "axolotl.entity.json")))!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            ["variable.moving = query.modified_move_speed > 0.0;"],
            axolotlDescription["scripts"]!["pre_animation"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.DoesNotContain(
            "variable.axolotl_",
            axolotlDescription["scripts"]!.ToJsonString());

        // the frog: "auto" - its controllers land rewritten (re-serialized
        // at least) at the frog's own path, with every controller id kept
        string frogSamples = File.ReadAllText(Path.Combine(samples, "animation_controllers", "frog.animation_controllers.json"));
        string frogPack = File.ReadAllText(Path.Combine(pack, "animation_controllers", "frog.animation_controllers.json"));
        Assert.NotEqual(frogSamples, frogPack);
        Assert.True(JsonNode.Parse(frogPack)!["animation_controllers"]!.AsObject().ContainsKey("controller.animation.frog.general"));

        // and the entity pre_animation carries the full pseudo-brain
        // vocabulary, the wave-two croak timer included
        JsonNode frogDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "frog.entity.json")))!["minecraft:client_entity"]!["description"]!;
        string frogPreAnimation = string.Join(
            '\n',
            frogDescription["scripts"]!["pre_animation"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Contains("variable.frog_croak_at", frogPreAnimation);
        Assert.Contains(
            "controller.animation.frog.general",
            frogDescription["animation_controllers"]!.AsArray().ToString());
    }

    /// <summary>
    /// A flying mob's map actor hovers: the map idle becomes the mob's own
    /// flight animation (the entity definition's "fly" mapping beats the
    /// grounded idle) with the root bone lifted to the fly height and
    /// bobbing a full sine cycle through the loop - the map figure hangs
    /// in the air instead of standing on the ground. A grounded mob's
    /// idle stays untouched by the hover.
    /// </summary>
    [Fact]
    public void FlyingMobsHoverOnTheMap()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(new ContentDefinition
        {
            Mobs =
            [
                new MobDefinition
                {
                    Id = "allay",
                    Animations = "auto",
                    Fly = 2,
                    Tappable = new TappableDefinition
                    {
                        DropSets = [new TappableDropSet { Items = [CactusItemId], Chance = 100 }],
                        ItemCounts = new Dictionary<string, TappableItemCount>
                        {
                            { CactusItemId, new TappableItemCount(1, 2) },
                        },
                    },
                },
                new MobDefinition
                {
                    Id = "sniffer",
                    Animations = "auto",
                    Tappable = new TappableDefinition
                    {
                        DropSets = [new TappableDropSet { Items = [WheatSeedsItemId], Chance = 140 }],
                        ItemCounts = new Dictionary<string, TappableItemCount>
                        {
                            { WheatSeedsItemId, new TappableItemCount(1, 3) },
                        },
                    },
                },
            ],
        }, pack, samples);

        string idleJson = File.ReadAllText(Path.Combine(pack, "tappables", "allay", "map", "allay_tappable_mapIdle.anim.json"));
        JsonNode idle = JsonNode.Parse(idleJson)!["animations"]!["animation.allay.tappable.mapIdle"]!;

        // the flight animation, not the grounded idle: the fly's pitched
        // body and flapping arms, with no idle-only keyframe shape
        Assert.Equal(45f, idle["bones"]!["body"]!["rotation"]!["0"]![0]!.GetValue<float>());
        Assert.NotNull(idle["bones"]!["right_arm"]!["rotation"]);

        // the hover: the root bone bobs around the fly height, nine
        // keyframes of a full sine cycle, all within the bob band - in
        // PIXELS (bedrock position channels are 1/16 block: 2 blocks of
        // height = 32 pixels, the bob band ±0.35 blocks = ±5.6 pixels)
        JsonNode position = idle["bones"]!["root"]!["position"]!;
        Assert.Equal(9, position!.AsObject().Count);
        Assert.All(
            position.AsObject().Select(keyframe => keyframe.Value![1]!.GetValue<float>()),
            y => Assert.InRange(y, (2f - 0.35f) * 16f, (2f + 0.35f) * 16f));

        // the loop starts and ends at the height itself
        Assert.Equal(2f * 16f, position["0"]![1]!.GetValue<float>());
        Assert.Equal(2f * 16f, position["2"]![1]!.GetValue<float>());

        // looped, and stretched to at least the two-second bob cycle
        Assert.True(idle["loop"]!.GetValue<bool>());
        Assert.True(idle["animation_length"]!.GetValue<float>() >= 2f);

        // a grounded mob's idle is untouched by the hover: the sniffer's
        // root bone carries no position at all
        string snifferJson = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tappable_mapIdle.anim.json"));
        JsonNode snifferIdle = JsonNode.Parse(snifferJson)!["animations"]!["animation.sniffer.tappable.mapIdle"]!;
        Assert.Null(snifferIdle["bones"]?["bone"]?["position"]);
    }

    /// <summary>
    /// A controller-less mob that maps no idle shows its legs as the map
    /// idle: the strider's file has no idle at all, and its old idle - the
    /// look_at target tilt, a single body bone - read as the mob standing
    /// dead on the map ("the strider walks slowly" was the field report;
    /// it never moved a leg). The walk takes over, and the length the
    /// samples omit (the fixture's walk carries no time keys either) falls
    /// back to the two-second floor so the loop actually cycles.
    /// </summary>
    [Fact]
    public void ControllerlessMobsWalkAsTheirIdle()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        ContentInjector.Inject(TestDefinition(), pack, samples);

        string mapIdle = File.ReadAllText(Path.Combine(pack, "tappables", "strider", "map", "strider_tappable_mapIdle.anim.json"));
        JsonNode idle = JsonNode.Parse(mapIdle)!["animations"]!["animation.strider.tappable.mapIdle"]!;

        // the walk's leg - not the look_at tilt's single body bone
        Assert.NotNull(idle["bones"]!["left_leg"]!["rotation"]);
        Assert.Null(idle["bones"]?["body"]);

        // looped with the derived length (no time keys in the fixture's
        // walk - the two-second floor)
        Assert.True(idle["loop"]!.GetValue<bool>());
        Assert.Equal(2f, idle["animation_length"]!.GetValue<float>());
    }

    /// <summary>
    /// The definition's items land in the pack (icon, atlas entry, client
    /// journal entry) and in catalog/items_content.json with deterministic
    /// UUID v5 ids that stay identical across runs.
    /// </summary>
    [Fact]
    public void DefinitionItemsLandInThePackWithDeterministicCatalogIds()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        var definition = new ContentDefinition
        {
            Items = TestDefinition().Items,
        };

        ContentInjector.Inject(definition, pack, samples);

        string icon = File.ReadAllText(Path.Combine(pack, "textures", "items", "torchflower_seeds.png"));
        Assert.Equal("torchflower-seeds-png", icon);

        string atlasJson = File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json"));
        Assert.DoesNotContain("//", atlasJson);
        JsonNode atlas = JsonNode.Parse(atlasJson)!;
        Assert.Equal("textures/items/torchflower_seeds", atlas["texture_data"]!["torchflower_seeds"]!["textures"]!.GetValue<string>());
        Assert.Equal("textures/items/apple", atlas["texture_data"]!["apple"]!["textures"]!.GetValue<string>());

        string itemsJson = File.ReadAllText(Path.Combine(pack, "items_client.json"));
        Assert.DoesNotContain("//", itemsJson);
        JsonNode item = JsonNode.Parse(itemsJson)!["items"]!["torchflower_seeds"]!;
        Assert.Equal("torchflower_seeds", item["icon"]!.GetValue<string>());
        Assert.Equal("Nature", item["category"]!.GetValue<string>());
        Assert.Null(item["use_animation"]);
        Assert.Equal("miscellaneous", item["render_offsets"]!.GetValue<string>());

        string catalogDir = Path.Combine(_dir, "catalog");
        ContentInjector.WriteCatalogItems(definition, catalogDir);
        string records = File.ReadAllText(Path.Combine(catalogDir, "items_content.json"));

        JsonNode torchflower = JsonNode.Parse(records)![0]!;
        Assert.Equal(TorchflowerSeedsItemUuid, torchflower["id"]!.GetValue<string>());
        Assert.Equal(TorchflowerSeedsItemUuid, ContentInjector.ItemUuid("torchflower_seeds"));
        // the bare-name contract: no shipped items.json name carries the
        // minecraft: prefix, and the client resolves an item's icon and its
        // journal rendering by the bare name - a prefixed record is a name
        // the client cannot resolve (the journal screen never loads)
        Assert.Equal("torchflower_seeds", torchflower["name"]!.GetValue<string>());
        Assert.Equal(0, torchflower["aux"]!.GetValue<int>());
        Assert.True(torchflower["stackable"]!.GetValue<bool>());
        Assert.Equal("ITEM", torchflower["type"]!.GetValue<string>());
        Assert.Equal("ITEMS", torchflower["category"]!.GetValue<string>());
        Assert.Equal("COMMON", torchflower["rarity"]!.GetValue<string>());

        // every written record - item and MOB alike - stays bare
        Assert.DoesNotContain("minecraft:", records);

        JsonNode snifferEgg = JsonNode.Parse(records)![1]!;
        Assert.Equal(SnifferEggItemUuid, snifferEgg["id"]!.GetValue<string>());
        Assert.Equal("EPIC", snifferEgg["rarity"]!.GetValue<string>());

        // UUID v5 shape: lowercase with dashes, version 5, RFC 4122 variant
        Assert.True(Regex.IsMatch(
            torchflower["id"]!.GetValue<string>(),
            "^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"));

        // the optional sub-records stay absent and experience stays populated
        Assert.Null(torchflower["journalEntry"]);
        Assert.Null(torchflower["blockInfo"]);
        Assert.Equal(0, torchflower["experience"]!["tappable"]!.GetValue<int>());

        // stable across runs - a fresh directory produces identical bytes
        string catalogDir2 = Path.Combine(_dir, "catalog-again");
        ContentInjector.WriteCatalogItems(definition, catalogDir2);
        Assert.Equal(records, File.ReadAllText(Path.Combine(catalogDir2, "items_content.json")));
    }

    /// <summary>
    /// An ADVENTURE_SCROLL item (the nether crystal) writes the vanilla
    /// crystal record shape: the bare crystal name (no minecraft: prefix),
    /// the CONSUME use type and a stackable scroll - the client's
    /// Adventures tab lists and uses crystals exactly through those fields,
    /// and the scrolls endpoint rejects anything not typed ADVENTURE_SCROLL.
    /// </summary>
    [Fact]
    public void AnAdventureScrollItemWritesTheVanillaCrystalShape()
    {
        var definition = new ContentDefinition
        {
            Items =
            [
                new ItemDefinition { Id = "adventure_crystal_nether", Name = "adventure_crystal_nether", Type = "ADVENTURE_SCROLL", Category = "Items", Rarity = "LEGENDARY" },
            ],
        };

        string catalogDir = Path.Combine(_dir, "crystal-catalog");
        ContentInjector.WriteCatalogItems(definition, catalogDir);

        JsonNode crystal = JsonNode.Parse(File.ReadAllText(Path.Combine(catalogDir, "items_content.json")))![0]!;
        Assert.Equal(ContentInjector.ItemUuid("adventure_crystal_nether"), crystal["id"]!.GetValue<string>());
        Assert.Equal("adventure_crystal_nether", crystal["name"]!.GetValue<string>());
        Assert.Equal("ADVENTURE_SCROLL", crystal["type"]!.GetValue<string>());
        Assert.Equal("CONSUME", crystal["useType"]!.GetValue<string>());
        Assert.Equal("NONE", crystal["alternativeUseType"]!.GetValue<string>());
        Assert.True(crystal["stackable"]!.GetValue<bool>());
        Assert.Equal("LEGENDARY", crystal["rarity"]!.GetValue<string>());
        Assert.Equal("ITEMS", crystal["category"]!.GetValue<string>());
    }

    /// <summary>
    /// The catalog merges items_content.json over the game's own items:
    /// custom entries join the catalog, a custom entry wins over a base item
    /// with the same id, and invalid entries fail loudly like items.json.
    /// </summary>
    [Fact]
    public void TheCatalogMergesItemsContentOverTheGameItems()
    {
        string catalogDir = Path.Combine(_dir, "catalog");
        Directory.CreateDirectory(catalogDir);

        File.WriteAllText(Path.Combine(catalogDir, "items.json"), $$$"""
            [
              {"id": "{{{CactusItemId}}}", "name": "cactus", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}},
              {"id": "{{{TorchflowerSeedsItemUuid}}}", "name": "old_base_entry", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}
            ]
            """);
        File.WriteAllText(Path.Combine(catalogDir, "itemEfficiencyCategories.json"), "[]");
        File.WriteAllText(Path.Combine(catalogDir, "itemJournalGroups.json"), "[]");
        File.WriteAllText(Path.Combine(catalogDir, "recipes.json"), """{ "crafting": [], "smelting": [] }""");
        File.WriteAllText(Path.Combine(catalogDir, "nfc.json"), """{ "miniFigs": [] }""");

        ContentInjector.WriteCatalogItems(TestDefinition(), catalogDir);

        var catalog = new Catalog(catalogDir);
        Assert.Equal(3, catalog.ItemsCatalog.Items.Length);
        Assert.Equal("cactus", catalog.ItemsCatalog.GetItem(CactusItemId)!.Name);

        // the custom entry wins over the base item with the same id
        Catalog.ItemsCatalogR.Item custom = catalog.ItemsCatalog.GetItem(TorchflowerSeedsItemUuid)!;
        Assert.Equal("torchflower_seeds", custom.Name);
        Assert.Equal(Catalog.ItemsCatalogR.Item.RarityE.COMMON, custom.Rarity);
        Assert.True(custom.Stackable);
        Assert.Equal(0, custom.Experience.Tappable);

        // invalid entries fail as loudly as items.json does
        File.WriteAllText(Path.Combine(catalogDir, "items_content.json"), """
            [ { "id": "not-a-uuid", "name": "broken", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "MYTHIC" } ]
            """);
        Assert.Throws<StaticDataException>(() => new Catalog(catalogDir));
    }

    /// <summary>
    /// The tappables pool gains a modern/&lt;id&gt;_tappable_map.json entry per
    /// definition mob with a tappable - same format the pool loader reads,
    /// overwritten idempotently - and mobs without a tappable stay out.
    /// </summary>
    [Fact]
    public void TheTappablesPoolGainsTheDefinitionMobs()
    {
        string tappablesDir = Path.Combine(_dir, "tappables");
        Directory.CreateDirectory(tappablesDir);
        File.WriteAllText(Path.Combine(tappablesDir, "cow_tappable_map.json"), $$$"""
            {
              "icon": "genoa:cow_tappable_map",
              "dropSets": [ { "items": [ "{{{CactusItemId}}}"], "chance": 1 } ],
              "itemCounts": { "{{{CactusItemId}}}": { "min": 1, "max": 1 } }
            }
            """);

        ContentDefinition definition = TestDefinition();
        TappableWriter.WriteAll(definition, tappablesDir);

        string snifferFile = Path.Combine(tappablesDir, "modern", "sniffer_tappable_map.json");
        string snifferJson = File.ReadAllText(snifferFile);
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        Assert.Equal("genoa:sniffer_tappable_map", sniffer["icon"]!.GetValue<string>());
        Assert.Equal(WheatSeedsItemId, sniffer["dropSets"]![0]!["items"]![0]!.GetValue<string>());
        Assert.Equal(140, sniffer["dropSets"]![0]!["chance"]!.GetValue<int>());
        Assert.Equal(1, sniffer["itemCounts"]![WheatSeedsItemId]!["min"]!.GetValue<int>());
        Assert.Equal(3, sniffer["itemCounts"]![WheatSeedsItemId]!["max"]!.GetValue<int>());

        Assert.True(File.Exists(Path.Combine(tappablesDir, "modern", "camel_tappable_map.json")));

        // the mob without a tappable stays out of the pool
        Assert.False(File.Exists(Path.Combine(tappablesDir, "modern", "goat_tappable_map.json")));

        // idempotent: writing again produces identical bytes
        TappableWriter.WriteAll(definition, tappablesDir);
        Assert.Equal(snifferJson, File.ReadAllText(snifferFile));

        // the pool loader picks the modern entries up only on opt-in
        var withoutModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: false);
        Assert.Single(withoutModern.Tappables);

        var withModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: true);
        // the cow plus every definition mob with a tappable: the sniffer,
        // the camel and the three wave-two mobs (the goat has none)
        Assert.Equal(6, withModern.Tappables.Length);
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:sniffer_tappable_map");
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:camel_tappable_map");
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:frog_tappable_map");
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:strider_tappable_map");
    }

    /// <summary>
    /// The farm four (cow, pig, chicken, sheep) join the collection economy
    /// WITHOUT content injection: the fallback definition carries their
    /// VanillaCollections, the catalog gains their MOB records (the
    /// deterministic uuid, the bare name, the vanilla health, the bestiary
    /// card in the content mobs' own group), the pack gains their tinted egg
    /// icons, and their SERVED pool configs gain the mob's own egg in every
    /// drop set - "z mobów wypadają moby": the tap of a cow drops the cow
    /// exactly like the camel drops the camel.
    /// </summary>
    [Fact]
    public void TheFarmFourJoinTheCollection()
    {
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));
        Assert.Equal(["cow", "pig", "chicken", "sheep"], fallback.VanillaCollections.Select(vanilla => vanilla.Id));

        // the four are NEVER content mobs - nothing routes them through the
        // asset adaptation (they keep their vanilla tappable actors)
        Assert.DoesNotContain(fallback.Mobs, mob => fallback.VanillaCollections.Any(vanilla => vanilla.Id == mob.Id));

        // the MOB catalog records: the deterministic uuid, the bare-name
        // contract, the vanilla health and the COMMON rarity of the everyday
        // animals, the bestiary card in the mob's own vanilla group (the
        // 2019 client resolves the group against the vanilla universe)
        string catalogDir = Path.Combine(_dir, "catalog");
        ContentInjector.WriteCatalogItems(fallback, catalogDir);
        JsonArray records = JsonNode.Parse(File.ReadAllText(Path.Combine(catalogDir, "items_content.json")))!.AsArray();

        foreach (string id in new[] { "cow", "pig", "chicken", "sheep" })
        {
            JsonNode record = records.Single(node => node!["name"]!.GetValue<string>() == id)!;
            Assert.Equal(ContentInjector.ItemUuid(id), record["id"]!.GetValue<string>());
            Assert.Equal("MOB", record["type"]!.GetValue<string>());
            Assert.Equal("MOBS", record["category"]!.GetValue<string>());
            Assert.Equal("COMMON", record["rarity"]!.GetValue<string>());
            Assert.Equal(id switch { "cow" or "pig" => 10, "chicken" => 4, _ => 8 }, record["mobInfo"]!["health"]!.GetValue<int>());
            Assert.Equal(id, record["journalEntry"]!["group"]!.GetValue<string>());
            Assert.Equal("PLAINS", record["journalEntry"]!["biome"]!.GetValue<string>());
            Assert.Equal("PASSIVE", record["journalEntry"]!["behavior"]!.GetValue<string>());
        }

        // all mapped groups are vanilla - the game's own catalog declares
        // them, so the content journal-group file must not exist (and a
        // legacy "1.20.4 mobs" file from an older injector is gone)
        Assert.False(File.Exists(Path.Combine(catalogDir, "itemJournalGroups_content.json")));

        // the pack: the four tinted egg icons + the atlas and client journal
        // entries under their bare ids (the client resolves the icon by it)
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        ClientContentPackBuilder.InjectTappables(pack, samples);

        foreach (string id in new[] { "cow", "pig", "chicken", "sheep" })
        {
            Assert.True(File.Exists(Path.Combine(pack, "textures", "items", $"{id}.png")), $"egg icon for {id}");
        }

        JsonNode atlas = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json")))!;
        JsonNode clientItems = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "items_client.json")))!;
        foreach (string id in new[] { "cow", "pig", "chicken", "sheep" })
        {
            Assert.Equal($"textures/items/{id}", atlas["texture_data"]![id]!["textures"]!.GetValue<string>());
            Assert.Equal(id, clientItems["items"]![id]!["icon"]!.GetValue<string>());
        }

        // the SERVED pool configs gain the egg: every drop set carries it,
        // the counts table pins it 1-1, and the rewrite is idempotent
        string tappablesDir = Path.Combine(_dir, "tappables");
        Directory.CreateDirectory(tappablesDir);
        foreach (string id in new[] { "cow", "pig", "chicken" })
        {
            File.WriteAllText(Path.Combine(tappablesDir, $"{id}_tappable_map.json"), $$$"""
                {
                  "icon": "genoa:{{{id}}}_tappable_map",
                  "dropSets": [
                    { "items": [ "{{{CactusItemId}}}"], "chance": 60 },
                    { "items": [ "{{{WheatSeedsItemId}}}", "{{{BoneMealItemId}}}"], "chance": 40 }
                  ],
                  "itemCounts": {
                    "{{{CactusItemId}}}": { "min": 1, "max": 2 },
                    "{{{WheatSeedsItemId}}}": { "min": 1, "max": 3 },
                    "{{{BoneMealItemId}}}": { "min": 1, "max": 2 }
                  }
                }
                """);
        }

        // no sheep config on disk - the rewrite skips it gracefully
        TappableWriter.WriteAll(fallback, tappablesDir);

        foreach (string id in new[] { "cow", "pig", "chicken" })
        {
            string egg = ContentInjector.ItemUuid(id);
            JsonNode pool = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, $"{id}_tappable_map.json")))!;
            Assert.Equal($"genoa:{id}_tappable_map", pool["icon"]!.GetValue<string>());
            Assert.All(
                pool["dropSets"]!.AsArray(),
                dropSet => Assert.Contains(egg, dropSet!["items"]!.AsArray().Select(item => item!.GetValue<string>())));
            Assert.Equal(1, pool["itemCounts"]![egg]!["min"]!.GetValue<int>());
            Assert.Equal(1, pool["itemCounts"]![egg]!["max"]!.GetValue<int>());
        }

        Assert.False(File.Exists(Path.Combine(tappablesDir, "sheep_tappable_map.json")));

        // idempotent: re-running the writer leaves the bytes identical (the
        // egg is never appended twice)
        string cowJson = File.ReadAllText(Path.Combine(tappablesDir, "cow_tappable_map.json"));
        TappableWriter.WriteAll(fallback, tappablesDir);
        Assert.Equal(cowJson, File.ReadAllText(Path.Combine(tappablesDir, "cow_tappable_map.json")));

        // the pool loader still validates the rewritten configs - every
        // dropped item carries its count, the egg included
        var withModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: true);
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:cow_tappable_map");
    }


    /// <summary>
    /// The 18.12 field-report regression: the shared journal group
    /// "1.20.4 mobs" is a name the 2019 client has never heard of, and one
    /// unknown string in journalEntry makes it drop the WHOLE catalogv3
    /// response - the bestiary then renders only the OG mobs baked into the
    /// client and no tap ever resolves the mob item (the frog popup showed
    /// clay and nothing else, the journal showed no new mob at all). The
    /// writer now normalizes whatever the stored definition says onto the
    /// vanilla group universe, exactly like the tappable egg pinning.
    /// </summary>
    [Fact]
    public void TheJournalGroupRidesTheVanillaUniverse()
    {
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));
        string catalogDir = Path.Combine(_dir, "catalog-legacy");
        Directory.CreateDirectory(catalogDir);

        // a legacy injector's journal-group file on disk - the new writer
        // must remove it, not leave the unknown group declared on the wire
        string legacyGroups = Path.Combine(catalogDir, "itemJournalGroups_content.json");
        File.WriteAllText(legacyGroups, """[]" """);

        ContentInjector.WriteCatalogItems(fallback, catalogDir);
        Assert.False(File.Exists(legacyGroups));

        JsonArray records = JsonNode.Parse(File.ReadAllText(Path.Combine(catalogDir, "items_content.json")))!.AsArray();
        var expected = new Dictionary<string, string>
        {
            ["frog"] = "turtle",
            ["tadpole"] = "fish",
            ["axolotl"] = "fish",
            ["armadillo"] = "turtle",
            ["camel"] = "llama",
            ["allay"] = "vex",
            ["sniffer"] = "panda",
            ["goat"] = "sheep",
            ["strider"] = "magma cube",
            ["breeze"] = "blaze",
            ["creaking"] = "zombie",
            ["happy_ghast"] = "ghast",
            ["bogged"] = "skeleton",
            ["copper_golem"] = "golem",
            ["ender_crystal"] = "ender dragon",
            ["enderman"] = "enderman",
            ["endermite"] = "endermite",
            ["shulker"] = "shulker",
            ["piglin"] = "pig",
            ["piglin_brute"] = "pig",
            ["hoglin"] = "pig",
            ["zoglin"] = "pig",
            ["cow"] = "cow",
            ["pig"] = "pig",
            ["chicken"] = "chicken",
            ["sheep"] = "sheep",
        };

        foreach (var (id, group) in expected)
        {
            JsonNode record = records.Single(node => node!["name"]!.GetValue<string>() == id)!;
            Assert.True(record["journalEntry"]!["group"]!.GetValue<string>() == group, $"group of {id}");
        }

        // the operator's own group name passes through when it is vanilla
        var definition = ContentDefaults.Default();
        definition = definition with
        {
            Mobs = [definition.Mobs[0] with { Collection = definition.Mobs[0].Collection! with { JournalGroup = "polar bear" } }],
        };
        ContentInjector.WriteCatalogItems(definition, catalogDir);
        JsonArray rewritten = JsonNode.Parse(File.ReadAllText(Path.Combine(catalogDir, "items_content.json")))!.AsArray();
        Assert.Equal("polar bear", rewritten.Single(node => node!["name"]!.GetValue<string>() == definition.Mobs[0].Id)!["journalEntry"]!["group"]!.GetValue<string>());
    }

    /// <summary>
    /// The ApiServer crash-loop regression: the game's own catalog carries
    /// the raw-chicken item (name "chicken", aux 0) - the farm-four's
    /// chicken MOB record over that name failed the catalog loader's
    /// duplicate check at boot ("Unhandled exception: Duplicate item
    /// name/aux chicken 0", the supervisor restarting the ApiServer four
    /// times). The game's record stands: the chicken's MOB record is
    /// skipped, its tappable drops the game's own record's uuid (the raw
    /// chicken IS the chicken's collectible), and its icon keeps the
    /// pack's own atlas entry - while cow, pig and sheep keep their fresh
    /// MOB records over their free names.
    /// </summary>
    [Fact]
    public void TheChickenRidesTheGamesOwnRecordNotADuplicate()
    {
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));

        // the game's own catalog: the raw-chicken item owns name/aux
        // chicken 0 (the real vanilla record's uuid kept verbatim)
        string gameCatalog = Path.Combine(_dir, "game", "catalog");
        Directory.CreateDirectory(gameCatalog);
        const string gameChicken = "a30a9a67-c6dd-3d58-5828-43bfda5e3ad3";
        File.WriteAllText(Path.Combine(gameCatalog, "items.json"), $$"""
            [
              {
                "id": "{{gameChicken}}",
                "name": "chicken",
                "aux": 0,
                "stackable": true,
                "type": "ITEM",
                "category": "NATURE",
                "rarity": "COMMON",
                "useType": "NONE",
                "alternativeUseType": "NONE",
                "experience": { "tappable": 1, "encounter": 0, "crafting": 0, "journal": 0 }
              }
            ]
            """);

        ContentInjector.WriteCatalogItems(fallback, gameCatalog);
        JsonArray records = JsonNode.Parse(File.ReadAllText(Path.Combine(gameCatalog, "items_content.json")))!.AsArray();

        // the chicken's MOB record is skipped - the game's record owns the
        // name; the three free names ride as before
        Assert.DoesNotContain(records, node => node!["name"]!.GetValue<string>() == "chicken");
        foreach (string id in new[] { "cow", "pig", "sheep" })
        {
            Assert.Contains(records, node => node!["name"]!.GetValue<string>() == id && node["type"]!.GetValue<string>() == "MOB");
        }

        // THE CRASH: the loader over the game's items plus the content file
        // must come up clean - this exact shape threw "Duplicate item
        // name/aux chicken 0" at the ApiServer's boot before the skip
        var catalog = new Apace.StaticData.Catalog.ItemsCatalogR(gameCatalog);
        Assert.Contains(catalog.Items, item => item.Id == gameChicken && item.Name == "chicken");
        Assert.Contains(catalog.Items, item => item.Name == "cow" && item.MobInfo is not null);

        // the tappable egg: the chicken drops the game's own record, the
        // cow its deterministic content uuid
        string tappablesDir = Path.Combine(_dir, "game", "tappables");
        Directory.CreateDirectory(tappablesDir);
        foreach (string id in new[] { "chicken", "cow" })
        {
            File.WriteAllText(Path.Combine(tappablesDir, $"{id}_tappable_map.json"), $$"""
                {
                  "icon": "genoa:{{{id}}}_tappable_map",
                  "dropSets": [ { "items": [ "{{{WheatSeedsItemId}}}"], "chance": 100 } ],
                  "itemCounts": { "{{{WheatSeedsItemId}}}": { "min": 1, "max": 1 } }
                }
                """);
        }

        TappableWriter.WriteAll(fallback, tappablesDir);

        JsonNode chickenPool = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "chicken_tappable_map.json")))!;
        Assert.Contains(gameChicken, chickenPool["dropSets"]![0]!["items"]!.AsArray().Select(item => item!.GetValue<string>()));
        JsonNode cowPool = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "cow_tappable_map.json")))!;
        Assert.Contains(ContentInjector.ItemUuid("cow"), cowPool["dropSets"]![0]!["items"]!.AsArray().Select(item => item!.GetValue<string>()));

        // the icon: a pack whose atlas and client items already carry the
        // chicken keeps their game entries - the tinted egg never repaints
        // a vanilla item
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        string atlasPath = Path.Combine(pack, "textures", "item_texture.json");
        JsonNode atlas = JsonNode.Parse(File.ReadAllText(atlasPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
        atlas["texture_data"]!["chicken"] = new JsonObject { ["textures"] = "textures/items/chicken_game" };
        File.WriteAllText(atlasPath, atlas.ToString());
        string itemsClientPath = Path.Combine(pack, "items_client.json");
        JsonNode clientItems = JsonNode.Parse(File.ReadAllText(itemsClientPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
        clientItems["items"]!["chicken"] = new JsonObject { ["icon"] = "chicken_game", ["category"] = "Nature" };
        File.WriteAllText(itemsClientPath, clientItems.ToString());

        ClientContentPackBuilder.InjectTappables(pack, samples);

        JsonNode atlasAfter = JsonNode.Parse(File.ReadAllText(atlasPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
        Assert.Equal("textures/items/chicken_game", atlasAfter["texture_data"]!["chicken"]!["textures"]!.GetValue<string>());
        JsonNode clientAfter = JsonNode.Parse(File.ReadAllText(itemsClientPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;
        Assert.Equal("chicken_game", clientAfter["items"]!["chicken"]!["icon"]!.GetValue<string>());
        Assert.False(File.Exists(Path.Combine(pack, "textures", "items", "chicken.png")), "the tinted chicken egg must not overwrite the game's icon file");
    }

    /// <summary>
    /// With no content-update.json the panel falls back to the built-in
    /// definition: the sniffer and the camel with the exact tappable configs
    /// the generated staticdata-extras files used to carry and their original
    /// verbatim samples animations, plus the seven wave-one mobs (goat, allay,
    /// tadpole, hoglin, zoglin, piglin, piglin_brute) and the three wave-two
    /// mobs (frog, axolotl, strider) as tappables whose drop tables only use
    /// catalog item UUIDs. The whole fallback is pinned by a deep-equal
    /// against the expected serialization, and the injection still works
    /// for all twelve mobs.
    /// </summary>
    [Fact]
    public void TheDefaultDefinitionFallbackCoversTheSnifferCamelAndTheWaveOneAndTwoMobs()
    {
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));
        Assert.Equal(
            ["sniffer", "camel", .. WaveOneMobIds, .. WaveTwoMobIds, .. WaveEndMobIds, .. WavePortMobIds, "bogged", "copper_golem"],
            fallback.Mobs.Select(mob => mob.Id));

        // the first wave stays verbatim; the wave-one animal mobs run the
        // rewritten pseudo-brain, and the humanoid piglins keep the samples'
        // controllers - their animations lean on the humanoid machinery the
        // old client already carries
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["sniffer"] = "verbatim",
                ["camel"] = "verbatim",
                ["goat"] = "auto",
                ["allay"] = "auto",
                ["tadpole"] = "auto",
                ["hoglin"] = "auto",
                ["zoglin"] = "auto",
                ["piglin"] = "verbatim",
                ["piglin_brute"] = "verbatim",
                ["frog"] = "auto",
                ["axolotl"] = "verbatim",
                ["strider"] = "auto",
                ["enderman"] = "auto",
                ["endermite"] = "auto",
                ["shulker"] = "auto",
                ["ender_crystal"] = "auto",
                ["armadillo"] = "auto",
                ["breeze"] = "auto",
                ["creaking"] = "auto",
                ["happy_ghast"] = "auto",
                ["bogged"] = "auto",
                ["copper_golem"] = "auto",
            },
            fallback.Mobs.ToDictionary(mob => mob.Id, mob => mob.Animations));

        // like the first wave, the fallback never spawns the mobs on buildplates
        Assert.All(fallback.Mobs, mob => Assert.False(mob.Buildplate));

        // every wave-one and wave-two mob is a tappable with a complete
        // drop table: non-empty sets, and every dropped item carries a count
        foreach (string id in WaveOneMobIds.Concat(WaveTwoMobIds).Concat(WaveEndMobIds).Concat(WavePortMobIds))
        {
            MobDefinition mob = fallback.Mobs.Single(definition => definition.Id == id);
            Assert.NotNull(mob.Tappable);
            Assert.NotEmpty(mob.Tappable!.DropSets);
            Assert.All(mob.Tappable.DropSets, set => Assert.NotEmpty(set.Items));
            Assert.All(
                mob.Tappable.DropSets.SelectMany(set => set.Items),
                item => Assert.Contains(item, mob.Tappable.ItemCounts.Keys));
        }

        // the whole fallback is pinned: the serialization deep-equals the
        // expected definition (the very same JSON the Content page pre-fills
        // its editor with when no content-update.json exists)
        if (!JsonNode.DeepEquals(
                JsonNode.Parse(ExpectedDefaultDefinitionJson),
                JsonNode.Parse(ClientContentPackBuilder.SerializeDefinition(fallback))))
        {
            File.WriteAllText("/tmp/actual-default.json", JsonNode.Parse(ClientContentPackBuilder.SerializeDefinition(fallback))!.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(ExpectedDefaultDefinitionJson),
            JsonNode.Parse(ClientContentPackBuilder.SerializeDefinition(fallback))));

        // every drop UUID of every fallback mob resolves to a shipped catalog
        // item (the repository's items_catalog.json - the C# side registry
        // copy of the same records the runtime catalog loads)
        HashSet<string> catalogUuids = [.. JsonNode.Parse(File.ReadAllText(ItemsCatalogPath))!.AsArray()
            .Select(item => item!["uuid"]!.GetValue<string>())];
        foreach (MobDefinition mob in fallback.Mobs)
        {
            Assert.All(
                mob.Tappable!.DropSets.SelectMany(set => set.Items),
                item => Assert.Contains(item, catalogUuids));
        }

        // the tappable configs are the ones the deleted generated files
        // (staticdata-extras/tappables/modern) used to ship
        string tappablesDir = Path.Combine(_dir, "tappables");
        TappableWriter.WriteAll(fallback, tappablesDir);

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(OriginalSnifferTappableMap),
            JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", "sniffer_tappable_map.json")))));
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(OriginalCamelTappableMap),
            JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", "camel_tappable_map.json")))));

        // every wave-one, wave-two, end and port mob's pool entry carries its drop table
        foreach (string id in WaveOneMobIds.Concat(WaveTwoMobIds).Concat(WaveEndMobIds).Concat(WavePortMobIds))
        {
            JsonNode poolEntry = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", $"{id}_tappable_map.json")))!;
            Assert.Equal($"genoa:{id}_tappable_map", poolEntry["icon"]!.GetValue<string>());
            Assert.NotEmpty(poolEntry["dropSets"]!.AsArray());
        }

        // the facade still injects the default definition's tappable sets
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        int originalVersion = ContentPackFixtures.ReadManifestPatch(pack);

        ClientContentPackBuilder.InjectTappables(pack, samples);

        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_idle.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "sniffer.entity.json")));

        // every wave-one, wave-two, end and port mob's tappable set lands in the pack,
        // with its texture at the fixed-skin path (the frog's temperate, the
        // axolotl's lucy - the render controller array's first entry - and
        // the strider's own default key)
        foreach (string id in WaveOneMobIds.Concat(WaveTwoMobIds).Concat(WaveEndMobIds).Concat(WavePortMobIds))
        {
            Assert.True(File.Exists(Path.Combine(pack, "tappables", id, "map", $"{id}_tap_map.ent.json")));
            Assert.True(File.Exists(Path.Combine(pack, "entity", $"{id}.entity.json")));
            Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", id, $"{FixedSkinTexture(id)}.png")));
        }

        // the tappable metadata covers all twenty-two mobs
        // the end trio's samples geometry ships in the legacy 1.8 shape (a
        // top-level geometry.<id> key per rig - the real v1.20.40.1
        // bedrock-samples): the injector normalizes every copy it writes to
        // the 1.12 form the pack speaks, with the rig's identifier
        // preserved and the texture sizes moved under description, so the
        // pack's enderman parses exactly like every other mob's geometry
        // (the "Malformed geometry for 'enderman'" field report - the
        // served pack re-injection died on the legacy shape)
        foreach (string id in new[] { "enderman", "endermite", "shulker" })
        {
            JsonNode geo = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "models", "entity", $"{id}.geo.json")))!;
            Assert.Equal("1.12.0", geo["format_version"]!.GetValue<string>());
            JsonNode rig = geo["minecraft:geometry"]!.AsArray().Single();
            Assert.Equal($"geometry.{id}", rig["description"]!["identifier"]!.GetValue<string>());
            Assert.Equal(64, rig["description"]!["texture_width"]!.GetValue<int>());
            Assert.Equal(64, rig["description"]!["texture_height"]!.GetValue<int>());
            Assert.NotEmpty(rig["bones"]!.AsArray());
        }

        // the enderman's samples texture ships as a TGA: every .png target
        // the injection writes (the base texture, the tappable copy the
        // golden gilding decodes, the AR copy) carries real PNG bytes - a
        // raw copy of the TGA would kill the gilding and hand the client
        // garbage ('Could not decode the texture enderman_tappable.png'
        // was the e2e report)
        byte[] endermanTappable = File.ReadAllBytes(Path.Combine(pack, "tappables", "enderman", "enderman_tappable.png"));
        Assert.True(
            endermanTappable is [0x89, (byte)'P', (byte)'N', (byte)'G', ..],
            "the enderman's tappable texture is not a PNG");
        byte[] endermanBase = File.ReadAllBytes(Path.Combine(pack, "textures", "entity", "enderman", "enderman.png"));
        Assert.True(
            endermanBase is [0x89, (byte)'P', (byte)'N', (byte)'G', ..],
            "the enderman's base texture is not a PNG");

        string metadata = File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json"));
        Assert.All(fallback.Mobs, mob => Assert.Contains($"genoa:{mob.Id}_tappable_map", metadata));

        // the wave-three block tappable: the suspicious sand clones the
        // pack's own sand_mound set under its own name, with the world
        // entity, the tiled textures (the 128x128 map actor, the 64x64 world
        // texture and the dug-out sequence frames) and the metadata tag +
        // vignette trio of its own
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "map", "suspicious_sand_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "map", "suspicious_sand_tappable_tapped.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "sequence", "suspicious_sand_tap_seq.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "sequence", "suspicious_sand_tap_seq_epic.vig.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "tappable_suspicious_sand.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "suspicious_sand.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "suspicious_sand.png")));
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "tappable_suspicious_sand.png")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "sequence", "suspicious_sand_02.png")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "sequence", "suspicious_sand_08.png")));

        string sandMapEnt = File.ReadAllText(Path.Combine(pack, "tappables", "suspicious_sand", "map", "suspicious_sand_tap_map.ent.json"));
        Assert.Contains("genoa:suspicious_sand_tappable_map", sandMapEnt);
        Assert.Contains("tappables/suspicious_sand/suspicious_sand", sandMapEnt);
        Assert.DoesNotContain("sand_mound", sandMapEnt);

        string sandEntity = File.ReadAllText(Path.Combine(pack, "entity", "tappable_suspicious_sand.ent.json"));
        Assert.Contains("genoa:tappable_suspicious_sand", sandEntity);
        Assert.DoesNotContain("sand_mound", sandEntity);

        Assert.Contains("\"Suspicious_Sand\"", metadata);
        Assert.Contains("genoa:suspicious_sand_tappable_sequence_vignette", metadata);

        // its pool entry: the icon, the sand-only terrain and the drop table
        JsonNode sandPool = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", "suspicious_sand_tappable_map.json")))!;
        Assert.Equal("genoa:suspicious_sand_tappable_map", sandPool["icon"]!.GetValue<string>());
        Assert.Equal("sand", sandPool["terrain"]!.GetValue<string>());
        Assert.NotEmpty(sandPool["dropSets"]!.AsArray());

        // every wave-three item lands in the pack: the icon PNG, the atlas
        // entry and the client journal entry (the brush included)
        foreach (ItemDefinition item in fallback.Items)
        {
            Assert.True(File.Exists(Path.Combine(pack, "textures", "items", $"{item.Id}.png")), $"icon for {item.Id}");
        }

        string atlas = File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json"));
        string clientItems = File.ReadAllText(Path.Combine(pack, "items_client.json"));
        Assert.Contains("\"brush\"", atlas);
        Assert.Contains("\"netherite_ingot\"", atlas);
        Assert.Contains("\"snort_pottery_sherd\"", atlas);
        Assert.Contains("\"brush\"", clientItems);
        Assert.Contains("\"music_disc_pigstep\"", clientItems);

        // the golden tappables: every map actor in the pack gains a gilded
        // sibling with a gold-blended texture, the metadata carries them
        // under a Golden tag with the base's vignettes, and the golden
        // marker entry (never spawned as itself) carries the jackpot table
        // with the per-mille chance the generator rolls
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "cow", "map", "cow_golden_tap_map.ent.json")), "the cow's golden map actor");
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "cow", "cow_tappable_golden.png")), "the cow's golden texture");
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "suspicious_sand", "map", "suspicious_sand_golden_tap_map.ent.json")), "the suspicious sand's golden map actor");
        string cowGoldenEnt = File.ReadAllText(Path.Combine(pack, "tappables", "cow", "map", "cow_golden_tap_map.ent.json"));
        Assert.Contains("genoa:cow_golden_tappable_map", cowGoldenEnt);
        Assert.Contains("tappables/cow/cow_tappable_golden", cowGoldenEnt);
        Assert.Contains("\"Golden\"", metadata);
        Assert.Contains("genoa:cow_golden_tappable_map", metadata);
        Assert.Contains("genoa:suspicious_sand_golden_tappable_map", metadata);

        JsonNode goldenPool = JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "golden_tappable_map.json")))!;
        Assert.Equal("genoa:golden", goldenPool["icon"]!.GetValue<string>());
        Assert.Equal(15, goldenPool["chance"]!.GetValue<int>());
        Assert.NotEmpty(goldenPool["dropSets"]!.AsArray());
        Assert.Null(goldenPool["terrain"]);

        // the default is verbatim: the controllers stay byte-identical to
        // the samples and the pre_animation is the single variable.moving line
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animation_controllers", "sniffer.animation_controllers.json")),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "sniffer.animation_controllers.json")));
        JsonNode snifferDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "sniffer.entity.json")))!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            "variable.moving = query.modified_move_speed > 0.0;",
            snifferDescription["scripts"]!["pre_animation"]![0]!.GetValue<string>());

        // the wave-one auto mobs take the rewritten pseudo-brain controllers
        // instead, with the idle-cycle pre_animation lines (goat here); the
        // piglins stay verbatim like the first wave
        Assert.Equal(
            AnimationControllerRewriter.Rewrite(
                File.ReadAllText(Path.Combine(samples, "animation_controllers", "goat.animation_controllers.json")), "goat"),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "goat.animation_controllers.json")));
        JsonNode goatDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "goat.entity.json")))!["minecraft:client_entity"]!["description"]!;
        Assert.Contains(
            "variable.goat_idle_at",
            string.Join('\n', goatDescription["scripts"]!["pre_animation"]!.AsArray().Select(line => line!.GetValue<string>())));
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animation_controllers", "piglin.animation_controllers.json")),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "piglin.animation_controllers.json")));

        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(pack));
    }

    /// <summary>
    /// Local smoke test against the real community genoa pack and the real
    /// bedrock-samples (set APACE_GENOA_PACK to the extracted pack folder and
    /// APACE_BEDROCK_SAMPLES to the extracted resource_pack folder); a no-op
    /// when the variables are absent.
    /// </summary>
    [Fact]
    public void RealCommunityPackGainsTheDefinitionContent()
    {
        string? pack = Environment.GetEnvironmentVariable("APACE_GENOA_PACK");
        string? samples = Environment.GetEnvironmentVariable("APACE_BEDROCK_SAMPLES");
        if (pack is null || samples is null)
        {
            return;
        }

        // work on a copy - the source folder must stay pristine
        string copy = Path.Combine(_dir, "real-pack");
        ContentPackFixtures.CopyDirectory(new DirectoryInfo(pack), new DirectoryInfo(copy));

        ContentDefinition definition = TestDefinition();
        int originalVersion = ContentPackFixtures.ReadManifestPatch(copy);

        ContentInjector.Inject(definition, copy, samples);
        string catalogDir = Path.Combine(_dir, "catalog");
        ContentInjector.WriteCatalogItems(definition, catalogDir);

        Assert.True(File.Exists(Path.Combine(copy, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(copy, "tappables", "camel", "sequence", "camel_tap_seq_tap_7.anim.json")));
        Assert.True(File.Exists(Path.Combine(copy, "models", "entity", "sniffer_tappable.geo.json")));
        Assert.True(File.Exists(Path.Combine(copy, "entity", "sniffer.entity.json")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "camel", "camel.png")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "items", "torchflower_seeds.png")));

        // the wave-two shapes on the real assets: the variant mobs land
        // their fixed skins (the frog's temperate, the axolotl's lucy, the
        // strider's base), and the controller-less strider keeps its
        // scripts.animate and gains no animation_controllers file
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "frog", "temperate_frog.png")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "axolotl", "axolotl_lucy.png")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "strider", "strider.png")));
        Assert.False(File.Exists(Path.Combine(copy, "animation_controllers", "strider.animation_controllers.json")));
        JsonNode striderDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(copy, "entity", "strider.entity.json")))!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            ["look_at_target", "walk", "bristle_flow"],
            striderDescription["scripts"]!["animate"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToArray());
        string striderRc = File.ReadAllText(Path.Combine(copy, "render_controllers", "strider.render_controllers.json"));
        Assert.DoesNotContain("query.is_shaking", striderRc);
        string frogRc = File.ReadAllText(Path.Combine(copy, "render_controllers", "frog.render_controllers.json"));
        Assert.DoesNotContain("query.variant", frogRc);

        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(copy));

        string metadata = File.ReadAllText(Path.Combine(copy, "tappables", "tappable_metadata.json"));
        Assert.Contains("genoa:sniffer_tappable_map", metadata);
        Assert.Contains("genoa:camel_tappable_map", metadata);

        string atlas = File.ReadAllText(Path.Combine(copy, "textures", "item_texture.json"));
        Assert.Contains("\"torchflower_seeds\"", atlas);
        string itemsClient = File.ReadAllText(Path.Combine(copy, "items_client.json"));
        Assert.Contains("\"torchflower_seeds\"", itemsClient);

        Assert.Contains(TorchflowerSeedsItemUuid, File.ReadAllText(Path.Combine(catalogDir, "items_content.json")));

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
            "entity/tappable_goat.ent.json",
            "entity/sniffer.entity.json",
            "entity/camel.entity.json",
            "entity/goat.entity.json",
            "entity/frog.entity.json",
            "entity/axolotl.entity.json",
            "entity/strider.entity.json",
            "animation_controllers/sniffer.animation_controllers.json",
            "animation_controllers/camel.animation_controllers.json",
            "animation_controllers/goat.animation_controllers.json",
            "animation_controllers/frog.animation_controllers.json",
            "animation_controllers/axolotl.animation_controllers.json",
            "render_controllers/frog.render_controllers.json",
            "render_controllers/axolotl.render_controllers.json",
            "render_controllers/strider.render_controllers.json",
            "models/entity/sniffer_tappable.geo.json",
            "tappables/sniffer/map/sniffer_tap_map.ent.json",
            "tappables/camel/map/camel_tap_map.ent.json",
            "tappables/goat/map/goat_tap_map.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq_tap_7.anim.json",
            "tappables/camel/sequence/camel_tap_seq_idle.anim.json",
            "tappables/frog/map/frog_tap_map.ent.json",
            "tappables/axolotl/map/axolotl_tap_map.ent.json",
            "tappables/strider/map/strider_tap_map.ent.json",
            "tappables/strider/sequence/strider_tap_seq.ent.json",
            "models/entity/strider_tappable.geo.json",
            "items_client.json",
            "textures/item_texture.json",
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

    // the tappable pool entries the deleted generated files
    // (staticdata-extras/tappables/modern/*.json) used to ship - kept here as
    // the regression reference for the built-in fallback definition
    private const string OriginalSnifferTappableMap = """
        {
          "icon": "genoa:sniffer_tappable_map",
          "dropSets": [
            {
              "items": [
                "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 140
            },
            {
              "items": [
                "f67bacad-40aa-b7bc-0a53-629aed2b3ae0",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 120
            },
            {
              "items": [
                "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 90
            },
            {
              "items": [
                "21959c50-9406-299c-f8ad-5300052eb31b",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 80
            },
            {
              "items": [
                "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                "f67bacad-40aa-b7bc-0a53-629aed2b3ae0",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 60
            },
            {
              "items": [
                "16efd285-2ece-c1cf-9b31-632c8958e482",
                "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
              ],
              "chance": 30
            }
          ],
          "itemCounts": {
            "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
              "min": 1,
              "max": 3
            },
            "f67bacad-40aa-b7bc-0a53-629aed2b3ae0": {
              "min": 1,
              "max": 3
            },
            "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9": {
              "min": 1,
              "max": 2
            },
            "21959c50-9406-299c-f8ad-5300052eb31b": {
              "min": 1,
              "max": 2
            },
            "16efd285-2ece-c1cf-9b31-632c8958e482": {
              "min": 1,
              "max": 2
            },
            "8fe97d0e-bfff-52a4-bb43-a39357ed7198": {
              "min": 1,
              "max": 1
            }
          },
          "terrain": "land",
          "biomeWeights": {
            "forest": 8
          },
          "seasonWeights": {
            "spring": 8
          }
        }
        """;

    private const string OriginalCamelTappableMap = """
        {
          "icon": "genoa:camel_tappable_map",
          "dropSets": [
            {
              "items": [
                "5b81110c-1152-d4d4-a7c6-849fe93795d8",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 150
            },
            {
              "items": [
                "16efd285-2ece-c1cf-9b31-632c8958e482",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 120
            },
            {
              "items": [
                "c1b685da-0e59-9877-0834-dddf39c46a26",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 90
            },
            {
              "items": [
                "051081b4-0e56-33c6-23db-1fab31aa7143",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 70
            },
            {
              "items": [
                "5b81110c-1152-d4d4-a7c6-849fe93795d8",
                "16efd285-2ece-c1cf-9b31-632c8958e482",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 50
            },
            {
              "items": [
                "c1b685da-0e59-9877-0834-dddf39c46a26",
                "051081b4-0e56-33c6-23db-1fab31aa7143",
                "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
              ],
              "chance": 20
            }
          ],
          "itemCounts": {
            "5b81110c-1152-d4d4-a7c6-849fe93795d8": {
              "min": 1,
              "max": 3
            },
            "16efd285-2ece-c1cf-9b31-632c8958e482": {
              "min": 1,
              "max": 2
            },
            "c1b685da-0e59-9877-0834-dddf39c46a26": {
              "min": 1,
              "max": 2
            },
            "051081b4-0e56-33c6-23db-1fab31aa7143": {
              "min": 1,
              "max": 2
            },
            "dbf2dccb-1fe6-5027-bc05-bd96ad55f734": {
              "min": 1,
              "max": 1
            }
          },
          "terrain": "land",
          "biomeWeights": {
            "sand": 8
          },
          "seasonWeights": {
            "summer": 8
          }
        }
        """;

    // the wave-one tappable mobs of the built-in fallback definition
    private static readonly string[] WaveOneMobIds =
        ["goat", "allay", "tadpole", "hoglin", "zoglin", "piglin", "piglin_brute"];

    // the wave-two tappable mobs of the built-in fallback definition
    private static readonly string[] WaveTwoMobIds = ["frog", "axolotl", "strider"];

    // the end wave's tappable mobs of the built-in fallback definition
    private static readonly string[] WaveEndMobIds = ["enderman", "endermite", "shulker", "ender_crystal"];

    // the port wave's tappable mobs of the built-in fallback definition
    private static readonly string[] WavePortMobIds = ["armadillo", "breeze", "creaking", "happy_ghast"];

    /// <summary>
    /// The texture file name the fixed skin of a default-definition mob
    /// lands at - every wave-one mob's own id, the frog's temperate, the
    /// axolotl's lucy, the strider's base.
    /// </summary>
    private static string FixedSkinTexture(string mob) => mob switch
    {
        "frog" => "temperate_frog",
        "axolotl" => "axolotl_lucy",
        _ => mob,
    };

    /// <summary>
    /// The shipped MCE catalog every fallback drop UUID must resolve in: the
    /// C# side registry copy in src/Apace.Buildplate/registry, the same
    /// records the runtime catalog loads.
    /// </summary>
    private static string ItemsCatalogPath
    {
        get
        {
            DirectoryInfo? dir = new(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apace.slnx")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return Path.Combine(dir!.FullName, "src", "Apace.Buildplate", "registry", "items_catalog.json");
        }
    }

    // the pinned built-in fallback definition: exactly what
    // ClientContentPackBuilder.DefaultContentDefinition serializes to (the
    // JSON the Content page pre-fills its editor with when no
    // content-update.json exists) - sniffer + camel exactly as the first wave
    // shipped them, plus the seven wave-one tappables
    private const string ExpectedDefaultDefinitionJson = """
        {
          "Mobs": [
            {
              "Id": "sniffer",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "f67bacad-40aa-b7bc-0a53-629aed2b3ae0",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "21959c50-9406-299c-f8ad-5300052eb31b",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "f67bacad-40aa-b7bc-0a53-629aed2b3ae0",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "8fe97d0e-bfff-52a4-bb43-a39357ed7198"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
                    "Min": 1,
                    "Max": 3
                  },
                  "f67bacad-40aa-b7bc-0a53-629aed2b3ae0": {
                    "Min": 1,
                    "Max": 3
                  },
                  "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9": {
                    "Min": 1,
                    "Max": 2
                  },
                  "21959c50-9406-299c-f8ad-5300052eb31b": {
                    "Min": 1,
                    "Max": 2
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "8fe97d0e-bfff-52a4-bb43-a39357ed7198": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "verbatim",
              "Terrain": "land",
              "BiomeWeights": {
                "forest": 8
              },
              "SeasonWeights": {
                "spring": 8
              },
              "Collection": {
                "Health": 14,
                "Rarity": "RARE",
                "EggTint": "#a5895e",
                "JournalGroup": "1.20.4 mobs",
                "Order": 1,
                "Biome": "PLAINS",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "camel",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "5b81110c-1152-d4d4-a7c6-849fe93795d8",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 150
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "051081b4-0e56-33c6-23db-1fab31aa7143",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "5b81110c-1152-d4d4-a7c6-849fe93795d8",
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 50
                  },
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "051081b4-0e56-33c6-23db-1fab31aa7143",
                      "dbf2dccb-1fe6-5027-bc05-bd96ad55f734"
                    ],
                    "Chance": 20
                  }
                ],
                "ItemCounts": {
                  "5b81110c-1152-d4d4-a7c6-849fe93795d8": {
                    "Min": 1,
                    "Max": 3
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "c1b685da-0e59-9877-0834-dddf39c46a26": {
                    "Min": 1,
                    "Max": 2
                  },
                  "051081b4-0e56-33c6-23db-1fab31aa7143": {
                    "Min": 1,
                    "Max": 2
                  },
                  "dbf2dccb-1fe6-5027-bc05-bd96ad55f734": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "verbatim",
              "Terrain": "land",
              "BiomeWeights": {
                "sand": 8
              },
              "SeasonWeights": {
                "summer": 8
              },
              "Collection": {
                "Health": 32,
                "Rarity": "RARE",
                "EggTint": "#c8b088",
                "JournalGroup": "1.20.4 mobs",
                "Order": 2,
                "Biome": "DESERT",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "goat",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "ab7b4993-c7f9-bfd9-9ada-7f60b1953466",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "f1d30067-013c-0e1a-d648-59a016413ae1",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "127aa17d-3087-564d-718f-568b4a695e30",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "ab7b4993-c7f9-bfd9-9ada-7f60b1953466",
                      "f1d30067-013c-0e1a-d648-59a016413ae1",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "127aa17d-3087-564d-718f-568b4a695e30",
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "f449fc40-0f3f-504c-87b5-185146536b1c"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "ab7b4993-c7f9-bfd9-9ada-7f60b1953466": {
                    "Min": 1,
                    "Max": 3
                  },
                  "f1d30067-013c-0e1a-d648-59a016413ae1": {
                    "Min": 1,
                    "Max": 3
                  },
                  "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
                    "Min": 1,
                    "Max": 2
                  },
                  "127aa17d-3087-564d-718f-568b4a695e30": {
                    "Min": 1,
                    "Max": 2
                  },
                  "f449fc40-0f3f-504c-87b5-185146536b1c": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "BiomeWeights": {
                "mountain": 8
              },
              "SeasonWeights": {
                "winter": 8
              },
              "Collection": {
                "Health": 10,
                "Rarity": "RARE",
                "EggTint": "#dcdcdc",
                "JournalGroup": "1.20.4 mobs",
                "Order": 3,
                "Biome": "SAVANNA",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "allay",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "a278b35c-297d-f144-8625-be5fe5d46143",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "98d448b8-4f4c-7470-db01-e5f8b1e065e5",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "d78d2bdc-766f-e977-f0fb-15edc49d01e9",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "a278b35c-297d-f144-8625-be5fe5d46143",
                      "98d448b8-4f4c-7470-db01-e5f8b1e065e5",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "bfa1ceb6-2ec2-24b0-f664-2b34bdf923bb",
                      "8b9234a1-7855-5240-ab62-c6af119aa9de"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "a278b35c-297d-f144-8625-be5fe5d46143": {
                    "Min": 1,
                    "Max": 3
                  },
                  "98d448b8-4f4c-7470-db01-e5f8b1e065e5": {
                    "Min": 1,
                    "Max": 2
                  },
                  "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
                    "Min": 1,
                    "Max": 2
                  },
                  "d78d2bdc-766f-e977-f0fb-15edc49d01e9": {
                    "Min": 1,
                    "Max": 2
                  },
                  "bfa1ceb6-2ec2-24b0-f664-2b34bdf923bb": {
                    "Min": 1,
                    "Max": 2
                  },
                  "8b9234a1-7855-5240-ab62-c6af119aa9de": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Fly": 2,
              "Terrain": "land",
              "Collection": {
                "Health": 20,
                "Rarity": "RARE",
                "EggTint": "#1c9dc9",
                "JournalGroup": "1.20.4 mobs",
                "Order": 4,
                "Biome": "FLOWER_FOREST",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "tadpole",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "4165940c-458f-e81c-b694-9446460ef9f5",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12",
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12",
                      "4165940c-458f-e81c-b694-9446460ef9f5",
                      "91225d07-1f05-557e-9380-83e3121b1ee4"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e": {
                    "Min": 1,
                    "Max": 2
                  },
                  "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
                    "Min": 1,
                    "Max": 2
                  },
                  "4165940c-458f-e81c-b694-9446460ef9f5": {
                    "Min": 1,
                    "Max": 2
                  },
                  "91225d07-1f05-557e-9380-83e3121b1ee4": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "water",
              "Collection": {
                "Health": 14,
                "Rarity": "RARE",
                "EggTint": "#3e6c38",
                "JournalGroup": "1.20.4 mobs",
                "Order": 5,
                "Biome": "SWAMP",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "hoglin",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "4790d989-80ae-e654-e0b3-05081cf6e026",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "c6692b8d-e595-591a-bd8a-0f468df3af07",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "4790d989-80ae-e654-e0b3-05081cf6e026",
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "c6692b8d-e595-591a-bd8a-0f468df3af07",
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "4e5b1fbd-792b-5c23-b620-09d0139f205e"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "4790d989-80ae-e654-e0b3-05081cf6e026": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c1b685da-0e59-9877-0834-dddf39c46a26": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c6692b8d-e595-591a-bd8a-0f468df3af07": {
                    "Min": 1,
                    "Max": 2
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "4e5b1fbd-792b-5c23-b620-09d0139f205e": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "lava",
              "Collection": {
                "Health": 40,
                "Rarity": "RARE",
                "EggTint": "#b45d54",
                "JournalGroup": "1.20.4 mobs",
                "Order": 6,
                "Biome": "NETHER",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "zoglin",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "4cc1bab0-5584-7b47-a534-4422a5f571b3",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "4790d989-80ae-e654-e0b3-05081cf6e026",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "4cc1bab0-5584-7b47-a534-4422a5f571b3",
                      "4790d989-80ae-e654-e0b3-05081cf6e026",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "4cc1bab0-5584-7b47-a534-4422a5f571b3",
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "4790d989-80ae-e654-e0b3-05081cf6e026",
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "c3243e88-1be9-5f8d-b947-04d2da5e076b"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "4cc1bab0-5584-7b47-a534-4422a5f571b3": {
                    "Min": 1,
                    "Max": 3
                  },
                  "4790d989-80ae-e654-e0b3-05081cf6e026": {
                    "Min": 1,
                    "Max": 2
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "c3243e88-1be9-5f8d-b947-04d2da5e076b": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "lava",
              "Collection": {
                "Health": 40,
                "Rarity": "RARE",
                "EggTint": "#5c6b4a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 7,
                "Biome": "NETHER",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "piglin",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "6194f06e-2462-25e0-0710-f1f39d7e1680",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "18f14347-4294-ec5a-9d47-62b8791084ac",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "9daf4912-7cd2-172d-6d1b-aa4bd3fc8319",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "6194f06e-2462-25e0-0710-f1f39d7e1680",
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "5383ea79-1e8e-7809-a612-67157b86830c",
                      "8da3df09-44f5-5ba9-865c-01880a63c15d"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "6194f06e-2462-25e0-0710-f1f39d7e1680": {
                    "Min": 1,
                    "Max": 3
                  },
                  "1c548de0-92d4-3ba2-84d1-fc2671d388cb": {
                    "Min": 1,
                    "Max": 2
                  },
                  "18f14347-4294-ec5a-9d47-62b8791084ac": {
                    "Min": 1,
                    "Max": 2
                  },
                  "9daf4912-7cd2-172d-6d1b-aa4bd3fc8319": {
                    "Min": 1,
                    "Max": 2
                  },
                  "5383ea79-1e8e-7809-a612-67157b86830c": {
                    "Min": 1,
                    "Max": 2
                  },
                  "8da3df09-44f5-5ba9-865c-01880a63c15d": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "verbatim",
              "Terrain": "lava",
              "Collection": {
                "Health": 16,
                "Rarity": "RARE",
                "EggTint": "#e8b3a5",
                "JournalGroup": "1.20.4 mobs",
                "Order": 8,
                "Biome": "NETHER",
                "Behavior": "NEUTRAL",
                "JournalExperience": 50
              }
            },
            {
              "Id": "piglin_brute",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "6194f06e-2462-25e0-0710-f1f39d7e1680",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "18f14347-4294-ec5a-9d47-62b8791084ac",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "9daf4912-7cd2-172d-6d1b-aa4bd3fc8319",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb",
                      "6194f06e-2462-25e0-0710-f1f39d7e1680",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d",
                      "46203512-5c46-528a-81f5-58e5fcb6d2bb"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "1c548de0-92d4-3ba2-84d1-fc2671d388cb": {
                    "Min": 1,
                    "Max": 3
                  },
                  "6194f06e-2462-25e0-0710-f1f39d7e1680": {
                    "Min": 1,
                    "Max": 3
                  },
                  "18f14347-4294-ec5a-9d47-62b8791084ac": {
                    "Min": 1,
                    "Max": 2
                  },
                  "9daf4912-7cd2-172d-6d1b-aa4bd3fc8319": {
                    "Min": 1,
                    "Max": 2
                  },
                  "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "46203512-5c46-528a-81f5-58e5fcb6d2bb": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "verbatim",
              "Terrain": "lava",
              "Collection": {
                "Health": 50,
                "Rarity": "RARE",
                "EggTint": "#c78f7f",
                "JournalGroup": "1.20.4 mobs",
                "Order": 9,
                "Biome": "NETHER",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "frog",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "205398ce-3367-6d75-998e-182e95b137fe",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "538fb01a-61f7-9513-d991-a416641ae037",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "01eb6e48-c264-8670-e4fe-eb3d84b38083",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "205398ce-3367-6d75-998e-182e95b137fe",
                      "538fb01a-61f7-9513-d991-a416641ae037",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "4aacd62f-ebb0-adb9-82ef-a9606efd1b6e",
                      "d8596c21-2b34-5bb7-bd6a-c23258c9e575"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "205398ce-3367-6d75-998e-182e95b137fe": {
                    "Min": 1,
                    "Max": 3
                  },
                  "538fb01a-61f7-9513-d991-a416641ae037": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e": {
                    "Min": 1,
                    "Max": 2
                  },
                  "01eb6e48-c264-8670-e4fe-eb3d84b38083": {
                    "Min": 1,
                    "Max": 2
                  },
                  "4aacd62f-ebb0-adb9-82ef-a9606efd1b6e": {
                    "Min": 1,
                    "Max": 2
                  },
                  "d8596c21-2b34-5bb7-bd6a-c23258c9e575": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 10,
                "Rarity": "RARE",
                "EggTint": "#96bf5e",
                "JournalGroup": "1.20.4 mobs",
                "Order": 10,
                "Biome": "SWAMP",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "axolotl",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "d520eca3-a491-3cda-c51d-32e343371baf",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "c14fc209-f280-bccc-bb4a-6c2a3fc71abc",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "9b925673-d56d-435f-4728-0790727b33d3",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "d520eca3-a491-3cda-c51d-32e343371baf",
                      "9b925673-d56d-435f-4728-0790727b33d3",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "4165940c-458f-e81c-b694-9446460ef9f5",
                      "063d50cb-b7a4-5768-816c-9c091c5fd194"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "d520eca3-a491-3cda-c51d-32e343371baf": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c14fc209-f280-bccc-bb4a-6c2a3fc71abc": {
                    "Min": 1,
                    "Max": 3
                  },
                  "9b925673-d56d-435f-4728-0790727b33d3": {
                    "Min": 1,
                    "Max": 2
                  },
                  "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12": {
                    "Min": 1,
                    "Max": 2
                  },
                  "4165940c-458f-e81c-b694-9446460ef9f5": {
                    "Min": 1,
                    "Max": 2
                  },
                  "063d50cb-b7a4-5768-816c-9c091c5fd194": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "verbatim",
              "Terrain": "water",
              "Collection": {
                "Health": 14,
                "Rarity": "RARE",
                "EggTint": "#facdd6",
                "JournalGroup": "1.20.4 mobs",
                "Order": 11,
                "Biome": "SWAMP",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "strider",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "815afac8-1606-7013-a2aa-1ccb6cf74de3",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "7ff04f07-1b58-1e3c-5f78-5b8e251e4293",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "0014bea1-1588-fed5-16e1-9ae3a6983e5c",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "815afac8-1606-7013-a2aa-1ccb6cf74de3",
                      "7ff04f07-1b58-1e3c-5f78-5b8e251e4293",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "bc7973d3-488f-54a0-3f59-93285b2fda7f",
                      "811510ab-e760-5dba-9818-91580115388b"
                    ],
                    "Chance": 30
                  }
                ],
                "ItemCounts": {
                  "815afac8-1606-7013-a2aa-1ccb6cf74de3": {
                    "Min": 1,
                    "Max": 3
                  },
                  "7ff04f07-1b58-1e3c-5f78-5b8e251e4293": {
                    "Min": 1,
                    "Max": 2
                  },
                  "0014bea1-1588-fed5-16e1-9ae3a6983e5c": {
                    "Min": 1,
                    "Max": 2
                  },
                  "c1b685da-0e59-9877-0834-dddf39c46a26": {
                    "Min": 1,
                    "Max": 2
                  },
                  "bc7973d3-488f-54a0-3f59-93285b2fda7f": {
                    "Min": 1,
                    "Max": 1
                  },
                  "811510ab-e760-5dba-9818-91580115388b": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "lava",
              "Collection": {
                "Health": 20,
                "Rarity": "RARE",
                "EggTint": "#96483f",
                "JournalGroup": "1.20.4 mobs",
                "Order": 12,
                "Biome": "NETHER",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "enderman",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "724dff85-3ebf-5a84-9f01-c6a8976b4d27"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "59572c5c-11f4-518d-8083-1a303fbb3f7c",
                      "724dff85-3ebf-5a84-9f01-c6a8976b4d27"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "17451192-33c1-550d-8e67-eff3d6047665",
                      "724dff85-3ebf-5a84-9f01-c6a8976b4d27"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "59572c5c-11f4-518d-8083-1a303fbb3f7c",
                      "724dff85-3ebf-5a84-9f01-c6a8976b4d27"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "23ede02f-7cc0-5199-acf0-b725f8ce553d",
                      "724dff85-3ebf-5a84-9f01-c6a8976b4d27"
                    ],
                    "Chance": 20
                  }
                ],
                "ItemCounts": {
                  "260fbc53-f531-58ab-805b-33090f94f33d": {
                    "Min": 1,
                    "Max": 2
                  },
                  "59572c5c-11f4-518d-8083-1a303fbb3f7c": {
                    "Min": 1,
                    "Max": 3
                  },
                  "17451192-33c1-550d-8e67-eff3d6047665": {
                    "Min": 1,
                    "Max": 2
                  },
                  "23ede02f-7cc0-5199-acf0-b725f8ce553d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "724dff85-3ebf-5a84-9f01-c6a8976b4d27": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 40,
                "Rarity": "RARE",
                "EggTint": "#2b2b3a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 13,
                "Biome": "THE_END",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "endermite",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "59572c5c-11f4-518d-8083-1a303fbb3f7c",
                      "cc5c969b-7e1d-5782-9ef8-00dc0545da8a"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "cc5c969b-7e1d-5782-9ef8-00dc0545da8a"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "17451192-33c1-550d-8e67-eff3d6047665",
                      "cc5c969b-7e1d-5782-9ef8-00dc0545da8a"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "59572c5c-11f4-518d-8083-1a303fbb3f7c",
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "cc5c969b-7e1d-5782-9ef8-00dc0545da8a"
                    ],
                    "Chance": 50
                  }
                ],
                "ItemCounts": {
                  "59572c5c-11f4-518d-8083-1a303fbb3f7c": {
                    "Min": 1,
                    "Max": 2
                  },
                  "260fbc53-f531-58ab-805b-33090f94f33d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "17451192-33c1-550d-8e67-eff3d6047665": {
                    "Min": 1,
                    "Max": 1
                  },
                  "cc5c969b-7e1d-5782-9ef8-00dc0545da8a": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 8,
                "Rarity": "RARE",
                "EggTint": "#5c4a63",
                "JournalGroup": "1.20.4 mobs",
                "Order": 14,
                "Biome": "THE_END",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "shulker",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "f0ad7f36-8513-5481-a073-a93692f3c636",
                      "c14869bc-4b0e-5139-9ad0-51e52b377e92"
                    ],
                    "Chance": 110
                  },
                  {
                    "Items": [
                      "59572c5c-11f4-518d-8083-1a303fbb3f7c",
                      "c14869bc-4b0e-5139-9ad0-51e52b377e92"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "17451192-33c1-550d-8e67-eff3d6047665",
                      "c14869bc-4b0e-5139-9ad0-51e52b377e92"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "c14869bc-4b0e-5139-9ad0-51e52b377e92"
                    ],
                    "Chance": 50
                  },
                  {
                    "Items": [
                      "f0ad7f36-8513-5481-a073-a93692f3c636",
                      "17451192-33c1-550d-8e67-eff3d6047665",
                      "c14869bc-4b0e-5139-9ad0-51e52b377e92"
                    ],
                    "Chance": 40
                  }
                ],
                "ItemCounts": {
                  "f0ad7f36-8513-5481-a073-a93692f3c636": {
                    "Min": 1,
                    "Max": 2
                  },
                  "59572c5c-11f4-518d-8083-1a303fbb3f7c": {
                    "Min": 1,
                    "Max": 2
                  },
                  "17451192-33c1-550d-8e67-eff3d6047665": {
                    "Min": 1,
                    "Max": 2
                  },
                  "260fbc53-f531-58ab-805b-33090f94f33d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "c14869bc-4b0e-5139-9ad0-51e52b377e92": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 30,
                "Rarity": "RARE",
                "EggTint": "#8a6d8a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 15,
                "Biome": "THE_END",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "ender_crystal",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "23ede02f-7cc0-5199-acf0-b725f8ce553d",
                      "9fcf29df-c21b-5df9-a829-0e873e311aba"
                    ],
                    "Chance": 100
                  },
                  {
                    "Items": [
                      "260fbc53-f531-58ab-805b-33090f94f33d",
                      "9fcf29df-c21b-5df9-a829-0e873e311aba"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "17451192-33c1-550d-8e67-eff3d6047665",
                      "9fcf29df-c21b-5df9-a829-0e873e311aba"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "f0ad7f36-8513-5481-a073-a93692f3c636",
                      "9fcf29df-c21b-5df9-a829-0e873e311aba"
                    ],
                    "Chance": 40
                  },
                  {
                    "Items": [
                      "59b83851-77b8-53a5-a28f-c3e3bcb209cf",
                      "9fcf29df-c21b-5df9-a829-0e873e311aba"
                    ],
                    "Chance": 25
                  }
                ],
                "ItemCounts": {
                  "23ede02f-7cc0-5199-acf0-b725f8ce553d": {
                    "Min": 1,
                    "Max": 2
                  },
                  "260fbc53-f531-58ab-805b-33090f94f33d": {
                    "Min": 1,
                    "Max": 2
                  },
                  "17451192-33c1-550d-8e67-eff3d6047665": {
                    "Min": 1,
                    "Max": 2
                  },
                  "f0ad7f36-8513-5481-a073-a93692f3c636": {
                    "Min": 1,
                    "Max": 1
                  },
                  "59b83851-77b8-53a5-a28f-c3e3bcb209cf": {
                    "Min": 1,
                    "Max": 1
                  },
                  "9fcf29df-c21b-5df9-a829-0e873e311aba": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Fly": 1,
              "Terrain": "land",
              "Collection": {
                "Health": 5,
                "Rarity": "RARE",
                "EggTint": "#d9a7e0",
                "JournalGroup": "1.20.4 mobs",
                "Order": 16,
                "Biome": "THE_END",
                "Behavior": "NEUTRAL",
                "JournalExperience": 50
              }
            },
            {
              "Id": "armadillo",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "d7a39fe9-d69e-5dc6-a185-20847e7479c4",
                      "ac5198aa-02e1-543a-9d5c-171500af2edb"
                    ],
                    "Chance": 130
                  },
                  {
                    "Items": [
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "ac5198aa-02e1-543a-9d5c-171500af2edb"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "ac5198aa-02e1-543a-9d5c-171500af2edb"
                    ],
                    "Chance": 50
                  },
                  {
                    "Items": [
                      "d7a39fe9-d69e-5dc6-a185-20847e7479c4",
                      "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                      "ac5198aa-02e1-543a-9d5c-171500af2edb"
                    ],
                    "Chance": 60
                  }
                ],
                "ItemCounts": {
                  "d7a39fe9-d69e-5dc6-a185-20847e7479c4": {
                    "Min": 1,
                    "Max": 2
                  },
                  "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e": {
                    "Min": 1,
                    "Max": 2
                  },
                  "ac5198aa-02e1-543a-9d5c-171500af2edb": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 14,
                "Rarity": "RARE",
                "EggTint": "#b08d6a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 17,
                "Biome": "MESA",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "breeze",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "40a3ec73-074d-5cf3-81a5-ea460a719939",
                      "db61288f-d8da-54af-a628-86ef602ff1da"
                    ],
                    "Chance": 130
                  },
                  {
                    "Items": [
                      "eea50131-e909-214f-d5d2-e8b83febe31a",
                      "db61288f-d8da-54af-a628-86ef602ff1da"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30",
                      "db61288f-d8da-54af-a628-86ef602ff1da"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "b2ab92dc-1d6d-561b-be69-ed6310f7297c",
                      "db61288f-d8da-54af-a628-86ef602ff1da"
                    ],
                    "Chance": 25
                  }
                ],
                "ItemCounts": {
                  "40a3ec73-074d-5cf3-81a5-ea460a719939": {
                    "Min": 1,
                    "Max": 2
                  },
                  "eea50131-e909-214f-d5d2-e8b83febe31a": {
                    "Min": 2,
                    "Max": 5
                  },
                  "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30": {
                    "Min": 1,
                    "Max": 2
                  },
                  "b2ab92dc-1d6d-561b-be69-ed6310f7297c": {
                    "Min": 1,
                    "Max": 1
                  },
                  "db61288f-d8da-54af-a628-86ef602ff1da": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 30,
                "Rarity": "RARE",
                "EggTint": "#8fd3e8",
                "JournalGroup": "1.20.4 mobs",
                "Order": 18,
                "Biome": "OVERWORLD",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "creaking",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "7b5253ae-2f09-5b3f-b607-86de0b321175",
                      "33724cbe-9798-54a5-8382-3e819586477b"
                    ],
                    "Chance": 130
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "33724cbe-9798-54a5-8382-3e819586477b"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "7b5253ae-2f09-5b3f-b607-86de0b321175",
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "33724cbe-9798-54a5-8382-3e819586477b"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "c544c8aa-45c9-51e8-96f9-8c9d5d8e13d7",
                      "33724cbe-9798-54a5-8382-3e819586477b"
                    ],
                    "Chance": 15
                  }
                ],
                "ItemCounts": {
                  "7b5253ae-2f09-5b3f-b607-86de0b321175": {
                    "Min": 1,
                    "Max": 3
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "c544c8aa-45c9-51e8-96f9-8c9d5d8e13d7": {
                    "Min": 1,
                    "Max": 1
                  },
                  "33724cbe-9798-54a5-8382-3e819586477b": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 60,
                "Rarity": "RARE",
                "EggTint": "#4a4a52",
                "JournalGroup": "1.20.4 mobs",
                "Order": 19,
                "Biome": "ROOFED_FOREST",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "happy_ghast",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "5a4082c0-389a-5435-9aa4-b285e4371e99"
                    ],
                    "Chance": 130
                  },
                  {
                    "Items": [
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "5a4082c0-389a-5435-9aa4-b285e4371e99"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "c1b685da-0e59-9877-0834-dddf39c46a26",
                      "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e",
                      "5a4082c0-389a-5435-9aa4-b285e4371e99"
                    ],
                    "Chance": 50
                  }
                ],
                "ItemCounts": {
                  "c1b685da-0e59-9877-0834-dddf39c46a26": {
                    "Min": 1,
                    "Max": 3
                  },
                  "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e": {
                    "Min": 1,
                    "Max": 2
                  },
                  "5a4082c0-389a-5435-9aa4-b285e4371e99": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Fly": 3,
              "Terrain": "land",
              "Collection": {
                "Health": 20,
                "Rarity": "RARE",
                "EggTint": "#e8e8e8",
                "JournalGroup": "1.20.4 mobs",
                "Order": 20,
                "Biome": "OVERWORLD",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "bogged",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "461705a4-5287-5387-ac46-10c04f0f2e70",
                      "030fb0b3-a4d2-52d9-9ff2-60ddef7cfb60"
                    ],
                    "Chance": 25
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "030fb0b3-a4d2-52d9-9ff2-60ddef7cfb60"
                    ],
                    "Chance": 100
                  },
                  {
                    "Items": [
                      "eea50131-e909-214f-d5d2-e8b83febe31a",
                      "030fb0b3-a4d2-52d9-9ff2-60ddef7cfb60"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "16efd285-2ece-c1cf-9b31-632c8958e482",
                      "eea50131-e909-214f-d5d2-e8b83febe31a",
                      "030fb0b3-a4d2-52d9-9ff2-60ddef7cfb60"
                    ],
                    "Chance": 60
                  }
                ],
                "ItemCounts": {
                  "461705a4-5287-5387-ac46-10c04f0f2e70": {
                    "Min": 1,
                    "Max": 1
                  },
                  "16efd285-2ece-c1cf-9b31-632c8958e482": {
                    "Min": 1,
                    "Max": 2
                  },
                  "eea50131-e909-214f-d5d2-e8b83febe31a": {
                    "Min": 2,
                    "Max": 5
                  },
                  "030fb0b3-a4d2-52d9-9ff2-60ddef7cfb60": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 16,
                "Rarity": "RARE",
                "EggTint": "#6e8f6a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 21,
                "Biome": "SWAMP",
                "Behavior": "HOSTILE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "copper_golem",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "304d9569-87d4-5202-875c-ba7b54a5011e",
                      "384c25ba-8b16-5065-aaca-c4696fb8a60b"
                    ],
                    "Chance": 130
                  },
                  {
                    "Items": [
                      "45a12ea7-aee9-e377-3d1e-f7fb27c8cbcc",
                      "384c25ba-8b16-5065-aaca-c4696fb8a60b"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "8765f3ca-41b4-455e-a8b6-81358e250ee1",
                      "384c25ba-8b16-5065-aaca-c4696fb8a60b"
                    ],
                    "Chance": 50
                  },
                  {
                    "Items": [
                      "304d9569-87d4-5202-875c-ba7b54a5011e",
                      "45a12ea7-aee9-e377-3d1e-f7fb27c8cbcc",
                      "384c25ba-8b16-5065-aaca-c4696fb8a60b"
                    ],
                    "Chance": 60
                  }
                ],
                "ItemCounts": {
                  "304d9569-87d4-5202-875c-ba7b54a5011e": {
                    "Min": 1,
                    "Max": 3
                  },
                  "45a12ea7-aee9-e377-3d1e-f7fb27c8cbcc": {
                    "Min": 1,
                    "Max": 4
                  },
                  "8765f3ca-41b4-455e-a8b6-81358e250ee1": {
                    "Min": 1,
                    "Max": 2
                  },
                  "384c25ba-8b16-5065-aaca-c4696fb8a60b": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              },
              "Buildplate": false,
              "Animations": "auto",
              "Terrain": "land",
              "Collection": {
                "Health": 20,
                "Rarity": "RARE",
                "EggTint": "#c8794a",
                "JournalGroup": "1.20.4 mobs",
                "Order": 22,
                "Biome": "OVERWORLD",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            }
          ],
          "VanillaCollections": [
            {
              "Id": "cow",
              "Collection": {
                "Health": 10,
                "Rarity": "COMMON",
                "EggTint": "#443626",
                "JournalGroup": "1.20.4 mobs",
                "Order": 17,
                "Biome": "PLAINS",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "pig",
              "Collection": {
                "Health": 10,
                "Rarity": "COMMON",
                "EggTint": "#f0a5a2",
                "JournalGroup": "1.20.4 mobs",
                "Order": 18,
                "Biome": "PLAINS",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "chicken",
              "Collection": {
                "Health": 4,
                "Rarity": "COMMON",
                "EggTint": "#e8c78e",
                "JournalGroup": "1.20.4 mobs",
                "Order": 19,
                "Biome": "PLAINS",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            },
            {
              "Id": "sheep",
              "Collection": {
                "Health": 8,
                "Rarity": "COMMON",
                "EggTint": "#e7e7e7",
                "JournalGroup": "1.20.4 mobs",
                "Order": 20,
                "Biome": "PLAINS",
                "Behavior": "PASSIVE",
                "JournalExperience": 50
              }
            }
          ],
          "Items": [
            {
              "Id": "music_disc_relic",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "music_disc_pigstep",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "music_disc_otherside",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "music_disc_5",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "goat_horn",
              "Category": "Equipment",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "echo_shard",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "recovery_compass",
              "IconId": "recovery_compass_item",
              "Category": "Equipment",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "amethyst_shard",
              "Category": "Nature",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "glow_berries",
              "Category": "Nature",
              "Rarity": "COMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "torchflower_seeds",
              "Category": "Nature",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "pitcher_pod",
              "Category": "Nature",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "netherite_scrap",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "netherite_ingot",
              "Category": "Items",
              "Rarity": "LEGENDARY",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "glow_ink_sac",
              "Category": "Nature",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "adventure_crystal_nether",
              "Category": "Items",
              "Rarity": "LEGENDARY",
              "Type": "ADVENTURE_SCROLL",
              "Name": "adventure_crystal_nether",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "brush",
              "Category": "Equipment",
              "Rarity": "UNCOMMON",
              "Type": "TOOL",
              "CatalogCategory": "EQUIPMENT",
              "Tool": {
                "BlockDamage": 1,
                "MobDamage": 0,
                "MaxWear": 3
              }
            },
            {
              "Id": "angler_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "archer_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "arms_up_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "blade_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "brewer_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "burn_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "danger_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "explorer_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "friend_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "heart_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "heartbreak_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "howl_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "miner_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "mourner_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "plenty_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "prize_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "sheaf_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "shelter_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "skull_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "snort_pottery_sherd",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "ender_pearl",
              "Category": "Items",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "ender_eye",
              "IconId": "ender_eye",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "chorus_fruit",
              "Category": "Nature",
              "Rarity": "COMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "popped_chorus_fruit",
              "IconId": "chorus_fruit_popped",
              "Category": "Nature",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "shulker_shell",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "adventure_crystal_end",
              "Category": "Items",
              "Rarity": "LEGENDARY",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "armadillo_scute",
              "Category": "Items",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "breeze_rod",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "mace",
              "Category": "Equipment",
              "Rarity": "LEGENDARY",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "trial_key",
              "Category": "Items",
              "Rarity": "RARE",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "ominous_bottle",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "resin_clump",
              "Category": "Nature",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "copper_ingot",
              "Category": "Items",
              "Rarity": "UNCOMMON",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            },
            {
              "Id": "ominous_trial_key",
              "Category": "Items",
              "Rarity": "EPIC",
              "Type": "ITEM",
              "CatalogCategory": "ITEMS"
            }
          ],
          "Tappables": [
            {
              "Id": "suspicious_sand",
              "CloneFrom": "sand_mound",
              "TextureStages": [
                "suspicious_sand_0",
                "suspicious_sand_1",
                "suspicious_sand_2",
                "suspicious_sand_3"
              ],
              "Terrain": "sand",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "a156ad98-26fe-5f08-b554-91ac255be6b8"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "bea5f037-98d5-5341-b66d-949a7a5d915d"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "7ac39a50-485d-50e4-8599-0f00c23647e8"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "e2be409d-e853-5bbf-b90b-87726ed80368"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "dfa45c54-0ff1-5702-8c23-e30cf639c9e3"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "b4872e7e-4934-58f8-92c5-2b7b8316c27b"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "21d27a44-6dbe-53e6-8561-7253cae249ae"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "bf76df20-d05f-5aa2-8649-c3eefd1ce451"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "c4aa5ec1-2d87-5bbf-9e8c-8a1959e79ed1"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "e24f2268-7dca-5688-af7e-f9d7a5ed72c8"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "2413c07b-70b2-5906-9879-38c147cc49a1"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "34cad477-d7b5-5c42-980e-1cee10da1b82"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "1553015e-188d-506d-a3a5-14d928ef0759"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "6fa7aced-1d11-5806-a725-6cab0d5f40d8"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "0618275f-6eee-5a98-8ac7-14c0a726247a"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "3979b783-d7d9-5473-8f36-52a063d3184f"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "baf3f0e0-6b38-5156-844e-c12b74b0d57c"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "1bd4fd57-1e59-5ada-beb8-6862a4262cb4"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "99c79a79-c467-5930-9bb8-7fe6d21e530f"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "fe24e916-9808-5fc5-bdea-647fa3bdc3bd"
                    ],
                    "Chance": 20
                  },
                  {
                    "Items": [
                      "4165940c-458f-e81c-b694-9446460ef9f5"
                    ],
                    "Chance": 140
                  },
                  {
                    "Items": [
                      "538fb01a-61f7-9513-d991-a416641ae037"
                    ],
                    "Chance": 60
                  },
                  {
                    "Items": [
                      "d63d43d4-494f-5cd4-b442-e5e28d2b53cd"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "e5dd2afd-bf6d-5541-b6a8-59f989eb7ebf"
                    ],
                    "Chance": 40
                  },
                  {
                    "Items": [
                      "957ed6b5-06c1-5753-999a-8721dfbde25f"
                    ],
                    "Chance": 35
                  },
                  {
                    "Items": [
                      "dd997d31-578d-58f7-9f45-98fdd8a4cb25"
                    ],
                    "Chance": 25
                  },
                  {
                    "Items": [
                      "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30"
                    ],
                    "Chance": 15
                  }
                ],
                "ItemCounts": {
                  "a156ad98-26fe-5f08-b554-91ac255be6b8": {
                    "Min": 1,
                    "Max": 1
                  },
                  "bea5f037-98d5-5341-b66d-949a7a5d915d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "7ac39a50-485d-50e4-8599-0f00c23647e8": {
                    "Min": 1,
                    "Max": 1
                  },
                  "e2be409d-e853-5bbf-b90b-87726ed80368": {
                    "Min": 1,
                    "Max": 1
                  },
                  "dfa45c54-0ff1-5702-8c23-e30cf639c9e3": {
                    "Min": 1,
                    "Max": 1
                  },
                  "b4872e7e-4934-58f8-92c5-2b7b8316c27b": {
                    "Min": 1,
                    "Max": 1
                  },
                  "21d27a44-6dbe-53e6-8561-7253cae249ae": {
                    "Min": 1,
                    "Max": 1
                  },
                  "bf76df20-d05f-5aa2-8649-c3eefd1ce451": {
                    "Min": 1,
                    "Max": 1
                  },
                  "c4aa5ec1-2d87-5bbf-9e8c-8a1959e79ed1": {
                    "Min": 1,
                    "Max": 1
                  },
                  "e24f2268-7dca-5688-af7e-f9d7a5ed72c8": {
                    "Min": 1,
                    "Max": 1
                  },
                  "2413c07b-70b2-5906-9879-38c147cc49a1": {
                    "Min": 1,
                    "Max": 1
                  },
                  "34cad477-d7b5-5c42-980e-1cee10da1b82": {
                    "Min": 1,
                    "Max": 1
                  },
                  "1553015e-188d-506d-a3a5-14d928ef0759": {
                    "Min": 1,
                    "Max": 1
                  },
                  "6fa7aced-1d11-5806-a725-6cab0d5f40d8": {
                    "Min": 1,
                    "Max": 1
                  },
                  "0618275f-6eee-5a98-8ac7-14c0a726247a": {
                    "Min": 1,
                    "Max": 1
                  },
                  "3979b783-d7d9-5473-8f36-52a063d3184f": {
                    "Min": 1,
                    "Max": 1
                  },
                  "baf3f0e0-6b38-5156-844e-c12b74b0d57c": {
                    "Min": 1,
                    "Max": 1
                  },
                  "1bd4fd57-1e59-5ada-beb8-6862a4262cb4": {
                    "Min": 1,
                    "Max": 1
                  },
                  "99c79a79-c467-5930-9bb8-7fe6d21e530f": {
                    "Min": 1,
                    "Max": 1
                  },
                  "fe24e916-9808-5fc5-bdea-647fa3bdc3bd": {
                    "Min": 1,
                    "Max": 1
                  },
                  "4165940c-458f-e81c-b694-9446460ef9f5": {
                    "Min": 1,
                    "Max": 2
                  },
                  "538fb01a-61f7-9513-d991-a416641ae037": {
                    "Min": 1,
                    "Max": 2
                  },
                  "d63d43d4-494f-5cd4-b442-e5e28d2b53cd": {
                    "Min": 1,
                    "Max": 2
                  },
                  "e5dd2afd-bf6d-5541-b6a8-59f989eb7ebf": {
                    "Min": 1,
                    "Max": 1
                  },
                  "957ed6b5-06c1-5753-999a-8721dfbde25f": {
                    "Min": 1,
                    "Max": 2
                  },
                  "dd997d31-578d-58f7-9f45-98fdd8a4cb25": {
                    "Min": 1,
                    "Max": 1
                  },
                  "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              }
            },
            {
              "Id": "gold_block",
              "CloneFrom": "sand_mound",
              "TextureStages": [
                "gold_block",
                "gold_block",
                "gold_block"
              ],
              "Terrain": "lava",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb"
                    ],
                    "Chance": 120
                  },
                  {
                    "Items": [
                      "6194f06e-2462-25e0-0710-f1f39d7e1680"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "e7dcfd2b-c479-5a44-b885-6899a6ce6f76"
                    ],
                    "Chance": 25
                  },
                  {
                    "Items": [
                      "18f14347-4294-ec5a-9d47-62b8791084ac"
                    ],
                    "Chance": 40
                  },
                  {
                    "Items": [
                      "bc7973d3-488f-54a0-3f59-93285b2fda7f"
                    ],
                    "Chance": 35
                  },
                  {
                    "Items": [
                      "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d"
                    ],
                    "Chance": 15
                  },
                  {
                    "Items": [
                      "c8ed755f-962a-5681-bab6-982a73ac3fc7"
                    ],
                    "Chance": 4
                  }
                ],
                "ItemCounts": {
                  "1c548de0-92d4-3ba2-84d1-fc2671d388cb": {
                    "Min": 2,
                    "Max": 5
                  },
                  "6194f06e-2462-25e0-0710-f1f39d7e1680": {
                    "Min": 3,
                    "Max": 8
                  },
                  "e7dcfd2b-c479-5a44-b885-6899a6ce6f76": {
                    "Min": 1,
                    "Max": 1
                  },
                  "18f14347-4294-ec5a-9d47-62b8791084ac": {
                    "Min": 2,
                    "Max": 5
                  },
                  "bc7973d3-488f-54a0-3f59-93285b2fda7f": {
                    "Min": 2,
                    "Max": 4
                  },
                  "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d": {
                    "Min": 1,
                    "Max": 1
                  },
                  "c8ed755f-962a-5681-bab6-982a73ac3fc7": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              }
            },
            {
              "Id": "nether_chest",
              "CloneFrom": "chest",
              "Tint": "#a06ec9",
              "Terrain": "lava",
              "Tappable": {
                "DropSets": [
                  {
                    "Items": [
                      "e7dcfd2b-c479-5a44-b885-6899a6ce6f76"
                    ],
                    "Chance": 80
                  },
                  {
                    "Items": [
                      "bc7973d3-488f-54a0-3f59-93285b2fda7f"
                    ],
                    "Chance": 90
                  },
                  {
                    "Items": [
                      "1c548de0-92d4-3ba2-84d1-fc2671d388cb"
                    ],
                    "Chance": 70
                  },
                  {
                    "Items": [
                      "dd997d31-578d-58f7-9f45-98fdd8a4cb25"
                    ],
                    "Chance": 40
                  },
                  {
                    "Items": [
                      "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30"
                    ],
                    "Chance": 30
                  },
                  {
                    "Items": [
                      "c8ed755f-962a-5681-bab6-982a73ac3fc7"
                    ],
                    "Chance": 6
                  },
                  {
                    "Items": [
                      "01ffa323-8f35-56c8-a9c6-f8bb88b44a88"
                    ],
                    "Chance": 10
                  }
                ],
                "ItemCounts": {
                  "e7dcfd2b-c479-5a44-b885-6899a6ce6f76": {
                    "Min": 1,
                    "Max": 2
                  },
                  "bc7973d3-488f-54a0-3f59-93285b2fda7f": {
                    "Min": 2,
                    "Max": 4
                  },
                  "1c548de0-92d4-3ba2-84d1-fc2671d388cb": {
                    "Min": 1,
                    "Max": 3
                  },
                  "dd997d31-578d-58f7-9f45-98fdd8a4cb25": {
                    "Min": 1,
                    "Max": 2
                  },
                  "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30": {
                    "Min": 1,
                    "Max": 2
                  },
                  "c8ed755f-962a-5681-bab6-982a73ac3fc7": {
                    "Min": 1,
                    "Max": 1
                  },
                  "01ffa323-8f35-56c8-a9c6-f8bb88b44a88": {
                    "Min": 1,
                    "Max": 1
                  }
                }
              }
            }
          ],
          "Crafting": [
            {
              "Id": "65712653-a81f-5889-a8a5-43edfad43078",
              "Category": "EQUIPMENT",
              "Duration": 60,
              "Ingredients": [
                {
                  "Count": 1,
                  "PossibleItemIds": [
                    "d78d2bdc-766f-e977-f0fb-15edc49d01e9"
                  ]
                },
                {
                  "Count": 1,
                  "PossibleItemIds": [
                    "a278b35c-297d-f144-8625-be5fe5d46143"
                  ]
                },
                {
                  "Count": 1,
                  "PossibleItemIds": [
                    "1c548de0-92d4-3ba2-84d1-fc2671d388cb"
                  ]
                }
              ],
              "Output": {
                "ItemId": "67ad33ed-970e-57c8-bff0-174c03346700",
                "Count": 1
              },
              "ReturnItems": []
            }
          ],
          "Golden": {
            "ChancePerMille": 15,
            "DropSets": [
              {
                "Items": [
                  "1c548de0-92d4-3ba2-84d1-fc2671d388cb"
                ],
                "Chance": 100
              },
              {
                "Items": [
                  "6194f06e-2462-25e0-0710-f1f39d7e1680"
                ],
                "Chance": 60
              },
              {
                "Items": [
                  "18f14347-4294-ec5a-9d47-62b8791084ac"
                ],
                "Chance": 50
              },
              {
                "Items": [
                  "957ed6b5-06c1-5753-999a-8721dfbde25f"
                ],
                "Chance": 40
              },
              {
                "Items": [
                  "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d"
                ],
                "Chance": 30
              },
              {
                "Items": [
                  "dd997d31-578d-58f7-9f45-98fdd8a4cb25"
                ],
                "Chance": 30
              },
              {
                "Items": [
                  "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30"
                ],
                "Chance": 25
              },
              {
                "Items": [
                  "89ccf208-4cc2-5d99-8cfd-f6c9ad373c29"
                ],
                "Chance": 20
              },
              {
                "Items": [
                  "e7dcfd2b-c479-5a44-b885-6899a6ce6f76"
                ],
                "Chance": 15
              },
              {
                "Items": [
                  "74742eec-8464-59b6-964c-3431f80a5451"
                ],
                "Chance": 10
              },
              {
                "Items": [
                  "2baaa9e9-7194-5901-91b5-bd34bfcad0cd"
                ],
                "Chance": 8
              },
              {
                "Items": [
                  "61239231-1ca6-521a-b343-416fdb2b2c06"
                ],
                "Chance": 8
              },
              {
                "Items": [
                  "70837bdd-a104-599e-a8a1-cd8d39ccff69"
                ],
                "Chance": 8
              },
              {
                "Items": [
                  "c8ed755f-962a-5681-bab6-982a73ac3fc7"
                ],
                "Chance": 5
              },
              {
                "Items": [
                  "01ffa323-8f35-56c8-a9c6-f8bb88b44a88"
                ],
                "Chance": 5
              },
              {
                "Items": [
                  "260fbc53-f531-58ab-805b-33090f94f33d"
                ],
                "Chance": 40
              },
              {
                "Items": [
                  "23ede02f-7cc0-5199-acf0-b725f8ce553d"
                ],
                "Chance": 25
              },
              {
                "Items": [
                  "f0ad7f36-8513-5481-a073-a93692f3c636"
                ],
                "Chance": 15
              }
            ],
            "ItemCounts": {
              "1c548de0-92d4-3ba2-84d1-fc2671d388cb": {
                "Min": 3,
                "Max": 6
              },
              "6194f06e-2462-25e0-0710-f1f39d7e1680": {
                "Min": 6,
                "Max": 12
              },
              "18f14347-4294-ec5a-9d47-62b8791084ac": {
                "Min": 4,
                "Max": 9
              },
              "957ed6b5-06c1-5753-999a-8721dfbde25f": {
                "Min": 2,
                "Max": 4
              },
              "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d": {
                "Min": 1,
                "Max": 2
              },
              "dd997d31-578d-58f7-9f45-98fdd8a4cb25": {
                "Min": 1,
                "Max": 2
              },
              "bfbd146d-74c0-55b6-87e6-0e7dd5d42c30": {
                "Min": 1,
                "Max": 2
              },
              "89ccf208-4cc2-5d99-8cfd-f6c9ad373c29": {
                "Min": 1,
                "Max": 1
              },
              "e7dcfd2b-c479-5a44-b885-6899a6ce6f76": {
                "Min": 1,
                "Max": 1
              },
              "260fbc53-f531-58ab-805b-33090f94f33d": {
                "Min": 2,
                "Max": 5
              },
              "23ede02f-7cc0-5199-acf0-b725f8ce553d": {
                "Min": 1,
                "Max": 2
              },
              "f0ad7f36-8513-5481-a073-a93692f3c636": {
                "Min": 1,
                "Max": 1
              },
              "74742eec-8464-59b6-964c-3431f80a5451": {
                "Min": 1,
                "Max": 1
              },
              "2baaa9e9-7194-5901-91b5-bd34bfcad0cd": {
                "Min": 1,
                "Max": 1
              },
              "61239231-1ca6-521a-b343-416fdb2b2c06": {
                "Min": 1,
                "Max": 1
              },
              "70837bdd-a104-599e-a8a1-cd8d39ccff69": {
                "Min": 1,
                "Max": 1
              },
              "c8ed755f-962a-5681-bab6-982a73ac3fc7": {
                "Min": 1,
                "Max": 1
              },
              "01ffa323-8f35-56c8-a9c6-f8bb88b44a88": {
                "Min": 1,
                "Max": 1
              }
            }
          },
          "BlockMappings": [],
          "MapBiome": "seasonal"
        }
    """;
}
