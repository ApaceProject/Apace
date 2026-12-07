using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Apace.ApiServer.Services;

// the client only loads a skin pack whose contents.json lists signatures.json
public static class SkinPackPremiumLayout
{
    private const string InnerPackName = "spack0.zip";
    private const string SignaturesPath = "signatures.json";
    private const string LanguagesPath = "texts/languages.json";
    private const string TextsDirectory = "texts/";

    private static readonly DateTimeOffset EntryTimestamp = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, byte[]? Bytes)> Cache = new(StringComparer.Ordinal);

    public static bool TryGetWrapped(string zipPath, out byte[] wrapped)
    {
        wrapped = [];
        var info = new FileInfo(zipPath);
        if (Cache.TryGetValue(zipPath, out var cached) && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
        {
            wrapped = cached.Bytes ?? [];
            return cached.Bytes is not null;
        }

        byte[]? bytes;
        try
        {
            Dictionary<string, byte[]>? files = ReadFlatPack(File.ReadAllBytes(zipPath));
            bytes = files is null ? null : Wrap(files);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            bytes = null;
        }

        Cache[zipPath] = (info.Length, info.LastWriteTimeUtc, bytes);
        wrapped = bytes ?? [];
        return bytes is not null;
    }

    public static byte[] Wrap(Dictionary<string, byte[]> files)
    {
        byte[] manifest = files["manifest.json"];
        string packUuid = ReadPackUuid(manifest);

        var packFiles = new SortedDictionary<string, byte[]>(files, StringComparer.Ordinal);
        packFiles.TryAdd(LanguagesPath, Encoding.UTF8.GetBytes("[\"en_US\"]\n"));
        packFiles[SignaturesPath] = JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            new Dictionary<string, string>
            {
                ["hash"] = Convert.ToBase64String(SHA256.HashData(manifest)),
                ["path"] = "manifest.json",
            },
        });

        var listing = new List<(string Path, string? FileKey)>();
        var entries = new List<(string Path, byte[] Data)>();
        foreach ((string path, byte[] data) in packFiles)
        {
            if (IsEncrypted(path))
            {
                string key = FileKey(packUuid, path);
                entries.Add((path, PersonaContentCrypto.Encrypt(Encoding.ASCII.GetBytes(key), data, padToBlock: false)));
                listing.Add((path, key));
            }
            else
            {
                entries.Add((path, data));
                listing.Add((path, null));
            }
        }

        listing.Add((TextsDirectory, null));

        using var inner = new MemoryStream();
        using (var zip = new ZipArchive(inner, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry(TextsDirectory).LastWriteTime = EntryTimestamp;
            foreach ((string path, byte[] data) in entries)
            {
                AddEntry(zip, path, data, CompressionLevel.Optimal);
            }

            AddEntry(zip, "contents.json", PersonaContentCrypto.BuildContentsJson(packUuid, listing, padToBlock: false), CompressionLevel.Optimal);
        }

        using var outer = new MemoryStream();
        using (var zip = new ZipArchive(outer, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(zip, InnerPackName, inner.ToArray(), CompressionLevel.NoCompression);
        }

        return outer.ToArray();
    }

    private static Dictionary<string, byte[]>? ReadFlatPack(byte[] zipBytes)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            if (zip.GetEntry("manifest.json") is null || zip.GetEntry(InnerPackName) is not null)
            {
                return null;
            }

            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName == "contents.json")
                {
                    continue;
                }

                using var copy = new MemoryStream();
                using (Stream stream = entry.Open())
                {
                    stream.CopyTo(copy);
                }

                files[entry.FullName] = copy.ToArray();
            }

            return files;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static string ReadPackUuid(byte[] manifest)
    {
        ReadOnlyMemory<byte> json = manifest.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? manifest.AsMemory(3) : manifest;
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return document.RootElement.GetProperty("header").GetProperty("uuid").GetString()!;
    }

    private static bool IsEncrypted(string path)
        => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || path is "skins.json" or SignaturesPath;

    private static string FileKey(string packUuid, string path)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(packUuid + "/" + path));
        var key = new char[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = alphabet[hash[i] % alphabet.Length];
        }

        return new string(key);
    }

    private static void AddEntry(ZipArchive zip, string path, byte[] data, CompressionLevel level)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, level);
        entry.LastWriteTime = EntryTimestamp;
        using Stream stream = entry.Open();
        stream.Write(data);
    }
}
