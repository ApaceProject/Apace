// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Apace.ContentUpdate;

/// <summary>
/// Rewrites bedrock-samples animation controllers into a fully client-side
/// state machine (a "pseudo-brain"), so idle behaviors of mobs newer than the
/// frozen 0.33 client - the sniffer's sniffing, long sniffing, digging,
/// standing up and feeling happy - play on their own, driven only by time and
/// randomness. The samples gate those behaviors on server-side AI flags the
/// Apace bridge never sets (query.is_digging, query.is_searching,
/// query.timer_flag_1/2/3); this rewriter replaces every controller whose
/// Molang references a query outside the client-computable allow-list with a
/// two-state cycle:
///
///   default  --(query.life_time > variable.&lt;mob&gt;_&lt;behavior&gt;_at)--&gt;  behavior
///   behavior : plays the original behavior state's animations, re-arms
///              variable.&lt;mob&gt;_&lt;behavior&gt;_at in on_entry
///              (query.life_time + math.random(min, max)), and returns to
///              default when its animations are finished.
///
/// Controllers that use only client-computable queries (the sniffer's
/// general/walk/baby machines) pass through unchanged, deep-equal. The
/// format_version and the controller identifiers are always preserved.
///
/// Completion back to idle uses query.all_animations_finished (chosen over
/// the "!query.anim_time &gt;= 0" form and over the originals' server flags):
/// it exists throughout the 1.16 era and is proven on this exact frozen
/// client by the in-repo wooly_cow blink and shake controllers
/// (mce-resourcepack/mobs/cow/wooly_cow/wooly_cow.acon.json), which finish
/// their states the same way, while anim_time is reset by state blending and
/// its interaction with "!" precedence is easy to misread. Looping animations
/// never report finished - the idle behaviors targeted here (the sniffer's
/// set, the camel's stand_up) are one-shot.
///
/// Timer variables are named from the mob plus the controller, state or
/// animation names and always land in the fixed vocabulary of
/// <see cref="Behaviors"/> plus the generic "idle" fallback, so
/// <see cref="PreAnimationFor"/> can enumerate every variable the rewritten
/// controllers will use from the mob id alone. Controllers matching no known
/// fragment (the camel's general machine) share the generic timer variable,
/// which makes two such controllers alternate instead of stacking.
/// </summary>
public static class AnimationControllerRewriter
{
    /// <summary>
    /// The queries the 1.16-era client can compute on its own - movement,
    /// position and age data it tracks locally. Everything else the samples
    /// use (is_digging, is_searching, timer_flag_N, is_sitting,
    /// has_dash_cooldown, ...) is set by server-side behavior packs the
    /// Apace bridge never runs, so a controller referencing it is rewritten.
    /// all_animations_finished completes the list: it is client-computable
    /// (the wooly_cow controllers shipped to the same 0.33 client rely on it)
    /// and the rewritten cycles complete on it themselves.
    /// </summary>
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

    private static readonly Regex QueryRegex = new("query\\.([A-Za-z0-9_]+)", RegexOptions.Compiled);

    /// <summary>An idle-behavior cycle: its timer variable name and its pace.</summary>
    private sealed record Behavior(string Name, int MinSeconds, int MaxSeconds, string Fragment);

    /// <summary>
    /// The idle-behavior vocabulary, in fragment-matching order: long_sniff
    /// must be matched before the plain sniff fragment, or the sniffer's
    /// long_sniff machine would be paced like a short sniff. Paces are
    /// seconds between idle behaviors; search has no pace prescribed by the
    /// design, so it sits between long_sniff and dig (in the real sniffer
    /// AI, searching precedes digging). The wave-two additions: croak - the
    /// frog's croaking machine, its throat-pump animation a one-shot the
    /// cycle can complete on.
    /// </summary>
    private static readonly Behavior[] Behaviors =
    [
        new("long_sniff", 30, 80, "long_sniff"),
        new("sniffsniff", 6, 14, "sniff"),
        new("search", 25, 70, "search"),
        new("dig", 45, 120, "dig"),
        new("stand_up", 60, 150, "stand"),
        new("feeling_happy", 90, 180, "happy"),
        new("croak", 10, 30, "croak"),
    ];

    /// <summary>
    /// The generic cycle for controllers that match no known behavior
    /// fragment: an idle behavior every 20-60s (the default pace).
    /// </summary>
    private const string FallbackBehavior = "idle";
    private const int FallbackMinSeconds = 20;
    private const int FallbackMaxSeconds = 60;

    // relaxed escaping: the rewritten controllers keep the samples' own
    // Molang punctuation (>, +) as literal characters instead of the JSON
    // \u003E/\u002B escapes the default encoder would emit - the escapes
    // parse identically, but the output stays diffable against the source
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Rewrites a bedrock-samples animation_controllers document for the
    /// given mob. The format_version and the controller identifiers are
    /// preserved; controllers whose Molang references queries the client
    /// cannot compute are replaced by timer-driven idle cycles, and
    /// everything else is returned unchanged (deep-equal). Pair with
    /// <see cref="PreAnimationFor"/> to first-run-initialize every timer
    /// variable the rewritten output references.
    /// </summary>
    public static string Rewrite(string controllersJson, string mob)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mob);
        string id = Sanitize(mob);

        if (JsonNode.Parse(controllersJson) is not JsonObject root)
        {
            throw new JsonException("The animation controllers document is not a JSON object.");
        }

        if (root["animation_controllers"] is not JsonObject controllers)
        {
            return root.ToJsonString(JsonOptions);
        }

        foreach (KeyValuePair<string, JsonNode?> controller in controllers)
        {
            if (controller.Value is not JsonObject machine || machine["states"] is not JsonObject states)
            {
                continue;
            }

            // a controller passes through only when every state's Molang
            // (transition conditions, animation blend values,
            // on_entry/on_exit lines) sticks to client-computable queries
            if (!states.Select(pair => pair.Value).OfType<JsonObject>().All(StateIsClientComputable))
            {
                RewriteController(machine, states, controller.Key, id);
            }
        }

        return root.ToJsonString(JsonOptions);
    }

    /// <summary>
    /// The Molang pre_animation lines that first-run-initialize every timer
    /// variable the rewritten controllers use - one line per variable, joined
    /// with newlines. The "?? (query.life_time + math.random(...))" arm only
    /// evaluates while the variable is still unset (the first frame);
    /// afterwards the controllers re-arm it themselves in on_entry. The
    /// caller drops the result into description.scripts.pre_animation (an
    /// array with one element, or appended to the existing lines).
    /// </summary>
    public static string PreAnimationFor(string mob)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mob);
        string id = Sanitize(mob);

        return string.Join(
            "\n",
            Behaviors.Select(behavior => ArmLine(id, behavior.Name, behavior.MinSeconds, behavior.MaxSeconds))
                .Append(ArmLine(id, FallbackBehavior, FallbackMinSeconds, FallbackMaxSeconds)));
    }

    private static string ArmLine(string mob, string behavior, int minSeconds, int maxSeconds)
    {
        string name = $"variable.{mob}_{behavior}_at";
        return $"{name} = {name} ?? (query.life_time + math.random({minSeconds}, {maxSeconds}));";
    }

    /// <summary>
    /// Replaces one controller's state machine with the pseudo-brain cycle,
    /// mutating the machine in place so the caller's enumeration over the
    /// controllers object stays untouched.
    /// </summary>
    private static void RewriteController(JsonObject machine, JsonObject states, string controllerId, string mob)
    {
        string idleName = "default";
        if (machine["initial_state"] is JsonValue initial && initial.TryGetValue<string>(out string? declared)
            && declared is not null && states.ContainsKey(declared))
        {
            idleName = declared;
        }

        JsonObject? originalIdle = states[idleName] as JsonObject;
        (string SourceName, JsonObject Source) = FindBehaviorState(states, idleName, controllerId);
        string behavior = ResolveBehavior(controllerId, Source, SourceName);

        // a controller whose initial state is named like the behavior (an
        // initial "idle" state against the idle fallback) would collapse the
        // two new states into one - keep them distinct
        if (idleName == behavior)
        {
            idleName = "default";
        }

        (int MinSeconds, int MaxSeconds) = DurationFor(behavior);
        string variable = $"variable.{mob}_{behavior}_at";

        var idleState = new JsonObject
        {
            ["transitions"] = new JsonArray(new JsonObject
            {
                [behavior] = $"query.life_time > {variable}",
            }),
        };
        CopyBlendTransition(originalIdle, idleState);

        var behaviorState = new JsonObject();
        if (CopyAnimations(Source["animations"]) is { } animations)
        {
            behaviorState["animations"] = animations;
        }

        behaviorState["on_entry"] = new JsonArray($"{variable} = query.life_time + math.random({MinSeconds}, {MaxSeconds});");
        behaviorState["transitions"] = new JsonArray(new JsonObject
        {
            [idleName] = "query.all_animations_finished",
        });
        CopyBlendTransition(Source, behaviorState);

        machine["initial_state"] = idleName;
        machine["states"] = new JsonObject
        {
            [idleName] = idleState,
            [behavior] = behaviorState,
        };
    }

    /// <summary>
    /// Picks which original state supplies the behavior state's animations,
    /// in order of preference: the state named after the controller (the
    /// samples' pattern - controller.animation.sniffer.dig has a "dig"
    /// state), then a state named after a known behavior fragment (keeps
    /// multi-state machines like the camel's general controller on a real
    /// idle behavior instead of its walk animation), then a state named
    /// like an idle (the frog's general machine - a machine whose
    /// animations all loop never reports finished, so the cycle parks on
    /// whatever the behavior state plays, and parking on the frog's
    /// idling_water beats parking on its walk-in-place), then the first
    /// state that declares animations, then the first state at all.
    /// </summary>
    private static (string Name, JsonObject State) FindBehaviorState(JsonObject states, string idleName, string controllerId)
    {
        string suffix = controllerId[(controllerId.LastIndexOf('.') + 1)..];
        var candidates = states
            .Where(pair => pair.Key != idleName && pair.Value is JsonObject)
            .Select(pair => (Name: pair.Key, State: (JsonObject)pair.Value!))
            .ToList();

        (string Name, JsonObject State) match = candidates.FirstOrDefault(entry => entry.Name == suffix);
        if (match.Name is not null)
        {
            return match;
        }

        match = candidates.FirstOrDefault(entry => BehaviorFrom(entry.Name) is not null);
        if (match.Name is not null)
        {
            return match;
        }

        match = candidates.FirstOrDefault(entry => entry.Name.Contains("idle", StringComparison.Ordinal)
            || entry.Name.Contains("idling", StringComparison.Ordinal));
        if (match.Name is not null)
        {
            return match;
        }

        match = candidates.FirstOrDefault(entry => entry.State["animations"] is not null);
        if (match.Name is not null)
        {
            return match;
        }

        match = candidates.FirstOrDefault();
        if (match.Name is not null)
        {
            return match;
        }

        // no non-initial state at all - the initial state itself is the
        // behavior source
        return (idleName, states[idleName] as JsonObject ?? new JsonObject());
    }

    /// <summary>
    /// Names the pseudo-brain behavior from the controller id's own segment,
    /// the chosen original state's name, or that state's animation short
    /// names - in that order - falling back to the generic idle cycle. The
    /// name selects the timer variable (variable.&lt;mob&gt;_&lt;behavior&gt;_at), so
    /// it must stay inside the vocabulary <see cref="PreAnimationFor"/>
    /// enumerates.
    /// </summary>
    private static string ResolveBehavior(string controllerId, JsonObject sourceState, string sourceStateName)
    {
        if (BehaviorFrom(controllerId[(controllerId.LastIndexOf('.') + 1)..]) is { } byController)
        {
            return byController.Name;
        }

        if (BehaviorFrom(sourceStateName) is { } byState)
        {
            return byState.Name;
        }

        if (sourceState["animations"] is JsonArray animations)
        {
            foreach (JsonNode? entry in animations)
            {
                string? shortName = null;
                if (entry is JsonValue value && value.TryGetValue<string>(out string? name))
                {
                    shortName = name;
                }
                else if (entry is JsonObject blend)
                {
                    shortName = blend.Select(pair => pair.Key).FirstOrDefault();
                }

                if (shortName is not null && BehaviorFrom(shortName) is { } byAnimation)
                {
                    return byAnimation.Name;
                }
            }
        }

        return FallbackBehavior;
    }

    /// <summary>Matches a controller/state/animation name against the known behavior fragments.</summary>
    private static Behavior? BehaviorFrom(string name)
    {
        string lowered = name.ToLowerInvariant();
        return Behaviors.FirstOrDefault(behavior => lowered.Contains(behavior.Fragment, StringComparison.Ordinal));
    }

    private static (int MinSeconds, int MaxSeconds) DurationFor(string behavior)
    {
        return Behaviors.FirstOrDefault(candidate => candidate.Name == behavior) is { } known
            ? (known.MinSeconds, known.MaxSeconds)
            : (FallbackMinSeconds, FallbackMaxSeconds);
    }

    /// <summary>
    /// True when every Molang expression in the state (transition
    /// conditions, animation blend values, on_entry/on_exit lines) uses only
    /// client-computable queries.
    /// </summary>
    private static bool StateIsClientComputable(JsonObject state)
    {
        if (state["transitions"] is JsonArray transitions)
        {
            foreach (JsonNode? transition in transitions)
            {
                if (transition is JsonObject pair)
                {
                    foreach (KeyValuePair<string, JsonNode?> condition in pair)
                    {
                        if (HasForbiddenQuery(condition.Value))
                        {
                            return false;
                        }
                    }
                }
            }
        }

        if (state["animations"] is JsonArray animations)
        {
            foreach (JsonNode? entry in animations)
            {
                if (entry is JsonObject blend)
                {
                    foreach (KeyValuePair<string, JsonNode?> expression in blend)
                    {
                        if (HasForbiddenQuery(expression.Value))
                        {
                            return false;
                        }
                    }
                }
            }
        }

        foreach (string script in new[] { "on_entry", "on_exit" })
        {
            if (state[script] is JsonArray lines)
            {
                foreach (JsonNode? line in lines)
                {
                    if (HasForbiddenQuery(line))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool HasForbiddenQuery(JsonNode? expression)
    {
        if (expression is not JsonValue value || !value.TryGetValue<string>(out string? molang))
        {
            return false;
        }

        return !IsClientComputable(molang);
    }

    /// <summary>
    /// True when a Molang line only calls queries the 1.16-era client can
    /// compute on its own - the pre_animation lines the entity definitions
    /// keep when a controller-less mob's own scripts survive adaptation
    /// (the strider's bristle and walk variables).
    /// </summary>
    public static bool IsClientComputable(string molang)
    {
        foreach (Match match in QueryRegex.Matches(molang))
        {
            if (!ClientComputableQueries.Contains(match.Groups[1].Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Deep-copies a state's animations mapping, replacing blend expressions
    /// that depend on server-side queries with 1 (play at full weight): idle
    /// display must not stall on flags the client never receives.
    /// </summary>
    private static JsonArray? CopyAnimations(JsonNode? animations)
    {
        if (animations is not JsonArray original)
        {
            return null;
        }

        JsonArray copy = (JsonArray)original.DeepClone();
        foreach (JsonNode? entry in copy)
        {
            if (entry is not JsonObject blend)
            {
                continue; // a bare string is an animation short name, not Molang
            }

            foreach (string key in blend.Where(pair => HasForbiddenQuery(pair.Value)).Select(pair => pair.Key).ToArray())
            {
                blend[key] = "1";
            }
        }

        return copy;
    }

    /// <summary>Carries a state's blend_transition over to its replacement.</summary>
    private static void CopyBlendTransition(JsonObject? from, JsonObject to)
    {
        if (from?["blend_transition"] is JsonNode blend)
        {
            to["blend_transition"] = blend.DeepClone();
        }
    }

    /// <summary>Makes an id safe to embed in a Molang variable name.</summary>
    private static string Sanitize(string name)
    {
        StringBuilder builder = new();
        foreach (char c in name)
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return builder.ToString();
    }
}
