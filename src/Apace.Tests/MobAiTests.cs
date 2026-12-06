using Apace.Buildplate.Launcher;
using Serilog;
using SharpNBT;

namespace Apace.Tests;

// Minecraft Earth mobs must move on their own, whatever the .buildplate
// contains: a creator's NoAI (mobs frozen for the build session) is stripped
// from the world data before it is applied to the server. Defensive by
// contract: a failure applies the original data instead of failing the apply,
// and a world without NoAI is returned byte-identical (no rewrite at all).
public sealed class MobAiTests
{
    [Fact]
    public void StripsNoAiFromEntityRegionMobs()
    {
        var zombie = new CompoundTag(string.Empty);
        zombie.Add(new StringTag("id", "minecraft:zombie"));
        zombie.Add(new ListTag("Pos", TagType.Double));
        zombie.Add(new ByteTag("NoAI", 1));
        zombie.Add(new FloatTag("Health", 20.0f));

        var cow = new CompoundTag(string.Empty);
        cow.Add(new StringTag("id", "minecraft:cow"));
        cow.Add(new ListTag("Pos", TagType.Double));
        cow.Add(new ByteTag("NoAI", 0));

        byte[] serverData = BuildServerData([
            ("entities/r.0.0.mca", BuildEntitiesRegion((0, 0, [zombie, cow]))),
            ("region/r.0.0.mca", new byte[8192]),
            ("preview.png", [137, 80, 78, 71]),
            ("adventure.json", System.Text.Encoding.UTF8.GetBytes("""{"future":"entry"}""")),
        ]);

        byte[] stripped = MobAi.StripNoAi(serverData, Log.Logger);

        CompoundTag root = ReadEntitiesRoot(stripped, "entities/r.0.0.mca");
        var entities = (ListTag)root["Entities"];

        var strippedZombie = (CompoundTag)entities[0];
        Assert.False(strippedZombie.ContainsKey("NoAI"));
        Assert.Equal("minecraft:zombie", ((StringTag)strippedZombie["id"]).Value);
        Assert.Equal(20.0f, ((FloatTag)strippedZombie["Health"]).Value);

        // An entity without NoAI keeps all of its tags.
        var keptCow = (CompoundTag)entities[1];
        Assert.True(keptCow.TryGetValue<ByteTag>("NoAI", out var noAi) && noAi.Value == 0);

        // Unknown ZIP content survives byte-identical; the region file is carried over as-is.
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(stripped));
        Assert.Equal([137, 80, 78, 71], ReadEntry(zip, "preview.png"));
        Assert.Equal("""{"future":"entry"}""", System.Text.Encoding.UTF8.GetString(ReadEntry(zip, "adventure.json")));
        Assert.Equal(new byte[8192], ReadEntry(zip, "region/r.0.0.mca"));
    }

    [Fact]
    public void WorldWithoutNoAiIsReturnedUnchanged()
    {
        var chicken = new CompoundTag(string.Empty);
        chicken.Add(new StringTag("id", "minecraft:chicken"));

        byte[] serverData = BuildServerData([("entities/r.0.0.mca", BuildEntitiesRegion((0, 0, [chicken])))]);

        byte[] result = MobAi.StripNoAi(serverData, Log.Logger);

        Assert.Same(serverData, result);
    }

    [Fact]
    public void BrokenRegionDataIsPassedThrough()
    {
        byte[] serverData = BuildServerData([("entities/r.0.0.mca", [1, 2, 3, 4, 5])]);

        byte[] result = MobAi.StripNoAi(serverData, Log.Logger);

        Assert.Same(serverData, result);
    }

    [Fact]
    public void RidingPassengersLoseNoAiToo()
    {
        var passenger = new CompoundTag(string.Empty);
        passenger.Add(new StringTag("id", "minecraft:zombie"));
        passenger.Add(new ByteTag("NoAI", 1));

        var chicken = new CompoundTag(string.Empty);
        chicken.Add(new StringTag("id", "minecraft:chicken"));
        chicken.Add(new ListTag("Passengers", TagType.Compound, [passenger]));

        byte[] serverData = BuildServerData([("entities/r.0.0.mca", BuildEntitiesRegion((0, 0, [chicken])))]);
        byte[] stripped = MobAi.StripNoAi(serverData, Log.Logger);

        var root = ReadEntitiesRoot(stripped, "entities/r.0.0.mca");
        var entities = (ListTag)root["Entities"];
        var strippedChicken = (CompoundTag)entities[0];
        var strippedPassenger = (CompoundTag)((ListTag)strippedChicken["Passengers"])[0];
        Assert.False(strippedPassenger.ContainsKey("NoAI"));
    }

    // ── Instance.SafeWorldEntryPath: unknown entries may not break the apply ──

    [Fact]
    public void WorldEntryPathsStayInsideTheWorldDirectory()
    {
        var worldDir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "apace-mobai-" + Guid.NewGuid().ToString("N")));

        Assert.Equal(
            Path.Combine(worldDir.FullName, "region", "r.0.0.mca"),
            Instance.SafeWorldEntryPath(worldDir, "region/r.0.0.mca"));
        Assert.Equal(
            Path.Combine(worldDir.FullName, "extra", "junk.txt"),
            Instance.SafeWorldEntryPath(worldDir, @"extra\junk.txt"));

        // zip slip and non-files are refused — the apply must not crash on them
        Assert.Null(Instance.SafeWorldEntryPath(worldDir, "../outside.txt"));
        Assert.Null(Instance.SafeWorldEntryPath(worldDir, "/etc/passwd"));
        Assert.Null(Instance.SafeWorldEntryPath(worldDir, "."));
    }

    // ── helpers ──

    private static byte[] BuildServerData(params (string Name, byte[] Data)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (name, data) in entries)
            {
                var entry = zip.CreateEntry(name);
                using var entryStream = entry.Open();
                entryStream.Write(data);
            }
        }

        stream.Position = 0;
        return stream.ToArray();
    }

    private static byte[] ReadEntry(System.IO.Compression.ZipArchive zip, string name)
    {
        using var ms = new MemoryStream();
        using var entryStream = zip.GetEntry(name)!.Open();
        entryStream.CopyTo(ms);
        return ms.ToArray();
    }

    private static CompoundTag ReadEntitiesRoot(byte[] serverData, string entryName)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(serverData));
        byte[] region = ReadEntry(zip, entryName);
        return ParseEntitiesRegion(region);
    }

    private static CompoundTag ParseEntitiesRegion(byte[] region)
    {
        // Chunk 0 is at sector 2 (after the two header sectors).
        int position = 2 * 4096;
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(position, 4)) - 1;
        Assert.Equal(2, region[position + 4]); // zlib

        using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(region, position + 5, length), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new TagReader(zlib, FormatOptions.Java, false);
        return reader.ReadTag<CompoundTag>();
    }

    private static byte[] BuildEntitiesRegion(params (int ChunkX, int ChunkZ, CompoundTag[] Entities)[] chunks)
    {
        var region = new MemoryStream();
        region.Write(new byte[8192]); // location + timestamp tables

        Span<byte> recordHeader = stackalloc byte[5];

        foreach (var (chunkX, chunkZ, chunkEntities) in chunks)
        {
            var root = new CompoundTag(string.Empty);
            root.Add(new ListTag("Entities", TagType.Compound, chunkEntities));
            root.Add(new IntArrayTag("Position", [chunkX, chunkZ]));

            byte[] compressed = ZlibSerializeChunkNBT(root);
            int sector = (int)(region.Length / 4096);
            int sectorCount = (5 + compressed.Length + 4095) / 4096;

            region.Seek(sector * 4096, SeekOrigin.Begin);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(recordHeader, compressed.Length + 1);
            recordHeader[4] = 2; // zlib
            region.Write(recordHeader);
            region.Write(compressed);
            region.Write(new byte[(sector + sectorCount) * 4096 - (int)region.Position]);

            int chunkIndex = (chunkZ & 31) << 5 | chunkX & 31;
            Span<byte> location = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(location, (uint)(sector << 8 | sectorCount));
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
        using (var zlib = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.SmallestSize, true))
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
}
