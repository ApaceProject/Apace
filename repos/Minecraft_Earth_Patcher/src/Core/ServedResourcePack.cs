using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Serilog;

namespace MCEPatcher.Core;

public static class ServedResourcePack
{
    public const string PackEntryName = "genoa.mcpack";

    private const string UiPrefix = "ui/";
    private const string ManifestEntryName = "manifest.json";
    private const string ContentsEntryName = "contents.json";

    public sealed class Options
    {
        public bool FriendsScreens { get; init; }

        public bool RemoveSunsetButtons { get; init; }

        public int[]? HeaderVersion { get; init; }
    }

    public static int[] ReadHeaderVersion(string packPath)
    {
        using var outer = ZipFile.OpenRead(packPath);
        var packEntry = outer.GetEntry(PackEntryName) ?? throw new InvalidDataException($"'{packPath}' has no '{PackEntryName}' entry");
        using var packStream = packEntry.Open();
        using var buffer = new MemoryStream();
        packStream.CopyTo(buffer);
        buffer.Position = 0;

        using var pack = new ZipArchive(buffer, ZipArchiveMode.Read);
        var manifestEntry = pack.GetEntry(ManifestEntryName) ?? throw new InvalidDataException($"'{packPath}' has no '{ManifestEntryName}'");
        using var manifestStream = manifestEntry.Open();
        using var document = JsonDocument.Parse(manifestStream);
        int[] version = document.RootElement.GetProperty("header").GetProperty("version").EnumerateArray().Select(element => element.GetInt32()).ToArray();
        if (version.Length != 3)
        {
            throw new InvalidDataException($"The header version in '{packPath}' does not have three parts");
        }

        return version;
    }

    public static void Build(string inPath, string outPath, Options options)
    {
        if (string.Equals(Path.GetFullPath(inPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Input and output resource pack paths must be different");
        }

        string innerIn = outPath + ".source.tmp";
        string innerOut = outPath + ".pack.tmp";
        File.Delete(innerIn);
        File.Delete(innerOut);
        File.Delete(outPath);

        try
        {
            DateTimeOffset packTime;
            int packAttributes;

            using (var outer = ZipFile.OpenRead(inPath))
            {
                var packEntry = outer.GetEntry(PackEntryName) ?? throw new InvalidDataException($"'{inPath}' has no '{PackEntryName}' entry");
                if (outer.Entries.Count != 1)
                {
                    throw new InvalidDataException($"Expected only '{PackEntryName}' in '{inPath}', found {outer.Entries.Count} entries");
                }

                packTime = packEntry.LastWriteTime;
                packAttributes = packEntry.ExternalAttributes;

                using var source = packEntry.Open();
                using var target = File.Create(innerIn);
                source.CopyTo(target);
            }

            int changed = 0;
            var addedFiles = options.FriendsScreens ? FriendsScreensUi.ServedFiles() : [];

            using (var input = ZipFile.OpenRead(innerIn))
            using (var output = ZipFile.Open(innerOut, ZipArchiveMode.Create))
            {
                foreach (var entry in input.Entries)
                {
                    if (addedFiles.Any(file => file.Path == entry.FullName))
                    {
                        throw new InvalidDataException($"'{entry.FullName}' is already in the resource pack");
                    }

                    bool isDirectory = entry.FullName.EndsWith('/');
                    var level = isDirectory || entry.CompressedLength == entry.Length ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    var copy = output.CreateEntry(entry.FullName, level);
                    copy.LastWriteTime = entry.LastWriteTime;
                    copy.ExternalAttributes = entry.ExternalAttributes;

                    if (isDirectory)
                    {
                        continue;
                    }

                    using var source = entry.Open();
                    using var target = copy.Open();

                    if (TransformsEntry(entry.FullName, options))
                    {
                        using var reader = new StreamReader(source, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
                        string text = reader.ReadToEnd();
                        string patched = Transform(entry.FullName, text, options);
                        if (patched != text)
                        {
                            changed++;
                        }

                        target.Write(new UTF8Encoding(false).GetBytes(patched));
                    }
                    else
                    {
                        source.CopyTo(target);
                    }
                }

                foreach (var (path, data) in addedFiles)
                {
                    var addedEntry = output.CreateEntry(path, CompressionLevel.NoCompression);
                    addedEntry.LastWriteTime = packTime;
                    using var target = addedEntry.Open();
                    target.Write(data);
                    changed++;
                }
            }

            if (changed == 0)
            {
                throw new InvalidDataException("No resource pack file was changed; the pack may already be patched or the options select nothing");
            }

            using (var outer = ZipFile.Open(outPath, ZipArchiveMode.Create))
            {
                var packEntry = outer.CreateEntry(PackEntryName, CompressionLevel.Optimal);
                packEntry.LastWriteTime = packTime;
                packEntry.ExternalAttributes = packAttributes;

                using var target = packEntry.Open();
                using var source = File.OpenRead(innerOut);
                source.CopyTo(target);
            }
        }
        catch
        {
            File.Delete(outPath);
            throw;
        }
        finally
        {
            File.Delete(innerIn);
            File.Delete(innerOut);
        }
    }

    private static bool TransformsEntry(string name, Options options)
    {
        if (name == ManifestEntryName)
        {
            return options.HeaderVersion is not null;
        }

        if (name == ContentsEntryName)
        {
            return options.FriendsScreens;
        }

        if (!name.StartsWith(UiPrefix, StringComparison.Ordinal) || name.IndexOf('/', UiPrefix.Length) >= 0)
        {
            return false;
        }

        string fileName = name[UiPrefix.Length..];
        return (options.FriendsScreens && FriendsScreensUi.UiFileNames.Contains(fileName))
            || (options.RemoveSunsetButtons && SunsetButtons.GenoaUiFileNames.Contains(fileName));
    }

    private static string Transform(string name, string text, Options options)
    {
        if (name == ManifestEntryName)
        {
            return SetHeaderVersion(text, options.HeaderVersion!);
        }

        if (name == ContentsEntryName)
        {
            return FriendsScreensUi.AddToContents(text, FriendsScreensUi.ServedFiles().Select(file => file.Path));
        }

        string fileName = name[UiPrefix.Length..];
        if (options.FriendsScreens && FriendsScreensUi.UiFileNames.Contains(fileName))
        {
            text = FriendsScreensUi.ApplyToUiText(fileName, text);
        }

        if (options.RemoveSunsetButtons && SunsetButtons.GenoaUiFileNames.Contains(fileName))
        {
            try
            {
                text = SunsetButtons.ApplyToUiText(fileName, text);
            }
            catch (InvalidDataException exception)
            {
                Log.Warning($"Keeping the sunset information button in {fileName}: {exception.Message}");
            }
        }

        return text;
    }

    private static string SetHeaderVersion(string manifest, int[] version)
    {
        if (version.Length != 3)
        {
            throw new ArgumentException("The pack version must have three parts");
        }

        var matches = Regex.Matches(manifest, "(\"header\":\\{[^{}]*?\"version\":\\[)\\d+,\\d+,\\d+(\\])");
        if (matches.Count != 1)
        {
            throw new InvalidDataException($"Expected one header version in {ManifestEntryName}, found {matches.Count}");
        }

        var match = matches[0];
        return string.Concat(
            manifest.AsSpan(0, match.Groups[1].Index + match.Groups[1].Length),
            string.Join(',', version),
            manifest.AsSpan(match.Groups[2].Index));
    }
}
