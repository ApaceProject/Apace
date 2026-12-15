using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using Apace.Common;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Apace.Buildplate.Model;
#pragma warning restore IDE0130 // Namespace does not match folder structure

// Metadata v2 author block (spec §2). Set only by the community bot at
// approval time — the Creator Mod never writes it. Every field is optional;
// consumers must treat a missing or partial author as "no author".
public sealed record BuildplateAuthor(
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("discordId")] string? DiscordId = null,
    [property: JsonPropertyName("avatarUrl")] string? AvatarUrl = null
);

// One recommended item (spec §2): a bare Minecraft item id and a count —
// authored with /buildplate recommend while holding the item. The panel maps
// them to the game's item catalog when the template joins the shop offer.
public sealed record RecommendedItemR(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("count")] int Count = 1
);

// Metadata v2 (spec §2): the OPTIONAL fields a .buildplate's
// buildplate_metadata.json may carry next to the v1 size/offset/night (the
// metadata file keeps "version": 1 — these fields ride along, so a v1-only
// consumer simply ignores them). All fields are optional; unknown fields
// must never break a consumer (System.Text.Json ignores them naturally).
public sealed record BuildplateMetadataV2(
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("tags")] IReadOnlyList<string>? Tags = null,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("price")] int? Price = null,
    [property: JsonPropertyName("author")] BuildplateAuthor? Author = null,
    [property: JsonPropertyName("recommendedItems")] IReadOnlyList<RecommendedItemR>? RecommendedItems = null
)
{
    // Tolerant parse: a v2 section with wrong-typed fields must never break
    // an otherwise valid v1 import — the optional fields are dropped and a
    // warning logged instead.
    public static BuildplateMetadataV2? Parse(string json, ILogger logger)
    {
        try
        {
            return Json.Deserialize<BuildplateMetadataV2>(json);
        }
        catch (JsonException ex)
        {
            logger.Warning($"Ignoring unreadable buildplate metadata v2 fields: {ex.Message}");
            return null;
        }
    }
}
