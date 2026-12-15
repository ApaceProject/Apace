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
    /// <summary>A minimal extracted genoa pack with the cow tappable to clone from.</summary>
    public static string WriteGenoaPackFixture(string dir)
    {
        string pack = Path.Combine(dir, "genoa-pack");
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

    /// <summary>A minimal bedrock-samples resource_pack folder for both mobs.</summary>
    public static string WriteSamplesFixture(string dir)
    {
        string root = Path.Combine(dir, "resource_pack");
        Directory.CreateDirectory(root);

        // sniffer + camel (the first wave), plus goat as a mob with no
        // tappable config
        foreach (string mob in new[] { "sniffer", "camel", "goat" })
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
            File.WriteAllText(Path.Combine(root, "render_controllers", $"{mob}.render_controllers.json"), "{}");
        }

        // the item icon sources the definition-driven items are copied from
        Directory.CreateDirectory(Path.Combine(root, "textures", "items"));
        File.WriteAllText(Path.Combine(root, "textures", "items", "torchflower_seeds.png"), "torchflower-seeds-png");
        File.WriteAllText(Path.Combine(root, "textures", "items", "sniffer_egg.png"), "sniffer-egg-png");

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
