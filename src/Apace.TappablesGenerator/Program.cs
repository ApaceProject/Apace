using CommandLine;
using Serilog;
using System.Diagnostics;
using Apace.Common;
using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.EventBus.Client;
using Apace.StaticData;
using System.Globalization;

namespace Apace.TappablesGenerator;

internal static class Program
{
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    private sealed class Options
    {
        [Option("dir", Default = "./staticdata", Required = false, HelpText = "Static data path")]
        public string StaticDataPath { get; set; }

        [Option("definition", Default = null, Required = false, HelpText = "Content definition file (content-update.json) the boot heal rewrites the pool and the catalog from; defaults to the panel data dir probing")]
        public string? DefinitionPath { get; set; }

        [Option("eventbus", Default = "localhost:5532", Required = false, HelpText = "Event bus address")]
        public string EventBusConnectionString { get; set; }

        [Option("logger-url", Default = null, Required = false, HelpText = "Url to send logs to")]
        public string? LoggerUrl { get; set; }

        [Option("workshop-boosts", Default = false, Required = false, HelpText = "Let chests drop the crafting and smelting boosts")]
        public bool WorkshopBoosts { get; set; }

        [Option("modern-mobs", Default = false, Required = false, HelpText = "Let newer-than-client mobs spawn as tappables (tappables/modern/, e.g. the sniffer and the camel - needs the content pack in the client)")]
        public bool ModernMobs { get; set; }

        [Option("terrain-tappables", Default = false, Required = false, HelpText = "Place tappables on the terrain the map tiles paint (water mobs on water, land mobs off water and roads; a renderer outage degrades to free placement). Off = free placement")]
        public bool TerrainTappables { get; set; }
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

        var loggerConfig = new LoggerConfiguration()
            .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
            .WriteTo.File("logs/tappable_generator/log.txt", rollingInterval: RollingInterval.Day, rollOnFileSizeLimit: true, fileSizeLimitBytes: 8338607, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}", formatProvider: CultureInfo.InvariantCulture)
            .Enrich.WithProperty("ComponentName", "TappableGenerator");

        if (!string.IsNullOrWhiteSpace(options.LoggerUrl))
        {
            loggerConfig.WriteTo.Http(options.LoggerUrl, 10 * 1024 * 1024);
        }

        loggerConfig.MinimumLevel.Debug();
        var log = loggerConfig.CreateLogger();

        Log.Logger = log;

        // The definition-data heal the panel used to run alone: this process
        // rolls the pool, so it rewrites the pool AND the catalog itself,
        // before loading - a panel-side skip or a mid-way throw no longer
        // leaves the map rolling stale eggless tables or the app a
        // bestiary without the content mobs (the 18.12 field report: frogs
        // tapped clay on the newest image because the panel's single heal
        // call never landed its catalog half). Per-step resilient, so one
        // failing write does not cost the others.
        try
        {
            ContentDefinitionHeal.RefreshDefinitionData(
                options.DefinitionPath,
                options.StaticDataPath,
                message => Log.Information(message),
                message => Log.Error(message));
        }
        catch (Exception ex)
        {
            Log.Error($"Could not refresh the definition data: {ex.Message} - the generator rolls the pool as on disk");
        }

        Log.Information("Loading static data");
        StaticData.StaticData staticData;
        try
        {
            staticData = new StaticData.StaticData(options.StaticDataPath, workshopBoosts: options.WorkshopBoosts, modernMobs: options.ModernMobs);
        }
        catch (StaticDataException staticDataException)
        {
            Log.Fatal($"Failed to load static data: {staticDataException}");
            Log.CloseAndFlush();
            return 1;
        }

        // The pool composition is the single most asked question when a
        // tappable "does not appear": say up front how large the pool is,
        // whether the modern (sniffer/camel) entries joined it, and how many
        // modern pool files exist on disk (0 with --modern-mobs on means the
        // content pack was never built/injected - the tappables cannot
        // spawn no matter what).
        string modernDir = Path.Combine(options.StaticDataPath, "tappables", "modern");
        int modernFiles = Directory.Exists(modernDir) ? Directory.EnumerateFiles(modernDir, "*.json").Count() : 0;
        Log.Information("Loaded static data: {TappableCount} tappable configs (modern mobs: {ModernMobs}, modern pool files on disk: {ModernFiles})",
            staticData.TappablesConfig.Tappables.Length, options.ModernMobs, modernFiles);
        if (options.ModernMobs)
        {
            if (modernFiles == 0)
            {
                Log.Information("Modern mobs are ON but no modern pool files exist in {ModernDir} - build/inject the content pack first", modernDir);
            }
            else
            {
                string modernPool = string.Join(", ", staticData.TappablesConfig.Tappables.Select(t => t.Icon).Where(icon => icon.StartsWith("genoa:", StringComparison.Ordinal)));
                Log.Information("Modern mobs in the pool: {ModernPool}", modernPool);
            }
        }
        Log.Debug("Tappable pool icons: {Icons}", string.Join(", ", staticData.TappablesConfig.Tappables.Select(t => t.Icon)));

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

        // The terrain classifier asks the tile renderer for the same
        // zoom-16 tiles the clients see, over the same renderTile request the
        // ApiServer serves; a missing tile degrades to free placement, so a
        // renderer outage never blocks spawning.
        TerrainClassifier? terrainClassifier = null;
        if (options.TerrainTappables)
        {
            terrainClassifier = new TerrainClassifier(async (tileX, tileY, cancellationToken) =>
            {
                var sender = await eventBusClient.AddRequestSenderAsync();
                try
                {
                    string? response = await sender.RequestAsync("tile", "renderTile", Json.Serialize(new RenderTileRequest(tileX, tileY, 16)));
                    return string.IsNullOrWhiteSpace(response) ? null : Convert.FromBase64String(response);
                }
                finally
                {
                    await sender.CloseAsync();
                }
            });
            Log.Information("Terrain-aware tappables are on - water mobs spawn on water, land mobs avoid water and roads");
        }
        else
        {
            Log.Information("Terrain-aware tappables are off - tappables place freely");
        }

        var tappableGenerator = new TappableGenerator(staticData, terrainClassifier);
        var encounterGenerator = new EncounterGenerator(staticData);

        // a window that ended while the generator was down still needs its
        // map palette reverted; a window still running re-arms its revert
        NetherMapTheme.RestoreAtStartup(options.StaticDataPath);

        // The nether event window: the ApiServer publishes the window on the
        // event bus when a player uses the nether crystal (and the panel's
        // Tappables trigger publishes the same shape directly); while it runs
        // the lava terrain gate opens, the nether pool spawns and the GPS map
        // palette turns nether (the greens crimson, the water lava) until
        // the window ends.
        _ = await eventBusClient.AddSubscriberAsync(BusPayloads.NetherEventQueue, new SubscriberListener(
            async netherEvent =>
            {
                try
                {
                    NetherEventWindow? window = Json.Deserialize<NetherEventWindow>(netherEvent.Data);
                    if (window?.End is { } end)
                    {
                        NetherEvent.OpenUntil(end);
                        NetherMapTheme.OpenWindow(end, options.StaticDataPath);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Malformed nether event message: {Data}", netherEvent.Data);
                }
            },
            async () =>
            {
                Log.Warning("The nether event subscriber hit an error - the event window keeps its last state");
            }));

        // The panel's "spawn a tappable next to the player" trigger: the
        // panel publishes the pool icon and the exact coordinates (its
        // REST surface api/content/spawn-tappable); the built tappable
        // rides the same tappables stream the map's own spawns ride, so
        // the ApiServer serves it like any other tappable.
        Publisher triggerPublisher = await eventBusClient.AddPublisherAsync();
        _ = await eventBusClient.AddSubscriberAsync(BusPayloads.TappableSpawnQueue, new SubscriberListener(
            async spawnEvent =>
            {
                try
                {
                    TappableSpawnRequest? request = Json.Deserialize<TappableSpawnRequest>(spawnEvent.Data);
                    if (request is null)
                    {
                        return;
                    }

                    long now = U.CurrentTimeMillis();
                    Tappable? tappable = TappableSpawnHandler.Build(staticData, request, now, Random.Shared);
                    if (tappable is null)
                    {
                        Log.Warning("Tappable spawn trigger for icon {Icon} found no pool entry - the pool may have changed since the panel read it", request.Icon);
                        return;
                    }

                    if (!await triggerPublisher.PublishAsync("tappables", "tappableSpawn", Json.Serialize(new[] { tappable })))
                    {
                        Log.Error("Event bus server rejected the triggered tappable spawn event");
                        return;
                    }

                    // the same line every spawn logs, so a triggered tappable
                    // is indistinguishable in the log trail
                    Log.Information(
                        "Spawning tappable {Icon} (rarity {Rarity}, {StackCount} item stacks) at lat {Lat:F5}, lon {Lon:F5} (panel-triggered), lifetime {Duration}ms",
                        tappable.Icon, tappable.Rarity, tappable.Items.Length, tappable.Lat, tappable.Lon, tappable.ValidFor);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Malformed tappable spawn trigger: {Data}", spawnEvent.Data);
                }
            },
            async () =>
            {
                Log.Warning("The tappable spawn trigger subscriber hit an error - the trigger is skipped");
            }));

        var spawner = new Spawner[1];
        ActiveTiles activeTiles = await ActiveTiles.CreateAsync(eventBusClient, new ActiveTiles.ActiveTileListener(
            async activeTiles =>
            {
                await spawner[0].SpawnTiles(activeTiles);
            },
            async activeTile =>
            {
                // empty
            }
        ));
        spawner[0] = await Spawner.CreateAsync(eventBusClient, activeTiles, tappableGenerator, encounterGenerator);
        await spawner[0].Run();

        terrainClassifier?.Dispose();
        return 0;
    }

    private sealed record RenderTileRequest(int TileX, int TileY, int Zoom);
}
