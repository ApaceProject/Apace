using System.Globalization;
using Serilog;
using SharpNBT;
using Apace.PreviewGenerator.BlockEntity;
using Apace.PreviewGenerator.NBT;
using Apace.PreviewGenerator.Registry;
using Apace.PreviewGenerator.Utils;

namespace Apace.PreviewGenerator;

internal sealed class Chunk
{
    public static Chunk? Read(CompoundTag chunkTag)
    {
        try
        {
            return new Chunk(chunkTag);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read chunk: {ex}");
            return null;
        }
    }

    public readonly int ChunkX;
    public readonly int ChunkZ;

    public readonly int[] Blocks = new int[16 * 256 * 16];
    public readonly NbtMap?[] BlockEntities = new NbtMap[16 * 256 * 16];

    private Chunk(CompoundTag chunkTag)
    {
        ChunkX = chunkTag.Get<IntTag>("xPos");
        ChunkZ = chunkTag.Get<IntTag>("zPos");

        var blockEntityMappings = new JavaBlocks.BedrockMapping.BlockEntityR?[16 * 256 * 16];
        var extraDatas = new JavaBlocks.BedrockMapping.ExtraDataR?[16 * 256 * 16];

        Array.Fill(Blocks, BedrockBlocks.AirId);
        Array.Fill(BlockEntities, null);
        Array.Fill(blockEntityMappings, null);
        Array.Fill(extraDatas, null);

        HashSet<string> alreadyNotifiedMissingBlocks = [];

        // Sections are matched by their Y coordinate, not by their list index:
        // fountain-converted original data carries 26 explicit sections
        // (Y -5..20 — the vanilla range plus one extra section at the bottom
        // for lighting, which is what the old positional index encoded), while
        // Creator Mod exports carry the vanilla 24 (Y -4..19) and omit
        // block_states in fully empty sections.
        Dictionary<int, CompoundTag> sections = [];
        foreach (Tag sectionTag in chunkTag.Get<ListTag>("sections"))
        {
            if (sectionTag is CompoundTag section && section.ContainsKey("Y"))
            {
                sections[section.Get<ByteTag>("Y").Value] = section;
            }
        }

        for (int subchunkY = 0; subchunkY < 16; subchunkY++)
        {
            CompoundTag? sectionTag = sections.GetValueOrDefault(subchunkY);

            // Vanilla omits block_states in sections without blocks — the
            // section is air (Blocks was pre-filled with air above).
            if (sectionTag is null || !sectionTag.ContainsKey("block_states"))
            {
                continue;
            }

            CompoundTag blockStatesTag = sectionTag.Get<CompoundTag>("block_states");

            ListTag paletteTag = blockStatesTag.Get<ListTag>("palette");
            List<string> javaPalette = new(paletteTag.Count);
            foreach (Tag paletteEntryTag in paletteTag)
            {
                javaPalette.Add(ReadPaletteEntry((CompoundTag)paletteEntryTag));
            }

            int[] javaBlocks;
            if (javaPalette.Count == 0)
            {
                throw new IOException("Chunk section has empty palette");
            }

            if (!blockStatesTag.ContainsKey("data"))
            {
                if (javaPalette.Count > 1)
                {
                    throw new IOException("Chunk section has palette with more than one entry and no data");
                }

                javaBlocks = new int[4096];
                Array.Fill(javaBlocks, 0);
            }
            else
            {
                javaBlocks = ReadBitArray(blockStatesTag.Get<LongArrayTag>("data"), javaPalette.Count);
            }

            for (int x = 0; x < 16; x++)
            {
                for (int y = 0; y < 16; y++)
                {
                    for (int z = 0; z < 16; z++)
                    {
                        string javaName = javaPalette[javaBlocks[(y * 16 + z) * 16 + x]];

                        JavaBlocks.BedrockMapping? bedrockMapping = JavaBlocks.GetBedrockMapping(javaName);
                        if (bedrockMapping is null)
                        {
                            if (alreadyNotifiedMissingBlocks.Add(javaName))
                            {
                                Log.Warning($"Chunk contained block with no mapping {javaName}");
                            }
                        }

                        // TODO: how to handle waterlogged blocks???
                        int bedrockId = bedrockMapping is not null ? bedrockMapping.Id : BedrockBlocks.AirId;
                        Blocks[(x * 256 + y + subchunkY * 16) * 16 + z] = bedrockId;

                        JavaBlocks.BedrockMapping.BlockEntityR? blockEntityMapping = bedrockMapping is not null && bedrockMapping.BlockEntity is not null ? bedrockMapping.BlockEntity : null;
                        NbtMap? bedrockBlockEntityData = blockEntityMapping is not null ? BlockEntityTranslator.TranslateBlockEntity(blockEntityMapping, null) : null;
                        if (bedrockBlockEntityData is not null)
                        {
                            bedrockBlockEntityData = bedrockBlockEntityData.ToBuilder().PutInt("x", x + ChunkX * 16).PutInt("y", y + subchunkY * 16).PutInt("z", z + ChunkZ * 16).PutBoolean("isMovable", false).Build();
                        }

                        BlockEntities[(x * 256 + y + subchunkY * 16) * 16 + z] = bedrockBlockEntityData;
                        blockEntityMappings[(x * 256 + y + subchunkY * 16) * 16 + z] = blockEntityMapping;

                        extraDatas[(x * 256 + y + subchunkY * 16) * 16 + z] = bedrockMapping?.ExtraData;
                    }
                }
            }
        }

        // Vanilla always writes block_entities, but a chunk without the tag is
        // not an error — it simply has no block entities.
        if (chunkTag.TryGetValue<ListTag>("block_entities", out ListTag? blockEntitiesTag))
        {
            foreach (Tag blockEntityTag in blockEntitiesTag)
            {
                var blockEntityCompoundTag = (CompoundTag)blockEntityTag;
                int x = GetChunkBlockOffset(blockEntityCompoundTag.Get<IntTag>("x").Value);
                int y = blockEntityCompoundTag.Get<IntTag>("y").Value;
                int z = GetChunkBlockOffset(blockEntityCompoundTag.Get<IntTag>("z").Value);
                string type = blockEntityCompoundTag.Get<StringTag>("id").Value;
                var blockEntityInfo = new BlockEntityInfo(x, y, z, BlockEntityType.FURNACE, blockEntityCompoundTag);    // TODO: use proper type (currently this doesn't matter for any of our translator implementations)

                JavaBlocks.BedrockMapping.BlockEntityR? blockEntityMapping = blockEntityMappings[(x * 256 + y) * 16 + z];
                if (blockEntityMapping is null)
                {
                    Log.Debug($"Ignoring block entity of type {type}");
                }

                NbtMap? bedrockBlockEntityData = blockEntityMapping is not null ? BlockEntityTranslator.TranslateBlockEntity(blockEntityMapping, blockEntityInfo) : null;
                if (bedrockBlockEntityData is not null)
                {
                    bedrockBlockEntityData = bedrockBlockEntityData.ToBuilder().PutInt("x", x + ChunkX * 16).PutInt("y", y).PutInt("z", z + ChunkZ * 16).PutBoolean("isMovable", false).Build();
                }

                BlockEntities[(x * 256 + y) * 16 + z] = bedrockBlockEntityData;
            }
        }
    }

    // TODO: this relies on the state tags in the block names in the Java blocks registry matching the actual server names/values and to be sorted in alphabetical order, should verify/ensure that this is the case
    private static string ReadPaletteEntry(CompoundTag paletteEntryTag)
    {
        string name = paletteEntryTag.Get<StringTag>("Name").Value;

        List<string> properties = [];
        if (paletteEntryTag.ContainsKey("Properties"))
        {
            foreach (Tag propertyTag in paletteEntryTag.Get<CompoundTag>("Properties"))
            {
                properties.Add(propertyTag.Name + "=" + TagValueToString(propertyTag));
            }
        }

        properties.Sort(string.Compare);

        if (properties.Count > 0)
        {
            name = name + "[" + string.Join(",", properties.ToArray()) + "]";
        }

        return name;
    }

    private static int[] ReadBitArray(LongArrayTag longArrayTag, int maxValue)
    {
        int[] @out = new int[4096];
        int outIndex = 0;

        long[] @in = longArrayTag;
        int inIndex = 0;
        int inSubIndex;

        int bits = 64;
        for (int bits1 = 4; bits1 <= 64; bits1++)
        {
            if (maxValue <= (1 << bits1))
            {
                bits = bits1;
                break;
            }
        }

        int valuesPerLong = 64 / bits;

        long currentIn = @in[inIndex++];
        inSubIndex = 0;
        while (outIndex < @out.Length)
        {
            if (inSubIndex >= valuesPerLong)
            {
                currentIn = @in[inIndex++];
                inSubIndex = 0;
            }

            long value = (currentIn >> (inSubIndex++ * bits)) & ((1 << bits) - 1);
            @out[outIndex++] = (int)value;
        }

        return @out;
    }

    private static int GetChunkBlockOffset(int pos)
        => pos >= 0 ? pos % 16 : 15 - ((-pos - 1) % 16);

    private static string TagValueToString(Tag tag)
        => tag switch
        {
            ByteTag @byte => @byte.IsBool ? @byte.Bool.ToString(CultureInfo.InvariantCulture) : @byte.Value.ToString(CultureInfo.InvariantCulture),
            DoubleTag @double => @double.Value.ToString(CultureInfo.InvariantCulture),
            FloatTag @float => @float.Value.ToString(CultureInfo.InvariantCulture),
            IntTag @int => @int.Value.ToString(CultureInfo.InvariantCulture),
            LongTag @long => @long.Value.ToString(CultureInfo.InvariantCulture),
            ShortTag @short => @short.Value.ToString(CultureInfo.InvariantCulture),
            StringTag @string => @string.Value,
            _ => throw new ArgumentException($"Unsuported tag type '{tag?.GetType().ToString() ?? "null"}'", nameof(tag)),
        };
}
