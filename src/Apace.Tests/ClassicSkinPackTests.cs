using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apace.ApiServer;
using SkinPackCdnController = Apace.ApiServer.Controllers.EarthApi.SkinPackCdnController;
using Apace.ApiServer.Controllers.PlayfabApi;
using Apace.ApiServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Apace.Tests;

[Collection("LiveCatalog")]
public sealed class ClassicSkinPackTests : IDisposable
{
    private const string DefaultSkinsPackUuid = "acf11539-f3ca-4ac6-b3a9-fdd1c2cf3806";
    private const string CollidingOfferId = "b3099ceb-a9f0-466e-80af-6ab9b3a84909";
    private const string DefaultSkinsOfferId = "90860f69-bcc5-46c4-9e76-b56b9db5d729";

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
        object?[] args = [null, null, null, null];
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

    [Fact]
    public void The_inventory_response_is_built_once_while_the_catalog_is_unchanged()
    {
        string first = InventoryController.GetInventoryResponse(out int entitlements, out _, out _);
        string second = InventoryController.GetInventoryResponse(out int again, out _, out _);

        Assert.Same(first, second);
        Assert.Equal(entitlements, again);
        using var response = JsonDocument.Parse(first);
        string token = response.RootElement.GetProperty("data").GetProperty("Receipt").GetString()!;
        string payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var receipt = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        Assert.Contains(DefaultSkinsPackUuid, receipt.RootElement.GetProperty("Receipt").GetProperty("Entitlements").EnumerateArray()
            .Select(entitlement => entitlement.GetProperty("FriendlyId").GetString()));
    }

    [Fact]
    public void A_new_static_data_load_rebuilds_the_inventory_response()
    {
        string first = InventoryController.GetInventoryResponse(out _, out _, out _);
        Program.staticData = _data.Load();
        string second = InventoryController.GetInventoryResponse(out _, out _, out _);

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task The_default_skins_pack_is_served_in_the_layout_the_client_loads()
    {
        byte[] manifest = Encoding.UTF8.GetBytes($$"""{"format_version":1,"header":{"name":"Minecraft Default Skins","uuid":"{{DefaultSkinsPackUuid}}","version":[1,1,0]},"modules":[{"type":"skin_pack","uuid":"023c897b-9573-4f1b-b5cd-19445b70a08b","version":[1,1,0]}]}""");
        byte[] skins = Encoding.UTF8.GetBytes("""{"skins":[{"localization_name":"Blacksmith","geometry":"geometry.humanoid.custom","texture":"Blacksmith.png","type":"free"}],"serialize_name":"MinecraftDefaultSkins","localization_name":"MinecraftDefaultSkins"}""");
        byte[] texture = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        byte[] lang = Encoding.UTF8.GetBytes("skin.MinecraftDefaultSkins.Blacksmith=Blacksmith\n");
        WriteSkinPackZip(DefaultSkinsOfferId, ("manifest.json", manifest), ("skins.json", skins), ("Blacksmith.png", texture), ("texts/en_US.lang", lang));

        byte[] served = await Serve(DefaultSkinsOfferId + ".zip");

        Dictionary<string, byte[]> outer = ZipFiles(served);
        Assert.Equal(new[] { "spack0.zip" }, outer.Keys);
        Dictionary<string, byte[]> inner = ZipFiles(outer["spack0.zip"]);
        byte[] contents = inner["contents.json"];
        Assert.Equal(DefaultSkinsPackUuid, Encoding.ASCII.GetString(contents, 0x11, contents[0x10]));
        Dictionary<string, string?> listing = ContentsListing(contents);

        Assert.Null(listing["manifest.json"]);
        Assert.Equal(manifest, inner["manifest.json"]);
        Assert.Null(listing["texts/en_US.lang"]);
        Assert.Equal(lang, inner["texts/en_US.lang"]);
        Assert.Null(listing["texts/languages.json"]);
        Assert.Contains("texts/", listing.Keys);
        Assert.Equal(skins, Decrypt(inner["skins.json"], listing["skins.json"]));
        Assert.Equal(texture, Decrypt(inner["Blacksmith.png"], listing["Blacksmith.png"]));

        using JsonDocument signatures = JsonDocument.Parse(Decrypt(inner["signatures.json"], listing["signatures.json"]));
        JsonElement signed = Assert.Single(signatures.RootElement.EnumerateArray().ToList());
        Assert.Equal("manifest.json", signed.GetProperty("path").GetString());
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(manifest)), signed.GetProperty("hash").GetString());

        Assert.Equal(served, await Serve(DefaultSkinsOfferId + ".zip"));
    }

    [Fact]
    public async Task A_skin_pack_already_in_the_premium_layout_is_served_unchanged()
    {
        WriteSkinPackZip(DefaultSkinsOfferId, ("spack0.zip", new byte[] { 1, 2, 3 }));
        byte[] onDisk = File.ReadAllBytes(Path.Combine(_assets, "playfab", "skinpacks", DefaultSkinsOfferId + ".zip"));

        Assert.Equal(onDisk, await Serve(DefaultSkinsOfferId + ".zip"));
    }

    [Fact]
    public async Task The_wrapped_default_skins_pack_carries_the_entry_attributes_of_the_proven_pack()
    {
        WriteFlatSkinPack(DefaultSkinsOfferId, DefaultSkinsPackUuid);

        using var outer = new ZipArchive(new MemoryStream(await Serve(DefaultSkinsOfferId + ".zip")), ZipArchiveMode.Read);
        ZipArchiveEntry pack = Assert.Single(outer.Entries);
        Assert.Equal(0x1800000, pack.ExternalAttributes);
        using var innerBytes = new MemoryStream();
        using (Stream stream = pack.Open())
        {
            stream.CopyTo(innerBytes);
        }

        using var inner = new ZipArchive(innerBytes, ZipArchiveMode.Read);
        Assert.All(inner.Entries, entry => Assert.Equal(entry.FullName == "texts/" ? 0x41FD0010 : 0x1800000, entry.ExternalAttributes));
    }

    [Fact]
    public async Task A_flat_skin_pack_the_receipt_has_no_key_for_is_served_unchanged()
    {
        const string apaceSkinsOfferId = "42a5f927-0369-47f4-b271-e64e814fa47f";
        WriteFlatSkinPack(apaceSkinsOfferId, "3724ccc4-f959-41f5-a877-6cad824b08b7");
        byte[] onDisk = File.ReadAllBytes(Path.Combine(_assets, "playfab", "skinpacks", apaceSkinsOfferId + ".zip"));

        Assert.Equal(onDisk, await Serve(apaceSkinsOfferId + ".zip"));
    }

    private void WriteSkinPackZip(string offerId, params (string Name, byte[] Data)[] entries)
    {
        string directory = Path.Combine(_assets, "playfab", "skinpacks");
        Directory.CreateDirectory(directory);
        using ZipArchive zip = ZipFile.Open(Path.Combine(directory, offerId + ".zip"), ZipArchiveMode.Create);
        foreach ((string name, byte[] data) in entries)
        {
            using Stream stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    private void WriteFlatSkinPack(string offerId, string packUuid)
    {
        byte[] manifest = Encoding.UTF8.GetBytes($$"""{"format_version":1,"header":{"name":"Pack","uuid":"{{packUuid}}","version":[1,0,0]},"modules":[{"type":"skin_pack","uuid":"6a1b7e2c-1f0d-4c3e-9a55-0b7c2d9e4f10","version":[1,0,0]}]}""");
        byte[] skins = Encoding.UTF8.GetBytes("""{"skins":[{"localization_name":"Skin","geometry":"geometry.humanoid.custom","texture":"skin.png","type":"free"}],"serialize_name":"Pack","localization_name":"Pack"}""");
        WriteSkinPackZip(offerId, ("manifest.json", manifest), ("skins.json", skins), ("skin.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }), ("texts/en_US.lang", Encoding.UTF8.GetBytes("skin.Pack.Skin=Skin\n")));
    }

    private static async Task<byte[]> Serve(string fileName)
    {
        var controller = new SkinPackCdnController { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var result = Assert.IsType<FileStreamHttpResult>((await controller.Get(fileName)).Result);
        using var copy = new MemoryStream();
        await using (Stream stream = result.FileStream)
        {
            await stream.CopyToAsync(copy);
        }

        return copy.ToArray();
    }

    private static Dictionary<string, byte[]> ZipFiles(byte[] zipBytes)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using var copy = new MemoryStream();
            using (Stream stream = entry.Open())
            {
                stream.CopyTo(copy);
            }

            files[entry.FullName] = copy.ToArray();
        }

        return files;
    }

    private static Dictionary<string, string?> ContentsListing(byte[] contents)
    {
        byte[] body = PersonaContentCrypto.Decrypt(Encoding.ASCII.GetBytes(PersonaContentCrypto.SkinPersonaKey), contents[256..]);
        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("content").EnumerateArray().ToDictionary(
            entry => entry.GetProperty("path").GetString()!,
            entry => entry.TryGetProperty("key", out JsonElement key) ? key.GetString() : null);
    }

    private static byte[] Decrypt(byte[] data, string? key)
    {
        Assert.NotNull(key);
        Assert.Equal(32, key.Length);
        return PersonaContentCrypto.Decrypt(Encoding.ASCII.GetBytes(key), data);
    }

    private static LivePersonaCatalog.LiveSkinPack Pack(string offerId, string packUuid, string version)
        => new(offerId, "Pack", packUuid, version, "Minecraft", 2, null, null,
            [offerId, packUuid, "skinpack", "has_skinpack"], [], DateTime.UtcNow, DateTime.UtcNow);

    private static void SetAssetsDir(string path)
        => typeof(Program).GetProperty("MojangAssetsDir", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, path);

    private static void SetControllerField(string name, object? value)
        => typeof(CatalogController).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
}
