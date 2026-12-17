// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Serilog;

namespace Apace.ContentUpdate;

/// <summary>
/// The definition-data heal shared by every serving process: the panel's
/// refresh, the tappable generator's start and the ApiServer's boot all land
/// here, so a definition-derived tappable pool and catalog exist even when
/// the panel's own start path skipped or failed them. Each write step is
/// its own try/catch - one failing step no longer takes the rest down with
/// it - and a named mutex serializes the processes' heals against each
/// other (they can all fire at container boot).
/// </summary>
public static class ContentDefinitionHeal
{
    /// <summary>
    /// The effective content definition: content-update.json from the
    /// panel's data directory, healed against the built-in defaults, or
    /// the defaults themselves when the file is missing or unparseable.
    /// </summary>
    public static ContentDefinition LoadEffective(string? file = null)
    {
        string path = file ?? DefaultDefinitionFile();
        ContentDefinition? stored = ContentDefinition.TryLoad(path);
        if (stored is null)
        {
            return ContentDefaults.Default();
        }

        return HealDefinitionWithDefaults(stored, path);
    }

    /// <summary>
    /// Rewrites the definition-derived server data - the tappables/modern
    /// pool files, the catalog items (the bestiary cards) and the catalog
    /// recipes. The 18.12 field report: the newest image still tapped clay
    /// and showed an OG-only bestiary - the panel's single heal call died
    /// mid-way, the pool step landed and the catalog died with the same
    /// throw, and nothing retried it. The serving processes now heal
    /// themselves: the generator before it loads the pool (its rolls
    /// carry the eggs again), the ApiServer before it loads the catalog
    /// (the journal gains the "1.20.4 mobs" group again), the panel on
    /// the generator program's start as before.
    /// </summary>
    public static void RefreshDefinitionData(string? definitionFile, string staticDataDir, Action<string>? log = null, Action<string>? logError = null)
    {
        using Mutex gate = new(false, "ApaceContentHeal");
        bool owned = false;
        try
        {
            gate.WaitOne();
            owned = true;
        }
        catch (AbandonedMutexException)
        {
            // a previous holder died mid-heal - the mutex is ours now, and
            // the writes below are idempotent over whatever it left behind
            owned = true;
            logError?.Invoke("The content heal's previous run ended abruptly - re-running over the files as they are");
        }

        try
        {
            ContentDefinition definition = LoadEffective(definitionFile);

            TryStep("the tappable pool", log, logError, () =>
                TappableWriter.WriteAll(definition, Path.Combine(staticDataDir, "tappables")));
            TryStep("the catalog items", log, logError, () =>
                ContentInjector.WriteCatalogItems(definition, Path.Combine(staticDataDir, "catalog")));
            TryStep("the catalog recipes", log, logError, () =>
                ContentInjector.WriteCatalogRecipes(definition.Crafting, Path.Combine(staticDataDir, "catalog")));
        }
        finally
        {
            if (owned)
            {
                gate.ReleaseMutex();
            }
        }
    }

    private static void TryStep(string what, Action<string>? log, Action<string>? logError, Action write)
    {
        try
        {
            write();
            log?.Invoke($"Refreshed {what} from the effective content definition");
        }
        catch (Exception ex)
        {
            // the step failed on its own - the rest still run: the pool
            // landing must never again cost the catalog its bestiary cards
            logError?.Invoke($"Could not refresh {what}: {ex.Message} - the file(s) stay as on disk");
        }
    }

    /// <summary>
    /// The stored definition's probing path when nobody passed one: the
    /// panel data dir layout of the docker deployment (the components dir
    /// beside ../data), then the dev-checkout shapes.
    /// </summary>
    internal static string DefaultDefinitionFile()
    {
        string[] candidates =
        [
            Path.GetFullPath(Path.Combine("..", "data", "content-update.json")),
            Path.GetFullPath(Path.Combine(".", "data", "content-update.json")),
            Path.GetFullPath(Path.Combine("..", "launcher", "Data", "content-update.json")),
            Path.GetFullPath("content-update.json"),
        ];

        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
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
            JsonObject defaults = JsonSerializer.SerializeToNode(ContentDefaults.Default(), JsonOpts) as JsonObject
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
}
