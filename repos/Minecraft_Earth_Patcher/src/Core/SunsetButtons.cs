using System.Text.RegularExpressions;

namespace MCEPatcher.Core;

public static class SunsetButtons
{
    public const string StoreUiFileName = "genoa_store.json";

    private const string ButtonControl = "\"sunset_information_buttton@genoa_common.button\": {";
    private const string SettingsControl = "\"sunset_information@genoa_settings_common.genoa_setting_main\": {";
    private const string Ignored = "\"ignored\": true,";

    private static readonly Dictionary<string, (string Control, int Count)> GenoaFiles = new(StringComparer.Ordinal)
    {
        ["genoa_crafting.json"] = (ButtonControl, 1),
        ["genoa_smelting.json"] = (ButtonControl, 1),
        ["genoa_potions.json"] = (ButtonControl, 2),
        ["genoa_settings.json"] = (SettingsControl, 1),
    };

    public static IReadOnlyCollection<string> GenoaUiFileNames => GenoaFiles.Keys;

    public static void ApplyGenoaUi(string uiDirectory)
    {
        foreach (var fileName in GenoaFiles.Keys)
        {
            Apply(uiDirectory, fileName);
        }
    }

    public static void ApplyStoreUi(string uiDirectory) => Apply(uiDirectory, StoreUiFileName);

    public static string ApplyToUiText(string fileName, string text)
    {
        var (control, count) = fileName == StoreUiFileName
            ? (ButtonControl, 1)
            : GenoaFiles.TryGetValue(fileName, out var entry)
                ? entry
                : throw new ArgumentException($"'{fileName}' has no sunset information button", nameof(fileName));

        var pattern = new Regex($"^([ \\t]*){Regex.Escape(control)}(\\r?\\n)(?![ \\t]*{Regex.Escape(Ignored)})([ \\t]*)", RegexOptions.Multiline);
        var patched = new Regex($"{Regex.Escape(control)}\\r?\\n[ \\t]*{Regex.Escape(Ignored)}");

        int done = patched.Matches(text).Count;
        int open = pattern.Matches(text).Count;
        if (done == count && open == 0)
        {
            return text;
        }

        if (done != 0 || open != count)
        {
            throw new InvalidDataException($"Expected {count} sunset information button(s) in {fileName}, found {open} (and {done} already hidden); the file may be different from the supported version");
        }

        return pattern.Replace(text, match => $"{match.Groups[1].Value}{control}{match.Groups[2].Value}{match.Groups[3].Value}{Ignored}{match.Groups[2].Value}{match.Groups[3].Value}");
    }

    private static void Apply(string uiDirectory, string fileName)
    {
        string path = Path.Combine(uiDirectory, fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"UI file '{fileName}' not found", path);
        }

        string text = File.ReadAllText(path);
        string patched = ApplyToUiText(fileName, text);
        if (patched != text)
        {
            File.WriteAllText(path, patched);
        }
    }
}
