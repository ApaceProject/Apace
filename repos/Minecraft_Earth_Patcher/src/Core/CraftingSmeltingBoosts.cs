namespace MCEPatcher.Core;

public static class CraftingSmeltingBoosts
{
    private const long AndroidOffset = 0x262AE6C;
    private const long IosOffset = 0x168C530;

    public static void PatchLibgenoa(string libgenoaPath)
        => Apply(libgenoaPath, AndroidOffset, [0xC8, 0xFC, 0x01, 0xD0], [0x3E, 0x00, 0x00, 0x14]);

    public static void PatchExecutable(string exePath)
        => Apply(exePath, IosOffset, [0xE8, 0x8D, 0x01, 0xD0], [0x4A, 0x00, 0x00, 0x14]);

    private static void Apply(string path, long offset, byte[] original, byte[] patched)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        byte[] actual = new byte[original.Length];
        stream.Seek(offset, SeekOrigin.Begin);
        stream.ReadExactly(actual);
        if (actual.SequenceEqual(patched))
        {
            return;
        }

        if (!actual.SequenceEqual(original))
        {
            throw new InvalidDataException($"Unexpected bytes at the crafting and smelting boost filter 0x{offset:X} in '{Path.GetFileName(path)}' (found {Convert.ToHexString(actual)}, expected {Convert.ToHexString(original)}), the binary may be different from the supported version");
        }

        stream.Seek(offset, SeekOrigin.Begin);
        stream.Write(patched);
    }
}
