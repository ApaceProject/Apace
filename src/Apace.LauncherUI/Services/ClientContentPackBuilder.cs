using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;

namespace Apace.LauncherUI.Services;

/// <summary>
/// Builds the 1.20.4 client content pack: a resourcepack.zip (genoa.mcpack
/// inside) assembled from Mojang's official bedrock-samples repository at tag
/// v1.20.40.1. The mcpack carries the entity definitions, models, textures,
/// animations and render controllers for mobs newer than the frozen 0.33
/// client (first wave: the sniffer and the camel) - the patcher overlays it
/// onto the client's vanilla_base resource pack (MCEPatcher's
/// ResourcePackPatcher), which is how the old client learns to render them.
///
/// The samples are downloaded once into the data volume and cached; the
/// adaptation is deliberately conservative: material names map to the 1.16-era
/// "default" material, sound and particle effects the old engine has no
/// definitions for are stripped, and Molang scripts that call queries newer
/// than the client (e.g. the camel's dash-cooldown lines) are reduced to the
/// queries the engine understands. Everything else is copied verbatim from the
/// official samples.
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

            // the zipball wraps everything in bedrock-samples-<tag>/ - keep only resource_pack
            string wrapped = Path.Combine(extractDir, $"bedrock-samples-{SamplesTag}");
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
        JsonNode? root = JsonNode.Parse(File.ReadAllText(entityPath));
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
        // (assigning null removes the property from a JsonObject)
        description["sound_effects"] = null;
        description["particle_effects"] = null;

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

        var entry = mcpack.CreateEntry($"entity/{mob}.entity.json");
        using Stream entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, leaveOpen: true);
        writer.Write(root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
