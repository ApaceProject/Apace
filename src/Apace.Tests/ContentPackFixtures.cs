// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Apace.Tests;

/// <summary>
/// Shared fixture builders for the content pipeline tests: a minimal
/// bedrock-samples resource_pack folder and a minimal extracted genoa pack
/// with the cow tappable to clone from (moved here from
/// <see cref="ClientContentPackTests"/> when the definition-driven injector
/// tests needed the same fixtures).
/// </summary>
internal static class ContentPackFixtures
{
    /// <summary>
    /// A real 16x16 PNG (plain sand) the fixture block textures use: the
    /// block-tappable injection decodes and tiles it with Skia, so a text
    /// placeholder would not survive - unlike the item icons, which are
    /// copied verbatim and may stay text placeholders.
    /// </summary>
    private const string SandPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAHUlEQVR4nGM8saXiPwMFgIkSzaMGjBowasBgMgAAOWADE3s7TzIAAAAASUVORK5CYII=";

    /// <summary>
    /// A minimal true-color TGA (2x2, 24 bpp, top-left origin) the injector's
    /// own minimal decoder reads - the bogged's fixture skin, proving the
    /// extracted path converts TGA sources to real PNG bytes.
    /// </summary>
    private static byte[] TinyTga()
    {
        byte[] data = new byte[18 + 2 * 2 * 3];
        data[2] = 2;                 // uncompressed true-color
        data[12] = 2;                 // width
        data[14] = 2;                 // height
        data[16] = 24;                // bits per pixel
        data[17] = 0x20;              // top-left origin
        for (int i = 18; i < data.Length; i += 3)
        {
            data[i] = 0x30;           // B
            data[i + 1] = 0x60;       // G
            data[i + 2] = 0x90;       // R
        }

        return data;
    }

    /// A minimal true-color 24-bit uncompressed TGA (2x2, bottom-left
    /// origin) - exactly the format the real samples ship the enderman's
    /// texture in, so the inject path's TGA-to-PNG conversion runs against
    /// real bytes the reader must handle.
    /// </summary>
    private static readonly byte[] EndermanTgaBytes =
    [
        0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x02, 0x00, 0x02, 0x00, 0x18, 0x00,
        0x20, 0x20, 0x2B, 0x20, 0x20, 0x2B, 0x20, 0x20, 0x2B, 0x20, 0x20, 0x2B,
    ];

    /// <summary>A minimal extracted genoa pack with the cow tappable to clone from.</summary>
    public static string WriteGenoaPackFixture(string dir)
    {
        string pack = Path.Combine(dir, "genoa-pack");
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "cow", "map"));
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "cow", "sequence"));
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "sand_mound", "map"));
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "sand_mound", "sequence"));
        Directory.CreateDirectory(Path.Combine(pack, "entity"));
        Directory.CreateDirectory(Path.Combine(pack, "models", "entity"));
        Directory.CreateDirectory(Path.Combine(pack, "textures", "entity"));

        File.WriteAllText(Path.Combine(pack, "manifest.json"), """
            {
              "format_version": 2,
              "header": { "name": "genoa", "uuid": "6b5e8d8e-3f6e-4f7f-b5aa-7cd7d7a6f2f5", "version": [2020, 12, 14] }
            }
            """);

        // the GPS map's biome palette the map themes rewrite (the same
        // shape the community genoa pack carries)
        Directory.CreateDirectory(Path.Combine(pack, "map"));
        File.WriteAllText(Path.Combine(pack, "map", "biome_palette.json"), """
            {
              "biomes": [
                {
                  "athletic_fields": { "base_color": [0.325, 0.6, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "base_background": { "base_color": [0.25, 0.5, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "buildings": { "base_color": [0.325, 0.5, 0.1, 1.0], "wall_color": [0.477, 0.316, 0.164, 1.0], "variance": 0.1 },
                  "footpaths": { "base_color": [0.313, 0.3, 0.309, 1.0], "variance": 0.1 },
                  "forests": { "base_color": [0.2, 0.4, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "highway_major": { "base_color": [0.133, 0.125, 0.125, 1.0], "variance": 0.0 },
                  "highway_minor": { "base_color": [0.133, 0.125, 0.125, 1.0], "variance": 0.0 },
                  "highway_service": { "base_color": [0.2, 0.184, 0.188, 1.0], "variance": 0.0 },
                  "mountains": { "base_color": [0.4, 0.4, 0.4, 1.0], "variance": 0.1 },
                  "name": "plains",
                  "beaches": { "base_color": [0.949, 0.8, 0.568, 1.0], "variance": 0.1 },
                  "open_private_areas": { "base_color": [0.3, 0.5, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "open_public_areas": { "base_color": [0.2, 0.5, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "pedestrian_walkways": { "base_color": [0.7, 0.6, 0.2, 1.0], "variance": 0.1 },
                  "pier": { "base_color": [0.6, 0.4, 0.25, 1.0], "variance": 0.1 },
                  "restricted_areas": { "base_color": [0.3, 0.5, 0.1, 1.0], "wall_color": [0.137, 0.418, 0.097, 1.0], "variance": 0.1 },
                  "water": { "base_color": [0.1, 0.4, 0.6, 1.0], "variance": 0.1 }
                }
              ],
              "structures": [
                { "height": 0.2, "name": "restricted_areas" },
                { "height": 0.2, "name": "highway_major" },
                { "height": 1.3, "name": "buildings" },
                { "height": 0.0, "name": "water" },
                { "height": 0.4, "name": "base_background" }
              ],
              "version": "0.0.0"
            }
            """);

        // the chest template the NE nether chest clones from (the injector
        // renames every "chest" token to the new id)
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "chest", "map"));
        Directory.CreateDirectory(Path.Combine(pack, "tappables", "chest", "sequence"));
        foreach ((string relative, string content) in new (string, string)[]
                 {
                     ("tappables/chest/map/chest_tap_map.ent.json",
                      """{ "minecraft:client_entity": { "description": { "identifier": "genoa:chest_tappable_map", "textures": { "default": "tappables/chest/chest" }, "geometry": { "default": "geometry.chest_tappable_map" }, "animations": { "tapped": "animation.chest.tappable.tapped" } } } }"""),
                     ("tappables/chest/map/chest_tap_map.geo.json",
                      """{ "geometry.chest_tappable_map": { "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                     ("tappables/chest/map/chest_tappable_tapped.anim.json",
                      """{ "animation.chest_tappable_tapped": {} }"""),
                     ("tappables/chest/map/chest_tappable_mapSpawn.anim.json",
                      """{ "animation.chest_tappable_mapSpawn": {} }"""),
                     ("tappables/chest/map/chest_tappable_mapDespawn.anim.json",
                      """{ "animation.chest_tappable_mapDespawn": {} }"""),
                     ("tappables/chest/map/chest_tappable_mapIdle.anim.json",
                      """{ "animation.chest_tappable_mapIdle": {} }"""),
                     ("tappables/chest/map/chest_tappable_awardTransition.anim.json",
                      """{ "animation.chest_tappable_awardTransition": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq.ent.json",
                      """{ "minecraft:client_entity": { "description": { "identifier": "genoa:chest_tappable_sequence", "textures": { "default": "tappables/chest/chest" }, "geometry": { "default": "geometry.chest_tappable_sequence" } } } }"""),
                     ("tappables/chest/sequence/chest_tap_seq.geo.json",
                      """{ "geometry.chest_tappable_sequence": { "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                     ("tappables/chest/sequence/chest_tap_seq.vig.json",
                      """{ "vignette": { "name": "genoa:chest_tappable_sequence_vignette", "entities": [ { "name": "chest", "entity_definition": "genoa:chest_tappable_sequence" } ] } }"""),
                     ("tappables/chest/sequence/chest_tap_seq_rare.vig.json",
                      """{ "vignette": { "name": "genoa:chest_tappable_sequence_rare_vignette" } }"""),
                     ("tappables/chest/sequence/chest_tap_seq_epic.vig.json",
                      """{ "vignette": { "name": "genoa:chest_tappable_sequence_epic_vignette" } }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_1.anim.json",
                      """{ "animation.chest_tappable_tap_1": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_2.anim.json",
                      """{ "animation.chest_tappable_tap_2": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_3.anim.json",
                      """{ "animation.chest_tappable_tap_3": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_4.anim.json",
                      """{ "animation.chest_tappable_tap_4": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_5.anim.json",
                      """{ "animation.chest_tappable_tap_5": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_6.anim.json",
                      """{ "animation.chest_tappable_tap_6": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_tap_7.anim.json",
                      """{ "animation.chest_tappable_tap_7": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_enter.anim.json",
                      """{ "animation.chest_tappable_enter": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_idle.anim.json",
                      """{ "animation.chest_tappable_idle": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_award.anim.json",
                      """{ "animation.chest_tappable_award": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_award_loop.anim.json",
                      """{ "animation.chest_tappable_award_loop": {} }"""),
                     ("tappables/chest/sequence/chest_tap_seq_award_transition.anim.json",
                      """{ "animation.chest_tappable_award_transition": {} }"""),
                     ("entity/tappable_chest.ent.json",
                      """{ "identifier": "genoa:tappable_chest", "textures": { "default": "textures/entity/tappable_chest" }, "geometry": "geometry.chest_tappable", "animations": { "tapped": "animation.chest.tappable.tapped" } }"""),
                     ("models/entity/chest_tappable.geo.json",
                      """{ "geometry.chest_tappable": { "texturewidth": 64, "textureheight": 64, "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                 })
        {
            File.WriteAllText(Path.Combine(pack, Path.Combine(relative.Split('/'))), content);
        }

        // the chest texture the nether chest clone tints from
        File.WriteAllBytes(Path.Combine(pack, "tappables", "chest", "chest.png"), Convert.FromBase64String(SandPngBase64));
        File.WriteAllBytes(Path.Combine(pack, "textures", "entity", "tappable_chest.png"), Convert.FromBase64String(SandPngBase64));
        foreach ((string relative, string content) in new (string, string)[]
                 {
                     ("tappables/sand_mound/map/sand_mound_a_tap_map.ent.json",
                      """{ "minecraft:client_entity": { "description": { "identifier": "genoa:sand_mound_a_tappable_map", "textures": { "default": "tappables/sand_mound/sand_mound_a" }, "geometry": { "default": "geometry.sand_mound_a_tappable_map" }, "animations": { "tapped": "animation.sand.tappable.tapped" } } } }"""),
                     ("tappables/sand_mound/map/sand_mound_a_tap_map.geo.json",
                      """{ "geometry.sand_mound_a_tappable_map": { "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                     ("tappables/sand_mound/map/sand_tappable_tapped.anim.json",
                      """{ "animation.sand.tappable.tapped": { "bones": { "root": { "scale": { "0": [1, 1, 1] } } } } }"""),
                     ("tappables/sand_mound/map/sand_tappable_mapSpawn.anim.json",
                      """{ "animation.sand.tappable.mapSpawn": {} }"""),
                     ("tappables/sand_mound/map/sand_tappable_mapDespawn.anim.json",
                      """{ "animation.sand.tappable.mapDespawn": {} }"""),
                     ("tappables/sand_mound/map/sand_tappable_awardTransition.anim.json",
                      """{ "animation.sand.tappable.awardTransition": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq.ent.json",
                      """{ "identifier": "genoa:sand_mound_a_tappable_sequence", "textures": { "default": "tappables/sand_mound/sand_mound_a", "tap_1": "tappables/sand_mound/sequence/sand_mound_a_02" }, "geometry": "geometry.sand_mound_a_tappable_sequence", "animations": { "tap_1": "animation.sand_mound_tappable_tap_1" } }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq.geo.json",
                      """{ "geometry.sand_mound_a_tappable_sequence": { "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq.vig.json",
                      """{ "vignette": { "name": "genoa:sand_mound_a_tappable_sequence_vignette", "entities": [ { "name": "sand_mound", "entity_definition": "genoa:sand_mound_a_tappable_sequence" } ] } }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq_rare.ent.json",
                      """{ "identifier": "genoa:sand_mound_a_tappable_sequence_rare" }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq_rare.vig.json",
                      """{ "vignette": { "name": "genoa:sand_mound_a_tappable_sequence_rare_vignette" } }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq_epic.ent.json",
                      """{ "identifier": "genoa:sand_mound_a_tappable_sequence_epic" }"""),
                     ("tappables/sand_mound/sequence/sand_mound_a_tap_seq_epic.vig.json",
                      """{ "vignette": { "name": "genoa:sand_mound_a_tappable_sequence_epic_vignette" } }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_award.anim.json",
                      """{ "animation.sand_mound_tappable_award": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_award_loop.anim.json",
                      """{ "animation.sand_mound_tappable_award_loop": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_award_transition.anim.json",
                      """{ "animation.sand_mound_tappable_award_transition": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_1.anim.json",
                      """{ "animation.sand_mound_tappable_tap_1": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_2.anim.json",
                      """{ "animation.sand_mound_tappable_tap_2": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_3.anim.json",
                      """{ "animation.sand_mound_tappable_tap_3": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_4.anim.json",
                      """{ "animation.sand_mound_tappable_tap_4": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_5.anim.json",
                      """{ "animation.sand_mound_tappable_tap_5": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_6.anim.json",
                      """{ "animation.sand_mound_tappable_tap_6": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tap_seq_tap_7.anim.json",
                      """{ "animation.sand_mound_tappable_tap_7": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tappable_enter.anim.json",
                      """{ "animation.sand_mound_tappable_enter": {} }"""),
                     ("tappables/sand_mound/sequence/sand_mound_tappable_idle.anim.json",
                      """{ "animation.sand_mound_tappable_idle": {} }"""),
                     ("entity/tappable_sand_mound_a.ent.json",
                      """{ "identifier": "genoa:tappable_sand_mound_a", "textures": { "default": "textures/entity/tappable_sand_mound" }, "geometry": "geometry.sand_mound", "animations": { "tapped": "animation.sand.tappable.tapped" } }"""),
                     ("models/entity/sand_mound_a.geo.json",
                      """{ "geometry.sand_mound": { "texturewidth": 64, "textureheight": 64, "bones": [ { "name": "world" }, { "name": "root" } ] } }"""),
                 })
        {
            File.WriteAllText(Path.Combine(pack, Path.Combine(relative.Split('/'))), content);
        }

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

        // the cow tappable animations mirror the real pack: the map FX hang
        // the whole cow under body (with root/world above it) while the
        // short tap reactions shake the head and kick the legs
        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", "cow_tappable_mapIdle.anim.json"), """
            {
              "format_version": "1.8.0",
              "animations": { "animation.cow.tappable.mapIdle": { "loop": true, "bones": {
                "head": { "rotation": { "0": [0, 0, 0], "2": [-11, 0, 0] } },
                "leg0": { "rotation": { "0": [0, 0, 0], "8.3": [19.4, 0, 0] } },
                "leg1": { "rotation": { "0": [0, 0, 0], "8.3": [-14.1, 0, 0] } },
                "leg2": { "rotation": { "0": [0, 0, 0], "8.3": [-14.1, 0, 0] } },
                "leg3": { "rotation": { "0": [0, 0, 0], "8.3": [19.4, 0, 0] } },
                "body": { "position": { "0": [0, 0, 0], "9.3": [0, 0, -16.9] } }
              } } }
            }
            """);

        foreach (string anim in new[] { "mapSpawn", "mapDespawn" })
        {
            File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", $"cow_tappable_{anim}.anim.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "animations": { "animation.cow.tappable.{{anim}}": { "loop": false, "bones": {
                    "world": { "position": { "0": [0, 0, 0] }, "scale": { "0": [1, 1, 1] } },
                    "root": { "scale": { "0": [0.1, 0.1, 0.1], "0.03333334": [1, 1, 1] } },
                    "body": { "position": { "0": [0, -17.5, 0], "0.2": [0, 55.8, 0], "0.4": [0, 0, 0] }, "scale": { "0.03333334": [0.067, 0.047, 0.067], "0.1333333": [1, 1, 1] } },
                    "leg0": { "rotation": { "0.2": [0.7, -0.2, 0], "0.3": [11.4, 0, 0] } },
                    "leg1": { "rotation": { "0.2": [0.3, 0, 0] } },
                    "leg2": { "rotation": { "0.2": [-1.7, 0.2, 0] } },
                    "leg3": { "rotation": { "0.1333333": [4.1, 0, 0] } },
                    "head": { "rotation": { "0": [-11.2, 0, 0], "0.1": [16.7, 0, 0] } }
                  } } }
                }
                """);
        }

        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", "cow_tappable_tapped.anim.json"), """
            {
              "format_version": "1.8.0",
              "animations": { "animation.cow.tappable.tapped": { "loop": false, "bones": {
                "root": { "position": { "0": [0, 0, 0], "0.2": [0, 0, 0] }, "rotation": { "0": [0, 0, 0], "0.2": [0, 0, 0] }, "scale": { "0": [1, 1, 1], "0.1": [1.5, 1.5, 1.5], "0.2": [1, 1, 1] } }
              } } }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "tappables", "cow", "map", "cow_tappable_awardTransition.anim.json"), """
            {
              "format_version": "1.8.0",
              "animations": { "animation.cow.tappable.awardTransition": { "loop": false, "bones": {
                "root": { "position": { "0": [0, 0, 0], "0.27": [0, 1.6, 0] }, "rotation": { "0": [0, 0, 0], "0.27": [0, 90, 0], "0.53": [0, 180, 0], "0.8": [0, 270, 0], "1.03": [0, 0, 0] } }
              } } }
            }
            """);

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
                  "animations": { "animation.{{anim}}": { "loop": false, "bones": {
                    "head": { "rotation": { "0": [21, 0, 0] } },
                    "leg0": { "rotation": { "0.2333333": [6.9, 0, 0] } },
                    "leg1": { "rotation": { "0.2333333": [10.2, 0, 0] } },
                    "body": { "position": { "0.1666667": [0, -2.9, 0], "0.2333333": [0, 3.3, 0] }, "rotation": { "0": [0, -45, 0] } }
                  } } }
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

        // the cow map actor's texture the golden variants gild from
        File.WriteAllBytes(Path.Combine(pack, "tappables", "cow", "cow_tappable.png"), Convert.FromBase64String(SandPngBase64));

        // the sand_mound map actor's texture the golden variants gild from
        File.WriteAllBytes(Path.Combine(pack, "tappables", "sand_mound", "sand_mound_a.png"), Convert.FromBase64String(SandPngBase64));

        // the client item journal and the item atlas, carrying the
        // Bedrock-typical // comments the injector must strip
        File.WriteAllText(Path.Combine(pack, "items_client.json"), """
            {
              // the client journal items
              "items": {
                "apple": {
                  "icon": "apple",
                  "category": "Nature",
                  "use_animation": "eat",
                  "render_offsets": "apple"
                }
              }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "textures", "item_texture.json"), """
            {
              "resource_pack_name": "genoa",
              // the item atlas
              "texture_name": "atlas.items",
              "texture_data": {
                "apple": {
                  "textures": "textures/items/apple"
                }
              }
            }
            """);

        File.WriteAllText(Path.Combine(pack, "contents.json"), "{ \"content\": [] }");
        File.WriteAllText(Path.Combine(pack, "textures", "textures_list.json"), "[]");
        return pack;
    }

    /// <summary>
    /// A minimal bedrock-samples resource_pack folder for the default-definition mobs.
    /// </summary>
    public static string WriteSamplesFixture(string dir)
    {
        string root = Path.Combine(dir, "resource_pack");
        Directory.CreateDirectory(root);

        // the sniffer + camel (the first wave) plus the wave-one tappable mobs
        // of the default definition (goat, allay, tadpole, hoglin, zoglin,
        // piglin, piglin_brute), the wave-two set (frog, axolotl,
        // strider) and the end wave's set (enderman, endermite, shulker,
        // ender_crystal) - goat also doubles as a no-tappable mob in the
        // ContentInjectorTests definition, the frog/axolotl pair carries the
        // variant render controllers (Array.skins[query.variant], the
        // fixed skins temperate and lucy), the strider ships no
        // animation_controllers file at all - its entity definition plays
        // its animations through scripts.animate - and the second port
        // wave's pair rides the family shapes: the bogged ships no
        // animation or controllers file under its own name at all (its
        // references span the shared skeleton-family files below) and its
        // texture rides a TGA, the copper golem mixes its controller
        // references into the animations map and carries render controller
        // references the samples ship no file for (the flower and the eyes
        // live inside the one copper_golem file)
        foreach (string mob in new[]
                 { "sniffer", "camel", "goat", "allay", "tadpole", "hoglin", "zoglin", "piglin", "piglin_brute",
                   "frog", "axolotl", "strider", "enderman", "endermite", "shulker", "ender_crystal",
                   "armadillo", "breeze", "creaking", "happy_ghast", "bogged", "copper_golem" })
        {
            Directory.CreateDirectory(Path.Combine(root, "entity"));
            Directory.CreateDirectory(Path.Combine(root, "models", "entity"));
            Directory.CreateDirectory(Path.Combine(root, "textures", "entity", mob));
            Directory.CreateDirectory(Path.Combine(root, "animations"));
            Directory.CreateDirectory(Path.Combine(root, "animation_controllers"));
            Directory.CreateDirectory(Path.Combine(root, "render_controllers"));

            string scripts = mob switch
            {
                "camel" => """
                    "scripts": {
                      "pre_animation": [
                        "variable.dash_cooldown = (!(variable.last_dash_cooldown ?? true) && query.has_dash_cooldown) ? 2.75 : (variable.dash_cooldown ?? 0);",
                        "variable.moving = query.modified_move_speed > 0.05;"
                      ]
                    }
                  """,
                // the strider plays its animations through scripts.animate
                // instead of animation controllers - and its own pre_animation
                // drives them (the walk legs and the bristles lean on the
                // variables it computes, all from client-computable queries)
                "strider" => """
                    "scripts": {
                      "pre_animation": [
                        "variable.animation_speed = Math.min(query.modified_move_speed, 0.25);",
                        "variable.speed = 85.9437;",
                        "variable.bristle_flow=Math.cos(query.modified_distance_moved * variable.speed + 180) * variable.animation_speed;"
                      ],
                      "animate": [ "look_at_target", "walk", "bristle_flow" ]
                    }
                  """,
                _ => """
                    "scripts": {
                      "pre_animation": [
                        "variable.moving = math.min(1.0, query.modified_move_speed * 10);"
                      ]
                    }
                  """,
            };

            // the camel maps an "idle" short name like the real samples (the
            // sniffer does not - its signature idle is the sniffing - and the
            // rest only map their walk); the wave-two mobs map like their real
            // samples too - no "idle" on the frog or the strider, the
            // axolotl's idle_float - the allay maps its "idle" and its
            // "fly" like the real samples (the flight animation is what a
            // hovering map actor plays), and the second port wave mirrors
            // the family shapes: the bogged's references span the shared
            // skeleton-family files (humanoid, zombie, skeleton - the merged
            // animations must cover), the copper golem references the shared
            // look_at_target and wires its own controller names through the
            // same map
            string entityAnimations = mob switch
            {
                "camel" => """{ "walk": "animation.camel.walk", "idle": "animation.camel.idle" }""",
                "allay" => """{ "walk": "animation.allay.walk", "idle": "animation.allay.idle", "fly": "animation.allay.fly" }""",
                "frog" => """{ "croak": "animation.frog.croak", "walk": "animation.frog.walk", "idle_water": "animation.frog.idle.water" }""",
                "axolotl" => """{ "idle_float": "animation.axolotl.idle_underwater", "walk": "animation.axolotl.walk" }""",
                "strider" => """{ "look_at_target": "animation.strider.look_at_target.default", "walk": "animation.strider.walk", "bristle_flow": "animation.strider.bristle_flow" }""",
                "bogged" => """{ "look_at_target_default": "animation.humanoid.look_at_target.default", "move": "animation.humanoid.move", "swimming": "animation.zombie.swimming", "skeleton_attack": "animation.skeleton.attack", "riding_body": "animation.humanoid.riding.body" }""",
                "copper_golem" => """{ "look_at_target": "animation.common.look_at_target", "walk": "animation.copper_golem.walk", "spin": "animation.copper_golem.spin", "walk_controller": "controller.animation.copper_golem.walk" }""",
                _ => $$"""{ "walk": "animation.{{mob}}.walk" }""",
            };

            // the variant mobs select their skins through the render
            // controller's array (no "default" texture key at all - the
            // resolver pins the array's first entry), the strider maps all
            // four of its skins with a "default" key present, and the
            // second port wave mirrors the real multi-texture maps: the
            // bogged's own skin plus its clothes overlay, the copper
            // golem's oxidation set and eyes
            string textures = mob switch
            {
                "frog" => """
                    "textures": {
                      "temperate": "textures/entity/frog/temperate_frog",
                      "cold": "textures/entity/frog/cold_frog",
                      "warm": "textures/entity/frog/warm_frog"
                    }
                  """,
                "axolotl" => """
                    "textures": {
                      "blue": "textures/entity/axolotl/axolotl_blue",
                      "cyan": "textures/entity/axolotl/axolotl_cyan",
                      "gold": "textures/entity/axolotl/axolotl_gold",
                      "lucy": "textures/entity/axolotl/axolotl_lucy",
                      "wild": "textures/entity/axolotl/axolotl_wild"
                    }
                  """,
                "strider" => """
                    "textures": {
                      "default": "textures/entity/strider/strider",
                      "saddled": "textures/entity/strider/strider_saddled",
                      "suffocated": "textures/entity/strider/strider_suffocated",
                      "suffocated_saddled": "textures/entity/strider/strider_suffocated_saddled"
                    }
                  """,
                "bogged" => """
                    "textures": {
                      "default": "textures/entity/bogged/bogged",
                      "overlay": "textures/entity/bogged/bogged_clothes"
                    }
                  """,
                "copper_golem" => """
                    "textures": {
                      "default": "textures/entity/copper_golem/copper_golem",
                      "exposed": "textures/entity/copper_golem/copper_golem_exposed",
                      "weathered": "textures/entity/copper_golem/copper_golem_weathered",
                      "oxidized": "textures/entity/copper_golem/copper_golem_oxidized",
                      "eyes_default": "textures/entity/copper_golem/copper_golem_eyes",
                      "flower": "textures/entity/copper_golem/copper_golem_flower"
                    }
                  """,
                _ => $"\"textures\": {{ \"default\": \"textures/entity/{mob}/{mob}\" }}",
            };

            // the controller-less strider has no animation_controllers list
            // (and no controllers file below), exactly like the real samples;
            // the bogged's list rides the shared skeleton-family controllers
            // (no controllers file under its own name either - the merged
            // controllers must cover)
            string controllers = mob switch
            {
                "strider" => "",
                "bogged" => """
                    "animation_controllers": [
                        { "look_at_target": "controller.animation.humanoid.move" },
                        { "swimming": "controller.animation.zombie.swimming" },
                        { "skeleton_attack": "controller.animation.skeleton.attack" }
                      ],
                  """,
                _ => $"\"animation_controllers\": [ {{ \"general\": \"controller.animation.{mob}.general\" }} ],",
            };

            // the geometry map the family shapes need: the bogged's default
            // rig is declared under the SKELETON namespace (bogged.geo.json
            // declares geometry.skeleton.bogged - the resolver scans the
            // declared ids), its armor overlay rides along unresolved, and
            // the copper golem's pose rigs sit beside the default
            string geometryMap = mob switch
            {
                "bogged" => $"\"geometry\": {{ \"default\": \"geometry.skeleton.bogged\", \"overlay\": \"geometry.bogged.armor\" }}",
                "copper_golem" => $"\"geometry\": {{ \"default\": \"geometry.copper_golem\", \"sitting\": \"geometry.copper_golem.sitting\", \"star\": \"geometry.copper_golem.star\" }}",
                _ => $"\"geometry\": {{ \"default\": \"geometry.{mob}\" }}",
            };

            // a family mob's geometry file DECLARES the family id, not its
            // own - the bogged's file is bogged.geo.json carrying
            // geometry.skeleton.bogged inside
            string geometryIdentifier = mob == "bogged" ? "geometry.skeleton.bogged" : $"geometry.{mob}";

            // the multi-controller mobs name more controllers than the
            // samples ship files for: the bogged's clothes overlay renders
            // beside the main body, the copper golem's flower and eyes ride
            // inside the one copper_golem file - the resolver settles on the
            // mob-named main controller
            string renderControllers = mob switch
            {
                "bogged" => """[ "controller.render.bogged_clothes", "controller.render.bogged" ]""",
                "copper_golem" => """[ "controller.render.copper_golem_flower", "controller.render.copper_golem", "controller.render.copper_golem_eyes" ]""",
                _ => $"[ \"controller.render.{mob}\" ]",
            };

            File.WriteAllText(Path.Combine(root, "entity", $"{mob}.entity.json"), $$"""
                {
                  "format_version": "1.8.0",
                  "minecraft:client_entity": {
                    "description": {
                      "identifier": "minecraft:{{mob}}",
                      "materials": { "default": "{{mob}}" },
                      {{textures}},
                      {{scripts}},
                      {{geometryMap}},
                      "animations": {{entityAnimations}},
                      {{controllers}}
                      "render_controllers": {{renderControllers}},
                      "sound_effects": { "dig": "mob.{{mob}}.dig" },
                      "particle_effects": { "digging": "mob.{{mob}}.digging" },
                      "spawn_egg": { "base_color": "#871E09", "overlay_color": "#25AB70" }
                    }
                  }
                }
                """);

            // the skeleton slices the retargeting exercises: the sniffer's
            // root is "bone" (body and head hang above the legs), the camel's
            // is "root", the goat's legs and body are all parentless like
            // the real samples geometry (no single root - its tappable copies
            // gain the synthetic one), and the piglins hang everything under
            // body like the real piglin
            string bones = mob switch
            {
                "sniffer" => """
                    [
                      { "name": "bone", "pivot": [0, 0, 0] },
                      { "name": "body", "parent": "bone", "pivot": [0, 19, -21] },
                      { "name": "head", "parent": "body", "pivot": [0, 26, -32] },
                      { "name": "nose", "parent": "head", "pivot": [0, 22, -41] },
                      { "name": "right_front_leg", "parent": "bone", "pivot": [9, 17, -12] },
                      { "name": "left_front_leg", "parent": "bone", "pivot": [-9, 17, -12] }
                    ]
                    """,
                "camel" => """
                    [
                      { "name": "root", "pivot": [0, 0, 0] },
                      { "name": "body", "parent": "root", "pivot": [0, 24, 8] },
                      { "name": "head", "parent": "body", "pivot": [0, 30, -14] },
                      { "name": "tail", "parent": "body", "pivot": [0, 22, 16] },
                      { "name": "right_front_leg", "parent": "root", "pivot": [11, 24, -9] },
                      { "name": "left_front_leg", "parent": "root", "pivot": [-11, 24, -9] },
                      { "name": "right_hind_leg", "parent": "root", "pivot": [11, 24, 9] },
                      { "name": "left_hind_leg", "parent": "root", "pivot": [-11, 24, 9] }
                    ]
                    """,
                "goat" => """
                    [
                      { "name": "body", "pivot": [0, 12, 0] },
                      { "name": "head", "pivot": [0, 16, -6] },
                      { "name": "left_back_leg", "pivot": [4, 6, 5] },
                      { "name": "right_back_leg", "pivot": [-4, 6, 5] },
                      { "name": "right_front_leg", "pivot": [-4, 6, -4] },
                      { "name": "left_front_leg", "pivot": [4, 6, -4] },
                      { "name": "right_horn", "parent": "head", "pivot": [-3, 18, -6] },
                      { "name": "left_horn", "parent": "head", "pivot": [3, 18, -6] }
                    ]
                    """,
                // like the real allay: a single "root" bone with the head,
                // body and arms under it - the root is what the whole-model
                // hover rides on the map
                "allay" => """
                    [
                      { "name": "root", "pivot": [0, 1, 0] },
                      { "name": "body", "parent": "root", "pivot": [0, 5, 0] },
                      { "name": "head", "parent": "root", "pivot": [0, 5, 0] },
                      { "name": "right_arm", "parent": "body", "pivot": [-1.75, 4.5, 0] },
                      { "name": "left_arm", "parent": "body", "pivot": [1.75, 4.5, 0] }
                    ]
                    """,
                "frog" => """
                    [
                      { "name": "root", "pivot": [0, 0, 0] },
                      { "name": "body", "parent": "root", "pivot": [0, 6, 0] },
                      { "name": "head", "parent": "body", "pivot": [0, 9, -3] },
                      { "name": "croaking_body", "parent": "body", "pivot": [0, 5, 0] },
                      { "name": "left_leg", "parent": "root", "pivot": [3, 6, 7] },
                      { "name": "right_leg", "parent": "root", "pivot": [-3, 6, 7] }
                    ]
                    """,
                "axolotl" => """
                    [
                      { "name": "root", "pivot": [0, 0, 0] },
                      { "name": "body", "parent": "root", "pivot": [0, 8, 0] },
                      { "name": "head", "parent": "body", "pivot": [0, 9, -14] },
                      { "name": "left_gills", "parent": "head", "pivot": [3, 9, -14] },
                      { "name": "right_gills", "parent": "head", "pivot": [-3, 9, -14] },
                      { "name": "left_leg", "parent": "body", "pivot": [4, 6, 8] },
                      { "name": "right_leg", "parent": "body", "pivot": [-4, 6, 8] }
                    ]
                    """,
                // like the real strider: the body and both legs are all
                // parentless - no single root, so its tappable copies gain the
                // synthetic one, and the bristles hang under body
                "strider" => """
                    [
                      { "name": "right_leg", "pivot": [-3, 0, 0] },
                      { "name": "left_leg", "pivot": [3, 0, 0] },
                      { "name": "body", "pivot": [0, 9, 0] },
                      { "name": "bristle1", "parent": "body", "pivot": [0, 18, -2] },
                      { "name": "bristle2", "parent": "body", "pivot": [2, 17, 2] }
                    ]
                    """,
                _ => """[ { "name": "body", "pivot": [0, 12, 0] }, { "name": "head", "parent": "body", "pivot": [0, 16, -6] } ]""",
            };

            // the end trio's geometry files ship in the LEGACY 1.8 shape the
            // real v1.20.40.1 samples carry (a top-level geometry.<id> key
            // with texturewidth/height and the visible bounds inside), the
            // rest in the modern 1.12 shape - the injector normalizes the
            // legacy rigs, and the fixtures must exercise exactly that. A
            // family mob declares the family id (the bogged's file carries
            // geometry.skeleton.bogged), which the resolver scans for
            if (mob is "enderman" or "endermite" or "shulker")
            {
                File.WriteAllText(Path.Combine(root, "models", "entity", $"{mob}.geo.json"), $$"""
                    {
                      "format_version": "1.8.0",
                      "geometry.{{mob}}": {
                        "texturewidth": 64,
                        "textureheight": 64,
                        "visible_bounds_width": 1.5,
                        "visible_bounds_height": 3,
                        "visible_bounds_offset": [ 0, 1.5, 0 ],
                        "bones": {{bones}}
                      }
                    }
                    """);
            }
            else
            {
                File.WriteAllText(Path.Combine(root, "models", "entity", $"{mob}.geo.json"), $$"""
                    {
                      "format_version": "1.12.0",
                      "minecraft:geometry": [
                        {
                          "description": { "identifier": "{{geometryIdentifier}}", "texture_width": 64, "texture_height": 64 },
                          "bones": {{bones}}
                        }
                      ]
                    }
                    """);
            }

            // the wave-two variant textures: the fixed skins the resolver
            // pins must exist - the frog's temperate, the axolotl's lucy
            // (first entry of the render controller array, not the first
            // declared texture), the strider's base. All real PNGs: the
            // golden-tappable gilding decodes every tappable texture. The
            // TGA-shipped skins - the bogged's fixture and the enderman's
            // (exactly what the real samples carry) - prove the resolver
            // accepts either and the pack's copies come out real PNGs
            byte[] mobPng = Convert.FromBase64String(SandPngBase64);
            if (mob == "bogged")
            {
                File.WriteAllBytes(Path.Combine(root, "textures", "entity", mob, $"{mob}.tga"), TinyTga());
            }
            else if (mob == "enderman")
            {
                File.WriteAllBytes(Path.Combine(root, "textures", "entity", mob, $"{mob}.tga"), EndermanTgaBytes);
            }
            else
            {
                File.WriteAllBytes(Path.Combine(root, "textures", "entity", mob, $"{mob}.png"), mobPng);
            }
            string[] variantSkins = mob switch
            {
                "frog" => ["temperate_frog", "cold_frog", "warm_frog"],
                "axolotl" => ["axolotl_lucy", "axolotl_blue", "axolotl_cyan", "axolotl_gold", "axolotl_wild"],
                "strider" => ["strider_saddled", "strider_suffocated", "strider_suffocated_saddled"],
                _ => [],
            };
            foreach (string skin in variantSkins)
            {
                File.WriteAllBytes(Path.Combine(root, "textures", "entity", mob, $"{skin}.png"), mobPng);
            }

            // the sniffer has no "idle" of its own - its samples entity maps
            // the sniffing instead - so the map idle selection falls through
            // to the sniff fragment; the camel's entity maps "idle" directly
            // and the goat only names an idle animation without mapping it
            string animations = mob switch
            {
                "sniffer" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.sniffer.sniffsniff": { "loop": true, "animation_length": 2.5, "bones": { "nose": { "rotation": { "0": [0, 0, 0], "1.25": [0, 0, 5] } } } },
                        "animation.sniffer.walk": { "loop": true, "bones": { "right_front_leg": { "rotation": [0, 0, 0] } } }
                      }
                    }
                    """,
                "camel" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.camel.idle": { "loop": true, "animation_length": 4, "bones": {
                          "tail": { "rotation": { "0": [5, 0, 0] } },
                          "head": { "rotation": ["variable.xHeadRot", "variable.yHeadRot", 0] }
                        } },
                        "animation.camel.walk": { "loop": true, "bones": { "right_front_leg": { "rotation": [0, 0, 0] } } }
                      }
                    }
                    """,
                "goat" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.goat.idle": { "loop": true, "bones": { "head": { "rotation": { "0": [3, 0, 0] } } } },
                        "animation.goat.walk": { "loop": true, "bones": { "left_front_leg": { "rotation": [0, 0, 0] } } }
                      }
                    }
                    """,
                // the allay's flight: the arms flap and the body pitches,
                // over a two-second loop - exactly what the hovering map
                // actor plays under its whole-model bob
                "allay" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.allay.idle": { "loop": true, "animation_length": 2, "bones": { "body": { "rotation": { "0": [0, 0, 0], "1": [5, 0, 0], "2": [0, 0, 0] } } } },
                        "animation.allay.fly": { "loop": true, "animation_length": 2, "bones": {
                          "body": { "rotation": { "0": [45, 0, 0], "1": [55, 0, 0], "2": [45, 0, 0] } },
                          "right_arm": { "rotation": { "0": [0, 0, 30], "1": [0, 0, -30], "2": [0, 0, 30] } },
                          "left_arm": { "rotation": { "0": [0, 0, -30], "1": [0, 0, 30], "2": [0, 0, -30] } }
                        } },
                        "animation.allay.walk": { "loop": true, "bones": { "right_arm": { "rotation": [0, 0, 0] } } }
                      }
                    }
                    """,
                // the frog's croak is a one-shot its map idle loops - its
                // signature - and the idle.water name never matches the
                // idle selection (the fragment after the last dot is
                // "water"), exactly like the real samples
                "frog" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.frog.croak": { "animation_length": 3, "bones": { "croaking_body": { "scale": { "0.5417": [1.3, 2.1, 1.6], "2.875": [1.3, 2.1, 1.8] } } } },
                        "animation.frog.walk": { "loop": true, "bones": { "left_leg": { "rotation": [0, 0, 0] } } },
                        "animation.frog.idle.water": { "loop": true, "bones": { "body": { "rotation": { "1.625": [-10, 0, 0] } } } }
                      }
                    }
                    """,
                "axolotl" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.axolotl.idle_underwater": { "loop": true, "bones": { "left_gills": { "rotation": { "0": [0, 0, 12] } } } },
                        "animation.axolotl.walk": { "loop": true, "bones": { "left_leg": { "rotation": [0, 0, 0] } } }
                      }
                    }
                    """,
                "strider" => """
                    {
                      "format_version": "1.8.0",
                      "animations": {
                        "animation.strider.look_at_target.default": { "loop": true, "bones": { "body": { "rotation": ["query.target_x_rotation", "query.target_y_rotation", 0.0] } } },
                        "animation.strider.walk": { "loop": true, "bones": { "left_leg": { "rotation": ["Math.sin(query.modified_distance_moved * variable.speed * 0.5) * 114.592 * variable.animation_speed", 0, 0] } } },
                        "animation.strider.bristle_flow": { "loop": true, "bones": { "bristle1": { "rotation": [0, 0, "2.864789 * variable.bristle_range_mod * Math.sin(query.life_time * 20 * variable.bristle_speed_mod * -22.9183)"] } } }
                      }
                    }
                    """,
                _ => $$"""{ "format_version": "1.8.0", "animations": { "animation.{{mob}}.walk": { "loop": true, "bones": { "head": { "rotation": [0, 0, 0] } } } } }""",
            };

            // the family mob ships no animation file under its own name -
            // the merged document gathers its entries from the shared
            // skeleton-family files below
            if (mob != "bogged")
            {
                File.WriteAllText(Path.Combine(root, "animations", $"{mob}.animation.json"), animations);
            }

            // the strider ships no animation_controllers file at all - the
            // resolver must treat that as legal, not as a missing asset -
            // and neither does the bogged: the family mob's controllers
            // ride the shared skeleton-family files below, merged at
            // injection time
            if (mob is not ("strider" or "bogged"))
            {
            File.WriteAllText(Path.Combine(root, "animation_controllers", $"{mob}.animation_controllers.json"), $$"""
                {
                  "format_version": "1.10.0",
                  "animation_controllers": {
                    "controller.animation.{{mob}}.general": {
                      "initial_state": "default",
                      "states": {
                        "default": {
                          "animations": [ "{{mob}}_idle" ],
                          "transitions": [ { "walking": "variable.moving" } ]
                        },
                        "walking": {
                          "animations": [ "{{mob}}_walk" ],
                          "transitions": [ { "default": "!variable.moving" } ]
                        }
                      }
                    }
                  }
                }
                """);
            }

            // the wave-two render controllers select their skins through
            // queries the old client never receives - the variant arrays the
            // injector pins to the fixed skin, the strider's shaking
            // conditional; every wave-one mob's controller selects statically
            string renderControllerFile = mob switch
            {
                "frog" => """
                    {
                      "format_version": "1.8.0",
                      "render_controllers": {
                        "controller.render.frog": {
                          "arrays": {
                            "textures": {
                              "Array.skins": [ "Texture.temperate", "Texture.cold", "Texture.warm" ]
                            }
                          },
                          "geometry": "Geometry.default",
                          "part_visibility": [ { "croaking_body": "!query.is_eating_mob" } ],
                          "materials": [ { "*": "Material.default" } ],
                          "textures": [ "Array.skins[query.variant]" ]
                        }
                      }
                    }
                    """,
                "axolotl" => """
                    {
                      "format_version": "1.8.0",
                      "render_controllers": {
                        "controller.render.axolotl": {
                          "arrays": {
                            "textures": {
                              "Array.skins": [ "Texture.lucy", "Texture.cyan", "Texture.gold", "Texture.wild", "Texture.blue" ]
                            }
                          },
                          "geometry": "Geometry.default",
                          "materials": [
                            { "*": "Material.default" },
                            { "*arm": "Material.limbs" },
                            { "*leg": "Material.limbs" }
                          ],
                          "textures": [ "Array.skins[query.variant]" ]
                        }
                      }
                    }
                    """,
                "strider" => """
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
                    """,
                _ => "{}",
            };

            File.WriteAllText(Path.Combine(root, "render_controllers", $"{mob}.render_controllers.json"), renderControllerFile);
        }

        // the bogged ships no animation file under its own name either -
        // its references span the shared skeleton-family files the merged
        // animation document gathers from (the unreferenced base_pose
        // entry proves the merge copies only what the definition names)
        File.Delete(Path.Combine(root, "animations", "bogged.animation.json"));
        File.WriteAllText(Path.Combine(root, "animations", "humanoid.animation.json"), """
            {
              "format_version": "1.8.0",
              "animations": {
                "animation.humanoid.look_at_target.default": { "loop": true, "bones": { "head": { "rotation": [0, 0, 0] } } },
                "animation.humanoid.move": { "loop": true, "bones": { "body": { "rotation": [0, 0, 0] } } },
                "animation.humanoid.riding.body": { "loop": true, "bones": { "body": { "rotation": [0, 0, 0] } } },
                "animation.humanoid.base_pose": { "loop": true, "bones": { "body": { "rotation": [0, 0, 0] } } }
              }
            }
            """);
        File.WriteAllText(Path.Combine(root, "animations", "zombie.animation.json"), """
            {
              "format_version": "1.8.0",
              "animations": {
                "animation.zombie.swimming": { "loop": true, "bones": { "body": { "rotation": [0, 0, 0] } } }
              }
            }
            """);
        File.WriteAllText(Path.Combine(root, "animations", "skeleton.animation.json"), """
            {
              "format_version": "1.8.0",
              "animations": {
                "animation.skeleton.attack": { "loop": true, "bones": { "body": { "rotation": [0, 0, 0] } } }
              }
            }
            """);

        // the shared skeleton-family controllers the bogged's merged
        // controllers gather from: the humanoid move machine is
        // client-computable and rides through the rewrite unchanged, the
        // skeleton attack machine leans on a server-side query and takes
        // the rewritten idle cycle
        File.WriteAllText(Path.Combine(root, "animation_controllers", "humanoid.animation_controllers.json"), """
            {
              "format_version": "1.10.0",
              "animation_controllers": {
                "controller.animation.humanoid.move": {
                  "initial_state": "default",
                  "states": {
                    "default": {
                      "animations": [ "move" ],
                      "transitions": [ { "walking": "variable.moving" } ]
                    },
                    "walking": {
                      "animations": [ "move" ],
                      "transitions": [ { "default": "!variable.moving" } ]
                    }
                  }
                }
              }
            }
            """);
        File.WriteAllText(Path.Combine(root, "animation_controllers", "zombie.animation_controllers.json"), """
            {
              "format_version": "1.10.0",
              "animation_controllers": {
                "controller.animation.zombie.swimming": {
                  "initial_state": "default",
                  "states": {
                    "default": {
                      "animations": [ "swimming" ],
                      "transitions": [ { "swimming": "query.is_in_water" } ]
                    }
                  }
                }
              }
            }
            """);
        File.WriteAllText(Path.Combine(root, "animation_controllers", "skeleton.animation_controllers.json"), """
            {
              "format_version": "1.10.0",
              "animation_controllers": {
                "controller.animation.skeleton.attack": {
                  "initial_state": "default",
                  "states": {
                    "default": {
                      "animations": [ "skeleton_attack" ],
                      "transitions": [ { "attacking": "query.has_target" } ]
                    },
                    "attacking": {
                      "animations": [ "skeleton_attack" ],
                      "transitions": [ { "default": "!query.has_target" } ]
                    }
                  }
                }
              }
            }
            """);

        // the bogged's clothes overlay controller: the main body's own
        // (mob-named) controller must win the resolver's pick instead
        File.WriteAllText(Path.Combine(root, "render_controllers", "bogged_clothes.render_controllers.json"), """
            {
              "format_version": "1.8.0",
              "render_controllers": {
                "controller.render.bogged_clothes": {
                  "geometry": "Geometry.overlay",
                  "materials": [ { "*": "Material.overlay" } ],
                  "textures": [ "Texture.overlay" ]
                }
              }
            }
            """);
        File.WriteAllText(Path.Combine(root, "render_controllers", "bogged.render_controllers.json"), """
            {
              "format_version": "1.8.0",
              "render_controllers": {
                "controller.render.bogged": {
                  "geometry": "Geometry.default",
                  "materials": [ { "*": "Material.default" } ],
                  "textures": [ "Texture.default" ]
                }
              }
            }
            """);

        // the item icon sources the definition-driven items are copied from
        // (the music-licensed discs, the glow ink sac and the nether crystal
        // have no samples icon - the injector falls back to the repository's
        // staticdata-extras/item_icons for those)
        Directory.CreateDirectory(Path.Combine(root, "textures", "items"));
        foreach (string icon in new[]
                 {
                     "music_disc_relic", "goat_horn", "echo_shard", "recovery_compass_item", "amethyst_shard",
                     "glow_berries", "torchflower_seeds", "pitcher_pod", "netherite_scrap", "netherite_ingot",
                     "brush", "sniffer_egg",
                     "ender_pearl", "ender_eye", "chorus_fruit", "chorus_fruit_popped", "shulker_shell",
                     "armadillo_scute", "breeze_rod", "mace", "trial_key", "ominous_bottle", "resin_clump",
                     "copper_ingot", "ominous_trial_key",
                     "angler_pottery_sherd", "archer_pottery_sherd", "arms_up_pottery_sherd", "blade_pottery_sherd",
                     "brewer_pottery_sherd", "burn_pottery_sherd", "danger_pottery_sherd", "explorer_pottery_sherd",
                     "friend_pottery_sherd", "heart_pottery_sherd", "heartbreak_pottery_sherd", "howl_pottery_sherd",
                     "miner_pottery_sherd", "mourner_pottery_sherd", "plenty_pottery_sherd", "prize_pottery_sherd",
                     "sheaf_pottery_sherd", "shelter_pottery_sherd", "skull_pottery_sherd", "snort_pottery_sherd",
                 })
        {
            File.WriteAllText(Path.Combine(root, "textures", "items", $"{icon}.png"), $"{icon.Replace('_', '-')}-png");
        }

        // the suspicious sand block-texture stages (real PNGs - the injector
        // decodes and tiles them) plus the gold block the NE gold mound tiles
        string blocks = Path.Combine(root, "textures", "blocks");
        Directory.CreateDirectory(blocks);
        byte[] sandPng = Convert.FromBase64String(SandPngBase64);
        for (int stage = 0; stage < 4; stage++)
        {
            File.WriteAllBytes(Path.Combine(blocks, $"suspicious_sand_{stage}.png"), sandPng);
        }

        File.WriteAllBytes(Path.Combine(blocks, "gold_block.png"), sandPng);

        // the spawn-egg base the collection mobs' tinted egg icons come from
        File.WriteAllBytes(Path.Combine(root, "textures", "items", "egg.png"), sandPng);

        return root;
    }

    public static int ReadManifestPatch(string pack)
    {
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "manifest.json")))!;
        return manifest["header"]!["version"]![2]!.GetValue<int>();
    }

    public static void CopyDirectory(DirectoryInfo source, DirectoryInfo target)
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
}
