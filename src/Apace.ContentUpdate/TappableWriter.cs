// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apace.ContentUpdate;

/// <summary>
/// Writes the tappable spawn pool entries for a <see cref="ContentDefinition"/>'s
/// mobs: <c>&lt;staticdata&gt;/tappables/modern/&lt;id&gt;_tappable_map.json</c>
/// in the same format the tappables pool loader reads. Mobs without a
/// <see cref="MobDefinition.Tappable"/> stay out of the pool. The files are
/// pure definition data: they are (re)written on every injection, so the
/// pool always mirrors content-update.json, and no generated files need to
/// ship in the repository.
/// </summary>
public static class TappableWriter
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Writes a pool entry for every mob of the definition that has a
    /// tappable config, and for every block tappable, plus the golden
    /// tappables' marker entry (never spawned as-is: the generator rolls it
    /// as a modifier over a regular spawn) - and rewrites the SERVED
    /// classic pool configs of the vanilla collection mobs so their own egg
    /// rides every tap award.
    /// </summary>
    public static void WriteAll(ContentDefinition definition, string tappablesDir)
    {
        foreach (MobDefinition mob in definition.Mobs)
        {
            if (mob.Tappable is { } tappable)
            {
                // the mob's own egg rides every tap award when it collects.
                // The operator's saved definition may predate the eggs (the
                // merge heal preserves drop sets verbatim by design - the
                // hand-customized camel keeps its table), so the WRITER pins
                // the egg here, idempotently: whatever the stored definition
                // says, the served pool never ships an egg-less collection
                // mob (17.12 field report: "tadpoles don't drop tadpoles" -
                // the stale on-disk table rolled without the egg forever).
                tappable = mob.Collection is null
                    ? tappable
                    : WithOwnCollectionEgg(mob.Id, tappable);
                Write(mob.Id, tappable, tappablesDir, mob.Terrain, mob.BiomeWeights, mob.SeasonWeights);
            }
        }

        foreach (BlockTappableDefinition tappable in definition.Tappables)
        {
            Write(tappable.Id, tappable.Tappable, tappablesDir, tappable.Terrain);
        }

        if (definition.Golden is { } golden)
        {
            WriteGolden(golden, tappablesDir);
        }

        WriteVanillaCollectionEggs(definition.VanillaCollections, tappablesDir);
    }

    /// <summary>
    /// Writes <paramref name="tappablesDir"/>/modern/&lt;mob&gt;_tappable_map.json
    /// from the tappable config - overwrite, idempotent. The mob's terrain
    /// requirement lands in the entry ("water", "lava", "any" or "land")
    /// so the generator can place the tappable on matching ground, and the
    /// optional biome/season weight maps ride along so the generator can
    /// prefer the right ground at the right time of year.
    /// </summary>
    public static void Write(string mob, TappableDefinition tappable, string tappablesDir, string terrain = "land",
        IReadOnlyDictionary<string, int>? biomeWeights = null, IReadOnlyDictionary<string, int>? seasonWeights = null)
    {
        string modernDir = Path.Combine(tappablesDir, "modern");
        Directory.CreateDirectory(modernDir);
        File.WriteAllText(
            Path.Combine(modernDir, $"{mob}_tappable_map.json"),
            JsonSerializer.Serialize(
                new TappableConfig(
                    $"genoa:{mob}_tappable_map",
                    tappable.DropSets,
                    tappable.ItemCounts,
                    terrain,
                    null,
                    biomeWeights is null ? null : new Dictionary<string, int>(biomeWeights),
                    seasonWeights is null ? null : new Dictionary<string, int>(seasonWeights)),
                Json));
    }

    /// <summary>
    /// Appends the mob's own collection egg to every drop set (and its 1-1
    /// stack to the counts table), mirroring what the built-in defaults'
    /// WithCollection does for a fresh definition - idempotent: a table
    /// that already carries the egg in every set passes through unchanged.
    /// </summary>
    private static TappableDefinition WithOwnCollectionEgg(string mob, TappableDefinition tappable)
    {
        string egg = ContentInjector.ItemUuid(mob);
        bool missing = !tappable.ItemCounts.ContainsKey(egg)
            || tappable.DropSets.Any(set => !set.Items.Contains(egg));
        if (!missing)
        {
            return tappable;
        }

        return tappable with
        {
            DropSets = [.. tappable.DropSets.Select(set => set with { Items = [.. set.Items, egg] })],
            ItemCounts = new Dictionary<string, TappableItemCount>(tappable.ItemCounts) { [egg] = new TappableItemCount(1, 1) },
        };
    }

    // the wire record of a tappable pool entry - written camelCase exactly
    // like the hand-maintained tappables JSONs the loader already reads; the
    // optional terrain tells the generator where the tappable may spawn
    // (absent = the loader's own defaults, e.g. the squid on water), the
    // optional chance carries the golden marker's per-mille roll, and the
    // optional weight maps bias the spawn toward biomes and seasons
    private sealed record TappableConfig(
        string Icon,
        IReadOnlyList<TappableDropSet> DropSets,
        Dictionary<string, TappableItemCount> ItemCounts,
        string? Terrain,
        int? Chance,
        IReadOnlyDictionary<string, int>? BiomeWeights,
        IReadOnlyDictionary<string, int>? SeasonWeights
    );

    /// <summary>
    /// Writes the golden tappables' marker entry - <paramref name="tappablesDir"/>
    /// /golden_tappable_map.json with the reserved icon <c>genoa:golden</c>,
    /// the jackpot drop table and the chance field the generator rolls.
    /// The entry sits in the classic pool directory (not modern/) so it is
    /// always loaded; the generator never picks it as a spawn of its own.
    /// </summary>
    public static void WriteGolden(GoldenTappablesDefinition golden, string tappablesDir)
    {
        File.WriteAllText(
            Path.Combine(tappablesDir, "golden_tappable_map.json"),
            JsonSerializer.Serialize(
                new TappableConfig("genoa:golden", golden.DropSets, golden.ItemCounts, null, golden.ChancePerMille, null, null),
                Json));
    }

    /// <summary>
    /// Rewrites the SERVED classic pool configs of the vanilla collection
    /// mobs (<c>&lt;id&gt;_tappable_map.json</c> in the tappables directory, not
    /// the staticdata submodule the deployment copies them from): the mob's
    /// own egg (its deterministic catalog UUID) joins every drop set's items
    /// and the counts table gains its 1-1 entry - "z mobów wypadają moby",
    /// the tap of a cow drops the cow exactly like the camel drops the
    /// camel. Idempotent: a rewritten config passes through unchanged, an
    /// absent config is skipped silently (nothing to gain an egg from).
    /// </summary>
    public static void WriteVanillaCollectionEggs(IReadOnlyList<VanillaCollectionDefinition> vanilla, string tappablesDir)
    {
        foreach (VanillaCollectionDefinition entry in vanilla)
        {
            string path = Path.Combine(tappablesDir, $"{entry.Id}_tappable_map.json");
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                JsonNode? root = JsonNode.Parse(File.ReadAllText(path));
                if (root?["dropSets"] is not JsonArray dropSets || root["itemCounts"] is not JsonObject itemCounts)
                {
                    continue;
                }

                // the egg the tap drops: the game's own record's uuid when
                // the game's catalog owns the mob's name (the chicken - the
                // raw-chicken item IS the chicken's collectible; the MOB
                // record over it is skipped and this resolves the game's
                // uuid), the deterministic content uuid otherwise
                string catalogDir = Path.Combine(Directory.GetParent(tappablesDir)!.FullName, "catalog");
                string egg = ContentInjector.VanillaCollectionEggItemId(entry.Id, catalogDir);
                bool changed = false;
                foreach (JsonNode? dropSet in dropSets)
                {
                    if (dropSet?["items"] is not JsonArray items || items.Any(item => item?.GetValue<string>() == egg))
                    {
                        continue;
                    }

                    items.Add(egg);
                    changed = true;
                }

                if (itemCounts[egg] is null)
                {
                    itemCounts[egg] = new JsonObject
                    {
                        ["min"] = 1,
                        ["max"] = 1,
                    };
                    changed = true;
                }

                if (changed)
                {
                    File.WriteAllText(path, root!.ToJsonString(Json));
                }
            }
            catch (JsonException)
            {
                // a malformed served config is the deployment's own to fix -
                // the rest of the pool still gains its eggs
            }
        }
    }
}
