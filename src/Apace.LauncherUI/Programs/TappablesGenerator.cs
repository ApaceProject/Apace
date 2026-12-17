using Serilog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.LauncherUI.Services;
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
                        await HealMapThemeAsync(logger);
                    }
                    catch (Exception ex)
                    {
                        logger.Error($"Background pack re-injection failed: {ex.Message} - run Apply content on the Content page");
                    }
                });
            }
            else
            {
                // the pack carries the content already - still make sure its
                // GPS map palette carries the definition's map biome (an
                // injection predating the palettes leaves it plains)
                _ = Task.Run(() => HealMapTheme(logger));
            }
        }

        logger.Debug($"Running {DispName}");
        List<string> arguments =
        [
            $"--eventbus=localhost:{settings.EventBusPort}",
            $"--logger-url={Program.LoggerAddress}",
            $"--dir={Program.StaticDataDir}",
            // the generator heals the pool + catalog itself at start - it
            // needs the stored definition to do that without guessing
            $"--definition={Path.Combine(Program.DataDir, "content-update.json")}",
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

    /// <summary>
    /// Makes the served pack's GPS map palette carry the theme it should:
    /// the effective definition's map biome - unless a nether event window
    /// is running, in which case the generator owns the palette and it
    /// stays nether until the window ends. A pack injected before the map
    /// themes existed carries no themed palette, so the first component
    /// start after the update paints the map (the definition's winter, by
    /// default).
    /// </summary>
    private static async Task HealMapThemeAsync(ILogger logger)
        => await HealMapThemeAsyncCore(logger);

    private static void HealMapTheme(ILogger logger)
        => _ = HealMapThemeAsyncCore(logger);

    private static async Task HealMapThemeAsyncCore(ILogger logger)
    {
        try
        {
            string desired = ContentInjector.ResolveMapTheme(
                Services.ClientContentPackBuilder.LoadContentDefinition().MapBiome,
                U.CurrentTimeMillis());
            if (NetherWindowState.TryRead(Program.StaticDataDir) is { } window
                && NetherWindowState.IsActive(window, U.CurrentTimeMillis()))
            {
                // the nether event is running - the generator swaps the
                // palette and reverts it when the window ends
                desired = "nether";
            }

            string? current = ServedPackSurgery.TryReadStampMap(Services.ClientContentPackBuilder.ServedPackPath);
            if (current == desired)
            {
                return;
            }

            logger.Information($"The served pack's GPS map palette is '{current ?? "uninjected"}' but should be '{desired}' - swapping it in the background");
            await Services.ClientContentPackBuilder.ApplyMapThemeAsync(desired switch
            {
                "plains" => null,
                _ => desired,
            }, message => logger.Information(message));
        }
        catch (Exception ex)
        {
            logger.Error($"Could not heal the GPS map palette: {ex.Message}");
        }
    }
}
