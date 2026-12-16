// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.LauncherUI.Programs;
using Serilog;

namespace Apace.LauncherUI.Services;

/// <summary>
/// The panel-facing facade of the 1.20.4 client content pipeline: downloads
/// Mojang's official bedrock-samples repository (tag v1.20.40.1) and the
/// community genoa pack, and delegates the actual content work to
/// <see cref="ContentInjector"/> driven by a <see cref="ContentDefinition"/>.
/// The mobs and items come from content-update.json on the panel data
/// volume; when the operator has not written one, the built-in fallback
/// (<see cref="DefaultContentDefinition"/> - the sniffer and the camel plus
/// the wave-one goat, allay, tadpole, hoglin, zoglin, piglin and
/// piglin_brute, plus the wave-two frog, axolotl and strider) keeps the
/// panel working.
///
/// Two delivery paths:
/// - <see cref="Build"/> assembles a resourcepack.zip (genoa.mcpack inside)
///   for MCEPatcher's ResourcePackPatcher, which overlays it onto the
///   client's vanilla_base resource pack: per mob an entity definition
///   adapted to the old engine plus the verbatim samples assets.
/// - <see cref="InjectIntoServedPackAsync"/> injects complete tappable sets
///   (map actor, tap sequence, vignettes, metadata), plain entities and item
///   icons into the genoa pack the ApiServer already serves to every client,
///   so players do not need to repatch: the bumped manifest version makes
///   the client redownload it. The same step rewrites the tappables spawn
///   pool and the item catalog entries on the staticdata volume.
///
/// The adaptation is deliberately conservative: material names map to the
/// 1.16-era "default" material, sound and particle effects the old engine
/// has no definitions for are stripped, and Molang scripts that call queries
/// newer than the client (e.g. the camel's dash-cooldown lines) are reduced
/// to the queries the engine understands. The tappable sets are cloned from
/// the pack's own cow tappable (the client spawns the tappable entity
/// directly by the icon string the API sends, e.g. genoa:cow_tappable_map)
/// and re-pointed at the real mob geometry and texture; animations that
/// animate cow-only bones simply skip on the new model, and the sequence
/// vignettes reuse the cow's camera framing.
/// </summary>
public static class ClientContentPackBuilder
{
    // the samples tag the port branch builds against: the CURRENT Minecraft
    // (the 1.26 line - the same tag the main branch's v1.20.40.1 pipeline
    // began from, bumped to the modern asset set; the download stays dynamic,
    // Mojang's assets are never committed)
    private const string SamplesTag = "v1.26.70.3";

    // the zipball root contains the resource_pack/ folder we need
    private static readonly string SamplesUrl =
        $"https://codeload.github.com/Mojang/bedrock-samples/zip/refs/tags/{SamplesTag}";

    private static readonly HttpClient Http = new HttpClient
    {
        Timeout = TimeSpan.FromMinutes(10),
    };

    public static string ContentPacksDir => Path.Combine(Program.DataDir, "content-packs");

    private static string SamplesDir => Path.Combine(ContentPacksDir, "bedrock-samples-" + SamplesTag);

    private static string SamplesResourcePackDir => Path.Combine(SamplesDir, "resource_pack");

    public static string OutputPath => Path.Combine(ContentPacksDir, "resourcepack-1.20.4.zip");

    public static bool IsBuilt => File.Exists(OutputPath);

    // ------------------------------------------------------------------
    // the content definition

    /// <summary>The operator-editable content definition on the data volume.</summary>
    internal static string ContentDefinitionPath => Path.Combine(Program.DataDir, "content-update.json");

    /// <summary>
    /// The effective content definition: content-update.json from the panel
    /// data volume when the operator wrote one - healed against the
    /// built-in defaults, so a file frozen at an earlier wave gains the
    /// later default entries and the newer fields on unchanged entries -
    /// otherwise the built-in fallback. A customized field in the file
    /// always wins; the heal only fills what the file does not say.
    /// </summary>
    internal static ContentDefinition LoadContentDefinition(string? path = null)
    {
        string file = path ?? ContentDefinitionPath;
        ContentDefinition? stored = ContentDefinition.TryLoad(file);
        if (stored is null)
        {
            return DefaultContentDefinition();
        }

        return HealDefinitionWithDefaults(stored, file);
    }

    /// <summary>
    /// Merges the built-in defaults under a stored definition on the raw
    /// JSON level: a default entry the file lacks is appended (by id -
    /// mobs, items, block tappables, recipes, block mappings), a stored
    /// entry is merged field-by-field against the default entry with the
    /// same id - every field the file does not carry comes from the
    /// default (the allay's Fly, a new terrain gate), every field it
    /// carries is kept as written. A customized entry therefore stays
    /// customized; an un-customized one silently gains whatever the newer
    /// defaults added. Top-level scalars behave the same: a file without
    /// the map biome takes the default's.
    /// </summary>
    private static ContentDefinition HealDefinitionWithDefaults(ContentDefinition stored, string file)
    {
        try
        {
            JsonObject defaults = JsonSerializer.SerializeToNode(DefaultContentDefinition(), JsonOpts) as JsonObject
                ?? throw new InvalidOperationException("the default content definition did not serialize to an object");
            JsonNode? parsed = JsonNode.Parse(File.ReadAllText(file));
            if (parsed is not JsonObject fileObject)
            {
                return stored;
            }

            JsonObject merged = MergeDefaultsUnder(fileObject, defaults);
            string mergedText = merged.ToJsonString(JsonOpts);
            if (mergedText.Equals(File.ReadAllText(file), StringComparison.Ordinal))
            {
                return stored;
            }

            string temp = Path.Combine(Path.GetTempPath(), $"apace-definition-{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(temp, mergedText);
                ContentDefinition? healed = ContentDefinition.TryLoad(temp);
                if (healed is null)
                {
                    return stored;
                }

                LogHeal(file, healed, stored, mergedText);
                return healed;
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not heal content-update.json against the defaults - using it as written");
            return stored;
        }
    }

    private static void LogHeal(string file, ContentDefinition healed, ContentDefinition stored, string mergedText)
    {
        // the heal is deterministic - log it once per distinct outcome, not on
        // every definition load
        lock (LoggedHeals)
        {
            if (!LoggedHeals.Add(mergedText.GetHashCode()))
            {
                return;
            }
        }

        int addedMobs = healed.Mobs.Count - stored.Mobs.Count;
        int addedItems = healed.Items.Count - stored.Items.Count;
        int addedTappables = healed.Tappables.Count - stored.Tappables.Count;
        Log.Information(
            "content-update.json predates parts of the current defaults - healed from them: {Mobs} mob(s), {Items} item(s), {Tappables} block tappable(s) in effect",
            healed.Mobs.Count, healed.Items.Count, healed.Tappables.Count);
        if (addedMobs > 0 || addedItems > 0 || addedTappables > 0)
        {
            Log.Information("healed entries appended: +{Mobs} mob(s), +{Items} item(s), +{Tappables} block tappable(s)", addedMobs, addedItems, addedTappables);
        }
    }

    private static readonly HashSet<int> LoggedHeals = [];

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Every default field the file does not carry, filled in; every field it carries, kept.</summary>
    private static JsonObject MergeDefaultsUnder(JsonObject file, JsonObject defaults)
    {
        JsonObject merged = [];
        foreach (KeyValuePair<string, JsonNode?> def in defaults)
        {
            merged[def.Key] = file.TryGetPropertyValue(def.Key, out JsonNode? fileValue) && fileValue is not null
                ? MergeValue(fileValue, def.Value)
                : def.Value?.DeepClone();
        }

        foreach (KeyValuePair<string, JsonNode?> extra in file)
        {
            if (!merged.ContainsKey(extra.Key))
            {
                merged[extra.Key] = extra.Value?.DeepClone();
            }
        }

        return merged;
    }

    private static JsonNode MergeValue(JsonNode fileValue, JsonNode? defaultValue)
    {
        if (fileValue is JsonObject fileObject && defaultValue is JsonObject defaultObject)
        {
            return MergeDefaultsUnder(fileObject, defaultObject);
        }

        if (fileValue is JsonArray fileArray && defaultValue is JsonArray defaultArray
            && defaultArray.Count > 0 && defaultArray[0] is JsonObject first
            && first.ContainsKey("Id"))
        {
            // entry lists merge by id: a default entry the file lacks is
            // appended; an entry with the same id merges field-by-field
            var fileById = new Dictionary<string, JsonNode>();
            foreach (JsonNode? entry in fileArray)
            {
                if (entry is JsonObject obj && obj["Id"] is JsonValue idValue
                    && idValue.TryGetValue<string>(out string? id) && !string.IsNullOrEmpty(id))
                {
                    fileById[id] = obj;
                }
            }

            JsonArray merged = [];
            foreach (JsonNode? def in defaultArray)
            {
                if (def is JsonObject defObj && defObj["Id"] is JsonValue defIdValue
                    && defIdValue.TryGetValue<string>(out string? defId)
                    && fileById.TryGetValue(defId, out JsonNode? fileEntry))
                {
                    merged.Add(MergeDefaultsUnder((fileEntry as JsonObject)!, defObj));
                    fileById.Remove(defId);
                }
                else
                {
                    merged.Add(def?.DeepClone());
                }
            }

            foreach (JsonNode? leftover in fileById.Values)
            {
                merged.Add(leftover.DeepClone());
            }

            return merged;
        }

        // scalars and id-less arrays (drop sets) are the operator's as written
        return fileValue.DeepClone();
    }

    // catalog item UUIDs (src/Apace.Buildplate/registry/items_catalog.json)
    // the fallback drop tables hand out - every id verified against the
    // shipped catalog, so a fallback tappable never promises an item the
    // game lacks (there is no netherite scrap, no ink sac and no music disc
    // in the catalog, so none of those appear here)
    private const string WheatSeedsItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098";      // minecraft:wheat_seeds
    private const string BeetrootSeedsItemId = "f67bacad-40aa-b7bc-0a53-629aed2b3ae0";   // minecraft:beetroot_seeds
    private const string PumpkinSeedsItemId = "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9";    // minecraft:pumpkin_seeds
    private const string MelonSeedsItemId = "21959c50-9406-299c-f8ad-5300052eb31b";      // minecraft:melon_seeds
    private const string BoneItemId = "16efd285-2ece-c1cf-9b31-632c8958e482";            // minecraft:bone
    private const string SandItemId = "5b81110c-1152-d4d4-a7c6-849fe93795d8";            // minecraft:sand
    private const string LeatherItemId = "c1b685da-0e59-9877-0834-dddf39c46a26";         // minecraft:leather
    private const string CactusItemId = "051081b4-0e56-33c6-23db-1fab31aa7143";          // minecraft:cactus
    private const string WheatItemId = "ab7b4993-c7f9-bfd9-9ada-7f60b1953466";           // minecraft:wheat
    private const string WoolItemId = "f1d30067-013c-0e1a-d648-59a016413ae1";            // minecraft:wool
    private const string HornItemId = "127aa17d-3087-564d-718f-568b4a695e30";            // minecraft:horn
    private const string StickItemId = "a278b35c-297d-f144-8625-be5fe5d46143";           // minecraft:stick
    private const string PaperItemId = "98d448b8-4f4c-7470-db01-e5f8b1e065e5";           // minecraft:paper
    private const string FeatherItemId = "d78d2bdc-766f-e977-f0fb-15edc49d01e9";         // minecraft:feather
    private const string NoteBlockItemId = "bfa1ceb6-2ec2-24b0-f664-2b34bdf923bb";       // minecraft:noteblock
    private const string SeagrassItemId = "0dcb11b1-f725-7a04-f77a-eb2fef0c7e12";        // minecraft:seagrass
    private const string SlimeBallItemId = "c3a5c83b-9c0f-275a-b101-bc0ae6d32e1e";       // minecraft:slime_ball
    private const string ArrowItemId = "eea50131-e909-214f-d5d2-e8b83febe31a";           // minecraft:arrow
    private const string ClayBallItemId = "4165940c-458f-e81c-b694-9446460ef9f5";        // minecraft:clay_ball
    private const string PorkchopItemId = "4790d989-80ae-e654-e0b3-05081cf6e026";        // minecraft:porkchop
    private const string CookedPorkchopItemId = "c6692b8d-e595-591a-bd8a-0f468df3af07";  // minecraft:cooked_porkchop
    private const string RottenFleshItemId = "4cc1bab0-5584-7b47-a534-4422a5f571b3";     // minecraft:rotten_flesh
    private const string GoldNuggetItemId = "6194f06e-2462-25e0-0710-f1f39d7e1680";      // minecraft:gold_nugget
    private const string GoldIngotItemId = "1c548de0-92d4-3ba2-84d1-fc2671d388cb";       // minecraft:gold_ingot
    private const string GlowstoneDustItemId = "18f14347-4294-ec5a-9d47-62b8791084ac";   // minecraft:glowstone_dust
    private const string GoldenCarrotItemId = "9daf4912-7cd2-172d-6d1b-aa4bd3fc8319";    // minecraft:golden_carrot
    private const string GoldenAppleItemId = "5383ea79-1e8e-7809-a612-67157b86830c";     // minecraft:golden_apple
    private const string GoldBlockItemId = "198e4b14-f7e1-1f8a-2a8d-9055d5a7697d";       // minecraft:gold_block
    private const string WaterlilyItemId = "205398ce-3367-6d75-998e-182e95b137fe";        // minecraft:waterlily
    private const string ClayItemId = "538fb01a-61f7-9513-d991-a416641ae037";            // minecraft:clay
    private const string EggItemId = "01eb6e48-c264-8670-e4fe-eb3d84b38083";             // minecraft:egg
    private const string SnowballItemId = "4aacd62f-ebb0-adb9-82ef-a9606efd1b6e";        // minecraft:snowball
    private const string ClownfishItemId = "d520eca3-a491-3cda-c51d-32e343371baf";      // minecraft:clownfish
    private const string FishItemId = "c14fc209-f280-bccc-bb4a-6c2a3fc71abc";            // minecraft:fish
    private const string SalmonItemId = "9b925673-d56d-435f-4728-0790727b33d3";          // minecraft:salmon
    private const string StringItemId = "815afac8-1606-7013-a2aa-1ccb6cf74de3";         // minecraft:string
    private const string NetherbrickItemId = "7ff04f07-1b58-1e3c-5f78-5b8e251e4293";   // minecraft:netherbrick
    private const string MagmaCreamItemId = "0014bea1-1588-fed5-16e1-9ae3a6983e5c";      // minecraft:magma_cream
    private const string QuartzItemId = "bc7973d3-488f-54a0-3f59-93285b2fda7f";          // minecraft:quartz
    private const string RedstoneItemId = "45a12ea7-aee9-e377-3d1e-f7fb27c8cbcc";        // minecraft:redstone
    private const string IronIngotItemId = "8765f3ca-41b4-455e-a8b6-81358e250ee1";     // minecraft:iron_ingot

    /// <summary>
    /// The built-in fallback definition, used when no content-update.json
    /// exists: the sniffer and the camel with the exact tappable configs the
    /// panel shipped before the definition pipeline (the generated
    /// tappables/modern JSONs) and their original verbatim samples
    /// animations - byte-identical behavior to the pre-definition code - plus
    /// the wave-one mobs (goat, allay, tadpole, hoglin, zoglin, piglin,
    /// piglin_brute) and the wave-two mobs (frog, axolotl, strider) as
    /// tappables that only ever drop catalog items. The animal mobs run the
    /// rewritten client-side pseudo-brain ("auto"); the humanoid piglins
    /// keep the samples' controllers verbatim, which lean on the humanoid
    /// machinery the old client already carries, and so does the axolotl -
    /// its water-gated blends degrade gracefully when the server flags
    /// stay false, so verbatim gives it a real idle and a real walk where
    /// the pseudo-brain would park it on its looping play_dead.
    /// </summary>
    internal static ContentDefinition DefaultContentDefinition() => new()
    {
        // the seasons run the calendar: the map follows the real month -
        // December-February snow-covered tiles, September-November gold,
        // the rest of the year the pack's own green - without any config
        // change (the heal fills this into a stored file that predates
        // the field; a file pinning a concrete theme still wins)
        MapBiome = "seasonal",

        Mobs =
        [
            WithCollection(SnifferMob(), eggTint: "#a5895e", health: 14, biome: "PLAINS", order: 1),
            WithCollection(CamelMob(), eggTint: "#c8b088", health: 32, biome: "DESERT", order: 2),
            WithCollection(GoatMob(), eggTint: "#dcdcdc", health: 10, biome: "SAVANNA", order: 3),
            WithCollection(AllayMob(), eggTint: "#1c9dc9", health: 20, biome: "FLOWER_FOREST", order: 4),
            WithCollection(TadpoleMob(), eggTint: "#3e6c38", health: 14, biome: "SWAMP", order: 5),
            WithCollection(HoglinMob(), eggTint: "#b45d54", health: 40, biome: "NETHER", behavior: "HOSTILE", order: 6, terrain: "lava"),
            WithCollection(ZoglinMob(), eggTint: "#5c6b4a", health: 40, biome: "NETHER", behavior: "HOSTILE", order: 7, terrain: "lava"),
            WithCollection(PiglinMob(), eggTint: "#e8b3a5", health: 16, biome: "NETHER", behavior: "NEUTRAL", order: 8, terrain: "lava"),
            WithCollection(PiglinBruteMob(), eggTint: "#c78f7f", health: 50, biome: "NETHER", behavior: "HOSTILE", order: 9, terrain: "lava"),
            WithCollection(FrogMob(), eggTint: "#96bf5e", health: 10, biome: "SWAMP", order: 10),
            WithCollection(AxolotlMob(), eggTint: "#facdd6", health: 14, biome: "SWAMP", order: 11),
            WithCollection(StriderMob(), eggTint: "#96483f", health: 20, biome: "NETHER", order: 12),
            WithCollection(EndermanMob(), eggTint: "#2b2b3a", health: 40, biome: "THE_END", behavior: "HOSTILE", order: 13),
            WithCollection(EndermiteMob(), eggTint: "#5c4a63", health: 8, biome: "THE_END", behavior: "HOSTILE", order: 14),
            WithCollection(ShulkerMob(), eggTint: "#8a6d8a", health: 30, biome: "THE_END", behavior: "HOSTILE", order: 15),
            WithCollection(EnderCrystalMob(), eggTint: "#d9a7e0", health: 5, biome: "THE_END", behavior: "NEUTRAL", order: 16),
            WithCollection(ArmadilloMob(), eggTint: "#b08d6a", health: 14, biome: "MESA", order: 17),
            WithCollection(BreezeMob(), eggTint: "#8fd3e8", health: 30, biome: "OVERWORLD", behavior: "HOSTILE", order: 18),
            WithCollection(CreakingMob(), eggTint: "#4a4a52", health: 60, biome: "ROOFED_FOREST", behavior: "HOSTILE", order: 19),
            WithCollection(HappyGhastMob(), eggTint: "#e8e8e8", health: 20, biome: "OVERWORLD", order: 20),
            WithCollection(BoggedMob(), eggTint: "#6e8f6a", health: 16, biome: "SWAMP", behavior: "HOSTILE", order: 21),
            WithCollection(CopperGolemMob(), eggTint: "#c8794a", health: 20, biome: "OVERWORLD", order: 22),
        ],

        // the farm four are VANILLA tappables - the client already renders
        // their actors, so they join the collection economy with no content
        // injection: only the MOB catalog records, the journal entries and
        // the tinted egg icons (the bridge natively summons all four). The
        // everyday farm animals are COMMON collectibles, the mob's own
        // vanilla health, the bestiary's own "1.20.4 mobs" group at the
        // group's tail (after the end wave's order 16)
        VanillaCollections =
        [
            new VanillaCollectionDefinition
            {
                Id = "cow",
                Collection = new MobCollectionDefinition { EggTint = "#443626", Health = 10, Rarity = "COMMON", Biome = "PLAINS", Order = 17 },
            },
            new VanillaCollectionDefinition
            {
                Id = "pig",
                Collection = new MobCollectionDefinition { EggTint = "#f0a5a2", Health = 10, Rarity = "COMMON", Biome = "PLAINS", Order = 18 },
            },
            new VanillaCollectionDefinition
            {
                Id = "chicken",
                Collection = new MobCollectionDefinition { EggTint = "#e8c78e", Health = 4, Rarity = "COMMON", Biome = "PLAINS", Order = 19 },
            },
            new VanillaCollectionDefinition
            {
                Id = "sheep",
                Collection = new MobCollectionDefinition { EggTint = "#e7e7e7", Health = 8, Rarity = "COMMON", Biome = "PLAINS", Order = 20 },
            },
        ],
        Items = [.. WaveThreeItems(), .. EndItems(), .. PortItems()],

        Tappables = [SuspiciousSandTappable(), GoldBlockTappable(), NetherChestTappable()],
        Crafting = [BrushRecipe()],
        Golden = GoldenTappables(),
    };

    /// <summary>
    /// The end wave's items: the end loot chain (pearl, eye, chorus, shell)
    /// and the end adventure crystal - the collectibles the end mobs and the
    /// ender crystal hand out, and the future end event's activator. Icons
    /// come from bedrock-samples except the crystal (staticdata-extras).
    /// </summary>
    private static IReadOnlyList<ItemDefinition> EndItems() =>
    [
        new ItemDefinition { Id = "ender_pearl", Category = "Items", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "ender_eye", Category = "Items", Rarity = "RARE", IconId = "ender_eye" },
        new ItemDefinition { Id = "chorus_fruit", Category = "Nature", Rarity = "COMMON" },
        new ItemDefinition { Id = "popped_chorus_fruit", Category = "Nature", Rarity = "UNCOMMON", IconId = "chorus_fruit_popped" },
        new ItemDefinition { Id = "shulker_shell", Category = "Items", Rarity = "RARE" },
        new ItemDefinition { Id = "adventure_crystal_end", Category = "Items", Rarity = "LEGENDARY" },
    ];

    /// <summary>
    /// The enderman: the end's signature taker - pearls, chorus fruit and a
    /// rare eye of ender. It walks the overworld's land at night in vanilla;
    /// on the map it roams everywhere a land mob may stand.
    /// </summary>
    private static MobDefinition EndermanMob() => new()
    {
        Id = "enderman",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl")], Chance = 140 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("chorus_fruit")], Chance = 90 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("popped_chorus_fruit")], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl"), ContentInjector.ItemUuid("chorus_fruit")], Chance = 70 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_eye")], Chance = 20 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("ender_pearl"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("chorus_fruit"), new TappableItemCount(1, 3) },
                { ContentInjector.ItemUuid("popped_chorus_fruit"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("ender_eye"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>The endermite: the end's smallest pest - chorus crumbs with the odd pearl.</summary>
    private static MobDefinition EndermiteMob() => new()
    {
        Id = "endermite",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("chorus_fruit")], Chance = 120 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl")], Chance = 70 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("popped_chorus_fruit")], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("chorus_fruit"), ContentInjector.ItemUuid("ender_pearl")], Chance = 50 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("chorus_fruit"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("ender_pearl"), new TappableItemCount(1, 1) },
                { ContentInjector.ItemUuid("popped_chorus_fruit"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The shulker: the end's shell hoarder - the shells are its signature
    /// loot, with chorus and the odd pearl around them.
    /// </summary>
    private static MobDefinition ShulkerMob() => new()
    {
        Id = "shulker",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("shulker_shell")], Chance = 110 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("chorus_fruit")], Chance = 90 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("popped_chorus_fruit")], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl")], Chance = 50 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("shulker_shell"), ContentInjector.ItemUuid("popped_chorus_fruit")], Chance = 40 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("shulker_shell"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("chorus_fruit"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("popped_chorus_fruit"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("ender_pearl"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The port wave's items, straight from CURRENT Minecraft: the armadillo
    /// scute, the breeze rod, the mace, the trial key, the ominous bottle
    /// and the creaking's resin - all icons ship in the modern samples. The
    /// second port wave adds the copper golem's cargo (the copper ingot)
    /// and the bogged's ominous trial key.
    /// </summary>
    private static IReadOnlyList<ItemDefinition> PortItems() =>
    [
        new ItemDefinition { Id = "armadillo_scute", Category = "Items", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "breeze_rod", Category = "Items", Rarity = "RARE" },
        new ItemDefinition { Id = "mace", Category = "Equipment", Rarity = "LEGENDARY" },
        new ItemDefinition { Id = "trial_key", Category = "Items", Rarity = "RARE" },
        new ItemDefinition { Id = "ominous_bottle", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "resin_clump", Category = "Nature", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "copper_ingot", Category = "Items", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "ominous_trial_key", Category = "Items", Rarity = "EPIC" },
    ];

    /// <summary>
    /// The armadillo: the badlands' rolling scute - its scute is the
    /// signature drop, with seeds and slime balls around it. The modern
    /// samples' own rig and idle, nothing adapted.
    /// </summary>
    private static MobDefinition ArmadilloMob() => new()
    {
        Id = "armadillo",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("armadillo_scute")], Chance = 130 },
                new TappableDropSet { Items = [WheatSeedsItemId], Chance = 90 },
                new TappableDropSet { Items = [SlimeBallItemId], Chance = 50 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("armadillo_scute"), WheatSeedsItemId], Chance = 60 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("armadillo_scute"), new TappableItemCount(1, 2) },
                { WheatSeedsItemId, new TappableItemCount(1, 3) },
                { SlimeBallItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The breeze: the trial chambers' wind - the breeze rod is its
    /// signature loot, with echo shards and a trial key as the rare finds.
    /// </summary>
    private static MobDefinition BreezeMob() => new()
    {
        Id = "breeze",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("breeze_rod")], Chance = 130 },
                new TappableDropSet { Items = [ArrowItemId], Chance = 80 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("echo_shard")], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("trial_key")], Chance = 25 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("breeze_rod"), new TappableItemCount(1, 2) },
                { ArrowItemId, new TappableItemCount(2, 5) },
                { ContentInjector.ItemUuid("echo_shard"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("trial_key"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The creaking: the pale garden's guardian - the resin clumps are its
    /// signature loot, with bones left over from the adventurers it caught.
    /// </summary>
    private static MobDefinition CreakingMob() => new()
    {
        Id = "creaking",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("resin_clump")], Chance = 130 },
                new TappableDropSet { Items = [BoneItemId], Chance = 70 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("resin_clump"), BoneItemId], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ominous_bottle")], Chance = 15 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("resin_clump"), new TappableItemCount(1, 3) },
                { BoneItemId, new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("ominous_bottle"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The happy ghast: the friendly flyer - it HOVERS on the map (the fly
    /// height three blocks up, the same hover the allay and the ender
    /// crystal ride) and its harness-era leather is the signature loot.
    /// </summary>
    private static MobDefinition HappyGhastMob() => new()
    {
        Id = "happy_ghast",
        Animations = "auto",
        Fly = 3,
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [LeatherItemId], Chance = 130 },
                new TappableDropSet { Items = [SlimeBallItemId], Chance = 60 },
                new TappableDropSet { Items = [LeatherItemId, SlimeBallItemId], Chance = 50 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { LeatherItemId, new TappableItemCount(1, 3) },
                { SlimeBallItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The bogged: the swamp's trial-chamber skeleton - a family mob, its
    /// geometry file declares the skeleton's id and its animations ride
    /// the shared skeleton-family machinery. The ominous trial key is its
    /// signature loot, with bones and arrows around it.
    /// </summary>
    private static MobDefinition BoggedMob() => new()
    {
        Id = "bogged",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ominous_trial_key")], Chance = 25 },
                new TappableDropSet { Items = [BoneItemId], Chance = 100 },
                new TappableDropSet { Items = [ArrowItemId], Chance = 80 },
                new TappableDropSet { Items = [BoneItemId, ArrowItemId], Chance = 60 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("ominous_trial_key"), new TappableItemCount(1, 1) },
                { BoneItemId, new TappableItemCount(1, 2) },
                { ArrowItemId, new TappableItemCount(2, 5) },
            },
        },
    };

    /// <summary>
    /// The copper golem: the copper age's little sorter - a multi-rig mob
    /// (its walk, sit and star poses, the flower it carries) whose copper
    /// ingots are the signature loot, with the redstone and iron it swallows
    /// while it sorts.
    /// </summary>
    private static MobDefinition CopperGolemMob() => new()
    {
        Id = "copper_golem",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("copper_ingot")], Chance = 130 },
                new TappableDropSet { Items = [RedstoneItemId], Chance = 70 },
                new TappableDropSet { Items = [IronIngotItemId], Chance = 50 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("copper_ingot"), RedstoneItemId], Chance = 60 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("copper_ingot"), new TappableItemCount(1, 3) },
                { RedstoneItemId, new TappableItemCount(1, 4) },
                { IronIngotItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The ender crystal: the end's crown - it floats a block up spinning
    /// (its own move animation loops on the map, the fly hover lifts it to
    /// the height it keeps above its bedrock frame) and drops the end's
    /// premium chain, the end adventure crystal included.
    /// </summary>
    private static MobDefinition EnderCrystalMob() => new()
    {
        Id = "ender_crystal",
        Animations = "auto",
        Fly = 1,
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_eye")], Chance = 100 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl")], Chance = 80 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("popped_chorus_fruit")], Chance = 60 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("shulker_shell")], Chance = 40 },
                new TappableDropSet { Items = [ContentInjector.ItemUuid("adventure_crystal_end")], Chance = 25 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ContentInjector.ItemUuid("ender_eye"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("ender_pearl"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("popped_chorus_fruit"), new TappableItemCount(1, 2) },
                { ContentInjector.ItemUuid("shulker_shell"), new TappableItemCount(1, 1) },
                { ContentInjector.ItemUuid("adventure_crystal_end"), new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The NE wave's first nether block tappable: a mound of solid gold that
    /// spawns ONLY while the nether event runs (the lava terrain gate opens
    /// with the event) - gold ingots, nuggets, the netherite scrap.
    /// </summary>
    private static BlockTappableDefinition GoldBlockTappable()
    {
        var dropSets = new List<TappableDropSet>
        {
            new() { Items = [GoldIngotItemId], Chance = 120 },
            new() { Items = [GoldNuggetItemId], Chance = 90 },
            new() { Items = [ContentInjector.ItemUuid("netherite_scrap")], Chance = 25 },
            new() { Items = [GlowstoneDustItemId], Chance = 40 },
            new() { Items = [QuartzItemId], Chance = 35 },
            new() { Items = [GoldBlockItemId], Chance = 15 },
            new() { Items = [ContentInjector.ItemUuid("netherite_ingot")], Chance = 4 },
        };
        var itemCounts = new Dictionary<string, TappableItemCount>
        {
            { GoldIngotItemId, new TappableItemCount(2, 5) },
            { GoldNuggetItemId, new TappableItemCount(3, 8) },
            { ContentInjector.ItemUuid("netherite_scrap"), new TappableItemCount(1, 1) },
            { GlowstoneDustItemId, new TappableItemCount(2, 5) },
            { QuartzItemId, new TappableItemCount(2, 4) },
            { GoldBlockItemId, new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("netherite_ingot"), new TappableItemCount(1, 1) },
        };

        return new BlockTappableDefinition
        {
            Id = "gold_block",
            CloneFrom = "sand_mound",
            Terrain = "lava",
            TextureStages = ["gold_block", "gold_block", "gold_block"],
            Tappable = new TappableDefinition { DropSets = dropSets, ItemCounts = itemCounts },
        };
    }

    /// <summary>
    /// The NE wave's nether chest: the pack's own chest cloned and purpled,
    /// spawning ONLY while the nether event runs - the only other source of
    /// the netherite besides the golden tappables' jackpot.
    /// </summary>
    private static BlockTappableDefinition NetherChestTappable()
    {
        var dropSets = new List<TappableDropSet>
        {
            new() { Items = [ContentInjector.ItemUuid("netherite_scrap")], Chance = 80 },
            new() { Items = [QuartzItemId], Chance = 90 },
            new() { Items = [GoldIngotItemId], Chance = 70 },
            new() { Items = [ContentInjector.ItemUuid("glow_ink_sac")], Chance = 40 },
            new() { Items = [ContentInjector.ItemUuid("echo_shard")], Chance = 30 },
            new() { Items = [ContentInjector.ItemUuid("netherite_ingot")], Chance = 6 },
            new() { Items = [ContentInjector.ItemUuid("adventure_crystal_nether")], Chance = 10 },
        };
        var itemCounts = new Dictionary<string, TappableItemCount>
        {
            { ContentInjector.ItemUuid("netherite_scrap"), new TappableItemCount(1, 2) },
            { QuartzItemId, new TappableItemCount(2, 4) },
            { GoldIngotItemId, new TappableItemCount(1, 3) },
            { ContentInjector.ItemUuid("glow_ink_sac"), new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("echo_shard"), new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("netherite_ingot"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("adventure_crystal_nether"), new TappableItemCount(1, 1) },
        };

        return new BlockTappableDefinition
        {
            Id = "nether_chest",
            CloneFrom = "chest",
            Terrain = "lava",
            Tint = "#a06ec9",
            Tappable = new TappableDefinition { DropSets = dropSets, ItemCounts = itemCounts },
        };
    }

    /// <summary>
    /// The golden tappables: 1.5% of spawns come out gilded (the gold-blended
    /// map pin and the base's epic vignette) and dig the jackpot table below
    /// - premium materials at gold weights, the netherite and the discs at
    /// jackpot weights, the nether crystal to bank the NE event with.
    /// </summary>
    private static GoldenTappablesDefinition GoldenTappables() => new()
    {
        ChancePerMille = 15,
        DropSets =
        [
            new TappableDropSet { Items = [GoldIngotItemId], Chance = 100 },
            new TappableDropSet { Items = [GoldNuggetItemId], Chance = 60 },
            new TappableDropSet { Items = [GlowstoneDustItemId], Chance = 50 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("amethyst_shard")], Chance = 40 },
            new TappableDropSet { Items = [GoldBlockItemId], Chance = 30 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("glow_ink_sac")], Chance = 30 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("echo_shard")], Chance = 25 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("goat_horn")], Chance = 20 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("netherite_scrap")], Chance = 15 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("music_disc_relic")], Chance = 10 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("music_disc_pigstep")], Chance = 8 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("music_disc_otherside")], Chance = 8 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("music_disc_5")], Chance = 8 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("netherite_ingot")], Chance = 5 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("adventure_crystal_nether")], Chance = 5 },
            // the end's share of the jackpot: pearls and eyes at gold weights,
            // the shells at the netherite weight
            new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_pearl")], Chance = 40 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("ender_eye")], Chance = 25 },
            new TappableDropSet { Items = [ContentInjector.ItemUuid("shulker_shell")], Chance = 15 },
        ],
        ItemCounts = new Dictionary<string, TappableItemCount>
        {
            { GoldIngotItemId, new TappableItemCount(3, 6) },
            { GoldNuggetItemId, new TappableItemCount(6, 12) },
            { GlowstoneDustItemId, new TappableItemCount(4, 9) },
            { ContentInjector.ItemUuid("amethyst_shard"), new TappableItemCount(2, 4) },
            { GoldBlockItemId, new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("glow_ink_sac"), new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("echo_shard"), new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("goat_horn"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("netherite_scrap"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("ender_pearl"), new TappableItemCount(2, 5) },
            { ContentInjector.ItemUuid("ender_eye"), new TappableItemCount(1, 2) },
            { ContentInjector.ItemUuid("shulker_shell"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("music_disc_relic"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("music_disc_pigstep"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("music_disc_otherside"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("music_disc_5"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("netherite_ingot"), new TappableItemCount(1, 1) },
            { ContentInjector.ItemUuid("adventure_crystal_nether"), new TappableItemCount(1, 1) },
        },
    };

    /// <summary>
    /// Gives a definition mob its collection profile: the spawn-egg MOB item
    /// with its bestiary journal entry (the tinted-egg icon, the health, the
    /// biome and the behavior). The mob keeps its own terrain when the call
    /// does not pin one - the strider arrives from its definition with
    /// <c>lava</c> (the nether event's reservation) and a defaulted
    /// <paramref name="terrain"/> here must not clobber it back to land.
    /// The mob's own egg rides EVERY tap award - the MCE collection loop
    /// is "tap the camel, get the camel": the themed loot is the bonus, not
    /// the prize.
    /// </summary>
    private static MobDefinition WithCollection(
        MobDefinition mob, string eggTint, int health, string biome, int order, string behavior = "PASSIVE", string rarity = "RARE", string? terrain = null)
    {
        string egg = ContentInjector.ItemUuid(mob.Id);
        TappableDefinition tappable = mob.Tappable is { } config
            ? config with
            {
                // the mob's own egg joins every drop set: whichever themed
                // table the tap rolls, the camel comes with it (one egg, the
                // stack pinned 1-1) - "from the camel should drop literally
                // the camel, as it is in MCE" was the field report
                DropSets = [.. config.DropSets.Select(set => set with { Items = [.. set.Items, egg] })],
                ItemCounts = new Dictionary<string, TappableItemCount>(config.ItemCounts) { [egg] = new TappableItemCount(1, 1) },
            }
            : null;

        return mob with { Tappable = tappable, Terrain = terrain ?? mob.Terrain, Collection = new MobCollectionDefinition { EggTint = eggTint, Health = health, Biome = biome, Behavior = behavior, Order = order, Rarity = rarity } };
    }

    /// <summary>The wave-three catalog UUID of the brush tool.</summary>
    private const string BrushItemId = "67ad33ed-970e-57c8-bff0-174c03346700";             // minecraft:brush (ContentInjector.ItemUuid)

    /// <summary>The brush recipe's catalog id.</summary>
    private const string BrushRecipeId = "65712653-a81f-5889-a8a5-43edfad43078";

    /// <summary>The 20 pottery sherds - the suspicious sand's signature loot.</summary>
    private static readonly string[] PotterySherds =
    [
        "angler_pottery_sherd", "archer_pottery_sherd", "arms_up_pottery_sherd", "blade_pottery_sherd",
        "brewer_pottery_sherd", "burn_pottery_sherd", "danger_pottery_sherd", "explorer_pottery_sherd",
        "friend_pottery_sherd", "heart_pottery_sherd", "heartbreak_pottery_sherd", "howl_pottery_sherd",
        "miner_pottery_sherd", "mourner_pottery_sherd", "plenty_pottery_sherd", "prize_pottery_sherd",
        "sheaf_pottery_sherd", "shelter_pottery_sherd", "skull_pottery_sherd", "snort_pottery_sherd",
    ];

    /// <summary>
    /// The wave-three items: the 1.20 collectibles that exist only as catalog
    /// entries and item icons (the discs, the archaeology loot, the netherite
    /// materials) plus the brush tool itself. Icons come from bedrock-samples;
    /// the licensed discs, the glow ink sac and the nether crystal fall back
    /// to staticdata-extras/item_icons.
    /// </summary>
    private static IReadOnlyList<ItemDefinition> WaveThreeItems() =>
    [
        // the music discs (relic's icon ships in samples; pigstep, otherside
        // and 5 are music-licensed - own icons from staticdata-extras)
        new ItemDefinition { Id = "music_disc_relic", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "music_disc_pigstep", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "music_disc_otherside", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "music_disc_5", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "goat_horn", Category = "Equipment", Rarity = "RARE" },
        new ItemDefinition { Id = "echo_shard", Category = "Items", Rarity = "RARE" },
        new ItemDefinition { Id = "recovery_compass", Category = "Equipment", Rarity = "RARE", IconId = "recovery_compass_item" },
        new ItemDefinition { Id = "amethyst_shard", Category = "Nature", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "glow_berries", Category = "Nature", Rarity = "COMMON" },
        new ItemDefinition { Id = "torchflower_seeds", Category = "Nature", Rarity = "UNCOMMON" },
        new ItemDefinition { Id = "pitcher_pod", Category = "Nature", Rarity = "RARE" },
        new ItemDefinition { Id = "netherite_scrap", Category = "Items", Rarity = "EPIC" },
        new ItemDefinition { Id = "netherite_ingot", Category = "Items", Rarity = "LEGENDARY" },
        new ItemDefinition { Id = "glow_ink_sac", Category = "Nature", Rarity = "UNCOMMON" },
        // the nether event's activator (useful from the NE wave; the golden
        // tappables, the challenge chains, the login day and the shop hand
        // it out): an ADVENTURE_SCROLL crystal with the vanilla bare name,
        // so the client lists it in the Adventures tab and its use rides
        // the adventure-scrolls endpoint - which opens the window
        new ItemDefinition { Id = "adventure_crystal_nether", Name = "adventure_crystal_nether", Type = "ADVENTURE_SCROLL", Category = "Items", Rarity = "LEGENDARY" },
        // the brush: three digs per craft, the archaeology gate
        new ItemDefinition
        {
            Id = "brush",
            Category = "Equipment",
            Rarity = "UNCOMMON",
            Type = "TOOL",
            CatalogCategory = "EQUIPMENT",
            Tool = new ToolDefinition { BlockDamage = 1, MobDamage = 0, MaxWear = 3 },
        },
        // the 20 pottery sherds - brush the suspicious sand for them
        .. PotterySherds.Select(sherd => new ItemDefinition { Id = sherd, Category = "Items", Rarity = "RARE" }),
    ];

    /// <summary>
    /// The suspicious sand: a block tappable cloned from the pack's own sand
    /// mound, spawning on sand pixels only. The tap re-rolls against the
    /// player's brush (ApiServer): brushless digs give a clay ball, brushed
    /// digs the full table below - the sherds' only source, the seeds and the
    /// pod's only source.
    /// </summary>
    private static BlockTappableDefinition SuspiciousSandTappable()
    {
        var dropSets = new List<TappableDropSet>();
        var itemCounts = new Dictionary<string, TappableItemCount>();

        // the sherds carry most of the weight: ~a 55% dig finds one
        foreach (string sherd in PotterySherds)
        {
            string uuid = ContentInjector.ItemUuid(sherd);
            dropSets.Add(new TappableDropSet { Items = [uuid], Chance = 20 });
            itemCounts[uuid] = new TappableItemCount(1, 1);
        }

        foreach ((string item, int chance, TappableItemCount count) in new (string, int, TappableItemCount)[]
                 {
                     (ClayBallItemId, 140, new TappableItemCount(1, 2)),
                     (ClayItemId, 60, new TappableItemCount(1, 2)),
                     (ContentInjector.ItemUuid("torchflower_seeds"), 70, new TappableItemCount(1, 2)),
                     (ContentInjector.ItemUuid("pitcher_pod"), 40, new TappableItemCount(1, 1)),
                     (ContentInjector.ItemUuid("amethyst_shard"), 35, new TappableItemCount(1, 2)),
                     (ContentInjector.ItemUuid("glow_ink_sac"), 25, new TappableItemCount(1, 1)),
                     (ContentInjector.ItemUuid("echo_shard"), 15, new TappableItemCount(1, 1)),
                 })
        {
            dropSets.Add(new TappableDropSet { Items = [item], Chance = chance });
            itemCounts[item] = count;
        }

        return new BlockTappableDefinition
        {
            Id = "suspicious_sand",
            Terrain = "sand",
            TextureStages = ["suspicious_sand_0", "suspicious_sand_1", "suspicious_sand_2", "suspicious_sand_3"],
            Tappable = new TappableDefinition { DropSets = dropSets, ItemCounts = itemCounts },
        };
    }

    /// <summary>
    /// The brush recipe: feather + stick + gold ingot (the vanilla copper
    /// has no 0.33 catalog item, so the gold stands in for it), a minute on
    /// the crafting table.
    /// </summary>
    private static CraftingRecipeDefinition BrushRecipe() => new()
    {
        Id = BrushRecipeId,
        Category = "EQUIPMENT",
        Duration = 60,
        Ingredients =
        [
            new CraftingIngredientDefinition { Count = 1, PossibleItemIds = [FeatherItemId] },
            new CraftingIngredientDefinition { Count = 1, PossibleItemIds = [StickItemId] },
            new CraftingIngredientDefinition { Count = 1, PossibleItemIds = [GoldIngotItemId] },
        ],
        Output = new CraftingOutputDefinition { ItemId = BrushItemId, Count = 1 },
    };

    /// <summary>The sniffer, exactly the first wave shipped it.</summary>
    private static MobDefinition SnifferMob() => new()
    {
        Id = "sniffer",
        Animations = "verbatim",
        // the sniffer is a creature of forests and spring: eight times as
        // common under the trees, eight times as common in spring (and
        // correspondingly rare elsewhere and off-season)
        BiomeWeights = new Dictionary<string, int> { ["forest"] = 8 },
        SeasonWeights = new Dictionary<string, int> { ["spring"] = 8 },
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [WheatSeedsItemId], Chance = 140 },
                new TappableDropSet { Items = [BeetrootSeedsItemId], Chance = 120 },
                new TappableDropSet { Items = [PumpkinSeedsItemId], Chance = 90 },
                new TappableDropSet { Items = [MelonSeedsItemId], Chance = 80 },
                new TappableDropSet { Items = [WheatSeedsItemId, BeetrootSeedsItemId], Chance = 60 },
                new TappableDropSet { Items = [BoneItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { WheatSeedsItemId, new TappableItemCount(1, 3) },
                { BeetrootSeedsItemId, new TappableItemCount(1, 3) },
                { PumpkinSeedsItemId, new TappableItemCount(1, 2) },
                { MelonSeedsItemId, new TappableItemCount(1, 2) },
                { BoneItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>The camel, exactly the first wave shipped it.</summary>
    private static MobDefinition CamelMob() => new()
    {
        Id = "camel",
        Animations = "verbatim",
        // the camel is a creature of sand and summer: eight times as common
        // on beaches and deserts, eight times as common in summer
        BiomeWeights = new Dictionary<string, int> { ["sand"] = 8 },
        SeasonWeights = new Dictionary<string, int> { ["summer"] = 8 },
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [SandItemId], Chance = 150 },
                new TappableDropSet { Items = [BoneItemId], Chance = 120 },
                new TappableDropSet { Items = [LeatherItemId], Chance = 90 },
                new TappableDropSet { Items = [CactusItemId], Chance = 70 },
                new TappableDropSet { Items = [SandItemId, BoneItemId], Chance = 50 },
                new TappableDropSet { Items = [LeatherItemId, CactusItemId], Chance = 20 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { SandItemId, new TappableItemCount(1, 3) },
                { BoneItemId, new TappableItemCount(1, 2) },
                { LeatherItemId, new TappableItemCount(1, 2) },
                { CactusItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The goat: a farm animal in the sheep/cow mold - wheat, wool and seeds,
    /// with the MCE horn as its signature drop (a rare catalog item).
    /// </summary>
    private static MobDefinition GoatMob() => new()
    {
        Id = "goat",
        Animations = "auto",
        // the goat is a creature of mountains and winter: eight times as
        // common on the painted rock, eight times as common in the snowy
        // months (the map is snow-covered exactly then)
        BiomeWeights = new Dictionary<string, int> { ["mountain"] = 8 },
        SeasonWeights = new Dictionary<string, int> { ["winter"] = 8 },
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [WheatItemId], Chance = 140 },
                new TappableDropSet { Items = [WoolItemId], Chance = 120 },
                new TappableDropSet { Items = [WheatSeedsItemId], Chance = 90 },
                new TappableDropSet { Items = [HornItemId], Chance = 80 },
                new TappableDropSet { Items = [WheatItemId, WoolItemId], Chance = 60 },
                new TappableDropSet { Items = [HornItemId, WheatSeedsItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { WheatItemId, new TappableItemCount(1, 3) },
                { WoolItemId, new TappableItemCount(1, 3) },
                { WheatSeedsItemId, new TappableItemCount(1, 2) },
                { HornItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The allay: a collector sprite - sticks, paper, a feather, seeds, and
    /// the noteblock it dances around as the rare finale. It flies on the
    /// map: the map actor hangs two blocks up, bobbing on its flight
    /// animation, instead of standing on the ground.
    /// </summary>
    private static MobDefinition AllayMob() => new()
    {
        Id = "allay",
        Animations = "auto",
        Fly = 2,
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [StickItemId], Chance = 140 },
                new TappableDropSet { Items = [PaperItemId], Chance = 120 },
                new TappableDropSet { Items = [WheatSeedsItemId], Chance = 90 },
                new TappableDropSet { Items = [FeatherItemId], Chance = 80 },
                new TappableDropSet { Items = [StickItemId, PaperItemId], Chance = 60 },
                new TappableDropSet { Items = [NoteBlockItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { StickItemId, new TappableItemCount(1, 3) },
                { PaperItemId, new TappableItemCount(1, 2) },
                { WheatSeedsItemId, new TappableItemCount(1, 2) },
                { FeatherItemId, new TappableItemCount(1, 2) },
                { NoteBlockItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The tadpole: pond drops - seagrass, the slimeball that feeds frogs,
    /// seeds and pond clay (there is no ink sac in the catalog to echo the
    /// squid, so the tappable leans on the pond instead).
    /// </summary>
    private static MobDefinition TadpoleMob() => new()
    {
        Id = "tadpole",
        Animations = "auto",
        Terrain = "water",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [SeagrassItemId], Chance = 140 },
                new TappableDropSet { Items = [SlimeBallItemId], Chance = 120 },
                new TappableDropSet { Items = [WheatSeedsItemId], Chance = 90 },
                new TappableDropSet { Items = [ClayBallItemId], Chance = 80 },
                new TappableDropSet { Items = [SeagrassItemId, SlimeBallItemId], Chance = 60 },
                new TappableDropSet { Items = [SeagrassItemId, ClayBallItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { SeagrassItemId, new TappableItemCount(1, 3) },
                { SlimeBallItemId, new TappableItemCount(1, 2) },
                { WheatSeedsItemId, new TappableItemCount(1, 2) },
                { ClayBallItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>The hoglin: pig-family drops - porkchop, leather, cooked porkchop and tusk bones.</summary>
    private static MobDefinition HoglinMob() => new()
    {
        Id = "hoglin",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [PorkchopItemId], Chance = 140 },
                new TappableDropSet { Items = [LeatherItemId], Chance = 120 },
                new TappableDropSet { Items = [CookedPorkchopItemId], Chance = 90 },
                new TappableDropSet { Items = [BoneItemId], Chance = 80 },
                new TappableDropSet { Items = [PorkchopItemId, LeatherItemId], Chance = 60 },
                new TappableDropSet { Items = [CookedPorkchopItemId, BoneItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { PorkchopItemId, new TappableItemCount(1, 3) },
                { LeatherItemId, new TappableItemCount(1, 3) },
                { CookedPorkchopItemId, new TappableItemCount(1, 2) },
                { BoneItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>The zoglin: the zombified end of the same pig - rotten flesh with porkchop and bone left over.</summary>
    private static MobDefinition ZoglinMob() => new()
    {
        Id = "zoglin",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [RottenFleshItemId], Chance = 140 },
                new TappableDropSet { Items = [PorkchopItemId], Chance = 120 },
                new TappableDropSet { Items = [BoneItemId], Chance = 90 },
                new TappableDropSet { Items = [RottenFleshItemId, PorkchopItemId], Chance = 80 },
                new TappableDropSet { Items = [RottenFleshItemId, BoneItemId], Chance = 60 },
                new TappableDropSet { Items = [PorkchopItemId, BoneItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { RottenFleshItemId, new TappableItemCount(1, 3) },
                { PorkchopItemId, new TappableItemCount(1, 2) },
                { BoneItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The piglin: gold-obsessed - nuggets, ingots, nether glowstone dust and
    /// a golden carrot, with the golden apple as the rare treat (no netherite
    /// scrap exists in the catalog, so gold stays the theme).
    /// </summary>
    private static MobDefinition PiglinMob() => new()
    {
        Id = "piglin",
        Animations = "verbatim",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [GoldNuggetItemId], Chance = 140 },
                new TappableDropSet { Items = [GoldIngotItemId], Chance = 120 },
                new TappableDropSet { Items = [GlowstoneDustItemId], Chance = 90 },
                new TappableDropSet { Items = [GoldenCarrotItemId], Chance = 80 },
                new TappableDropSet { Items = [GoldNuggetItemId, GoldIngotItemId], Chance = 60 },
                new TappableDropSet { Items = [GoldenAppleItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { GoldNuggetItemId, new TappableItemCount(1, 3) },
                { GoldIngotItemId, new TappableItemCount(1, 2) },
                { GlowstoneDustItemId, new TappableItemCount(1, 2) },
                { GoldenCarrotItemId, new TappableItemCount(1, 2) },
                { GoldenAppleItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The piglin brute: the same gold obsession, led by whole ingots and
    /// topped with the epic gold block as the jackpot.
    /// </summary>
    private static MobDefinition PiglinBruteMob() => new()
    {
        Id = "piglin_brute",
        Animations = "verbatim",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [GoldIngotItemId], Chance = 140 },
                new TappableDropSet { Items = [GoldNuggetItemId], Chance = 120 },
                new TappableDropSet { Items = [GlowstoneDustItemId], Chance = 90 },
                new TappableDropSet { Items = [GoldenCarrotItemId], Chance = 80 },
                new TappableDropSet { Items = [GoldIngotItemId, GoldNuggetItemId], Chance = 60 },
                new TappableDropSet { Items = [GoldBlockItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { GoldIngotItemId, new TappableItemCount(1, 3) },
                { GoldNuggetItemId, new TappableItemCount(1, 3) },
                { GlowstoneDustItemId, new TappableItemCount(1, 2) },
                { GoldenCarrotItemId, new TappableItemCount(1, 2) },
                { GoldBlockItemId, new TappableItemCount(1, 1) },
            },
        },
    };

    /// <summary>
    /// The frog: pond drops around the lily pad it sits on - waterlily,
    /// pond clay, the slimeball it eats, the egg (its frogspawn), and the
    /// cold variant's snowball as the rare treat. The tadpole already
    /// leans on seagrass and the slime, so the frog keeps its own pond
    /// set. "auto" animations: its controllers gate every state on
    /// server-side queries (is_in_water, is_croaking, is_eating_mob), so
    /// the pseudo-brain turns the croaking machine into a timed croak
    /// cycle - the dictionary's croak fragment - while the render
    /// controller pins the temperate skin.
    /// </summary>
    private static MobDefinition FrogMob() => new()
    {
        Id = "frog",
        Animations = "auto",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [WaterlilyItemId], Chance = 140 },
                new TappableDropSet { Items = [ClayItemId], Chance = 120 },
                new TappableDropSet { Items = [SlimeBallItemId], Chance = 90 },
                new TappableDropSet { Items = [EggItemId], Chance = 80 },
                new TappableDropSet { Items = [WaterlilyItemId, ClayItemId], Chance = 60 },
                new TappableDropSet { Items = [SnowballItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { WaterlilyItemId, new TappableItemCount(1, 3) },
                { ClayItemId, new TappableItemCount(1, 3) },
                { SlimeBallItemId, new TappableItemCount(1, 2) },
                { EggItemId, new TappableItemCount(1, 2) },
                { SnowballItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The axolotl: the fish it eats - clownfish, fish, salmon - plus the
    /// pond seagrass and clay as the rare treat. "verbatim" animations:
    /// its controllers are water-gated blend toggles, not timer machines,
    /// and they degrade gracefully when the server flags stay false on
    /// the old client - idle_floor and walk_floor play at full weight,
    /// the water variants simply never do. (The pseudo-brain would park
    /// the general machine on the looping play_dead animation forever -
    /// its completion query never fires on a looping animation - so
    /// verbatim is the safe choice; play_dead therefore never made it
    /// into the behavior dictionary.)
    /// </summary>
    private static MobDefinition AxolotlMob() => new()
    {
        Id = "axolotl",
        Animations = "verbatim",
        Terrain = "water",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [ClownfishItemId], Chance = 140 },
                new TappableDropSet { Items = [FishItemId], Chance = 120 },
                new TappableDropSet { Items = [SalmonItemId], Chance = 90 },
                new TappableDropSet { Items = [SeagrassItemId], Chance = 80 },
                new TappableDropSet { Items = [ClownfishItemId, SalmonItemId], Chance = 60 },
                new TappableDropSet { Items = [ClayBallItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { ClownfishItemId, new TappableItemCount(1, 3) },
                { FishItemId, new TappableItemCount(1, 3) },
                { SalmonItemId, new TappableItemCount(1, 2) },
                { SeagrassItemId, new TappableItemCount(1, 2) },
                { ClayBallItemId, new TappableItemCount(1, 2) },
            },
        },
    };

    /// <summary>
    /// The strider: nether drops led by the string it drops in vanilla,
    /// with netherbrick, the magma cream of the lava it walks on and the
    /// saddle's leather, topped with the epic quartz jackpot. "auto"
    /// animations degenerate to keeping its own scripts: the strider
    /// ships no animation_controllers file at all, so its animations
    /// play through the entity definition's scripts.animate the
    /// adaptation preserves (its pre_animation drives the bristle and
    /// walk variables). The render controller's shaking/saddled
    /// conditional pins to the base strider skin.
    /// </summary>
    private static MobDefinition StriderMob() => new()
    {
        Id = "strider",
        Animations = "auto",
        Terrain = "lava",
        Tappable = new TappableDefinition
        {
            DropSets =
            [
                new TappableDropSet { Items = [StringItemId], Chance = 140 },
                new TappableDropSet { Items = [NetherbrickItemId], Chance = 120 },
                new TappableDropSet { Items = [MagmaCreamItemId], Chance = 90 },
                new TappableDropSet { Items = [LeatherItemId], Chance = 80 },
                new TappableDropSet { Items = [StringItemId, NetherbrickItemId], Chance = 60 },
                new TappableDropSet { Items = [QuartzItemId], Chance = 30 },
            ],
            ItemCounts = new Dictionary<string, TappableItemCount>
            {
                { StringItemId, new TappableItemCount(1, 3) },
                { NetherbrickItemId, new TappableItemCount(1, 2) },
                { MagmaCreamItemId, new TappableItemCount(1, 2) },
                { LeatherItemId, new TappableItemCount(1, 2) },
                { QuartzItemId, new TappableItemCount(1, 1) },
            },
        },
    };

    // the same options ContentDefinition.Save writes with, so the editor's
    // pre-filled default is byte-compatible with what a save produces
    private static readonly JsonSerializerOptions DefinitionJson = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Serializes a definition exactly the way <see cref="ContentDefinition.Save"/>
    /// writes it - what the Content page pre-fills its editor with when no
    /// content-update.json exists yet.
    /// </summary>
    internal static string SerializeDefinition(ContentDefinition definition)
        => JsonSerializer.Serialize(definition, DefinitionJson);

    /// <summary>
    /// Validates definition JSON with the exact <see cref="ContentDefinition"/>
    /// rules WITHOUT touching content-update.json: the text is round-tripped
    /// through <see cref="ContentDefinition.TryLoad"/> on a temp file, so the
    /// Content page and api/content validate precisely what a later load
    /// would read. An invalid definition never reaches the disk - callers
    /// only save after this returns true.
    /// </summary>
    internal static bool TryValidateDefinitionJson(
        string json,
        [NotNullWhen(true)] out ContentDefinition? definition,
        [NotNullWhen(false)] out string? error)
    {
        definition = null;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "The definition is empty.";
            return false;
        }

        string tempPath = Path.Combine(Path.GetTempPath(), $"apace-content-update-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempPath, json);
            definition = ContentDefinition.TryLoad(tempPath);
            if (definition is null)
            {
                error = "The definition must be a content definition object, not null.";
                return false;
            }

            return true;
        }
        catch (ContentDefinitionException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (JsonException ex)
        {
            error = $"The JSON is malformed: {ex.Message}";
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Returns the built pack, downloading the samples and building it first
    /// if needed. Safe to call for every patch job - once built it is reused.
    /// </summary>
    public static async Task<string> EnsureBuiltAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (!IsBuilt)
        {
            Directory.CreateDirectory(ContentPacksDir);

            if (!Directory.Exists(SamplesResourcePackDir))
            {
                log?.Invoke($"Downloading bedrock-samples {SamplesTag} from Mojang's GitHub (one-time, ~100 MB)...");
                await DownloadSamplesAsync(cancellationToken);
            }

            log?.Invoke("Building the 1.20.4 client content pack...");
            Build(SamplesResourcePackDir);
            log?.Invoke($"Content pack ready: {OutputPath}");
        }

        return OutputPath;
    }

    private static async Task DownloadSamplesAsync(CancellationToken cancellationToken)
    {
        string zipPath = Path.Combine(ContentPacksDir, "bedrock-samples.zip");
        try
        {
            using (HttpResponseMessage response = await Http.GetAsync(SamplesUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using (FileStream fileStream = File.Create(zipPath))
                {
                    await response.Content.CopyToAsync(fileStream, cancellationToken);
                }
            }

            Log.Information($"[content-pack] downloaded bedrock-samples {SamplesTag} ({new FileInfo(zipPath).Length} bytes)");

            string extractDir = Path.Combine(ContentPacksDir, "samples-extract");
            if (Directory.Exists(extractDir))
            {
                Directory.Delete(extractDir, recursive: true);
            }

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            // the zipball wraps everything in a version-named root folder
            // (GitHub strips a leading "v" from the tag - e.g. tag v1.20.40.1
            // becomes bedrock-samples-1.20.40.1) - so never guess the name,
            // find whichever extracted folder holds the resource pack
            string wrapped = Directory.GetDirectories(extractDir)
                .FirstOrDefault(dir => Directory.Exists(Path.Combine(dir, "resource_pack")))
                ?? throw new InvalidOperationException("The bedrock-samples download has no resource_pack folder.");
            if (Directory.Exists(SamplesDir))
            {
                Directory.Delete(SamplesDir, recursive: true);
            }
            Directory.CreateDirectory(SamplesDir);
            Directory.Move(Path.Combine(wrapped, "resource_pack"), SamplesResourcePackDir);
            Directory.Delete(extractDir, recursive: true);
        }
        finally
        {
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }
        }
    }

    /// <summary>
    /// Assembles genoa.mcpack from the extracted samples and wraps it in the
    /// resourcepack.zip the patcher expects. Pure filesystem work over an
    /// already-extracted resource_pack folder - kept separate from the
    /// download so it can be unit tested. The mob list comes from the
    /// effective content definition.
    /// </summary>
    internal static void Build(string samplesResourcePackDir, string? outputPath = null)
    {
        outputPath ??= OutputPath;
        string mcpackPath = Path.Combine(Path.GetDirectoryName(outputPath)!, "genoa.mcpack");
        try
        {
            using (var mcpackStream = new FileStream(mcpackPath, FileMode.Create, FileAccess.Write))
            using (var mcpack = new ZipArchive(mcpackStream, ZipArchiveMode.Create))
            {
                // ZipArchive in Create mode cannot be queried for existing
                // entries - track them to keep the reuse mobs' shared rig
                // files from being written twice
                HashSet<string> addedEntries = new(StringComparer.Ordinal);
                foreach (MobDefinition mob in LoadContentDefinition().Mobs)
                {
                    AddMob(mcpack, samplesResourcePackDir, mob.Id, addedEntries);
                }
            }

            using (var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(mcpackPath, "genoa.mcpack");
            }
        }
        finally
        {
            if (File.Exists(mcpackPath))
            {
                File.Delete(mcpackPath);
            }
        }
    }

    private static void AddMob(ZipArchive mcpack, string samplesDir, string mob, HashSet<string> addedEntries)
    {
        // entity definition - the only file that needs adaptation for the
        // 1.16-era engine; everything else is copied verbatim from the
        // files the entity definition actually references (reuse mobs
        // render with a sibling's rig: the zoglin ships no files of its
        // own, the piglin brute only its texture and render controller)
        ContentInjector.EntityAssets assets = ContentInjector.ResolveEntityAssets(samplesDir, mob);

        AddAdaptedEntity(mcpack, Path.Combine(samplesDir, "entity", $"{mob}.entity.json"), mob, assets);

        // the strider ships no animation controllers at all - its entity
        // definition plays its animations through scripts.animate, and the
        // adapted entity keeps that list - so it contributes no
        // animation_controllers entry here either. Reuse mobs add their
        // controllers at the SIBLING's path (the path the entity
        // definition's controller names live under) so the entry dedupes
        // with the sibling's own, exactly like the wave-one mcpack did. A
        // family mob (the bogged - no controllers file under its own name)
        // contributes the MERGED controllers document at its own path
        // instead, and never duplicates the shared family files
        if (assets.MergedControllers is { } mergedControllers)
        {
            AddContentEntry(mcpack, assets.ControllersRelative!, mergedControllers, addedEntries);
        }
        else if (assets.ControllersSourceRelative is not null)
        {
            AddVerbatimEntry(mcpack, Path.Combine(samplesDir, assets.ControllersSourceRelative), assets.ControllersSourceRelative, addedEntries);
        }

        AddVerbatimEntry(mcpack, assets.GeometryFile, $"models/entity/{Path.GetFileName(assets.GeometryFile)}", addedEntries);
        AddTextureEntry(mcpack, assets.TextureFile, assets.TextureReference + ".png", addedEntries);

        // a family mob's animations merge under its own path too (the
        // bogged's references span the shared humanoid, zombie and
        // skeleton files); the own/sibling file rides verbatim at the
        // path the entity definition references
        if (assets.MergedAnimations is { } mergedAnimations)
        {
            AddContentEntry(mcpack, assets.AnimationsRelative, mergedAnimations, addedEntries);
        }
        else
        {
            AddVerbatimEntry(mcpack, Path.Combine(samplesDir, assets.AnimationsRelative), assets.AnimationsRelative, addedEntries);
        }

        // a variant mob's render controller selects its skin through
        // queries the old client never receives - pin it to the fixed skin
        // the resolver picked; statically-selecting controllers (every
        // wave-one mob's) copy verbatim, byte-identical
        string renderControllersPath = Path.Combine(samplesDir, assets.RenderControllersRelative);
        if (!addedEntries.Add(assets.RenderControllersRelative))
        {
            return; // a reuse mob sharing the sibling's render controller
        }

        string original = File.ReadAllText(renderControllersPath);
        string pinned = ContentInjector.FixVariantRenderControllerSkins(original);
        if (ReferenceEquals(pinned, original))
        {
            mcpack.CreateEntryFromFile(renderControllersPath, assets.RenderControllersRelative);
        }
        else
        {
            var entry = mcpack.CreateEntry(assets.RenderControllersRelative);
            using Stream entryStream = entry.Open();
            using var writer = new StreamWriter(entryStream, leaveOpen: true);
            writer.Write(pinned);
        }
    }

    private static void AddVerbatimEntry(ZipArchive mcpack, string sourcePath, string entryPath, HashSet<string> addedEntries)
    {
        // reuse mobs share the sibling's rig files - the sibling's own
        // entry already carries the identical content
        if (!addedEntries.Add(entryPath))
        {
            return;
        }

        mcpack.CreateEntryFromFile(sourcePath, entryPath);
    }

    /// <summary>
    /// The generated content entry (a family mob's merged animations or
    /// controllers document): written under the mob's own path, deduped
    /// by entry like the verbatim copies.
    /// </summary>
    private static void AddContentEntry(ZipArchive mcpack, string entryPath, string content, HashSet<string> addedEntries)
    {
        if (!addedEntries.Add(entryPath))
        {
            return;
        }

        var entry = mcpack.CreateEntry(entryPath);
        using Stream entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, leaveOpen: true);
        writer.Write(content);
    }

    /// <summary>
    /// The entity's texture entry: PNG sources copy verbatim, non-PNG
    /// samples textures (the enderman's TGA) decode and re-encode to PNG -
    /// the pack carries PNG names for every entity texture.
    /// </summary>
    private static void AddTextureEntry(ZipArchive mcpack, string sourcePath, string entryPath, HashSet<string> addedEntries)
    {
        if (!addedEntries.Add(entryPath))
        {
            return;
        }

        byte[] png = ContentInjector.TextureAsPngBytes(sourcePath);
        var entry = mcpack.CreateEntry(entryPath);
        using Stream entryStream = entry.Open();
        entryStream.Write(png, 0, png.Length);
    }

    private static void AddAdaptedEntity(
        ZipArchive mcpack,
        string entityPath,
        string mob,
        ContentInjector.EntityAssets assets)
    {
        var entry = mcpack.CreateEntry($"entity/{mob}.entity.json");
        using Stream entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, leaveOpen: true);
        writer.Write(ContentInjector.AdaptEntityDefinition(
            File.ReadAllText(entityPath),
            mob,
            fixedTexture: assets.TextureReference,
            keepOwnScripts: assets.ControllersRelative is null));
    }

    // ---------------------------------------------------------------------
    // Served genoa pack injection - the ApiServer serves
    // <staticdata>/resourcepacks/vanilla.zip to every client; injecting the
    // content there means already-patched clients get the new mobs and items
    // with a plain pack redownload (manifest version bump), no repatch.

    private const string CommunityPackUrl = "https://codeload.github.com/andiricum2/MC-Earth-Resourcepack/zip/HEAD";

    public static string ServedPackPath => Path.Combine(Program.StaticDataDir, "resourcepacks", "vanilla.zip");

    /// <summary>True when the served pack already carries the modern mobs.</summary>
    public static bool ServedPackHasModernMobs()
        => ServedPackHasContent(LoadContentDefinition(), ServedPackPath);

    /// <summary>
    /// True when the pack at the given path already carries everything the
    /// definition injects. Two layers of checks: the per-entry layer (every
    /// mob AND block tappable in the tappable metadata, the golden variants
    /// when the definition rolls them, every custom item in items_client.json)
    /// and the stamp layer - the pack's recorded pipeline version and
    /// definition hash must match the current pipeline and definition, so a
    /// pack injected by an older pipeline or an older definition (the allay
    /// before its fly fix; anything about an entry that changed without its
    /// id moving) re-injects on the next self-heal instead of passing the
    /// shallow check with stale bytes.
    /// </summary>
    internal static bool ServedPackHasContent(ContentDefinition definition, string packPath)
    {
        if (!File.Exists(packPath))
        {
            return false;
        }

        try
        {
            using var outer = ZipFile.OpenRead(packPath);
            var genoa = outer.GetEntry("genoa.mcpack");
            if (genoa is null)
            {
                return false;
            }

            using var inner = new ZipArchive(genoa.Open(), ZipArchiveMode.Read);

            string? metadata = ReadGenoaEntry(inner, "tappables/tappable_metadata.json");
            if (metadata is null
                || !definition.Mobs.All(mob => metadata.Contains($"genoa:{mob.Id}_tappable_map"))
                || !definition.Tappables.All(tappable => metadata.Contains($"genoa:{tappable.Id}_tappable_map")))
            {
                return false;
            }

            if (definition.Golden is not null && !metadata.Contains("_golden_tappable_map"))
            {
                return false;
            }

            if (definition.Items.Count > 0 || definition.VanillaCollections.Count > 0)
            {
                string? items = ReadGenoaEntry(inner, "items_client.json");
                if (items is null
                    || !definition.Items.All(item => items.Contains($"\"{item.Id}\""))
                    // the vanilla collection mobs' eggs must have landed too:
                    // the client resolves the bare item name into the pack's
                    // registries, so a pack predating the farm four's
                    // collection re-injects
                    || !definition.VanillaCollections.All(vanilla => items.Contains($"\"{vanilla.Id}\"")))
                {
                    return false;
                }
            }

            // the stamp: the pack must have been injected by the current
            // pipeline with exactly this definition - anything else carries
            // bytes the definition no longer describes
            string? stampText = ReadGenoaEntry(inner, ContentInjector.StampEntry);
            JsonNode? stamp = stampText is null ? null : JsonNode.Parse(stampText);
            if (stamp is null
                || stamp["pipeline"]?.GetValue<int>() != ContentInjector.PipelineVersion
                || stamp["stamp"]?.GetValue<string>() != ContentInjector.ComputeStamp(definition))
            {
                return false;
            }

            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool ServedPackHasContent(ContentDefinition definition)
        => ServedPackHasContent(definition, ServedPackPath);

    private static string? ReadGenoaEntry(ZipArchive genoa, string entryName)
    {
        using var stream = genoa.GetEntry(entryName)?.Open();
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Injects the definition's content into the served genoa pack.
    /// Builds the pack from the community reconstruction when the server has
    /// none, then runs <see cref="ContentInjector.Inject"/> - the tappable
    /// sets cloned from the pack's own cow tappable and re-pointed at the
    /// real mob geometry and texture from bedrock-samples, plus the item
    /// icons and client entries. The tappables spawn pool and the item
    /// catalog on the staticdata volume are rewritten from the same
    /// definition. The original pack is kept next to the new one as a backup.
    /// The injections are serialized: the settings-save path runs one while
    /// the tappable-generator startup self-heal may fire a background one
    /// right after a component restart - without the gate the two could
    /// interleave the vanilla.zip swap and corrupt it.
    /// </summary>
    private static readonly SemaphoreSlim InjectionGate = new(1, 1);

    public static async Task InjectIntoServedPackAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        await InjectionGate.WaitAsync(cancellationToken);
        try
        {
            await InjectIntoServedPackLockedAsync(log, cancellationToken);
        }
        finally
        {
            InjectionGate.Release();
        }
    }

    private static async Task InjectIntoServedPackLockedAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        ContentDefinition definition = LoadContentDefinition();

        // the tappables pool, the catalog entries and the crafting recipes
        // are pure definition data - refresh them first so the servers pick
        // the definition up even when the served pack is already current
        TappableWriter.WriteAll(definition, Path.Combine(Program.StaticDataDir, "tappables"));
        ContentInjector.WriteCatalogItems(definition, Path.Combine(Program.StaticDataDir, "catalog"));
        ContentInjector.WriteCatalogRecipes(definition.Crafting, Path.Combine(Program.StaticDataDir, "catalog"));

        if (ServedPackHasContent(definition))
        {
            log?.Invoke("The served resource pack already carries the 1.20.4 content.");
            return;
        }

        string packsDir = Path.GetDirectoryName(ServedPackPath)!;
        Directory.CreateDirectory(packsDir);

        if (!File.Exists(ServedPackPath))
        {
            log?.Invoke("No served resource pack yet - downloading the community genoa pack...");
            await DownloadCommunityPackAsync(cancellationToken);
        }

        string workDir = Path.Combine(Path.GetTempPath(), $"apace-genoa-{Guid.NewGuid():N}");
        try
        {
            // extract genoa.mcpack out of the served zip
            using (var outer = ZipFile.OpenRead(ServedPackPath))
            {
                var genoa = outer.GetEntry("genoa.mcpack")
                    ?? throw new InvalidOperationException("The served resource pack has no genoa.mcpack inside - it is not a Minecraft Earth resource pack.");
                using var inner = new ZipArchive(genoa.Open(), ZipArchiveMode.Read);
                inner.ExtractToDirectory(workDir, overwriteFiles: true);
            }

            // the mob geometry and textures come from the official samples
            if (!Directory.Exists(SamplesResourcePackDir))
            {
                log?.Invoke($"Downloading bedrock-samples {SamplesTag} from Mojang's GitHub (one-time)...");
                Directory.CreateDirectory(ContentPacksDir);
                await DownloadSamplesAsync(cancellationToken);
            }

            ContentInjector.Inject(definition, workDir, SamplesResourcePackDir, message => log?.Invoke(message), ExtrasIconsDir());

            // swap the served pack in, keeping the previous one as a backup.
            // The cross-process gate covers the swap itself - the tappables
            // generator may be swapping the map palette for a nether window
            // at the same moment
            ServedPackSurgery.Gated<object?>(() =>
            {
                string backup = ServedPackPath + ".bak-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                if (File.Exists(ServedPackPath))
                {
                    File.Move(ServedPackPath, backup);
                }

                string swapped = Path.Combine(Path.GetTempPath(), $"genoa-{Guid.NewGuid():N}.mcpack");
                try
                {
                    ZipFile.CreateFromDirectory(workDir, swapped);
                    using (var output = new FileStream(ServedPackPath, FileMode.Create, FileAccess.Write))
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                    {
                        zip.CreateEntryFromFile(swapped, "genoa.mcpack");
                    }
                }
                finally
                {
                    File.Delete(swapped);
                }

                log?.Invoke($"Served resource pack updated (previous one kept as {Path.GetFileName(backup)}). Clients pick it up on their next pack sync.");
                return null;
            });
        }
        finally
        {
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static async Task DownloadCommunityPackAsync(CancellationToken cancellationToken)
    {
        string zipPath = Path.Combine(Path.GetTempPath(), $"apace-community-{Guid.NewGuid():N}.zip");
        string extractDir = Path.Combine(Path.GetTempPath(), $"apace-community-{Guid.NewGuid():N}");
        try
        {
            using (HttpResponseMessage response = await Http.GetAsync(CommunityPackUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using FileStream fileStream = File.Create(zipPath);
                await response.Content.CopyToAsync(fileStream, cancellationToken);
            }

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            // the zipball wraps everything in <repo>-<sha>/ - that folder IS the pack
            string packRoot = Directory.GetDirectories(extractDir).FirstOrDefault()
                ?? throw new InvalidOperationException("The community pack download is empty.");
            if (!File.Exists(Path.Combine(packRoot, "manifest.json")))
            {
                throw new InvalidOperationException("The community pack download has no manifest.json.");
            }

            string mcpackPath = ServedPackPath + ".tmp";
            if (File.Exists(mcpackPath))
            {
                File.Delete(mcpackPath);
            }
            ZipFile.CreateFromDirectory(packRoot, mcpackPath);
            using (var output = new FileStream(ServedPackPath, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(mcpackPath, "genoa.mcpack");
            }
            File.Delete(mcpackPath);
        }
        finally
        {
            try
            {
                File.Delete(zipPath);
                Directory.Delete(extractDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// The testable core of <see cref="InjectIntoServedPackAsync"/>: mutates
    /// an extracted genoa pack directory in place - the definition's
    /// tappable sets and items, the metadata, the bumped manifest version
    /// and the regenerated indexes.
    /// </summary>
    internal static void InjectTappables(string packDir, string samplesDir, Action<string>? log = null)
        => ContentInjector.Inject(LoadContentDefinition(), packDir, samplesDir, log, ExtrasIconsDir());

    // ---------------------------------------------------------------------
    // applying the whole pipeline (the Content page's Apply button and
    // api/content/apply both land here)

    /// <summary>
    /// Rewrites the definition-derived server data - the tappables/modern
    /// pool files and the catalog items - without touching the served pack
    /// or the bridge registries. This data lives in the container layer: an
    /// image update wipes it while the served pack survives on the
    /// persistent volume, so the save-settings injection path (which only
    /// runs while the pack lacks the content) never restores it. The
    /// tappable-generator start calls this, so the pool self-heals from
    /// the effective definition instead of silently emptying out.
    /// </summary>
    public static void RefreshDefinitionData()
    {
        ContentDefinition definition = LoadContentDefinition();
        TappableWriter.WriteAll(definition, Path.Combine(Program.StaticDataDir, "tappables"));
        ContentInjector.WriteCatalogItems(definition, Path.Combine(Program.StaticDataDir, "catalog"));
        ContentInjector.WriteCatalogRecipes(definition.Crafting, Path.Combine(Program.StaticDataDir, "catalog"));
    }

    /// <summary>
    /// The operator-shipped item icons for the items bedrock-samples carries
    /// no icon for - the music-licensed discs, the glow ink sac, the nether
    /// crystal. Two layout shapes carry them: a deployment's publish
    /// flattens staticdata-extras onto staticdata (publish.ps1), so the icons
    /// sit at staticdata/item_icons next to the running binary; a dev
    /// checkout keeps them at staticdata-extras/item_icons above it. Null
    /// when neither sits above the start directory.
    /// </summary>
    internal static string? ExtrasIconsDir(string? startDir = null)
    {
        for (string? dir = startDir ?? AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string overlay = Path.Combine(dir, "staticdata", "item_icons");
            if (Directory.Exists(overlay))
            {
                return overlay;
            }

            string candidate = Path.Combine(dir, "staticdata-extras", "item_icons");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Bumps the served pack's manifest patch version so every client
    /// redownloads it on the next pack sync - the operator's "push the
    /// update to everyone" button. No content changes: the pack already
    /// carries the definition (Apply content put it there); only the
    /// version number moves, which is exactly what the client's pack cache
    /// keys on. Serialized with the injections through the same gate.
    /// </summary>
    internal static async Task PushServedPackToClientsAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ServedPackPath))
        {
            throw new InvalidOperationException("No served resource pack yet - run Apply content first.");
        }

        await InjectionGate.WaitAsync(cancellationToken);
        try
        {
            // extract - bump - swap through the shared surgery: the
            // cross-process gate inside serializes against the tappables
            // generator's palette swaps
            ServedPackSurgery.Mutate(
                ServedPackPath,
                packDir =>
                {
                    ContentInjector.BumpManifestVersion(packDir);
                    log?.Invoke("Bumped the pack's manifest version - clients will see the pack as updated.");
                },
                message => log?.Invoke(message.Replace("Served resource pack updated", "Served resource pack re-announced") + " Every client picks the new pack up on its next pack sync or login - no cache clearing, no reinstall."));
        }
        finally
        {
            InjectionGate.Release();
        }
    }

    /// <summary>
    /// Swaps the served pack's GPS map palette to a theme and bumps the
    /// manifest version so every client redownloads the pack: the nether
    /// event opens with <c>"nether"</c> and closes with the definition's
    /// steady-state theme. Serialized with the injections through the same
    /// in-process gate; the shared surgery adds the cross-process gate.
    /// </summary>
    internal static async Task ApplyMapThemeAsync(string? theme, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ServedPackPath))
        {
            log?.Invoke("No served resource pack yet - the map theme applies on the next content injection.");
            return;
        }

        await InjectionGate.WaitAsync(cancellationToken);
        try
        {
            string normalized = ContentInjector.ThemeName(theme);
            ServedPackSurgery.ApplyMapTheme(ServedPackPath, theme, message => log?.Invoke(message));
            log?.Invoke($"The GPS map palette is now '{normalized}' - clients pick it up on their next pack sync or login.");
        }
        finally
        {
            InjectionGate.Release();
        }
    }

    /// <summary>
    /// Runs the whole content pipeline for the effective definition: rewrites
    /// the tappable spawn pool on the staticdata volume, injects the
    /// definition into the served client pack
    /// (<see cref="InjectIntoServedPackAsync"/> - idempotent, so this never
    /// conflicts with the ModernMobs toggle in the server options), and
    /// patches the fountain bridge jar's embedded registries plus the C#
    /// side registry copies (<see cref="BridgeRegistryPatcher"/>). The bridge
    /// jar step is skipped with a visible warning line when no fountain jar is
    /// installed - the rest of the pipeline still runs. Everything the
    /// definition changes needs the Api server and the tappables generator
    /// (and, for buildplate mobs, the buildplate bridge) restarted to fully
    /// apply.
    /// </summary>
    internal static async Task ApplyContentAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        ContentDefinition definition = LoadContentDefinition();
        log?.Invoke($"Applying the content definition: {definition.Mobs.Count} mob(s), {definition.Items.Count} item(s), {definition.Tappables.Count} block tappable(s), {definition.Crafting.Count} crafting recipe(s), {definition.BlockMappings.Count} block mapping(s).");

        // the tappables pool is pure definition data - rewrite it first so the
        // tappables generator picks the definition up even when the served
        // pack below turns out to be current already (idempotent)
        log?.Invoke("Writing the tappable spawn pool...");
        TappableWriter.WriteAll(definition, Path.Combine(Program.StaticDataDir, "tappables"));

        // the served client pack + the catalog entries (idempotent)
        await InjectIntoServedPackAsync(log, cancellationToken);

        // the bridge registries: buildplate mobs only exist in-game once the
        // fountain jar's embedded registries (and the C# copies) know them
        if (FindBridgeJar() is { } bridgeJar)
        {
            log?.Invoke($"Patching the bridge registries in {Path.GetFileName(bridgeJar)}...");
            BridgeRegistryPatcher.PatchBridgeJar(bridgeJar, definition, log);
        }
        else
        {
            log?.Invoke("[WRN] No fountain bridge jar found (looked in staticdata/server_jars and the repository's server_jars) - the bridge registry patch was skipped.");
        }

        string[] registryDirs = BridgeRegistryDirs().ToArray();
        if (registryDirs.Length == 0)
        {
            log?.Invoke("[WRN] No C# registry directory found - the C# registry patch was skipped.");
        }
        else
        {
            foreach (string registryDir in registryDirs)
            {
                log?.Invoke($"Patching the C# registry copy in {registryDir}...");
                BridgeRegistryPatcher.PatchCsharpRegistries(registryDir, definition, log);
            }
        }

        log?.Invoke("Content applied. Restart the Api server and the tappable generator (buildplate mobs also need the buildplate bridge restarted) to fully apply the changes.");
    }

    /// <summary>
    /// The fountain bridge jar the apply pipeline patches: the deployed copy
    /// under &lt;staticdata&gt;/server_jars (the one the buildplate launcher
    /// hands the bridge), or - in a development checkout - the repository's
    /// own server_jars directory. Null when neither exists; the caller skips
    /// the bridge patch with a warning instead of failing.
    /// </summary>
    internal static string? FindBridgeJar()
    {
        if (TryFindFountainJar(Program.StaticDataDir, out string? deployed))
        {
            return deployed;
        }

        // a development checkout: walk up from the panel binary to the
        // repository root that carries server_jars/
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (TryFindFountainJar(dir, out string? repository))
            {
                return repository;
            }
        }

        return null;
    }

    private static bool TryFindFountainJar(string root, [NotNullWhen(true)] out string? jarPath)
        => File.TryFindCompatibleFile(
            Path.Combine(root, "server_jars"),
            BuildplateLauncher.MinimumFountainBridgeVersion,
            "fountain-{{version}}-SNAPSHOT-jar-with-dependencies.jar",
            out jarPath);

    /// <summary>
    /// The C# side registry directories the apply pipeline keeps in sync with
    /// the bridge jar: the runtime &lt;staticdata&gt;/registry the preview
    /// generator reads, plus the repository's src/Apace.Buildplate/registry
    /// in a development checkout. Only directories that exist are returned.
    /// </summary>
    private static IEnumerable<string> BridgeRegistryDirs()
    {
        string runtime = Path.Combine(Program.StaticDataDir, "registry");
        if (Directory.Exists(runtime))
        {
            yield return runtime;
        }

        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string repository = Path.Combine(dir, "src", "Apace.Buildplate", "registry");
            if (Directory.Exists(repository))
            {
                yield return repository;
                yield break;
            }
        }
    }
}
