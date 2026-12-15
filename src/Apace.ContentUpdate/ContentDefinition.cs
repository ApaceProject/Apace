// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Apace.ContentUpdate;

/// <summary>
/// A custom content definition: the single operator-editable document that
/// drives the whole 1.20.4 content pipeline. Everything the panel injects -
/// client resource pack files, server catalog entries, tappable spawn
/// configs, bridge entity registrations, block mappings - is derived from
/// this document, never hardcoded.
///
/// The definitions live in <c>content-update.json</c> on the panel data
/// volume. Mob and item assets come from Mojang's official bedrock-samples
/// (tag v1.20.40.1, downloaded and cached once by the panel); blocks map
/// Java 1.20.4 blockstates to the closest 0.33 client blocks.
/// </summary>
public sealed record ContentDefinition
{
    /// <summary>Schema marker; currently always <c>"apace-content-update/1"</c>.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }

    public IReadOnlyList<MobDefinition> Mobs { get; init; } = [];

    public IReadOnlyList<ItemDefinition> Items { get; init; } = [];

    public IReadOnlyList<BlockMappingDefinition> BlockMappings { get; init; } = [];

    public static ContentDefinition? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        ContentDefinition? definition = JsonSerializer.Deserialize<ContentDefinition>(File.ReadAllText(path), Json);
        definition?.Validate(path);
        return definition;
    }

    public void Save(string path)
    {
        Validate(path);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly HashSet<string> TerrainValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "water", "lava", "any", "land",
    };

    private void Validate(string source)
    {
        var errors = new List<string>();
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);

        foreach (MobDefinition mob in Mobs)
        {
            if (string.IsNullOrWhiteSpace(mob.Id))
            {
                errors.Add("a mob is missing its id");
                continue;
            }

            if (!ids.Add("mob:" + mob.Id))
            {
                errors.Add($"duplicate mob id '{mob.Id}'");
            }

            if (!TerrainValues.Contains(mob.Terrain))
            {
                errors.Add($"mob '{mob.Id}' has unknown terrain '{mob.Terrain}' (expected water, lava, any or land)");
            }

            if (mob.Tappable is { } tappable)
            {
                foreach (TappableDropSet dropSet in tappable.DropSets)
                {
                    if (dropSet.Items.Count == 0)
                    {
                        errors.Add($"mob '{mob.Id}' has a drop set with no items");
                    }

                    foreach (string item in dropSet.Items)
                    {
                        if (!tappable.ItemCounts.TryGetValue(item, out _))
                        {
                            errors.Add($"mob '{mob.Id}' drops item {item} without an item count");
                        }
                    }
                }
            }
        }

        foreach (ItemDefinition item in Items)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                errors.Add("an item is missing its id");
                continue;
            }

            if (!ids.Add("item:" + item.Id))
            {
                errors.Add($"duplicate item id '{item.Id}'");
            }
        }

        foreach (BlockMappingDefinition mapping in BlockMappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.Java) || string.IsNullOrWhiteSpace(mapping.Bedrock))
            {
                errors.Add($"block mapping {mapping.Java} -> {mapping.Bedrock} is incomplete");
            }
        }

        if (errors.Count > 0)
        {
            throw new ContentDefinitionException($"invalid content definition '{source}': {string.Join("; ", errors)}");
        }
    }
}

public sealed class ContentDefinitionException(string message) : Exception(message);

/// <summary>A mob rendered from bedrock-samples assets.</summary>
public sealed record MobDefinition
{
    /// <summary>
    /// The bedrock-samples mob id, e.g. <c>sniffer</c>: the asset source
    /// (models/entity/&lt;id&gt;.geo.json, textures/entity/&lt;id&gt;/...) and
    /// the plain entity identifier (<c>minecraft:&lt;id&gt;</c>).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>Spawn as a map tappable; omit to keep the mob out of the pool.</summary>
    public TappableDefinition? Tappable { get; init; }

    /// <summary>
    /// Register the mob for buildplates and adventures (bridge entity
    /// registry + spawn egg). Requires a bridge restart; default false.
    /// </summary>
    public bool Buildplate { get; init; }

    /// <summary>
    /// <c>"auto"</c> rewrites the mob's animation controllers into a
    /// client-side pseudo-brain (idle sniff cycles from
    /// <c>query.life_time</c> + <c>math.random</c>); <c>"verbatim"</c>
    /// keeps the samples' controllers unchanged. Default <c>"auto"</c>.
    /// </summary>
    public string Animations { get; init; } = "auto";

    /// <summary>
    /// The map actor flies: hover height in blocks above the spot the
    /// tappable would stand on. The map idle becomes the mob's own flight
    /// animation (the <c>"fly"</c> mapping of its entity definition, when
    /// it has one) lifted to this height with a gentle bob; mobs without
    /// a flight animation keep their best idle, still hovering. Default
    /// null = grounded tappable.
    /// </summary>
    public float? Fly { get; init; }

    /// <summary>
    /// Where the tappable spawns on the map: <c>"water"</c> only on water
    /// pixels (the tadpole, the axolotl), <c>"lava"</c> nowhere in the
    /// overworld (the strider - reserved for the nether event's lava),
    /// <c>"any"</c> everywhere, and the default <c>"land"</c> on anything
    /// that is not water, a road or a restricted area.
    /// </summary>
    public string Terrain { get; init; } = "land";
}

/// <summary>Tappable spawn config - mirrors the tappables JSON pool format.</summary>
public sealed record TappableDefinition
{
    public IReadOnlyList<TappableDropSet> DropSets { get; init; } = [];

    public Dictionary<string, TappableItemCount> ItemCounts { get; init; } = [];
}

public sealed record TappableDropSet
{
    /// <summary>Catalog item ids; relative weights via <see cref="Chance"/>.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    public int Chance { get; init; } = 1;
}

public sealed record TappableItemCount(int Min, int Max);

/// <summary>A custom inventory item with an icon rendered from bedrock-samples.</summary>
public sealed record ItemDefinition
{
    /// <summary>
    /// The bedrock-samples item id, e.g. <c>torchflower_seeds</c>: the icon
    /// texture source (textures/items/&lt;id&gt;.png) and the bedrock item
    /// name (<c>minecraft:&lt;id&gt;</c>).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>Journal category for items_client.json, e.g. <c>"Nature"</c>.</summary>
    public string Category { get; init; } = "Nature";

    /// <summary>Catalog rarity; default <c>"COMMON"</c>.</summary>
    public string Rarity { get; init; } = "COMMON";
}

/// <summary>Maps a Java 1.20.4 blockstate prefix to a 0.33 client block.</summary>
public sealed record BlockMappingDefinition
{
    /// <summary>Java block id, e.g. <c>minecraft:cherry_planks</c>.</summary>
    public required string Java { get; init; }

    /// <summary>Bedrock 0.33 block id, e.g. <c>minecraft:oak_planks</c>.</summary>
    public required string Bedrock { get; init; }
}
