using System.Reflection;
using System.Text;
using System.Text.Json;
using Apace.ApiServer;
using Apace.ApiServer.Controllers.PlayfabApi;
using Apace.ApiServer.Services;

namespace Apace.Tests;

[Collection("LiveCatalog")]
public sealed class ClassicSkinPackTests : IDisposable
{
    private const string DefaultSkinsPackUuid = "acf11539-f3ca-4ac6-b3a9-fdd1c2cf3806";
    private const string CollidingOfferId = "b3099ceb-a9f0-466e-80af-6ab9b3a84909";

    private readonly string _assets = Path.Combine(Path.GetTempPath(), $"apace-skinpacks-{Guid.NewGuid():N}");
    private readonly string _previousAssets;
    private readonly TempStaticData _data = new();
    private readonly object? _previousStaticData;

    public ClassicSkinPackTests()
    {
        _previousAssets = Program.MojangAssetsDir;
        _previousStaticData = typeof(Program).GetField("staticData", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        SetAssetsDir(_assets);
        Directory.CreateDirectory(LivePersonaCatalog.CatalogDir);
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "shop_tabs"));
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "items"));
        _data.Write("playfab/shop_not_search_query_tags.txt", "");
        Program.staticData = _data.Load();
    }

    public void Dispose()
    {
        LivePersonaCatalog.Enabled = false;
        SetControllerField("_liveSkinPackStamp", null);
        SetAssetsDir(_previousAssets);
        Program.staticData = (StaticData.StaticData)_previousStaticData!;
        _data.Dispose();
        try
        {
            Directory.Delete(_assets, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void A_live_pack_reusing_the_default_skins_pack_uuid_is_not_offered()
    {
        string otherOfferId = Guid.NewGuid().ToString();
        var index = new LivePersonaCatalog.LiveIndex(DateTimeOffset.UtcNow, 1, 0,
            [new(Guid.NewGuid().ToString(), "Piece", "", null, ["tag"], "persona_hat",
                Guid.NewGuid(), "1.0.0", "common", "Someone", null, null, [], null, null,
                DateTime.UtcNow, DateTime.UtcNow, null, false)],
            [Pack(CollidingOfferId, DefaultSkinsPackUuid, "1.0.4"), Pack(otherOfferId, Guid.NewGuid().ToString(), "1.0.0")]);
        File.WriteAllText(LivePersonaCatalog.IndexPath, JsonSerializer.Serialize(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        LivePersonaCatalog.Enabled = true;
        SetControllerField("_liveSkinPackStamp", null);

        var offered = ((System.Collections.IEnumerable)typeof(CatalogController)
                .GetProperty("LiveSkinPackItems", BindingFlags.Static | BindingFlags.NonPublic)!
                .GetValue(null)!)
            .Cast<object>()
            .Select(item => item.GetType().GetProperty("Id")!.GetValue(item)!.ToString())
            .ToList();

        Assert.Contains(otherOfferId, offered);
        Assert.DoesNotContain(CollidingOfferId, offered);
    }

    [Fact]
    public void The_receipt_owns_the_default_skins_pack()
    {
        object?[] args = [null, null, null];
        string token = (string)typeof(InventoryController)
            .GetMethod("BuildReceiptToken", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, args)!;

        string payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var receipt = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        var friendlyIds = receipt.RootElement.GetProperty("Receipt").GetProperty("Entitlements").EnumerateArray()
            .Select(entitlement => entitlement.GetProperty("FriendlyId").GetString())
            .ToList();

        Assert.Contains(DefaultSkinsPackUuid, friendlyIds);
    }

    private static LivePersonaCatalog.LiveSkinPack Pack(string offerId, string packUuid, string version)
        => new(offerId, "Pack", packUuid, version, "Minecraft", 2, null, null,
            [offerId, packUuid, "skinpack", "has_skinpack"], [], DateTime.UtcNow, DateTime.UtcNow);

    private static void SetAssetsDir(string path)
        => typeof(Program).GetProperty("MojangAssetsDir", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, path);

    private static void SetControllerField(string name, object? value)
        => typeof(CatalogController).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
}
