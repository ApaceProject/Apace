using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SharpNBT;

namespace Apace.BuildplateImporter;

public static class WorldBlocks
{
    private const int SectorSize = 4096;
    private const string Air = "minecraft:air";

    public static bool SameFiles(byte[] serverDataA, byte[] serverDataB)
    {
        foreach (string folder in new[] { "region/", "entities/" })
        {
            var filesA = ReadRegionFiles(serverDataA, folder);
            var filesB = ReadRegionFiles(serverDataB, folder);
            if (filesA.Count != filesB.Count || filesA.Any(file => !filesB.TryGetValue(file.Key, out var other) || !file.Value.AsSpan().SequenceEqual(other)))
            {
                return false;
            }
        }

        return true;
    }

    public static bool SameBlocks(byte[] serverDataA, byte[] serverDataB)
        => Compare(serverDataA, serverDataB, false);

    public static bool OnlySettled(byte[] original, byte[] copy)
        => Compare(original, copy, true);

    private static bool Compare(byte[] original, byte[] copy, bool allowSettling)
    {
        var regionsA = ReadRegionFiles(original, "region/");
        var regionsB = ReadRegionFiles(copy, "region/");
        Dictionary<string, int> fallen = new(StringComparer.Ordinal);

        foreach (string name in regionsA.Keys.Union(regionsB.Keys))
        {
            byte[] regionA = regionsA.GetValueOrDefault(name) ?? [];
            byte[] regionB = regionsB.GetValueOrDefault(name) ?? [];
            if (regionA.AsSpan().SequenceEqual(regionB))
            {
                continue;
            }

            for (int index = 0; index < 1024; index++)
            {
                if (!SameChunk(ReadChunk(regionA, index), ReadChunk(regionB, index), allowSettling, fallen))
                {
                    return false;
                }
            }
        }

        return fallen.Values.All(count => count == 0) && SameEntities(original, copy);
    }

    private static bool SameEntities(byte[] original, byte[] copy)
    {
        var entitiesA = CountEntities(ReadRegionFiles(original, "entities/"));
        var entitiesB = CountEntities(ReadRegionFiles(copy, "entities/"));
        return entitiesA.Count == entitiesB.Count && entitiesA.All(entry => entitiesB.GetValueOrDefault(entry.Key) == entry.Value);
    }

    private static Dictionary<string, int> CountEntities(Dictionary<string, byte[]> regions)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (byte[] region in regions.Values)
        {
            for (int index = 0; index < 1024; index++)
            {
                var chunk = ReadChunk(region, index);
                if (chunk is null || !chunk.ContainsKey("Entities"))
                {
                    continue;
                }

                foreach (Tag entityTag in chunk.Get<ListTag>("Entities"))
                {
                    var entity = (CompoundTag)entityTag;
                    string id = entity.ContainsKey("id") ? entity.Get<StringTag>("id").Value : "";
                    counts[id] = counts.GetValueOrDefault(id) + 1;
                }
            }
        }

        return counts;
    }

    private static Dictionary<string, byte[]> ReadRegionFiles(byte[] serverData, string folder)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        using var archive = new ZipArchive(new MemoryStream(serverData), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.StartsWith(folder, StringComparison.Ordinal) || !entry.FullName.EndsWith(".mca", StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            files[entry.FullName] = ms.ToArray();
        }

        return files;
    }

    private static CompoundTag? ReadChunk(byte[] region, int index)
    {
        if (region.Length < SectorSize * 2)
        {
            return null;
        }

        uint location = BinaryPrimitives.ReadUInt32BigEndian(region.AsSpan(index * 4, 4));
        int offset = (int)(location >> 8) * SectorSize;
        if (offset == 0 || offset + 5 > region.Length)
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(offset, 4));
        byte compression = region[offset + 4];
        var compressed = new MemoryStream(region, offset + 5, length - 1, false);

        Stream stream = compression switch
        {
            1 => new GZipStream(compressed, CompressionMode.Decompress),
            2 => new ZLibStream(compressed, CompressionMode.Decompress),
            3 => compressed,
            _ => throw new InvalidDataException($"Unknown chunk compression {compression}"),
        };

        using (stream)
        using (var reader = new TagReader(stream, FormatOptions.Java, false))
        {
            return reader.ReadTag<CompoundTag>();
        }
    }

    private static bool SameChunk(CompoundTag? chunkA, CompoundTag? chunkB, bool allowSettling, Dictionary<string, int> fallen)
    {
        var sectionsA = ReadSections(chunkA);
        var sectionsB = ReadSections(chunkB);

        foreach (int y in sectionsA.Keys.Union(sectionsB.Keys))
        {
            string[]? blocksA = sectionsA.GetValueOrDefault(y);
            string[]? blocksB = sectionsB.GetValueOrDefault(y);
            for (int i = 0; i < 4096; i++)
            {
                string before = blocksA?[i] ?? Air;
                string after = blocksB?[i] ?? Air;
                if (!string.Equals(before, after, StringComparison.Ordinal) && !(allowSettling && Settled(BlockName(before), BlockName(after), fallen)))
                {
                    return false;
                }
            }
        }

        return ContainerContents(chunkA).SetEquals(ContainerContents(chunkB));
    }

    private static bool Settled(string before, string after, Dictionary<string, int> fallen)
    {
        if (before == after)
        {
            return true;
        }

        bool openBefore = before == Air || IsFluid(before);
        bool openAfter = after == Air || IsFluid(after);
        if (openBefore && openAfter)
        {
            return true;
        }

        if (before is "minecraft:dirt" or "minecraft:grass_block" && after is "minecraft:dirt" or "minecraft:grass_block")
        {
            return true;
        }

        if (IsFalling(before) && openAfter)
        {
            fallen[before] = fallen.GetValueOrDefault(before) - 1;
            return true;
        }

        if (openBefore && IsFalling(after))
        {
            fallen[after] = fallen.GetValueOrDefault(after) + 1;
            return true;
        }

        return false;
    }

    private static string BlockName(string block)
    {
        int bracket = block.IndexOf('[');
        return bracket < 0 ? block : block[..bracket];
    }

    private static bool IsFluid(string name)
        => name is "minecraft:water" or "minecraft:lava";

    private static bool IsFalling(string name)
        => name is "minecraft:sand" or "minecraft:red_sand" or "minecraft:gravel" || name.EndsWith("_concrete_powder", StringComparison.Ordinal);

    private static Dictionary<int, string[]> ReadSections(CompoundTag? chunk)
    {
        Dictionary<int, string[]> sections = [];
        if (chunk is null || !chunk.ContainsKey("sections"))
        {
            return sections;
        }

        foreach (Tag sectionTag in chunk.Get<ListTag>("sections"))
        {
            var section = (CompoundTag)sectionTag;
            if (!section.ContainsKey("block_states"))
            {
                continue;
            }

            var blockStates = section.Get<CompoundTag>("block_states");
            var palette = blockStates.Get<ListTag>("palette").Select(entry => PaletteEntry((CompoundTag)entry)).ToArray();
            if (palette.Length == 1 && palette[0] == Air)
            {
                continue;
            }

            string[] blocks = new string[4096];
            if (palette.Length == 1 || !blockStates.ContainsKey("data"))
            {
                Array.Fill(blocks, palette[0]);
            }
            else
            {
                long[] data = blockStates.Get<LongArrayTag>("data");
                int bits = Math.Max(4, 32 - int.LeadingZeroCount(palette.Length - 1));
                int perLong = 64 / bits;
                long mask = (1L << bits) - 1;
                for (int i = 0; i < 4096; i++)
                {
                    int paletteIndex = (int)((data[i / perLong] >>> (i % perLong * bits)) & mask);
                    blocks[i] = paletteIndex < palette.Length ? palette[paletteIndex] : Air;
                }
            }

            sections[section.Get<ByteTag>("Y").Value] = blocks;
        }

        return sections;
    }

    private static string PaletteEntry(CompoundTag entry)
    {
        string name = entry.Get<StringTag>("Name").Value;
        if (!entry.ContainsKey("Properties"))
        {
            return name;
        }

        List<string> properties = [];
        foreach (Tag property in entry.Get<CompoundTag>("Properties"))
        {
            properties.Add($"{property.Name}={(property is StringTag text ? text.Value : property.ToString())}");
        }

        properties.Sort(StringComparer.Ordinal);
        return $"{name}[{string.Join(',', properties)}]";
    }

    private static HashSet<string> ContainerContents(CompoundTag? chunk)
    {
        HashSet<string> contents = new(StringComparer.Ordinal);
        if (chunk is null || !chunk.ContainsKey("block_entities"))
        {
            return contents;
        }

        foreach (Tag entityTag in chunk.Get<ListTag>("block_entities"))
        {
            var entity = (CompoundTag)entityTag;
            if (!entity.ContainsKey("Items"))
            {
                continue;
            }

            var items = entity.Get<ListTag>("Items");
            if (items.Count == 0)
            {
                continue;
            }

            var text = new StringBuilder();
            text.Append(entity.Get<IntTag>("x").Value).Append(',').Append(entity.Get<IntTag>("y").Value).Append(',').Append(entity.Get<IntTag>("z").Value).Append(':');
            text.Append(items.Stringify(true));
            contents.Add(text.ToString());
        }

        return contents;
    }
}
