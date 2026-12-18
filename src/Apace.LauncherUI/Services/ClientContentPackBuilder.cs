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
        => ContentDefinitionHeal.LoadEffective(path ?? ContentDefinitionPath);

    // the built-in content definition moved to Apace.ContentUpdate
    // (ContentDefaults.Default): the serving processes - the tappable
    // generator and the ApiServer - heal the definition-derived data
    // themselves now (ContentDefinitionHeal), so the defaults sit in
    // the shared assembly instead of only the panel
    internal static ContentDefinition DefaultContentDefinition() => ContentDefaults.Default();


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
    /// Returns the resource pack the patcher should overlay: the served genoa
    /// pack with the modern content injected into it. The patcher needs the
    /// FULL community pack, not a mobs-only overlay - the overlay feeds the
    /// crystal-slots UI patch (genoa UI files), and above all the APK's baked
    /// vanilla_base is the client's effective ITEM REGISTRY: without the new
    /// items_client.json entries + atlas + icons overlaid into it, the 0.33
    /// app never learns the 1.20.4 items at all - the journal (bestiary), the
    /// inventory and the tap-award popup render only what the baked registry
    /// knows, however complete the served pack and the wire catalog are
    /// (the 18.12 field report: tappable allay on the map, "awarded: allay
    /// x1" server-side, no entry anywhere in the app). Ported from dev's
    /// caf3adc - the content branches kept handing the mobs-only bundle.
    /// Using the served pack also means a patched APK and the pack every
    /// client downloads can never drift apart.
    /// </summary>
    public static async Task<string> EnsureBuiltAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        await InjectIntoServedPackAsync(log, cancellationToken);
        return ServedPackPath;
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

        // the served pack can be an OLD/BROKEN base - a pack from before the
        // community repo carried the sand_mound templates, or a partial one:
        // the injection then dies on the template clone ("no sand_mound
        // tappable to clone from ... it must be the standard Minecraft Earth
        // genoa pack") and every later re-injection dies the same death
        // forever, because a PRESENT-but-broken pack never re-downloads (the
        // 18.12 field report: the pack never gained the content and the
        // client's bestiary stayed OG-only whatever the server healed). One
        // retry: quarantine the broken base, re-download the community pack,
        // inject again.
        for (int attempt = 1; ; attempt++)
        {
            string workDir = Path.Combine(Path.GetTempPath(), $"apace-genoa-{Guid.NewGuid():N}");
            try
            {
                string? notStandardPack = null;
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
                }
                catch (InvalidOperationException ex) when (attempt == 1
                    && (ex.Message.Contains("standard Minecraft Earth genoa pack")
                        || ex.Message.Contains("not a Minecraft Earth resource pack")))
                {
                    notStandardPack = ex.Message;
                }

                if (notStandardPack is not null)
                {
                    log?.Invoke($"The served resource pack is not the standard genoa pack - quarantining it and re-downloading the community pack (one retry). {notStandardPack}");
                    string quarantine = ServedPackPath + ".broken-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
                    if (File.Exists(quarantine))
                    {
                        File.Delete(quarantine);
                    }

                    File.Move(ServedPackPath, quarantine);
                    await DownloadCommunityPackAsync(cancellationToken);
                    continue;
                }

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
                break;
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
        => ContentDefinitionHeal.RefreshDefinitionData(
            ContentDefinitionPath,
            Program.StaticDataDir,
            message => Log.Information(message),
            message => Log.Error(message));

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
