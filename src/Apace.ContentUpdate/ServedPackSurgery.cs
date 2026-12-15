// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apace.ContentUpdate;

/// <summary>
/// Filesystem surgery on the served resource pack (staticdata/resourcepacks/
/// vanilla.zip): the extract-mutate-re-zip-swap cycle with a timestamped
/// backup, shared by the panel (whose builder owns the full injection
/// pipeline) and the tappables generator (which swaps the GPS map palette
/// when the nether event window opens and closes). The pack is guarded by
/// a cross-process named mutex: the panel's background injections, the
/// operator's pushes and the generator's event swaps all serialize
/// through it, so two processes never interleave a zip swap.
/// </summary>
public static class ServedPackSurgery
{
    private const string GateName = "apace-served-pack-swap";

    /// <summary>
    /// Runs an action while holding the cross-process pack gate. The panel's
    /// own in-process injection semaphore stays as it is - this only
    /// serializes the actual zip swaps across processes.
    /// </summary>
    public static T Gated<T>(Func<T> action)
    {
        using var mutex = new Mutex(initiallyOwned: false, name: GateName);
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(TimeSpan.FromSeconds(90));
        }
        catch (AbandonedMutexException)
        {
            // the previous holder died mid-swap; the pack is guarded by the
            // timestamped backups, so taking it over is safe
            acquired = true;
        }

        if (!acquired)
        {
            throw new TimeoutException("Another process is rewriting the served resource pack.");
        }

        return action();
    }

    /// <summary>
    /// Mutates the served pack's genoa.mcpack under the cross-process gate:
    /// extract to a temp directory, run the mutator over the extracted pack
    /// (palette swaps, stamp rewrites, manifest bumps), re-zip and swap the
    /// served file in, keeping the previous one as a timestamped backup.
    /// Returns false when there is no served pack yet.
    /// </summary>
    public static bool Mutate(string packPath, Action<string> mutate, Action<string>? log = null)
    {
        if (!File.Exists(packPath))
        {
            return false;
        }

        Gated(() =>
        {
            string workDir = Path.Combine(Path.GetTempPath(), $"apace-pack-{Guid.NewGuid():N}");
            try
            {
                using (var outer = ZipFile.OpenRead(packPath))
                {
                    var genoa = outer.GetEntry("genoa.mcpack")
                        ?? throw new InvalidOperationException("The served resource pack has no genoa.mcpack inside - it is not a Minecraft Earth resource pack.");
                    using var inner = new ZipArchive(genoa.Open(), ZipArchiveMode.Read);
                    inner.ExtractToDirectory(workDir, overwriteFiles: true);
                }

                mutate(workDir);

                string backup = packPath + ".bak-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Move(packPath, backup);

                string mcpackPath = Path.Combine(Path.GetTempPath(), $"genoa-{Guid.NewGuid():N}.mcpack");
                try
                {
                    ZipFile.CreateFromDirectory(workDir, mcpackPath);
                    using (var output = new FileStream(packPath, FileMode.Create, FileAccess.Write))
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                    {
                        zip.CreateEntryFromFile(mcpackPath, "genoa.mcpack");
                    }
                }
                finally
                {
                    File.Delete(mcpackPath);
                }

                log?.Invoke($"Served resource pack updated (previous one kept as {Path.GetFileName(backup)}).");
            }
            finally
            {
                try
                {
                    Directory.Delete(workDir, recursive: true);
                }
                catch
                {
                }
            }

            return true;
        });

        return true;
    }

    /// <summary>
    /// Swaps the served pack's GPS map palette to a theme (and stamps the
    /// pack's manifest version so clients re-download it). The nether
    /// event opens with <c>"nether"</c> and closes with the pack's
    /// steady-state theme.
    /// </summary>
    public static bool ApplyMapTheme(string packPath, string? theme, Action<string>? log = null)
        => Mutate(
            packPath,
            packDir =>
            {
                ContentInjector.ApplyBiomePalette(theme, packDir);
                ContentInjector.UpdateStampMap(packDir, theme);
                ContentInjector.BumpManifestVersion(packDir);
            },
            log);

    /// <summary>
    /// The map theme the served pack's stamp records, or null when the pack
    /// carries no stamp (never injected, or injected by an old pipeline).
    /// </summary>
    public static string? TryReadStampMap(string packPath)
    {
        if (!File.Exists(packPath))
        {
            return null;
        }

        try
        {
            using var outer = ZipFile.OpenRead(packPath);
            var genoa = outer.GetEntry("genoa.mcpack");
            if (genoa is null)
            {
                return null;
            }

            using var inner = new ZipArchive(genoa.Open(), ZipArchiveMode.Read);
            using var stamp = inner.GetEntry(ContentInjector.StampEntry)?.Open();
            if (stamp is null)
            {
                return null;
            }

            using var reader = new StreamReader(stamp);
            JsonNode? root = JsonNode.Parse(reader.ReadToEnd());
            return root?["map"]?.GetValue<string>();
        }
        catch
        {
            return null;
        }
    }
}
