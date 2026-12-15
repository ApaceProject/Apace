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
    };

    /// <summary>
    /// Writes a pool entry for every mob of the definition that has a
    /// tappable config, and for every block tappable.
    /// </summary>
    public static void WriteAll(ContentDefinition definition, string tappablesDir)
    {
        foreach (MobDefinition mob in definition.Mobs)
        {
            if (mob.Tappable is { } tappable)
            {
                Write(mob.Id, tappable, tappablesDir, mob.Terrain);
            }
        }

        foreach (BlockTappableDefinition tappable in definition.Tappables)
        {
            Write(tappable.Id, tappable.Tappable, tappablesDir, tappable.Terrain);
        }
    }

    /// <summary>
    /// Writes <paramref name="tappablesDir"/>/modern/&lt;mob&gt;_tappable_map.json
    /// from the tappable config - overwrite, idempotent. The mob's terrain
    /// requirement lands in the entry ("water", "lava", "any" or "land")
    /// so the generator can place the tappable on matching ground.
    /// </summary>
    public static void Write(string mob, TappableDefinition tappable, string tappablesDir, string terrain = "land")
    {
        string modernDir = Path.Combine(tappablesDir, "modern");
        Directory.CreateDirectory(modernDir);
        File.WriteAllText(
            Path.Combine(modernDir, $"{mob}_tappable_map.json"),
            JsonSerializer.Serialize(
                new TappableConfig($"genoa:{mob}_tappable_map", tappable.DropSets, tappable.ItemCounts, terrain),
                Json));
    }

    // the wire record of a tappable pool entry - written camelCase exactly
    // like the hand-maintained tappables JSONs the loader already reads; the
    // optional terrain tells the generator where the tappable may spawn
    // (absent = the loader's own defaults, e.g. the squid on water)
    private sealed record TappableConfig(
        string Icon,
        IReadOnlyList<TappableDropSet> DropSets,
        Dictionary<string, TappableItemCount> ItemCounts,
        string? Terrain
    );
}
