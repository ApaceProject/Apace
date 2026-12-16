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

    /// <summary>
    /// The vanilla map mobs (cow, pig, chicken, sheep) that join the
    /// collection economy WITHOUT content injection: the client already
    /// renders their tappable actors, so they need only the collection -
    /// the MOB catalog record with its tinted spawn egg and journal entry,
    /// and their egg riding every tap of their SERVED tappable config on
    /// the staticdata volume. Never routed through the mob pipeline - no
    /// assets are adapted, no bridge registries are patched.
    /// </summary>
    public IReadOnlyList<VanillaCollectionDefinition> VanillaCollections { get; init; } = [];

    public IReadOnlyList<ItemDefinition> Items { get; init; } = [];

    /// <summary>Block-shaped map tappables (the suspicious sand and friends).</summary>
    public IReadOnlyList<BlockTappableDefinition> Tappables { get; init; } = [];

    /// <summary>Custom crafting recipes merged over the staticdata recipes.</summary>
    public IReadOnlyList<CraftingRecipeDefinition> Crafting { get; init; } = [];

    /// <summary>
    /// The golden tappables: every tappable can spawn as its golden variant
    /// (the gilded map pin, the epic vignette and the jackpot loot below).
    /// </summary>
    public GoldenTappablesDefinition? Golden { get; init; }

    public IReadOnlyList<BlockMappingDefinition> BlockMappings { get; init; } = [];

    /// <summary>
    /// The GPS map's biome palette theme: <c>"plains"</c> (the pack's own
    /// green map), <c>"winter"</c> (snow-covered tiles - the greens wash
    /// into snow, the water freezes pale, the beaches go white) or
    /// <c>"nether"</c> (the crimson nether look). The steady-state theme
    /// of the served pack; the nether event swaps to <c>"nether"</c> for
    /// its window and back on end. Default null = the pack's own palette.
    /// </summary>
    public string? MapBiome { get; init; }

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
        "water", "lava", "any", "land", "sand",
    };

    private static readonly HashSet<string> ItemTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ITEM", "TOOL", "ADVENTURE_SCROLL",
    };

    private static readonly HashSet<string> MapBiomeValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "plains", "winter", "autumn", "verdant", "nether", "seasonal",
    };

    private static readonly HashSet<string> CatalogCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "CONSTRUCTION", "EQUIPMENT", "ITEMS", "NATURE",
    };

    private static readonly HashSet<string> Rarities = new(StringComparer.Ordinal)
    {
        "COMMON", "UNCOMMON", "RARE", "EPIC", "LEGENDARY", "OOBE",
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

        foreach (VanillaCollectionDefinition vanilla in VanillaCollections)
        {
            if (string.IsNullOrWhiteSpace(vanilla.Id))
            {
                errors.Add("a vanilla collection entry is missing its id");
                continue;
            }

            if (!ids.Add("vanilla:" + vanilla.Id))
            {
                errors.Add($"duplicate vanilla collection id '{vanilla.Id}'");
            }

            // the mob of the same id owns its own collection through its
            // Collection field - the two channels would double-write the
            // same egg record and the same pool egg
            if (Mobs.Any(mob => mob.Id.Equals(vanilla.Id, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"vanilla collection '{vanilla.Id}' collides with a content mob of the same id");
            }

            if (!Rarities.Contains(vanilla.Collection.Rarity, StringComparer.Ordinal))
            {
                errors.Add($"vanilla collection '{vanilla.Id}' has a collection rarity '{vanilla.Collection.Rarity}' that is unknown");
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

            if (!ItemTypes.Contains(item.Type))
            {
                errors.Add($"item '{item.Id}' has unknown type '{item.Type}' (expected ITEM, TOOL or ADVENTURE_SCROLL)");
            }

            if (!CatalogCategories.Contains(item.CatalogCategory))
            {
                errors.Add($"item '{item.Id}' has unknown catalog category '{item.CatalogCategory}'");
            }

            if (item.Type.Equals("TOOL", StringComparison.OrdinalIgnoreCase) && item.Tool is null)
            {
                errors.Add($"item '{item.Id}' is a TOOL without tool info");
            }

            if (item.Tool is { } tool && tool.MaxWear < 1)
            {
                errors.Add($"item '{item.Id}' has tool max wear {tool.MaxWear} (minimum 1)");
            }
        }

        foreach (BlockTappableDefinition tappable in Tappables)
        {
            if (string.IsNullOrWhiteSpace(tappable.Id))
            {
                errors.Add("a block tappable is missing its id");
                continue;
            }

            if (!ids.Add("tappable:" + tappable.Id))
            {
                errors.Add($"duplicate block tappable id '{tappable.Id}'");
            }

            if (!TerrainValues.Contains(tappable.Terrain))
            {
                errors.Add($"block tappable '{tappable.Id}' has unknown terrain '{tappable.Terrain}'");
            }

            foreach (TappableDropSet dropSet in tappable.Tappable.DropSets)
            {
                if (dropSet.Items.Count == 0)
                {
                    errors.Add($"block tappable '{tappable.Id}' has a drop set with no items");
                }

                foreach (string item in dropSet.Items)
                {
                    if (!tappable.Tappable.ItemCounts.TryGetValue(item, out _))
                    {
                        errors.Add($"block tappable '{tappable.Id}' drops item {item} without an item count");
                    }
                }
            }

            if (tappable.CloneFrom is not ("sand_mound" or "chest"))
            {
                errors.Add($"block tappable '{tappable.Id}' clones from unknown '{tappable.CloneFrom}' (sand_mound or chest)");
            }

            if (tappable.CloneFrom == "sand_mound" && tappable.TextureStages is null or { Count: < 2 })
            {
                errors.Add($"block tappable '{tappable.Id}' needs at least two texture stages for a sand_mound clone");
            }
        }

        foreach (CraftingRecipeDefinition recipe in Crafting)
        {
            if (recipe.Ingredients.Count == 0)
            {
                errors.Add($"crafting recipe '{recipe.Id}' has no ingredients");
            }

            if (recipe.Output.Count < 1)
            {
                errors.Add($"crafting recipe '{recipe.Id}' outputs nothing");
            }

            if (recipe.Duration < 1)
            {
                errors.Add($"crafting recipe '{recipe.Id}' has duration {recipe.Duration} (minimum 1 second)");
            }
        }

        if (Golden is { } golden)
        {
            if (golden.DropSets.Count == 0)
            {
                errors.Add("the golden tappables have no drop sets");
            }

            if (golden.ChancePerMille is < 1 or > 250)
            {
                errors.Add($"the golden tappables chance {golden.ChancePerMille} is outside 1-250 per mille");
            }

            foreach (TappableDropSet dropSet in golden.DropSets)
            {
                foreach (string item in dropSet.Items)
                {
                    if (!golden.ItemCounts.TryGetValue(item, out _))
                    {
                        errors.Add($"the golden tappables drop item {item} without an item count");
                    }
                }
            }
        }

        foreach (BlockMappingDefinition mapping in BlockMappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.Java) || string.IsNullOrWhiteSpace(mapping.Bedrock))
            {
                errors.Add($"block mapping {mapping.Java} -> {mapping.Bedrock} is incomplete");
            }
        }

        if (MapBiome is not null && !MapBiomeValues.Contains(MapBiome))
        {
            errors.Add($"the map biome '{MapBiome}' is unknown (expected plains, winter, autumn, verdant, nether or seasonal - seasonal follows the calendar)");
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

    /// <summary>
    /// Where the tappable spawns MORE often: biome key (the tile's painted
    /// area - <c>forest</c>, <c>mountain</c>, <c>sand</c>, <c>water</c>,
    /// <c>building</c>, <c>background</c>...) to a spawn weight multiplier.
    /// Keys absent from the map (and entries without the field) stay at the
    /// neutral 1 - the sniffer at <c>{"forest": 8}</c> spawns eight times
    /// as often in forests and normal elsewhere. Absent = neutral.
    /// </summary>
    public IReadOnlyDictionary<string, int>? BiomeWeights { get; init; }

    /// <summary>
    /// When the tappable spawns MORE often: season key (<c>spring</c>,
    /// <c>summer</c>, <c>autumn</c>, <c>winter</c> - the real UTC month:
    /// December-February winter, March-May spring, June-August summer,
    /// September-November autumn) to a spawn weight multiplier. The sniffer
    /// at <c>{"spring": 8}</c> is eight times as common in spring and rare
    /// the rest of the year. Absent = neutral.
    /// </summary>
    public IReadOnlyDictionary<string, int>? SeasonWeights { get; init; }

    /// <summary>
    /// The mob joins the collection economy: a MOB catalog item (the spawn
    /// egg with the mob's journal entry - the bestiary), the egg icon
    /// tinted from bedrock-samples' egg.png, and the tap of the mob itself
    /// drops its own egg as the signature collectible.
    /// </summary>
    public MobCollectionDefinition? Collection { get; init; }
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

    /// <summary>
    /// The icon texture id when it differs from the item id
    /// (<c>recovery_compass</c> icons as <c>recovery_compass_item</c>).
    /// Default null = same as <see cref="Id"/>.
    /// </summary>
    public string? IconId { get; init; }

    /// <summary>Journal category for items_client.json, e.g. <c>"Nature"</c>.</summary>
    public string Category { get; init; } = "Nature";

    /// <summary>Catalog rarity; default <c>"COMMON"</c>.</summary>
    public string Rarity { get; init; } = "COMMON";

    /// <summary>
    /// Catalog item type: <c>"ITEM"</c> (stackable), <c>"TOOL"</c>
    /// (non-stackable, carries <see cref="Tool"/>) or
    /// <c>"ADVENTURE_SCROLL"</c> (an adventure crystal the client lists
    /// and uses from its Adventures tab). Default <c>"ITEM"</c>.
    /// </summary>
    public string Type { get; init; } = "ITEM";

    /// <summary>
    /// The catalog item name, overriding the default <c>&lt;Id&gt;</c>
    /// (the bare id - the vanilla items.json carries no
    /// <c>minecraft:</c> prefix on any of its names, and the client
    /// resolves items by the bare name): an adventure crystal carries
    /// the vanilla bare crystal name
    /// (<c>"adventure_crystal_nether"</c>). Default null = the bare id.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Catalog category tab: <c>"ITEMS"</c> or <c>"EQUIPMENT"</c> for a
    /// tool. Default <c>"ITEMS"</c>.
    /// </summary>
    public string CatalogCategory { get; init; } = "ITEMS";

    /// <summary>Tool stats for a <c>"TOOL"</c> item; null otherwise.</summary>
    public ToolDefinition? Tool { get; init; }

    /// <summary>
    /// A #rrggbb tint multiplied over the icon pixels (the egg tinted into
    /// a spawn egg); default null = the icon verbatim.
    /// </summary>
    public string? Tint { get; init; }
}

/// <summary>Catalog tool info for a tool item - the wear bar and damage.</summary>
public sealed record ToolDefinition
{
    /// <summary>Block damage per use on a buildplate.</summary>
    public int BlockDamage { get; init; } = 1;

    /// <summary>Mob damage per hit.</summary>
    public int MobDamage { get; init; } = 0;

    /// <summary>
    /// How many uses the tool survives - the wear bar shows
    /// (maxWear - wear) / maxWear. The brush uses three digs.
    /// </summary>
    public int MaxWear { get; init; } = 3;

    /// <summary>Optional efficiency category id from the staticdata catalog.</summary>
    public string? EfficiencyCategory { get; init; }
}

/// <summary>
/// A block-shaped map tappable cloned from one of the genoa pack's own
/// tappables (the sand_mound with its dig stages, the chest with its single
/// texture), textured from bedrock-samples block textures or tinted.
/// </summary>
public sealed record BlockTappableDefinition
{
    /// <summary>
    /// The new tappable id, e.g. <c>suspicious_sand</c>: the pool icon is
    /// <c>genoa:&lt;id&gt;_tappable_map</c> and every cloned file is named
    /// after it.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The genoa tappable to clone from: <c>"sand_mound"</c> (the staged
    /// mound) or <c>"chest"</c> (the single-texture chest).
    /// </summary>
    public string CloneFrom { get; init; } = "sand_mound";

    /// <summary>
    /// The bedrock-samples block texture stages that paint the tappable:
    /// stage 0 is the untouched look, later stages are dug/brushed away.
    /// The 16x16 block textures tile up to the mound texture sizes. Null
    /// for a chest clone - it keeps the base texture, tinted.
    /// </summary>
    public IReadOnlyList<string>? TextureStages { get; init; }

    /// <summary>
    /// A #rrggbb tint multiplied over the cloned textures - the nether
    /// chest's purple. Null = the textures untinted.
    /// </summary>
    public string? Tint { get; init; }

    /// <summary>
    /// Where the tappable spawns on the map: <c>"sand"</c> only on sand
    /// pixels (the suspicious sand), <c>"lava"</c> nowhere in the
    /// overworld (the nether event's gold blocks and nether chests - the
    /// lava gate opens while the event runs), anything else per the mob
    /// rules. Default <c>"sand"</c>.
    /// </summary>
    public string Terrain { get; init; } = "sand";

    /// <summary>Pool icon (the cloned map actor) and the drop tables.</summary>
    public required TappableDefinition Tappable { get; init; }
}

/// <summary>A custom crafting recipe written to recipes_content.json.</summary>
public sealed record CraftingRecipeDefinition
{
    /// <summary>The recipe id (a UUID); deterministic per definition content.</summary>
    public required string Id { get; init; }

    /// <summary>Crafting tab: CONSTRUCTION, EQUIPMENT, ITEMS or NATURE.</summary>
    public string Category { get; init; } = "ITEMS";

    /// <summary>Craft duration in seconds.</summary>
    public int Duration { get; init; } = 60;

    public IReadOnlyList<CraftingIngredientDefinition> Ingredients { get; init; } = [];

    public required CraftingOutputDefinition Output { get; init; }

    public IReadOnlyList<CraftingOutputDefinition> ReturnItems { get; init; } = [];
}

public sealed record CraftingIngredientDefinition
{
    public int Count { get; init; } = 1;

    /// <summary>Catalog item UUIDs the ingredient slot accepts.</summary>
    public IReadOnlyList<string> PossibleItemIds { get; init; } = [];
}

public sealed record CraftingOutputDefinition
{
    /// <summary>Catalog item UUID.</summary>
    public required string ItemId { get; init; }

    public int Count { get; init; } = 1;
}

/// <summary>
/// A vanilla map mob that joins the collection economy: the MOB catalog
/// item (the tinted spawn egg) with its journal entry - the bestiary card -
/// and its egg riding every tap of its served tappable config. The mob needs
/// no content injection of its own.
/// </summary>
public sealed record VanillaCollectionDefinition
{
    /// <summary>
    /// The vanilla mob id, e.g. <c>cow</c>: the bare catalog item name and
    /// the served tappable config's file name stem
    /// (<c>cow_tappable_map.json</c>).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The mob's collection profile - the spawn-egg MOB item, its journal
    /// entry and the egg icon tint, exactly like a content mob's.
    /// </summary>
    public required MobCollectionDefinition Collection { get; init; }
}

/// <summary>
/// The mob's collection profile: the MOB catalog item (the spawn egg), its
/// journal entry - the bestiary - and the egg icon tint.
/// </summary>
public sealed record MobCollectionDefinition
{
    /// <summary>The mob's health for the bestiary card.</summary>
    public int Health { get; init; } = 10;

    /// <summary>Catalog rarity of the egg; default <c>"RARE"</c>.</summary>
    public string Rarity { get; init; } = "RARE";

    /// <summary>
    /// The hex tint (e.g. <c>"#1c9dc9"</c>) applied to bedrock-samples'
    /// egg.png - the mob's spawn-egg colour.
    /// </summary>
    public required string EggTint { get; init; }

    /// <summary>The journal group the bestiary card files under (the MOBS collection).</summary>
    public string JournalGroup { get; init; } = "1.20.4 mobs";

    /// <summary>The card's order inside the journal group.</summary>
    public int Order { get; init; }

    /// <summary>The bestiary card's biome tag (e.g. <c>"FOREST"</c>, <c>"NETHER"</c>).</summary>
    public string Biome { get; init; } = "NONE";

    /// <summary>PASSIVE, NEUTRAL or HOSTILE for the card.</summary>
    public string Behavior { get; init; } = "PASSIVE";

    /// <summary>The journal unlock experience points.</summary>
    public int JournalExperience { get; init; } = 50;
}

/// <summary>
/// The golden tappables: the gilded map pin every tappable may spawn as, and
/// the jackpot it digs up.
/// </summary>
public sealed record GoldenTappablesDefinition
{
    /// <summary>
    /// The golden chance per mille (15 = 1.5% of spawns); default 15.
    /// </summary>
    public int ChancePerMille { get; init; } = 15;

    public IReadOnlyList<TappableDropSet> DropSets { get; init; } = [];

    public Dictionary<string, TappableItemCount> ItemCounts { get; init; } = [];
}

/// <summary>Maps a Java 1.20.4 blockstate prefix to a 0.33 client block.</summary>
public sealed record BlockMappingDefinition
{
    /// <summary>Java block id, e.g. <c>minecraft:cherry_planks</c>.</summary>
    public required string Java { get; init; }

    /// <summary>Bedrock 0.33 block id, e.g. <c>minecraft:oak_planks</c>.</summary>
    public required string Bedrock { get; init; }
}
