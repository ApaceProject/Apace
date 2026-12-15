using Serilog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ILogger = Serilog.ILogger;

namespace Apace.LauncherUI.Programs;

internal static class TappablesGenerator
{
    public static readonly string ExeName = "TappablesGenerator" + (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : "");
    public const string DispName = "Tappable generator";

#pragma warning disable IDE0060 // Remove unused parameter
    public static bool Check(Settings settings, ILogger logger)
#pragma warning restore IDE0060 // Remove unused parameter
    {
        string exePath = Path.GetFullPath(Path.Combine(Program.ProgramsDir, ExeName));
        if (!File.Exists(exePath))
        {
            logger.Error($"{DispName} exe doesn't exits: {exePath}");
            return false;
        }

        return true;
    }

    public static Process? Run(Settings settings, ILogger logger)
    {
        if (settings.ModernMobs is true)
        {
            // The modern tappables pool lives in the container layer: an
            // image update (pull + up -d) wipes it while the served pack
            // survives on the persistent volume - and the save-settings
            // injection path only runs while the pack lacks the content,
            // so nothing would ever restore the pool. Rebuild it from the
            // effective definition so the generator always starts with a
            // complete modern pool.
            logger.Information("Modern mobs are on - refreshing the modern tappable pool from the content definition");
            try
            {
                Services.ClientContentPackBuilder.RefreshDefinitionData();
            }
            catch (Exception ex)
            {
                logger.Error($"Could not refresh the modern tappable pool: {ex.Message} - the generator starts with whatever pool is on disk");
            }

            // The served pack on the persistent volume can also lag the
            // definition after an image update (an old wave - or the same
            // wave with fixed animations). Re-inject it in the background
            // so clients pick the current content up on their next pack
            // sync, without any manual Apply; injections are serialized
            // against the settings-save path by the builder's own gate.
            if (!Services.ClientContentPackBuilder.ServedPackHasModernMobs())
            {
                logger.Information("The served resource pack lags the content definition - re-injecting it in the background");
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Services.ClientContentPackBuilder.InjectIntoServedPackAsync(_ => { });
                    }
                    catch (Exception ex)
                    {
                        logger.Error($"Background pack re-injection failed: {ex.Message} - run Apply content on the Content page");
                    }
                });
            }
        }

        logger.Debug($"Running {DispName}");
        List<string> arguments =
        [
            $"--eventbus=localhost:{settings.EventBusPort}",
            $"--logger-url={Program.LoggerAddress}",
            $"--dir={Program.StaticDataDir}",
        ];

        if (settings.WorkshopBoosts is true)
        {
            arguments.Add("--workshop-boosts");
        }

        if (settings.ModernMobs is true)
        {
            arguments.Add("--modern-mobs");
        }

        if (settings.TerrainTappables is true)
        {
            arguments.Add("--terrain-tappables");
        }

        return Process.Start(new ProcessStartInfo(Path.GetFullPath(Path.Combine(Program.ProgramsDir, ExeName)), arguments)
        {
            WorkingDirectory = Path.GetFullPath(Program.ProgramsDir),
            CreateNoWindow = false,
            UseShellExecute = true,
        });
    }
}
