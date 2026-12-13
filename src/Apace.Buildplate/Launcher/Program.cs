using CommandLine;
using Serilog;
using System.Diagnostics;
using Apace.Common;
using Apace.Common.Utils;
using Apace.EventBus.Client;
using System.Globalization;

namespace Apace.Buildplate.Launcher;

internal static class Program
{
    internal static string StaticDataPath = "./staticdata";

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    private sealed class Options
    {
        [Option("eventbus", Default = "localhost:5532", Required = false, HelpText = "Event bus address")]
        public string EventBusConnectionString { get; set; }
        [Option("publicAddress", Required = true, HelpText = "Public server address to report in instance info")]
        public string PublicAddress { get; set; }
        [Option("bridgePort", Default = Starter.DEFAULT_BRIDGE_PORT, Required = false, HelpText = "Public Bedrock bridge port, both listened on by the persistent bridge and reported to clients in instance info")]
        public int BridgePort { get; set; }
        [Option("bridgeJar", Required = true, HelpText = "Fountain bridge JAR file")]
        public string BridgeJar { get; set; }
        [Option("serverTemplateDir", Required = true, HelpText = "Minecraft/Fabric server template directory, containing the Fabric JAR, mods, and libraries")]
        public string ServerTemplateDir { get; set; }
        [Option("fabricJarName", Required = true, HelpText = "Name of the Fabric JAR to run within the server template directory")]
        public string FabricJarName { get; set; }
        [Option("connectorPluginJar", Required = true, HelpText = "Fountain connector plugin JAR")]
        public string ConnectorPluginJar { get; set; }
        [Option("persistentFabricDir", Default = "./persistent_fabric", Required = false, HelpText = "Working directory for the persistent Fabric server")]
        public string PersistentFabricDir { get; set; }

        [Option("dir", Default = "./staticdata", Required = false, HelpText = "Static data path")]
        public string StaticDataPath { get; set; }

        [Option("logger-url", Default = null, Required = false, HelpText = "Url to send logs to")]
        public string? LoggerUrl { get; set; }

        [Option("javaLastSignal", Default = null, Required = false, HelpText = "Java-last start coordination (panel Start-All flow only): wait for this file to appear before starting the persistent Fabric server and bridge — the Apace panel writes it once every other component is up, so the java server always boots last. Without the argument the previous behavior applies (start right after the EULA gate).")]
        public string? JavaLastSignalFile { get; set; }
    }
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

    private static async Task<int> Main(string[] args)
    {
        if (!Debugger.IsAttached)
        {
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                Log.Fatal($"Unhandled exception: {e.ExceptionObject}");
                Log.CloseAndFlush();
                Environment.Exit(1);
            };
        }

        ParserResult<Options> res = Parser.Default.ParseArguments<Options>(args);

        Options options;
        if (res is Parsed<Options> parsed)
        {
            options = parsed.Value;
        }
        else if (res is NotParsed<Options> notParsed)
        {
            if (res.Errors.Any(error => error is HelpRequestedError))
            {
                return 0;
            }
            else if (res.Errors.Any(error => error is VersionRequestedError))
            {
                return 0;
            }
            else
            {
                return 1;
            }
        }
        else
        {
            return 1;
        }

        StaticDataPath = options.StaticDataPath;

        var loggerConfig = new LoggerConfiguration()
            .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
            .WriteTo.File("logs/buildplate_launcher/log.txt", rollingInterval: RollingInterval.Day, rollOnFileSizeLimit: true, fileSizeLimitBytes: 8338607, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}", formatProvider: CultureInfo.InvariantCulture)
            .Enrich.WithProperty("ComponentName", "BuildplateLauncher");

        if (!string.IsNullOrWhiteSpace(options.LoggerUrl))
        {
            loggerConfig.WriteTo.Http(options.LoggerUrl, 10 * 1024 * 1024);
        }

        loggerConfig.MinimumLevel.Debug();
        var log = loggerConfig.CreateLogger();

        Log.Logger = log;

        Log.Information("Connecting to event bus");
        EventBusClient eventBusClient;
        try
        {
            eventBusClient = await EventBusClient.ConnectAsync(options.EventBusConnectionString);
        }
        catch (EventBusClientException ex)
        {
            Log.Fatal($"Could not connect to event bus: {ex}");
            Log.CloseAndFlush();
            return 1;
        }

        Log.Information("Connected to event bus");

        string javaCmd = JavaLocator.Locate();

        var serverTemplateDir = new DirectoryInfo(options.ServerTemplateDir);
        var fountainBridgeJar = new FileInfo(options.BridgeJar);
        var connectorPluginJar = new FileInfo(options.ConnectorPluginJar);

        var persistentProcessManager = new PersistentProcessManager(
            javaCmd,
            options.FabricJarName,
            serverTemplateDir,
            options.PersistentFabricDir,
            fountainBridgeJar,
            connectorPluginJar,
            options.EventBusConnectionString,
            options.PublicAddress,
            options.BridgePort,
            eventBusClient
        );

        Log.Information($"Public bridge port: {options.BridgePort}");

        // Minecraft EULA gate: the persistent Fabric server (and the bridge
        // that tunnels it) is NEVER started before the EULA is accepted —
        // normally the Apace panel writes 'eula=true' (its EULA dialog) before
        // this launcher even runs; this wait is the defense in depth for
        // manual/edge launches. Holds here (cheap file poll) until the EULA is
        // accepted, then continues as usual.
        if (!persistentProcessManager.IsEulaAccepted())
        {
            Log.Warning("Minecraft EULA is not accepted — the persistent Fabric server and bridge will NOT be started until 'eula=true' is written to the server's eula.txt (accept the EULA in the Apace panel's EULA dialog). Waiting...");
            while (!persistentProcessManager.IsEulaAccepted())
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
            }

            Log.Information("Minecraft EULA accepted");
        }

        // The adventure-chests mod reads creator adventure definitions from
        // <persistent Fabric dir>/config/adventure_chests — the launcher copies
        // each adventure plate's adventure.json there when its instance starts.
        string adventureDefinitionsDir = Path.Combine(options.PersistentFabricDir, "config", "adventure_chests");
        var starter = new Starter(eventBusClient, options.EventBusConnectionString, options.PublicAddress, options.BridgePort, adventureDefinitionsDir);
        var instanceManager = await InstanceManager.CreateAsync(eventBusClient, starter, options.PublicAddress, persistentProcessManager);

        // Java-last start coordination (panel whole-stack start flow only,
        // --javaLastSignal passed by the panel's ServerManager): hold the
        // persistent Fabric server and bridge back until the panel signals
        // that EVERY other component (event bus, object store, buildplate
        // launcher, api server, tappables generator, tile renderer) is up, so
        // the java server always boots LAST. Direct/manual launcher runs keep
        // the previous behavior (start right after the EULA gate). Fail-open
        // after a generous fallback timeout, so a panel that died mid-start
        // cannot leave the java server down forever.
        if (!string.IsNullOrWhiteSpace(options.JavaLastSignalFile))
        {
            const int fallbackTimeoutSeconds = 300;
            const int progressLogSeconds = 30;

            Log.Information("Java-last start coordination active — waiting for the panel start signal ({File})", options.JavaLastSignalFile);

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var lastProgressLog = TimeSpan.Zero;

            while (!File.Exists(options.JavaLastSignalFile))
            {
                if (stopwatch.Elapsed >= TimeSpan.FromSeconds(fallbackTimeoutSeconds))
                {
                    Log.Error("Java-last start signal did not arrive within {Seconds}s — starting the persistent Fabric server anyway (the panel may have died mid-start)", fallbackTimeoutSeconds);
                    break;
                }

                if (stopwatch.Elapsed - lastProgressLog >= TimeSpan.FromSeconds(progressLogSeconds))
                {
                    Log.Information("Still waiting for the panel start signal before starting the persistent Fabric server ({Elapsed:F0}s)", stopwatch.Elapsed.TotalSeconds);
                    lastProgressLog = stopwatch.Elapsed;
                }

                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            if (File.Exists(options.JavaLastSignalFile))
            {
                // Consume the signal so a later (re)started launcher never
                // mistakes it for a fresh one.
                try
                {
                    File.Delete(options.JavaLastSignalFile);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Log.Warning(exception, "Could not delete the consumed java-last start signal {File}", options.JavaLastSignalFile);
                }

                Log.Information("Panel start signal received, starting the persistent Fabric server (java last)");
            }
        }

        Log.Information("Starting persistent Fabric server");
        await persistentProcessManager.StartFabricAsync();

        Log.Information("Starting persistent bridge");
        await persistentProcessManager.StartBridgeAsync();

        Console.CancelKeyPress += (sender, e) =>
        {
            Log.Information("Ctrl+C received");
            instanceManager.ShutdownAsync().Forget();
            e.Cancel = true;
        };

        AppDomain.CurrentDomain.ProcessExit += (sender, e) =>
        {
            instanceManager.ShutdownAsync().Forget();
        };

        while (true)
        {
            Thread.Sleep(1000);
        }

        // This code only runs when the infinite loop above is broken (e.g. by external means)
#pragma warning disable CS0162 // Unreachable code detected
        Log.Information("Shutting down persistent processes");
        await persistentProcessManager.StopAllAsync();
        Log.CloseAndFlush();
#pragma warning restore CS0162 // Unreachable code detected
    }
}
