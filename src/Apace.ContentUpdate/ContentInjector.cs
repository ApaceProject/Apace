// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
/// Per item the injector copies the samples' icon into the pack, registers
/// it in textures/item_texture.json and items_client.json (the client
/// journal item), and writes the deterministic catalog records to
/// catalog/items_content.json, which the server merges over the game's own
/// items.
/// </summary>
public static class ContentInjector
{
    private static readonly JsonSerializerOptions IndentJson = new() { WriteIndented = true };

    /// <summary>
    /// The testable core of the served-pack injection: mutates an extracted
    /// genoa pack directory in place - the definition's tappable sets, item
    /// icons and client item entries, the tappable metadata, the bumped
    /// manifest version and the regenerated indexes.
    /// </summary>
    public static void Inject(ContentDefinition definition, string packDir, string samplesDir, Action<string>? log = null)
    {
        foreach (MobDefinition mob in definition.Mobs)
        {
            log?.Invoke($"Adding the {mob.Id} tappable...");
            AddMob(mob, packDir, samplesDir);
        }

        if (definition.Items.Count > 0)
        {
            log?.Invoke($"Adding {definition.Items.Count} custom item(s)...");
            AddItems(definition.Items, packDir, samplesDir);
        }

        PatchTappableMetadata(definition.Mobs, packDir);
        BumpManifestVersion(packDir);
        RegeneratePackIndexes(packDir);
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

        // real mob geometry, four times (the plain entity, the map actor, the
        // tap sequence, the AR entity)
        foreach ((string identifier, string target) in new[]
                 {
                     ($"geometry.{id}", $"models/entity/{id}.geo.json"),
                     ($"geometry.{id}_tappable_map", $"tappables/{id}/map/{id}_tap_map.geo.json"),
                     ($"geometry.{id}_tappable_sequence", $"tappables/{id}/sequence/{id}_tap.geo.json"),
                     ($"geometry.{id}_tappable", $"models/entity/{id}_tappable.geo.json"),
                 })
        {
            WriteRenamedGeometry(samplesDir, packDir, id, identifier, target);
        }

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
                usesAuto ? PreAnimationLines(id) : null));

        // animations and render controllers verbatim from the official
        // samples; the animation controllers verbatim too, unless the
        // definition asked for the rewritten client-side pseudo-brain
        foreach (string[] relative in new string[][]
                 {
                     ["animations", $"{id}.animation.json"],
                     ["animation_controllers", $"{id}.animation_controllers.json"],
                     ["render_controllers", $"{id}.render_controllers.json"],
                 })
        {
            string source = Path.Combine(samplesDir, Path.Combine(relative));
            if (!File.Exists(source))
            {
                throw new InvalidOperationException($"bedrock-samples has no {string.Join('/', relative)} for '{id}'");
            }

            string targetPath = Path.Combine(packDir, Path.Combine(relative));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            if (usesAuto && relative[0] == "animation_controllers")
            {
                File.WriteAllText(targetPath, AnimationControllerRewriter.Rewrite(File.ReadAllText(source), id));
            }
            else
            {
                File.Copy(source, targetPath, overwrite: true);
            }
        }

        // the mob texture from the samples, used for the plain entity, the
        // tappables path and the AR entity path
        string texture = Path.Combine(samplesDir, "textures", "entity", id, $"{id}.png");
        if (!File.Exists(texture))
        {
            throw new InvalidOperationException($"bedrock-samples has no texture for '{id}' at textures/entity/{id}/{id}.png");
        }

        string baseTextureDir = Path.Combine(packDir, "textures", "entity", id);
        Directory.CreateDirectory(baseTextureDir);
        File.Copy(texture, Path.Combine(baseTextureDir, $"{id}.png"), overwrite: true);

        foreach (string target in new[] { $"tappables/{id}/{id}_tappable.png", $"textures/entity/{id}_tappable.png" })
        {
            string targetPath = Path.Combine(packDir, target);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(texture, targetPath, overwrite: true);
        }
    }

    /// <summary>
    /// Adds the definition's items to an extracted genoa pack: the icon
    /// textures copied from the samples, the atlas entries in
    /// textures/item_texture.json and the client journal entries in
    /// items_client.json. Both pack files may carry the Bedrock-typical
    /// // comments - they are stripped and re-serialized without them.
    /// </summary>
    public static void AddItems(IReadOnlyList<ItemDefinition> items, string packDir, string samplesDir)
    {
        foreach (ItemDefinition item in items)
        {
            string source = Path.Combine(samplesDir, "textures", "items", $"{item.Id}.png");
            if (!File.Exists(source))
            {
                throw new InvalidOperationException($"bedrock-samples has no item icon for '{item.Id}' at textures/items/{item.Id}.png");
            }

            string targetPath = Path.Combine(packDir, "textures", "items", $"{item.Id}.png");
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(source, targetPath, overwrite: true);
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
    /// a JSON array of items.json-format records. The item ids are
    /// deterministic (see <see cref="ItemUuid"/>) so repeated runs are
    /// stable; rewriting the whole array keeps the file exactly in sync with
    /// the definition. The server catalog merges it over the game's own
    /// items.
    /// </summary>
    public static void WriteCatalogItems(IReadOnlyList<ItemDefinition> items, string catalogDir)
    {
        foreach (ItemDefinition item in items)
        {
            if (!Rarities.Contains(item.Rarity, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Item '{item.Id}' has unknown rarity '{item.Rarity}'");
            }
        }

        var records = new JsonArray();
        foreach (ItemDefinition item in items)
        {
            records.Add(new JsonObject
            {
                ["id"] = ItemUuid(item.Id),
                ["name"] = $"minecraft:{item.Id}",
                ["aux"] = 0,
                ["stackable"] = true,
                ["type"] = "ITEM",
                ["category"] = "ITEMS",
                ["rarity"] = item.Rarity,
                ["useType"] = "NONE",
                ["alternativeUseType"] = "NONE",
                ["experience"] = new JsonObject
                {
                    ["tappable"] = 0,
                    ["encounter"] = 0,
                    ["crafting"] = 0,
                    ["journal"] = 0,
                },
            });
        }

        Directory.CreateDirectory(catalogDir);
        File.WriteAllText(Path.Combine(catalogDir, "items_content.json"), records.ToJsonString(IndentJson));
    }

    /// <summary>
    /// Appends the definition's mobs to tappables/tappable_metadata.json.
    /// The original file carries // comments; it is re-serialized without
    /// them.
    /// </summary>
    public static void PatchTappableMetadata(IReadOnlyList<MobDefinition> mobs, string packDir)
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

        File.WriteAllText(path, root.ToJsonString(IndentJson));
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
    /// </summary>
    public static string AdaptEntityDefinition(string json, string mob, string[]? preAnimation = null)
    {
        JsonNode? root = JsonNode.Parse(json);
        JsonNode description = root?["minecraft:client_entity"]?["description"]
            ?? throw new InvalidOperationException($"Malformed entity definition for '{mob}'");

        // the samples' materials do not exist on the 1.16-era engine -
        // every geometry renders fine with the default entity material
        if (description["materials"] is JsonObject materials)
        {
            foreach (KeyValuePair<string, JsonNode?> material in materials)
            {
                material.Value?.ReplaceWith("default");
            }
        }

        // sounds and particles the old engine has no definitions for
        if (description is JsonObject descriptionObject)
        {
            descriptionObject.Remove("sound_effects");
            descriptionObject.Remove("particle_effects");
        }

        // keep only Molang the 1.16 engine knows: the camel's dash-cooldown
        // lines call query.has_dash_cooldown (added in 1.20). Every mob we
        // ship only needs variable.moving for its walk animation blending,
        // unless the definition asked for the rewritten controllers' idle
        // cycles instead (preAnimation).
        if (description["scripts"] is JsonObject || preAnimation is not null)
        {
            string[] lines = preAnimation ?? ["variable.moving = query.modified_move_speed > 0.0;"];
            description["scripts"] = new JsonObject
            {
                ["pre_animation"] = new JsonArray(lines.Select(line => (JsonNode?)line).ToArray()),
            };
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

    private static void WriteRenamedGeometry(string samplesDir, string packDir, string mob, string identifier, string target)
    {
        string source = Path.Combine(samplesDir, "models", "entity", $"{mob}.geo.json");
        if (!File.Exists(source))
        {
            throw new InvalidOperationException($"bedrock-samples has no geometry for '{mob}' at models/entity/{mob}.geo.json");
        }

        JsonNode? root = JsonNode.Parse(File.ReadAllText(source));
        JsonArray geometries = root?["minecraft:geometry"]?.AsArray()
            ?? throw new InvalidOperationException($"Malformed geometry for '{mob}'");

        foreach (JsonNode? geometry in geometries)
        {
            geometry!["description"]!["identifier"] = identifier;
        }

        string targetPath = Path.Combine(packDir, target);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        File.WriteAllText(targetPath, root!.ToJsonString(IndentJson));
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
