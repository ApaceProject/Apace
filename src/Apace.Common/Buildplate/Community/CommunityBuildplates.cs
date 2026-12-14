using System.Text;
using System.Text.Json.Serialization;
using Apace.Buildplate.Model;
using Apace.Common;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Apace.Buildplate.Community;
#pragma warning restore IDE0130 // Namespace does not match folder structure

// The community buildplate catalog rules (spec §3-§5) shared by every
// consumer. All parsing is deliberately tolerant: unknown index fields and a
// future schemaVersion must never break a consumer.
public static class CommunityBuildplateCode
{
    // Spec §3: strip everything non-alphanumeric, uppercase, insert a dash
    // after the third char ("1bf1h9", "1bf-1h9", "1BF 1H9" → "1BF-1H9").
    // Returns null when the input is not exactly 6 alphanumerics.
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        StringBuilder alphanumerics = new();
        foreach (char c in input)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                alphanumerics.Append(char.ToUpperInvariant(c));
            }
        }

        if (alphanumerics.Length != 6)
        {
            return null;
        }

        return $"{alphanumerics.ToString()[..3]}-{alphanumerics.ToString()[3..]}";
    }

    // Spec §4: index entry URLs are either absolute ("https://...") or
    // site-relative ("community/files/...") — absolute if it starts with
    // http, else prepend the site base.
    public static string ResolveUrl(string url, string siteBase)
        => url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? url
            : $"{siteBase.TrimEnd('/')}/{url.TrimStart('/')}";

    // The site base for site-relative index URLs (spec §4) is the PARENT of
    // the community/ folder the index lives in (spec §5: the index sits at
    // <site base>community/index.json). The GitHub-published catalog
    // ("https://raw.githubusercontent.com/ApaceProject/buildplates/dev/index.json")
    // sits in no community/ folder, so it falls back to the index's own
    // directory → "https://raw.githubusercontent.com/ApaceProject/buildplates/dev/".
    // Only a fallback in practice: the index entries carry absolute
    // file/thumbnail URLs.
    public static string SiteBaseFromIndexUrl(string indexUrl)
    {
        int communityIndex = indexUrl.LastIndexOf("community/index.json", StringComparison.OrdinalIgnoreCase);

        if (communityIndex > 0)
        {
            return indexUrl[..communityIndex];
        }

        int lastSlash = indexUrl.LastIndexOf('/');

        return lastSlash > 0 ? indexUrl[..(lastSlash + 1)] : indexUrl;
    }
}

// community/index.json (spec §5). Only the community bot writes it; consumers
// only read. Unknown fields and a newer schemaVersion are ignored (the fields
// a consumer knows keep parsing).
public sealed record CommunityBuildplateIndex(
    [property: JsonPropertyName("schemaVersion")] int? SchemaVersion = null,
    [property: JsonPropertyName("plates")] List<CommunityBuildplateIndexEntry>? Plates = null
);

public sealed record CommunityBuildplateIndexEntry(
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("tags")] List<string>? Tags = null,
    [property: JsonPropertyName("price")] int? Price = null,
    [property: JsonPropertyName("author")] BuildplateAuthor? Author = null,
    [property: JsonPropertyName("file")] string? File = null,
    [property: JsonPropertyName("thumbnail")] string? Thumbnail = null,
    [property: JsonPropertyName("sizeBytes")] long? SizeBytes = null,
    [property: JsonPropertyName("approvedAt")] string? ApprovedAt = null
);

public static class CommunityBuildplates
{
    public static CommunityBuildplateIndex? ParseIndex(string json)
    {
        try
        {
            return Json.Deserialize<CommunityBuildplateIndex>(json);
        }
        catch (System.Text.Json.JsonException)
        {
            // A broken index behaves like an empty one (no entries) instead of
            // crashing the lookup — "Unknown community code".
            return null;
        }
    }

    // The entry for an (already normalized, XXX-XXX) community code — null
    // when the index does not list the code.
    public static CommunityBuildplateIndexEntry? FindEntry(CommunityBuildplateIndex? index, string communityCode)
        => index?.Plates?.FirstOrDefault(entry => entry.Id == communityCode);
}
