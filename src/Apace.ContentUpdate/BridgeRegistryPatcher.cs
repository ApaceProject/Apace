// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apace.ContentUpdate;

/// <summary>
/// Keeps the Fountain bridge's registries in sync with a
/// <see cref="ContentDefinition"/>: the registry JSONs embedded inside the
/// bridge jar (the copies the bridge actually reads) and the C# side copies
/// (src/Apace.Buildplate/registry and the runtime staticdata/registry),
/// so all three stay equivalent.
///
/// How the bridge reads them (Fountain-bridge source evidence):
/// <c>DataFile.load</c> opens every data file through
/// <c>getClassLoader().getResourceAsStream</c> (DataFile.java:18), i.e. an
/// embedded classpath resource, never an external file - so for the shipped
/// <c>jar-with-dependencies</c> the live registries are the jar's own
/// top-level <c>registry/entities.json</c> and <c>registry/blocks_java.json</c>
/// entries. <c>EarthEntitiesRegistry</c> (entities) and <c>JavaBlocks</c>
/// (blocks) parse them in static initializers forced at startup
/// (Main.java:87-107); a malformed file is fatal (<c>System.exit(1)</c>,
/// DataFile.java:25-27), which is why the patchers below validate loudly.
///
/// entities.json feeds only the <c>AvailableEntityIdentifiersPacket</c>
/// "idlist" (PlayerSession.java:306-316): per row it sends <c>rid</c>,
/// <c>id</c>, <c>bid</c>, <c>summonable</c> and <c>hasspawnegg</c>. The
/// 0.33 client resolves a spawned entity by the string identifier carried
/// by <c>AddEntityPacket</c> (EntityManager.java:111-112), so the idlist
/// row is what teaches the frozen client a brand-new identifier; see
/// <see cref="PatchEntities"/> for the rid allocation rules.
///
/// blocks_java.json is a flat array of per-blockstate rows
/// (<c>{"name":"minecraft:cherry_planks","id":20001,"bedrock":{...}}</c>,
/// the state encoded in the <c>name</c> suffix). A row whose
/// <c>bedrock</c> object is <c>{"ignore":true}</c> has no mapping and is
/// dropped by the bridge at load time (JavaBlocks.java:99-102).
/// </summary>
public static class BridgeRegistryPatcher
{
    /// <summary>The jar entry the bridge's classpath loads entities from.</summary>
    private const string EntitiesEntry = "registry/entities.json";

    /// <summary>The jar entry the bridge's classpath loads Java blockstate mappings from.</summary>
    private const string BlocksEntry = "registry/blocks_java.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // the registries on disk are UTF-8 without a BOM; keep them that way
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Adds or updates an entities.json row per definition mob with
    /// <see cref="MobDefinition.Buildplate"/> set (identifier
    /// <c>minecraft:&lt;id&gt;</c>) and returns the patched JSON, 2-space
    /// indented with a trailing newline like the shipped file. Mobs without
    /// the flag stay out entirely: they are map tappables only, never
    /// buildplate/adventure entities.
    ///
    /// rid allocation: the idlist's <c>rid</c> is the client-side key for
    /// the identifier, so it must be unique within the list. Evidence
    /// from the shipped registry: all 171 rows have unique rids, and the
    /// 0.33 client natively accepted Earth's own never-seen-before
    /// identifiers (<c>genoa:*</c>) with fresh, sequentially allocated
    /// rids in a dedicated block - 256 (desert_rabbit), 2560-2562
    /// (projectiles) and 5000-5065 (the Earth mob variants, e.g.
    /// genoa:genoa_slime at 5065). New rows therefore take
    /// <c>max(existing rid) + 1</c> and continue upward in definition
    /// order, exactly the mechanism Mojang itself used for genoa entities.
    /// A row that already exists (a re-run over a patched registry) keeps
    /// its rid, so the output is deterministic for the same definition and
    /// stable across re-runs; removing a mob and re-adding it shifts its
    /// rid like any sequential allocator would.
    ///
    /// <c>bid</c> is the row's own identifier, like the vanilla rows
    /// (chicken -> minecraft:chicken): the client tolerates arbitrary bid
    /// values (the shipped list even contains ":" and "minecraft:"), and
    /// the resource-pack entity definition from the content pipeline fully
    /// defines the client-side entity, so no base-entity bid is needed.
    /// <c>summonable</c> and <c>hasSpawnEgg</c> are true - the buildplate
    /// flag registers the mob as spawnable with an egg.
    /// </summary>
    public static string PatchEntities(string entitiesJson, IReadOnlyList<MobDefinition> mobs)
    {
        JsonArray entities = ParseArray(entitiesJson, "entities.json");

        // only buildplate mobs are bridge entities; validate the subset the
        // same way ContentDefinition.Validate screens the full document
        var buildplate = new List<(string Id, string Identifier)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (MobDefinition mob in mobs)
        {
            if (!mob.Buildplate)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(mob.Id))
            {
                throw new InvalidOperationException("Cannot register a buildplate mob that is missing its id.");
            }

            string identifier = "minecraft:" + mob.Id;
            if (!seen.Add(identifier))
            {
                throw new InvalidOperationException($"Cannot register buildplate mob '{mob.Id}' twice.");
            }

            buildplate.Add((mob.Id, identifier));
        }

        // index the existing rows and find the highest rid in one pass;
        // a row without a usable id/rid cannot be reasoned about safely
        var rowsById = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var usedRids = new HashSet<int>();
        int nextRid = 0;
        for (int index = 0; index < entities.Count; index++)
        {
            if (entities[index] is not JsonObject row)
            {
                throw new InvalidOperationException($"entities.json row {index} is not an object.");
            }

            if (row["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out string? id) || string.IsNullOrEmpty(id))
            {
                throw new InvalidOperationException($"entities.json row {index} has no id.");
            }

            if (row["rid"] is not JsonValue ridValue || !ridValue.TryGetValue<int>(out int rid))
            {
                throw new InvalidOperationException($"entities.json row {index} ('{id}') has no numeric rid.");
            }

            rowsById[id] = row;
            usedRids.Add(rid);
            nextRid = Math.Max(nextRid, rid + 1);
        }

        foreach ((string Id, string Identifier) mob in buildplate)
        {
            string identifier = mob.Identifier;
            if (rowsById.TryGetValue(identifier, out JsonObject? row))
            {
                // update in place and keep the rid it was first assigned, so
                // re-running the patch never renumbers existing custom mobs
                row["bid"] = identifier;
                row["summonable"] = true;
                row["hasSpawnEgg"] = true;
                continue;
            }

            // belt and braces: max rid + 1 cannot collide with a listed row,
            // but skip any stray rid anyway rather than corrupt the client's
            // identifier -> rid map
            while (usedRids.Contains(nextRid))
            {
                nextRid++;
            }

            var newRow = new JsonObject
            {
                ["id"] = identifier,
                ["bid"] = identifier,
                ["rid"] = nextRid,
                ["summonable"] = true,
                ["hasSpawnEgg"] = true,
            };
            entities.Add(newRow);
            rowsById[identifier] = newRow;
            usedRids.Add(nextRid);
            nextRid++;
        }

        // the shipped file is rid-sorted, 2-space indented, LF line endings
        // and a single trailing newline; appending above the old max keeps
        // the rid ordering intact
        return entities.ToJsonString(Indented) + "\n";
    }

    /// <summary>
    /// Applies the definition's block mappings to blocks_java.json and
    /// returns the patched JSON. The file is a flat per-blockstate array
    /// whose names are <c>&lt;block id&gt;</c> or
    /// <c>&lt;block id&gt;[state,...]</c>, so a mapping is applied to
    /// every row of that block id - the stateless row and every individual
    /// blockstate row.
    ///
    /// A row is substituted when it currently has no mapping: its
    /// <c>bedrock</c> object is <c>{"ignore":true}</c>, has no
    /// <c>name</c>, or is missing entirely (all three mean "dropped by the
    /// bridge"). The substitution is the name-only form
    /// <c>{"name":"&lt;bedrock&gt;"}</c>. Rows that already carry a real
    /// mapping are left untouched: an intentionally hand-mapped state (like
    /// the froglight -> adventure chest substitutions already shipped in
    /// the jar) must not be silently overwritten, and skipping them is
    /// what makes re-runs byte-identical.
    ///
    /// The real copies ship in two layouts with identical content: the
    /// jar's embedded file is one compact line with no trailing newline,
    /// the C# side copy (src/Apace.Buildplate/registry and
    /// staticdata/registry) is 2-space indented with a trailing newline.
    /// The patcher keeps whichever layout the input uses, so patching
    /// rewrites only the mapping rows, never the whole file's formatting.
    ///
    /// The <c>name</c>-only substitution must resolve against
    /// blocks_bedrock.json with an empty state at bridge runtime
    /// (BedrockBlocks.getId, JavaBlocks.java:128); a target that only
    /// exists with block states would warn and be dropped by the bridge.
    /// </summary>
    public static string PatchBlocks(string blocksJson, IReadOnlyList<BlockMappingDefinition> mappings)
    {
        JsonArray blocks = ParseArray(blocksJson, "blocks_java.json");

        foreach (BlockMappingDefinition mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.Java) || string.IsNullOrWhiteSpace(mapping.Bedrock))
            {
                throw new InvalidOperationException($"A block mapping ({mapping.Java} -> {mapping.Bedrock}) is incomplete.");
            }

            int matched = 0;
            foreach (JsonNode? node in blocks)
            {
                if (node is not JsonObject row || row["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out string? name) || name is null)
                {
                    throw new InvalidOperationException("blocks_java.json contains a row without a name.");
                }

                // exactly this block id or one of its [state] rows; a longer
                // id that merely starts with the mapped id (cherry_planks vs
                // cherry_planks_slab, or a state-suffixed mapping) never matches
                if (name != mapping.Java && !name.StartsWith(mapping.Java + "[", StringComparison.Ordinal))
                {
                    continue;
                }

                matched++;
                if (row["bedrock"] is JsonObject bedrock && !IsUnmapped(bedrock))
                {
                    continue;
                }

                row["bedrock"] = new JsonObject { ["name"] = mapping.Bedrock };
            }

            if (matched == 0)
            {
                throw new InvalidOperationException(
                    $"Block mapping '{mapping.Java}' -> '{mapping.Bedrock}' matches no Java blockstate in blocks_java.json - " +
                    "the Java block id is unknown to the bridge registry, fix the mapping.");
            }
        }

        // match the input's layout: compact single line (the jar's embedded
        // copy) or indented with a trailing newline (the C# side copies)
        return blocksJson.Contains('\n')
            ? blocks.ToJsonString(Indented) + "\n"
            : blocks.ToJsonString();
    }

    /// <summary>
    /// Repacks the bridge jar with the definition's registry changes. Only
    /// the embedded <c>registry/entities.json</c> and
    /// <c>registry/blocks_java.json</c> entries the bridge actually reads
    /// are rewritten, and only when their content would change; every other
    /// jar entry is copied through its entry stream byte-for-byte (never
    /// re-derived or dropped), with entry order and timestamps preserved.
    ///
    /// Before the first modification the original jar is copied to
    /// <c>&lt;jarPath&gt;.bak</c> next to it, once: an existing .bak is
    /// never overwritten, so it always holds the pristine pre-content
    /// build. The rewrite itself goes through a temp file that atomically
    /// replaces the jar, and re-running with the same definition detects
    /// that both registries are already patched and touches nothing.
    /// </summary>
    public static void PatchBridgeJar(string jarPath, ContentDefinition definition, Action<string>? log = null)
    {
        // compute the new registry contents first; a registry the jar does
        // not embed is skipped, an unchanged one keeps the jar untouched
        var patched = new Dictionary<string, string>(StringComparer.Ordinal);
        using (ZipArchive jar = ZipFile.OpenRead(jarPath))
        {
            CollectPatch(jar, EntitiesEntry, "entities.json", current => PatchEntities(current, definition.Mobs), patched, log);
            CollectPatch(jar, BlocksEntry, "blocks_java.json", current => PatchBlocks(current, definition.BlockMappings), patched, log);
        }

        if (patched.Count == 0)
        {
            log?.Invoke("Bridge jar registries are already up to date.");
            return;
        }

        string backupPath = jarPath + ".bak";
        if (File.Exists(backupPath))
        {
            log?.Invoke($"Keeping the existing original bridge jar at {backupPath}.");
        }
        else
        {
            File.Copy(jarPath, backupPath);
            log?.Invoke($"Saved the original bridge jar to {backupPath}.");
        }

        string tempPath = jarPath + ".tmp";
        try
        {
            using (ZipArchive source = ZipFile.OpenRead(jarPath))
            using (FileStream output = File.Create(tempPath))
            using (ZipArchive target = new(output, ZipArchiveMode.Create))
            {
                foreach (ZipArchiveEntry sourceEntry in source.Entries)
                {
                    ZipArchiveEntry targetEntry = target.CreateEntry(sourceEntry.FullName, CompressionLevel.Optimal);
                    targetEntry.LastWriteTime = sourceEntry.LastWriteTime;

                    using Stream sourceStream = sourceEntry.Open();
                    using Stream targetStream = targetEntry.Open();
                    if (patched.TryGetValue(sourceEntry.FullName, out string? content))
                    {
                        byte[] bytes = Utf8NoBom.GetBytes(content);
                        targetStream.Write(bytes);
                        log?.Invoke($"Patched {sourceEntry.FullName} in the bridge jar.");
                    }
                    else
                    {
                        // preserve every untouched entry byte-for-byte
                        sourceStream.CopyTo(targetStream);
                    }
                }
            }

            File.Move(tempPath, jarPath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
            }

            throw;
        }
    }

    /// <summary>
    /// Writes the patched registries into a C# side registry directory
    /// (src/Apace.Buildplate/registry, or the runtime
    /// staticdata/registry), keeping the copies the preview generator and
    /// buildplate tests read in sync with the jar. Files that do not exist
    /// are skipped; files whose patched content is identical are left
    /// untouched.
    /// </summary>
    public static void PatchCsharpRegistries(string registryDir, ContentDefinition definition, Action<string>? log = null)
    {
        WriteRegistry(Path.Combine(registryDir, "entities.json"), "entities.json",
            current => PatchEntities(current, definition.Mobs), log);
        WriteRegistry(Path.Combine(registryDir, "blocks_java.json"), "blocks_java.json",
            current => PatchBlocks(current, definition.BlockMappings), log);
    }

    // ------------------------------------------------------------------
    // helpers

    private static void CollectPatch(ZipArchive jar, string entryName, string displayName, Func<string, string> patch, Dictionary<string, string> patched, Action<string>? log)
    {
        ZipArchiveEntry? entry = jar.GetEntry(entryName);
        if (entry is null)
        {
            log?.Invoke($"Bridge jar has no embedded {entryName} - nothing to patch.");
            return;
        }

        string current;
        using (StreamReader reader = new(entry.Open(), Encoding.UTF8))
        {
            current = reader.ReadToEnd();
        }

        string content = patch(current);
        if (content != current)
        {
            patched[entryName] = content;
        }
        else
        {
            log?.Invoke($"Bridge jar {displayName} needs no changes.");
        }
    }

    private static void WriteRegistry(string path, string displayName, Func<string, string> patch, Action<string>? log)
    {
        if (!File.Exists(path))
        {
            log?.Invoke($"Registry directory has no {displayName} - nothing to patch.");
            return;
        }

        string current = File.ReadAllText(path);
        string content = patch(current);
        if (content == current)
        {
            log?.Invoke($"Registry {displayName} is already up to date.");
            return;
        }

        File.WriteAllText(path, content, Utf8NoBom);
        log?.Invoke($"Patched {displayName}.");
    }

    /// <summary>
    /// True when a bedrock mapping object carries no real mapping: the
    /// bridge's own marker <c>{"ignore":true}</c>, a mapping with no
    /// <c>name</c> to resolve, or no object at all.
    /// </summary>
    private static bool IsUnmapped(JsonObject bedrock)
    {
        if (bedrock["ignore"] is JsonValue ignore && ignore.TryGetValue<bool>(out bool value) && value)
        {
            return true;
        }

        return bedrock["name"] is not JsonValue;
    }

    private static JsonArray ParseArray(string json, string fileName)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"Malformed {fileName}: {exception.Message}", exception);
        }

        if (root is not JsonArray array)
        {
            throw new InvalidOperationException($"Malformed {fileName}: expected a JSON array of registry rows.");
        }

        return array;
    }
}
