using Apace.Buildplate.Community;

namespace Apace.Tests;

// The community buildplate catalog rules (spec §3-§5): code normalization,
// URL resolution and the index shape. Everything here must stay tolerant —
// unknown index fields and a future schemaVersion never break the consumer.
public sealed class CommunityBuildplateCodeTests
{
    // Spec §3: 6 random chars from [A-Z0-9], stored and displayed as two
    // triples with a dash; lookup normalization strips everything
    // non-alphanumeric, uppercases and inserts the dash after char three.
    [Theory]
    [InlineData("1BF-1H9", "1BF-1H9")] // already canonical
    [InlineData("1bf-1h9", "1BF-1H9")] // lowercase with the dash
    [InlineData("1bf1h9", "1BF-1H9")] // no dash
    [InlineData("1BF 1H9", "1BF-1H9")] // a space instead of the dash
    [InlineData("1 b f - 1 h 9", "1BF-1H9")] // spaces everywhere
    [InlineData("(1bf1h9)", "1BF-1H9")] // punctuation around it
    [InlineData("1Bf#1h9", "1BF-1H9")] // punctuation inside
    public void NormalizeProducesTheCanonicalDashedTriplets(string input, string expected)
        => Assert.Equal(expected, CommunityBuildplateCode.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1BF1H")] // too short
    [InlineData("1BF1H99")] // too long
    [InlineData("1BF-1H")] // missing a char
    [InlineData("1BF1H9X")] // one char too many
    public void NormalizeRejectsEverythingThatIsNotSixAlphanumerics(string? input)
        => Assert.Null(CommunityBuildplateCode.Normalize(input));

    // Spec §4: index entry URLs are either absolute or site-relative —
    // absolute if it starts with http, else prepend the site base.
    [Theory]
    [InlineData("https://example.org/plates/1BF-1H9.buildplate", "https://example.org/plates/1BF-1H9.buildplate")] // absolute https
    [InlineData("http://example.org/plates/1BF-1H9.buildplate", "http://example.org/plates/1BF-1H9.buildplate")] // absolute http
    [InlineData("community/files/1BF-1H9.buildplate", "https://apaceproject.github.io/dev/community/files/1BF-1H9.buildplate")] // site-relative
    [InlineData("/community/files/1BF-1H9.buildplate", "https://apaceproject.github.io/dev/community/files/1BF-1H9.buildplate")] // leading slash is fine too
    public void ResolveUrlPrependsTheSiteBaseOnlyForRelativeUrls(string url, string expected)
        => Assert.Equal(expected, CommunityBuildplateCode.ResolveUrl(url, "https://apaceproject.github.io/dev/"));

    [Fact]
    public void SiteBaseFromIndexUrlIsTheCommunityFoldersParent()
    {
        Assert.Equal(
            "https://apaceproject.github.io/dev/",
            CommunityBuildplateCode.SiteBaseFromIndexUrl("https://apaceproject.github.io/dev/community/index.json"));
    }

    [Fact]
    public void SiteBaseFromAnIndexOutsideTheCommunityFolderFallsBackToItsDirectory()
    {
        Assert.Equal(
            "https://example.org/catalog/",
            CommunityBuildplateCode.SiteBaseFromIndexUrl("https://example.org/catalog/index.json"));
    }

    // Spec §5: the exact catalog shape, plus the tolerance rules — unknown
    // future fields and schemaVersion 2 must keep parsing what is known.
    private const string IndexJson = """
        {
          "schemaVersion": 2,
          "futureField": { "anything": true },
          "plates": [
            {
              "id": "1BF-1H9",
              "name": "The Ruined Shrine",
              "type": "adventure",
              "description": "A short atmospheric adventure in an overgrown shrine.",
              "tags": ["adventure", "exploration"],
              "price": 120,
              "author": { "name": "KotPasztet", "discordId": "123456789012345678", "avatarUrl": "https://cdn.discordapp.com/avatars/a.png", "futureAuthorField": 1 },
              "file": "community/files/1BF-1H9.buildplate",
              "thumbnail": "community/files/1BF-1H9.png",
              "sizeBytes": 874123,
              "approvedAt": "2026-12-11T15:04:05Z",
              "unknownEntryField": null
            },
            {
              "id": "ZZZ-999",
              "name": "A free plate with an unset price",
              "type": "buildplate",
              "price": null,
              "file": "community/files/ZZZ-999.buildplate",
              "thumbnail": null
            }
          ]
        }
        """;

    [Fact]
    public void IndexParsesWithUnknownFieldsAndASchemaVersionThePanelDoesNotKnow()
    {
        CommunityBuildplateIndex? index = CommunityBuildplates.ParseIndex(IndexJson);

        Assert.NotNull(index);
        Assert.Equal(2, index!.SchemaVersion);
        Assert.NotNull(index.Plates);
        Assert.Equal(2, index.Plates.Count);
    }

    [Fact]
    public void FindEntryReturnsTheEntryForTheCode()
    {
        CommunityBuildplateIndex index = CommunityBuildplates.ParseIndex(IndexJson)!;

        CommunityBuildplateIndexEntry? entry = CommunityBuildplates.FindEntry(index, "1BF-1H9");

        Assert.NotNull(entry);
        Assert.Equal("The Ruined Shrine", entry!.Name);
        Assert.Equal("adventure", entry.Type);
        Assert.Equal("A short atmospheric adventure in an overgrown shrine.", entry.Description);
        Assert.Equal(["adventure", "exploration"], entry.Tags);
        Assert.Equal(120, entry.Price);
        Assert.Equal("KotPasztet", entry.Author?.Name);
        Assert.Equal("123456789012345678", entry.Author?.DiscordId);
        Assert.Equal("https://cdn.discordapp.com/avatars/a.png", entry.Author?.AvatarUrl);
        Assert.Equal("community/files/1BF-1H9.buildplate", entry.File);
        Assert.Equal(874123, entry.SizeBytes);
    }

    [Fact]
    public void FindEntryToleratesAnUnsetPriceAndAMissingThumbnail()
    {
        CommunityBuildplateIndex index = CommunityBuildplates.ParseIndex(IndexJson)!;

        CommunityBuildplateIndexEntry? entry = CommunityBuildplates.FindEntry(index, "ZZZ-999");

        Assert.NotNull(entry);
        Assert.Null(entry!.Price);
        Assert.Null(entry.Thumbnail);
        Assert.Null(entry.Author);
    }

    [Fact]
    public void FindEntryReturnsNullForAnUnknownCode()
    {
        CommunityBuildplateIndex index = CommunityBuildplates.ParseIndex(IndexJson)!;

        Assert.Null(CommunityBuildplates.FindEntry(index, "AAA-BBB"));
    }

    [Fact]
    public void FindEntryToleratesABrokenIndex()
    {
        // null-safe: an unparsable/missing index is simply "no entry".
        Assert.Null(CommunityBuildplates.FindEntry(null, "1BF-1H9"));
        Assert.Null(CommunityBuildplates.ParseIndex("not json at all"));
    }
}
