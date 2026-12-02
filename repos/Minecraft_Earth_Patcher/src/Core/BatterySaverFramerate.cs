namespace MCEPatcher.Core;

public static class BatterySaverFramerate
{
    private const long IosFileBase = 0x100000000;

    private sealed record Site(string Name, long Offset, string Expected, string Patched);

    private static readonly Site[] IosSites =
    [
        new("framerate limit extractor cached value", 0x101298944 - IosFileBase, "681240B9", "6BAAB797"),
        new("preferred framerate platform check", 0x1000832EC - IosFileBase, "20020037", "1B000014"),
        new("framerate helper", 0x1000832F0 - IosFileBase,
            "E8030091E00314AAD73BFF97E00340F9411D805273332194E10313AABA89A794F30740F9F30000B46822009109FD5FC82A0500D10AFD0BC8ABFFFF35A90000B4FD7B42A9F44F41A9FFC30091",
            "3F78007101020054FD7BBFA9FD030091600640F900E3FF97200100B45CB2FE97C13A80526F332194A00000B48589A794600000358107805202000014C1038052FD7BC1A8681240B9C0035FD6"),
        new("battery saver option default", 0x1008D0460 - IosFileBase, "E88F0039", "FF8F0039"),
    ];

    public static void PatchExecutable(string exePath)
    {
        string fileName = Path.GetFileName(exePath);
        using var stream = new FileStream(exePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var writes = new List<(long Offset, byte[] Data)>();
        foreach (var site in IosSites)
        {
            byte[] expected = Convert.FromHexString(site.Expected);
            byte[] patched = Convert.FromHexString(site.Patched);
            byte[] actual = new byte[expected.Length];
            stream.Seek(site.Offset, SeekOrigin.Begin);
            stream.ReadExactly(actual);
            if (actual.SequenceEqual(patched))
            {
                continue;
            }

            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidDataException($"Unexpected bytes at the {site.Name} 0x{site.Offset:X} in '{fileName}' (found {Convert.ToHexString(actual)}, expected {site.Expected}), the binary may be different from the supported version");
            }

            writes.Add((site.Offset, patched));
        }

        foreach (var (offset, data) in writes)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            stream.Write(data);
        }
    }
}
