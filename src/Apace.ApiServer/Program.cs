using CommandLine;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Serilog.Events;
using System.ComponentModel;
using System.Diagnostics;
using Uma.Uuid;
using Apace.ApiServer.Utils;
using Apace.BuildplateImporter;
using Apace.Common;
using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.DB;
using Apace.EventBus.Client;
using Apace.ObjectStore.Client;
using Apace.StaticData;
using SData = Apace.StaticData.StaticData;

namespace Apace.ApiServer;

public static class Program
{
    // initialized in main
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    internal static Config config;

    internal static EarthDB DB;
    internal static SData staticData;
    internal static EventBusClient eventBus;
    private static string objectStoreClientConnectionString;
    internal static TappablesManager tappablesManager;
    internal static BuildplateInstancesManager buildplateInstancesManager;
    internal static readonly AdventureBackpacks adventureBackpacks = new();
    internal static Services.FriendsService Friends;
    internal static Services.FriendRows FriendRows;
    internal static Importer importer;
    internal static int PlayableScale { get; private set; } = 1;

    internal static double ClampAdventureBlocksPerMeter(double value)
        => double.IsFinite(value) ? Math.Clamp(value, 0.25, 32) : 1.0;

    internal static double AdventureBlocksPerMeter { get; private set; } = 1.0;
    internal static bool LocalLoginOnly { get; private set; }
    internal static bool HealthResetsEachSession { get; private set; }
    internal static bool FriendsEnabled { get; private set; }
    internal static bool FriendsOwnPlateTitles { get; set; }
    internal static bool FriendsScreens { get; set; }
    internal static bool ResourcePackPrefixedRoute { get; set; }
    internal static string ResourcePackVersion { get; set; } = Controllers.EarthApi.ResourcePackController.DefaultVersion;

    /// <summary>Whether the announced pack version was pinned explicitly
    /// (--resource-pack-version): a pin is never overridden by the live
    /// manifest re-read in the resourcepack endpoint.</summary>
    internal static bool ResourcePackVersionPinned { get; set; }
    internal static bool LivePersonaCatalogEnabled { get; private set; }
    internal static bool TutorialEnabled { get; private set; }
    internal static bool TutorialForEveryone { get; private set; }
    internal static string? StarterBuildplateId { get; private set; }

    /// <summary>
    /// Persistent directory with the additional Mojang assets (default
    /// ../data/mojang-assets — the docker data volume). The CDN controllers
    /// serve from here first and fall back to staticdata.
    /// </summary>
    internal static string MojangAssetsDir { get; private set; } = "";

    internal static long SkinPackCacheBudgetBytes { get; private set; }

#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    private sealed class Options
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    {
        [Option("port", Default = 80, Required = false, HelpText = "Port to listen on")]
        public int HttpPort { get; set; }

        [Option("earth-db", Default = "./earth.db", Required = false, HelpText = "Earth database connection string")]
        public string EarthDatabaseConnectionString { get; set; }

        [Option("live-db", Default = "./live.db", Required = false, HelpText = "Live database connection string")]
        public string LiveDatabaseConnectionString { get; set; }

        [Option("dir", Default = "./staticdata", Required = false, HelpText = "Static data path")]
        public string StaticDataPath { get; set; }

        [Option("definition", Default = null, Required = false, HelpText = "Content definition file (content-update.json) the boot heal rewrites the catalog from; defaults to the panel data dir probing")]
        public string? DefinitionPath { get; set; }

        [Option("eventbus", Default = "localhost:5532", Required = false, HelpText = "Event bus address")]
        public string EventBusConnectionString { get; set; }

        [Option("objectstore", Default = "localhost:5396", Required = false, HelpText = "Object storage address")]
        public string ObjectStoreConnectionString { get; set; }

        [Option("logger-url", Default = null, Required = false, HelpText = "Url to send logs to")]
        public string? LoggerUrl { get; set; }

        [Option("playable-scale", Default = 1, Required = false, HelpText = "AR scale for playable buildplates and player adventures, in blocks per meter")]
        public int PlayableScale { get; set; }

        [Option("adventure-blocks-per-meter", Default = 1.0, Required = false, HelpText = "AR scale for encounters and player adventures, in blocks per meter")]
        public double AdventureBlocksPerMeter { get; set; }

        [Option("local-login-only", Default = false, Required = false, HelpText = "Whether to only allow local accounts, or also allow microsoft accounts")]
        public bool LocalLoginOnly { get; set; }

        [Option("friends-screens", Default = false, Required = false, HelpText = "With friends enabled: keep friend rows out of the buildplate list and serve them on the separate friends and friends-online lists")]
        public bool FriendsScreens { get; set; }

        [Option("resource-pack-version", Default = null, Required = false, HelpText = "Version the resource pack endpoint announces, as year.monthday.build (default 2020.1214.04)")]
        public string? ResourcePackVersion { get; set; }

        [Option("resource-pack-prefixed-route", Default = false, Required = false, HelpText = "Also answer the resource pack request under the 1/ prefix the client uses; enable together with a pack version bump")]
        public bool ResourcePackPrefixedRoute { get; set; }

        [Option("health-resets-each-session", Default = false, Required = false, HelpText = "Start every session at full health and leave the stored health at full, so damage never carries over to the map")]
        public bool HealthResetsEachSession { get; set; }

        [Option("friends-enabled", Default = false, Required = false, HelpText = "Show friends, invites and friends' sessions as rows in the buildplate list, and accept friend codes when joining")]
        public bool FriendsEnabled { get; set; }

        [Option("friends-own-plate-titles", Default = false, Required = false, HelpText = "With friends enabled: also give the player's own buildplates a title and an order after the friend rows")]
        public bool FriendsOwnPlateTitles { get; set; }

        [Option("mojang-assets-dir", Default = null, Required = false, HelpText = "Persistent directory holding the additional Mojang assets (default ../data/mojang-assets)")]
        public string? MojangAssetsDir { get; set; }

        [Option("live-persona-catalog", Default = false, Required = false, HelpText = "Serve the live persona marketplace catalog synced by the panel into <mojang-assets>/persona-catalog (unlock-all offer, lazy binary probe)")]
        public bool LivePersonaCatalog { get; set; }

        [Option("tutorial-enabled", Default = false, Required = false, HelpText = "Give accounts created while this is on the tutorial, driven by tokens, and hold back their daily login token until it is done")]
        public bool TutorialEnabled { get; set; }

        [Option("tutorial-for-everyone", Default = false, Required = false, HelpText = "With the tutorial on, also give it to existing accounts that have not finished or skipped it, once, at their next sign-in")]
        public bool TutorialForEveryone { get; set; }

        [Option("starter-buildplate", Default = null, Required = false, HelpText = "The template buildplate id (UUID) every newly registered account receives as their welcome plate")]
        public string? StarterBuildplate { get; set; }

        [Option("workshop-boosts", Default = false, Required = false, HelpText = "Sell the crafting and smelting boosts in the shop, let chests and adventure chests drop them, and let an active one speed up crafting and smelting jobs")]
        public bool WorkshopBoosts { get; set; }

        [Option("skinpack-cache-budget-mb", Default = 0, Required = false, HelpText = "Disk budget in MB for the live skin pack zips under <mojang-assets>/playfab/skinpacks; least recently used packs that can be fetched again are deleted above it (0 = unlimited)")]
        public long SkinPackCacheBudgetMb { get; set; }
    }
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

    public static async Task<int> Main(string[] args)
    {
        TypeDescriptor.AddAttributes(typeof(Uuid), new TypeConverterAttribute(typeof(StringToUuidConv)));

        Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;

        /*var log = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("logs/api_server/log.txt", rollingInterval: RollingInterval.Day, rollOnFileSizeLimit: true, fileSizeLimitBytes: 8338607, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Apace.ApiServer.Authentication", LogEventLevel.Warning)
            .CreateLogger();*/

        if (!Debugger.IsAttached)
        {
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                Directory.CreateDirectory("logs/api_server");
                File.WriteAllText("logs/api_server/_crash.txt", e.ExceptionObject.ToString());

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

        PlayableScale = Math.Clamp(options.PlayableScale, 1, 32);
        AdventureBlocksPerMeter = ClampAdventureBlocksPerMeter(
            double.TryParse(Environment.GetEnvironmentVariable("APACE_ADVENTURE_BLOCKS_PER_METER"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double fromEnvironment)
                ? fromEnvironment
                : options.AdventureBlocksPerMeter);
        LocalLoginOnly = options.LocalLoginOnly;
        HealthResetsEachSession = options.HealthResetsEachSession;
        WorkshopSpeed.Enabled = options.WorkshopBoosts;
        FriendsEnabled = options.FriendsEnabled;
        FriendsOwnPlateTitles = options.FriendsOwnPlateTitles;
        FriendsScreens = options.FriendsEnabled && options.FriendsScreens;
        ResourcePackPrefixedRoute = options.ResourcePackPrefixedRoute;
        if (Controllers.EarthApi.ResourcePackController.TryParseVersion(options.ResourcePackVersion, out _))
        {
            ResourcePackVersion = options.ResourcePackVersion!;
            ResourcePackVersionPinned = true;
        }
        else if (options.ResourcePackVersion is not null)
        {
            Log.Warning($"Ignoring resource pack version '{options.ResourcePackVersion}', using {ResourcePackVersion}");
        }
        MojangAssetsDir = Path.GetFullPath(options.MojangAssetsDir ?? Path.Combine("..", "data", "mojang-assets"));
        SkinPackCacheBudgetBytes = Math.Max(0, options.SkinPackCacheBudgetMb) * 1024 * 1024;
        Services.LivePersonaCatalog.Enabled = options.LivePersonaCatalog;
        TutorialEnabled = options.TutorialEnabled;
        TutorialForEveryone = options.TutorialEnabled && options.TutorialForEveryone;
        StarterBuildplateId = string.IsNullOrWhiteSpace(options.StarterBuildplate) ? null : options.StarterBuildplate.Trim();

        var loggerConfig = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("logs/api_server/log.txt", rollingInterval: RollingInterval.Day, rollOnFileSizeLimit: true, fileSizeLimitBytes: 8338607, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .Enrich.WithProperty("ComponentName", "ApiServer");

        if (!string.IsNullOrWhiteSpace(options.LoggerUrl))
        {
            loggerConfig.WriteTo.Http(options.LoggerUrl, 10 * 1024 * 1024);
        }

        loggerConfig
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Information)
            // the framework's response-caching middleware (UseResponseCaching in
            // Startup) logs two Information lines per request it does not serve
            // from cache ("No cached response available for this request." /
            // "The response could not be cached for this request.") — the normal
            // outcome for this server, two lines of noise per request. They are
            // framework events (LoggerExtensions 24/27) and cannot be demoted at
            // the source, so the namespace override silences everything below
            // Warning while real cache problems (Content-Length mismatch) stay
            // visible.
            .MinimumLevel.Override("Microsoft.AspNetCore.ResponseCaching", LogEventLevel.Warning)
            .MinimumLevel.Override("Apace.ApiServer.Authentication", LogEventLevel.Information);
        var log = loggerConfig.CreateLogger();

        Log.Logger = log;

        if (options.LocalLoginOnly)
        {
            Log.Information("Local account only login enabled, Microsoft accounts will not work");
        }
        else
        {
            // informational only — the default login mode signs clients in through the login
            // page (the fake login.live.com flow); this is NOT an error
            Log.Information("Login mode: Microsoft-style account login (clients sign in through the login page)");
        }

        // Additional Mojang assets: purely informational — startup NEVER blocks
        // or aborts on them. The legacy download sources are dead (the 2022-era
        // xforge CDN links, the persona mirror release parked); missing pieces
        // may 404 and the live marketplace catalog replaces the legacy pieces
        // once the panel's sync has run.
        {
            string? manifestPath = Utils.MojangAssets.ResolveManifestPath(MojangAssetsDir, Log.Logger);
            int? missing = manifestPath is null ? null : Utils.MojangAssets.CountMissing(MojangAssetsDir, manifestPath, Log.Logger);

            if (manifestPath is null)
            {
                Log.Debug("Mojang asset manifest not found — serving falls back to the staticdata persona assets");
            }
            else if (missing > 0)
            {
                Log.Information("Additional Mojang assets incomplete ({Count} file(s) in {Dir}) — legacy pieces may 404; the live marketplace catalog replaces them when synced", missing, MojangAssetsDir);
            }
            else
            {
                Log.Information("Additional Mojang assets complete in {Dir}", MojangAssetsDir);
            }
        }

        Log.Information("Loading configuration");
        bool secretsReused = false;
        string dataConfigPath = string.Empty;
        try
        {
            // The login secrets must survive updates: when they rotate, every client holding
            // a cached ticket (valid up to 7 days, never re-requested while unexpired) is
            // locked out in a 401 loop on user/authenticate.
            //
            // Primary location is the data directory (../data): in docker it is the
            // persistent data volume (/app/data), outside docker it is the installation's
            // data folder — both survive image updates and file replacements.
            //
            // The previous location — the current directory — has a failure mode in docker:
            // docker-compose bind-mounts api_config.json as a single FILE, and when the host
            // file is missing Docker creates a DIRECTORY at that path instead, so the server
            // can neither read nor write it and regenerated random secrets on every boot.
            // It is still read for backward compatibility (and its contents are migrated to
            // the data directory so a later compose update cannot strand them).
            const string configFileName = "api_config.json";
            dataConfigPath = Path.Combine("..", "data", configFileName);
            string legacyConfigPath = configFileName;

            if (File.Exists(dataConfigPath))
            {
                try
                {
                    config = Json.Deserialize<Config>(File.ReadAllText(dataConfigPath));
                }
                catch (System.Text.Json.JsonException ex)
                {
                    Log.Warning($"Configuration file {dataConfigPath} is invalid: {ex.Message}");
                    config = null;
                }
            }

            if (config is null && File.Exists(legacyConfigPath))
            {
                try
                {
                    config = Json.Deserialize<Config>(File.ReadAllText(legacyConfigPath));

                    // migrate to the data directory so the secrets survive a docker compose
                    // refresh that drops the legacy file bind-mount
                    if (config is not null)
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dataConfigPath))!);
                            File.WriteAllText(dataConfigPath, Json.SerializeIndented(config));
                            Log.Information($"Migrated login secrets from {Path.GetFullPath(legacyConfigPath)} to {Path.GetFullPath(dataConfigPath)}");
                        }
                        catch (Exception migrateEx)
                        {
                            Log.Warning($"Could not migrate the configuration to {Path.GetFullPath(dataConfigPath)}: {migrateEx.Message}");
                        }
                    }
                }
                catch (System.Text.Json.JsonException ex)
                {
                    Log.Warning($"Configuration file {legacyConfigPath} is invalid: {ex.Message}");
                    config = null;
                }
            }

            // loaded from either location ⇒ the secrets (and every client session) survive this boot
            secretsReused = config is not null;
            if (config is null)
            {
                // missing, empty or unparseable configuration gets fresh random secrets (the old hardcoded defaults
                // were the public upstream Solace secrets, so anyone could forge tokens for servers using them)
                config = Config.Default;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dataConfigPath))!);
                    File.WriteAllText(dataConfigPath, Json.SerializeIndented(config));
                }
                catch (Exception writeEx)
                {
                    Log.Warning($"Could not persist the generated configuration to {Path.GetFullPath(dataConfigPath)}: {writeEx.Message}");
                    try
                    {
                        File.WriteAllText(legacyConfigPath, Json.SerializeIndented(config));
                    }
                    catch (Exception legacyWriteEx)
                    {
                        Log.Error($"Could not persist the generated configuration to {Path.GetFullPath(legacyConfigPath)} either: {legacyWriteEx.Message} " +
                                  $"(login secrets will rotate on every restart and clients will be locked out in a 401 loop — fix the data directory permissions)");
                    }
                }

                Log.Warning($"Configuration file not found or invalid, created with random secrets: {Path.GetFullPath(dataConfigPath)} " +
                            $"(tokens issued before are no longer valid, clients will be sent through the login flow again)");
            }
        }
        catch (Exception ex)
        {
            Log.Fatal($"Failed to load configuration: {ex}");
            Log.CloseAndFlush();
            return 1;
        }

        Log.Information("Loaded configuration");
        if (config.Login.UserTokenValidityMinutes <= config.Login.XboxTokenValidityMinutes)
        {
            Log.Warning($"Login.UserTokenValidityMinutes ({config.Login.UserTokenValidityMinutes}) is not longer than Login.XboxTokenValidityMinutes ({config.Login.XboxTokenValidityMinutes}): " +
                        "clients only renew the user token when their Xbox ticket expires, so players have to enter their password again each time it does");
        }

        Log.Information(secretsReused
            ? $"Login secrets reused from {Path.GetFullPath(dataConfigPath)} — future redeploys keep all client sessions valid"
            : "Login secrets generated fresh — clients holding tickets from before this boot must sign in once through the login page");

        Log.Information("Connecting to earth database");
        try
        {
            DB = EarthDB.Open(options.EarthDatabaseConnectionString);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Log.Fatal($"Could not connect to database: {ex}");
            Log.CloseAndFlush();
            return 1;
        }

        Log.Information("Connected to earth database");

        Log.Information("Connecting to event bus");
        try
        {
            eventBus = await EventBusClient.ConnectAsync(options.EventBusConnectionString);
        }
        catch (EventBusClientException ex)
        {
            Log.Fatal($"Could not connect to event bus: {ex}");
            Log.CloseAndFlush();
            return 1;
        }

        Log.Information("Connected to event bus");
        Log.Information("Connecting to object storage");
        ObjectStoreClient objectStore;
        try
        {
            objectStore = await ObjectStoreClient.ConnectAsync(options.ObjectStoreConnectionString);
            objectStoreClientConnectionString = options.ObjectStoreConnectionString;
        }
        catch (ObjectStoreClientException ex)
        {
            Log.Fatal($"Could not connect to object storage: {ex}");
            Log.CloseAndFlush();
            return 1;
        }

        Log.Information("Connected to object storage");

        // The definition-data catalog heal the panel used to run alone:
        // this process SERVES the catalog, so it rewrites the catalog files
        // itself before loading - a panel-side skip or a mid-way throw no
        // longer leaves the app a bestiary without the content mobs (the
        // 18.12 field report: OG-only journal entries on the newest
        // image). The pool write is idempotent alongside; per-step
        // resilient; the named mutex serializes against the panel's and
        // the generator's own heals.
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
            Log.Error($"Could not refresh the definition data: {ex.Message} - the catalog serves as on disk");
        }

        Log.Information("Loading static data");
        try
        {
            staticData = new SData(options.StaticDataPath, options.WorkshopBoosts);
        }
        catch (StaticDataException staticDataException)
        {
            Log.Fatal($"Failed to load static data: {staticDataException}");
            Log.CloseAndFlush();
            return 1;
        }

        string packPath = Path.GetFullPath(Path.Combine(staticData.Directory, "resourcepacks/vanilla.zip"));
        if (!Controllers.EarthApi.ResourcePackController.TryReadManifestVersion(packPath, out string manifestVersion))
        {
            Log.Warning($"Could not read the resource pack manifest at {packPath}, announcing version {ResourcePackVersion}");
        }
        else
        {
            if (!Controllers.EarthApi.ResourcePackController.TryParseVersion(options.ResourcePackVersion, out _))
            {
                ResourcePackVersion = manifestVersion;
            }
            else if (ResourcePackVersion != manifestVersion)
            {
                Log.Warning($"The announced resource pack version {ResourcePackVersion} differs from the served pack's manifest {manifestVersion}; clients may download the pack on every launch");
            }
        }

        Log.Information("Loaded static data");

        Log.Information("Importing shop buildplates");

        EarthDB.ObjectResults? currentShopBuildplates = null;
        try
        {
            currentShopBuildplates = await new EarthDB.ObjectQuery(true)
                .GetBuildplates(staticData.Buildplates.ShopBuildplates.Select(buildplate => buildplate.Id))
                .ExecuteAsync(DB);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Log.Error($"Failed to get current shop buildplates: {ex}");
        }

        var shopSizes = ShopBuildplateSizes.FromCatalog(staticData.Playfab.Items.Values, staticData.Buildplates.ShopBuildplates.Select(buildplate => buildplate.Id));

        importer = new Importer(DB, eventBus, objectStore, Log.Logger);
        if (currentShopBuildplates is not null)
        {
            foreach (var buidplate in staticData.Buildplates.ShopBuildplates)
            {
                if (currentShopBuildplates.GetBuildplate(buidplate.Id) is not null)
                {
                    Log.Debug($"Shop buildplate {buidplate.Id} already exists");
                    continue;
                }

                try
                {
                    Log.Information($"Importing shop buildplate {buidplate.Id}");

                    string name = buidplate.Id;
                    if (Guid.TryParse(buidplate.Id, out var buidplateGuid))
                    {
                        var bpPlayfabItem = staticData.Playfab.Items.Values.FirstOrDefault(item => item.Data is Playfab.Item.BuildplateData bpData && bpData.Id == buidplateGuid);
                        if (bpPlayfabItem is not null)
                        {
                            name = bpPlayfabItem.Title;
                        }
                    }

                    using (var buidplateData = buidplate.OpenRead())
                    {
                        int? shopSize = shopSizes.TryGetValue(buidplate.Id, out int classSize) ? classSize : null;
                        await importer.ImportTemplateAsync(buidplate.Id, $"[SHOP] {name}", buidplateData, sizeOverride: shopSize);
                    }
                }
                catch (Exception ex)
                {
                    Log.Fatal($"Failed to import shop buidplate {buidplate.Id}: {ex}");
                    Log.CloseAndFlush();
                    return 1;
                }
            }
        }

        Log.Information("Imported shop buidplates");

        try
        {
            await ShopBuildplateSizes.MigrateAsync(DB, shopSizes, Log.Logger);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to correct shop buildplate sizes: {ex}");
        }

        foreach (var buildplate in staticData.Buildplates.ShopBuildplates)
        {
            try
            {
                using var buildplateData = buildplate.OpenRead();
                await importer.RefreshTemplateWorldAsync(buildplate.Id, buildplateData);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to refresh world of shop buildplate {buildplate.Id}: {ex}");
            }
        }

        await ImportAdventureBuildplatesAsync();
        await RemoveMissingAdventureTemplatesAsync();

        LogAdventureRewards();
        LogTutorialTokens();

        tappablesManager = await TappablesManager.CreateAsync(eventBus);
        buildplateInstancesManager = await BuildplateInstancesManager.CreateAsync(eventBus);

        BuildplateInstanceRequestHandler.Start(DB, eventBus, objectStore, staticData.Catalog);

        var host = CreateHostBuilder(args, options.HttpPort, options.LiveDatabaseConnectionString).Build();

        if (FriendsEnabled)
        {
            Friends = new Services.FriendsService(DB, new Services.AccountPlayerDirectory(host.Services.GetRequiredService<IServiceScopeFactory>()), buildplateInstancesManager);
            FriendRows = new Services.FriendRows(
                Friends,
                screens: FriendsScreens,
                allowInvite: playerId => Utils.RateLimiter.IsAllowed($"friend_invite:{playerId}", 20, TimeSpan.FromHours(1)),
                allowAction: playerId => Utils.RateLimiter.IsAllowed($"friend_row:{playerId}", 30, TimeSpan.FromMinutes(1)),
                allowSearch: playerId => Utils.RateLimiter.IsAllowed($"friend_search:{playerId}", 10, TimeSpan.FromMinutes(1)));
            buildplateInstancesManager.PlayerPresenceChanged += (instanceId, playerId) => _ = Task.Run(async () =>
            {
                try
                {
                    await FriendRows.InvalidateFriendsOfAsync(playerId);
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "Could not refresh the friend lists after a presence change");
                }
            });
        }

        Log.Information("Updating live db");
        using (var scope = host.Services.CreateScope())
        {
            var liveDb = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
            liveDb.Database.Migrate();
        }

        Log.Information("Updated live db");

        // Background mirror of every servable live-catalog piece into the volume
        // (see LivePersonaCatalog.BinaryWarmUp): the upstream content CDN is
        // losing MCE binaries, so still-alive pieces must be captured before
        // the client asks and dead ones must drop from the offer up front.
        Services.LivePersonaCatalog.EnsureBinaryWarmUpStarted(Log.Logger);

        host.Run();

        return 0;
    }

    public static IHostBuilder CreateHostBuilder(string[] args, int httpPort, string liveDbConnectionString)
        => Host.CreateDefaultBuilder(args)
            .UseSerilog()
            .ConfigureAppConfiguration((hostingContext, config) =>
            {
                config.AddInMemoryCollection([
                    new("ConnectionStrings:LiveDBConnection", "Data Source=" + liveDbConnectionString)
                ]);
            })
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.UseStartup<Startup>();
                webBuilder.UseUrls($"http://*:{httpPort}/");
            });

    public static async Task<ObjectStoreClient> GetObjectStoreClient()
        => await ObjectStoreClient.ConnectAsync(objectStoreClientConnectionString);

    internal static async Task<(int Imported, int Failed, int Present)> ImportAdventureBuildplatesAsync(IEnumerable<StaticBuidplate> buildplates, Func<string, bool> isPresent, Func<StaticBuidplate, Task<bool>> importBuildplate, int retries, TimeSpan retryDelay)
    {
        int imported = 0;
        int failed = 0;
        int present = 0;
        foreach (var buildplate in buildplates)
        {
            try
            {
                if (isPresent(buildplate.Id))
                {
                    present++;
                    continue;
                }

                Log.Information($"Importing adventure buildplate {buildplate.Id}");
                bool success = await importBuildplate(buildplate);
                while (!success && imported == 0 && retries > 0)
                {
                    retries--;
                    Log.Warning($"Could not import adventure buildplate {buildplate.Id}, retrying in {retryDelay.TotalSeconds} seconds");
                    await Task.Delay(retryDelay);
                    success = await importBuildplate(buildplate);
                }

                if (success)
                {
                    imported++;
                }
                else
                {
                    Log.Error($"Failed to import adventure buildplate {buildplate.Id}");
                    failed++;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to import adventure buildplate {buildplate.Id}: {ex}");
                failed++;
            }
        }

        return (imported, failed, present);
    }

    private static async Task ImportAdventureBuildplatesAsync()
    {
        Log.Information("Importing adventure buildplates");
        try
        {
            AdventuresConfig adventuresConfig = staticData.AdventuresConfig;
            StaticBuidplate[] adventureBuildplates = [.. staticData.Buildplates.AdventureBuildplates];

            EarthDB.ObjectResults currentAdventureBuildplates = await new EarthDB.ObjectQuery(true)
                .GetBuildplates(adventureBuildplates.Select(buildplate => buildplate.Id))
                .ExecuteAsync(DB);

            // the buildplate launcher may not answer preview requests yet
            var (imported, failed, present) = await ImportAdventureBuildplatesAsync(
                adventureBuildplates,
                id => currentAdventureBuildplates.GetBuildplate(id) is not null,
                async buildplate =>
                {
                    string name = adventuresConfig.GetBuildplateName(buildplate.Id) ?? buildplate.Id;
                    using var buildplateData = buildplate.OpenRead();
                    return (await importer.ImportTemplateAsync(buildplate.Id, $"[ADVENTURE] {name}", buildplateData, requirePreview: true)).Stored;
                },
                12,
                TimeSpan.FromSeconds(5));

            Log.Information($"Adventure buildplates: {imported} imported, {failed} failed, {present} already present");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to import adventure buildplates: {ex}");
        }
    }

    private static async Task RemoveMissingAdventureTemplatesAsync()
    {
        try
        {
            AdventuresConfig adventuresConfig = staticData.AdventuresConfig;

            EarthDB.ObjectResults currentTemplates = await new EarthDB.ObjectQuery(false)
                .GetBuildplates(adventuresConfig.TemplateIds)
                .ExecuteAsync(DB);

            foreach (string templateId in adventuresConfig.KeepTemplates(id => currentTemplates.GetBuildplate(id) is not null))
            {
                Log.Warning($"Adventure buildplate {templateId} is not imported, leaving it out of the adventure pools");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to check the adventure pools: {ex}");
        }
    }

    private static void LogTutorialTokens()
    {
        if (!TutorialEnabled)
        {
            return;
        }

        try
        {
            OobeTokens oobeTokens = staticData.OobeTokens;
            if (oobeTokens.Error is not null)
            {
                Log.Error($"Could not read the tutorial tokens, no account will get the tutorial: {oobeTokens.Error}");
                return;
            }

            foreach (OobeTokens.Entry entry in oobeTokens.Tokens)
            {
                if (!TokenUtils.IsValidOobeEntry(staticData, entry, out string problem))
                {
                    Log.Warning($"Tutorial token {entry.ClientType} {problem}, it is skipped");
                }
            }

            Log.Information($"Tutorial is on for new accounts: {string.Join(", ", oobeTokens.Tokens.Where(entry => TokenUtils.IsValidOobeEntry(staticData, entry, out _)).Select(entry => entry.ClientType))}");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to check the tutorial tokens: {ex}");
        }
    }

    private static void LogAdventureRewards()
    {
        try
        {
            string clientType = Json.Serialize(Types.Common.Token.Type.ADVENTURE_REWARD).Trim('"');
            uint hash = ClientTokenTypes.Fnv1a32(clientType);
            if (hash == ClientTokenTypes.AdventureRewardHash)
            {
                Log.Information($"Adventure reward clientType {clientType} has the hash the client expects (0x{hash:x8})");
            }
            else
            {
                Log.Error($"Adventure reward clientType {clientType} hashes to 0x{hash:x8} instead of 0x{ClientTokenTypes.AdventureRewardHash:x8}, the client will ignore adventure reward tokens");
            }

            AdventureLoot adventureLoot = staticData.AdventureLoot;
            foreach ((string rarity, string error) in adventureLoot.Errors)
            {
                Log.Error($"Could not read adventure loot{(rarity.Length > 0 ? $" for {rarity}" : "")}: {error}");
            }

            string[] rarityOrder = ["common", "uncommon", "rare", "epic", "legendary"];
            var tables = adventureLoot.Tables
                .OrderBy(table => Array.IndexOf(rarityOrder, table.Key.ToLowerInvariant()) is int index and >= 0 ? index : rarityOrder.Length)
                .ThenBy(table => table.Key, StringComparer.Ordinal)
                .Select(table => $"{table.Key} {table.Value.Items.Length} items ({table.Value.Items.Count(item => item.Uncertain)} uncertain)")
                .ToArray();
            Log.Information(tables.Length > 0 ? $"Adventure loot: {string.Join(", ", tables)}" : "No adventure loot tables");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to check adventure rewards: {ex}");
        }
    }
}
