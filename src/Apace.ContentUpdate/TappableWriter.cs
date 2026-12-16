// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;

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
    /// as a modifier over a regular spawn).
    /// </summary>
    public static void WriteAll(ContentDefinition definition, string tappablesDir)
    {
        foreach (MobDefinition mob in definition.Mobs)
        {
            if (mob.Tappable is { } tappable)
            {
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
}
