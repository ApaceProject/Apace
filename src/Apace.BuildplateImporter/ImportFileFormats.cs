namespace Apace.BuildplateImporter;

// File formats accepted by the panel's buildplate import, kept here so the
// import page and the tests share one source of truth.
public static class ImportFileFormats
{
    public const string ApaceBuildplateExtension = ".buildplate";

    // .buildplate — the Apace buildplate format, exported into its exports
    // folder by the Apace Creator Mod. A regular ZIP (region files +
    // entities + metadata); optional extra entries such as preview.png are
    // dropped by the world-data loader like in any other import ZIP.
    public static bool IsApaceBuildplate(string fileName)
        => Extension(fileName) == ApaceBuildplateExtension;

    // .zip — the Apace/Vienna world-data ZIP.
    public static bool IsZip(string fileName)
        => Extension(fileName) == ".zip";

    // .json — a Project Earth buildplate (converted on import).
    public static bool IsProjectEarthJson(string fileName)
        => Extension(fileName) == ".json";

    // Everything the import accepts at all.
    public static bool IsAccepted(string fileName)
        => IsApaceBuildplate(fileName) || IsZip(fileName) || IsProjectEarthJson(fileName);

    // .buildplate and .zip both carry Apace/Vienna world data and go through
    // the same ZIP import path; only Project Earth JSON needs conversion.
    public static bool IsWorldDataZip(string fileName)
        => IsApaceBuildplate(fileName) || IsZip(fileName);

    private static string Extension(string fileName)
        => Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
}
