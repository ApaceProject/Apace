// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Apace.ContentUpdate;

namespace Apace.Tests;

// The animation controller pseudo-brain tests. The sniffer fixture is an
// inline trim of the real bedrock-samples controllers (general/walk/baby
// are the client-computable machines that must pass through unchanged;
// sniffsniff/long_sniff/dig are the server-gated behavior machines), kept
// in the file so the tests need no external fixtures. The camel fixture is
// the real camel controllers with their different shape (a multi-state
// general machine and a trivial idle machine) and proves the rewriter is
// generic over the mob. The env-gated test at the bottom runs against the
// full real sniffer file when APACE_BEDROCK_SAMPLES points at a
// bedrock-samples checkout (its root or its resource_pack folder); it is a
// no-op when the variable is unset.
public sealed class AnimationRewriterTests
{
    // trimmed from bedrock-samples/resource_pack/animation_controllers/
    // sniffer.animation_controllers.json - baby/general/walk plus the
    // sniffsniff/long_sniff/dig behavior machines, copied verbatim
    private const string SnifferControllers =
"""
{
  "format_version" : "1.10.0",
  "animation_controllers": {
    "controller.animation.sniffer.baby": {
      "initial_state": "default",
      "states": {
        "default": {
          "animations": [
            {
              "baby_transform": "query.is_baby"
            }
          ]
        }
      }
    },
    "controller.animation.sniffer.general": {
      "initial_state": "default",
      "states": {
        "default": {
          "animations": [
            "look_at_target"
          ]
        }
      }
    },
    "controller.animation.sniffer.walk": {
      "initial_state": "default",
      "states": {
        "default": {
          "transitions": [
            {
              "walking": "query.modified_move_speed"
            }
          ],
          "blend_transition": 0.2
        },
        "walking": {
          "animations": [
            {
              "walk": "variable.moving"
            }
          ],
          "transitions": [
            {
              "default": "query.modified_move_speed < 0"
            }
          ],
          "blend_transition": 0.2
        }
      }
    },
    "controller.animation.sniffer.sniffsniff": {
      "initial_state": "default",
      "states": {
        "default": {
          "transitions": [
            {
              "sniffsniff": "query.modified_move_speed > 0.005 && !query.is_searching && !query.is_digging && !query.timer_flag_1 && !query.timer_flag_2"
            }
          ],
          "blend_transition": 0.2
        },
        "sniffsniff": {
          "animations": [ "sniffsniff" ],
          "transitions": [
            {
              "default": "query.modified_move_speed < 0.005"
            }
          ],
          "blend_transition": 0.2
        }
      }
    },
    "controller.animation.sniffer.long_sniff": {
      "initial_state": "default",
      "states": {
        "default": {
          "transitions": [
            {
              "long_sniff": "query.timer_flag_1"
            }
          ],
          "blend_transition": 0.2
        },
        "long_sniff": {
          "animations": [ "long_sniff" ],
          "transitions": [
            {
              "default": "!query.timer_flag_1"
            }
          ],
          "blend_transition": 0.2
        }
      }
    },
    "controller.animation.sniffer.dig": {
      "initial_state": "default",
      "states": {
        "default": {
          "transitions": [
            {
              "dig": "query.is_digging"
            }
          ],
          "blend_transition": 0.2
        },
        "dig": {
          "animations": [ "dig" ],
          "transitions": [
            {
              "default": "!query.is_digging"
            }
          ],
          "blend_transition": 0.2
        }
      }
    }
  }
}
""";

    // the real bedrock-samples camel controllers, verbatim: a multi-state
    // general machine gated on server flags and a trivial idle machine
    private const string CamelControllers =
"""
{
  "format_version" : "1.10.0",
  "animation_controllers": {
    "controller.animation.camel.general": {
      "initial_state": "default",
      "states": {
        "default": {
          "transitions": [
            { "idling": "!query.is_sitting" },
            { "sitting": "query.is_sitting" }
          ],
          "blend_transition": 0.0
        },
        "idling": {
          "transitions": [
            { "moving": "variable.moving" },
            { "sit_down": "query.is_sitting" },
            { "dashing": "query.has_dash_cooldown && !query.is_on_ground && !query.is_in_water && !query.is_in_lava && !query.is_riding" }
          ],
          "blend_transition": 0.5
        },
        "moving": {
          "animations": [
            { "moving": "math.min(1.0, math.lerp(0.4, 1.25, query.modified_move_speed))" }
          ],
          "transitions": [
            { "idling": "!variable.moving" },
            { "sit_down": "query.is_sitting" },
            { "dashing": "query.has_dash_cooldown && !query.is_on_ground && !query.is_in_water && !query.is_in_lava && !query.is_riding" }
          ],
          "blend_transition": 0.2
        },
        "sitting": {
          "animations": [ "sitting" ],
          "transitions": [
            { "stand_up": "!query.is_sitting" }
          ],
          "blend_transition": 0.5
        },
        "sit_down": {
          "animations": [ "sit_down" ],
          "transitions": [
            { "stand_up": "!query.is_sitting" }
          ],
          "blend_transition": 0.5
        },
        "stand_up": {
          "animations": [ "stand_up" ],
          "transitions": [
            { "sit_down": "query.is_sitting" },
            { "idling": "query.all_animations_finished" },
            { "moving": "variable.moving" }
          ],
          "blend_transition": 0.5
        },
        "dashing": {
          "animations": [ "dashing", "dashing_sound" ],
          "transitions": [
            { "idling": "(query.is_on_ground || query.is_in_water || query.is_in_lava || query.is_riding) && !variable.moving" },
            { "moving": "(query.is_on_ground || query.is_in_water || query.is_in_lava || query.is_riding) && variable.moving" }
          ],
          "blend_transition": 0.5
        }
      }
    },
    "controller.animation.camel.idle": {
      "initial_state": "idling",
      "states": {
        "idling": {
          "animations": [ "idle" ]
        }
      }
    }
  }
}
""";

    // the client-computable allow-list the rewriter honors, plus the
    // completion query the rewritten states themselves use
    private static readonly HashSet<string> ClientComputableQueries = new(StringComparer.Ordinal)
    {
        "modified_move_speed",
        "life_time",
        "is_baby",
        "head_x_rotation",
        "head_y_rotation",
        "body_x_rotation",
        "body_y_rotation",
        "is_moving",
        "on_ground",
        "modified_distance_moved",
        "vertical_speed",
        "ground_speed",
        "all_animations_finished",
    };

    private static JsonObject ControllersOf(string json)
    {
        return JsonNode.Parse(json)!["animation_controllers"]!.AsObject();
    }

    [Fact]
    public void KeepsFormatVersionAndControllerIdentifiers()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(SnifferControllers, "sniffer");

        Assert.Equal("1.10.0", JsonNode.Parse(rewritten)!["format_version"]!.GetValue<string>());
        Assert.Equal(
            ControllersOf(SnifferControllers).Select(pair => pair.Key),
            ControllersOf(rewritten).Select(pair => pair.Key));
    }

    [Fact]
    public void PassesClientComputableControllersThroughUnchanged()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(SnifferControllers, "sniffer");

        foreach (string id in new[]
                 {
                     "controller.animation.sniffer.baby",
                     "controller.animation.sniffer.general",
                     "controller.animation.sniffer.walk",
                 })
        {
            Assert.True(
                JsonNode.DeepEquals(ControllersOf(SnifferControllers)[id], ControllersOf(rewritten)[id]),
                $"{id} must pass through deep-equal");
        }
    }

    [Fact]
    public void ReplacesServerGatedBehaviorsWithTimerDrivenCycles()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(SnifferControllers, "sniffer");

        foreach ((string behavior, string animation, int min, int max) in new (string, string, int, int)[]
                 {
                     ("sniffsniff", "sniffsniff", 6, 14),
                     ("long_sniff", "long_sniff", 30, 80),
                     ("dig", "dig", 45, 120),
                 })
        {
            JsonObject machine = ControllersOf(rewritten)[$"controller.animation.sniffer.{behavior}"]!.AsObject();
            Assert.Equal("default", machine["initial_state"]!.GetValue<string>());

            JsonObject states = machine["states"]!.AsObject();
            Assert.Equal(
                $"query.life_time > variable.sniffer_{behavior}_at",
                states["default"]!["transitions"]![0]![behavior]!.GetValue<string>());

            JsonObject behaviorState = states[behavior]!.AsObject();
            Assert.Equal(
                new[] { $"variable.sniffer_{behavior}_at = query.life_time + math.random({min}, {max});" },
                behaviorState["on_entry"]!.AsArray().Select(line => line!.GetValue<string>()));
            Assert.Equal(
                "query.all_animations_finished",
                behaviorState["transitions"]![0]!["default"]!.GetValue<string>());
            Assert.Equal(
                new[] { animation },
                behaviorState["animations"]!.AsArray().Select(entry => entry!.GetValue<string>()));
            Assert.Equal(0.2, behaviorState["blend_transition"]!.GetValue<double>());
        }
    }

    [Fact]
    public void RemovesEveryServerDrivenQuery()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(SnifferControllers, "sniffer");

        foreach (string forbidden in new[] { "is_digging", "is_searching", "timer_flag" })
        {
            Assert.DoesNotContain(forbidden, rewritten, StringComparison.Ordinal);
        }

        // every query that survives is client-computable
        foreach (Match match in Regex.Matches(rewritten, @"query\.([A-Za-z0-9_]+)"))
        {
            Assert.Contains(match.Groups[1].Value, ClientComputableQueries);
        }
    }

    [Fact]
    public void PreAnimationInitializesEveryControllerVariable()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(SnifferControllers, "sniffer");
        string preAnimation = AnimationControllerRewriter.PreAnimationFor("sniffer");

        // the full first-run initialization set, one line per variable
        Assert.Equal(
            string.Join("\n", new[]
            {
                "variable.sniffer_long_sniff_at = variable.sniffer_long_sniff_at ?? (query.life_time + math.random(30, 80));",
                "variable.sniffer_sniffsniff_at = variable.sniffer_sniffsniff_at ?? (query.life_time + math.random(6, 14));",
                "variable.sniffer_search_at = variable.sniffer_search_at ?? (query.life_time + math.random(25, 70));",
                "variable.sniffer_dig_at = variable.sniffer_dig_at ?? (query.life_time + math.random(45, 120));",
                "variable.sniffer_stand_up_at = variable.sniffer_stand_up_at ?? (query.life_time + math.random(60, 150));",
                "variable.sniffer_feeling_happy_at = variable.sniffer_feeling_happy_at ?? (query.life_time + math.random(90, 180));",
                "variable.sniffer_idle_at = variable.sniffer_idle_at ?? (query.life_time + math.random(20, 60));",
            }),
            preAnimation);

        // every variable the rewritten controllers reference is initialized
        foreach (Match match in Regex.Matches(rewritten, @"variable\.sniffer_[A-Za-z0-9_]+"))
        {
            Assert.Contains($"{match.Value} =", preAnimation);
        }
    }

    [Fact]
    public void RewritesCamelShapedControllersWithoutSnifferArtifacts()
    {
        string rewritten = AnimationControllerRewriter.Rewrite(CamelControllers, "camel");

        Assert.Equal("1.10.0", JsonNode.Parse(rewritten)!["format_version"]!.GetValue<string>());
        Assert.Equal(
            ControllersOf(CamelControllers).Select(pair => pair.Key),
            ControllersOf(rewritten).Select(pair => pair.Key));

        // the trivial idle machine is fully client-computable - unchanged
        Assert.True(
            JsonNode.DeepEquals(
                ControllersOf(CamelControllers)["controller.animation.camel.idle"],
                ControllersOf(rewritten)["controller.animation.camel.idle"]));

        // the general machine is server-gated (is_sitting, dash cooldown,
        // riding...) and becomes a timed cycle on its stand_up idle
        // behavior, with camel-named variables
        JsonObject states = ControllersOf(rewritten)["controller.animation.camel.general"]!["states"]!.AsObject();
        Assert.Equal(
            "query.life_time > variable.camel_stand_up_at",
            states["default"]!["transitions"]![0]!["stand_up"]!.GetValue<string>());
        Assert.Equal(
            new[] { "variable.camel_stand_up_at = query.life_time + math.random(60, 150);" },
            states["stand_up"]!["on_entry"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal(
            new[] { "stand_up" },
            states["stand_up"]!["animations"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Equal(
            "query.all_animations_finished",
            states["stand_up"]!["transitions"]![0]!["default"]!.GetValue<string>());

        // no sniffer artifacts, no server-driven queries survive
        Assert.DoesNotContain("sniffer", rewritten, StringComparison.Ordinal);
        foreach (string forbidden in new[]
                 {
                     "is_sitting", "has_dash_cooldown", "is_on_ground",
                     "is_in_water", "is_in_lava", "is_riding",
                 })
        {
            Assert.DoesNotContain(forbidden, rewritten, StringComparison.Ordinal);
        }

        // every variable the rewritten controllers use is pre-initialized
        string preAnimation = AnimationControllerRewriter.PreAnimationFor("camel");
        foreach (Match match in Regex.Matches(rewritten, @"variable\.camel_[A-Za-z0-9_]+"))
        {
            Assert.Contains($"{match.Value} =", preAnimation);
        }
    }

    [Fact]
    public void RewritesTheRealSnifferControllersFromBedrockSamples()
    {
        string? samples = Environment.GetEnvironmentVariable("APACE_BEDROCK_SAMPLES");
        if (string.IsNullOrEmpty(samples))
        {
            return; // no samples checkout configured - no-op
        }

        string path = Path.Combine(samples, "resource_pack", "animation_controllers", "sniffer.animation_controllers.json");
        if (!File.Exists(path))
        {
            path = Path.Combine(samples, "animation_controllers", "sniffer.animation_controllers.json");
        }

        Assert.True(
            File.Exists(path),
            $"APACE_BEDROCK_SAMPLES ({samples}) has no sniffer.animation_controllers.json");

        string json = File.ReadAllText(path);
        string rewritten = AnimationControllerRewriter.Rewrite(json, "sniffer");

        // the full sniffer set: every controller id preserved
        Assert.Equal(
            ControllersOf(json).Select(pair => pair.Key),
            ControllersOf(rewritten).Select(pair => pair.Key));

        // walk and general survive unchanged (and baby with them)
        foreach (string id in new[]
                 {
                     "controller.animation.sniffer.walk",
                     "controller.animation.sniffer.general",
                     "controller.animation.sniffer.baby",
                 })
        {
            Assert.True(
                JsonNode.DeepEquals(ControllersOf(json)[id], ControllersOf(rewritten)[id]),
                $"{id} must survive the rewrite unchanged");
        }

        // every server-driven query is gone
        foreach (string forbidden in new[]
                 {
                     "is_digging", "is_searching", "timer_flag",
                     "is_feeling_happy", "is_standing_up",
                 })
        {
            Assert.DoesNotContain(forbidden, rewritten, StringComparison.Ordinal);
        }

        foreach (Match match in Regex.Matches(rewritten, @"query\.([A-Za-z0-9_]+)"))
        {
            Assert.Contains(match.Groups[1].Value, ClientComputableQueries);
        }

        // every idle behavior is now a timer-driven cycle at its pace
        foreach ((string behavior, int min, int max) in new (string, int, int)[]
                 {
                     ("sniffsniff", 6, 14),
                     ("long_sniff", 30, 80),
                     ("search", 25, 70),
                     ("dig", 45, 120),
                     ("stand_up", 60, 150),
                     ("feeling_happy", 90, 180),
                 })
        {
            Assert.Contains(
                $"variable.sniffer_{behavior}_at = query.life_time + math.random({min}, {max});",
                rewritten,
                StringComparison.Ordinal);
        }

        // every variable the rewritten controllers reference is initialized
        string preAnimation = AnimationControllerRewriter.PreAnimationFor("sniffer");
        foreach (Match match in Regex.Matches(rewritten, @"variable\.sniffer_[A-Za-z0-9_]+"))
        {
            Assert.Contains($"{match.Value} =", preAnimation);
        }
    }
}
