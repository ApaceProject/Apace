using Serilog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ILogger = Serilog.ILogger;

namespace Apace.LauncherUI.Programs;

internal static class ApiServer
{
    public static readonly string ExeName = "ApiServer" + (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : "");
    public const string DispName = "Api server";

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
        logger.Debug($"Running {DispName}");

        var arguments = new List<string>(8)
        {
            $"--port={settings.ApiPort}",
            $"--earth-db={settings.EarthDatabaseConnectionString}",
            $"--live-db={settings.LiveDatabaseConnectionString}",
            $"--eventbus=localhost:{settings.EventBusPort}",
            $"--objectstore=localhost:{settings.ObjectStorePort}",
            $"--logger-url={Program.LoggerAddress}",
            $"--dir={Program.StaticDataDir}",
            $"--playable-scale={settings.PlayableScale}",
            $"--adventure-blocks-per-meter={(settings.AdventureBlocksPerMeter ?? 1.0).ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            $"--skinpack-cache-budget-mb={settings.SkinPackCacheBudgetMb ?? 0}",
        };

        if (settings.OnlyAllowLocalLogin is true)
        {
            arguments.Add($"--local-login-only");
        }

        if (settings.HealthResetsEachSession is true)
        {
            arguments.Add("--health-resets-each-session");
        }

        if (settings.FriendsEnabled is true)
        {
            arguments.Add("--friends-enabled");
            if (settings.FriendsOwnPlateTitles is true)
            {
                arguments.Add("--friends-own-plate-titles");
            }

            if (settings.FriendsScreens is true)
            {
                arguments.Add("--friends-screens");
            }
        }

        bool prefixedRoute = settings.ResourcePackPrefixedRoute is true;
        if (Services.ServedPackBuilder.Ensure(settings.FriendsEnabled is true && settings.FriendsScreens is true, settings.RemoveSunsetButtons is true, logger) is { } servedPack)
        {
            arguments.Add($"--resource-pack={servedPack}");
            prefixedRoute = true;
        }

        if (!string.IsNullOrWhiteSpace(settings.ResourcePackVersion))
        {
            arguments.Add($"--resource-pack-version={settings.ResourcePackVersion}");
        }

        if (prefixedRoute)
        {
            arguments.Add("--resource-pack-prefixed-route");
        }

        if (settings.TutorialEnabled is not false)
        {
            arguments.Add("--tutorial-enabled");
            if (settings.TutorialForEveryone is true)
            {
                arguments.Add("--tutorial-for-everyone");
            }
        }

        if (settings.WorkshopBoosts is true)
        {
            arguments.Add("--workshop-boosts");
        }

        // The welcome plate: every account registered while this is set
        // receives this template buildplate.
        if (!string.IsNullOrWhiteSpace(settings.StarterBuildplateId))
        {
            arguments.Add($"--starter-buildplate={settings.StarterBuildplateId}");
        }

        // The assets dir is always passed so the CDN controllers can serve the
        // persona binaries, thumbnails and skin packs from the data volume.
        // Startup never depends on these assets — their download sources are
        // dead and the live marketplace sync replaces the legacy pieces.
        arguments.Add($"--mojang-assets-dir={Apace.LauncherUI.Services.MojangAssetPaths.MojangAssetsDir}");

        // Live persona marketplace: serve the panel-synced live catalog (unlock-all
        // offer, lazy binary probe) instead of the dead legacy 1P persona items.
        if (settings.LivePersonaCatalog is not false)
        {
            arguments.Add("--live-persona-catalog");
        }

        return Process.Start(new ProcessStartInfo(Path.GetFullPath(Path.Combine(Program.ProgramsDir, ExeName)), arguments)
        {
            WorkingDirectory = Path.GetFullPath(Program.ProgramsDir),
            CreateNoWindow = false,
            UseShellExecute = true,
        });
    }
}
