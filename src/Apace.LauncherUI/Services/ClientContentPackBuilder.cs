// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;

namespace Apace.LauncherUI.Services;

/// <summary>
/// Builds the 1.20.4 client content: entity definitions, models, textures,
/// animations and render controllers for mobs newer than the frozen 0.33
/// client (first wave: the sniffer and the camel), from Mojang's official
/// bedrock-samples repository at tag v1.20.40.1.
///
/// Two delivery paths:
/// - <see cref="Build"/> assembles a resourcepack.zip (genoa.mcpack inside)
///   for MCEPatcher's ResourcePackPatcher, which overlays it onto the
///   client's vanilla_base resource pack.
/// - <see cref="InjectIntoServedPackAsync"/> injects complete tappable sets
///   (map actor, tap sequence, vignettes, metadata) into the genoa pack the
///   ApiServer already serves to every client, so players do not need to
///   repatch: the bumped manifest version makes the client redownload it.
///
/// The samples are downloaded once into the data volume and cached; the
/// adaptation is deliberately conservative: material names map to the
/// 1.16-era "default" material, sound and particle effects the old engine
/// has no definitions for are stripped, and Molang scripts that call queries
/// newer than the client (e.g. the camel's dash-cooldown lines) are reduced
/// to the queries the engine understands. Everything else is copied verbatim
/// from the official samples. The tappable sets are cloned from the pack's
/// own cow tappable (the client spawns the tappable entity directly by the
/// icon string the API sends, e.g. genoa:cow_tappable_map) and re-pointed at
/// the real mob geometry and texture; animations that animate cow-only bones
/// simply skip on the new model, and the sequence vignettes reuse the cow's
/// camera framing.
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

    // first wave: 1.20 mobs that also spawn as tappables
    // (staticdata-extras/tappables/modern) - add more ids here as they land
    private static readonly string[] Mobs = ["sniffer", "camel"];

    public static string ContentPacksDir => Path.Combine(Program.DataDir, "content-packs");

    private static string SamplesDir => Path.Combine(ContentPacksDir, "bedrock-samples-" + SamplesTag);

    private static string SamplesResourcePackDir => Path.Combine(SamplesDir, "resource_pack");

    public static string OutputPath => Path.Combine(ContentPacksDir, "resourcepack-1.20.4.zip");

    public static bool IsBuilt => File.Exists(OutputPath);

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
    /// download so it can be unit tested.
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
                foreach (string mob in Mobs)
                {
                    AddMob(mcpack, samplesResourcePackDir, mob);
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
        writer.Write(AdaptEntityDefinition(File.ReadAllText(entityPath), mob));
    }

    /// <summary>
    /// Adapts a bedrock-samples entity definition for the 1.16-era engine and
    /// returns the serialized JSON. Used by both delivery paths (the patcher
    /// overlay zip and the served genoa pack).
    /// </summary>
    internal static string AdaptEntityDefinition(string json, string mob)
    {
        JsonNode? root = JsonNode.Parse(json);
        JsonNode description = root?["minecraft:client_entity"]?["description"]
            ?? throw new InvalidOperationException($"Malformed entity definition for '{mob}'");

        // the sniffer/camel materials do not exist on the 1.16-era engine -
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
        // ship only needs variable.moving for its walk animation blending.
        if (description["scripts"] is JsonObject)
        {
            description["scripts"] = new JsonObject
            {
                ["pre_animation"] = new JsonArray("variable.moving = query.modified_move_speed > 0.0;"),
            };
        }

        return root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // ---------------------------------------------------------------------
    // Served genoa pack injection - the ApiServer serves
    // <staticdata>/resourcepacks/vanilla.zip to every client; injecting the
    // tappable sets there means already-patched clients get the new mobs
    // with a plain pack redownload (manifest version bump), no repatch.

    private const string CommunityPackUrl = "https://codeload.github.com/andiricum2/MC-Earth-Resourcepack/zip/HEAD";

    public static string ServedPackPath => Path.Combine(Program.StaticDataDir, "resourcepacks", "vanilla.zip");

    /// <summary>True when the served pack already carries the modern mobs.</summary>
    public static bool ServedPackHasModernMobs()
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
            using var meta = inner.GetEntry("tappables/tappable_metadata.json")?.Open();
            if (meta is null)
            {
                return false;
            }

            using var reader = new StreamReader(meta);
            string text = reader.ReadToEnd();
            return Mobs.All(mob => text.Contains($"genoa:{mob}_tappable_map"));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// Injects complete tappable sets for the modern mobs into the served
    /// genoa pack. Builds the pack from the community reconstruction when the
    /// server has none, then clones the pack's own cow tappable per mob and
    /// re-points it at the real mob geometry and texture from bedrock-samples.
    /// The original pack is kept next to the new one as a backup.
    /// </summary>
    public static async Task InjectIntoServedPackAsync(Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (ServedPackHasModernMobs())
        {
            log?.Invoke("The served resource pack already carries the 1.20.4 mobs.");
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

            InjectTappables(workDir, SamplesResourcePackDir, message => log?.Invoke(message));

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
    /// an extracted genoa pack directory in place - the tappable sets, the
    /// metadata, the bumped manifest version and the regenerated indexes.
    /// </summary>
    internal static void InjectTappables(string packDir, string samplesDir, Action<string>? log = null)
    {
        foreach (string mob in Mobs)
        {
            log?.Invoke($"Adding the {mob} tappable...");
            AddTappableSet(packDir, samplesDir, mob);
        }

        PatchTappableMetadata(packDir);
        BumpManifestVersion(packDir);
        RegeneratePackIndexes(packDir);
    }

    /// <summary>
    /// Clones the pack's own cow tappable for a new mob: the entity
    /// definitions, animations and vignettes are copied with every cow
    /// reference renamed (identifiers, geometry keys, animation names,
    /// texture paths - all consistently contain "cow"), while the geometry
    /// files and the texture come from the real mob in bedrock-samples.
    /// Animations that address cow-only bones (legs, world) simply skip on
    /// the new model.
    /// </summary>
    private static void AddTappableSet(string packDir, string samplesDir, string mob)
    {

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

            string text = File.ReadAllText(source).Replace("cow", mob);
            string target = string.Join('/', relative).Replace("cow", mob);
            string targetPath = Path.Combine(packDir, Path.Combine(target.Split('/')));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllText(targetPath, text);
        }

        // real mob geometry, four times (the plain entity, the map actor, the
        // tap sequence, the AR entity)
        foreach ((string identifier, string target) in new[]
                 {
                     ($"geometry.{mob}", $"models/entity/{mob}.geo.json"),
                     ($"geometry.{mob}_tappable_map", $"tappables/{mob}/map/{mob}_tap_map.geo.json"),
                     ($"geometry.{mob}_tappable_sequence", $"tappables/{mob}/sequence/{mob}_tap.geo.json"),
                     ($"geometry.{mob}_tappable", $"models/entity/{mob}_tappable.geo.json"),
                 })
        {
            WriteRenamedGeometry(samplesDir, packDir, mob, identifier, target);
        }

        // the plain entity definition (adapted for the old engine) plus its
        // animations, animation controllers and render controller, verbatim
        // from the official samples - this is what makes the mob render as a
        // spawned entity in buildplates and adventures, not just as a tappable
        File.WriteAllText(
            Path.Combine(packDir, "entity", $"{mob}.entity.json"),
            AdaptEntityDefinition(File.ReadAllText(Path.Combine(samplesDir, "entity", $"{mob}.entity.json")), mob));
        foreach (string[] relative in new string[][]
                 {
                     ["animations", $"{mob}.animation.json"],
                     ["animation_controllers", $"{mob}.animation_controllers.json"],
                     ["render_controllers", $"{mob}.render_controllers.json"],
                 })
        {
            string source = Path.Combine(samplesDir, Path.Combine(relative));
            if (!File.Exists(source))
            {
                throw new InvalidOperationException($"bedrock-samples has no {string.Join('/', relative)} for '{mob}'");
            }
            string targetPath = Path.Combine(packDir, Path.Combine(relative));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(source, targetPath, overwrite: true);
        }

        // the mob texture from the samples, used for the plain entity, the
        // tappables path and the AR entity path
        string texture = Path.Combine(samplesDir, "textures", "entity", mob, $"{mob}.png");
        if (!File.Exists(texture))
        {
            throw new InvalidOperationException($"bedrock-samples has no texture for '{mob}' at textures/entity/{mob}/{mob}.png");
        }

        string baseTextureDir = Path.Combine(packDir, "textures", "entity", mob);
        Directory.CreateDirectory(baseTextureDir);
        File.Copy(texture, Path.Combine(baseTextureDir, $"{mob}.png"), overwrite: true);

        foreach (string target in new[] { $"tappables/{mob}/{mob}_tappable.png", $"textures/entity/{mob}_tappable.png" })
        {
            string targetPath = Path.Combine(packDir, target);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(texture, targetPath, overwrite: true);
        }
    }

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
        File.WriteAllText(targetPath, root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Appends the modern mobs to tappables/tappable_metadata.json. The
    /// original file carries // comments; it is re-serialized without them.
    /// </summary>
    private static void PatchTappableMetadata(string packDir)
    {
        string path = Path.Combine(packDir, "tappables", "tappable_metadata.json");
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("The served resource pack has no tappables/tappable_metadata.json.");
        }

        string[] lines = File.ReadAllLines(path);
        var builder = new StringBuilder();
        foreach (string line in lines)
        {
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            builder.AppendLine(comment < 0 ? line : line[..comment]);
        }

        JsonNode? root = JsonNode.Parse(builder.ToString())
            ?? throw new InvalidOperationException("Malformed tappable_metadata.json.");
        JsonObject tags = root["tags"]!.AsObject();
        JsonObject vignettes = root["vignettes"]!.AsObject();

        foreach (string mob in Mobs)
        {
            tags[char.ToUpperInvariant(mob[0]) + mob[1..]] = new JsonArray($"genoa:{mob}_tappable_map");
            vignettes[$"genoa:{mob}_tappable_map"] = new JsonArray(
                $"genoa:{mob}_tappable_sequence_vignette",
                $"genoa:{mob}_tappable_sequence_rare_vignette",
                $"genoa:{mob}_tappable_sequence_epic_vignette");
        }

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void BumpManifestVersion(string packDir)
    {
        string path = Path.Combine(packDir, "manifest.json");
        JsonNode? root = JsonNode.Parse(File.ReadAllText(path))
            ?? throw new InvalidOperationException("Malformed manifest.json in the resource pack.");
        JsonArray version = root["header"]!["version"]!.AsArray();
        version[^1] = version[^1]!.GetValue<int>() + 1;
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Rebuilds contents.json and textures/textures_list.json from the pack
    /// on disk - the same regeneration the patcher does after its overlay.
    /// </summary>
    private static void RegeneratePackIndexes(string packDir)
    {
        var contents = Directory.EnumerateFiles(packDir, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(packDir, file).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new JsonObject { ["path"] = path })
            .ToArray();
        File.WriteAllText(
            Path.Combine(packDir, "contents.json"),
            new JsonObject { ["content"] = new JsonArray(contents) }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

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
            new JsonArray(textures.Select(texture => (JsonNode?)texture).ToArray()).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
