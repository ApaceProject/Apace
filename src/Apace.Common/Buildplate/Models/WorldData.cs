using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using Apace.Common;
using Apace.Common.Utils;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Apace.Buildplate.Model;
#pragma warning restore IDE0130 // Namespace does not match folder structure

public sealed record WorldData(
    byte[] ServerData,
    int Size,
    int Offset,
    bool Night,
    // Optional metadata v2 fields (spec §2) read from the same
    // buildplate_metadata.json that carries the v1 size/offset/night — null
    // when the file carries no v2 fields at all (a plain v1 plate).
    BuildplateMetadataV2? Metadata = null
)
{
    public const string MetadataFileName = "buildplate_metadata.json";

    // The community thumbnail (spec §2): a .buildplate zip may embed a
    // preview.png at its root next to the metadata and the world files. This
    // IS the community thumbnail — there is no other thumbnail file.
    public const string PreviewImageFileName = "preview.png";

    public static async Task<WorldData?> LoadFromZipAsync(Stream stream, ILogger logger, CancellationToken cancellationToken = default)
    {
        Dictionary<string, byte[]> worldFileContents = [];

        try
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
            {
                foreach (var entry in zip.Entries)
                {
                    if (entry.IsDirectory)
                    {
                        continue;
                    }

                    // The Creator Mod export embeds the authoring copy of the
                    // plate under authoring/ (command blocks with their NBT,
                    // the barrier marker, the chest as placed) — that part is
                    // for re-importing into the mod for editing. The panel
                    // plays the plate: only the clean top-level world is read
                    // and stored, the authoring copy never reaches the stored
                    // world data.
                    if (entry.FullName.StartsWith("authoring/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // The .buildplate format allows extra entries beyond the
                    // documented set (extra data, future improvements — e.g.
                    // preview.png or a future adventure JSON). Every entry is
                    // read: unknown content is carried over into the stored
                    // world data below, so an import loses nothing. The required
                    // region/entities files are validated when the server data
                    // is rebuilt.
                    using (var entryStream = entry.Open())
                    using (var ms = new MemoryStream())
                    {
                        await entryStream.CopyToAsync(ms, cancellationToken);

                        // Indexer, not Add: a repeated entry name in the ZIP is
                        // not a reason to fail the whole import — the last one wins.
                        worldFileContents[entry.FullName] = ms.ToArray();
                    }
                }
            }
        }
        catch (IOException ex)
        {
            logger.Error($"Could not read world file: {ex}");
            return null;
        }

        byte[] serverData;
        try
        {
            using (var zipStream = new MemoryStream())
            {
                using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, true))
                {
                    // The canonical world files first — the exact set the server
                    // world loader expects (unchanged contract: a world missing
                    // any of them is refused).
                    foreach (string dirName in (IEnumerable<string>)["region", "entities"])
                    {
                        foreach (string fileName in (IEnumerable<string>)["r.0.0.mca", "r.0.-1.mca", "r.-1.0.mca", "r.-1.-1.mca"])
                        {
                            string filePath = $"{dirName}/{fileName}";

                            if (!worldFileContents.TryGetValue(filePath, out byte[]? data))
                            {
                                Log.Error($"World file is missing {filePath}");
                                return null;
                            }

                            var entry = zip.CreateEntry(filePath, CompressionLevel.SmallestSize);
                            using (var entryStream = entry.Open())
                            {
                                entryStream.Write(data);
                            }
                        }
                    }

                    // Every other entry is carried over as-is (nothing is
                    // lost): extra data such as preview.png, a future adventure
                    // JSON, the metadata and unexpected region/entities files —
                    // consumers ignore what they do not know.
                    foreach (var (name, data) in worldFileContents)
                    {
                        if (IsCanonicalWorldFile(name))
                        {
                            continue;
                        }

                        var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize);
                        using (var entryStream = entry.Open())
                        {
                            await entryStream.WriteAsync(data, cancellationToken);
                        }
                    }
                }

                serverData = zipStream.ToArray();
            }
        }
        catch (IOException ex)
        {
            logger.Error($"Could not prepare server data: {ex}");
            return null;
        }

        byte[]? buildplateMetadataFileData = worldFileContents.GetValueOrDefault(MetadataFileName);
        string? buildplateMetadataString = buildplateMetadataFileData is not null
            ? Encoding.UTF8.GetString(buildplateMetadataFileData)
            : null;

        return WorldData.Load(serverData, buildplateMetadataString, logger);

    }

    private static bool IsCanonicalWorldFile(string name)
        => name is "region/r.0.0.mca" or "region/r.0.-1.mca" or "region/r.-1.0.mca" or "region/r.-1.-1.mca"
            or "entities/r.0.0.mca" or "entities/r.0.-1.mca" or "entities/r.-1.0.mca" or "entities/r.-1.-1.mca";

    // Light metadata-only read for callers that want the v2 fields (e.g. the
    // suggested import price) WITHOUT running the full world-data validation:
    // opens the zip, reads buildplate_metadata.json and parses it tolerantly
    // (v1-only and malformed v2 metadata both parse to what they can). The
    // world files are not touched.
    public static async Task<BuildplateMetadataV2?> ReadMetadataAsync(Stream stream, ILogger logger, CancellationToken cancellationToken = default)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);

            var entry = zip.GetEntry(MetadataFileName);

            if (entry is null)
            {
                return null;
            }

            using var entryStream = entry.Open();
            using var ms = new MemoryStream();
            await entryStream.CopyToAsync(ms, cancellationToken);

            return BuildplateMetadataV2.Parse(Encoding.UTF8.GetString(ms.ToArray()), logger);
        }
        catch (InvalidDataException ex)
        {
            logger.Error($"Could not read buildplate metadata from zip: {ex.Message}");
            return null;
        }
    }

    // The community thumbnail read (spec §2): the preview.png entry embedded
    // at the zip root, or null when the plate carries none. Works on the
    // stored server data too — the world-data loader carries preview.png over
    // into the stored zip byte-identically.
    public static byte[]? ReadPreviewImage(Stream stream)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);

            var entry = zip.GetEntry(PreviewImageFileName);

            if (entry is null)
            {
                return null;
            }

            using var entryStream = entry.Open();
            using var ms = new MemoryStream();
            entryStream.CopyTo(ms);

            return ms.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public static WorldData? Load(byte[] serverData, string? buildplateMetadataString, ILogger logger)
    {
        int size;
        int offset;
        bool night;

        try
        {
            if (buildplateMetadataString is null)
            {
                logger.Warning($"World file does not contain {MetadataFileName}, using default values");
                size = 16;
                offset = 63;
                night = false;
            }
            else
            {
                var buildplateMetadataVersion = Json.Deserialize<BuildplateMetadataVersion>(buildplateMetadataString);

                if (buildplateMetadataVersion is null)
                {
                    logger.Error("Invalid buildplate metadata");
                    return null;
                }

                switch (buildplateMetadataVersion.Version)
                {
                    case 1:
                        {
                            var buildplateMetadata = Json.Deserialize<BuildplateMetadataV1>(buildplateMetadataString);

                            if (buildplateMetadata is null)
                            {
                                logger.Error("Invalid buildplate metadata");
                                return null;
                            }

                            size = buildplateMetadata.Size;
                            offset = buildplateMetadata.Offset;
                            night = buildplateMetadata.Night;
                        }

                        break;
                    default:
                        {
                            logger.Error($"Unsupported buildplate metadata version {buildplateMetadataVersion.Version}");
                            return null;
                        }
                }
            }
        }
        catch (Exception ex)
        {
            logger.Error($"Could not read buildplate metadata file: {ex}");
            return null;
        }

        if (size != 8 && size != 16 && size != 32)
        {
            logger.Error($"Invalid buildplate size {size}, must be on of: 8, 16, 32");
            return null;
        }

        // The v2 fields ride along in the same metadata file (spec §2) — read
        // them next to the v1 values; a malformed v2 section never breaks the
        // import (it parses to null instead).
        BuildplateMetadataV2? metadata = buildplateMetadataString is not null
            ? BuildplateMetadataV2.Parse(buildplateMetadataString, logger)
            : null;

        return new WorldData(serverData, size, offset, night, metadata);
    }

    public static void WriteMetadata(Stream stream, BuildplateMetadataV1 data, JsonSerializerOptions? options = null)
    {
        WriteMetadata(stream, data, null, options);
    }

    // Writes the full metadata file: the v1 core (version/size/offset/night)
    // plus the optional v2 fields riding along (spec §2) — the exact shape
    // the Creator Mod exports. Null v2 fields are OMITTED entirely (a
    // consumer must not see "name": null), empty tags are omitted too, and
    // a partial author keeps only its set fields.
    public static void WriteMetadata(Stream stream, BuildplateMetadataV1 data, BuildplateMetadataV2? metadata, JsonSerializerOptions? options = null)
    {
        var versionData = new BuildplateMetadataVersion(1);

        var versionNode = JsonSerializer.SerializeToNode(versionData, options) as JsonObject;
        var v1Node = JsonSerializer.SerializeToNode(data, options) as JsonObject;

        if (versionNode is null || v1Node is null)
        {
            throw new InvalidOperationException("Failed to serialize metadata records to JsonNodes.");
        }

        var combinedObject = new JsonObject();

        foreach (var property in versionNode)
        {
            combinedObject.Add(property.Key, property.Value?.DeepClone());
        }

        foreach (var property in v1Node)
        {
            combinedObject.Add(property.Key, property.Value?.DeepClone());
        }

        if (metadata is not null)
        {
            AddIfPresent(combinedObject, "name", metadata.Name);
            AddIfPresent(combinedObject, "description", metadata.Description);

            if (metadata.Tags is { Count: > 0 })
            {
                var tags = new JsonArray();
                foreach (string tag in metadata.Tags)
                {
                    tags.Add(tag);
                }

                combinedObject["tags"] = tags;
            }

            AddIfPresent(combinedObject, "type", metadata.Type);

            if (metadata.Price is int price)
            {
                combinedObject["price"] = price;
            }

            if (metadata.Author is { } author)
            {
                var authorObject = new JsonObject();
                AddIfPresent(authorObject, "name", author.Name);
                AddIfPresent(authorObject, "discordId", author.DiscordId);
                AddIfPresent(authorObject, "avatarUrl", author.AvatarUrl);

                if (authorObject.Count > 0)
                {
                    combinedObject["author"] = authorObject;
                }
            }
        }

        using var writer = new Utf8JsonWriter(stream);
        combinedObject.WriteTo(writer, options);
    }

    private static void AddIfPresent(JsonObject target, string key, string? value)
    {
        if (value is not null)
        {
            target[key] = value;
        }
    }
}