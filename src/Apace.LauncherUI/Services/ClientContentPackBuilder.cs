// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text.Json;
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
/// volume; when the operator has not written one, the built-in first wave
/// (the sniffer and the camel, <see cref="DefaultContentDefinition"/>) keeps
/// the panel working exactly as before.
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
    private const string SamplesTag = "v1.20.40.1";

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
    /// data volume when the operator wrote one, otherwise the built-in
    /// sniffer + camel first wave.
    /// </summary>
    internal static ContentDefinition LoadContentDefinition(string? path = null)
        => ContentDefinition.TryLoad(path ?? ContentDefinitionPath) ?? DefaultContentDefinition();

    /// <summary>
    /// The built-in fallback definition, used when no content-update.json
    /// exists: the sniffer and the camel with the exact tappable configs the
    /// panel shipped before the definition pipeline (the generated
    /// tappables/modern JSONs) and their original verbatim samples
    /// animations - byte-identical behavior to the pre-definition code.
    /// </summary>
    internal static ContentDefinition DefaultContentDefinition() => new()
    {
        Mobs =
        [
            new MobDefinition
            {
                Id = "sniffer",
                Animations = "verbatim",
                Tappable = new TappableDefinition
                {
                    DropSets =
                    [
                        new TappableDropSet { Items = ["e5a9653f-62bf-1782-cc4c-4deafd4ab098"], Chance = 140 },
                        new TappableDropSet { Items = ["f67bacad-40aa-b7bc-0a53-629aed2b3ae0"], Chance = 120 },
                        new TappableDropSet { Items = ["b99f2db1-bb67-0fca-6f3b-85cccda6bfe9"], Chance = 90 },
                        new TappableDropSet { Items = ["21959c50-9406-299c-f8ad-5300052eb31b"], Chance = 80 },
                        new TappableDropSet { Items = ["e5a9653f-62bf-1782-cc4c-4deafd4ab098", "f67bacad-40aa-b7bc-0a53-629aed2b3ae0"], Chance = 60 },
                        new TappableDropSet { Items = ["16efd285-2ece-c1cf-9b31-632c8958e482"], Chance = 30 },
                    ],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { "e5a9653f-62bf-1782-cc4c-4deafd4ab098", new TappableItemCount(1, 3) },
                        { "f67bacad-40aa-b7bc-0a53-629aed2b3ae0", new TappableItemCount(1, 3) },
                        { "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9", new TappableItemCount(1, 2) },
                        { "21959c50-9406-299c-f8ad-5300052eb31b", new TappableItemCount(1, 2) },
                        { "16efd285-2ece-c1cf-9b31-632c8958e482", new TappableItemCount(1, 2) },
                    },
                },
            },
            new MobDefinition
            {
                Id = "camel",
                Animations = "verbatim",
                Tappable = new TappableDefinition
                {
                    DropSets =
                    [
                        new TappableDropSet { Items = ["5b81110c-1152-d4d4-a7c6-849fe93795d8"], Chance = 150 },
                        new TappableDropSet { Items = ["16efd285-2ece-c1cf-9b31-632c8958e482"], Chance = 120 },
                        new TappableDropSet { Items = ["c1b685da-0e59-9877-0834-dddf39c46a26"], Chance = 90 },
                        new TappableDropSet { Items = ["051081b4-0e56-33c6-23db-1fab31aa7143"], Chance = 70 },
                        new TappableDropSet { Items = ["5b81110c-1152-d4d4-a7c6-849fe93795d8", "16efd285-2ece-c1cf-9b31-632c8958e482"], Chance = 50 },
                        new TappableDropSet { Items = ["c1b685da-0e59-9877-0834-dddf39c46a26", "051081b4-0e56-33c6-23db-1fab31aa7143"], Chance = 20 },
                    ],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { "5b81110c-1152-d4d4-a7c6-849fe93795d8", new TappableItemCount(1, 3) },
                        { "16efd285-2ece-c1cf-9b31-632c8958e482", new TappableItemCount(1, 2) },
                        { "c1b685da-0e59-9877-0834-dddf39c46a26", new TappableItemCount(1, 2) },
                        { "051081b4-0e56-33c6-23db-1fab31aa7143", new TappableItemCount(1, 2) },
                    },
                },
            },
        ],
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
                foreach (MobDefinition mob in LoadContentDefinition().Mobs)
                {
                    AddMob(mcpack, samplesResourcePackDir, mob.Id);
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

    private static void AddMob(ZipArchive mcpack, string samplesDir, string mob)
    {
        // entity definition - the only file that needs adaptation for the
        // 1.16-era engine; everything else is copied verbatim
        string entityPath = Path.Combine(samplesDir, "entity", $"{mob}.entity.json");
        if (!File.Exists(entityPath))
        {
            throw new InvalidOperationException($"bedrock-samples has no entity definition for '{mob}'");
        }

        AddAdaptedEntity(mcpack, entityPath, mob);

        string[][] verbatimFiles =
        [
            ["models", "entity", $"{mob}.geo.json"],
            ["textures", "entity", mob, $"{mob}.png"],
            ["animations", $"{mob}.animation.json"],
            ["animation_controllers", $"{mob}.animation_controllers.json"],
            ["render_controllers", $"{mob}.render_controllers.json"],
        ];

        foreach (string[] relative in verbatimFiles)
        {
            string source = Path.Combine(samplesDir, Path.Combine(relative));
            if (!File.Exists(source))
            {
                throw new InvalidOperationException($"bedrock-samples has no {string.Join('/', relative)} for '{mob}'");
            }

            mcpack.CreateEntryFromFile(source, string.Join('/', relative));
        }
    }

    private static void AddAdaptedEntity(ZipArchive mcpack, string entityPath, string mob)
    {
        var entry = mcpack.CreateEntry($"entity/{mob}.entity.json");
        using Stream entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, leaveOpen: true);
        writer.Write(ContentInjector.AdaptEntityDefinition(File.ReadAllText(entityPath), mob));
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
        => ServedPackHasContent(LoadContentDefinition());

    /// <summary>
    /// True when the served pack already carries everything the definition
    /// injects: every mob's tappable map entry in the metadata and every
    /// custom item in items_client.json.
    /// </summary>
    internal static bool ServedPackHasContent(ContentDefinition definition)
    {
        if (!File.Exists(ServedPackPath))
        {
            return false;
        }

        try
        {
            using var outer = ZipFile.OpenRead(ServedPackPath);
            var genoa = outer.GetEntry("genoa.mcpack");
            if (genoa is null)
            {
                return false;
            }

            using var inner = new ZipArchive(genoa.Open(), ZipArchiveMode.Read);

            string? metadata = ReadGenoaEntry(inner, "tappables/tappable_metadata.json");
            if (metadata is null || !definition.Mobs.All(mob => metadata.Contains($"genoa:{mob.Id}_tappable_map")))
            {
                return false;
            }

            if (definition.Items.Count > 0)
            {
                string? items = ReadGenoaEntry(inner, "items_client.json");
                if (items is null || !definition.Items.All(item => items.Contains($"\"{item.Id}\"")))
                {
                    return false;
                }
            }

            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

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
    /// </summary>
    public static async Task InjectIntoServedPackAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        ContentDefinition definition = LoadContentDefinition();

        // the tappables pool and the catalog entries are pure definition
        // data - refresh them first so the servers pick the definition up
        // even when the served pack is already current
        TappableWriter.WriteAll(definition, Path.Combine(Program.StaticDataDir, "tappables"));
        ContentInjector.WriteCatalogItems(definition.Items, Path.Combine(Program.StaticDataDir, "catalog"));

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

            ContentInjector.Inject(definition, workDir, SamplesResourcePackDir, message => log?.Invoke(message));

            // swap the served pack in, keeping the previous one as a backup
            string backup = ServedPackPath + ".bak-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            if (File.Exists(ServedPackPath))
            {
                File.Move(ServedPackPath, backup);
            }

            string mcpackPath = Path.Combine(Path.GetTempPath(), $"genoa-{Guid.NewGuid():N}.mcpack");
            try
            {
                ZipFile.CreateFromDirectory(workDir, mcpackPath);
                using (var output = new FileStream(ServedPackPath, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                {
                    zip.CreateEntryFromFile(mcpackPath, "genoa.mcpack");
                }
            }
            finally
            {
                File.Delete(mcpackPath);
            }

            log?.Invoke($"Served resource pack updated (previous one kept as {Path.GetFileName(backup)}). Clients pick it up on their next pack sync.");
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
        => ContentInjector.Inject(LoadContentDefinition(), packDir, samplesDir, log);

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
        ContentInjector.WriteCatalogItems(definition.Items, Path.Combine(Program.StaticDataDir, "catalog"));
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
        log?.Invoke($"Applying the content definition: {definition.Mobs.Count} mob(s), {definition.Items.Count} item(s), {definition.BlockMappings.Count} block mapping(s).");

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
