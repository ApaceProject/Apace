// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Serilog;
using SkiaSharp;

namespace Apace.ContentUpdate;

/// <summary>
/// The data-driven core of the 1.20.4 content pipeline: everything the panel
/// injects - tappable sets, plain entities, item icons and catalog entries -
/// is derived from a <see cref="ContentDefinition"/>, never from a hardcoded
/// mob list. The panel facade (<c>ClientContentPackBuilder</c>) downloads the
/// assets and owns the delivery paths; this class does the pure filesystem
/// work over an extracted genoa pack directory and Mojang's official
/// bedrock-samples resource pack (tag v1.20.40.1), so it can be unit tested.
///
/// Per mob the injector produces the complete set the first wave shipped:
/// the tappable map actor and tap sequence files cloned from the pack's own
/// cow tappable (every "cow" reference renamed to the mob id), four renamed
/// copies of the real mob geometry (the plain entity, the map actor, the tap
/// sequence and the AR entity), the plain entity definition adapted for the
/// 1.16-era engine, the mob's animations, render controllers and texture,
/// plus the tappable metadata, the bumped manifest version and the
/// regenerated pack indexes. One behavior is new and definition-driven:
/// <see cref="MobDefinition.Animations"/> <c>"auto"</c> (the default)
/// replaces the samples' animation controllers with the client-side
/// pseudo-brain from <see cref="AnimationControllerRewriter.Rewrite"/> and
/// the entity's <c>scripts.pre_animation</c> with
/// <see cref="AnimationControllerRewriter.PreAnimationFor"/> instead of the
/// single variable.moving line; <c>"verbatim"</c> keeps the samples' files
/// unchanged, exactly like the first wave.
///
/// Two mob shapes need one extra step each: variant mobs (the frog's three
/// skins, the axolotl's five, the strider's saddled/suffocated set) have
/// their render controllers pinned to the fixed skin the resolver picked
/// (see <see cref="FixVariantRenderControllerSkins"/>), and a mob that
/// ships no animation controllers at all (the strider) keeps its entity
/// definition's own <c>scripts</c> - the animate list that plays its
/// animations and the pre_animation lines that drive them.
///
/// Per item the injector copies the samples' icon into the pack, registers
/// it in textures/item_texture.json and items_client.json (the client
/// journal item), and writes the deterministic catalog records to
/// catalog/items_content.json, which the server merges over the game's own
/// items.
/// </summary>
public static class ContentInjector
{
    /// <summary>
    /// The content pipeline version. Bumped whenever the injector's OUTPUT
    /// logic changes (a new kind of file, a changed animation, a palette
    /// rewrite) - the stamp every injected pack carries records it, so a
    /// pack injected by an older pipeline re-injects on the next self-heal
    /// instead of silently keeping its old bytes. The allay hover that
    /// never reached the served pack (the shallow completeness check
    /// passed, the map idle was never regenerated) is why this exists.
    /// </summary>
    public const int PipelineVersion = 6;

    // relaxed escaping for everything the injector serializes: the adapted
    // entity definitions, the rewritten tappable animations and the mob's own
    // map idle all carry Molang, whose > and + the default JSON encoder would
    // escape as \u003E/\u002B - they parse identically, but the samples these
    // files derive from keep them literal, and so does the output
    private static readonly JsonSerializerOptions IndentJson = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The identity of the content an injected pack carries: SHA-256 over
    /// the pipeline version and the canonical serialization of the
    /// definition. Two packs carry the same bytes only when their stamp
    /// matches - a fly height, a new block tappable, a golden chance or a
    /// map theme all move it.
    /// </summary>
    public static string ComputeStamp(ContentDefinition definition)
    {
        using var sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes($"pipeline:{PipelineVersion}:" + JsonSerializer.Serialize(definition)));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// The testable core of the served-pack injection: mutates an extracted
    /// genoa pack directory in place - the definition's tappable sets, item
    /// icons and client item entries, the tappable metadata, the bumped
    /// manifest version and the regenerated indexes.
    /// </summary>
    public static void Inject(ContentDefinition definition, string packDir, string samplesDir, Action<string>? log = null, string? extrasIconsDir = null)
    {
        foreach (MobDefinition mob in definition.Mobs)
        {
            log?.Invoke($"Adding the {mob.Id} tappable...");
            AddMob(mob, packDir, samplesDir);
        }

        if (definition.Items.Count > 0)
        {
            log?.Invoke($"Adding {definition.Items.Count} custom item(s)...");
            AddItems(definition.Items, packDir, samplesDir, extrasIconsDir);
        }

        foreach (BlockTappableDefinition tappable in definition.Tappables)
        {
            log?.Invoke($"Adding the {tappable.Id} block tappable...");
            AddBlockTappable(tappable, packDir, samplesDir);
        }

        // the collection mobs' egg icons: egg.png tinted per mob, and the
        // vanilla collection mobs' (the farm four) beside them
        AddMobEggIcons(definition.Mobs, packDir, samplesDir);
        AddVanillaCollectionEggIcons(definition.VanillaCollections, packDir, samplesDir);

        // the golden variants of every tappable in the pack, when the
        // definition rolled golden tappables on
        if (definition.Golden is not null)
        {
            AddGoldenTappables(packDir);
        }

        PatchTappableMetadata(definition.Mobs, definition.Tappables, packDir);
        ApplyBiomePalette(ResolveMapTheme(definition.MapBiome, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), packDir);
        WriteStamp(definition, packDir);
        BumpManifestVersion(packDir);
        RegeneratePackIndexes(packDir);
    }

    /// <summary>The stamp file entry, inside the pack's tappables folder.</summary>
    public const string StampEntry = "tappables/apace_stamp.json";

    /// <summary>
    /// Writes the pack's content stamp: the pipeline version, the definition
    /// hash and the map theme the pack's biome palette currently carries
    /// (the steady-state theme on a full injection). The served-pack
    /// completeness check compares the stamp to catch everything the
    /// shallow per-entry checks cannot - an allay that should hover, a
    /// changed golden chance, a themed palette.
    /// </summary>
    public static void WriteStamp(ContentDefinition definition, string packDir)
    {
        string path = Path.Combine(packDir, "tappables", "apace_stamp.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new JsonObject
        {
            ["pipeline"] = PipelineVersion,
            ["stamp"] = ComputeStamp(definition),
            ["map"] = ResolveMapTheme(definition.MapBiome, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
        }.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Rewrites only the stamp's map-theme field - used by the nether event
    /// swap, which changes the palette without a full injection.
    /// </summary>
    public static void UpdateStampMap(string packDir, string? theme)
    {
        string path = Path.Combine(packDir, "tappables", "apace_stamp.json");
        if (!File.Exists(path))
        {
            return;
        }

        JsonNode? root = JsonNode.Parse(File.ReadAllText(path));
        if (root is null)
        {
            return;
        }

        root["map"] = ThemeName(theme);
        File.WriteAllText(path, root.ToJsonString(IndentJson));
    }

    /// <summary>The normalized theme name: null and "plains" both mean the pack's own map.</summary>
    public static string ThemeName(string? theme)
        => string.IsNullOrWhiteSpace(theme) || theme.Equals("plains", StringComparison.OrdinalIgnoreCase) ? "plains" : theme.ToLowerInvariant();

    /// <summary>
    /// The concrete map theme the calendar picks for a timestamp: December
    /// -February the snow (winter), September-November the gold (autumn),
    /// March-August the fresh green (verdant - the Pokemon-Green season
    /// look, not the pack's stock green). The "seasonal" map biome resolves
    /// through this - the pack always carries a CONCRETE palette, so the
    /// served pack and its stamp never record "seasonal" itself.
    /// </summary>
    internal static string SeasonalTheme(long timestamp)
        => DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime.Month switch
        {
            12 or 1 or 2 => "winter",
            9 or 10 or 11 => "autumn",
            _ => "verdant",
        };

    /// <summary>
    /// The theme to actually paint the map with: the given theme, with
    /// "seasonal" resolved to the calendar's concrete choice for
    /// <paramref name="now"/>. Everything the stamp records and the
    /// self-heal compares goes through this, so a December generator
    /// restart swaps the green map for the snow one without any config
    /// change and a March restart paints it verdant again.
    /// </summary>
    public static string ResolveMapTheme(string? theme, long now)
    {
        string normalized = ThemeName(theme);
        return normalized == "seasonal" ? SeasonalTheme(now) : normalized;
    }

    /// <summary>
    /// Clones the pack's own cow tappable for a definition mob: the entity
    /// definitions, animations and vignettes are copied with every cow
    /// reference renamed (identifiers, geometry keys, animation names,
    /// texture paths - all consistently contain "cow"), while the geometry
    /// files and the texture come from the real mob in bedrock-samples.
    /// Animations that address cow-only bones (legs, world) simply skip on
    /// the new model. The plain entity definition (what makes the mob render
    /// as a spawned entity in buildplates and adventures, not just as a
    /// tappable) lands alongside it, adapted for the old engine.
    /// </summary>
    public static void AddMob(MobDefinition mob, string packDir, string samplesDir)
    {
        string id = mob.Id;
        bool usesAuto = UsesAutoAnimations(mob);

        string[][] clonedFiles =
        [
            ["tappables", "cow", "map", "cow_tap_map.ent.json"],
            ["tappables", "cow", "map", "cow_tappable_awardTransition.anim.json"],
            ["tappables", "cow", "map", "cow_tappable_mapDespawn.anim.json"],
            ["tappables", "cow", "map", "cow_tappable_mapIdle.anim.json"],
            ["tappables", "cow", "map", "cow_tappable_mapSpawn.anim.json"],
            ["tappables", "cow", "map", "cow_tappable_tapped.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq.ent.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq.vig.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_rare.vig.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_epic.vig.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_award.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_award_loop.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_award_transition.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_enter.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_idle.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_1.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_2.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_3.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_4.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_5.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_6.anim.json"],
            ["tappables", "cow", "sequence", "cow_tap_seq_tap_7.anim.json"],
            ["entity", "tappable_cow.ent.json"],
        ];

        foreach (string[] relative in clonedFiles)
        {
            string source = Path.Combine(packDir, Path.Combine(relative));
            if (!File.Exists(source))
            {
                throw new InvalidOperationException(
                    "The served resource pack has no cow tappable to clone from " +
                    $"({string.Join('/', relative)}) - it must be the standard Minecraft Earth genoa pack.");
            }

            string text = File.ReadAllText(source).Replace("cow", id);
            string target = string.Join('/', relative).Replace("cow", id);
            string targetPath = Path.Combine(packDir, Path.Combine(target.Split('/')));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllText(targetPath, text);
        }

        // most mobs own every file they render with; reuse mobs (the
        // zoglin, the piglin brute) ship only an entity definition and a
        // texture of their own and render with a sibling's rig - resolve
        // the real sources from the entity definition up front
        EntityAssets assets = ResolveEntityAssets(samplesDir, id);

        // real mob geometry, four times (the plain entity, the map actor, the
        // tap sequence, the AR entity). The three tappable copies also
        // carry the synthetic root bone when the mob has no single root of
        // its own (the goat's legs and body are all parentless) - the
        // retargeted whole-model FX below need a bone that moves the entire
        // model, and only the tappable copies may gain one; the plain copy
        // stays exactly the samples' geometry (identifier included - the
        // zoglin's entity definition references geometry.hoglin, so that is
        // the identifier the pack must carry)
        MobSkeleton skeleton = LoadMobSkeleton(assets.GeometryFile, id);
        foreach ((string? identifier, string target, bool tappable) in new[]
                 {
                     (null, $"models/entity/{id}.geo.json", false),
                     ($"geometry.{id}_tappable_map", $"tappables/{id}/map/{id}_tap_map.geo.json", true),
                     ($"geometry.{id}_tappable_sequence", $"tappables/{id}/sequence/{id}_tap.geo.json", true),
                     ($"geometry.{id}_tappable", $"models/entity/{id}_tappable.geo.json", true),
                 })
        {
            WriteRenamedGeometry(assets.GeometryFile, packDir, id, identifier, target,
                tappable ? skeleton.RootBone : null);
        }

        // the cow clone animations address the cow tappable skeleton
        // (world/root/body/head/legN); retarget them onto the mob's own
        // skeleton, then replace the map idle with the mob's own idle
        RetargetTappableAnimations(packDir, id, skeleton);
        // a controller-less mob (the strider ships no animation_controllers
        // file - its scripts drive the animations) shows its legs as the
        // idle: the walk beats a frozen look_at tilt
        bool preferWalk = assets.ControllersRelative is null;
        WriteMobMapIdle(mob, samplesDir, assets.MergedAnimations ?? ReadTextIfExists(Path.Combine(samplesDir, assets.AnimationsRelative)), packDir, skeleton.RootBone, preferWalk);

        // the tap sequence entity keeps the cow's opaque "entity" material,
        // but the real mob textures are largely transparent with black RGB
        // underneath - alpha-test them like vanilla mob entities do, or the
        // tapped mob renders black
        AlphaTestTappableSequence(packDir, id);

        // the plain entity definition - the only file that needs adaptation
        // for the 1.16-era engine. "auto" mobs take the idle-cycle
        // pre_animation from the rewritten controllers instead of the
        // single variable.moving walk-blending line.
        string entityPath = Path.Combine(samplesDir, "entity", $"{id}.entity.json");
        if (!File.Exists(entityPath))
        {
            throw new InvalidOperationException($"bedrock-samples has no entity definition for '{id}'");
        }

        string entityFile = Path.Combine(packDir, "entity", $"{id}.entity.json");
        Directory.CreateDirectory(Path.GetDirectoryName(entityFile)!);
        File.WriteAllText(
            entityFile,
            AdaptEntityDefinition(
                File.ReadAllText(entityPath),
                id,
                usesAuto ? PreAnimationLines(id) : null,
                assets.TextureReference,
                assets.ControllersRelative is null));

        // animations and render controllers verbatim from the official
        // samples; the animation controllers verbatim too - unless the
        // definition asked for the rewritten client-side pseudo-brain, or
        // the mob ships no controllers file at all (the strider plays its
        // animations through scripts.animate instead; its adapted entity
        // definition carries that list). Reuse mobs copy the sibling's
        // files: the animations land at the path the entity definition
        // references (animation.hoglin.* for the zoglin), the controllers
        // at the mob's own path (never colliding with the sibling's own
        // rewritten copy), the render controller at the name the
        // definition gives. A family mob's animations and controllers
        // ride the MERGED documents under the mob's own path instead - the
        // shared humanoid machinery the references lean on stays the base
        // packs' own, never duplicated here
        if (assets.MergedAnimations is { } mergedAnimations)
        {
            string animationsTarget = Path.Combine(packDir, assets.AnimationsRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(animationsTarget)!);
            File.WriteAllText(animationsTarget, mergedAnimations);
        }
        else
        {
            string source = Path.Combine(samplesDir, assets.AnimationsRelative);
            if (!File.Exists(source))
            {
                throw new InvalidOperationException($"bedrock-samples has no {assets.AnimationsRelative} for '{id}'");
            }

            string animationsTargetPath = Path.Combine(packDir, assets.AnimationsRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(animationsTargetPath)!);
            File.Copy(source, animationsTargetPath, overwrite: true);
        }

        // the render controller at the name the definition gives; a variant
        // mob's controller selects its skin through queries the old client
        // never receives (Array.skins[query.variant], the strider's shaking
        // conditional) - pin every dynamic texture expression to the fixed
        // skin
        string renderControllersSource = Path.Combine(samplesDir, assets.RenderControllersRelative);
        if (!File.Exists(renderControllersSource))
        {
            throw new InvalidOperationException($"bedrock-samples has no {assets.RenderControllersRelative} for '{id}'");
        }

        string renderControllersTarget = Path.Combine(packDir, assets.RenderControllersRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(renderControllersTarget)!);
        string originalRenderControllers = File.ReadAllText(renderControllersSource);
        string pinnedRenderControllers = FixVariantRenderControllerSkins(originalRenderControllers);
        if (ReferenceEquals(pinnedRenderControllers, originalRenderControllers))
        {
            File.Copy(renderControllersSource, renderControllersTarget, overwrite: true);
        }
        else
        {
            File.WriteAllText(renderControllersTarget, pinnedRenderControllers);
        }

        if (assets.MergedControllers is { } mergedControllers)
        {
            string mergedTarget = Path.Combine(packDir, assets.ControllersRelative!);
            Directory.CreateDirectory(Path.GetDirectoryName(mergedTarget)!);
            File.WriteAllText(mergedTarget, usesAuto ? AnimationControllerRewriter.Rewrite(mergedControllers, id) : mergedControllers);
        }
        else if (assets.ControllersSourceRelative is not null)
        {
            string source = Path.Combine(samplesDir, assets.ControllersSourceRelative);
            string targetPath = Path.Combine(packDir, assets.ControllersRelative!);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            if (usesAuto)
            {
                File.WriteAllText(targetPath, AnimationControllerRewriter.Rewrite(File.ReadAllText(source), id));
            }
            else
            {
                File.Copy(source, targetPath, overwrite: true);
            }
        }

        // the mob texture from the samples, used for the plain entity, the
        // tappables path and the AR entity path. The plain copy lands at
        // the path the entity definition references (reuse mobs reference
        // the sibling's texture directory - the piglin brute's texture is
        // textures/entity/piglin/piglin_brute, not .../piglin_brute/...).
        // Whatever the samples file is, the pack carries PNG bytes: the
        // PNG sources copy verbatim, the TGA sources (the enderman's)
        // decode through the built-in TGA reader - a raw File.Copy would
        // land TGA bytes in the .png targets and the golden gilding
        // (which decodes the tappable texture) dies on them
        byte[] texturePng = TextureAsPngBytes(assets.TextureFile);
        string textureReference = assets.TextureReference;
        string baseTexturePath = Path.Combine(packDir, textureReference + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(baseTexturePath)!);
        File.WriteAllBytes(baseTexturePath, texturePng);

        foreach (string target in new[] { $"tappables/{id}/{id}_tappable.png", $"textures/entity/{id}_tappable.png" })
        {
            string targetPath = Path.Combine(packDir, target);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllBytes(targetPath, texturePng);
        }
    }

    /// <summary>
    /// Adds the definition's items to an extracted genoa pack: the icon
    /// textures copied from the samples, the atlas entries in
    /// textures/item_texture.json and the client journal entries in
    /// items_client.json. Both pack files may carry the Bedrock-typical
    /// // comments - they are stripped and re-serialized without them.
    /// </summary>
    public static void AddItems(IReadOnlyList<ItemDefinition> items, string packDir, string samplesDir, string? extrasIconsDir = null)
    {
        foreach (ItemDefinition item in items)
        {
            string iconId = item.IconId ?? item.Id;
            string source = Path.Combine(samplesDir, "textures", "items", $"{iconId}.png");
            if (!File.Exists(source))
            {
                // items bedrock-samples ships no icon for (the licensed music
                // discs, the glow ink sac, the nether crystal) fall back to
                // the operator-shipped icons in staticdata-extras/item_icons
                string? custom = extrasIconsDir is null ? null : Path.Combine(extrasIconsDir, $"{item.Id}.png");
                if (custom is null || !File.Exists(custom))
                {
                    throw new InvalidOperationException(
                        $"bedrock-samples has no item icon for '{item.Id}' at textures/items/{iconId}.png" +
                        (extrasIconsDir is null ? " and no custom icon directory was given" : $" and {extrasIconsDir} has no {item.Id}.png"));
                }

                source = custom;
            }

            string targetPath = Path.Combine(packDir, "textures", "items", $"{item.Id}.png");
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            if (item.Tint is { } tint)
            {
                WriteTintedTexture(source, targetPath, tint);
            }
            else
            {
                File.Copy(source, targetPath, overwrite: true);
            }
        }

        string atlasPath = Path.Combine(packDir, "textures", "item_texture.json");
        if (!File.Exists(atlasPath))
        {
            throw new InvalidOperationException("The served resource pack has no textures/item_texture.json.");
        }

        JsonNode? atlas = JsonNode.Parse(StripJsonComments(File.ReadAllText(atlasPath)))
            ?? throw new InvalidOperationException("Malformed textures/item_texture.json.");
        JsonObject textureData = atlas["texture_data"]!.AsObject();
        foreach (ItemDefinition item in items)
        {
            textureData[item.Id] = new JsonObject { ["textures"] = $"textures/items/{item.Id}" };
        }

        File.WriteAllText(atlasPath, atlas.ToJsonString(IndentJson));

        string itemsClientPath = Path.Combine(packDir, "items_client.json");
        if (!File.Exists(itemsClientPath))
        {
            throw new InvalidOperationException("The served resource pack has no items_client.json.");
        }

        JsonNode? itemsClient = JsonNode.Parse(StripJsonComments(File.ReadAllText(itemsClientPath)))
            ?? throw new InvalidOperationException("Malformed items_client.json.");
        JsonObject clientItems = itemsClient["items"]!.AsObject();
        foreach (ItemDefinition item in items)
        {
            clientItems[item.Id] = new JsonObject
            {
                ["icon"] = item.Id,
                ["category"] = item.Category,
                ["use_animation"] = null,
                ["render_offsets"] = "miscellaneous",
            };
        }

        File.WriteAllText(itemsClientPath, itemsClient.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Writes the definition's items to <c>catalog/items_content.json</c> as
    /// a JSON array of items.json-format records: every definition item plus
    /// a MOB record (the spawn egg with its journal entry) for every mob that
    /// carries a collection profile. The item ids are deterministic (see
    /// <see cref="ItemUuid"/>) so repeated runs are stable; rewriting the
    /// whole array keeps the file exactly in sync with the definition. The
    /// server catalog merges it over the game's own items.
    /// </summary>
    public static void WriteCatalogItems(ContentDefinition definition, string catalogDir)
    {
        foreach (ItemDefinition item in definition.Items)
        {
            if (!Rarities.Contains(item.Rarity, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Item '{item.Id}' has unknown rarity '{item.Rarity}'");
            }
        }

        foreach (MobDefinition mob in definition.Mobs)
        {
            if (mob.Collection is { } collection && !Rarities.Contains(collection.Rarity, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Mob '{mob.Id}' has a collection rarity '{collection.Rarity}' that is unknown");
            }
        }

        var records = new JsonArray();
        foreach (ItemDefinition item in definition.Items)
        {
            bool isTool = item.Type.Equals("TOOL", StringComparison.OrdinalIgnoreCase);
            bool isScroll = item.Type.Equals("ADVENTURE_SCROLL", StringComparison.OrdinalIgnoreCase);
            JsonObject record = new()
            {
                ["id"] = ItemUuid(item.Id),
                // the name rides the vanilla contract: the shipped items.json
                // carries no "minecraft:" prefix on ANY of its 688 names,
                // and the client resolves an item's icon (and its journal
                // rendering) by the bare name into the pack's icon registries
                // (item_texture.json keys are bare). A prefixed name is a
                // name the client cannot resolve - the journal screen that
                // renders every catalog item never finishes loading, exactly
                // the field report ("nadal dziennik nie działa")
                ["name"] = item.Name ?? item.Id,
                ["aux"] = 0,
                ["stackable"] = !isTool,
                ["type"] = isTool ? "TOOL" : isScroll ? "ADVENTURE_SCROLL" : "ITEM",
                ["category"] = item.CatalogCategory,
                ["rarity"] = item.Rarity,
                // an adventure crystal is consumed on use - the vanilla
                // crystals carry CONSUME, and the client's Adventures tab
                // offers the use exactly for that use type
                ["useType"] = isScroll ? "CONSUME" : "NONE",
                ["alternativeUseType"] = "NONE",
                ["experience"] = new JsonObject
                {
                    ["tappable"] = 0,
                    ["encounter"] = 0,
                    ["crafting"] = 0,
                    ["journal"] = 0,
                },
            };

            if (item.Tool is { } tool)
            {
                JsonObject toolInfo = new()
                {
                    ["blockDamage"] = tool.BlockDamage,
                    ["mobDamage"] = tool.MobDamage,
                    ["maxWear"] = tool.MaxWear,
                };
                if (tool.EfficiencyCategory is not null)
                {
                    toolInfo["efficiencyCategory"] = tool.EfficiencyCategory;
                }

                record["toolInfo"] = toolInfo;
            }

            records.Add(record);
        }

        // the collection mobs' spawn eggs: MOB records with their health and
        // the journal entry - the bestiary card
        foreach (MobDefinition mob in definition.Mobs)
        {
            if (mob.Collection is not { } collection)
            {
                continue;
            }

            records.Add(MobRecord(mob.Id, collection));
        }

        // the vanilla collection mobs (cow, pig, chicken, sheep): the same
        // MOB record and bestiary card over their own bare ids - except the
        // names the game's own catalog already owns (the raw chicken IS an
        // item in its own right, name chicken aux 0): a second record with
        // the same name/aux fails the loader's duplicate check at boot -
        // the field report's ApiServer crash-loop, "Duplicate item
        // name/aux chicken 0". The tappable drops the game's own record
        // instead (the egg rewrite resolves it); the tinted-egg icon skips
        // it too (the game's icon owns the atlas key)
        HashSet<string> gameNames = GameItemNames(catalogDir);
        foreach (VanillaCollectionDefinition vanilla in definition.VanillaCollections)
        {
            if (gameNames.Contains($"{vanilla.Id}.0"))
            {
                continue;
            }

            records.Add(MobRecord(vanilla.Id, vanilla.Collection));
        }

        Directory.CreateDirectory(catalogDir);
        File.WriteAllText(Path.Combine(catalogDir, "items_content.json"), records.ToJsonString(IndentJson));

        // the bestiary journal groups the MOB cards file under, merged over
        // the game's own groups by the runtime catalog - but ONLY the names
        // the vanilla catalog does not already declare: the wire groups are
        // the mapped vanilla names (see VanillaJournalGroup), and a content
        // entry with a vanilla name would shadow the game's own group record
        // instead of joining it
        HashSet<string> groupNames = definition.Mobs
            .Where(mob => mob.Collection is not null)
            .Select(mob => VanillaJournalGroup(mob.Id, mob.Collection!.JournalGroup))
            .Concat(definition.VanillaCollections.Select(vanilla => VanillaJournalGroup(vanilla.Id, vanilla.Collection.JournalGroup)))
            .Where(name => !VanillaJournalGroups.Contains(name, StringComparer.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        if (groupNames.Count > 0)
        {
            var groups = new JsonArray();
            foreach (string name in groupNames)
            {
                groups.Add(new JsonObject
                {
                    ["id"] = ItemUuid("journal-group:" + name),
                    ["name"] = name,
                    ["parentCollection"] = "MOBS",
                    ["order"] = 900,
                    ["defaultSound"] = null,
                });
            }

            File.WriteAllText(Path.Combine(catalogDir, "itemJournalGroups_content.json"), groups.ToJsonString(IndentJson));
        }
        else
        {
            // all mapped groups are vanilla - the game's own catalog declares
            // them. Remove any content journal-group file an older injector
            // wrote (the "1.20.4 mobs" group): a stale merged entry would
            // keep declaring a group the 2019 client cannot render.
            string legacyGroups = Path.Combine(catalogDir, "itemJournalGroups_content.json");
            if (File.Exists(legacyGroups))
            {
                File.Delete(legacyGroups);
            }
        }
    }

    /// <summary>
    /// The spawn-egg MOB catalog record of a collection (content or vanilla):
    /// the bare-name contract rides the mob's own id - the vanilla mob items
    /// ride "spawn_egg"+aux, and ours ride the mob's own bare id - the
    /// tinted egg lands at item_texture.json[&lt;id&gt;] under exactly that key.
    /// </summary>
    /// <summary>
    /// The name/aux pairs the game's own catalog (the staticdata
    /// <c>items.json</c> beside the content file) already owns. Empty when
    /// the file is absent (a fresh test dir, the cold-start build) - nothing
    /// is taken, every record rides.
    /// </summary>
    private static HashSet<string> GameItemNames(string catalogDir)
    {
        string file = Path.Combine(catalogDir, "items.json");
        if (!File.Exists(file))
        {
            return [];
        }

        HashSet<string> names = [];
        try
        {
            if (JsonNode.Parse(StripJsonComments(File.ReadAllText(file))) is not JsonArray records)
            {
                return [];
            }

            foreach (JsonNode? record in records)
            {
                if (record?["name"] is JsonValue name && record["aux"] is JsonValue aux)
                {
                    names.Add($"{name.GetValue<string>()}.{aux.GetValue<int>()}");
                }
            }
        }
        catch (JsonException)
        {
            // the game's own catalog is malformed beyond the injector's
            // reach - behave as if nothing is taken rather than block the
            // content write; the loader will speak up on its own
        }

        return names;
    }

    /// <summary>
    /// The item id the tappable of a vanilla collection mob drops as its own
    /// egg: the game's own record's uuid when the game's catalog owns the
    /// name (the chicken - the raw-chicken item drops as the chicken itself,
    /// exactly "tap the chicken, get the chicken"), the deterministic
    /// content uuid otherwise.
    /// </summary>
    public static string VanillaCollectionEggItemId(string id, string? catalogDir)
    {
        if (catalogDir is not null && File.Exists(Path.Combine(catalogDir, "items.json")))
        {
            try
            {
                if (JsonNode.Parse(StripJsonComments(File.ReadAllText(Path.Combine(catalogDir, "items.json")))) is JsonArray records)
                {
                    foreach (JsonNode? record in records)
                    {
                        if (record?["name"] is JsonValue name
                            && name.GetValue<string>() == id
                            && record["aux"] is JsonValue aux && aux.GetValue<int>() == 0
                            && record["id"] is JsonValue uuid)
                        {
                            return uuid.GetValue<string>();
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // fall through to the deterministic uuid
            }
        }

        return ItemUuid(id);
    }

    private static JsonObject MobRecord(string id, MobCollectionDefinition collection)
        => new()
        {
            ["id"] = ItemUuid(id),
            ["name"] = id,
            ["aux"] = 0,
            ["stackable"] = true,
            ["type"] = "MOB",
            ["category"] = "MOBS",
            ["rarity"] = collection.Rarity,
            ["useType"] = "NONE",
            ["alternativeUseType"] = "NONE",
            ["mobInfo"] = new JsonObject
            {
                ["health"] = collection.Health,
            },
            ["journalEntry"] = new JsonObject
            {
                // the group the 2019 client can render: never a made-up name
                // on the wire (see VanillaJournalGroup) - "1.20.4 mobs" is
                // exactly the unknown string that made the client drop the
                // whole catalog response
                ["group"] = VanillaJournalGroup(id, collection.JournalGroup),
                ["order"] = collection.Order + 5000,
                ["biome"] = collection.Biome,
                ["behavior"] = collection.Behavior,
                ["sound"] = null,
            },
            ["experience"] = new JsonObject
            {
                ["tappable"] = 0,
                ["encounter"] = 0,
                ["crafting"] = 0,
                ["journal"] = collection.JournalExperience,
            },
        };

    /// <summary>
    /// Writes the definition's crafting recipes to
    /// <c>catalog/recipes_content.json</c> in the recipes.json format; the
    /// runtime catalog merges them over the game's own recipes by recipe id.
    /// </summary>
    public static void WriteCatalogRecipes(IReadOnlyList<CraftingRecipeDefinition> recipes, string catalogDir)
    {
        if (recipes.Count == 0)
        {
            return;
        }

        var records = new JsonArray();
        foreach (CraftingRecipeDefinition recipe in recipes)
        {
            records.Add(new JsonObject
            {
                ["id"] = recipe.Id,
                ["duration"] = recipe.Duration,
                ["category"] = recipe.Category,
                ["ingredients"] = new JsonArray([.. recipe.Ingredients.Select(ingredient => new JsonObject
                {
                    ["count"] = ingredient.Count,
                    ["possibleItemIds"] = new JsonArray([.. ingredient.PossibleItemIds.Select(id => JsonValue.Create(id))]),
                })]),
                ["output"] = new JsonObject
                {
                    ["itemId"] = recipe.Output.ItemId,
                    ["count"] = recipe.Output.Count,
                },
                ["returnItems"] = new JsonArray([.. recipe.ReturnItems.Select(output => new JsonObject
                {
                    ["itemId"] = output.ItemId,
                    ["count"] = output.Count,
                })]),
            });
        }

        Directory.CreateDirectory(catalogDir);
        File.WriteAllText(Path.Combine(catalogDir, "recipes_content.json"), records.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Appends the definition's mobs to tappables/tappable_metadata.json.
    /// The original file carries // comments; it is re-serialized without
    /// them.
    /// </summary>
    public static void PatchTappableMetadata(IReadOnlyList<MobDefinition> mobs, IReadOnlyList<BlockTappableDefinition> tappables, string packDir)
    {
        string path = Path.Combine(packDir, "tappables", "tappable_metadata.json");
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("The served resource pack has no tappables/tappable_metadata.json.");
        }

        JsonNode? root = JsonNode.Parse(StripJsonComments(File.ReadAllText(path)))
            ?? throw new InvalidOperationException("Malformed tappable_metadata.json.");
        JsonObject tags = root["tags"]!.AsObject();
        JsonObject vignettes = root["vignettes"]!.AsObject();

        foreach (MobDefinition mob in mobs)
        {
            string id = mob.Id;
            tags[char.ToUpperInvariant(id[0]) + id[1..]] = new JsonArray($"genoa:{id}_tappable_map");
            vignettes[$"genoa:{id}_tappable_map"] = new JsonArray(
                $"genoa:{id}_tappable_sequence_vignette",
                $"genoa:{id}_tappable_sequence_rare_vignette",
                $"genoa:{id}_tappable_sequence_epic_vignette");
        }

        foreach (BlockTappableDefinition tappable in tappables)
        {
            string id = tappable.Id;
            // the block tags join capitalized segments like the pack's own
            // "Sand_Mine" / "Chest_Gift" do
            string tag = string.Join("_", id.Split('_').Select(segment => char.ToUpperInvariant(segment[0]) + segment[1..]));
            tags[tag] = new JsonArray($"genoa:{id}_tappable_map");
            vignettes[$"genoa:{id}_tappable_map"] = new JsonArray(
                $"genoa:{id}_tappable_sequence_vignette",
                $"genoa:{id}_tappable_sequence_rare_vignette",
                $"genoa:{id}_tappable_sequence_epic_vignette");
        }

        File.WriteAllText(path, root.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Clones the pack's own sand_mound block tappable for a definition's
    /// block tappable: the map actor, the tap sequence entities with their
    /// vignette trio and the world entity definition are copied with every
    /// sand_mound reference renamed to the new id, while the textures come
    /// from the bedrock-samples block textures tiled up to the mound
    /// texture sizes (stage 0 paints the untouched look, the sequence frames
    /// dig through the later stages).
    /// </summary>
    public static void AddBlockTappable(BlockTappableDefinition tappable, string packDir, string samplesDir)
    {
        string id = tappable.Id;

        // the clone sources per template: the staged sand mound (with its
        // four shared sand animations and the rare/epic sequence entities)
        // or the single-texture chest
        List<string[]> clonedFiles = tappable.CloneFrom switch
        {
            "chest" =>
            [
                ["tappables", "chest", "map", "chest_tap_map.ent.json"],
                ["tappables", "chest", "map", "chest_tap_map.geo.json"],
                ["tappables", "chest", "map", "chest_tappable_awardTransition.anim.json"],
                ["tappables", "chest", "map", "chest_tappable_mapDespawn.anim.json"],
                ["tappables", "chest", "map", "chest_tappable_mapIdle.anim.json"],
                ["tappables", "chest", "map", "chest_tappable_mapSpawn.anim.json"],
                ["tappables", "chest", "map", "chest_tappable_tapped.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq.ent.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq.geo.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq.vig.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_epic.vig.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_rare.vig.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_award.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_award_loop.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_award_transition.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_enter.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_idle.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_1.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_2.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_3.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_4.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_5.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_6.anim.json"],
                ["tappables", "chest", "sequence", "chest_tap_seq_tap_7.anim.json"],
                ["entity", "tappable_chest.ent.json"],
                ["models", "entity", "chest_tappable.geo.json"],
            ],
            _ =>
            [
                ["tappables", "sand_mound", "map", "sand_mound_a_tap_map.ent.json"],
                ["tappables", "sand_mound", "map", "sand_mound_a_tap_map.geo.json"],
                ["tappables", "sand_mound", "map", "sand_tappable_awardTransition.anim.json"],
                ["tappables", "sand_mound", "map", "sand_tappable_mapDespawn.anim.json"],
                ["tappables", "sand_mound", "map", "sand_tappable_mapSpawn.anim.json"],
                ["tappables", "sand_mound", "map", "sand_tappable_tapped.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq.ent.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq.geo.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq.vig.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq_rare.ent.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq_rare.vig.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq_epic.ent.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_a_tap_seq_epic.vig.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_award.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_award_loop.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_award_transition.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_1.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_2.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_3.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_4.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_5.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_6.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tap_seq_tap_7.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tappable_enter.anim.json"],
                ["tappables", "sand_mound", "sequence", "sand_mound_tappable_idle.anim.json"],
                ["entity", "tappable_sand_mound_a.ent.json"],
                ["models", "entity", "sand_mound_a.geo.json"],
            ],
        };

        string template = tappable.CloneFrom;

        foreach (string[] relative in clonedFiles)
        {
            string source = Path.Combine(packDir, Path.Combine(relative));
            if (!File.Exists(source))
            {
                throw new InvalidOperationException(
                    $"The served resource pack has no {template} tappable to clone from " +
                    $"({string.Join('/', relative)}) - it must be the standard Minecraft Earth genoa pack.");
            }

            // the content renames only whole template tokens and the
            // template-namespace animation names; the sand_tappable file-name
            // prefix must NOT be replaced in the content - "sand_tappable"
            // is a substring of the renamed "suspicious_sand_tappable" and
            // would double-replace
            string text;
            string target;
            if (template == "chest")
            {
                text = File.ReadAllText(source).Replace("chest", id);
                target = string.Join('/', relative).Replace("chest", id);
            }
            else
            {
                text = File.ReadAllText(source)
                    .Replace("sand_mound_a", id)
                    .Replace("sand_mound", id)
                    .Replace("animation.sand.tappable", $"animation.{id}.tappable")
                    .Replace("textures/entity/tappable_sand_mound", $"textures/entity/tappable_{id}");
                target = string.Join('/', relative)
                    .Replace("sand_mound_a", id)
                    .Replace("sand_mound", id)
                    .Replace("sand_tappable", $"{id}_tappable");
            }

            string targetPath = Path.Combine(packDir, Path.Combine(target.Split('/')));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllText(targetPath, text);
        }

        if (template == "chest")
        {
            // the chest keeps its single texture, tinted with the definition's
            // nether hue (the map actor and the sequence share it)
            string chestTexture = Path.Combine(packDir, "tappables", "chest", "chest.png");
            if (tappable.Tint is { } tint)
            {
                WriteTintedTexture(chestTexture, Path.Combine(packDir, "tappables", id, $"{id}.png"), tint);
                WriteTintedTexture(chestTexture, Path.Combine(packDir, "textures", "entity", $"tappable_{id}.png"), tint);
            }
            else
            {
                File.Copy(chestTexture, Path.Combine(packDir, "tappables", id, $"{id}.png"), overwrite: true);
                File.Copy(chestTexture, Path.Combine(packDir, "textures", "entity", $"tappable_{id}.png"), overwrite: true);
            }

            return;
        }

        // the cloned entities reference these texture stages (the vig files
        // reference their own cloned entities by identifier; all names were
        // renamed consistently above)
        string stagesDir = Path.Combine(samplesDir, "textures", "blocks");
        string StagePath(int index)
            => Path.Combine(stagesDir, $"{tappable.TextureStages![Math.Clamp(index, 0, tappable.TextureStages.Count - 1)]}.png");

        // the untouched look: the map actor and world entity texture
        WriteTiledTexture(StagePath(0), Path.Combine(packDir, "tappables", id, $"{id}.png"), 128, tappable.Tint);
        WriteTiledTexture(StagePath(0), Path.Combine(packDir, "textures", "entity", $"tappable_{id}.png"), 64, tappable.Tint);

        // the tap-sequence frames dig deeper with every tap: frame 02 opens
        // the block, 03 digs on, 04 and later are the dug-out bottom
        for (int frame = 2; frame <= 8; frame++)
        {
            int stage = frame switch
            {
                2 => 1,
                3 => 2,
                _ => tappable.TextureStages.Count - 1,
            };
            WriteTiledTexture(StagePath(stage), Path.Combine(packDir, "tappables", id, "sequence", $"{id}_{frame:D2}.png"), 128, tappable.Tint);
        }
    }

    /// <summary>
    /// Writes the collection mobs' egg icons: bedrock-samples' egg.png tinted
    /// with each mob's spawn-egg colour, registered in the atlas and the
    /// client journal under the mob's own id.
    /// </summary>
    public static void AddMobEggIcons(IReadOnlyList<MobDefinition> mobs, string packDir, string samplesDir)
        => AddEggIcons([.. mobs.Where(mob => mob.Collection is not null).Select(mob => (mob.Id, mob.Collection!))], packDir, samplesDir);

    /// <summary>
    /// The vanilla collection mobs' egg icons: egg.png tinted per collection,
    /// registered in the atlas and the client item journal exactly like a
    /// content mob's - the client resolves the bare item name into the
    /// pack's registries, so the served pack must carry the four eggs too.
    /// </summary>
    public static void AddVanillaCollectionEggIcons(IReadOnlyList<VanillaCollectionDefinition> vanilla, string packDir, string samplesDir)
        => AddEggIcons([.. vanilla.Select(entry => (entry.Id, entry.Collection))], packDir, samplesDir);

    private static void AddEggIcons(IReadOnlyList<(string Id, MobCollectionDefinition Collection)> eggs, string packDir, string samplesDir)
    {
        if (eggs.Count == 0)
        {
            return;
        }

        string egg = Path.Combine(samplesDir, "textures", "items", "egg.png");
        if (!File.Exists(egg))
        {
            throw new InvalidOperationException("bedrock-samples has no egg.png to tint the collection mobs' eggs from");
        }

        // the ids the pack's own registries already carry (the vanilla
        // chicken food item owns its atlas key and its client item) keep
        // their game icons - the tinted egg must not repaint a vanilla
        // item; their MOB catalog record is skipped the same way (the
        // game's own record stands)
        JsonNode? atlas = JsonNode.Parse(StripJsonComments(File.ReadAllText(Path.Combine(packDir, "textures", "item_texture.json"))))
            ?? throw new InvalidOperationException("Malformed textures/item_texture.json.");
        JsonObject textureData = atlas["texture_data"]!.AsObject();
        string itemsClientPath = Path.Combine(packDir, "items_client.json");
        JsonNode? itemsClient = JsonNode.Parse(StripJsonComments(File.ReadAllText(itemsClientPath)))
            ?? throw new InvalidOperationException("Malformed items_client.json.");
        JsonObject clientItems = itemsClient["items"]!.AsObject();
        eggs = [.. eggs.Where(pair => !textureData.ContainsKey(pair.Id) && !clientItems.ContainsKey(pair.Id))];
        if (eggs.Count == 0)
        {
            return;
        }

        foreach ((string id, MobCollectionDefinition collection) in eggs)
        {
            string targetPath = Path.Combine(packDir, "textures", "items", $"{id}.png");
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            WriteTintedTexture(egg, targetPath, collection.EggTint);
        }

        foreach ((string id, _) in eggs)
        {
            textureData[id] = new JsonObject { ["textures"] = $"textures/items/{id}" };
        }

        File.WriteAllText(Path.Combine(packDir, "textures", "item_texture.json"), atlas.ToJsonString(IndentJson));

        foreach ((string id, _) in eggs)
        {
            clientItems[id] = new JsonObject
            {
                ["icon"] = id,
                ["category"] = "Nature",
                ["use_animation"] = null,
                ["render_offsets"] = "miscellaneous",
            };
        }

        File.WriteAllText(itemsClientPath, itemsClient.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Gilds every tappable map actor in the pack: each *_tap_map.ent.json
    /// gains a *_golden_tap_map.ent.json sibling beside it (same geometry
    /// and animations as the base actor, the identifier gilded and the
    /// texture a gold-blended copy of the base), and the tappable metadata
    /// learns the icons under a Golden tag with the base's vignette trio.
    /// The generator rolls the gilded icon as a spawn modifier; the client
    /// renders the same model in gold and digs the base's epic vignette.
    /// </summary>
    public static void AddGoldenTappables(string packDir)
    {
        string metadataPath = Path.Combine(packDir, "tappables", "tappable_metadata.json");
        if (!File.Exists(metadataPath))
        {
            throw new InvalidOperationException("The served resource pack has no tappables/tappable_metadata.json.");
        }

        JsonNode? metadata = JsonNode.Parse(StripJsonComments(File.ReadAllText(metadataPath)))
            ?? throw new InvalidOperationException("Malformed tappable_metadata.json.");
        JsonObject tags = metadata["tags"]!.AsObject();
        JsonObject vignettes = metadata["vignettes"]!.AsObject();

        var goldenIcons = new List<string>();
        foreach (string entFile in Directory.EnumerateFiles(packDir, "*_tap_map.ent.json", SearchOption.AllDirectories))
        {
            string fileName = Path.GetFileName(entFile);
            if (fileName.Contains("_golden_"))
            {
                continue;
            }

            JsonNode? ent = JsonNode.Parse(StripJsonComments(File.ReadAllText(entFile)));
            JsonObject? description = ent?["minecraft:client_entity"]?["description"]?.AsObject();
            if (description is null || description["identifier"] is not JsonValue identifierValue
                || !identifierValue.TryGetValue<string>(out string? icon) || string.IsNullOrWhiteSpace(icon)
                || !icon.EndsWith("_tappable_map", StringComparison.Ordinal) || icon.Contains("_golden_"))
            {
                continue;
            }

            string texture = description["textures"]?["default"]?.GetValue<string>()
                ?? throw new InvalidOperationException($"The map actor '{icon}' has no default texture");
            string baseTexturePath = Path.Combine(packDir, texture + ".png");
            if (!File.Exists(baseTexturePath))
            {
                throw new InvalidOperationException($"The map actor '{icon}' texture '{texture}' is missing from the pack");
            }

            // the gilded sibling: the same rig and animations, the golden
            // identifier and a gold-blended copy of the texture beside it
            string goldenTexture = texture + "_golden";
            WriteGoldenTexture(baseTexturePath, Path.Combine(packDir, goldenTexture + ".png"));
            description["identifier"] = icon.Replace("_tappable_map", "_golden_tappable_map");
            description["textures"]!["default"] = goldenTexture;

            string targetEnt = Path.Combine(Path.GetDirectoryName(entFile)!, fileName.Replace("_tap_map.ent.json", "_golden_tap_map.ent.json"));
            File.WriteAllText(targetEnt, ent!.ToJsonString(IndentJson));

            string goldenIcon = icon.Replace("_tappable_map", "_golden_tappable_map");
            goldenIcons.Add(goldenIcon);
        }

        if (goldenIcons.Count == 0)
        {
            return;
        }

        tags["Golden"] = new JsonArray([.. goldenIcons.Select(icon => JsonValue.Create(icon))]);
        foreach (string goldenIcon in goldenIcons)
        {
            // the golden tap plays the base's vignette trio (the epic one is
            // the gilded experience the definition aimed at)
            string baseIcon = goldenIcon.Replace("_golden_tappable_map", "_tappable_map");
            if (vignettes[baseIcon] is { } baseVignettes)
            {
                vignettes[goldenIcon] = baseVignettes.DeepClone();
            }
        }

        File.WriteAllText(metadataPath, metadata!.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Blends a texture toward gold (60% of the way, the alpha kept) - the
    /// gilded variant of a map actor's texture.
    /// </summary>
    private static void WriteGoldenTexture(string sourcePath, string targetPath)
    {
        using SKBitmap source = SKBitmap.Decode(sourcePath)
            ?? throw new InvalidOperationException($"Could not decode the texture '{sourcePath}'.");
        using SKBitmap target = new(source.Width, source.Height);
        using (SKCanvas canvas = new(target))
        {
            canvas.Clear(SKColors.Transparent);
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    SKColor pixel = source.GetPixel(x, y);
                    canvas.DrawPoint(x, y, new SKColor(
                        (byte)((pixel.Red * 40 + 246 * 60) / 100),
                        (byte)((pixel.Green * 40 + 201 * 60) / 100),
                        (byte)((pixel.Blue * 40 + 68 * 60) / 100),
                        pixel.Alpha));
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        using SKImage image = SKImage.FromBitmap(target);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(targetPath);
        data.SaveTo(stream);
    }

    /// <summary>
    /// Copies a PNG tinted with a hex colour (every pixel's RGB multiplied by
    /// the tint) - egg.png tinted into a spawn egg, the nether chest's
    /// texture purpled.
    /// </summary>
    private static void WriteTintedTexture(string sourcePath, string targetPath, string hexTint)
    {
        if (!File.Exists(sourcePath))
        {
            throw new InvalidOperationException($"The texture '{sourcePath}' is missing for the tinted copy");
        }

        using SKBitmap source = SKBitmap.Decode(sourcePath)
            ?? throw new InvalidOperationException($"Could not decode the texture '{sourcePath}'.");
        ApplyTint(source, hexTint);

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        using SKImage image = SKImage.FromBitmap(source);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(targetPath);
        data.SaveTo(stream);
    }

    private static void ApplyTint(SKBitmap bitmap, string hexTint)
    {
        SKColor tint = ParseHexColor(hexTint);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                bitmap.SetPixel(x, y, new SKColor(
                    (byte)(pixel.Red * tint.Red / 255),
                    (byte)(pixel.Green * tint.Green / 255),
                    (byte)(pixel.Blue * tint.Blue / 255),
                    pixel.Alpha));
            }
        }
    }

    private static SKColor ParseHexColor(string hex)
    {
        string digits = hex.TrimStart('#');
        if (digits.Length != 6 || !uint.TryParse(digits, System.Globalization.NumberStyles.HexNumber, null, out uint value))
        {
            throw new InvalidOperationException($"The tint '{hex}' is not a #rrggbb colour");
        }

        return new SKColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>
    /// Tiles a square bedrock block texture up to the mound texture size
    /// (16x16 tiles up to 128x128 for the map actor, 64x64 for the world
    /// entity) - every cube face samples a region of tiled block pixels, so
    /// the cloned mound renders as solid suspicious sand.
    /// </summary>
    private static void WriteTiledTexture(string sourcePath, string targetPath, int size, string? hexTint = null)
    {
        if (!File.Exists(sourcePath))
        {
            throw new InvalidOperationException($"bedrock-samples has no block texture '{sourcePath}' for the tappable");
        }

        using SKBitmap source = SKBitmap.Decode(sourcePath)
            ?? throw new InvalidOperationException($"Could not decode the block texture '{sourcePath}'.");
        using SKBitmap target = new(size, size);
        using (SKCanvas canvas = new(target))
        {
            for (int x = 0; x < size; x += source.Width)
            {
                for (int y = 0; y < size; y += source.Height)
                {
                    canvas.DrawBitmap(source, x, y);
                }
            }
        }

        if (hexTint is not null)
        {
            ApplyTint(target, hexTint);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        using SKImage image = SKImage.FromBitmap(target);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(targetPath);
        data.SaveTo(stream);
    }

    /// <summary>Bumps the pack's manifest patch version so clients redownload it.</summary>
    public static void BumpManifestVersion(string packDir)
    {
        string path = Path.Combine(packDir, "manifest.json");
        JsonNode? root = JsonNode.Parse(File.ReadAllText(path))
            ?? throw new InvalidOperationException("Malformed manifest.json in the resource pack.");
        JsonArray version = root["header"]!["version"]!.AsArray();
        version[^1] = version[^1]!.GetValue<int>() + 1;
        File.WriteAllText(path, root.ToJsonString(IndentJson));
    }

    // ------------------------------------------------------------------
    // the GPS map's biome palette - the per-area colors the client paints
    // every map tile with, read from map/biome_palette.json in the resource
    // pack. A map theme is a palette rewrite: the pack's own palette is
    // preserved beside the themed one the first time a theme is applied,
    // so switching back restores the original exactly.

    /// <summary>The pack's own palette, preserved beside the live one the first time a theme is applied.</summary>
    private const string PristinePaletteEntry = "map/biome_palette.plains.json";

    /// <summary>
    /// Rewrites the pack's GPS map palette for a map biome theme:
    /// <c>"winter"</c> washes the greens into snow, freezes the water pale
    /// and whitens the beaches (the snow-covered tiles), <c>"nether"</c>
    /// turns the greens crimson and the water to lava, <c>"verdant"</c>
    /// paints every area its own fresh green. The original palette is kept
    /// beside the themed one and restored when the theme is <c>"plains"</c>
    /// /null again. A pack without map/biome_palette.json (the unit
    /// fixtures) skips the theme silently; unknown biome keys wash toward
    /// the theme's ground color so nothing stays green by accident.
    /// </summary>
    public static void ApplyBiomePalette(string? theme, string packDir)
    {
        string normalized = ThemeName(theme);
        string palettePath = Path.Combine(packDir, "map", "biome_palette.json");
        if (!File.Exists(palettePath))
        {
            return;
        }

        string pristinePath = Path.Combine(packDir, PristinePaletteEntry);
        if (normalized == "plains")
        {
            if (File.Exists(pristinePath))
            {
                File.Copy(pristinePath, palettePath, overwrite: true);
            }

            return;
        }

        if (!File.Exists(pristinePath))
        {
            File.Copy(palettePath, pristinePath);
        }

        JsonNode? root = JsonNode.Parse(File.ReadAllText(pristinePath));
        if (root?["biomes"]?[0] is not JsonObject biome)
        {
            return;
        }

        Dictionary<string, (float[] Base, float[]? Wall)>? palette = ThemePalette(normalized);
        if (palette is null)
        {
            return;
        }

        float[] ground = normalized switch
        {
            // the wash ground of each theme: the snow for winter, the
            // crimson for nether, the grass for verdant, the amber for
            // autumn
            "winter" => [0.85f, 0.88f, 0.94f],
            "nether" => [0.5f, 0.12f, 0.1f],
            "verdant" => [0.45f, 0.54f, 0.26f],
            "autumn" => [0.78f, 0.6f, 0.24f],
            _ => [0.5f, 0.12f, 0.1f],
        };
        foreach (KeyValuePair<string, JsonNode> area in biome)
        {
            if (area.Value is not JsonObject colors)
            {
                continue;
            }

            if (palette.TryGetValue(area.Key, out (float[] Base, float[]? Wall) themed))
            {
                colors["base_color"] = ColorJson(themed.Base);
                if (themed.Wall is { } wall && colors.ContainsKey("wall_color"))
                {
                    colors["wall_color"] = ColorJson(wall);
                }
            }
            else if (colors["base_color"] is JsonArray baseColor)
            {
                colors["base_color"] = ColorJson(Wash(baseColor, ground, 0.8f));
            }
        }

        File.WriteAllText(palettePath, root.ToJsonString(IndentJson));
    }

    /// <summary>The per-area colors of a theme, keyed by the palette's own biome keys.</summary>
    private static Dictionary<string, (float[] Base, float[]? Wall)>? ThemePalette(string theme) => theme switch
    {
        // snow-covered tiles: the greens go snow, the water freezes pale,
        // the beaches whiten, the mountains cap, the roads stay plowed dark
        // and the forests keep their pines for contrast against the snow
        "winter" => new Dictionary<string, (float[], float[]?)>
        {
            ["athletic_fields"] = ([0.82f, 0.86f, 0.90f], [0.35f, 0.40f, 0.50f]),
            ["base_background"] = ([0.85f, 0.88f, 0.94f], [0.40f, 0.45f, 0.55f]),
            ["buildings"] = ([0.88f, 0.90f, 0.93f], [0.42f, 0.28f, 0.18f]),
            ["footpaths"] = ([0.50f, 0.48f, 0.46f], null),
            ["forests"] = ([0.16f, 0.30f, 0.20f], [0.10f, 0.20f, 0.14f]),
            ["highway_major"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_minor"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_service"] = ([0.20f, 0.184f, 0.188f], null),
            ["mountains"] = ([0.78f, 0.81f, 0.86f], null),
            ["beaches"] = ([0.96f, 0.96f, 0.98f], null),
            ["open_private_areas"] = ([0.83f, 0.86f, 0.92f], [0.38f, 0.42f, 0.52f]),
            ["open_public_areas"] = ([0.84f, 0.87f, 0.93f], [0.38f, 0.42f, 0.52f]),
            ["pedestrian_walkways"] = ([0.62f, 0.60f, 0.55f], null),
            ["pier"] = ([0.55f, 0.40f, 0.30f], null),
            ["restricted_areas"] = ([0.82f, 0.85f, 0.90f], [0.35f, 0.40f, 0.50f]),
            ["water"] = ([0.62f, 0.76f, 0.88f], null),
        },

        // the nether event's look: the greens turn crimson, the water is
        // lava, the mountains go basalt, the beaches soul sand and the
        // buildings nether brick
        "nether" => new Dictionary<string, (float[], float[]?)>
        {
            ["athletic_fields"] = ([0.45f, 0.10f, 0.08f], [0.30f, 0.06f, 0.05f]),
            ["base_background"] = ([0.50f, 0.12f, 0.10f], [0.30f, 0.06f, 0.05f]),
            ["buildings"] = ([0.32f, 0.10f, 0.12f], [0.42f, 0.16f, 0.12f]),
            ["footpaths"] = ([0.22f, 0.12f, 0.10f], null),
            ["forests"] = ([0.28f, 0.06f, 0.12f], [0.18f, 0.04f, 0.08f]),
            ["highway_major"] = ([0.09f, 0.05f, 0.06f], null),
            ["highway_minor"] = ([0.09f, 0.05f, 0.06f], null),
            ["highway_service"] = ([0.14f, 0.08f, 0.08f], null),
            ["mountains"] = ([0.16f, 0.14f, 0.16f], null),
            ["beaches"] = ([0.78f, 0.68f, 0.42f], null),
            ["open_private_areas"] = ([0.45f, 0.10f, 0.09f], [0.30f, 0.06f, 0.05f]),
            ["open_public_areas"] = ([0.46f, 0.11f, 0.09f], [0.30f, 0.06f, 0.05f]),
            ["pedestrian_walkways"] = ([0.40f, 0.20f, 0.10f], null),
            ["pier"] = ([0.40f, 0.20f, 0.14f], null),
            ["restricted_areas"] = ([0.44f, 0.10f, 0.09f], [0.30f, 0.06f, 0.05f]),
            ["water"] = ([0.85f, 0.25f, 0.05f], null),
        },

        // the autumn look: the greens turn gold and amber, the forests
        // rust, the water cools to slate-teal, the beaches go ochre and
        // the mountains dress in dying heather
        "autumn" => new Dictionary<string, (float[], float[]?)>
        {
            ["athletic_fields"] = ([0.72f, 0.55f, 0.22f], [0.50f, 0.38f, 0.16f]),
            ["base_background"] = ([0.78f, 0.60f, 0.24f], [0.50f, 0.38f, 0.16f]),
            ["buildings"] = ([0.62f, 0.48f, 0.30f], [0.55f, 0.26f, 0.14f]),
            ["footpaths"] = ([0.45f, 0.33f, 0.20f], null),
            ["forests"] = ([0.55f, 0.30f, 0.08f], [0.38f, 0.20f, 0.06f]),
            ["highway_major"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_minor"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_service"] = ([0.20f, 0.184f, 0.188f], null),
            ["mountains"] = ([0.52f, 0.36f, 0.34f], null),
            ["beaches"] = ([0.80f, 0.65f, 0.38f], null),
            ["open_private_areas"] = ([0.70f, 0.54f, 0.24f], [0.48f, 0.36f, 0.15f]),
            ["open_public_areas"] = ([0.74f, 0.57f, 0.25f], [0.48f, 0.36f, 0.15f]),
            ["pedestrian_walkways"] = ([0.55f, 0.42f, 0.26f], null),
            ["pier"] = ([0.50f, 0.36f, 0.24f], null),
            ["restricted_areas"] = ([0.68f, 0.52f, 0.24f], [0.48f, 0.36f, 0.15f]),
            ["water"] = ([0.42f, 0.56f, 0.62f], null),
        },

        // the verdant look (the spring/summer slot of the calendar, March
        // -August): the fresh Pokemon-Green season - every area its own
        // color, the forests dark spruce, the parks and meadows light
        // green, the fields olive, the water blue, the roads asphalt, the
        // footpaths earth, the buildings gray
        "verdant" => new Dictionary<string, (float[], float[]?)>
        {
            ["athletic_fields"] = ([0.16f, 0.42f, 0.22f], [0.10f, 0.30f, 0.14f]),
            ["base_background"] = ([0.45f, 0.50f, 0.26f], [0.36f, 0.42f, 0.20f]),
            ["buildings"] = ([0.55f, 0.53f, 0.50f], [0.40f, 0.38f, 0.36f]),
            ["footpaths"] = ([0.45f, 0.36f, 0.25f], null),
            ["forests"] = ([0.10f, 0.26f, 0.12f], [0.06f, 0.18f, 0.08f]),
            ["highway_major"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_minor"] = ([0.133f, 0.125f, 0.125f], null),
            ["highway_service"] = ([0.20f, 0.184f, 0.188f], null),
            ["mountains"] = ([0.42f, 0.48f, 0.38f], null),
            ["beaches"] = ([0.82f, 0.78f, 0.60f], null),
            ["open_private_areas"] = ([0.52f, 0.66f, 0.30f], [0.36f, 0.50f, 0.20f]),
            ["open_public_areas"] = ([0.56f, 0.72f, 0.32f], [0.38f, 0.54f, 0.22f]),
            ["pedestrian_walkways"] = ([0.58f, 0.48f, 0.36f], null),
            ["pier"] = ([0.50f, 0.38f, 0.24f], null),
            ["restricted_areas"] = ([0.46f, 0.52f, 0.30f], [0.32f, 0.38f, 0.22f]),
            ["water"] = ([0.28f, 0.48f, 0.72f], null),
        },

        _ => null,
    };

    private static JsonArray ColorJson(float[] rgb)
        => [.. rgb.Select(channel => (JsonNode?)Math.Round(channel, 4))];

    /// <summary>Blends a palette color toward a theme color.</summary>
    private static float[] Wash(JsonArray color, float[] toward, float amount)
    {
        float[] washed = new float[3];
        for (int i = 0; i < 3; i++)
        {
            washed[i] = color[i]!.GetValue<float>() * (1 - amount) + toward[i] * amount;
        }

        return washed;
    }

    /// <summary>
    /// Rebuilds contents.json and textures/textures_list.json from the pack
    /// on disk - the same regeneration the patcher does after its overlay.
    /// </summary>
    public static void RegeneratePackIndexes(string packDir)
    {
        var contents = Directory.EnumerateFiles(packDir, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(packDir, file).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new JsonObject { ["path"] = path })
            .ToArray();
        File.WriteAllText(
            Path.Combine(packDir, "contents.json"),
            new JsonObject { ["content"] = new JsonArray(contents) }.ToJsonString(IndentJson));

        string[] textureExtensions = [".tga", ".tiff", ".png", ".jpg"];
        var textures = Directory.EnumerateFiles(Path.Combine(packDir, "textures"), "*", SearchOption.AllDirectories)
            .Where(file => textureExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Select(file =>
            {
                string directory = Path.GetDirectoryName(file)!;
                return Path.GetRelativePath(packDir, Path.Combine(directory, Path.GetFileNameWithoutExtension(file))).Replace('\\', '/');
            })
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        File.WriteAllText(
            Path.Combine(packDir, "textures", "textures_list.json"),
            new JsonArray(textures.Select(texture => (JsonNode?)texture).ToArray()).ToJsonString(IndentJson));
    }

    /// <summary>
    /// Adapts a bedrock-samples entity definition for the 1.16-era engine and
    /// returns the serialized JSON. Used by both delivery paths (the patcher
    /// overlay zip and the served genoa pack).
    /// <para>
    /// Variant mobs (the frog's temperate/cold/warm, the axolotl's five
    /// skins, the strider's saddled/suffocated set) reference more skins
    /// than the pack carries: pass the fixed texture the injection ships
    /// and their texture map collapses to the single <c>default</c> entry
    /// matching it (a no-op for the single-default mobs every earlier wave
    /// shipped), paired with <see cref="FixVariantRenderControllerSkins"/>
    /// pinning the render controller to <c>Texture.default</c>.
    /// </para>
    /// <para>
    /// Controller-less mobs (the strider ships no animation_controllers
    /// file - its entity definition plays its animations through
    /// <c>scripts.animate</c> instead) keep their own scripts: the
    /// pre_animation lines the old client can compute survive in front of
    /// the standard or pseudo-brain lines (the strider's walk and bristle
    /// variables drive the animations animate plays), and the animate list
    /// survives filtered to the entries that resolve into the mob's own
    /// animation file.
    /// </para>
    /// </summary>
    public static string AdaptEntityDefinition(
        string json,
        string mob,
        string[]? preAnimation = null,
        string? fixedTexture = null,
        bool keepOwnScripts = false)
    {
        JsonNode? root = JsonNode.Parse(StripJsonComments(json));
        JsonNode description = root?["minecraft:client_entity"]?["description"]
            ?? throw new InvalidOperationException($"Malformed entity definition for '{mob}'");

        // the samples' materials do not exist on the 1.16-era engine, and
        // the samples' mob textures carry transparent texels with black RGB
        // underneath - the alpha-tested material vanilla mob entities use
        // renders them correctly (an opaque fallback would paint the mob
        // black wherever its texture is transparent)
        if (description["materials"] is JsonObject materials)
        {
            foreach (KeyValuePair<string, JsonNode?> material in materials)
            {
                material.Value?.ReplaceWith("entity_alphatest");
            }
        }

        // sounds and particles the old engine has no definitions for
        if (description is JsonObject descriptionObject)
        {
            descriptionObject.Remove("sound_effects");
            descriptionObject.Remove("particle_effects");
        }

        // variant mobs reference skins the pack does not carry (the frog
        // maps temperate/cold/warm, the pack ships the temperate one): every
        // texture key the definition keeps but the pack lacks is a dangling
        // reference, so the map collapses to the one fixed skin the
        // resolver picked - the render controller rewrite pins its
        // expressions to Texture.default to match
        if (fixedTexture is not null && description["textures"] is JsonObject textures)
        {
            bool alreadyFixed = textures.Count == 1
                && textures.TryGetPropertyValue("default", out JsonNode? only)
                && only?.GetValue<string>() == fixedTexture;
            if (!alreadyFixed)
            {
                description["textures"] = new JsonObject { ["default"] = fixedTexture };
            }
        }

        // keep only Molang the 1.16 engine knows: the camel's dash-cooldown
        // lines call query.has_dash_cooldown (added in 1.20). Every mob we
        // ship only needs variable.moving for its walk animation blending,
        // unless the definition asked for the rewritten controllers' idle
        // cycles instead (preAnimation). A controller-less mob (the strider)
        // additionally keeps its own pre_animation lines the old client can
        // compute - its bristle and walk variables - and its animate list,
        // because nothing else wires its animations up.
        if (description["scripts"] is JsonObject || preAnimation is not null)
        {
            string[] lines = preAnimation ?? ["variable.moving = query.modified_move_speed > 0.0;"];
            if (keepOwnScripts && description["scripts"]?["pre_animation"] is JsonArray ownLines)
            {
                string[] computable = ownLines
                    .OfType<JsonValue>()
                    .Select(value => value.GetValue<string>())
                    .Where(line => AnimationControllerRewriter.IsClientComputable(line))
                    .ToArray();
                if (computable.Length > 0)
                {
                    lines = [.. computable, .. lines];
                }
            }

            JsonObject scripts = new JsonObject
            {
                ["pre_animation"] = new JsonArray(lines.Select(line => (JsonNode?)line).ToArray()),
            };

            // the animate entries are short names (or Molang-gated short
            // names) resolved through the definition's own animations map;
            // keep the ones that land in the mob's own animation file (the
            // strider's look_at_target/walk/bristle_flow) and drop the
            // shared-namespace ones the pack does not carry
            if (keepOwnScripts && description["scripts"]?["animate"] is JsonArray animate)
            {
                JsonObject? animations = description["animations"] as JsonObject;
                JsonArray filtered = new JsonArray();
                foreach (JsonNode? entry in animate)
                {
                    string? shortName = entry switch
                    {
                        JsonValue value when value.TryGetValue<string>(out string? bare) => bare,
                        JsonObject gated => gated.Select(pair => pair.Key).FirstOrDefault(),
                        _ => null,
                    };

                    string? mapped = shortName is not null
                        ? (animations?[shortName] as JsonValue)?.GetValue<string>()
                        : null;
                    if (mapped?.StartsWith($"animation.{mob}.", StringComparison.Ordinal) == true)
                    {
                        filtered.Add(entry!.DeepClone());
                    }
                }

                if (filtered.Count > 0)
                {
                    scripts["animate"] = filtered;
                }
            }

            description["scripts"] = scripts;
        }

        return root!.ToJsonString(IndentJson);
    }

    // ------------------------------------------------------------------
    // deterministic catalog ids

    /// <summary>
    /// The fixed UUID v5 namespace for custom item ids. Never change it:
    /// item ids must stay stable across runs and panel rebuilds so player
    /// inventories keep resolving.
    /// </summary>
    private static readonly byte[] ItemUuidNamespace =
        [0x6E, 0x2A, 0x11, 0x4C, 0x53, 0x0A, 0x4B, 0x18, 0xA2, 0x4D, 0x31, 0x7F, 0xC9, 0x5B, 0xE8, 0x03];

    private static readonly string[] Rarities = ["COMMON", "UNCOMMON", "RARE", "EPIC", "LEGENDARY", "OOBE"];

    // The 0.33 client resolves an item's journalEntry.group against its own
    // 2019-era journal-group universe - the exact 82 group names the game's
    // own catalog carries (one journal group per vanilla species, plus the
    // item-side groups). The 18.12 field report closed the loop: the served
    // catalog's every other field was vanilla-shaped (bare names, known
    // biomes with THE_END folded to None, known behaviors), the server-side
    // data was healthy - and the client STILL showed only OG mobs in the
    // bestiary and no tap ever resolved the mob item, because the shared
    // journal group "1.20.4 mobs" is a name the client has never heard of:
    // one unknown string in journalEntry and the client drops the whole
    // /inventory/catalogv3 response (the same reject-all the unknown-biome
    // rule documents). The rule, restated: nothing on the wire that the
    // vanilla items.json does not carry - the journal group included.
    private static readonly string[] VanillaJournalGroups =
    [
        "bat", "beds", "bee", "blaze", "carpets", "cat", "chicken", "coal", "concrete",
        "cooked food", "cow", "crafted glass", "creeper", "diamond tools", "dolphin", "donkey",
        "drowned", "dyes", "elder guardian", "ender dragon", "enderman", "endermite", "equipment",
        "evoker", "fish", "food", "fox", "ghast", "golden tools", "golem", "guardian", "horse",
        "husk", "iron tools", "llama", "magma cube", "manufactured blocks", "manufactured items",
        "mechanisms", "mob drops", "mob of me", "mule", "natural blocks", "natural items", "ocelot",
        "panda", "parrot", "phantom", "pig", "pillager", "plants", "polar bear", "rabbit", "ravager",
        "sheep", "shulker", "silverfish", "skeleton", "slime", "smelted materials", "special buckets",
        "spider", "squid", "stone blocks", "stone slabs", "stone stairs", "stone tools", "stone walls",
        "stray", "turtle", "vex", "villager", "vindicator", "wandering trader", "witch", "wither",
        "wither skeleton", "wolf", "wooden tools", "wool", "zombie", "zombie villager",
    ];

    // Where the 1.20.4 mobs file in the bestiary: the closest vanilla group
    // per mob (the camel is a camelid, the allay is a friendly vex, the
    // copper golem a golem - and the pig family stays together), so every
    // new mob lands in a journal section the 2019 client already knows how
    // to render. An operator's definition that already names a vanilla group
    // passes through unchanged; an unmapped id falls back to the panda - a
    // rare-animal section a stray content mob renders acceptably under -
    // with the miss logged for the operator to refine in content-update.json.
    private static readonly Dictionary<string, string> VanillaJournalGroupByMob = new()
    {
        ["enderman"] = "enderman",
        ["endermite"] = "endermite",
        ["shulker"] = "shulker",
        ["ender_crystal"] = "ender dragon",
        ["copper_golem"] = "golem",
        ["happy_ghast"] = "ghast",
        ["bogged"] = "skeleton",
        ["breeze"] = "blaze",
        ["strider"] = "magma cube",
        ["piglin"] = "pig",
        ["piglin_brute"] = "pig",
        ["hoglin"] = "pig",
        ["zoglin"] = "pig",
        ["axolotl"] = "fish",
        ["tadpole"] = "fish",
        ["frog"] = "turtle",
        ["armadillo"] = "turtle",
        ["camel"] = "llama",
        ["allay"] = "vex",
        ["goat"] = "sheep",
        ["sniffer"] = "panda",
        ["creaking"] = "zombie",
        // the vanilla collection mobs ride their own exact groups
        ["cow"] = "cow",
        ["pig"] = "pig",
        ["chicken"] = "chicken",
        ["sheep"] = "sheep",
    };

    /// <summary>
    /// The journal group the wire record carries: the definition's own group
    /// when it is a name the vanilla catalog already declares, the per-mob
    /// mapping otherwise (whatever the stored operator definition says -
    /// like the tappable egg pinning, the writer normalizes, idempotently).
    /// </summary>
    private static string VanillaJournalGroup(string mob, string group)
    {
        if (VanillaJournalGroups.Contains(group, StringComparer.Ordinal))
        {
            return group;
        }

        if (VanillaJournalGroupByMob.TryGetValue(mob, out string? mapped))
        {
            return mapped;
        }

        Log.Warning("The journal group '{Group}' of mob '{Mob}' is not a vanilla group and has no mapping - the bestiary entry files under the panda section", group, mob);
        return "panda";
    }

    /// <summary>
    /// The deterministic catalog UUID for a custom item id: UUID v5-style
    /// (SHA-1 over the fixed namespace + the id string, version and variant
    /// bits set per RFC 4122), lowercase with dashes.
    /// </summary>
    public static string ItemUuid(string itemId)
    {
        byte[] hash = SHA1.HashData([.. ItemUuidNamespace, .. Encoding.UTF8.GetBytes(itemId)]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        // Guid(byte[]) interprets the first three groups as little-endian;
        // RFC 4122 names them big-endian, so swap them before formatting
        // (the C# string then matches uuid5 output from other languages)
        Array.Reverse(hash, 0, 4);
        Array.Reverse(hash, 4, 2);
        Array.Reverse(hash, 6, 2);
        return new Guid(hash.AsSpan(0, 16)).ToString();
    }

    // ------------------------------------------------------------------
    // helpers

    private static bool UsesAutoAnimations(MobDefinition mob)
        => string.Equals(mob.Animations, "auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The pre_animation lines <see cref="AnimationControllerRewriter"/>
    /// initializes its idle-cycle variables with, one entity-definition
    /// array element per line.
    /// </summary>
    private static string[] PreAnimationLines(string mob)
        => AnimationControllerRewriter.PreAnimationFor(mob)
            .Replace("\r", "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Parses a bedrock-samples geometry file into the modern 1.12 shape the
    /// pack writes. Files that already carry <c>"minecraft:geometry"</c>
    /// pass through untouched; the legacy 1.8 files - a top-level
    /// <c>geometry.&lt;id&gt;</c> key per rig, which v1.20.40.1 still ships for
    /// the enderman, the endermite and the shulker - normalize into the
    /// same modern form: the key becomes the description's identifier, the
    /// texturewidth/textureheight pair moves under description as
    /// texture_width/texture_height, and the visible bounds ride along.
    /// Every consumer downstream of the parse then speaks one format.
    /// </summary>
    private static (JsonObject Root, JsonArray Geometries) ParseGeometry(string geometryFile, string mob)
    {
        JsonObject root = JsonNode.Parse(File.ReadAllText(geometryFile)) as JsonObject
            ?? throw new InvalidOperationException($"Malformed geometry for '{mob}'");

        if (root["minecraft:geometry"] is JsonArray geometries)
        {
            return (root, geometries);
        }

        JsonArray modern = [];
        foreach (KeyValuePair<string, JsonNode?> entry in root)
        {
            if (!entry.Key.StartsWith("geometry.", StringComparison.Ordinal) || entry.Value is not JsonObject rig)
            {
                continue;
            }

            JsonObject description = new() { ["identifier"] = entry.Key };
            JsonObject geometry = new() { ["description"] = description };
            foreach (KeyValuePair<string, JsonNode?> field in rig)
            {
                switch (field.Key)
                {
                    case "texturewidth":
                        description["texture_width"] = field.Value?.DeepClone();
                        break;
                    case "textureheight":
                        description["texture_height"] = field.Value?.DeepClone();
                        break;
                    case "bones":
                        geometry["bones"] = field.Value?.DeepClone();
                        break;
                    default:
                        // the visible bounds and anything else the rig carries
                        // keep their own names under description
                        description[field.Key] = field.Value?.DeepClone();
                        break;
                }
            }

            modern.Add(geometry);
        }

        if (modern.Count == 0)
        {
            throw new InvalidOperationException($"Malformed geometry for '{mob}'");
        }

        // the normalized file the pack writes speaks 1.12.0 - the format
        // every other mob's geometry copy in the pack already carries
        JsonObject normalized = new()
        {
            ["format_version"] = "1.12.0",
            ["minecraft:geometry"] = modern,
        };
        return (normalized, modern);
    }

    private static void WriteRenamedGeometry(string geometryFile, string packDir, string mob, string? identifier, string target, string? syntheticRoot = null)
    {
        if (!File.Exists(geometryFile))
        {
            throw new InvalidOperationException($"bedrock-samples has no geometry for '{mob}' at {geometryFile}");
        }

        (JsonObject root, JsonArray geometries) = ParseGeometry(geometryFile, mob);

        foreach (JsonNode? geometry in geometries)
        {
            // the plain copy keeps the identifier the entity definition
            // references (null); the tappable copies rename to the names
            // the cloned cow entities reference
            if (identifier is not null)
            {
                geometry!["description"]!["identifier"] = identifier;
            }

            // a mob whose skeleton has no single root bone (the goat's legs
            // and body are all parentless) gains one on the tappable copies:
            // every top-level bone is re-parented under it (the rest pose is
            // unchanged - the synthetic bone sits at the origin with no
            // rotation) so the retargeted whole-model FX have a bone that
            // moves the entire model
            if (syntheticRoot is not null && geometry["bones"] is JsonArray bones)
            {
                foreach (JsonNode? bone in bones)
                {
                    if (bone!["parent"] is null)
                    {
                        bone["parent"] = syntheticRoot;
                    }
                }

                bones.Insert(0, new JsonObject
                {
                    ["name"] = syntheticRoot,
                    ["pivot"] = new JsonArray(0, 0, 0),
                });
            }
        }

        string targetPath = Path.Combine(packDir, target);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        File.WriteAllText(targetPath, root.ToJsonString(IndentJson));
    }

    // ------------------------------------------------------------------
    // tappable animation retargeting

    /// <summary>
    /// The tappable map and sequence animation file names that keep the
    /// cow-clone content (everything except the map idle, which becomes the
    /// mob's own idle). The names are the same for every tappable cloned
    /// from the cow: the short stems the map actor and the sequence entity
    /// reference.
    /// </summary>
    private static readonly string[] RetargetedMapAnimations =
        ["mapSpawn", "mapDespawn", "tapped", "awardTransition"];

    private static readonly string[] RetargetedSequenceAnimations =
        ["award", "award_loop", "award_transition", "enter", "idle",
         "tap_1", "tap_2", "tap_3", "tap_4", "tap_5", "tap_6", "tap_7"];

    /// <summary>
    /// The mob's skeleton from the samples geometry: the bone names the cow
    /// animations retarget onto, and the root bone that carries the
    /// whole-model motion. Mobs without a single root bone (several
    /// parentless bones and none named "root") get the synthetic
    /// <see cref="SyntheticRootBone"/> instead, which the tappable geometry
    /// copies carry.
    /// </summary>
    private sealed record MobSkeleton(IReadOnlySet<string> Bones, string RootBone);

    /// <summary>
    /// The synthetic root bone the tappable geometry copies gain when the
    /// mob's own skeleton has no single root: never collides with a real
    /// bone name (the mob that names a bone "tappable_root" has not been
    /// shipped yet).
    /// </summary>
    private const string SyntheticRootBone = "tappable_root";

    // ------------------------------------------------------------------
    // where a reuse mob's assets live

    /// <summary>
    /// The samples files a mob actually renders with. Most mobs own every
    /// file they use (the sniffer, the camel); reuse mobs ship only an
    /// entity definition and a texture and render with a sibling's rig -
    /// the zoglin is the hoglin's geometry and animations with the zoglin
    /// texture, the piglin brute is the piglin's rig with its own texture
    /// and render controller. The entity definition is the source of
    /// truth: its geometry, textures and render controller names say which
    /// samples files to copy, and to which pack paths. The animation
    /// controllers are null for a mob that ships no controllers file at
    /// all (the strider - its entity definition plays its animations
    /// through <c>scripts.animate</c> instead, so the pack carries no
    /// animation_controllers entry for it).
    /// </summary>
    public sealed record EntityAssets(
        string GeometryFile,
        string AnimationsRelative,
        string? MergedAnimations,
        string? ControllersRelative,
        string? ControllersSourceRelative,
        string? MergedControllers,
        string RenderControllersRelative,
        string TextureFile,
        string TextureReference);

    public static EntityAssets ResolveEntityAssets(string samplesDir, string mob)
    {
        string entityPath = Path.Combine(samplesDir, "entity", $"{mob}.entity.json");
        if (!File.Exists(entityPath))
        {
            throw new InvalidOperationException($"bedrock-samples has no entity definition for '{mob}' at entity/{mob}.entity.json");
        }

        JsonObject description = JsonNode.Parse(StripJsonComments(File.ReadAllText(entityPath)))?["minecraft:client_entity"]?["description"]?.AsObject()
            ?? throw new InvalidOperationException($"Malformed entity definition for '{mob}'");

        // geometry: the value names the sibling (geometry.hoglin -> the
        // hoglin's files); own-file mobs reference geometry.<mob> and
        // resolve to themselves. Versioned references (the enderman's
        // geometry.enderman.v1.8, the shulker's geometry.shulker.v1.8)
        // resolve to the PLAIN file: the version suffix rides the
        // identifier, never the .geo.json file name. A family mob's
        // reference resolves by the file's own identifier (the bogged
        // names geometry.skeleton.bogged, and bogged.geo.json - not any
        // skeleton.bogged.geo.json - DECLARES that id)
        string geometryShort = mob;
        if (description["geometry"] is JsonObject geometries)
        {
            // the "default" key decides (a multi-part mob - the breeze's
            // wind parts, the armadillo's baby - names its MAIN rig there);
            // without a default the first resolvable reference wins
            if (geometries["default"]?.GetValue<string>() is { } named
                && TryGeometryShort(samplesDir, named, out string? byName))
            {
                geometryShort = byName;
            }
            else
            {
                foreach (KeyValuePair<string, JsonNode?> geometry in geometries)
                {
                    if (geometry.Value?.GetValue<string>() is { } fallback
                        && TryGeometryShort(samplesDir, fallback, out string? candidate))
                    {
                        geometryShort = candidate;
                        break;
                    }
                }
            }
        }

        string geometryFile = Path.Combine(samplesDir, "models", "entity", $"{geometryShort}.geo.json");
        if (!File.Exists(geometryFile))
        {
            throw new InvalidOperationException($"bedrock-samples has no geometry for '{mob}' at models/entity/{geometryShort}.geo.json");
        }

        // animations: the sibling's file, copied to the path the entity
        // definition references (the zoglin's definition names
        // animation.hoglin.*, so the pack must carry hoglin.animation.json).
        // A family mob ships no animation file under its own name at all
        // (the bogged reuses the skeleton family's - its references span
        // the shared humanoid, zombie and skeleton files), so the entries
        // the definition references MERGE into one document under the
        // mob's own path instead of duplicating the shared family files
        string animationsRelative = $"animations/{geometryShort}.animation.json";
        string? mergedAnimations = null;
        if (!File.Exists(Path.Combine(samplesDir, animationsRelative)))
        {
            mergedAnimations = MergeFamilyEntries(samplesDir, "animations", "animations", ReferencedAnimationNames(description));
            if (mergedAnimations is null)
            {
                throw new InvalidOperationException($"bedrock-samples has no {animationsRelative} for '{mob}'");
            }

            animationsRelative = $"animations/{mob}.animation.json";
        }

        // animation controllers: the sibling's file, written at the mob's
        // OWN path (never colliding with the sibling's own rewritten copy).
        // A mob that ships none (the strider - its entity definition has no
        // animation_controllers list either, its animations play through
        // scripts.animate) leaves both null and the pack simply carries no
        // controllers entry for it. A family mob (the bogged again - no
        // controllers file under its own name) contributes the MERGED
        // controllers from the shared family files at its own path
        string controllersSourceRelative = $"animation_controllers/{geometryShort}.animation_controllers.json";
        string? controllersRelative = File.Exists(Path.Combine(samplesDir, controllersSourceRelative))
            ? $"animation_controllers/{mob}.animation_controllers.json"
            : null;
        string? mergedControllers = null;
        if (controllersRelative is null)
        {
            mergedControllers = MergeFamilyEntries(samplesDir, "animation_controllers", "animation_controllers", ReferencedControllerNames(description));
            if (mergedControllers is not null)
            {
                controllersRelative = $"animation_controllers/{mob}.animation_controllers.json";
            }
        }

        // render controllers: the name the definition gives (reuse mobs
        // have their own - same rig, different texture). Versioned generic
        // names (the modern sniffer's controller.render.sniffer.v2) resolve
        // to the versioned file: sniffer.v2.render_controllers.json. A
        // multi-controller mob (the copper golem's flower and eyes
        // companions, the bogged's clothes overlay) settles on its MAIN
        // controller - the one named after the mob renders the default
        // rig's own body - and a reference whose file the samples ship
        // without (the golem's three controllers all live inside the one
        // copper_golem file) falls through to the next resolvable one
        string renderShort = mob;
        if (description["render_controllers"] is JsonArray renderControllers && renderControllers.Count > 0)
        {
            renderShort = RenderControllerFileName(renderControllers[0]!.GetValue<string>());
            foreach (JsonNode? reference in renderControllers)
            {
                if (reference is JsonValue value
                    && value.TryGetValue<string>(out string? controller)
                    && File.Exists(Path.Combine(samplesDir, "render_controllers", $"{RenderControllerFileName(controller)}.render_controllers.json")))
                {
                    renderShort = RenderControllerFileName(controller);
                    if (renderShort == mob)
                    {
                        break;
                    }
                }
            }
        }

        string renderControllersRelative = $"render_controllers/{renderShort}.render_controllers.json";
        if (!File.Exists(Path.Combine(samplesDir, renderControllersRelative)))
        {
            throw new InvalidOperationException($"bedrock-samples has no {renderControllersRelative} for '{mob}'");
        }

        // texture: the path the definition references (reuse mobs point
        // into the sibling's directory - the piglin brute's texture is
        // textures/entity/piglin/piglin_brute). A variant mob has no
        // "default" key at all - its skins sit behind a render controller
        // array - so the fixed skin the variant rewrite pins (the array's
        // first entry: the temperate frog, the lucy axolotl) decides which
        // one texture the pack carries
        string textureReference = $"textures/entity/{mob}/{mob}";
        if (description["textures"] is JsonObject textures)
        {
            string? skinKey = textures.ContainsKey("default") ? "default"
                : FirstRenderControllerSkin(Path.Combine(samplesDir, renderControllersRelative));
            if (skinKey is null)
            {
                // no default key and the render controller pins none: the
                // first declared texture (JSON order) is the stable fallback
                skinKey = textures.Select(pair => pair.Key).FirstOrDefault();
            }

            if (textures[skinKey]?.GetValue<string>() is { } referenced)
            {
                textureReference = referenced;
            }
        }

        string textureFile = Path.Combine(samplesDir, textureReference + ".png");
        if (!File.Exists(textureFile))
        {
            // some samples textures ship as TGA (the enderman) - the pack
            // copy converts to PNG, so the resolver accepts either
            string tga = Path.Combine(samplesDir, textureReference + ".tga");
            if (File.Exists(tga))
            {
                textureFile = tga;
            }
            else
            {
                throw new InvalidOperationException($"bedrock-samples has no texture for '{mob}' at {textureReference}.png");
            }
        }

        return new EntityAssets(
            geometryFile,
            animationsRelative,
            mergedAnimations,
            controllersRelative,
            controllersRelative is null || mergedControllers is not null ? null : controllersSourceRelative,
            mergedControllers,
            renderControllersRelative,
            textureFile,
            textureReference);
    }

    /// <summary>
    /// Pins a variant-selecting render controller to the single texture the
    /// pack carries: every dynamically indexed texture expression -
    /// <c>Array.skins[query.variant]</c> on the frog and the axolotl, the
    /// strider's <c>query.is_shaking ? ... : ...</c> conditional - becomes
    /// <c>Texture.default</c>, matching the entity definition the same
    /// injection rewrites to the fixed skin, and the texture arrays the
    /// pinned expressions drained become dead weight and drop away.
    /// Render controllers that select statically (every wave-one mob's)
    /// come back unchanged - the same string instance - so the callers
    /// keep the plain file copy for them.
    /// </summary>
    public static string FixVariantRenderControllerSkins(string renderControllersJson)
    {
        JsonNode? root = JsonNode.Parse(StripJsonComments(renderControllersJson));
        if (root?["render_controllers"] is not JsonObject controllers)
        {
            return renderControllersJson;
        }

        bool pinnedAny = false;
        foreach (KeyValuePair<string, JsonNode?> pair in controllers)
        {
            if (pair.Value is not JsonObject machine || machine["textures"] is not JsonArray textureExpressions)
            {
                continue;
            }

            bool pinned = false;
            for (int i = 0; i < textureExpressions.Count; i++)
            {
                if (textureExpressions[i] is JsonValue value
                    && value.TryGetValue<string>(out string? expression)
                    && expression.Contains("Array.", StringComparison.Ordinal)
                    && expression.Contains("query.", StringComparison.Ordinal))
                {
                    textureExpressions[i] = "Texture.default";
                    pinned = true;
                }
            }

            if (!pinned)
            {
                continue;
            }

            pinnedAny = true;

            // no expression indexes the texture arrays anymore - the
            // entries reference Texture keys the pinned entity definition
            // no longer carries
            if (machine["arrays"] is JsonObject arrays)
            {
                arrays.Remove("textures");
                if (arrays.Count == 0)
                {
                    machine.Remove("arrays");
                }
            }
        }

        return pinnedAny ? root!.ToJsonString(IndentJson) : renderControllersJson;
    }

    /// <summary>
    /// The texture key a variant render controller pins its fixed skin to:
    /// every dynamic texture expression selects from a declared texture
    /// array, whose first entry is the mob's base skin - the temperate
    /// frog, the lucy axolotl, the strider's unsaddled base. Null when the
    /// render controller selects its texture statically (every wave-one
    /// mob) or the file is malformed.
    /// </summary>
    private static string? FirstRenderControllerSkin(string renderControllersFile)
    {
        if (!File.Exists(renderControllersFile))
        {
            return null;
        }

        JsonNode? root = JsonNode.Parse(File.ReadAllText(renderControllersFile));
        if (root?["render_controllers"] is not JsonObject controllers)
        {
            return null;
        }

        foreach (KeyValuePair<string, JsonNode?> pair in controllers)
        {
            if (pair.Value?["arrays"]?["textures"] is not JsonObject textureArrays)
            {
                continue;
            }

            if (pair.Value["textures"] is not JsonArray textureExpressions)
            {
                continue;
            }

            foreach (JsonNode? expression in textureExpressions)
            {
                if (expression is JsonValue value
                    && value.TryGetValue<string>(out string? molang)
                    && molang.Contains("Array.", StringComparison.Ordinal)
                    && molang.Contains("query.", StringComparison.Ordinal)
                    && SkinArrayReference(molang) is { } arrayName
                    && textureArrays[arrayName]?[0] is JsonValue first
                    && first.TryGetValue<string>(out string? texture)
                    && texture.StartsWith("Texture.", StringComparison.Ordinal))
                {
                    return texture["Texture.".Length..];
                }
            }
        }

        return null;
    }

    /// <summary>The <c>Array.&lt;name&gt;</c> a texture expression indexes first.</summary>
    private static string? SkinArrayReference(string molang)
    {
        Match match = Regex.Match(molang, @"Array\.([A-Za-z0-9_]+)");
        return match.Success ? "Array." + match.Groups[1].Value : null;
    }

    private static string ShortIdentifier(string identifier)
        => identifier[(identifier.LastIndexOf('.') + 1)..];

    /// <summary>
    /// The samples texture as PNG bytes: PNG sources pass through verbatim,
    /// the TGA ones (the enderman) decode with the built-in TGA reader and
    /// re-encode - the pack carries PNG names for every entity texture
    /// whatever the samples file is. (SkiaSharp's codec set has no TGA
    /// decoder, hence the hand-rolled one below: the samples' TGAs are the
    /// plain true-color types, uncompressed (2) and RLE (10), at 24 or 32
    /// bits per pixel.)
    /// </summary>
    public static byte[] TextureAsPngBytes(string sourcePath)
    {
        if (sourcePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return File.ReadAllBytes(sourcePath);
        }

        SKImage image = DecodeTgaImage(File.ReadAllBytes(sourcePath))
            ?? throw new InvalidOperationException($"Could not decode the samples texture '{sourcePath}'");
        using (image)
        using (var encoded = image.Encode(SKEncodedImageFormat.Png, 100))
        using (MemoryStream output = new())
        {
            encoded.SaveTo(output);
            return output.ToArray();
        }
    }

    /// <summary>The minimal TGA reader the samples' entity textures need: true-color uncompressed (2) and RLE (10), 24 and 32 bits per pixel, either vertical origin.</summary>
    internal static SKImage? DecodeTgaImage(byte[] data)
    {
        if (data.Length < 18)
        {
            return null;
        }

        int idLength = data[0];
        int imageType = data[2];
        int width = data[12] | (data[13] << 8);
        int height = data[14] | (data[15] << 8);
        int depthBits = data[16];
        bool topOrigin = (data[17] & 0x20) != 0;
        if (imageType is not (2 or 10) || depthBits is not (24 or 32) || width <= 0 || height <= 0)
        {
            return null;
        }

        int bytesPerPixel = depthBits / 8;
        int pixelCount = width * height;
        byte[] bgra = new byte[pixelCount * 4];

        int read = 18 + idLength;
        int pixel = 0;
        byte[] ReadPixels(int count)
        {
            byte[] chunk = new byte[count * bytesPerPixel];
            Buffer.BlockCopy(data, read, chunk, 0, chunk.Length);
            read += chunk.Length;
            return chunk;
        }

        while (pixel < pixelCount)
        {
            byte[] source;
            if (imageType == 10)
            {
                byte packet = data[read++];
                int count = (packet & 0x7F) + 1;
                if ((packet & 0x80) != 0)
                {
                    // an RLE run: one pixel repeated count times
                    byte[] one = ReadPixels(1);
                    source = new byte[count * bytesPerPixel];
                    for (int i = 0; i < count; i++)
                    {
                        Buffer.BlockCopy(one, 0, source, i * bytesPerPixel, bytesPerPixel);
                    }
                }
                else
                {
                    // a raw packet: count literal pixels
                    source = ReadPixels(count);
                }
            }
            else
            {
                source = ReadPixels(pixelCount - pixel);
            }

            int chunkPixels = source.Length / bytesPerPixel;
            for (int i = 0; i < chunkPixels; i++)
            {
                if (pixel >= pixelCount)
                {
                    break;
                }

                // the TGA stores BGR(A); BGRA8888 keeps the same channel
                // order, only the 24-bit pixels gain the opaque alpha
                bgra[pixel * 4] = source[i * bytesPerPixel];
                bgra[pixel * 4 + 1] = source[i * bytesPerPixel + 1];
                bgra[pixel * 4 + 2] = source[i * bytesPerPixel + 2];
                bgra[pixel * 4 + 3] = bytesPerPixel == 4 ? source[i * bytesPerPixel + 3] : (byte)0xFF;
                pixel++;
            }
        }

        // a bottom-origin TGA stores its rows upside down - flip once
        if (!topOrigin)
        {
            int rowBytes = width * 4;
            byte[] flipped = new byte[bgra.Length];
            for (int y = 0; y < height; y++)
            {
                Buffer.BlockCopy(bgra, (height - 1 - y) * rowBytes, flipped, y * rowBytes, rowBytes);
            }

            bgra = flipped;
        }

        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        return SKImage.FromPixelCopy(info, bgra);
    }

    /// <summary>
    /// The render controller FILE name a definition's reference resolves
    /// to: the "controller.render." prefix (or its bare "controller.")
    /// stripped, the version suffix KEPT - the modern definitions
    /// reference controller.render.sniffer.v2 and the samples file is
    /// sniffer.v2.render_controllers.json.
    /// </summary>
    private static string RenderControllerFileName(string reference)
    {
        if (reference.StartsWith("controller.render.", StringComparison.Ordinal))
        {
            return reference["controller.render.".Length..];
        }

        if (reference.StartsWith("controller.", StringComparison.Ordinal))
        {
            return reference["controller.".Length..];
        }

        return reference;
    }

    /// <summary>
    /// The geometry file name an entity definition's geometry reference
    /// resolves to: the identifier minus the "geometry." prefix and minus
    /// a trailing version suffix - <c>geometry.enderman.v1.8</c> resolves
    /// to <c>enderman.geo.json</c> (the version rides the identifier, the
    /// samples file is plain). The "geometry." prefix is optional for the
    /// namespace-less references the community packs write.
    /// </summary>
    private static string GeometryFileName(string named)
    {
        string name = named.StartsWith("geometry.", StringComparison.Ordinal) ? named["geometry.".Length..] : named;
        return System.Text.RegularExpressions.Regex.Replace(name, @"\.v[\d.]+$", "");
    }

    /// <summary>
    /// True when a geometry reference resolves to a samples file: the
    /// filename-based lookup first, then the declared-identifier scan - a
    /// family mob's file declares its id under the family's namespace (the
    /// bogged's bogged.geo.json declares geometry.skeleton.bogged, and no
    /// skeleton.bogged.geo.json exists), so the reference resolves by the id
    /// the file itself DECLARES. The out parameter carries the resolved
    /// file's short name.
    /// </summary>
    private static bool TryGeometryShort(string samplesDir, string named, out string? shortName)
    {
        string candidate = GeometryFileName(named);
        if (File.Exists(Path.Combine(samplesDir, "models", "entity", $"{candidate}.geo.json")))
        {
            shortName = candidate;
            return true;
        }

        shortName = GeometryShortByDeclaredIdentifier(samplesDir, named);
        return shortName is not null;
    }

    /// <summary>
    /// Scans the samples' candidate geometry files for one declaring the
    /// given geometry identifier and returns its file's short name: the
    /// bogged's reference names geometry.skeleton.bogged, and bogged.geo.json
    /// declares exactly that id - the file resolves by WHAT it declares, not
    /// by its name. The scan order is deterministic (ordinal by file name),
    /// and it only runs after the filename-based lookup misses.
    /// </summary>
    private static string? GeometryShortByDeclaredIdentifier(string samplesDir, string named)
    {
        string wanted = named.StartsWith("geometry.", StringComparison.Ordinal) ? named : $"geometry.{named}";
        string modelsDir = Path.Combine(samplesDir, "models", "entity");
        if (!Directory.Exists(modelsDir))
        {
            return null;
        }

        foreach (string file in Directory.EnumerateFiles(modelsDir, "*.geo.json")
                     .OrderBy(file => file, StringComparer.Ordinal))
        {
            if (JsonNode.Parse(StripJsonComments(File.ReadAllText(file)))?["minecraft:geometry"] is JsonArray geometries
                && geometries.Any(geometry => geometry?["description"]?["identifier"]?.GetValue<string>() == wanted))
            {
                return Path.GetFileName(file)[..^".geo.json".Length];
            }
        }

        return null;
    }

    /// <summary>
    /// The animation names the entity definition references: every
    /// <c>animations</c> value in the <c>animation.*</c> namespace (the
    /// modern definitions mix controller references into the same map -
    /// those belong to <see cref="ReferencedControllerNames"/>).
    /// </summary>
    private static IEnumerable<string> ReferencedAnimationNames(JsonObject description)
    {
        if (description["animations"] is not JsonObject animations)
        {
            yield break;
        }

        foreach (KeyValuePair<string, JsonNode?> animation in animations)
        {
            if (animation.Value?.GetValue<string>() is { } named
                && named.StartsWith("animation.", StringComparison.Ordinal))
            {
                yield return named;
            }
        }
    }

    /// <summary>
    /// The animation controller names the entity definition references: the
    /// <c>animation_controllers</c> list's values plus any <c>controller.*</c>
    /// entries the <c>animations</c> map carries (the copper golem wires its
    /// walk and idle machines through both).
    /// </summary>
    private static IEnumerable<string> ReferencedControllerNames(JsonObject description)
    {
        if (description["animations"] is JsonObject animations)
        {
            foreach (KeyValuePair<string, JsonNode?> animation in animations)
            {
                if (animation.Value?.GetValue<string>() is { } named
                    && named.StartsWith("controller.", StringComparison.Ordinal))
                {
                    yield return named;
                }
            }
        }

        if (description["animation_controllers"] is JsonArray list)
        {
            foreach (JsonNode? entry in list)
            {
                if (entry is not JsonObject pair)
                {
                    continue;
                }

                foreach (KeyValuePair<string, JsonNode?> controller in pair)
                {
                    if (controller.Value?.GetValue<string>() is { } named
                        && named.StartsWith("controller.", StringComparison.Ordinal))
                    {
                        yield return named;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The merged document for a family mob that ships no animation (or
    /// controller) file under its own name: every referenced entry,
    /// gathered from whichever samples files declare it (the bogged's
    /// references span the shared humanoid, zombie and skeleton files) into
    /// ONE document the pack carries under the mob's own path - each
    /// referenced name exactly once, the unreferenced family entries and the
    /// shared files themselves left out. Null when no referenced name
    /// resolves to any samples file (the controller-less strider).
    /// </summary>
    private static string? MergeFamilyEntries(string samplesDir, string folder, string rootKey, IEnumerable<string> referenced)
    {
        HashSet<string> wanted = [.. referenced];
        if (wanted.Count == 0)
        {
            return null;
        }

        string dir = Path.Combine(samplesDir, folder);
        if (!Directory.Exists(dir))
        {
            return null;
        }

        JsonObject merged = [];
        foreach (string file in Directory.EnumerateFiles(dir, "*.json").OrderBy(file => file, StringComparer.Ordinal))
        {
            if (wanted.Count == 0)
            {
                break;
            }

            if (JsonNode.Parse(StripJsonComments(File.ReadAllText(file)))?[rootKey] is not JsonObject entries)
            {
                continue;
            }

            foreach (string name in wanted.ToArray())
            {
                if (entries.TryGetPropertyValue(name, out JsonNode? entry) && entry is not null)
                {
                    merged[name] = entry.DeepClone();
                    wanted.Remove(name);
                }
            }
        }

        return merged.Count == 0
            ? null
            : new JsonObject { ["format_version"] = "1.8.0", [rootKey] = merged }.ToJsonString(IndentJson);
    }

    private static string? ReadTextIfExists(string path)
        => File.Exists(path) ? File.ReadAllText(path) : null;

    private static MobSkeleton LoadMobSkeleton(string geometryFile, string mob)
    {
        if (!File.Exists(geometryFile))
        {
            throw new InvalidOperationException($"bedrock-samples has no geometry for '{mob}' at {geometryFile}");
        }

        // the legacy 1.8 rigs (the end trio) arrive normalized through the
        // same ParseGeometry the writer uses - the skeleton reads the bones
        // of every rig either way
        JsonArray geometries = ParseGeometry(geometryFile, mob).Geometries;

        HashSet<string> bones = new(StringComparer.Ordinal);
        List<string> parentless = [];
        foreach (JsonNode? geometry in geometries)
        {
            if (geometry!["bones"] is not JsonArray geometryBones)
            {
                continue;
            }

            foreach (JsonNode? bone in geometryBones)
            {
                string name = bone!["name"]!.GetValue<string>();
                bones.Add(name);
                if (bone["parent"] is null)
                {
                    parentless.Add(name);
                }
            }
        }

        string rootBone = parentless.Count == 1 ? parentless[0]
            : parentless.FirstOrDefault(name => name == "root") ?? SyntheticRootBone;
        return new MobSkeleton(bones, rootBone);
    }

    /// <summary>
    /// Rewrites the cloned tappable animations (every map FX file except
    /// the idle, and every sequence file) onto the mob's own skeleton: the
    /// cow's whole-model bones (root and body - the tappable cow hangs
    /// every limb under body, so its curves move the entire cow) collapse
    /// onto the mob's root bone, the cow's head maps onto the mob's head
    /// bone, the world container is dropped (its keyframes are identity),
    /// and bones the mob does not have are dropped - the client skips
    /// unknown bones exactly like it did before, only now no cow curve can
    /// land on a half-model bone and tear the mob apart (the camel's torso
    /// flying off while its legs stayed, the sniffer's neck swinging around
    /// its standing legs).
    /// </summary>
    private static void RetargetTappableAnimations(string packDir, string mob, MobSkeleton skeleton)
    {
        foreach (string relative in RetargetedMapAnimations
                     .Select(name => $"tappables/{mob}/map/{mob}_tappable_{name}.anim.json")
                     .Concat(RetargetedSequenceAnimations
                         .Select(name => $"tappables/{mob}/sequence/{mob}_tap_seq_{name}.anim.json")))
        {
            string path = Path.Combine(packDir, relative.Replace('/', Path.DirectorySeparatorChar));
            JsonNode? root = JsonNode.Parse(StripJsonComments(File.ReadAllText(path)))
                ?? throw new InvalidOperationException($"Malformed tappable animation '{relative}'");
            if (root["animations"] is not JsonObject animations)
            {
                throw new InvalidOperationException($"Malformed tappable animation '{relative}'");
            }

            foreach (KeyValuePair<string, JsonNode?> animation in animations)
            {
                if (animation.Value?["bones"] is JsonObject bones)
                {
                    animation.Value["bones"] = RetargetBones(bones, skeleton);
                }
            }

            File.WriteAllText(path, root.ToJsonString(IndentJson));
        }
    }

    private static JsonObject RetargetBones(JsonObject bones, MobSkeleton skeleton)
    {
        JsonObject retargeted = new();
        JsonObject? wholeModelBody = null;
        JsonObject? wholeModelRoot = null;
        foreach (KeyValuePair<string, JsonNode?> bone in bones)
        {
            switch (bone.Key)
            {
                case "world":
                    // the identity container of the tappable geometries -
                    // every world keyframe in the cow animations is a zero
                    continue;
                case "root" or "body":
                    // whole-model motion: body is the primary mover (it
                    // carries the position curves), root only fills the
                    // channels body does not have
                    if (bone.Key == "body")
                    {
                        wholeModelBody = bone.Value!.DeepClone() as JsonObject;
                    }
                    else
                    {
                        wholeModelRoot = bone.Value!.DeepClone() as JsonObject;
                    }

                    continue;
                case "head":
                    if (skeleton.Bones.Contains("head"))
                    {
                        retargeted["head"] = bone.Value!.DeepClone();
                    }

                    continue;
                default:
                    // legs and anything else: kept verbatim when the mob
                    // happens to have a bone by that name (a mob that does
                    // not simply skips them, as the client always has)
                    if (skeleton.Bones.Contains(bone.Key))
                    {
                        retargeted[bone.Key] = bone.Value!.DeepClone();
                    }

                    continue;
            }
        }

        if (wholeModelBody is not null || wholeModelRoot is not null)
        {
            JsonObject wholeModel = new();
            foreach (KeyValuePair<string, JsonNode?> channel in wholeModelBody ?? [])
            {
                wholeModel[channel.Key] = channel.Value!.DeepClone();
            }

            foreach (KeyValuePair<string, JsonNode?> channel in wholeModelRoot ?? [])
            {
                if (!wholeModel.ContainsKey(channel.Key))
                {
                    wholeModel[channel.Key] = channel.Value!.DeepClone();
                }
            }

            retargeted[skeleton.RootBone] = wholeModel;
        }

        return retargeted;
    }

    /// <summary>
    /// Replaces the cloned cow map idle with the mob's own idle animation
    /// from the samples, renamed to the animation name the map actor's
    /// entity definition references (the clone's renamed
    /// animation.&lt;id&gt;.tappable.mapIdle) and forced to loop - the map
    /// controller plays it forever. The selection walks, in order: the
    /// animation the mob's own entity definition maps the "idle" short
    /// name to (or its "fly" mapping first, for a mob with
    /// <see cref="MobDefinition.Fly"/> set - the flight animation is the
    /// pose a hovering tappable wants), the first animation whose short
    /// name (the fragment after the last dot - every id carries the mob
    /// name in its namespace, and the sniffer's own name contains
    /// "sniff") contains "idle", the first containing "sniff" (the
    /// sniffer's signature idle - its samples entity has no "idle"
    /// mapping), then the file's first animation; a mob with no usable
    /// animation at all gets a static no-bone idle, so the tappable just
    /// stands still. A flying mob additionally hovers: the root bone
    /// lifts the whole model to the fly height and bobs it through the
    /// loop, so the map actor hangs in the air instead of standing on
    /// the ground.
    /// </summary>
    private static void WriteMobMapIdle(MobDefinition mob, string samplesDir, string? animationsJson, string packDir, string rootBone, bool preferWalk)
    {
        JsonNode? idle = SelectMobIdle(mob, samplesDir, animationsJson, preferWalk)?.DeepClone() ?? new JsonObject();
        idle["loop"] = true;

        // the old client loops against animation_length, and the samples'
        // locomotion animations often ship without one - without it the
        // walk-in-place idle freezes after its first pass. The last
        // keyframe time across the bones decides the cycle's end
        if (idle["animation_length"] is not JsonValue)
        {
            float lastKey = 0f;
            if (idle["bones"] is JsonObject bones)
            {
                foreach (KeyValuePair<string, JsonNode?> bone in bones)
                {
                    if (bone.Value is not JsonObject channels)
                    {
                        continue;
                    }

                    foreach (KeyValuePair<string, JsonNode?> channel in channels)
                    {
                        if (channel.Value is not JsonObject keyframes)
                        {
                            continue;
                        }

                        foreach (KeyValuePair<string, JsonNode?> keyframe in keyframes)
                        {
                            if (float.TryParse(keyframe.Key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float time))
                            {
                                lastKey = MathF.Max(lastKey, time);
                            }
                        }
                    }
                }
            }

            idle["animation_length"] = lastKey > 0f ? lastKey : 2f;
        }

        if (mob.Fly is float height)
        {
            HoverMapIdle(idle, rootBone, height);
        }

        string target = Path.Combine(packDir, "tappables", mob.Id, "map", $"{mob.Id}_tappable_mapIdle.anim.json");
        File.WriteAllText(target, new JsonObject
        {
            ["format_version"] = "1.8.0",
            ["animations"] = new JsonObject { [$"animation.{mob.Id}.tappable.mapIdle"] = idle },
        }.ToJsonString(IndentJson));
    }

    /// <summary>
    /// The whole-model hover of a flying mob's map idle: the root bone's
    /// position channel becomes a full sine bob around the fly height
    /// (an existing channel on the root is replaced - the bob subsumes
    /// whatever whole-model drift the animation itself carried), and the
    /// animation stretches to at least two seconds so the bob completes a
    /// full cycle. Every other bone and channel is untouched - the flight
    /// pose (flapping arms, pitched body) keeps playing under the hover.
    /// Bedrock animation position channels are in PIXELS (1/16 of a block
    /// - the humanoid base pose lifts the root by 24, the cow's map idle
    /// sways its body by -16.9), so the block height and amplitude are
    /// scaled x16 on the way in: 2 blocks = 32 pixels, a real hover and
    /// not the 2-pixel whisper the raw block numbers produced.
    /// </summary>
    private static void HoverMapIdle(JsonNode idle, string rootBone, float height)
    {
        // the bob amplitude in blocks: a third of a block up and down -
        // visible at the map's camera distance, not seasick
        const float amplitudeBlocks = 0.35f;
        const float PixelsPerBlock = 16f;

        float length = (float?)idle["animation_length"] ?? 2f;
        length = MathF.Max(length, 2f);
        idle["animation_length"] = length;

        JsonObject bones = (idle["bones"] as JsonObject) ?? new JsonObject();
        idle["bones"] = bones;
        JsonObject root = (bones[rootBone] as JsonObject) ?? new JsonObject();
        bones[rootBone] = root;

        // nine samples of a full sine cycle - linear interpolation between
        // them is smooth enough at this spacing (45 degrees per step)
        JsonObject position = new();
        for (int step = 0; step <= 8; step++)
        {
            float t = step / 8f;
            float y = (height + amplitudeBlocks * MathF.Sin(2f * MathF.PI * t)) * PixelsPerBlock;
            position[NumberKey(t * length)] = new JsonArray(0, y, 0);
        }

        root["position"] = position;
    }

    private static string NumberKey(float value)
        => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses a samples animation document tolerating duplicate keys: Mojang's
    /// own strider.animation.json (v1.20.40.1) declares the bristle3 bone
    /// twice inside one animation - JsonNode.Parse keeps both lazily and
    /// the first enumeration of the object throws. The document view
    /// enumerates the pairs without materializing anything, and the
    /// rebuild keeps the LAST duplicate at every level - the value the
    /// old client renders anyway. Comments strip first: the modern
    /// samples ship them, and the family merge can pile them in too.
    /// </summary>
    private static JsonNode? ParseAnimationsLeniently(string animationsJson)
    {
        using JsonDocument document = JsonDocument.Parse(StripJsonComments(animationsJson));
        return CleanNode(document.RootElement);
    }

    /// <summary>The array arm of the clean rebuild - JsonArray has no
    /// IEnumerable constructor, so the nodes join one by one.</summary>
    private static JsonArray BuildArray(IEnumerable<JsonNode?> nodes)
    {
        JsonArray array = [];
        foreach (JsonNode? node in nodes)
        {
            array.Add(node);
        }

        return array;
    }

    /// <summary>The duplicate-free rebuild of a document element.</summary>
    private static JsonNode? CleanNode(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new JsonObject(element.EnumerateObject()
            .GroupBy(property => property.Name)
            .Select(group => group.Last())
            .Select(property => new KeyValuePair<string, JsonNode?>(property.Name, CleanNode(property.Value)))),
        JsonValueKind.Array => BuildArray(element.EnumerateArray().Select(CleanNode)),
        JsonValueKind.String => JsonValue.Create(element.GetString()),
        JsonValueKind.Number => JsonNode.Parse(element.GetRawText()),
        JsonValueKind.True => JsonValue.Create(true),
        JsonValueKind.False => JsonValue.Create(false),
        _ => null,
    };

    private static JsonNode? SelectMobIdle(MobDefinition mob, string samplesDir, string? animationsJson, bool preferWalk)
    {
        if (animationsJson is null
            || ParseAnimationsLeniently(animationsJson)?["animations"] is not JsonObject animations
            || animations.Count == 0)
        {
            return null;
        }

        // the mob's own entity definition first - the animation it plays
        // as its idle (or as its flight, when the mob hovers on the map:
        // the flight animation is exactly the pose a flying tappable
        // wants, and a mob without one falls back to the same idle walk)
        string entityPath = Path.Combine(samplesDir, "entity", $"{mob.Id}.entity.json");
        if (File.Exists(entityPath)
            && JsonNode.Parse(StripJsonComments(File.ReadAllText(entityPath)))?["minecraft:client_entity"]?["description"]?["animations"]
                is JsonObject entityAnimations)
        {
            string[] shortNames = mob.Fly is null ? ["idle"] : ["fly", "idle"];
            foreach (string candidate in shortNames)
            {
                if (entityAnimations[candidate] is JsonValue idleName
                    && idleName.TryGetValue<string>(out string? mapped)
                    && animations.TryGetPropertyValue(mapped, out JsonNode? mappedNode))
                {
                    return mappedNode;
                }
            }
        }

        // then the animation names - matched on the fragment after the last
        // dot, because every id carries the mob's name in its namespace and
        // the sniffer's own name contains "sniff"; a controller-less mob
        // that maps no idle takes its walk (the strider's file has no idle
        // at all, and a frozen look_at tilt read as the mob standing dead
        // on the map), then look_at_target (a gentle head motion), then the
        // file's first animation
        Func<string, string> shortName = id => id[(id.LastIndexOf('.') + 1)..];
        return animations.FirstOrDefault(pair => shortName(pair.Key).Contains("idle", StringComparison.OrdinalIgnoreCase)).Value
            ?? animations.FirstOrDefault(pair => shortName(pair.Key).Contains("sniff", StringComparison.OrdinalIgnoreCase)).Value
            ?? (preferWalk ? animations.FirstOrDefault(pair => shortName(pair.Key).Contains("walk", StringComparison.OrdinalIgnoreCase)).Value : null)
            ?? animations.FirstOrDefault(pair => shortName(pair.Key).Contains("look_at_target", StringComparison.OrdinalIgnoreCase)).Value
            ?? animations.First().Value;
    }

    /// <summary>
    /// Points the cloned tap sequence entity's default material at the
    /// alpha-tested entity material: the cow clone carries the opaque
    /// "entity" material, which is fine for the cow's own texture pair but
    /// paints black wherever the real mob textures are transparent (they
    /// store black RGB under transparent texels) - the black camel when
    /// tapped. The genoa pack itself uses entity_alphatest (the dressing
    /// room entity), so the old client knows the material.
    /// </summary>
    private static void AlphaTestTappableSequence(string packDir, string mob)
    {
        string path = Path.Combine(packDir, "tappables", mob, "sequence", $"{mob}_tap_seq.ent.json");
        JsonNode? root = JsonNode.Parse(StripJsonComments(File.ReadAllText(path)));
        JsonObject description = root?["minecraft:client_entity"]?["description"]?.AsObject()
            ?? throw new InvalidOperationException($"Malformed tappable sequence entity for '{mob}'");

        if (description["materials"] is not JsonObject materials)
        {
            materials = [];
            description["materials"] = materials;
        }

        materials["default"] = "entity_alphatest";
        File.WriteAllText(path, root!.ToJsonString(IndentJson));
    }

    private static string StripJsonComments(string text)
    {
        var builder = new StringBuilder();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.TrimEnd('\r');
            int comment = trimmed.IndexOf("//", StringComparison.Ordinal);
            builder.AppendLine(comment < 0 ? trimmed : trimmed[..comment]);
        }

        return builder.ToString();
    }
}
