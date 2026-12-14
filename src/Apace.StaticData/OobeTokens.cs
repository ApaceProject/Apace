using System.Text.Json.Serialization;
using Apace.Common;

namespace Apace.StaticData;

public sealed class OobeTokens
{
    public const string FileName = "oobe-tokens.json";

    private readonly List<Entry> _entries = [];

    internal OobeTokens(string dir)
    {
        string file = Path.Combine(dir, FileName);
        if (!File.Exists(file))
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(file);
            OobeFile? oobeFile = Json.Deserialize<OobeFile>(stream);
            CrystalAdventure = oobeFile?.CrystalAdventure;
            TutorialChallenge = oobeFile?.TutorialChallenge;
            foreach (Entry entry in oobeFile?.Tokens ?? [])
            {
                if (string.IsNullOrWhiteSpace(entry.ClientType))
                {
                    throw new InvalidDataException("A token has no clientType");
                }

                if (_entries.Any(existing => existing.ClientType == entry.ClientType && SameProperties(existing.ClientProperties, entry.ClientProperties)))
                {
                    continue;
                }

                _entries.Add(entry with { Items = entry.Items ?? [], ItemsOnGrant = entry.ItemsOnGrant ?? [] });
            }
        }
        catch (Exception exception)
        {
            _entries.Clear();
            CrystalAdventure = null;
            TutorialChallenge = null;
            Error = $"{file}: {exception.Message}";
        }
    }

    private static bool SameProperties(Dictionary<string, string>? a, Dictionary<string, string>? b)
        => (a ?? []).Count == (b ?? []).Count && (a ?? []).All(pair => (b ?? []).TryGetValue(pair.Key, out string? value) && value == pair.Value);

    public string? Error { get; }

    public IReadOnlyList<Entry> Tokens => _entries;

    public CrystalAdventureEntry? CrystalAdventure { get; private set; }

    public TutorialChallengeEntry? TutorialChallenge { get; private set; }

    public sealed record Entry(
        [property: JsonRequired] string ClientType,
        Dictionary<string, int>? Items = null,
        int Rubies = 0,
        int ExperiencePoints = 0,
        string? Note = null,
        Dictionary<string, int>? ItemsOnGrant = null,
        Dictionary<string, string>? ClientProperties = null
    );

    public sealed record CrystalAdventureEntry(
        string? TemplateId = null,
        string? Folder = null,
        string? Rarity = null,
        string? Note = null
    );

    public sealed record TutorialChallengeEntry(
        string? Duration = null,
        string? Type = null,
        string? Category = null,
        string? Rarity = null,
        string? Note = null
    );

    private sealed record OobeFile(Entry[]? Tokens, CrystalAdventureEntry? CrystalAdventure = null, TutorialChallengeEntry? TutorialChallenge = null);
}
