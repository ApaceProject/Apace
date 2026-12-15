using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Apace.LauncherUI.Patcher;
using MCEPatcher.Core;

namespace Apace.Tests;

public sealed class FriendsScreensPatchTests : IDisposable
{
    private const string MapUi =
        "{\n" +
        "  \"gps_compass_button@common_buttons.transparent_content_button\": {\n" +
        "    \"size\": [ 48, 48 ]\n" +
        "  },\n" +
        "  \"right_column\": {\n" +
        "    \"controls\": [\n" +
        "      { \"gps_compass_button@genoa_gps.gps_compass_button\": {} },\n" +
        "      {\n" +
        "        \"wallet@genoa_store.currency_container\": {\n" +
        "          \"size\": [ 10, 10 ]\n" +
        "        }\n" +
        "      }\n" +
        "    ]\n" +
        "  }\n" +
        "}\n";

    private const string BuildplatesUi =
        "{\n" +
        "  \"namespace\": \"genoa_gps_buildplates\",\n" +
        "\n" +
        "  \"gps_buildplates_overlay@genoa_common.genoa_base_screen\": {\n" +
        "    \"size\": [ 10, 10 ]\n" +
        "  }\n" +
        "}\n";

    private const string CrystalsUi =
        "{\n" +
        "  \"buttons\": {\n" +
        "    \"controls\": [\n" +
        "      {\n" +
        "        \"scan_button@genoa_common.button\": {\n" +
        "          \"$button_text\": \"adventure.crystals.scanCode\"\n" +
        "        }\n" +
        "      }\n" +
        "    ]\n" +
        "  }\n" +
        "}\n";

    private const string Contents =
        "{\n" +
        "    \"content\": [\n" +
        "        {\n" +
        "            \"path\": \"manifest.json\"\n" +
        "        }\n" +
        "    ]\n" +
        "}\n";

    private const string StoreUi =
        "{\r\n" +
        "  \"store_panel\": {\r\n" +
        "    \"controls\": [\r\n" +
        "      {\r\n" +
        "        \"sunset_information_buttton@genoa_common.button\": {\r\n" +
        "          \"$button_text\": \"sunset.settings.button\"\r\n" +
        "        }\r\n" +
        "      }\r\n" +
        "    ]\r\n" +
        "  }\r\n" +
        "}\r\n";

    private const string SettingsUi =
        "{\n" +
        "  \"sunset_information@genoa_settings_common.genoa_setting_main\": {\n" +
        "    \"$setting_text\": \"sunset.settings.button\"\n" +
        "  }\n" +
        "}\n";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"friends-screens-{Guid.NewGuid():N}");

    public FriendsScreensPatchTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    [Fact]
    public void TheServedPackCarriesTheScreensTheTextsAndANewVersion()
    {
        string stock = Path.Combine(_dir, "vanilla.zip");
        string friends = Path.Combine(_dir, "vanilla.friends.zip");
        WritePack(stock, new()
        {
            ["manifest.json"] = "{\"format_version\":1,\"header\":{\"uuid\":\"dba38e59-091a-4826-b76a-a08d7de5a9e2\",\"version\":[2020,1214,4]},\"modules\":[{\"version\":[0,0,1]}]}\n",
            ["contents.json"] = Contents,
            ["ui/gps_overlay.json"] = MapUi,
            ["ui/gps_buildplates.json"] = BuildplatesUi,
            ["ui/genoa_adventure_crystals.json"] = CrystalsUi,
            ["ui/other.json"] = "{}",
        });

        int[] version = ServedResourcePack.ReadHeaderVersion(stock);
        Assert.Equal([2020, 1214, 4], version);

        ServedResourcePack.Build(stock, friends, new ServedResourcePack.Options { FriendsScreens = true, HeaderVersion = [2020, 1214, 104] });

        var files = ReadPack(friends);
        Assert.Equal([2020, 1214, 104], ServedResourcePack.ReadHeaderVersion(friends));
        Assert.Contains("\"modules\":[{\"version\":[0,0,1]}]", files["manifest.json"]);
        Assert.Contains("friends_compass_button", files["ui/gps_overlay.json"]);
        Assert.Contains("\"$currency_button_name\": \"button.navigate_store\"", files["ui/gps_overlay.json"]);
        Assert.Contains("gps_friends_page_screen", files["ui/gps_buildplates.json"]);
        Assert.Contains("apace.friends.header", files["ui/gps_buildplates.json"]);
        Assert.Contains("button.friends_online", files["ui/genoa_adventure_crystals.json"]);
        Assert.Equal("{}", files["ui/other.json"]);

        Assert.Contains("apace.friends.header=Friends\n", files["texts/en_US.lang"]);
        Assert.Contains("apace.friends.header=Venner\n", files["texts/da_DK.lang"]);
        Assert.Contains("apace.friends.header=Friends\n", files["texts/de_DE.lang"]);
        Assert.Contains("buildplate.modal.nameedit.title=Find a player\n", files["texts/en_US.lang"]);

        string[] languages = JsonSerializer.Deserialize<string[]>(files["texts/languages.json"])!;
        Assert.Equal(FriendsScreensUi.ClientLanguages, languages);
        foreach (var language in languages)
        {
            Assert.True(files.ContainsKey($"texts/{language}.lang"), language);
        }

        var listed = JsonDocument.Parse(files["contents.json"]).RootElement.GetProperty("content").EnumerateArray().Select(entry => entry.GetProperty("path").GetString()).ToArray();
        Assert.Contains("manifest.json", listed);
        Assert.Contains("texts/en_US.lang", listed);
        Assert.Contains("texts/languages.json", listed);

        foreach (var json in new[] { "ui/gps_overlay.json", "ui/gps_buildplates.json", "ui/genoa_adventure_crystals.json" })
        {
            var prefixes = System.Text.RegularExpressions.Regex.Matches(files[json], "\"([A-Za-z_]+)\\.friends\\.").Select(match => match.Groups[1].Value).Distinct();
            Assert.All(prefixes, prefix => Assert.Equal("apace", prefix));
        }
    }

    [Fact]
    public void AFriendsPackIsNotPatchedTwice()
    {
        string stock = Path.Combine(_dir, "vanilla.zip");
        string friends = Path.Combine(_dir, "vanilla.friends.zip");
        string again = Path.Combine(_dir, "again.zip");
        WritePack(stock, new()
        {
            ["manifest.json"] = "{\"header\":{\"version\":[2020,1214,4]}}",
            ["contents.json"] = Contents,
            ["ui/gps_overlay.json"] = MapUi,
            ["ui/gps_buildplates.json"] = BuildplatesUi,
            ["ui/genoa_adventure_crystals.json"] = CrystalsUi,
        });

        ServedResourcePack.Build(stock, friends, new ServedResourcePack.Options { FriendsScreens = true });

        Assert.Throws<InvalidDataException>(() => ServedResourcePack.Build(friends, again, new ServedResourcePack.Options { FriendsScreens = true }));
        Assert.False(File.Exists(again));
    }

    [Fact]
    public void TheServedPackVersionOnlyGoesUpWhenTheScreensAreSwitched()
    {
        WritePack(Path.Combine(_dir, "vanilla.zip"), new()
        {
            ["manifest.json"] = "{\"header\":{\"version\":[2020,1214,4]}}",
            ["contents.json"] = Contents,
            ["ui/gps_overlay.json"] = MapUi,
            ["ui/gps_buildplates.json"] = BuildplatesUi,
            ["ui/genoa_adventure_crystals.json"] = CrystalsUi,
        });
        var logger = Serilog.Core.Logger.None;

        Assert.Null(Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, false, logger));

        string served = Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, true, false, logger)!;
        Assert.Equal([2020, 1214, 104], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Contains("friends_compass_button", ReadPack(served)["ui/gps_overlay.json"]);
        DateTime built = File.GetLastWriteTimeUtc(served);

        Assert.Equal(served, Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, true, false, logger));
        Assert.Equal(built, File.GetLastWriteTimeUtc(served));

        Assert.Equal(served, Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, false, logger));
        Assert.Equal([2020, 1214, 204], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Equal(MapUi, ReadPack(served)["ui/gps_overlay.json"]);
        Assert.False(ReadPack(served).ContainsKey("texts/en_US.lang"));

        Assert.Equal(served, Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, false, logger));
        Assert.Equal([2020, 1214, 204], ServedResourcePack.ReadHeaderVersion(served));

        Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, true, false, logger);
        Assert.Equal([2020, 1214, 304], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Contains("friends_compass_button", ReadPack(served)["ui/gps_overlay.json"]);

        File.Delete(Path.Combine(_dir, "vanilla.zip"));
        WritePack(Path.Combine(_dir, "vanilla.zip"), new()
        {
            ["manifest.json"] = "{\"header\":{\"version\":[2020,1214,5]}}",
            ["contents.json"] = Contents,
            ["ui/gps_overlay.json"] = MapUi,
            ["ui/gps_buildplates.json"] = BuildplatesUi,
            ["ui/genoa_adventure_crystals.json"] = CrystalsUi,
            ["entity/sniffer.entity.json"] = "{}",
        });
        Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, true, false, logger);
        Assert.Equal([2020, 1214, 404], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Equal("{}", ReadPack(served)["entity/sniffer.entity.json"]);
        Assert.Contains("friends_compass_button", ReadPack(served)["ui/gps_overlay.json"]);
    }

    [Fact]
    public void TheScreensAreAddedOnceAndAnUnknownLayoutIsRefused()
    {
        string once = FriendsScreensUi.ApplyToUiText(FriendsScreensUi.MapUiFileName, MapUi);
        Assert.Equal(once, FriendsScreensUi.ApplyToUiText(FriendsScreensUi.MapUiFileName, once));

        string buildplates = FriendsScreensUi.ApplyToUiText(FriendsScreensUi.BuildplatesUiFileName, BuildplatesUi);
        Assert.Equal(buildplates, FriendsScreensUi.ApplyToUiText(FriendsScreensUi.BuildplatesUiFileName, buildplates));
        Assert.Equal(1, buildplates.Split("\"gps_buildplates_overlay@genoa_common.genoa_base_screen\": {").Length - 1);

        Assert.Throws<InvalidDataException>(() => FriendsScreensUi.ApplyToUiText(FriendsScreensUi.MapUiFileName, "{}"));
        Assert.Throws<InvalidDataException>(() => FriendsScreensUi.ApplyToUiText(FriendsScreensUi.CrystalsUiFileName, CrystalsUi + CrystalsUi));
    }

    [Fact]
    public void TheAppTextsGetEnglishOrDanishValues()
    {
        string texts = Path.Combine(_dir, "texts");
        Directory.CreateDirectory(texts);
        File.WriteAllText(Path.Combine(texts, "languages.json"), "[\n  \"en_US\",\n\t\"da_DK\",\n\t\"de_DE\",\n\t\"fr_FR\"\n]");
        File.WriteAllText(Path.Combine(texts, "en_US.lang"), "buildplate.modal.nameedit.title=Edit Name\t#\r\nother=Kept\r\n", new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(texts, "da_DK.lang"), "other=Bevaret\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(texts, "de_DE.lang"), "other=Behalten", new UTF8Encoding(false));

        var changed = FriendsScreensUi.ApplyLang(texts);

        Assert.Equal(["en_US.lang", "da_DK.lang", "de_DE.lang"], changed);

        byte[] english = File.ReadAllBytes(Path.Combine(texts, "en_US.lang"));
        Assert.Equal([0xEF, 0xBB, 0xBF], english[..3]);
        string englishText = Encoding.UTF8.GetString(english, 3, english.Length - 3);
        Assert.Contains("buildplate.modal.nameedit.title=Find a player\t#\r\n", englishText);
        Assert.Contains("other=Kept\r\n", englishText);
        Assert.Contains("apace.friends.online.button=Friends online\r\n", englishText);

        string danish = File.ReadAllText(Path.Combine(texts, "da_DK.lang"));
        Assert.StartsWith("other=Bevaret\n", danish);
        Assert.Contains("apace.friends.online.button=Venner online\n", danish);

        string german = File.ReadAllText(Path.Combine(texts, "de_DE.lang"));
        Assert.StartsWith("other=Behalten\n", german);
        Assert.Contains("apace.friends.header=Friends\n", german);

        Assert.Empty(FriendsScreensUi.ApplyLang(texts));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void TheSunsetPopupPatchFollowsItsOption(bool removePopup, bool expected)
    {
        var patches = (IEnumerable<string>)typeof(PatcherService)
            .GetMethod("GetAndroidPatches", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [AndroidRequestWith(removePopup)])!;

        Assert.Equal(expected, patches.Contains("remove-sunset-popup"));
    }

    [Fact]
    public void TheSunsetPopupIsRemovedAndTheFriendsScreensAreOffByDefault()
    {
        var ios = new IosRequest
        {
            ChangeLocatorAddress = true,
            LocatorProtocol = PatchProtocol.Http,
            LocatorHostname = "127.0.0.1",
            DisableSunsetTimeCheck = true,
            DisableSpeedLimit = false,
            ChangeAppName = true,
            AppName = "Apace",
            ChangeIcon = false,
            RemoveDrm = true,
            ChangeLoginServerAddress = true,
            ChangeXalAuthAddress = true,
            ChangePlayfabApiAddress = true,
            ChangeXboxAbAddress = true,
            ChangeXboxLiveAddress = true,
            ForceInAppWebView = true,
            ForceInteractiveSignIn = true,
            LoginServerSingleDomainMode = true,
            LoginServerProtocol = PatchProtocol.Http,
            LoginServerHostname = "127.0.0.1",
            XalProtocol = PatchProtocol.Http,
            XalHostname = "",
            PlayfabApiProtocol = PatchProtocol.Http,
            PlayfabApiHostname = "",
            XboxAbProtocol = PatchProtocol.Http,
            XboxAbHostname = "",
            XboxLiveProtocol = PatchProtocol.Http,
            XboxLiveHostname = "",
        };

        Assert.True(ios.RemoveSunsetPopup);
        Assert.True(ios.RemoveSunsetButtons);
        Assert.False(ios.FriendsScreens);
        Assert.True(AndroidRequestWith(true).RemoveSunsetButtons);
        Assert.False(AndroidRequestWith(true).FriendsScreens);
        Assert.True(new IpaProcessor.Options().RemoveSunsetPopup);
        Assert.True(new IpaProcessor.Options().RemoveSunsetButtons);
        Assert.False(new IpaProcessor.Options().FriendsScreens);
    }

    [Fact]
    public void TheSunsetButtonsAreHiddenOnce()
    {
        string store = SunsetButtons.ApplyToUiText(SunsetButtons.StoreUiFileName, StoreUi);
        Assert.Contains("\"sunset_information_buttton@genoa_common.button\": {\r\n          \"ignored\": true,\r\n          \"$button_text\"", store);
        Assert.Equal(store, SunsetButtons.ApplyToUiText(SunsetButtons.StoreUiFileName, store));

        string settings = SunsetButtons.ApplyToUiText("genoa_settings.json", SettingsUi);
        Assert.Contains("genoa_setting_main\": {\n    \"ignored\": true,\n    \"$setting_text\"", settings);

        string potions = SunsetButtons.ApplyToUiText("genoa_potions.json", ButtonsUi(2));
        Assert.Equal(2, potions.Split("\"ignored\": true,").Length - 1);
    }

    [Fact]
    public void AnUnexpectedSunsetButtonLayoutIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => SunsetButtons.ApplyToUiText("genoa_potions.json", ButtonsUi(1)));
        Assert.Throws<InvalidDataException>(() => SunsetButtons.ApplyToUiText("genoa_crafting.json", "{}"));
        Assert.Throws<ArgumentException>(() => SunsetButtons.ApplyToUiText("genoa_inventory.json", ButtonsUi(1)));
    }

    [Fact]
    public void TheAppUiFilesLoseTheirSunsetButtons()
    {
        string genoa = Path.Combine(_dir, "genoa");
        string genoaBase = Path.Combine(_dir, "genoa_base");
        Directory.CreateDirectory(genoa);
        Directory.CreateDirectory(genoaBase);
        File.WriteAllText(Path.Combine(genoa, "genoa_crafting.json"), ButtonsUi(1));
        File.WriteAllText(Path.Combine(genoa, "genoa_smelting.json"), ButtonsUi(1));
        File.WriteAllText(Path.Combine(genoa, "genoa_potions.json"), ButtonsUi(2));
        File.WriteAllText(Path.Combine(genoa, "genoa_settings.json"), SettingsUi);
        File.WriteAllText(Path.Combine(genoaBase, SunsetButtons.StoreUiFileName), StoreUi);

        SunsetButtons.ApplyGenoaUi(genoa);
        SunsetButtons.ApplyStoreUi(genoaBase);

        foreach (var fileName in SunsetButtons.GenoaUiFileNames)
        {
            Assert.Contains("\"ignored\": true,", File.ReadAllText(Path.Combine(genoa, fileName)));
        }

        Assert.Contains("\"ignored\": true,", File.ReadAllText(Path.Combine(genoaBase, SunsetButtons.StoreUiFileName)));
        Assert.Equal(4, SunsetButtons.GenoaUiFileNames.Count);
    }

    [Fact]
    public void TheServedPackHidesTheSunsetButtonsAndSwitchesBack()
    {
        WritePack(Path.Combine(_dir, "vanilla.zip"), new()
        {
            ["manifest.json"] = "{\"header\":{\"version\":[2020,1214,4]}}",
            ["contents.json"] = Contents,
            ["ui/gps_overlay.json"] = MapUi,
            ["ui/gps_buildplates.json"] = BuildplatesUi,
            ["ui/genoa_adventure_crystals.json"] = CrystalsUi,
            ["ui/genoa_crafting.json"] = ButtonsUi(1),
            ["ui/genoa_smelting.json"] = ButtonsUi(1),
            ["ui/genoa_potions.json"] = ButtonsUi(2),
            ["ui/genoa_settings.json"] = SettingsUi,
        });
        var logger = Serilog.Core.Logger.None;

        string served = Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, true, logger)!;
        var files = ReadPack(served);
        Assert.Equal([2020, 1214, 104], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Contains("\"ignored\": true,", files["ui/genoa_crafting.json"]);
        Assert.Contains("\"ignored\": true,", files["ui/genoa_settings.json"]);
        Assert.Equal(2, files["ui/genoa_potions.json"].Split("\"ignored\": true,").Length - 1);
        Assert.Equal(MapUi, files["ui/gps_overlay.json"]);
        Assert.Equal(Contents, files["contents.json"]);
        Assert.False(files.ContainsKey("texts/en_US.lang"));

        Assert.Equal(served, Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, true, logger));
        Assert.Equal([2020, 1214, 104], ServedResourcePack.ReadHeaderVersion(served));

        Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, true, true, logger);
        files = ReadPack(served);
        Assert.Equal([2020, 1214, 204], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Contains("friends_compass_button", files["ui/gps_overlay.json"]);
        Assert.Contains("\"ignored\": true,", files["ui/genoa_smelting.json"]);

        Apace.LauncherUI.Services.ServedPackBuilder.Ensure(_dir, false, false, logger);
        files = ReadPack(served);
        Assert.Equal([2020, 1214, 304], ServedResourcePack.ReadHeaderVersion(served));
        Assert.Equal(ButtonsUi(1), files["ui/genoa_crafting.json"]);
        Assert.Equal(MapUi, files["ui/gps_overlay.json"]);
    }

    [Fact]
    public void AServedPackWithAnUnexpectedSunsetButtonKeepsThatFile()
    {
        string stock = Path.Combine(_dir, "vanilla.zip");
        string served = Path.Combine(_dir, "served.zip");
        WritePack(stock, new()
        {
            ["manifest.json"] = "{\"header\":{\"version\":[2020,1214,4]}}",
            ["ui/genoa_crafting.json"] = ButtonsUi(1),
            ["ui/genoa_settings.json"] = "{}",
        });

        ServedResourcePack.Build(stock, served, new ServedResourcePack.Options { RemoveSunsetButtons = true, HeaderVersion = [2020, 1214, 104] });

        var files = ReadPack(served);
        Assert.Contains("\"ignored\": true,", files["ui/genoa_crafting.json"]);
        Assert.Equal("{}", files["ui/genoa_settings.json"]);
    }

    private static string ButtonsUi(int count) => "{\n  \"controls\": [\n" +
        string.Join(",\n", Enumerable.Range(0, count).Select(_ =>
            "    {\n" +
            "      \"sunset_information_buttton@genoa_common.button\": {\n" +
            "        \"$button_text\": \"sunset.settings.button\"\n" +
            "      }\n" +
            "    }")) +
        "\n  ]\n}\n";

    private static AndroidRequest AndroidRequestWith(bool removePopup) => new()
    {
        AndroidVersion = 14,
        ChangeLocatorAddress = true,
        LocatorProtocol = PatchProtocol.Http,
        LocatorHostname = "127.0.0.1",
        DisableSunsetTimeCheck = true,
        DisableLicenseCheck = true,
        DisableTelemetry = true,
        DisableMsaLoginSignatureValidation = true,
        FixQrPermissionContext = true,
        FixArcoreSessionRace = true,
        FixArSessionExit = true,
        RemoveSunsetPopup = removePopup,
        ChangeAppName = true,
        AppName = "Apace",
        AppNameShort = "Apace",
        ChangePackageName = true,
        PackageName = "com.apace.test",
        ChangeIcon = false,
        LoginServerSingleDomainMode = true,
        LoginServerProtocol = PatchProtocol.Http,
        LoginServerHostname = "127.0.0.1",
        ChangeMsaLoginServiceAddress = true,
        MsaLoginServiceProtocol = PatchProtocol.Https,
        MsaLoginServiceHostname = "",
        ChangePlayfabApiAddress = true,
        PlayfabApiProtocol = PatchProtocol.Https,
        PlayfabApiHostname = "",
        ChangeXboxAbAddress = true,
        XboxAbProtocol = PatchProtocol.Https,
        XboxAbHostname = "",
        ChangeXboxLiveAddress = true,
        XboxLiveProtocol = PatchProtocol.Https,
        XboxLiveHostname = "",
    };

    private static void WritePack(string path, Dictionary<string, string> files)
    {
        var inner = new MemoryStream();
        using (var pack = new ZipArchive(inner, ZipArchiveMode.Create, true))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(pack.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }

        using var outer = ZipFile.Open(path, ZipArchiveMode.Create);
        inner.Position = 0;
        using var entry = outer.CreateEntry(ServedResourcePack.PackEntryName).Open();
        inner.CopyTo(entry);
    }

    private static Dictionary<string, string> ReadPack(string path)
    {
        using var outer = ZipFile.OpenRead(path);
        using var packStream = outer.GetEntry(ServedResourcePack.PackEntryName)!.Open();
        var buffer = new MemoryStream();
        packStream.CopyTo(buffer);
        buffer.Position = 0;
        using var pack = new ZipArchive(buffer, ZipArchiveMode.Read);
        return pack.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToDictionary(entry => entry.FullName, entry =>
        {
            using var reader = new StreamReader(entry.Open(), new UTF8Encoding(false));
            return reader.ReadToEnd();
        });
    }
}
