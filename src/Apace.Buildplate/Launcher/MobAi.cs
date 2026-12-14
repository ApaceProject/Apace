using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Serilog;
using SharpNBT;

namespace Apace.Buildplate.Launcher;

/// <summary>
/// Minecraft Earth mobs must move on their own, whatever the .buildplate
/// contains: creators routinely freeze the mobs of their build session with
/// NoAI so they do not wander off while the plate is edited, and that flag
/// must not reach the Earth server. <see cref="StripNoAi"/> removes the NoAI
/// tag from every entity of the buildplate world data before it is applied to
/// the server — defensively: on any failure the original bytes are returned
/// untouched, so a weird world can never fail the apply. Entries the world
/// data does not need for the strip (blocks, unknown/extra ZIP content) are
/// passed through byte-identical, and a world without any NoAI flag is
/// returned as-is (no rewrite at all).
/// </summary>
internal static partial class MobAi
{
    private const int SectorSize = 4096;
    private const int LocationTableLength = SectorSize;          // 1024 * 4
    private const int TimestampTableLength = SectorSize;         // 1024 * 4
    private const int HeaderLength = LocationTableLength + TimestampTableLength;

    private const byte CompressionTypeGzip = 1;
    private const byte CompressionTypeZlib = 2;
    private const byte CompressionTypeNone = 3;

    [GeneratedRegex(@"^(region|entities)/r\.-?\d+\.-?\d+\.mca$")]
    private static partial Regex RegionOrEntitiesFileRegex();

    /// <summary>
    /// Strips the NoAI flag from every entity (mobs included) of the world data
    /// ZIP. Returns the original bytes when nothing had to change or when
    /// anything about the data could not be handled.
    /// </summary>
    public static byte[] StripNoAi(byte[] serverData, ILogger logger)
    {
        try
        {
            using var input = new MemoryStream(serverData);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);

            Dictionary<string, byte[]> entries = [];
            Dictionary<string, byte[]> strippedEntries = [];

            foreach (var entry in zip.Entries)
            {
                // An entry without a name is a directory entry.
                if (string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                using (var entryStream = entry.Open())
                using (var ms = new MemoryStream())
                {
                    entryStream.CopyTo(ms);
                    // Indexer, not Add: a repeated entry name is not a reason
                    // to fail the apply — the last one wins.
                    entries[entry.FullName] = ms.ToArray();
                }

                if (!RegionOrEntitiesFileRegex().IsMatch(entry.FullName))
                {
                    continue;
                }

                // Entities live in entities/*.mca; region chunk NBT of older
                // worlds carries an "Entities" list too, so both are processed.
                byte[]? stripped = StripNoAiFromRegion(entries[entry.FullName], logger);
                if (stripped is not null)
                {
                    strippedEntries[entry.FullName] = stripped;
                }
            }

            if (strippedEntries.Count == 0)
            {
                return serverData;
            }

            using var output = new MemoryStream();
            using (var newZip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                foreach (var (name, data) in entries)
                {
                    var newEntry = newZip.CreateEntry(name, CompressionLevel.Optimal);
                    using var entryStream = newEntry.Open();
                    entryStream.Write(strippedEntries.GetValueOrDefault(name) ?? data);
                }
            }

            logger.Information("Stripped NoAI from {Count} world data file(s) — Minecraft Earth mobs move on their own", strippedEntries.Count);
            return output.ToArray();
        }
        catch (Exception ex)
        {
            // Defensive by design: the apply must never fail because of this.
            logger.Warning(ex, "Could not strip NoAI from the buildplate mobs — applying the world data as-is");
            return serverData;
        }
    }

    /// <summary>
    /// Strips NoAI from every entity of one Anvil region/entities file.
    /// Returns the rewritten file, or null when nothing changed or the file
    /// could not be handled — then the original file is used as-is.
    /// </summary>
    private static byte[]? StripNoAiFromRegion(byte[] region, ILogger logger)
    {
        if (region.Length < HeaderLength)
        {
            return null;
        }

        // The in-memory record of one chunk: [compression type, payload...].
        // On disk it is prefixed with a big-endian length (counting the
        // compression-type byte, same as Anvil).
        List<(int ChunkIndex, byte[] Record, CompoundTag? Rewritten)> chunks = [];

        for (int chunkIndex = 0; chunkIndex < 1024; chunkIndex++)
        {
            uint location = BinaryPrimitives.ReadUInt32BigEndian(region.AsSpan(chunkIndex * 4, 4));
            int offsetSectors = (int)(location >> 8);
            if (offsetSectors == 0)
            {
                continue;
            }

            byte[]? record = ReadChunkRecord(region, offsetSectors);
            if (record is null)
            {
                logger.Debug("Ignoring unreadable chunk {ChunkIndex} of a world data region file", chunkIndex);
                continue;
            }

            CompoundTag? rewritten = null;
            if (TryParseChunk(record, out CompoundTag? root) && root is not null)
            {
                if (StripNoAiFromChunkRoot(root))
                {
                    rewritten = root;
                }
                // else: nothing to strip in this chunk — keep the original bytes.
            }
            else
            {
                logger.Debug("Ignoring unparsable chunk {ChunkIndex} of a world data region file", chunkIndex);
            }

            chunks.Add((chunkIndex, record, rewritten));
        }

        if (chunks.All(chunk => chunk.Rewritten is null))
        {
            return null;
        }

        // Rewrite the file compactly: fresh location table, the original
        // timestamps, chunks in chunk-index order (unchanged chunks verbatim).
        List<(int ChunkIndex, uint Timestamp, byte[] OnDiskRecord)> records = chunks
            .Select(chunk => (chunk.ChunkIndex, Timestamp: BinaryPrimitives.ReadUInt32BigEndian(region.AsSpan(TimestampTableLength + chunk.ChunkIndex * 4, 4)), OnDiskRecord: BuildOnDiskRecord(chunk.Rewritten is not null ? SerializeChunkRecord(chunk.Rewritten) : chunk.Record)))
            .ToList();

        using var output = new MemoryStream();
        Span<byte> header = stackalloc byte[HeaderLength];
        header.Clear();

        uint nextSector = HeaderLength / SectorSize;
        foreach (var (chunkIndex, timestamp, onDiskRecord) in records)
        {
            int sectorCount = (onDiskRecord.Length + SectorSize - 1) / SectorSize;

            BinaryPrimitives.WriteUInt32BigEndian(header[(chunkIndex * 4)..], (nextSector << 8) | (uint)sectorCount);
            BinaryPrimitives.WriteUInt32BigEndian(header[(TimestampTableLength + chunkIndex * 4)..], timestamp);
            nextSector += (uint)sectorCount;
        }

        output.Write(header);

        foreach (var (_, _, onDiskRecord) in records)
        {
            output.Write(onDiskRecord);
            int padding = (int)((SectorSize - onDiskRecord.Length % SectorSize) % SectorSize);
            output.Write(new byte[padding]);
        }

        return output.ToArray();
    }

    /// <summary>One chunk's in-memory record: [compression type, payload...].</summary>
    private static byte[]? ReadChunkRecord(byte[] region, int offsetSectors)
    {
        int position = offsetSectors * SectorSize;
        if (position + 5 > region.Length)
        {
            return null;
        }

        // The Anvil length field counts the compression-type byte too, so the
        // payload is one byte shorter (same read as RegionUtils.ReadRawChunkData).
        int length = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(position, 4)) - 1;
        if (length < 0 || position + 5 + length > region.Length)
        {
            return null;
        }

        byte compressionType = region[position + 4];

        using var payload = new MemoryStream(length);
        switch (compressionType)
        {
            case CompressionTypeGzip:
                {
                    using var gzip = new GZipStream(new MemoryStream(region, position + 5, length), CompressionMode.Decompress);
                    gzip.CopyTo(payload);
                }

                break;
            case CompressionTypeZlib:
                {
                    using var zlib = new ZLibStream(new MemoryStream(region, position + 5, length), CompressionMode.Decompress);
                    zlib.CopyTo(payload);
                }

                break;
            case CompressionTypeNone:
                payload.Write(region, position + 5, length);
                break;
            default:
                return null;
        }

        byte[] uncompressed = payload.ToArray();
        byte[] record = new byte[uncompressed.Length + 1];
        record[0] = compressionType;
        uncompressed.AsSpan().CopyTo(record.AsSpan(1));
        return record;
    }

    /// <summary>The on-disk chunk record: big-endian length (counting the compression byte) + the record.</summary>
    private static byte[] BuildOnDiskRecord(byte[] record)
    {
        byte[] onDisk = new byte[record.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(onDisk, record.Length);
        record.AsSpan().CopyTo(onDisk.AsSpan(4));
        return onDisk;
    }

    private static bool TryParseChunk(byte[] record, out CompoundTag? root)
    {
        try
        {
            using var payload = new MemoryStream(record, 1, record.Length - 1);
            using var reader = new TagReader(payload, FormatOptions.Java, false);
            root = reader.ReadTag<CompoundTag>();
            return root is not null;
        }
        catch (Exception)
        {
            root = null;
            return false;
        }
    }

    /// <summary>The chunk record re-serialized as zlib — a compression type every reader accepts.</summary>
    private static byte[] SerializeChunkRecord(CompoundTag root)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.SmallestSize, true))
        using (var writer = new TagWriter(zlib, FormatOptions.Java))
        {
            // An unnamed root compound: TagWriter does not write the type byte
            // for it, so write the compound header by hand (same workaround as
            // BuildplateRenderer's RegionUtils.WriteChunkNBT).
            zlib.WriteByte((byte)TagType.Compound);
            zlib.WriteByte(0);
            zlib.WriteByte(0);
            writer.WriteTag(root);
        }

        byte[] uncompressed = ms.ToArray();
        byte[] record = new byte[uncompressed.Length + 1];
        record[0] = CompressionTypeZlib;
        uncompressed.AsSpan().CopyTo(record.AsSpan(1));
        return record;
    }

    /// <summary>
    /// Strips NoAI from a chunk root's "Entities" list (entities .mca chunks and
    /// legacy region chunks both carry their entities there). Returns whether
    /// anything was removed.
    /// </summary>
    private static bool StripNoAiFromChunkRoot(CompoundTag root)
    {
        if (!root.TryGetValue<ListTag>("Entities", out ListTag? entities))
        {
            return false;
        }

        bool removed = false;
        foreach (Tag tag in entities)
        {
            if (tag is CompoundTag entity)
            {
                removed |= RemoveNoAi(entity);
            }
        }

        return removed;
    }

    private static bool RemoveNoAi(CompoundTag entity)
    {
        bool removed = false;

        // NoAI=0 is "AI on" — an unset flag. Removing it would be a pointless
        // mutation; only a frozen mob (NoAI=1) needs the tag gone.
        if (entity.TryGetValue<ByteTag>("NoAI", out ByteTag? noAi) && noAi.Value != 0)
        {
            removed = entity.Remove("NoAI");
        }

        // A mob riding another (a "Passengers" list) is a nested entity of
        // its own — it must not stay frozen either.
        if (entity.TryGetValue<ListTag>("Passengers", out ListTag? passengers))
        {
            foreach (Tag tag in passengers)
            {
                if (tag is CompoundTag passenger)
                {
                    removed |= RemoveNoAi(passenger);
                }
            }
        }

        return removed;
    }
}
