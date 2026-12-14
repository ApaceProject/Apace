using System.Text.Json;
using Apace.Common;
using Apace.DB.Models.Global;
using Xunit;

namespace Apace.Tests;

// TemplateBuildplate.ShopPrice (the panel-priced shop buildplate flag) must be
// transparent to the rows written before it existed: EarthDB serializes with a
// camelCase policy and NO case-insensitive reads, so the optional constructor
// parameter has to bind by its camelCased name and default to null on old rows.
public sealed class ShopBuildplateSerializationTests
{
    // the exact options EarthDB.ToJson/FromJson use (EarthDB.cs jsonOptions)
    private static readonly JsonSerializerOptions EarthDbOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    [Fact]
    public void RowWithoutShopPriceDeserializesToShopPriceNull()
    {
        const string json = """
            {"name":"Old template","size":16,"offset":0,"scale":33,"night":false,"serverDataObjectId":"obj-1","previewObjectId":"obj-2"}
            """;

        TemplateBuildplate? template = Json.Deserialize<TemplateBuildplate>(json, EarthDbOptions);

        Assert.NotNull(template);
        Assert.Equal("Old template", template.Name);
        Assert.Equal(16, template.Size);
        Assert.Equal(33, template.Scale);
        Assert.Null(template.ShopPrice);
    }

    [Fact]
    public void ShopPriceRoundTrips()
    {
        TemplateBuildplate template = new("Shop plate", 32, 1, 64, true, "obj-3", "obj-4", 94);

        string json = JsonSerializer.Serialize(template, EarthDbOptions);
        Assert.Contains("\"shopPrice\":94", json);

        TemplateBuildplate? parsed = Json.Deserialize<TemplateBuildplate>(json, EarthDbOptions);

        Assert.NotNull(parsed);
        Assert.Equal(94, parsed.ShopPrice);
        Assert.Equal(template, parsed);
    }

    [Fact]
    public void NullShopPriceRoundTrips()
    {
        TemplateBuildplate template = new("Not in shop", 8, 0, 14, false, "obj-5", "obj-6", null);

        string json = JsonSerializer.Serialize(template, EarthDbOptions);
        TemplateBuildplate? parsed = Json.Deserialize<TemplateBuildplate>(json, EarthDbOptions);

        Assert.NotNull(parsed);
        Assert.Null(parsed.ShopPrice);
        Assert.Equal(template, parsed);
    }
}
