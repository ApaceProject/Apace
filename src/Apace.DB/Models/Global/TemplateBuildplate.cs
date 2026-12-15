using Apace.Buildplate.Model;

namespace Apace.DB.Models.Global;

public sealed record TemplateBuildplate(
    string Name,
    int Size,
    int Offset,
    int Scale, // blocks per meter
    bool Night,
    string ServerDataObjectId,
    string PreviewObjectId,
    // Ruby price that puts the template on the in-game shop as a purchasable
    // buildplate offer (null = not a shop plate — the default, so existing rows
    // and every non-shop template stay untouched). Panel-editable.
    int? ShopPrice = null,
    // Unix time in milliseconds of when the template row was written (import or
    // panel save). Null on rows stored before the field existed — they keep
    // sorting by id. Drives the panel's newest-first buildplate ordering so a
    // freshly imported template shows up immediately instead of landing
    // wherever its random GUID id sorts.
    long? LastModified = null,
    // Community metadata v2 (spec §2) — the optional fields a .buildplate's
    // metadata may carry. All of them are null on plain v1 plates and on rows
    // stored before the fields existed.
    string? Description = null,
    IReadOnlyList<string>? Tags = null,
    string? Type = null,
    BuildplateAuthor? Author = null,
    // Recommended items (spec §2, /buildplate recommend): bare Minecraft
    // item ids with counts — the shop offer maps them to the game's item
    // catalog references shown on the plate's details.
    IReadOnlyList<RecommendedItemR>? RecommendedItems = null,
    // The community code this template was imported by (spec §3), e.g.
    // "W8D-7AY" — null on every template that did not come from a code
    // import. Lets re-importing the same code REPLACE the earlier template
    // instead of stacking a second identical row (and with it a second,
    // differently-priced shop entry for the very same plate).
    string? CommunityCode = null
);
