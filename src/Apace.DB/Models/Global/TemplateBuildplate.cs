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
    int? ShopPrice = null
);