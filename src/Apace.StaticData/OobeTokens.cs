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
            foreach (Entry entry in oobeFile?.Tokens ?? [])
            {
                if (string.IsNullOrWhiteSpace(entry.ClientType))
                {
                    throw new InvalidDataException("A token has no clientType");
                }

                if (_entries.Any(existing => existing.ClientType == entry.ClientType))
                {
                    continue;
                }

                _entries.Add(entry with { Items = entry.Items ?? [] });
            }
        }
        catch (Exception exception)
        {
            _entries.Clear();
            Error = $"{file}: {exception.Message}";
        }
    }

    public string? Error { get; }

    public IReadOnlyList<Entry> Tokens => _entries;

    public sealed record Entry(
        [property: JsonRequired] string ClientType,
        Dictionary<string, int>? Items = null,
        int Rubies = 0,
        int ExperiencePoints = 0,
        string? Note = null
    );

    private sealed record OobeFile(Entry[]? Tokens);
}
