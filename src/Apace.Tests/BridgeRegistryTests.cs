// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Apace.ContentUpdate;

namespace Apace.Tests;

/// <summary>
/// Fixture tests for the bridge registry patcher: a buildplate definition
/// mob gains its entities.json row with the next unclaimed rid (max 5065 +
/// 1, continuing the block the shipped registry allocates the genoa
/// entities in), a tappable-only mob stays out, ignored Java blockstates
/// become name substitutions for every state of the mapped block, unknown
/// Java block ids fail loudly, the jar repack backs the original up once,
/// patches only the two embedded registry entries (every other entry stays
/// byte-identical) and re-running changes nothing, and the C# side
/// registry copies are kept in sync.
/// </summary>
public sealed class BridgeRegistryTests : IDisposable
{
    private readonly string _dir;

    public BridgeRegistryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"apace-bridgeregistry-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
        }
    }

    // the shipped entities.json shape: small vanilla rids, the degenerate
    // bid values the real file contains (":"), and Earth's own genoa
    // entities in the 5000+ block it allocates custom identifiers in
    // (max rid 5065 = genoa:genoa_slime, the last row of the real file)
    private const string EntitiesFixture = """
        [
          {
            "id": "minecraft:chicken",
            "bid": "minecraft:chicken",
            "rid": 10,
            "summonable": true,
            "hasSpawnEgg": true
          },
          {
            "id": "minecraft:cow",
            "bid": ":",
            "rid": 11,
            "summonable": true,
            "hasSpawnEgg": true
          },
          {
            "id": "minecraft:pig",
            "bid": "minecraft:pig",
            "rid": 12,
            "summonable": true,
            "hasSpawnEgg": true
          },
          {
            "id": "minecraft:zombie",
            "bid": "minecraft:zombie",
            "rid": 32,
            "summonable": true,
            "hasSpawnEgg": true
          },
          {
            "id": "genoa:mud_pig",
            "bid": "minecraft:pig",
            "rid": 5000,
            "summonable": true,
            "hasSpawnEgg": true
          },
          {
            "id": "genoa:genoa_slime",
            "bid": "minecraft:slime",
            "rid": 5065,
            "summonable": true,
            "hasSpawnEgg": true
          }
        ]
        """;

    // the shipped blocks_java.json shape: a flat per-blockstate array whose
    // names carry the state suffix, post-1.16 blocks marked "ignore": true,
    // and a row that already carries a real mapping
    private const string BlocksFixture = """
        [{"name":"minecraft:cherry_planks","id":20001,"bedrock":{"ignore":true}},{"name":"minecraft:cherry_log[axis=x]","id":20002,"bedrock":{"ignore":true}},{"name":"minecraft:cherry_log[axis=y]","id":20003,"bedrock":{"ignore":true}},{"name":"minecraft:cherry_log[axis=z]","id":20004,"bedrock":{"ignore":true}},{"name":"minecraft:cherry_sapling[stage=0]","id":20005,"bedrock":{"ignore":true}},{"name":"minecraft:stone","id":100,"bedrock":{"name":"minecraft:stone"}}]
        """;

    // the same rows in the 2-space indented layout the C# side copies
    // (src/Apace.Buildplate/registry) use, unlike the jar's compact one
    private const string IndentedBlocksFixture = """
        [
          {
            "name": "minecraft:cherry_planks",
            "id": 20001,
            "bedrock": {
              "ignore": true
            }
          },
          {
            "name": "minecraft:cherry_log[axis=x]",
            "id": 20002,
            "bedrock": {
              "ignore": true
            }
          },
          {
            "name": "minecraft:cherry_log[axis=y]",
            "id": 20003,
            "bedrock": {
              "ignore": true
            }
          },
          {
            "name": "minecraft:cherry_log[axis=z]",
            "id": 20004,
            "bedrock": {
              "ignore": true
            }
          },
          {
            "name": "minecraft:cherry_sapling[stage=0]",
            "id": 20005,
            "bedrock": {
              "ignore": true
            }
          },
          {
            "name": "minecraft:stone",
            "id": 100,
            "bedrock": {
              "name": "minecraft:stone"
            }
          }
        ]
        """;

    private static ContentDefinition TestDefinition() => new()
    {
        Mobs =
        [
            new MobDefinition
            {
                Id = "sniffer",
                Buildplate = true,
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = ["e5a9653f-62bf-1782-cc4c-4deafd4ab098"], Chance = 100 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { "e5a9653f-62bf-1782-cc4c-4deafd4ab098", new TappableItemCount(1, 1) },
                    },
                },
            },
            // tappable-only: a map mob, never registered with the bridge
            new MobDefinition
            {
                Id = "fancy_chicken",
                Tappable = new TappableDefinition
                {
                    DropSets = [new TappableDropSet { Items = ["b99f2db1-bb67-0fca-6f3b-85cccda6bfe9"], Chance = 100 }],
                    ItemCounts = new Dictionary<string, TappableItemCount>
                    {
                        { "b99f2db1-bb67-0fca-6f3b-85cccda6bfe9", new TappableItemCount(1, 2) },
                    },
                },
            },
        ],
        BlockMappings =
        [
            new BlockMappingDefinition { Java = "minecraft:cherry_planks", Bedrock = "minecraft:oak_planks" },
            new BlockMappingDefinition { Java = "minecraft:cherry_log", Bedrock = "minecraft:oak_log" },
        ],
    };

    /// <summary>
    /// The buildplate mob gains its row - identifier minecraft:&lt;id&gt;,
    /// bid the same identifier, the next unclaimed rid (max + 1, exactly
    /// how the real registry allocated the genoa entities past 5000),
    /// summonable and with a spawn egg - while the tappable-only mob never
    /// appears. The output is byte-identical on re-runs, both over the
    /// original fixture and over already-patched JSON.
    /// </summary>
    [Fact]
    public void BuildplateMobGainsItsEntityRowDeterministically()
    {
        ContentDefinition definition = TestDefinition();

        string patched = BridgeRegistryPatcher.PatchEntities(EntitiesFixture, definition.Mobs);

        // the shipped file format: 2-space indented, rid-sorted, trailing
        // newline; the new row lands above every existing rid
        Assert.EndsWith("]\n", patched);
        JsonArray entities = (JsonArray)JsonNode.Parse(patched)!;
        Assert.Equal(7, entities.Count);

        JsonNode? sniffer = entities.FirstOrDefault(row => row!["id"]!.GetValue<string>() == "minecraft:sniffer");
        Assert.NotNull(sniffer);
        Assert.Equal("minecraft:sniffer", sniffer!["bid"]!.GetValue<string>());
        Assert.Equal(5066, sniffer!["rid"]!.GetValue<int>());
        Assert.True(sniffer!["summonable"]!.GetValue<bool>());
        Assert.True(sniffer!["hasSpawnEgg"]!.GetValue<bool>());

        // the tappable-only mob is never registered
        Assert.DoesNotContain(entities, row => row!["id"]!.GetValue<string>() == "minecraft:fancy_chicken");

        // deterministic: the same input and definition always patch the
        // same, and a re-run over the patched registry changes nothing
        Assert.Equal(patched, BridgeRegistryPatcher.PatchEntities(EntitiesFixture, definition.Mobs));
        Assert.Equal(patched, BridgeRegistryPatcher.PatchEntities(patched, definition.Mobs));
    }

    /// <summary>
    /// A mob whose row is already registered (a re-run over a patched
    /// registry) keeps the rid it was first assigned instead of stealing
    /// the next one, and a mob added later takes the rid after it.
    /// </summary>
    [Fact]
    public void AnAlreadyRegisteredMobKeepsItsRid()
    {
        IReadOnlyList<MobDefinition> firstRun = [new MobDefinition { Id = "sniffer", Buildplate = true }];
        IReadOnlyList<MobDefinition> secondRun =
        [
            new MobDefinition { Id = "sniffer", Buildplate = true },
            new MobDefinition { Id = "camel", Buildplate = true },
        ];

        string first = BridgeRegistryPatcher.PatchEntities(EntitiesFixture, firstRun);
        JsonArray firstEntities = (JsonArray)JsonNode.Parse(first)!;
        Assert.Equal(7, firstEntities.Count);
        Assert.Equal(5066, firstEntities[6]!["rid"]!.GetValue<int>());

        string second = BridgeRegistryPatcher.PatchEntities(first, secondRun);
        JsonArray entities = (JsonArray)JsonNode.Parse(second)!;
        Assert.Equal(8, entities.Count);

        // sniffer keeps the rid from the first run, camel appends after it
        Assert.Equal(5066, entities[6]!["rid"]!.GetValue<int>());
        Assert.Equal("minecraft:sniffer", entities[6]!["id"]!.GetValue<string>());
        Assert.Equal(5067, entities[7]!["rid"]!.GetValue<int>());
        Assert.Equal("minecraft:camel", entities[7]!["id"]!.GetValue<string>());

        Assert.Equal(second, BridgeRegistryPatcher.PatchEntities(second, secondRun));
    }

    /// <summary>
    /// Every Java blockstate row of a mapped block - the stateless row and
    /// each [state] row - turns from "ignore": true into the name-only
    /// substitution, while unmapped blocks and rows that already carry a
    /// real mapping stay untouched, and the output stays compact like the
    /// shipped file and identical on re-runs.
    /// </summary>
    [Fact]
    public void IgnoredBlockstatesBecomeSubstitutionsForEveryState()
    {
        ContentDefinition definition = TestDefinition();

        string patched = BridgeRegistryPatcher.PatchBlocks(BlocksFixture, definition.BlockMappings);

        // the shipped file format: one compact line with no trailing newline
        Assert.EndsWith("]", patched);
        Assert.DoesNotContain("\n", patched);

        JsonArray blocks = (JsonArray)JsonNode.Parse(patched)!;
        Assert.Equal(6, blocks.Count);

        JsonNode? Row(string name)
        {
            return ((JsonArray)JsonNode.Parse(patched)!).FirstOrDefault(row => row!["name"]!.GetValue<string>() == name);
        }

        JsonNode? cherryPlanks = Row("minecraft:cherry_planks");
        Assert.NotNull(cherryPlanks);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"name":"minecraft:oak_planks"}"""),
            cherryPlanks!["bedrock"]));

        foreach (string axis in new[] { "x", "y", "z" })
        {
            JsonNode? log = Row($"minecraft:cherry_log[axis={axis}]");
            Assert.NotNull(log);
            Assert.True(JsonNode.DeepEquals(
                JsonNode.Parse("""{"name":"minecraft:oak_log"}"""),
                log!["bedrock"]));
        }

        // a block the definition does not map keeps its ignore marker
        JsonNode? sapling = Row("minecraft:cherry_sapling[stage=0]");
        Assert.NotNull(sapling);
        Assert.True(sapling!["bedrock"]!["ignore"]!.GetValue<bool>());

        // a row that already carries a real mapping is not overwritten
        JsonNode? stone = Row("minecraft:stone");
        Assert.NotNull(stone);
        Assert.Equal("minecraft:stone", stone!["bedrock"]!["name"]!.GetValue<string>());
        Assert.Null(stone["bedrock"]!["ignore"]);

        // idempotent: a re-run over the patched registry changes nothing
        Assert.Equal(patched, BridgeRegistryPatcher.PatchBlocks(patched, definition.BlockMappings));

        // the C# side copy of the registry ships indented: its layout is
        // kept, and the patched content matches the compact patch exactly
        string indented = BridgeRegistryPatcher.PatchBlocks(IndentedBlocksFixture, definition.BlockMappings);
        Assert.StartsWith("[\n  {", indented);
        Assert.EndsWith("]\n", indented);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(patched), JsonNode.Parse(indented)));
        Assert.Equal(indented, BridgeRegistryPatcher.PatchBlocks(indented, definition.BlockMappings));
    }

    /// <summary>
    /// A mapping whose Java block id has no blockstate rows in
    /// blocks_java.json (an unknown block to the bridge) fails loudly with
    /// the offending id instead of silently patching nothing.
    /// </summary>
    [Fact]
    public void UnknownJavaBlockIdsFailLoudly()
    {
        var mapping = new BlockMappingDefinition { Java = "minecraft:no_such_block", Bedrock = "minecraft:stone" };

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => BridgeRegistryPatcher.PatchBlocks(BlocksFixture, [mapping]));

        Assert.Contains("minecraft:no_such_block", exception.Message);
        Assert.Contains("unknown", exception.Message);
    }

    /// <summary>
    /// Patching the bridge jar creates the .bak backup exactly once (the
    /// pristine pre-content jar), rewrites only the two embedded registry
    /// entries, keeps every other entry byte-identical, and a second run
    /// with the same definition changes nothing at all.
    /// </summary>
    [Fact]
    public void PatchingTheBridgeJarBacksUpOnceAndRewritesOnlyTheRegistries()
    {
        string jarPath = WriteFakeJar();
        byte[] originalBytes = File.ReadAllBytes(jarPath);
        var messages = new List<string>();

        BridgeRegistryPatcher.PatchBridgeJar(jarPath, TestDefinition(), messages.Add);

        // the backup holds the pristine jar and is never overwritten
        string backupPath = jarPath + ".bak";
        Assert.True(File.Exists(backupPath));
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));

        // the two registry entries are patched
        string patchedEntities = ReadEntry(jarPath, "registry/entities.json");
        JsonArray entities = (JsonArray)JsonNode.Parse(patchedEntities)!;
        Assert.Equal(7, entities.Count);
        Assert.Contains(entities, row => row!["id"]!.GetValue<string>() == "minecraft:sniffer");

        string patchedBlocks = ReadEntry(jarPath, "registry/blocks_java.json");
        JsonArray blocks = (JsonArray)JsonNode.Parse(patchedBlocks)!;
        JsonNode? cherryPlanks = blocks.FirstOrDefault(row => row!["name"]!.GetValue<string>() == "minecraft:cherry_planks");
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"name":"minecraft:oak_planks"}"""),
            cherryPlanks!["bedrock"]));

        // every other entry survives byte-identical, and none are dropped
        byte[] expectedClass = DummyClassBytes();
        Assert.Equal(expectedClass, ReadEntryBytes(jarPath, "micheal65536/fountain/Main.class"));
        Assert.Equal("Manifest-Version: 1.0\n", ReadEntry(jarPath, "META-INF/MANIFEST.MF"));
        using (ZipArchive jar = ZipFile.OpenRead(jarPath))
        {
            Assert.Equal(4, jar.Entries.Count);
        }

        // a second run with the same definition is a no-op: the jar and the
        // backup keep their exact bytes
        byte[] patchedBytes = File.ReadAllBytes(jarPath);
        BridgeRegistryPatcher.PatchBridgeJar(jarPath, TestDefinition(), messages.Add);
        Assert.Equal(patchedBytes, File.ReadAllBytes(jarPath));
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));

        Assert.Contains(messages, message => message.Contains(".bak"));
    }

    /// <summary>
    /// The C# side registry directory gains the same patched registries
    /// (entities and blocks), unrelated registry files stay untouched, and
    /// re-running is a no-op; a registry file that is not there is simply
    /// skipped.
    /// </summary>
    [Fact]
    public void PatchCsharpRegistriesKeepsTheCopiesInSync()
    {
        string registryDir = Path.Combine(_dir, "registry");
        Directory.CreateDirectory(registryDir);
        File.WriteAllText(Path.Combine(registryDir, "entities.json"), EntitiesFixture);
        File.WriteAllText(Path.Combine(registryDir, "blocks_java.json"), BlocksFixture);
        File.WriteAllText(Path.Combine(registryDir, "items_java.json"), "[]");

        BridgeRegistryPatcher.PatchCsharpRegistries(registryDir, TestDefinition());

        string patchedEntities = File.ReadAllText(Path.Combine(registryDir, "entities.json"));
        JsonArray entities = (JsonArray)JsonNode.Parse(patchedEntities)!;
        Assert.Contains(entities, row => row!["id"]!.GetValue<string>() == "minecraft:sniffer");

        string patchedBlocks = File.ReadAllText(Path.Combine(registryDir, "blocks_java.json"));
        JsonNode? cherryPlanks = ((JsonArray)JsonNode.Parse(patchedBlocks)!)
            .FirstOrDefault(row => row!["name"]!.GetValue<string>() == "minecraft:cherry_planks");
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"name":"minecraft:oak_planks"}"""),
            cherryPlanks!["bedrock"]));

        Assert.Equal("[]", File.ReadAllText(Path.Combine(registryDir, "items_java.json")));

        // idempotent: nothing changes on a re-run
        BridgeRegistryPatcher.PatchCsharpRegistries(registryDir, TestDefinition());
        Assert.Equal(patchedEntities, File.ReadAllText(Path.Combine(registryDir, "entities.json")));
        Assert.Equal(patchedBlocks, File.ReadAllText(Path.Combine(registryDir, "blocks_java.json")));

        // a directory missing one of the registries skips it without failing
        string partialDir = Path.Combine(_dir, "registry-partial");
        Directory.CreateDirectory(partialDir);
        File.WriteAllText(Path.Combine(partialDir, "entities.json"), EntitiesFixture);
        BridgeRegistryPatcher.PatchCsharpRegistries(partialDir, TestDefinition());
        Assert.Contains(
            JsonNode.Parse(File.ReadAllText(Path.Combine(partialDir, "entities.json")))!.AsArray(),
            row => row!["id"]!.GetValue<string>() == "minecraft:sniffer");
        Assert.False(File.Exists(Path.Combine(partialDir, "blocks_java.json")));
    }

    // ------------------------------------------------------------------
    // the fake bridge jar

    private string WriteFakeJar()
    {
        string jarPath = Path.Combine(_dir, "fountain-test.jar");
        using FileStream stream = File.Create(jarPath);
        using ZipArchive jar = new(stream, ZipArchiveMode.Create);
        WriteEntry(jar, "META-INF/MANIFEST.MF", Encoding.UTF8.GetBytes("Manifest-Version: 1.0\n"));
        WriteEntry(jar, "micheal65536/fountain/Main.class", DummyClassBytes());
        WriteEntry(jar, "registry/entities.json", Encoding.UTF8.GetBytes(EntitiesFixture));
        WriteEntry(jar, "registry/blocks_java.json", Encoding.UTF8.GetBytes(BlocksFixture));
        return jarPath;
    }

    private static void WriteEntry(ZipArchive jar, string name, byte[] bytes)
    {
        ZipArchiveEntry entry = jar.CreateEntry(name);
        using Stream stream = entry.Open();
        stream.Write(bytes);
    }

    /// <summary>
    /// Deterministic pseudo-class bytes, long enough that a blind full-jar
    /// recompression or re-serialization would show up in a comparison.
    /// </summary>
    private static byte[] DummyClassBytes()
    {
        byte[] bytes = new byte[4096];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i * 31 + (i >> 8) * 7);
        }
        return bytes;
    }

    private static string ReadEntry(string jarPath, string name)
    {
        using ZipArchive jar = ZipFile.OpenRead(jarPath);
        using StreamReader reader = new(jar.GetEntry(name)?.Open() ?? throw new InvalidOperationException($"No entry {name}"), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] ReadEntryBytes(string jarPath, string name)
    {
        using ZipArchive jar = ZipFile.OpenRead(jarPath);
        using Stream stream = jar.GetEntry(name)?.Open() ?? throw new InvalidOperationException($"No entry {name}");
        using MemoryStream memory = new();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
