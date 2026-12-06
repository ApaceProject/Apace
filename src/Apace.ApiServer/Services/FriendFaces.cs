using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Services;

public sealed record FaceColors(int Skin, int Hair, int Eyes, int Mouth, int? Beard);

public static class FriendFaces
{
    public const int OffsetY = 0;
    public const int BlocksPerMeter = 33;
    public const int HeadSize = 8;
    public const int SubChunk = -1;

    private const int EyeWhite = 0xEEEEEE;
    private const int DefaultHair = 0x4A2F1C;
    private const int DefaultEyes = 0x3B5BA5;
    private const int MaxCached = 2000;
    private const long FreshMs = 10 * 60_000;
    private const string DefaultSkinPrefix = "00000000-0000-0000-0000-000000000000";

    private static readonly (string Name, int Data, int Rgb)[] Blocks =
    [
        .. Family("minecraft:concrete", [0xCFD5D6, 0xE06101, 0xA9309F, 0x2489C7, 0xF1AF15, 0x5EA919, 0xD6658F, 0x373A3E, 0x7D7D73, 0x157788, 0x64209C, 0x2D2F8F, 0x603C20, 0x495B24, 0x8E2121, 0x080A0F]),
        .. Family("minecraft:wool", [0xEAECED, 0xF17614, 0xBD44B3, 0x3AAFD9, 0xF9C628, 0x70B91A, 0xED8DAC, 0x3F4448, 0x8E8E87, 0x158A91, 0x792AAC, 0x35399D, 0x724728, 0x546D1B, 0xA02722, 0x141519]),
        .. Family("minecraft:stained_hardened_clay", [0xD1B2A1, 0xA15325, 0x95586C, 0x716D8A, 0xBA8523, 0x677535, 0xA14E4E, 0x392A23, 0x876B62, 0x565B5B, 0x764656, 0x4A3B5B, 0x4D3324, 0x4C532A, 0x8F3D2E, 0x251610]),
        ("minecraft:hardened_clay", 0, 0x985E43),
        ("minecraft:sandstone", 3, 0xE0D6AA),
    ];

    private static readonly Dictionary<Guid, string> AppPieceTypes = new()
    {
        [new("70be0801-a93f-4ce0-8e3f-7fdeac1e03b9")] = "persona_hair",
        [new("2bb1473b-9a5c-4eae-9fd5-82302a6aa3da")] = "persona_hair",
        [new("a0f263b3-e093-4c85-aadb-3759417898ff")] = "persona_eyes",
        [new("83c940ce-d7b8-4603-8d73-c1234e322cce")] = "persona_mouth",
        [new("52dd0726-cd68-4d7d-8561-515a4866de39")] = "persona_mouth",
        [new("0948e089-6f9c-40c1-886b-cd37add03f69")] = "persona_skin",
        [new("f1e4c577-19ba-4d77-9222-47f145857f78")] = "persona_skin",
        [new("80eda582-cda7-4fce-9d6f-89a60f2448f1")] = "persona_top",
        [new("b6702f0e-a4b5-497a-8820-6c8e3946bb55")] = "persona_top",
        [new("96db6e5b-dc69-4ebc-bd36-cb1b08ffb0f4")] = "persona_bottom",
        [new("49f93789-a512-4c47-95cb-0606cdc1c2be")] = "persona_bottom",
        [new("5f64b737-b88a-40ea-be1f-559840237146")] = "persona_feet",
        [new("68bfe60d-f30a-422f-b32c-72374ebdd057")] = "persona_feet",
    };

    private static readonly ConcurrentDictionary<string, (long At, string? Model)> Cache = [];

    public static bool TryGetFresh(string playerId, long now, out string? model)
    {
        if (Cache.TryGetValue(playerId, out var hit) && now - hit.At < FreshMs)
        {
            model = hit.Model;
            return true;
        }

        model = null;
        return false;
    }

    public static string? ModelFor(string playerId, PersonaProfiles profiles, long now)
    {
        FaceColors? colors = ReadColors(profiles);
        string? model = colors is null ? null : BuildModel(colors);
        if (Cache.Count >= MaxCached)
        {
            foreach (var stale in Cache.Where(entry => now - entry.Value.At >= FreshMs).ToList())
            {
                Cache.TryRemove(stale.Key, out _);
            }
        }

        Cache[playerId] = (now, model);
        return model;
    }

    public static void Forget(string playerId)
        => Cache.TryRemove(playerId, out _);

    internal static FaceColors? ReadColors(PersonaProfiles profiles)
        => ReadColors(profiles, PieceTypeOf);

    internal static FaceColors? ReadColors(PersonaProfiles profiles, Func<string, string?> pieceTypeOf)
    {
        string? slot = null;
        if (profiles.Objects.TryGetValue("personaProfile", out JsonElement index) && Entries(index).FirstOrDefault() is { ValueKind: JsonValueKind.Object } selected)
        {
            if (Text(selected, "typeId") == "skin" && Text(selected, "id") is { Length: > 0 } skinId && !skinId.StartsWith(DefaultSkinPrefix, StringComparison.Ordinal))
            {
                return null;
            }

            if (Text(selected, "lastUsedPersonaSlot") is { } last && last.LastIndexOf("persona", StringComparison.Ordinal) is int at and >= 0
                && int.TryParse(last[(at + "persona".Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                slot = $"personaProfile{number}";
            }
        }

        foreach (string? name in new[] { slot, "personaProfile2", "personaProfile3", "personaProfile4" })
        {
            if (name is null || !profiles.Objects.TryGetValue(name, out JsonElement persona))
            {
                continue;
            }

            JsonElement[] entries = Entries(persona);
            int? skin = entries.Select(entry => Color(Text(entry, "skcol"))).FirstOrDefault(color => color is not null);
            if (skin is null)
            {
                continue;
            }

            int? hair = null, eyes = null, mouth = null, beard = null;
            foreach (JsonElement entry in entries)
            {
                if (Text(entry, "id") is not { Length: > 0 } id || !entry.TryGetProperty("col", out JsonElement col) || col.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                int? first = col.EnumerateArray().Select(value => Color(value.ValueKind == JsonValueKind.String ? value.GetString() : null)).FirstOrDefault(color => color is not null);
                switch (pieceTypeOf(id))
                {
                    case "persona_hair":
                        hair ??= first;
                        break;
                    case "persona_eyes":
                        eyes ??= first;
                        break;
                    case "persona_mouth":
                        mouth ??= first;
                        break;
                    case "persona_facial_hair":
                        beard ??= first;
                        break;
                }
            }

            return new FaceColors(skin.Value, hair ?? DefaultHair, eyes ?? DefaultEyes, mouth ?? Shade(skin.Value, 0.7), beard);
        }

        return null;
    }

    internal static int[,] Front(FaceColors colors)
    {
        int s = colors.Skin, h = colors.Hair, e = colors.Eyes, w = EyeWhite, m = colors.Mouth, b = colors.Beard ?? s;
        return new[,]
        {
            { h, h, h, h, h, h, h, h },
            { h, h, h, h, h, h, h, h },
            { h, s, s, s, s, s, s, h },
            { s, s, s, s, s, s, s, s },
            { s, w, e, s, s, e, w, s },
            { s, s, s, Shade(s, 0.85), Shade(s, 0.85), s, s, s },
            { b, s, m, m, m, m, s, b },
            { b, b, b, b, b, b, b, b },
        };
    }

    internal static int SurfaceColor(FaceColors colors, int[,] front, int x, int y, int z)
    {
        int top = HeadSize - 1;
        if (y == top)
        {
            return colors.Hair;
        }

        if (z == 0)
        {
            return front[top - y, x];
        }

        if (y == 0)
        {
            return colors.Skin;
        }

        if (z == top)
        {
            return y >= 2 ? colors.Hair : colors.Skin;
        }

        return y >= 5 || (y == 4 && z >= 4) ? colors.Hair : colors.Skin;
    }

    internal static string BuildModel(FaceColors colors)
    {
        int[,] front = Front(colors);
        var palette = new List<(string Name, int Data)> { ("minecraft:air", 0) };
        var paletteIndex = new Dictionary<(string, int), int>();
        int[] blocks = new int[4096];
        for (int x = 0; x < HeadSize; x++)
        {
            for (int y = 0; y < HeadSize; y++)
            {
                for (int z = 0; z < HeadSize; z++)
                {
                    (string Name, int Data, int _) block = Nearest(SurfaceColor(colors, front, x, y, z));
                    if (!paletteIndex.TryGetValue((block.Name, block.Data), out int id))
                    {
                        id = palette.Count;
                        paletteIndex[(block.Name, block.Data)] = id;
                        palette.Add((block.Name, block.Data));
                    }

                    blocks[((16 - HeadSize + x) * 16 + y + OffsetY) * 16 + 15 - z] = id;
                }
            }
        }

        var model = new Dictionary<string, object>
        {
            ["format_version"] = 1,
            ["isNight"] = false,
            ["sub_chunks"] = new object[]
            {
                new Dictionary<string, object>
                {
                    ["position"] = new Dictionary<string, int> { ["x"] = SubChunk, ["y"] = 0, ["z"] = SubChunk },
                    ["block_palette"] = palette.Select(entry => new Dictionary<string, object> { ["name"] = entry.Name, ["data"] = entry.Data }).ToArray(),
                    ["blocks"] = blocks,
                },
            },
            ["blockEntities"] = Array.Empty<object>(),
            ["entities"] = Array.Empty<object>(),
        };
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(model)));
    }

    internal static (string Name, int Data, int Rgb) Nearest(int rgb)
    {
        (string Name, int Data, int Rgb) best = Blocks[0];
        double bestDistance = double.MaxValue;
        foreach (var block in Blocks)
        {
            double distance = Distance(rgb, block.Rgb);
            if (distance < bestDistance)
            {
                (best, bestDistance) = (block, distance);
            }
        }

        return best;
    }

    internal static int? Color(string? value)
    {
        if (value is not { Length: 9 } || value[0] != '#' || !uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb) || argb >> 24 == 0)
        {
            return null;
        }

        return (int)(argb & 0xFFFFFF);
    }

    private static double Distance(int a, int b)
    {
        (double l1, double a1, double b1) = Lab(a);
        (double l2, double a2, double b2) = Lab(b);
        return (l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2);
    }

    private static (double L, double A, double B) Lab(int rgb)
    {
        static double Linear(int channel)
        {
            double c = channel / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        static double F(double t)
        {
            return t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        }

        double r = Linear(rgb >> 16 & 0xFF), g = Linear(rgb >> 8 & 0xFF), b = Linear(rgb & 0xFF);
        double x = F((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047);
        double y = F(0.2126 * r + 0.7152 * g + 0.0722 * b);
        double z = F((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883);
        return (116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    private static int Shade(int rgb, double factor)
        => (int)((rgb >> 16 & 0xFF) * factor) << 16 | (int)((rgb >> 8 & 0xFF) * factor) << 8 | (int)((rgb & 0xFF) * factor);

    private static IEnumerable<(string Name, int Data, int Rgb)> Family(string name, int[] colors)
        => colors.Select((rgb, data) => (name, data, rgb));

    private static JsonElement[] Entries(JsonElement dataObject)
        => dataObject.ValueKind == JsonValueKind.Object
            && dataObject.TryGetProperty("personaCollection", out JsonElement collection)
            && collection.ValueKind == JsonValueKind.Object
            && collection.TryGetProperty("universalApp", out JsonElement entries)
            && entries.ValueKind == JsonValueKind.Array
                ? [.. entries.EnumerateArray()]
                : [];

    private static string? Text(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? PieceTypeOf(string id)
    {
        if (PersonaPieceTypes.TryResolvePiece(id, out PersonaPieceTypes.ResolvedPiece piece))
        {
            return piece.PieceType;
        }

        int end = id.IndexOf('/');
        return Guid.TryParse(end < 0 ? id : id[..end], out Guid pieceId) && AppPieceTypes.TryGetValue(pieceId, out string? type) ? type : null;
    }
}
