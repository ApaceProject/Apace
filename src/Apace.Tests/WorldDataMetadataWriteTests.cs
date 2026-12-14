using System.Text.Json;
using Apace.Buildplate.Model;
using Serilog;
using Xunit;

namespace Apace.Tests;

// WorldData.WriteMetadata with the v2 fields: the panel's .buildplate export
// refreshes the metadata entry from the database — the v1 core plus the v2
// fields riding along in exactly the shape the Creator Mod exports. The hard
// rules: null fields are OMITTED (a v1 consumer must not see "name": null),
// empty tags are omitted, and a partial author keeps only its set fields.
public sealed class WorldDataMetadataWriteTests
{
    private static readonly string[] AdventureTag = ["adventure"];

    private static string Write(BuildplateMetadataV1 v1, BuildplateMetadataV2? v2)
    {
        using var stream = new MemoryStream();
        WorldData.WriteMetadata(stream, v1, v2);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public void WritesV1CoreWithEveryV2Field()
    {
        var json = Write(
            new BuildplateMetadataV1(16, 63, true),
            new BuildplateMetadataV2(
                Name: "The Ruined Shrine",
                Description: "A short atmospheric adventure.",
                Tags: ["parkour", "pvp"],
                Type: "adventure",
                Price: 120,
                Author: new BuildplateAuthor("KotPasztet", "123456789012345678", "https://cdn.discordapp.com/avatars/a.png")));

        var root = JsonSerializer.Deserialize<JsonElement>(json);

        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(16, root.GetProperty("size").GetInt32());
        Assert.Equal(63, root.GetProperty("offset").GetInt32());
        Assert.True(root.GetProperty("night").GetBoolean());
        Assert.Equal("The Ruined Shrine", root.GetProperty("name").GetString());
        Assert.Equal("A short atmospheric adventure.", root.GetProperty("description").GetString());
        Assert.Equal(["parkour", "pvp"], root.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("adventure", root.GetProperty("type").GetString());
        Assert.Equal(120, root.GetProperty("price").GetInt32());
        Assert.Equal("KotPasztet", root.GetProperty("author").GetProperty("name").GetString());
        Assert.Equal("123456789012345678", root.GetProperty("author").GetProperty("discordId").GetString());
        Assert.Equal("https://cdn.discordapp.com/avatars/a.png", root.GetProperty("author").GetProperty("avatarUrl").GetString());
    }

    [Fact]
    public void ParsesBackThroughTheV2Reader()
    {
        var json = Write(
            new BuildplateMetadataV1(32, 40, false),
            new BuildplateMetadataV2(
                Name: "Desert Dirt House",
                Description: "Dig carefully.",
                Tags: ["adventure"],
                Type: "both",
                Price: 80,
                Author: new BuildplateAuthor("Pot Kasztet")));

        var parsed = BuildplateMetadataV2.Parse(json, Log.Logger);

        Assert.NotNull(parsed);
        Assert.Equal("Desert Dirt House", parsed.Name);
        Assert.Equal("Dig carefully.", parsed.Description);
        Assert.Equal(AdventureTag, parsed.Tags);
        Assert.Equal("both", parsed.Type);
        Assert.Equal(80, parsed.Price);
        Assert.Equal("Pot Kasztet", parsed.Author?.Name);
        Assert.Null(parsed.Author?.DiscordId);
    }

    [Fact]
    public void NullV2FieldsAreOmittedNotWrittenAsNull()
    {
        var json = Write(new BuildplateMetadataV1(16, 63, false), new BuildplateMetadataV2(Name: "Just a name"));

        Assert.Contains("\"name\":\"Just a name\"", json);
        Assert.DoesNotContain("description", json);
        Assert.DoesNotContain("tags", json);
        Assert.DoesNotContain("type", json);
        Assert.DoesNotContain("price", json);
        Assert.DoesNotContain("author", json);
        Assert.DoesNotContain("null", json);
    }

    [Fact]
    public void EmptyTagsAreOmitted()
    {
        var json = Write(new BuildplateMetadataV1(16, 63, false), new BuildplateMetadataV2(Tags: []));

        Assert.DoesNotContain("tags", json);
    }

    [Fact]
    public void PartialAuthorKeepsOnlyItsSetFields()
    {
        var json = Write(new BuildplateMetadataV1(16, 63, false),
            new BuildplateMetadataV2(Author: new BuildplateAuthor(DiscordId: "42")));

        Assert.Equal("42", JsonSerializer.Deserialize<JsonElement>(json).GetProperty("author").GetProperty("discordId").GetString());
        Assert.DoesNotContain("\"name\"", json);
        Assert.DoesNotContain("avatarUrl", json);
    }

    [Fact]
    public void NullMetadataWritesThePlainV1Shape()
    {
        var json = Write(new BuildplateMetadataV1(8, 10, false), null);

        Assert.Equal("""{"version":1,"size":8,"offset":10,"night":false}""", json);
    }
}
