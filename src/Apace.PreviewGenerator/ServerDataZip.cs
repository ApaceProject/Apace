using SharpNBT;
using System.IO.Compression;
using Apace.Common.Utils;

namespace Apace.PreviewGenerator;

internal sealed class ServerDataZip
{
    public static ServerDataZip Read(Stream inputStream)
        => new ServerDataZip(inputStream);

    private readonly Dictionary<string, byte[]> _files = [];

    private ServerDataZip(Stream inputStream)
    {
        using var archive = new ZipArchive(inputStream);

        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory)
            {
                continue;
            }

            using (Stream entryStream = entry.Open())
            using (var ms = new MemoryStream())
            {
                entryStream.CopyTo(ms);

                // Indexer, not Add: a repeated entry name in the ZIP is not a
                // reason to fail the whole preview — the last one wins.
                _files[entry.FullName] = ms.ToArray();
            }
        }
    }

    public CompoundTag? GetChunkNBT(int x, int z)
    {
        int regionX = x >> 5;
        int regionZ = z >> 5;
        int chunkX = x & 31;
        int chunkZ = z & 31;
        int chunkIndex = (chunkZ << 5) | chunkX;

        if (!_files.TryGetValue($"region/r.{regionX}.{regionZ}.mca", out byte[]? regionFile))
        {
            return null;
        }

        using var ms = new MemoryStream(regionFile);
        using var reader = new BinaryReader(ms);

        ms.Seek(chunkIndex * 4, SeekOrigin.Begin);
        int offset = (int)(reader.ReadUInt32BE() >> 8);

        // A zero offset means the chunk is not stored in this region file.
        // Creator Mod exports are sparse — the plate lives in a void world, so
        // only the plate's chunks exist and everything around it is missing.
        // That is not an error; the caller simply skips the chunk (nothing to
        // preview outside the plate).
        if (offset == 0)
        {
            return null;
        }

        ms.Seek(offset * 4096, SeekOrigin.Begin);

        int length = (int)reader.ReadUInt32BE();

        if (length == 0)
        {
            // Sector allocated, but the chunk stream is missing.
            return null;
        }

        byte compressionType = reader.ReadByte();
        // The Anvil length field counts the compression-type byte too, so the
        // payload is one byte shorter (same read as BuildplateRenderer's
        // RegionUtils.ReadRawChunkData).
        byte[] compressed = new byte[length - 1];
        ms.Read(compressed);
        byte[] uncompressed;
        switch (compressionType)
        {
            case 1:
                {
                    using var gZipStream = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress, false);
                    using var resultStream = new MemoryStream();
                    gZipStream.CopyTo(resultStream);
                    uncompressed = resultStream.ToArray();
                }

                break;
            case 2:
                {
                    using var deflateStream = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress, false);
                    using var resultStream = new MemoryStream();
                    deflateStream.CopyTo(resultStream);
                    uncompressed = resultStream.ToArray();
                }

                break;
            case 3:
                {
                    uncompressed = compressed;
                    break;
                }
            default:
                throw new IOException($"Invalid compression type {compressionType}");
        }

        using (var tagStream = new MemoryStream(uncompressed))
        using (var tagReader = new TagReader(tagStream, FormatOptions.Java, false))
        {
            CompoundTag tag = tagReader.ReadTag<CompoundTag>();

            return tag;
        }
    }
}
