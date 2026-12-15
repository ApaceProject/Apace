// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;
using Apace.StaticData;

namespace Apace.Tests;

/// <summary>
/// Fixture tests for the definition-driven content injector: the mob
/// tappable sets (one "auto" animations mob, one "verbatim"), the item
/// files with deterministic catalog UUIDs, the tappables pool entries, the
/// catalog merge, the sniffer/camel default-definition fallback, and an
/// env-gated smoke test against the real community genoa pack and
/// bedrock-samples.
/// </summary>
public sealed class ContentInjectorTests : IDisposable
{
    private const string WheatSeedsItemId = "e5a9653f-62bf-1782-cc4c-4deafd4ab098";
    private const string BoneMealItemId = "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9";
    private const string CactusItemId = "5b81110c-1152-d4d4-a7c6-849fe93795d8";

    // UUID v5 of the fixed item namespace + the id string (computed once,
    // pinned here so the derivation cannot silently change)
    private const string TorchflowerSeedsItemUuid = "d63d43d4-494f-5cd4-b442-e5e28d2b53cd";
    private const string SnifferEggItemUuid = "7ad6ca7e-67e3-59d9-b994-5920065e1209";

    private readonly string _dir;

    public ContentInjectorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-contentinjector-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
        }
    }

    private static ContentDefinition TestDefinition() => new()
    {
        Mobs =
        [
            new MobDefinition
            {
                Id = "sniffer",
                Animations = "auto",
                Tappable = new TappableDefinition
                {
                    DropSets =
                    [
                        new TappableDropSet { Items = [WheatSeedsItemId], Chance = 140 },
                        new TappableDropSet { Items = [WheatSeedsItemId, BoneMealItemId], Chance = 60 },
                    ],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { WheatSeedsItemId, new TappableItemCount(1, 3) },
                        { BoneMealItemId, new TappableItemCount(1, 2) },
                    },
                },
            },
            new MobDefinition
            {
                Id = "camel",
                Animations = "verbatim",
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = [CactusItemId], Chance = 150 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { CactusItemId, new TappableItemCount(1, 3) },
                    },
                },
            },
            // no tappable: still a plain entity, never in the spawn pool
            new MobDefinition { Id = "goat" },
        ],
        Items =
        [
            new ItemDefinition { Id = "torchflower_seeds", Category = "Nature", Rarity = "COMMON" },
            new ItemDefinition { Id = "sniffer_egg", Category = "Equipment", Rarity = "EPIC" },
        ],
    };

    /// <summary>
    /// The definition-driven injection produces the complete tappable sets
    /// for both mobs - cow clones with the id renamed, the four renamed
    /// geometry copies, the adapted plain entity - with "auto" animations
    /// taking the rewritten controllers and pre_animation lines, and
    /// "verbatim" keeping the samples' files unchanged.
    /// </summary>
    [Fact]
    public void DefinitionDrivenInjectionProducesTappableSetsForAutoAndVerbatimMobs()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        int originalVersion = ContentPackFixtures.ReadManifestPatch(pack);

        ContentInjector.Inject(TestDefinition(), pack, samples);

        // the map actor: cloned from the cow, fully renamed, real geometry
        string mapEntity = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json"));
        Assert.Contains("genoa:sniffer_tappable_map", mapEntity);
        Assert.Contains("geometry.sniffer_tappable_map", mapEntity);
        Assert.DoesNotContain("cow", mapEntity);

        string mapGeo = File.ReadAllText(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.geo.json"));
        Assert.Contains("geometry.sniffer_tappable_map", mapGeo);
        Assert.Contains("minecraft:geometry", mapGeo);

        // the four renamed geometry copies, the sequence files, the AR entity
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "sniffer.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "sequence", "sniffer_tap.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "models", "entity", "sniffer_tappable.geo.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_tap_7.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_rare.vig.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "tappable_sniffer.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "goat", "map", "goat_tap_map.ent.json")));

        // the textures land for both mobs
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "sniffer", "sniffer.png")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "camel_tappable.png")));
        Assert.True(File.Exists(Path.Combine(pack, "textures", "entity", "camel_tappable.png")));

        // "auto" (sniffer): the rewritten controllers replace the samples'
        // verbatim ones, and the entity takes the idle-cycle pre_animation
        Assert.Equal(
            AnimationControllerRewriter.Rewrite(
                File.ReadAllText(Path.Combine(samples, "animation_controllers", "sniffer.animation_controllers.json")), "sniffer"),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "sniffer.animation_controllers.json")));

        string snifferEntityJson = File.ReadAllText(Path.Combine(pack, "entity", "sniffer.entity.json"));
        JsonNode snifferDescription = JsonNode.Parse(snifferEntityJson)!["minecraft:client_entity"]!["description"]!;
        Assert.Contains("\"default\": \"default\"", snifferEntityJson);
        Assert.DoesNotContain("sound_effects", snifferEntityJson);
        Assert.Equal(
            AnimationControllerRewriter.PreAnimationFor("sniffer").Replace("\r", "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            snifferDescription["scripts"]!["pre_animation"]!.AsArray().Select(line => line!.GetValue<string>()).ToArray());

        // "verbatim" (camel): byte-identical controllers and the single
        // variable.moving pre_animation line, exactly like the first wave
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animation_controllers", "camel.animation_controllers.json")),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "camel.animation_controllers.json")));
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animations", "sniffer.animation.json")),
            File.ReadAllText(Path.Combine(pack, "animations", "sniffer.animation.json")));

        string camelEntityJson = File.ReadAllText(Path.Combine(pack, "entity", "camel.entity.json"));
        JsonNode camelDescription = JsonNode.Parse(camelEntityJson)!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            "variable.moving = query.modified_move_speed > 0.0;",
            camelDescription["scripts"]!["pre_animation"]![0]!.GetValue<string>());

        // the metadata: tags + vignettes for all three mobs, comments stripped
        string metadata = File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json"));
        Assert.DoesNotContain("//", metadata);
        Assert.Contains("\"genoa:sniffer_tappable_map\"", metadata);
        Assert.Contains("\"genoa:camel_tappable_map\"", metadata);
        Assert.Contains("\"Sniffer\"", metadata);
        Assert.Contains("genoa:sniffer_tappable_sequence_vignette", metadata);

        // the manifest version moved so clients redownload, and the indexes
        // cover the new files
        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(pack));
        Assert.Contains("tappables/sniffer/map/sniffer_tap_map.ent.json", File.ReadAllText(Path.Combine(pack, "contents.json")));
        Assert.Contains("textures/entity/sniffer_tappable", File.ReadAllText(Path.Combine(pack, "textures", "textures_list.json")));

        // re-running the injection stays idempotent (overwrite, no
        // duplicated entries) and bumps the version again
        ContentInjector.Inject(TestDefinition(), pack, samples);
        Assert.Equal(originalVersion + 2, ContentPackFixtures.ReadManifestPatch(pack));
        JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "tappables", "tappable_metadata.json")));
        JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json")));
    }

    /// <summary>
    /// The definition's items land in the pack (icon, atlas entry, client
    /// journal entry) and in catalog/items_content.json with deterministic
    /// UUID v5 ids that stay identical across runs.
    /// </summary>
    [Fact]
    public void DefinitionItemsLandInThePackWithDeterministicCatalogIds()
    {
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);

        var definition = new ContentDefinition
        {
            Items = TestDefinition().Items,
        };

        ContentInjector.Inject(definition, pack, samples);

        string icon = File.ReadAllText(Path.Combine(pack, "textures", "items", "torchflower_seeds.png"));
        Assert.Equal("torchflower-seeds-png", icon);

        string atlasJson = File.ReadAllText(Path.Combine(pack, "textures", "item_texture.json"));
        Assert.DoesNotContain("//", atlasJson);
        JsonNode atlas = JsonNode.Parse(atlasJson)!;
        Assert.Equal("textures/items/torchflower_seeds", atlas["texture_data"]!["torchflower_seeds"]!["textures"]!.GetValue<string>());
        Assert.Equal("textures/items/apple", atlas["texture_data"]!["apple"]!["textures"]!.GetValue<string>());

        string itemsJson = File.ReadAllText(Path.Combine(pack, "items_client.json"));
        Assert.DoesNotContain("//", itemsJson);
        JsonNode item = JsonNode.Parse(itemsJson)!["items"]!["torchflower_seeds"]!;
        Assert.Equal("torchflower_seeds", item["icon"]!.GetValue<string>());
        Assert.Equal("Nature", item["category"]!.GetValue<string>());
        Assert.Null(item["use_animation"]);
        Assert.Equal("miscellaneous", item["render_offsets"]!.GetValue<string>());

        string catalogDir = Path.Combine(_dir, "catalog");
        ContentInjector.WriteCatalogItems(definition.Items, catalogDir);
        string records = File.ReadAllText(Path.Combine(catalogDir, "items_content.json"));

        JsonNode torchflower = JsonNode.Parse(records)![0]!;
        Assert.Equal(TorchflowerSeedsItemUuid, torchflower["id"]!.GetValue<string>());
        Assert.Equal(TorchflowerSeedsItemUuid, ContentInjector.ItemUuid("torchflower_seeds"));
        Assert.Equal("minecraft:torchflower_seeds", torchflower["name"]!.GetValue<string>());
        Assert.Equal(0, torchflower["aux"]!.GetValue<int>());
        Assert.True(torchflower["stackable"]!.GetValue<bool>());
        Assert.Equal("ITEM", torchflower["type"]!.GetValue<string>());
        Assert.Equal("ITEMS", torchflower["category"]!.GetValue<string>());
        Assert.Equal("COMMON", torchflower["rarity"]!.GetValue<string>());

        JsonNode snifferEgg = JsonNode.Parse(records)![1]!;
        Assert.Equal(SnifferEggItemUuid, snifferEgg["id"]!.GetValue<string>());
        Assert.Equal("EPIC", snifferEgg["rarity"]!.GetValue<string>());

        // UUID v5 shape: lowercase with dashes, version 5, RFC 4122 variant
        Assert.True(Regex.IsMatch(
            torchflower["id"]!.GetValue<string>(),
            "^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$"));

        // the optional sub-records stay absent and experience stays populated
        Assert.Null(torchflower["journalEntry"]);
        Assert.Null(torchflower["blockInfo"]);
        Assert.Equal(0, torchflower["experience"]!["tappable"]!.GetValue<int>());

        // stable across runs - a fresh directory produces identical bytes
        string catalogDir2 = Path.Combine(_dir, "catalog-again");
        ContentInjector.WriteCatalogItems(definition.Items, catalogDir2);
        Assert.Equal(records, File.ReadAllText(Path.Combine(catalogDir2, "items_content.json")));
    }

    /// <summary>
    /// The catalog merges items_content.json over the game's own items:
    /// custom entries join the catalog, a custom entry wins over a base item
    /// with the same id, and invalid entries fail loudly like items.json.
    /// </summary>
    [Fact]
    public void TheCatalogMergesItemsContentOverTheGameItems()
    {
        string catalogDir = Path.Combine(_dir, "catalog");
        Directory.CreateDirectory(catalogDir);

        File.WriteAllText(Path.Combine(catalogDir, "items.json"), $$$"""
            [
              {"id": "{{{CactusItemId}}}", "name": "cactus", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}},
              {"id": "{{{TorchflowerSeedsItemUuid}}}", "name": "old_base_entry", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}
            ]
            """);
        File.WriteAllText(Path.Combine(catalogDir, "itemEfficiencyCategories.json"), "[]");
        File.WriteAllText(Path.Combine(catalogDir, "itemJournalGroups.json"), "[]");
        File.WriteAllText(Path.Combine(catalogDir, "recipes.json"), """{ "crafting": [], "smelting": [] }""");
        File.WriteAllText(Path.Combine(catalogDir, "nfc.json"), """{ "miniFigs": [] }""");

        ContentInjector.WriteCatalogItems(TestDefinition().Items, catalogDir);

        var catalog = new Catalog(catalogDir);
        Assert.Equal(3, catalog.ItemsCatalog.Items.Length);
        Assert.Equal("cactus", catalog.ItemsCatalog.GetItem(CactusItemId)!.Name);

        // the custom entry wins over the base item with the same id
        Catalog.ItemsCatalogR.Item custom = catalog.ItemsCatalog.GetItem(TorchflowerSeedsItemUuid)!;
        Assert.Equal("minecraft:torchflower_seeds", custom.Name);
        Assert.Equal(Catalog.ItemsCatalogR.Item.RarityE.COMMON, custom.Rarity);
        Assert.True(custom.Stackable);
        Assert.Equal(0, custom.Experience.Tappable);

        // invalid entries fail as loudly as items.json does
        File.WriteAllText(Path.Combine(catalogDir, "items_content.json"), """
            [ { "id": "not-a-uuid", "name": "broken", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "MYTHIC" } ]
            """);
        Assert.Throws<StaticDataException>(() => new Catalog(catalogDir));
    }

    /// <summary>
    /// The tappables pool gains a modern/&lt;id&gt;_tappable_map.json entry per
    /// definition mob with a tappable - same format the pool loader reads,
    /// overwritten idempotently - and mobs without a tappable stay out.
    /// </summary>
    [Fact]
    public void TheTappablesPoolGainsTheDefinitionMobs()
    {
        string tappablesDir = Path.Combine(_dir, "tappables");
        Directory.CreateDirectory(tappablesDir);
        File.WriteAllText(Path.Combine(tappablesDir, "cow_tappable_map.json"), $$$"""
            {
              "icon": "genoa:cow_tappable_map",
              "dropSets": [ { "items": [ "{{{CactusItemId}}}"], "chance": 1 } ],
              "itemCounts": { "{{{CactusItemId}}}": { "min": 1, "max": 1 } }
            }
            """);

        ContentDefinition definition = TestDefinition();
        TappableWriter.WriteAll(definition, tappablesDir);

        string snifferFile = Path.Combine(tappablesDir, "modern", "sniffer_tappable_map.json");
        string snifferJson = File.ReadAllText(snifferFile);
        JsonNode sniffer = JsonNode.Parse(snifferJson)!;
        Assert.Equal("genoa:sniffer_tappable_map", sniffer["icon"]!.GetValue<string>());
        Assert.Equal(WheatSeedsItemId, sniffer["dropSets"]![0]!["items"]![0]!.GetValue<string>());
        Assert.Equal(140, sniffer["dropSets"]![0]!["chance"]!.GetValue<int>());
        Assert.Equal(1, sniffer["itemCounts"]![WheatSeedsItemId]!["min"]!.GetValue<int>());
        Assert.Equal(3, sniffer["itemCounts"]![WheatSeedsItemId]!["max"]!.GetValue<int>());

        Assert.True(File.Exists(Path.Combine(tappablesDir, "modern", "camel_tappable_map.json")));

        // the mob without a tappable stays out of the pool
        Assert.False(File.Exists(Path.Combine(tappablesDir, "modern", "goat_tappable_map.json")));

        // idempotent: writing again produces identical bytes
        TappableWriter.WriteAll(definition, tappablesDir);
        Assert.Equal(snifferJson, File.ReadAllText(snifferFile));

        // the pool loader picks the modern entries up only on opt-in
        var withoutModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: false);
        Assert.Single(withoutModern.Tappables);

        var withModern = new TappablesConfig(tappablesDir, workshopBoosts: false, modernMobs: true);
        Assert.Equal(3, withModern.Tappables.Length);
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:sniffer_tappable_map");
        Assert.Contains(withModern.Tappables, tappable => tappable.Icon == "genoa:camel_tappable_map");
    }

    /// <summary>
    /// With no content-update.json the panel falls back to the built-in
    /// sniffer + camel definition: the same tappable configs the generated
    /// staticdata-extras files used to carry, verbatim samples animations,
    /// and the injection still works.
    /// </summary>
    [Fact]
    public void TheDefaultDefinitionFallbackKeepsTheSnifferCamelBehavior()
    {
        ContentDefinition fallback = ClientContentPackBuilder.LoadContentDefinition(Path.Combine(_dir, "no-such-content-update.json"));
        Assert.Equal(["sniffer", "camel"], fallback.Mobs.Select(mob => mob.Id));
        Assert.All(fallback.Mobs, mob => Assert.Equal("verbatim", mob.Animations));

        // the tappable configs are the ones the deleted generated files
        // (staticdata-extras/tappables/modern) used to ship
        string tappablesDir = Path.Combine(_dir, "tappables");
        TappableWriter.WriteAll(fallback, tappablesDir);

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(OriginalSnifferTappableMap),
            JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", "sniffer_tappable_map.json")))));
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(OriginalCamelTappableMap),
            JsonNode.Parse(File.ReadAllText(Path.Combine(tappablesDir, "modern", "camel_tappable_map.json")))));

        // the facade still injects the default definition's tappable sets
        string samples = ContentPackFixtures.WriteSamplesFixture(_dir);
        string pack = ContentPackFixtures.WriteGenoaPackFixture(_dir);
        int originalVersion = ContentPackFixtures.ReadManifestPatch(pack);

        ClientContentPackBuilder.InjectTappables(pack, samples);

        Assert.True(File.Exists(Path.Combine(pack, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(pack, "tappables", "camel", "sequence", "camel_tap_seq_idle.anim.json")));
        Assert.True(File.Exists(Path.Combine(pack, "entity", "sniffer.entity.json")));

        // the default is verbatim: the controllers stay byte-identical to
        // the samples and the pre_animation is the single variable.moving line
        Assert.Equal(
            File.ReadAllText(Path.Combine(samples, "animation_controllers", "sniffer.animation_controllers.json")),
            File.ReadAllText(Path.Combine(pack, "animation_controllers", "sniffer.animation_controllers.json")));
        JsonNode snifferDescription = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "entity", "sniffer.entity.json")))!["minecraft:client_entity"]!["description"]!;
        Assert.Equal(
            "variable.moving = query.modified_move_speed > 0.0;",
            snifferDescription["scripts"]!["pre_animation"]![0]!.GetValue<string>());
        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(pack));
    }

    /// <summary>
    /// Local smoke test against the real community genoa pack and the real
    /// bedrock-samples (set APACE_GENOA_PACK to the extracted pack folder and
    /// APACE_BEDROCK_SAMPLES to the extracted resource_pack folder); a no-op
    /// when the variables are absent.
    /// </summary>
    [Fact]
    public void RealCommunityPackGainsTheDefinitionContent()
    {
        string? pack = Environment.GetEnvironmentVariable("APACE_GENOA_PACK");
        string? samples = Environment.GetEnvironmentVariable("APACE_BEDROCK_SAMPLES");
        if (pack is null || samples is null)
        {
            return;
        }

        // work on a copy - the source folder must stay pristine
        string copy = Path.Combine(_dir, "real-pack");
        ContentPackFixtures.CopyDirectory(new DirectoryInfo(pack), new DirectoryInfo(copy));

        ContentDefinition definition = TestDefinition();
        int originalVersion = ContentPackFixtures.ReadManifestPatch(copy);

        ContentInjector.Inject(definition, copy, samples);
        string catalogDir = Path.Combine(_dir, "catalog");
        ContentInjector.WriteCatalogItems(definition.Items, catalogDir);

        Assert.True(File.Exists(Path.Combine(copy, "tappables", "sniffer", "map", "sniffer_tap_map.ent.json")));
        Assert.True(File.Exists(Path.Combine(copy, "tappables", "camel", "sequence", "camel_tap_seq_tap_7.anim.json")));
        Assert.True(File.Exists(Path.Combine(copy, "models", "entity", "sniffer_tappable.geo.json")));
        Assert.True(File.Exists(Path.Combine(copy, "entity", "sniffer.entity.json")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "entity", "camel", "camel.png")));
        Assert.True(File.Exists(Path.Combine(copy, "textures", "items", "torchflower_seeds.png")));
        Assert.Equal(originalVersion + 1, ContentPackFixtures.ReadManifestPatch(copy));

        string metadata = File.ReadAllText(Path.Combine(copy, "tappables", "tappable_metadata.json"));
        Assert.Contains("genoa:sniffer_tappable_map", metadata);
        Assert.Contains("genoa:camel_tappable_map", metadata);

        string atlas = File.ReadAllText(Path.Combine(copy, "textures", "item_texture.json"));
        Assert.Contains("\"torchflower_seeds\"", atlas);
        string itemsClient = File.ReadAllText(Path.Combine(copy, "items_client.json"));
        Assert.Contains("\"torchflower_seeds\"", itemsClient);

        Assert.Contains(TorchflowerSeedsItemUuid, File.ReadAllText(Path.Combine(catalogDir, "items_content.json")));

        // every JSON we produced or rewrote parses (the pack's own untouched
        // files may carry the Bedrock-typical // comments, which are fine for
        // the game but not for a strict parser - so validate only ours)
        string[] ours =
        [
            "tappables/tappable_metadata.json",
            "manifest.json",
            "contents.json",
            "textures/textures_list.json",
            "entity/tappable_sniffer.ent.json",
            "entity/tappable_camel.ent.json",
            "entity/tappable_goat.ent.json",
            "entity/sniffer.entity.json",
            "entity/camel.entity.json",
            "entity/goat.entity.json",
            "animation_controllers/sniffer.animation_controllers.json",
            "animation_controllers/camel.animation_controllers.json",
            "animation_controllers/goat.animation_controllers.json",
            "models/entity/sniffer_tappable.geo.json",
            "tappables/sniffer/map/sniffer_tap_map.ent.json",
            "tappables/camel/map/camel_tap_map.ent.json",
            "tappables/goat/map/goat_tap_map.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq.ent.json",
            "tappables/sniffer/sequence/sniffer_tap_seq_tap_7.anim.json",
            "tappables/camel/sequence/camel_tap_seq_idle.anim.json",
            "items_client.json",
            "textures/item_texture.json",
        ];
        foreach (string file in ours)
        {
            try
            {
                JsonNode.Parse(File.ReadAllText(Path.Combine(copy, file)));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Invalid JSON produced at {file}: {ex.Message}", ex);
            }
        }
    }

    // the tappable pool entries the deleted generated files
    // (staticdata-extras/tappables/modern/*.json) used to ship - kept here as
    // the regression reference for the built-in fallback definition
    private const string OriginalSnifferTappableMap = """
        {
          "icon": "genoa:sniffer_tappable_map",
          "dropSets": [
            {
              "items": [
                "e5a9653f-62bf-1782-cc4c-4deafd4ab098"
              ],
              "chance": 140
            },
            {
              "items": [
                "f67bacad-40aa-b7bc-0a53-629aed2b3ae0"
              ],
              "chance": 120
            },
            {
              "items": [
                "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9"
              ],
              "chance": 90
            },
            {
              "items": [
                "21959c50-9406-299c-f8ad-5300052eb31b"
              ],
              "chance": 80
            },
            {
              "items": [
                "e5a9653f-62bf-1782-cc4c-4deafd4ab098",
                "f67bacad-40aa-b7bc-0a53-629aed2b3ae0"
              ],
              "chance": 60
            },
            {
              "items": [
                "16efd285-2ece-c1cf-9b31-632c8958e482"
              ],
              "chance": 30
            }
          ],
          "itemCounts": {
            "e5a9653f-62bf-1782-cc4c-4deafd4ab098": {
              "min": 1,
              "max": 3
            },
            "f67bacad-40aa-b7bc-0a53-629aed2b3ae0": {
              "min": 1,
              "max": 3
            },
            "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9": {
              "min": 1,
              "max": 2
            },
            "21959c50-9406-299c-f8ad-5300052eb31b": {
              "min": 1,
              "max": 2
            },
            "16efd285-2ece-c1cf-9b31-632c8958e482": {
              "min": 1,
              "max": 2
            }
          }
        }
        """;

    private const string OriginalCamelTappableMap = """
        {
          "icon": "genoa:camel_tappable_map",
          "dropSets": [
            {
              "items": [
                "5b81110c-1152-d4d4-a7c6-849fe93795d8"
              ],
              "chance": 150
            },
            {
              "items": [
                "16efd285-2ece-c1cf-9b31-632c8958e482"
              ],
              "chance": 120
            },
            {
              "items": [
                "c1b685da-0e59-9877-0834-dddf39c46a26"
              ],
              "chance": 90
            },
            {
              "items": [
                "051081b4-0e56-33c6-23db-1fab31aa7143"
              ],
              "chance": 70
            },
            {
              "items": [
                "5b81110c-1152-d4d4-a7c6-849fe93795d8",
                "16efd285-2ece-c1cf-9b31-632c8958e482"
              ],
              "chance": 50
            },
            {
              "items": [
                "c1b685da-0e59-9877-0834-dddf39c46a26",
                "051081b4-0e56-33c6-23db-1fab31aa7143"
              ],
              "chance": 20
            }
          ],
          "itemCounts": {
            "5b81110c-1152-d4d4-a7c6-849fe93795d8": {
              "min": 1,
              "max": 3
            },
            "16efd285-2ece-c1cf-9b31-632c8958e482": {
              "min": 1,
              "max": 2
            },
            "c1b685da-0e59-9877-0834-dddf39c46a26": {
              "min": 1,
              "max": 2
            },
            "051081b4-0e56-33c6-23db-1fab31aa7143": {
              "min": 1,
              "max": 2
            }
          }
        }
        """;
}
