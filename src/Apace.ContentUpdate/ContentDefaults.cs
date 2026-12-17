// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

namespace Apace.ContentUpdate;

/// <summary>
/// The built-in content definition - the defaults every deployment falls
/// back to and the heal upgrades each stored content-update.json against.
/// Formerly the panel's own (ClientContentPackBuilder): the tappable
/// generator and the ApiServer heal the definition-derived data themselves
/// now (see <see cref="ContentDefinitionHeal"/>), so the defaults live in
/// this shared assembly instead of only the panel's.
/// </summary>
public static class ContentDefaults
{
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
    public static ContentDefinition Default() => new()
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
}
