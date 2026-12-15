using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MCEPatcher.Core;

public static class FriendsScreensUi
{
    public const string MapUiFileName = "gps_overlay.json";
    public const string BuildplatesUiFileName = "gps_buildplates.json";
    public const string CrystalsUiFileName = CrystalSlots.UiFileName;
    public const string LanguagesFileName = "languages.json";

    public static readonly string[] UiFileNames = [MapUiFileName, BuildplatesUiFileName, CrystalsUiFileName];

    public static readonly string[] ClientLanguages =
    [
        "en_US", "en_GB", "de_DE", "es_ES", "es_MX", "fr_FR", "fr_CA", "it_IT", "ja_JP", "ko_KR",
        "pt_BR", "pt_PT", "ru_RU", "zh_CN", "zh_TW", "nl_NL", "bg_BG", "cs_CZ", "da_DK", "el_GR",
        "fi_FI", "hu_HU", "id_ID", "nb_NO", "pl_PL", "sk_SK", "sv_SE", "tr_TR", "uk_UA",
    ];

    private const string ScreensResourceName = "MCEPatcher.Core.FriendsScreens.gps_buildplates.friends.json";
    private const string MapMarker = "friends_compass_button";
    private const string BuildplatesMarker = "gps_friends_page_screen";
    private const string BuildplatesAnchor = "  \"gps_buildplates_overlay@genoa_common.genoa_base_screen\": {";
    private const string CrystalsMarker = FriendsScreens.FriendsOnlineButtonName;
    private const string FriendsButtonName = "button.purchase_rubies";
    private const string FriendsOnlineButtonKey = "apace.friends.online.button";
    private const string SearchModalTitleKey = "buildplate.modal.nameedit.title";

    private static readonly (string Expected, string Replacement)[] MapReplacements =
    [
        (
            "{ \"gps_compass_button@genoa_gps.gps_compass_button\": {} },",
            "{ \"gps_compass_button@genoa_gps.gps_compass_button\": {} },\n" +
            "      { \"friends_button_panel@genoa_gps.friends_button_panel\": {} },"
        ),
        (
            "\"wallet@genoa_store.currency_container\": {",
            "\"wallet@genoa_store.currency_container\": {\n" +
            "                      \"$currency_button_name\": \"button.navigate_store\","
        ),
        (
            "\"gps_compass_button@common_buttons.transparent_content_button\": {",
            "\"friends_button_panel\": {\n" +
            "    \"type\": \"panel\",\n" +
            "    \"size\": [ \"100%\", 52 ],\n" +
            "    \"controls\": [\n" +
            "      { \"friends_button@genoa_gps.friends_compass_button\": {} }\n" +
            "    ]\n" +
            "  },\n" +
            "\n" +
            "  \"friends_compass_button@common_buttons.transparent_content_button\": {\n" +
            "    \"$button_content\": \"genoa_gps.friends_compass_icon\",\n" +
            "    \"size\": [ 48, 48 ],\n" +
            "    \"anchor_from\": \"bottom_middle\",\n" +
            "    \"anchor_to\": \"bottom_middle\",\n" +
            $"    \"$pressed_button_name\": \"{FriendsButtonName}\",\n" +
            "    \"$default_button_texture\": \"\",\n" +
            "    \"$hover_button_texture\": \"\",\n" +
            "    \"$pressed_button_texture\": \"\",\n" +
            "    \"$locked_button_texture\": \"\"\n" +
            "  },\n" +
            "\n" +
            "  \"friends_compass_icon\": {\n" +
            "    \"type\": \"image\",\n" +
            "    \"texture\": \"textures/ui/header_icons/friends\",\n" +
            "    \"size\": [ \"100%\", \"100%\" ],\n" +
            "    \"bilinear\": true\n" +
            "  },\n" +
            "\n" +
            "  \"gps_compass_button@common_buttons.transparent_content_button\": {"
        ),
    ];

    private static readonly (string Expected, string Replacement)[] CrystalsReplacements =
    [
        (
            "\"$button_text\": \"adventure.crystals.scanCode\"",
            "\"$button_text\": \"adventure.crystals.scanCode\"\n" +
            "        }\n" +
            "      },\n" +
            "      {\n" +
            "        \"pad_1\": {\n" +
            "          \"type\": \"panel\",\n" +
            "          \"size\": [ \"100%\", 20 ]\n" +
            "        }\n" +
            "      },\n" +
            "      {\n" +
            "        \"friends_online_button@genoa_common.button\": {\n" +
            "          \"size\": [ \"100%\", 60 ],\n" +
            $"          \"$pressed_button_name\": \"{FriendsScreens.FriendsOnlineButtonName}\",\n" +
            "          \"$button_content_image_texture\": \"textures/ui/header_icons/earth\",\n" +
            $"          \"$button_text\": \"{FriendsOnlineButtonKey}\""
        ),
    ];

    private static readonly (string Key, string English, string Danish)[] Texts =
    [
        ("apace.friends.header", "Friends", "Venner"),
        ("apace.friends.intro", "Answer invites, add players you have met, and tap a friend to see more.", "Svar på invitationer, tilføj spillere, du har mødt, og tryk på en ven for at se mere."),
        ("apace.friends.online.header", "Friends online", "Venner online"),
        ("apace.friends.online.intro", "Friends who are playing right now. Tap Join to build together.", "Venner, der spiller lige nu. Tryk Deltag for at bygge sammen."),
        (FriendsOnlineButtonKey, "Friends online", "Venner online"),
        ("apace.friends.status.invite", "Wants to be friends", "Vil være venner"),
        ("apace.friends.status.friend", "Friend", "Ven"),
        ("apace.friends.status.add", "Seen recently", "Set for nylig"),
        ("apace.friends.status.sent", "Invite sent", "Invitation sendt"),
        ("apace.friends.status.playing", "Playing now", "Spiller nu"),
        ("apace.friends.status.adventure", "In an adventure", "I et eventyr"),
        ("apace.friends.status.found", "Add as friend", "Tilføj som ven"),
        ("apace.friends.session.hint", "Tap Join to play together.", "Tryk Deltag for at spille sammen."),
        ("apace.friends.search.title", "Find a player", "Find en spiller"),
        ("apace.friends.search.hint", "Search by name", "Søg efter navn"),
        ("apace.friends.search.none.title", "No players found", "Ingen spillere fundet"),
        ("apace.friends.search.none.body", "Try another part of the name, at least two letters.", "Prøv en anden del af navnet, mindst to bogstaver."),
        ("apace.friends.search.limited.title", "Too many searches", "For mange søgninger"),
        ("apace.friends.search.limited.body", "Wait a minute and try again.", "Vent et minut, og prøv igen."),
        (SearchModalTitleKey, "Find a player", "Find en spiller"),
        ("apace.friends.action.join", "Join", "Deltag"),
        ("apace.friends.action.remove", "Remove friend", "Fjern ven"),
        ("apace.friends.action.back", "Back to friends", "Tilbage til venner"),
        ("apace.friends.confirm.title", "Remove as a friend?", "Fjern som ven?"),
        ("apace.friends.confirm.yes", "Remove", "Fjern"),
        ("apace.friends.empty.title", "No friends yet", "Ingen venner endnu"),
        ("apace.friends.empty.body", "Players you meet show up here, so you can add them.", "Spillere, du møder, dukker op her, så du kan tilføje dem."),
        ("apace.friends.online.empty.title", "No friends online", "Ingen venner online"),
        ("apace.friends.online.empty.body", "When a friend starts playing, they show up here.", "Når en ven begynder at spille, dukker de op her."),
        ("apace.friends.loading", "Loading friends...", "Henter venner..."),
    ];

    public static void ApplyUi(string uiDirectory)
    {
        foreach (var fileName in UiFileNames)
        {
            string path = Path.Combine(uiDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"UI file not found at '{path}'");
            }

            string text = File.ReadAllText(path);
            string patched = ApplyToUiText(fileName, text);
            if (text != patched)
            {
                File.WriteAllText(path, patched);
            }
        }
    }

    public static string ApplyToUiText(string fileName, string text) => fileName switch
    {
        MapUiFileName => ApplyToText(text, MapMarker, MapReplacements, fileName),
        BuildplatesUiFileName => ApplyToBuildplates(text),
        CrystalsUiFileName => ApplyToText(text, CrystalsMarker, CrystalsReplacements, fileName),
        _ => throw new ArgumentException($"'{fileName}' is not a friends screens UI file", nameof(fileName)),
    };

    public static IReadOnlyList<string> ApplyLang(string textsDirectory)
    {
        string languagesPath = Path.Combine(textsDirectory, LanguagesFileName);
        if (!File.Exists(languagesPath))
        {
            throw new FileNotFoundException($"Language list not found at '{languagesPath}'");
        }

        var languages = Regex.Matches(File.ReadAllText(languagesPath), "\"([A-Za-z]{2}_[A-Za-z]{2})\"").Select(match => match.Groups[1].Value).Distinct().ToArray();
        if (!languages.Contains("en_US"))
        {
            throw new InvalidDataException($"'{languagesPath}' does not list en_US");
        }

        var changed = new List<string>();
        foreach (var language in languages)
        {
            string path = Path.Combine(textsDirectory, language + ".lang");
            if (!File.Exists(path))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(path);
            bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var encoding = new UTF8Encoding(false);
            string text = encoding.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
            string patched = text;

            foreach (var (key, value) in ValuesFor(language))
            {
                patched = SetLangValue(patched, key, value, Path.GetFileName(path));
            }

            if (patched == text)
            {
                continue;
            }

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                if (hasBom)
                {
                    stream.Write([0xEF, 0xBB, 0xBF]);
                }

                stream.Write(encoding.GetBytes(patched));
            }

            changed.Add(language + ".lang");
        }

        return changed;
    }

    public static IReadOnlyList<(string Path, byte[] Data)> ServedFiles()
    {
        var encoding = new UTF8Encoding(false);
        var files = new List<(string Path, byte[] Data)>();
        foreach (var language in ClientLanguages)
        {
            files.Add(($"texts/{language}.lang", encoding.GetBytes(string.Concat(ValuesFor(language).Select(value => $"{value.Key}={value.Value}\n")))));
        }

        files.Add(($"texts/{LanguagesFileName}", encoding.GetBytes("[\n  " + string.Join(",\n  ", ClientLanguages.Select(language => $"\"{language}\"")) + "\n]\n")));
        return files;
    }

    public static string Revision()
    {
        var content = new StringBuilder();
        foreach (var (expected, replacement) in MapReplacements.Concat(CrystalsReplacements).Append((BuildplatesAnchor, LoadScreens())))
        {
            content.Append(expected).Append('\0').Append(replacement).Append('\0');
        }

        foreach (var (path, data) in ServedFiles())
        {
            content.Append(path).Append('\0').Append(Encoding.UTF8.GetString(data)).Append('\0');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
    }

    public static string AddToContents(string contents, IEnumerable<string> paths)
    {
        var end = Regex.Match(contents, @"\}(\s*\]\s*\}\s*)$");
        if (!end.Success)
        {
            throw new InvalidDataException("contents.json does not end with its content list");
        }

        string newLine = contents.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var added = new StringBuilder();
        foreach (string path in paths)
        {
            if (contents.Contains($"\"{path}\"", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"contents.json already lists '{path}'");
            }

            added.Append($"}}, {newLine}        {{{newLine}            \"path\": \"{path}\"{newLine}        ");
        }

        return string.Concat(contents.AsSpan(0, end.Index), added.ToString(), contents.AsSpan(end.Index));
    }

    private static IEnumerable<(string Key, string Value)> ValuesFor(string language)
        => Texts.Select(text => (text.Key, language == "da_DK" ? text.Danish : text.English));

    private static string ApplyToBuildplates(string text)
    {
        if (text.Contains(BuildplatesMarker, StringComparison.Ordinal))
        {
            return text;
        }

        string screens = LoadScreens();
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (newLine != "\n")
        {
            screens = screens.Replace("\n", newLine, StringComparison.Ordinal);
        }

        return ApplyToText(text, BuildplatesMarker, [(BuildplatesAnchor, screens + BuildplatesAnchor)], BuildplatesUiFileName);
    }

    private static string LoadScreens()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ScreensResourceName)
            ?? throw new InvalidOperationException($"Resource '{ScreensResourceName}' is missing");
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        string text = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

        if (!text.StartsWith('{') || !text.EndsWith('}'))
        {
            throw new InvalidDataException($"Resource '{ScreensResourceName}' is not a JSON object");
        }

        return text[1..^1].Trim('\n') + ",\n\n";
    }

    private static string ApplyToText(string text, string marker, (string Expected, string Replacement)[] replacements, string fileName)
    {
        if (text.Contains(marker, StringComparison.Ordinal))
        {
            return text;
        }

        foreach (var (expected, _) in replacements)
        {
            int count = Count(text, expected);
            if (count != 1)
            {
                throw new InvalidDataException($"Expected '{expected}' once in {fileName}, found it {count} times; the file may be different from the supported version");
            }
        }

        foreach (var (expected, replacement) in replacements)
        {
            text = text.Replace(expected, replacement, StringComparison.Ordinal);
        }

        return text;
    }

    private static string SetLangValue(string text, string key, string value, string fileName)
    {
        var matches = Regex.Matches(text, $"^{Regex.Escape(key)}=", RegexOptions.Multiline);

        if (matches.Count > 1)
        {
            throw new InvalidDataException($"Expected '{key}' at most once in {fileName}, found it {matches.Count} times");
        }

        if (matches.Count == 0)
        {
            string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            if (text.Length > 0 && !text.EndsWith('\n'))
            {
                text += newLine;
            }

            return text + $"{key}={value}{newLine}";
        }

        int start = matches[0].Index + matches[0].Length;
        int end = text.IndexOfAny(['\t', '\r', '\n'], start);
        if (end < 0)
        {
            end = text.Length;
        }

        return string.Concat(text.AsSpan(0, start), value, text.AsSpan(end));
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
