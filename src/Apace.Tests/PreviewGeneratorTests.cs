using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Apace.Buildplate.Model;
using Apace.PreviewGenerator;
using Apace.PreviewGenerator.Registry;
using Serilog;
using SharpNBT;

namespace Apace.Tests;

// Regression tests for buildplate preview generation ("preview" event-bus
// request) against the two server-data shapes the panel receives:
//
// - Creator-Mod .buildplate exports: sparse Anvil region files (only the
//   plate's chunks -1..0 exist — the world around the plate is void), vanilla
//   chunk NBT (24 sections Y -4..19, block_states only in sections that hold
//   blocks) and extra ZIP entries (preview.png) allowed by the format, and
// - original fountain data: every chunk of the radius-2 area present, 26
//   explicit sections (Y -5..20) each with block_states.
//
// The preview generator used to throw IOException "Invalid compression type 0"
// on the sparse exports: a missing chunk resolved to a zero offset, and the
// reader then interpreted the region header as a chunk record.
public sealed class PreviewGeneratorTests
{
    private const byte CompressionTypeZlib = 2;

    private static readonly (int ChunkX, int ChunkZ)[] PlateChunks = [(-1, -1), (-1, 0), (0, -1), (0, 0)];

    [Fact]
    public void MissingChunksInCreatorModExportAreNullNotAnError()
    {
        // A Creator-Mod region file holds a single chunk (the plate's), so the
        // neighbours and the other region files' entries are missing entirely.
        using var zip = BuildServerDataZip(new Dictionary<string, byte[]>
        {
            ["region/r.0.0.mca"] = BuildRegion((0, 0, VanillaVoidPlateChunk(0, 0))),
        });

        var serverDataZip = ServerDataZip.Read(zip);

        Assert.NotNull(serverDataZip.GetChunkNBT(0, 0));

        // Chunks the plate does not cover — in a region entry that exists.
        Assert.Null(serverDataZip.GetChunkNBT(1, 0));
        Assert.Null(serverDataZip.GetChunkNBT(0, 1));
        Assert.Null(serverDataZip.GetChunkNBT(1, 1));

        // Region entry itself missing.
        Assert.Null(serverDataZip.GetChunkNBT(-2, -2));
    }

    [Fact]
    public async Task CreatorModExportGeneratesAPreview()
    {
        using var staticData = PreviewStaticData();

        Dictionary<string, byte[]> entries = [];
        foreach (var (chunkX, chunkZ) in PlateChunks)
        {
            entries[$"region/r.{chunkX >> 5}.{chunkZ >> 5}.mca"] = BuildRegion((chunkX, chunkZ, VanillaVoidPlateChunk(chunkX, chunkZ)));
            entries[$"entities/r.{chunkX >> 5}.{chunkZ >> 5}.mca"] = new byte[8192];
        }

        // The format allows extra entries; the world-data loader drops them.
        entries["preview.png"] = [137, 80, 78, 71, 13, 10, 26, 10];

        string preview = await GeneratePreviewAsync(entries, staticData.Root);

        // All four plate chunks contribute their ground section (Y=0) to the preview.
        Assert.Equal(PlateChunks.Length, CountOccurrences(preview, "minecraft:grass_block"));
    }

    [Fact]
    public async Task OriginalServerDataStillGeneratesAPreview()
    {
        using var staticData = PreviewStaticData();

        // Original fountain data: every chunk of the radius-2 area is present,
        // with 26 explicit sections Y -5..20 (one extra below the vanilla range
        // for bottommost lighting) — this must keep parsing exactly as before.
        Dictionary<string, byte[]> entries = [];
        Dictionary<(int RegionX, int RegionZ), List<(int ChunkX, int ChunkZ, CompoundTag Nbt)>> chunksPerRegion = [];
        for (int chunkX = -2; chunkX < 2; chunkX++)
        {
            for (int chunkZ = -2; chunkZ < 2; chunkZ++)
            {
                var region = (RegionX: chunkX >> 5, RegionZ: chunkZ >> 5);
                if (!chunksPerRegion.TryGetValue(region, out var list))
                {
                    chunksPerRegion[region] = list = [];
                }

                list.Add((chunkX, chunkZ, FountainPlateChunk(chunkX, chunkZ)));
            }
        }

        foreach (var ((regionX, regionZ), chunks) in chunksPerRegion)
        {
            entries[$"region/r.{regionX}.{regionZ}.mca"] = BuildRegion([.. chunks]);
            entries[$"entities/r.{regionX}.{regionZ}.mca"] = new byte[8192];
        }

        string preview = await GeneratePreviewAsync(entries, staticData.Root);

        // All 16 chunks contribute their stone sections (Y=1 and Y=2).
        Assert.Equal(32, CountOccurrences(preview, "minecraft:stone"));
        // The sections below/above the plate are plain air — no subchunks.
        Assert.DoesNotContain("fountain:solid_air", preview);
    }

    private static async Task<string> GeneratePreviewAsync(Dictionary<string, byte[]> entries, string staticDataRoot)
    {
        BedrockBlocks.Initialize(staticDataRoot);
        JavaBlocks.Initialize(staticDataRoot);

        using var zip = BuildWorldFileZip(entries);
        WorldData? worldData = await WorldData.LoadFromZipAsync(zip, Log.Logger);
        Assert.NotNull(worldData);

        using var serverDataStream = new MemoryStream(worldData.ServerData);
        return Apace.PreviewGenerator.Generator.Generate(serverDataStream);
    }

    // A vanilla 1.20.4 serialized chunk of the mod's void plate world: 24
    // sections Y -4..19, block_states only in sections that hold blocks (the
    // plate ground sits in section Y=0), plus an empty block_entities list.
    private static CompoundTag VanillaVoidPlateChunk(int chunkX, int chunkZ)
        => BuildChunk(chunkX, chunkZ, -4, 19, y => y == 0 ? "minecraft:grass_block" : null);

    // A fountain-converted chunk of the original server data: 26 explicit
    // sections Y -5..20, every one with block_states (plate content in Y=1..2,
    // air inside Y=0..15, solid air below Y=0 and above Y=15 — the vanilla
    // range plus one lighting section at the bottom).
    private static CompoundTag FountainPlateChunk(int chunkX, int chunkZ)
        => BuildChunk(chunkX, chunkZ, -5, 20, y => y switch
        {
            1 or 2 => "minecraft:stone",
            < 0 or > 15 => "fountain:solid_air",
            _ => "minecraft:air",
        });

#pragma warning disable IDE0028 // SharpNBT tags take ctor arguments — collection expressions do not apply
    private static CompoundTag BuildChunk(int chunkX, int chunkZ, int minY, int maxY, Func<int, string?> blockName)
    {
        var sections = new ListTag("sections", TagType.Compound);
        for (int y = minY; y <= maxY; y++)
        {
            var section = new CompoundTag(string.Empty);
            section.Add(new ByteTag("Y", (byte)y));

            string? name = blockName(y);
            if (name is not null)
            {
                var palette = new ListTag("palette", TagType.Compound);
                var entry = new CompoundTag(string.Empty);
                entry.Add(new StringTag("Name", name));
                palette.Add(entry);

                var blockStates = new CompoundTag("block_states");
                blockStates.Add(palette);
                section.Add(blockStates);
            }

            var biomes = new CompoundTag("biomes");
            var biomePalette = new ListTag("palette", TagType.String);
            biomePalette.Add(new StringTag(string.Empty, "minecraft:the_void"));
            biomes.Add(biomePalette);
            section.Add(biomes);

            sections.Add(section);
        }

        var chunk = new CompoundTag(string.Empty);
        chunk.Add(new IntTag("xPos", chunkX));
        chunk.Add(new IntTag("zPos", chunkZ));
        chunk.Add(new StringTag("Status", "minecraft:full"));
        chunk.Add(sections);
        chunk.Add(new ListTag("block_entities", TagType.Compound));
        return chunk;
    }
#pragma warning restore IDE0028 // SharpNBT tags take ctor arguments — collection expressions do not apply

    /// <summary>Writes a valid Anvil region file holding the given chunks.</summary>
    private static byte[] BuildRegion(params (int ChunkX, int ChunkZ, CompoundTag Nbt)[] chunks)
    {
        var region = new MemoryStream();
        region.Write(new byte[8192]); // location + timestamp tables

        Span<byte> recordHeader = stackalloc byte[5];
        Span<byte> location = stackalloc byte[4];

        foreach (var (chunkX, chunkZ, nbt) in chunks)
        {
            byte[] compressed = ZlibSerializeChunkNBT(nbt);
            int sector = (int)(region.Length / 4096);
            int sectorCount = (5 + compressed.Length + 4095) / 4096;

            region.Seek(sector * 4096, SeekOrigin.Begin);
            BinaryPrimitives.WriteInt32BigEndian(recordHeader, compressed.Length + 1);
            recordHeader[4] = CompressionTypeZlib;
            region.Write(recordHeader);
            region.Write(compressed);
            region.Write(new byte[(sector + sectorCount) * 4096 - (int)region.Position]);

            int chunkIndex = (chunkZ & 31) << 5 | chunkX & 31;
            BinaryPrimitives.WriteInt32BigEndian(location, sector << 8 | sectorCount);
            region.Seek(chunkIndex * 4, SeekOrigin.Begin);
            region.Write(location);
            region.Seek(0, SeekOrigin.End);
        }

        return region.ToArray();
    }

    /// <summary>The chunk NBT, zlib-compressed — the Anvil chunk record payload.</summary>
    private static byte[] ZlibSerializeChunkNBT(CompoundTag chunkNbt)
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
            writer.WriteTag(chunkNbt);
        }

        return ms.ToArray();
    }

    /// <summary>The .buildplate/.zip world file: entries plus metadata, repacked by the importer.</summary>
    private static MemoryStream BuildWorldFileZip(Dictionary<string, byte[]> entries)
    {
        entries["buildplate_metadata.json"] = Encoding.UTF8.GetBytes("""{"version":1,"size":16,"offset":10,"night":false}""");
        return BuildServerDataZip(entries);
    }

    private static MemoryStream BuildServerDataZip(Dictionary<string, byte[]> entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (name, data) in entries)
            {
                var entry = zip.CreateEntry(name);
                using var entryStream = entry.Open();
                entryStream.Write(data);
            }
        }

        stream.Position = 0;
        return stream;
    }

    // The preview generator's block registries are static — a fixed, shared
    // fixture keeps every test in this class consistent with one initialization.
    private static TempStaticData PreviewStaticData()
    {
        var staticData = new TempStaticData();
        staticData.Write("registry/blocks_bedrock.json", """
            [
                {"id":0,"name":"minecraft:air","state":{}},
                {"id":1,"name":"minecraft:stone","state":{}},
                {"id":2,"name":"minecraft:grass_block","state":{}}
            ]
            """);
        staticData.Write("registry/blocks_java.json", """
            [
                {"id":0,"name":"minecraft:air","bedrock":{"name":"minecraft:air"}},
                {"id":1,"name":"minecraft:stone","bedrock":{"name":"minecraft:stone"}},
                {"id":8,"name":"minecraft:grass_block","bedrock":{"name":"minecraft:grass_block"}}
            ]
            """);
        staticData.Write("registry/blocks_java_nonvanilla.json", "[]");
        return staticData;
    }

    private static int CountOccurrences(string haystack, string needle)
        => haystack.Split(needle).Length - 1;
}
