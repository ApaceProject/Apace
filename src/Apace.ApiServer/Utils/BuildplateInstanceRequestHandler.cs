using Serilog;
using System.Diagnostics;
using System.Text;
using Apace.Buildplate.Connector.Model;
using Apace.Common;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Common;
using Apace.DB.Models.Global;
using Apace.DB.Models.Player;
using Apace.EventBus.Client;
using Apace.ObjectStore.Client;
using Apace.StaticData;
using Buildplates = Apace.DB.Models.Player.Buildplates;
using CICIBIEType = Apace.StaticData.Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE;

namespace Apace.ApiServer.Utils;

public sealed class BuildplateInstanceRequestHandler
{
    public static void Start(EarthDB earthDB, EventBusClient eventBusClient, ObjectStoreClient objectStoreClient, Catalog catalog)
        => CreateAsync(earthDB, eventBusClient, objectStoreClient, catalog).Forget();

    private readonly EarthDB _earthDB;
    private readonly ObjectStoreClient _objectStoreClient;
    private readonly Catalog _catalog;
    private readonly AdventureChestBlocks? _adventureChestBlocks;
    private readonly Publisher? _publisher;
    private readonly BrokenAdventureChests _brokenAdventureChests = new(TimeSpan.FromHours(2));
    private readonly AdventureBackpacks _adventureBackpacks = Program.adventureBackpacks;
    private readonly DiscardInventories _discardInventories = new();
    private readonly AdventureExperienceTotals _adventureExperienceTotals = new();
    private readonly PlayerStatsSessions _statsSessions = new();
    private static BuildplateInstancesManager BuildplateInstancesManager => Program.buildplateInstancesManager;

    private BuildplateInstanceRequestHandler(EarthDB earthDB, ObjectStoreClient objectStoreClient, Catalog catalog, AdventureChestBlocks? adventureChestBlocks, Publisher? publisher)
    {
        _earthDB = earthDB;
        _objectStoreClient = objectStoreClient;
        _catalog = catalog;
        _adventureChestBlocks = adventureChestBlocks;
        _publisher = publisher;
    }

    public static async Task<BuildplateInstanceRequestHandler> CreateAsync(EarthDB earthDB, EventBusClient eventBusClient, ObjectStoreClient objectStoreClient, Catalog catalog)
    {
        var buildplateInstanceRequestHandler = new BuildplateInstanceRequestHandler(earthDB, objectStoreClient, catalog, LoadAdventureChestBlocks(), await eventBusClient.AddPublisherAsync());
        Program.buildplateInstancesManager.InstanceStopped += buildplateInstanceRequestHandler._statsSessions.CloseInstance;
        Program.buildplateInstancesManager.PlayerPresence = buildplateInstanceRequestHandler._statsSessions.IsOpen;
        Program.buildplateInstancesManager.InstanceOpenToJoin = buildplateInstanceRequestHandler._statsSessions.IsOccupiedOrUnvisited;
        Program.buildplateInstancesManager.InstanceVisitedBy = buildplateInstanceRequestHandler._statsSessions.HasVisited;
        Program.buildplateInstancesManager.InstanceStopped += buildplateInstanceRequestHandler._adventureBackpacks.CloseInstance;
        Program.buildplateInstancesManager.InstanceStopped += buildplateInstanceRequestHandler._discardInventories.CloseInstance;
        Program.buildplateInstancesManager.InstanceStopped += AdventureDeathLoss.ForgetInstance;
        Program.buildplateInstancesManager.InstanceStopped += buildplateInstanceRequestHandler._adventureExperienceTotals.CloseInstance;
        Program.buildplateInstancesManager.MobKilledByPlayer += (playerId, stat, kills) => buildplateInstanceRequestHandler.OnMobKilled(playerId, stat, kills).Forget();

        RequestHandler requestHandler = await eventBusClient.AddRequestHandlerAsync("buildplates", new RequestHandlerLister(
           async request =>
           {
               try
               {
                   switch (request.Type)
                   {
                       case "load":
                           {
                               BuildplateLoadRequest? buildplateLoadRequest = ReadRawRequest<BuildplateLoadRequest>(request.Data);
                               if (buildplateLoadRequest is null)
                               {
                                   return null;
                               }

                               BuildplateLoadResponse? buildplateLoadResponse = await buildplateInstanceRequestHandler.HandleLoad(buildplateLoadRequest.PlayerId, buildplateLoadRequest.BuildplateId);
                               return buildplateLoadResponse is not null ? Json.Serialize(buildplateLoadResponse) : null;
                           }
                       case "loadShared":
                           {
                               SharedBuildplateLoadRequest? sharedBuildplateLoadRequest = ReadRawRequest<SharedBuildplateLoadRequest>(request.Data);
                               if (sharedBuildplateLoadRequest is null)
                               {
                                   return null;
                               }

                               BuildplateLoadResponse? buildplateLoadResponse = await buildplateInstanceRequestHandler.HandleLoadShared(sharedBuildplateLoadRequest.SharedBuildplateId);
                               return buildplateLoadResponse is not null ? Json.Serialize(buildplateLoadResponse) : null;
                           }
                       case "loadEncounter":

                           {
                               EncounterBuildplateLoadRequest? encounterBuildplateLoadRequest = ReadRawRequest<EncounterBuildplateLoadRequest>(request.Data);
                               if (encounterBuildplateLoadRequest is null)
                               {
                                   return null;
                               }

                               BuildplateLoadResponse? buildplateLoadResponse = await buildplateInstanceRequestHandler.HandleLoadEncounter(encounterBuildplateLoadRequest.EncounterBuildplateId);
                               return buildplateLoadResponse is not null ? Json.Serialize(buildplateLoadResponse) : null;
                           }
                       case "saved":
                           {
                               RequestWithInstanceId<WorldSavedMessage>? requestWithInstanceId = ReadRequest<WorldSavedMessage>(request.Data);
                               return requestWithInstanceId is null
                                   ? null
                                   : await buildplateInstanceRequestHandler.HandleSaved(requestWithInstanceId.InstanceId, requestWithInstanceId.Request.DataBase64, request.Timestamp) ? "" : null;
                           }
                       case "playerConnected":
                           {
                               Log.Debug("RequestHandler playerConnected");
                               RequestWithInstanceId<PlayerConnectedRequest>? requestWithInstanceId = ReadRequest<PlayerConnectedRequest>(request.Data);
                               if (requestWithInstanceId is null)
                               {
                                   return null;
                               }

                               PlayerConnectedResponse? playerConnectedResponse = await buildplateInstanceRequestHandler.HandlePlayerConnected(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp);
                               return playerConnectedResponse is not null ? Json.Serialize(playerConnectedResponse) : null;
                           }
                       case "playerDisconnected":
                           {
                               RequestWithInstanceId<PlayerDisconnectedRequest>? requestWithInstanceId = ReadRequest<PlayerDisconnectedRequest>(request.Data);
                               if (requestWithInstanceId is null)
                               {
                                   return null;
                               }

                               PlayerDisconnectedResponse? playerDisconnectedResponse = await buildplateInstanceRequestHandler.HandlePlayerDisconnected(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp);
                               return playerDisconnectedResponse is not null ? Json.Serialize(playerDisconnectedResponse) : null;
                           }
                       case "playerDead":
                           {
                               RequestWithInstanceId<string>? requestWithInstanceId = ReadRequest<string>(request.Data);
                               if (requestWithInstanceId is null)
                               {
                                   return null;
                               }

                               bool? respawn = await buildplateInstanceRequestHandler.HandlePlayerDead(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp);
                               return respawn is not null ? Json.Serialize(respawn.Value) : null;
                           }
                       case "getInitialPlayerState":
                           {
                               RequestWithInstanceId<string>? requestWithInstanceId = ReadRequest<string>(request.Data);
                               if (requestWithInstanceId is null)
                               {
                                   return null;
                               }

                               InitialPlayerStateResponse? initialPlayerStateResponse = await buildplateInstanceRequestHandler.HandleGetInitialPlayerState(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp);
                               return initialPlayerStateResponse is not null ? Json.Serialize(initialPlayerStateResponse) : null;
                           }
                       case "getInventory":
                           {
                               RequestWithInstanceId<string>? requestWithInstanceId = ReadRequest<string>(request.Data);
                               if (requestWithInstanceId is null)
                               {
                                   return null;
                               }

                               InventoryResponse? inventoryResponse = await buildplateInstanceRequestHandler.HandleGetInventory(requestWithInstanceId.InstanceId, requestWithInstanceId.Request);
                               return inventoryResponse is not null ? Json.Serialize(inventoryResponse) : null;
                           }
                       case "inventoryAdd":
                           {
                               RequestWithInstanceId<InventoryAddItemMessage>? requestWithInstanceId = ReadRequest<InventoryAddItemMessage>(request.Data);
                               return requestWithInstanceId is null
                                   ? null
                                   : await buildplateInstanceRequestHandler.HandleInventoryAdd(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp) ? "" : null;
                           }
                       case "inventoryRemove":
                           {
                               RequestWithInstanceId<InventoryRemoveItemRequest>? requestWithBuildplateId = ReadRequest<InventoryRemoveItemRequest>(request.Data);
                               if (requestWithBuildplateId is null)
                               {
                                   return null;
                               }

                               object response = await buildplateInstanceRequestHandler.HandleInventoryRemove(requestWithBuildplateId.InstanceId, requestWithBuildplateId.Request);
                               return response is not null ? Json.Serialize(response) : null;
                           }
                       case "inventoryUpdateWear":
                           {
                               RequestWithInstanceId<InventoryUpdateItemWearMessage>? requestWithInstanceId = ReadRequest<InventoryUpdateItemWearMessage>(request.Data);

                               return requestWithInstanceId is null
                                   ? null
                                   : await buildplateInstanceRequestHandler.HandleInventoryUpdateWear(requestWithInstanceId.InstanceId, requestWithInstanceId.Request) ? "" : null;
                           }
                       case "inventorySetHotbar":
                           {
                               RequestWithInstanceId<InventorySetHotbarMessage>? requestWithInstanceId = ReadRequest<InventorySetHotbarMessage>(request.Data);

                               return requestWithInstanceId is null
                                   ? null
                                   : await buildplateInstanceRequestHandler.HandleInventorySetHotbar(requestWithInstanceId.InstanceId, requestWithInstanceId.Request) ? "" : null;
                           }
                       case "adventureChestBroken":
                           {
                               RequestWithInstanceId<AdventureChestBrokenMessage>? requestWithInstanceId = ReadRequest<AdventureChestBrokenMessage>(request.Data);

                               return requestWithInstanceId is null
                                   ? null
                                   : await buildplateInstanceRequestHandler.HandleAdventureChestBroken(requestWithInstanceId.InstanceId, requestWithInstanceId.Request, request.Timestamp) ? "" : null;
                           }
                       default:
                           return null;
                   }
               }
               catch (EarthDB.DatabaseException ex)
               {
                   Log.Error($"Database error while handling request: {ex}");
                   return null;
               }
               catch (Exception ex)
               {
                   Log.Error($"Unexpected error while handling buildplates request '{request.Type}': {ex}");
                   return null;
               }
           },
           async () =>
           {
               Log.Fatal("Buildplates event bus request handler error");
               Log.CloseAndFlush();
               Environment.Exit(1);
           }
       ));

        return buildplateInstanceRequestHandler;
    }

    private static AdventureChestBlocks? LoadAdventureChestBlocks()
    {
        try
        {
            AdventureChestBlocks adventureChestBlocks = Program.staticData.AdventureChestBlocks;
            Log.Information($"Loaded {adventureChestBlocks.Count} adventure chest blocks");
            return adventureChestBlocks;
        }
        catch (StaticDataException exception) when (exception.InnerException is FileNotFoundException or DirectoryNotFoundException)
        {
            Log.Information($"No adventures/{AdventureChestBlocks.FileName} in static data, adventure chests are off");
            return null;
        }
        catch (Exception exception)
        {
            Log.Error($"Could not load adventures/{AdventureChestBlocks.FileName}, adventure chests are off: {exception}");
            return null;
        }
    }

    private sealed record BuildplateLoadRequest(
        string PlayerId,
        string BuildplateId
    );

    private sealed record SharedBuildplateLoadRequest(
        string SharedBuildplateId
    );

    private sealed record EncounterBuildplateLoadRequest(
        string EncounterBuildplateId
    );

    private sealed record BuildplateLoadResponse(
        string ServerDataBase64
    );

    private async Task<BuildplateLoadResponse?> HandleLoad(string playerId, string buildplateId)
    {
        Log.Information("HandleLoad: loading buildplate {BuildplateId} for player {PlayerId}", buildplateId, playerId);

        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("buildplates", playerId, typeof(Buildplates))
            .ExecuteAsync(_earthDB);
        Buildplates buildplates = results.Get<Buildplates>("buildplates");
        Log.Information("HandleLoad: database done for {BuildplateId}", buildplateId);

        Buildplates.Buildplate? buildplate = buildplates.GetBuildplate(buildplateId);
        if (buildplate is null)
        {
            return null;
        }

        Log.Information("HandleLoad: fetching object store data {ObjectId}", buildplate.ServerDataObjectId);
        byte[]? serverData = await _objectStoreClient.GetAsync(buildplate.ServerDataObjectId);
        if (serverData is null)
        {
            Log.Warning($"Data object {buildplate.ServerDataObjectId} for buildplate {buildplateId} could not be loaded from object store; retrying once");
            await Task.Delay(TimeSpan.FromSeconds(2));
            serverData = await _objectStoreClient.GetAsync(buildplate.ServerDataObjectId);
        }

        Log.Information("HandleLoad: object store done ({Bytes} bytes)", serverData?.Length.ToString() ?? "null");
        if (serverData is null)
        {
            Log.Error($"Data object {buildplate.ServerDataObjectId} for buildplate {buildplateId} could not be loaded from object store");
            return null;
        }

        string serverDataBase64 = Convert.ToBase64String(serverData);

        return new BuildplateLoadResponse(serverDataBase64);
    }

    private async Task<BuildplateLoadResponse?> HandleLoadShared(string sharedBuildplateId)
    {
        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("sharedBuildplates", "", typeof(SharedBuildplates))
            .ExecuteAsync(_earthDB);
        SharedBuildplates sharedBuildplates = results.Get<SharedBuildplates>("sharedBuildplates");

        SharedBuildplates.SharedBuildplate? sharedBuildplate = sharedBuildplates.GetSharedBuildplate(sharedBuildplateId);
        if (sharedBuildplate is null)
        {
            return null;
        }

        byte[]? serverData = await _objectStoreClient.GetAsync(sharedBuildplate.ServerDataObjectId);
        if (serverData is null)
        {
            Log.Error($"Data object {sharedBuildplate.ServerDataObjectId} for shared buildplate {sharedBuildplateId} could not be loaded from object store");
            return null;
        }

        string serverDataBase64 = Convert.ToBase64String(serverData);

        return new BuildplateLoadResponse(serverDataBase64);
    }

    private async Task<BuildplateLoadResponse?> HandleLoadEncounter(string encounterBuildplateId)
    {
        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("encounterBuildplates", "", typeof(EncounterBuildplates))
            .ExecuteAsync(_earthDB);
        EncounterBuildplates encounterBuildplates = results.Get<EncounterBuildplates>("encounterBuildplates");

        EncounterBuildplates.EncounterBuildplate? encounterBuildplate = encounterBuildplates.GetEncounterBuildplate(encounterBuildplateId);
        if (encounterBuildplate is null)
        {
            EarthDB.ObjectResults objectResults = await new EarthDB.ObjectQuery(false)
                .GetBuildplate(encounterBuildplateId)
                .ExecuteAsync(_earthDB);
            TemplateBuildplate? templateBuildplate = objectResults.GetBuildplate(encounterBuildplateId);
            if (templateBuildplate is null)
            {
                return null;
            }

            byte[]? templateServerData = await _objectStoreClient.GetAsync(templateBuildplate.ServerDataObjectId);
            if (templateServerData is null)
            {
                Log.Error($"Data object {templateBuildplate.ServerDataObjectId} for template buildplate {encounterBuildplateId} could not be loaded from object store");
                return null;
            }

            return new BuildplateLoadResponse(Convert.ToBase64String(templateServerData));
        }

        byte[]? serverData = await _objectStoreClient.GetAsync(encounterBuildplate.ServerDataObjectId);
        if (serverData is null)
        {
            Log.Error($"Data object {encounterBuildplate.ServerDataObjectId} for encounter buildplate {encounterBuildplateId} could not be loaded from object store");
            return null;
        }

        string serverDataBase64 = Convert.ToBase64String(serverData);

        return new BuildplateLoadResponse(serverDataBase64);
    }

    private async Task<bool> HandleSaved(string instanceId, string dataBase64, long timestamp)
    {
        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);
        if (instanceInfo is null)
        {
            return false;
        }

        if (instanceInfo.Type != BuildplateInstancesManager.InstanceType.BUILD)
        {
            return false;
        }

        string? playerId = instanceInfo.PlayerId;
        string buildplateId = instanceInfo.BuildplateId;

        Debug.Assert(playerId is not null);

        byte[] serverData;
        try
        {
            serverData = Convert.FromBase64String(dataBase64);
        }
        catch
        {
            return false;
        }

        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("buildplates", playerId, typeof(Buildplates))
            .ExecuteAsync(_earthDB);
        Buildplates.Buildplate? buildplateUnsafeForPreviewGenerator = results.Get<Buildplates>("buildplates").GetBuildplate(buildplateId);
        if (buildplateUnsafeForPreviewGenerator is null)
        {
            return false;
        }

        string? preview = await BuildplateInstancesManager.GetBuildplatePreviewAsync(serverData, buildplateUnsafeForPreviewGenerator.Night);
        if (preview is null)
        {
            Log.Warning("Could not generate preview for buildplate");
        }

        string? serverDataObjectId = await _objectStoreClient.StoreAsync(serverData);
        if (serverDataObjectId is null)
        {
            Log.Error($"Could not store new data object for buildplate {buildplateId} in object store");
            return false;
        }

        string? previewObjectId;
        if (preview is not null)
        {
            previewObjectId = await _objectStoreClient.StoreAsync(Encoding.ASCII.GetBytes(preview));
            if (previewObjectId is null)
            {
                Log.Warning($"Could not store new preview object for buildplate {buildplateId} in object store");
            }
        }
        else
        {
            previewObjectId = null;
        }

        try
        {
            EarthDB.Results results1 = await new EarthDB.Query(true)
                .Get("buildplates", playerId, typeof(Buildplates))
                .Then(results2 =>
                {
                    Buildplates buildplates = results2.Get<Buildplates>("buildplates");
                    Buildplates.Buildplate? buildplate = buildplates.GetBuildplate(buildplateId);
                    if (buildplate is not null)
                    {
                        string oldServerDataObjectId = buildplate.ServerDataObjectId;

                        buildplate = buildplate with { LastModified = timestamp, ServerDataObjectId = serverDataObjectId };

                        string oldPreviewObjectId;
                        if (previewObjectId is not null)
                        {
                            oldPreviewObjectId = buildplate.PreviewObjectId;
                            buildplate = buildplate with { PreviewObjectId = previewObjectId };
                        }
                        else
                        {
                            oldPreviewObjectId = "";
                        }

                        buildplates.RemoveBuildplate(buildplateId);
                        buildplates.AddBuildplate(buildplateId, buildplate);

                        return new EarthDB.Query(true)
                            .Update("buildplates", playerId, buildplates)
                            .Extra("exists", true)
                            .Extra("oldServerDataObjectId", oldServerDataObjectId)
                            .Extra("oldPreviewObjectId", oldPreviewObjectId);
                    }
                    else
                    {
                        return new EarthDB.Query(false)
                            .Extra("exists", false);
                    }
                })
                .ExecuteAsync(_earthDB);

            bool exists = (bool)results1.GetExtra("exists");
            if (exists)
            {
                string oldServerDataObjectId = (string)results1.GetExtra("oldServerDataObjectId");
                await _objectStoreClient.DeleteAsync(oldServerDataObjectId);

                string oldPreviewObjectId = (string)results1.GetExtra("oldPreviewObjectId");
                if (!string.IsNullOrEmpty(oldPreviewObjectId))
                {
                    await _objectStoreClient.DeleteAsync(oldPreviewObjectId);
                }

                Log.Information($"Stored new snapshot for buildplate {buildplateId}");

                return true;
            }
            else
            {
                await _objectStoreClient.DeleteAsync(serverDataObjectId);
                if (previewObjectId is not null)
                {
                    await _objectStoreClient.DeleteAsync(previewObjectId);
                }

                return false;
            }
        }
        catch (EarthDB.DatabaseException)
        {
            await _objectStoreClient.DeleteAsync(serverDataObjectId);
            if (previewObjectId is not null)
            {
                await _objectStoreClient.DeleteAsync(previewObjectId);
            }

            throw;
        }
    }

    private async Task<PlayerConnectedResponse?> HandlePlayerConnected(string instanceId, PlayerConnectedRequest playerConnectedRequest, long timestamp)
    {
        // TODO: check join code etc.

        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);

        if (instanceInfo is null)
        {
            return null;
        }

        _statsSessions.Open(instanceId, playerConnectedRequest.Uuid, timestamp);
        BuildplateInstancesManager.NotifyPlayerPresenceChanged(instanceId, playerConnectedRequest.Uuid);

        if (instanceInfo.Type is BuildplateInstancesManager.InstanceType.ENCOUNTER or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE &&
            _statsSessions.FirstAdventureVisit(instanceId, playerConnectedRequest.Uuid))
        {
            await PlayerStatsUtils.AddAsync(playerConnectedRequest.Uuid, stats => stats.AdventuresPlayed++, _earthDB);
        }

        InventoryResponse? initialInventoryContents;
        switch (instanceInfo.Type)
        {
            case BuildplateInstancesManager.InstanceType.BUILD:
                {
                    initialInventoryContents = null;
                }

                break;
            case BuildplateInstancesManager.InstanceType.PLAY:
            case BuildplateInstancesManager.InstanceType.ENCOUNTER:
            case BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE:
                {
                    bool tutorial = TutorialAdventure.RestartsAfterDeath(Program.staticData, instanceInfo);
                    Inventory? tutorialInventory = null;
                    Hotbar? tutorialHotbar = null;
                    EarthDB.Query query = new EarthDB.Query(tutorial)
                        .Get("inventory", playerConnectedRequest.Uuid, typeof(Inventory))
                        .Get("hotbar", playerConnectedRequest.Uuid, typeof(Hotbar));
                    if (tutorial)
                    {
                        query.Then(results1 =>
                        {
                            tutorialInventory = results1.Get<Inventory>("inventory");
                            tutorialHotbar = TutorialAdventure.FillWithStarterKit(
                                tutorialInventory,
                                TutorialAdventure.StarterKit(Program.staticData),
                                itemId => _catalog.ItemsCatalog.GetItem(itemId)?.Stackable);
                            return new EarthDB.Query(true)
                                .Update("inventory", playerConnectedRequest.Uuid, tutorialInventory)
                                .Update("hotbar", playerConnectedRequest.Uuid, tutorialHotbar);
                        }, false);
                    }

                    EarthDB.Results results = await query.ExecuteAsync(_earthDB);

                    Inventory inventory = tutorialInventory ?? results.Get<Inventory>("inventory");
                    Hotbar hotbar = tutorialHotbar ?? results.Get<Hotbar>("hotbar");

                    if (instanceInfo.Type is BuildplateInstancesManager.InstanceType.ENCOUNTER or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE)
                    {
                        if (AdventureDeathLoss.Revive(instanceId, playerConnectedRequest.Uuid))
                        {
                            _adventureBackpacks.Close(instanceId, playerConnectedRequest.Uuid);
                        }

                        _adventureBackpacks.Open(instanceId, playerConnectedRequest.Uuid, hotbar);
                        await PublishAdventureExperience(_adventureExperienceTotals.Announcement(instanceId, playerConnectedRequest.Uuid));
                    }

                    initialInventoryContents = new InventoryResponse(
                        [.. Enumerable.Concat(
                            inventory.StackableItems
                                .Select(item => new InventoryResponse.Item(item.Id, item.Count ?? 1, null, 0)),
                            inventory.NonStackableItems
                                .SelectMany(item => item.Instances
                                    .Select(instance => new InventoryResponse.Item(item.Id, 1, instance.InstanceId, instance.Wear)))
                        ).Where(item => item.Count > 0)],
                        [.. hotbar.Items.Select(item => item is { Count: > 0 } ? new InventoryResponse.HotbarItem(item.Uuid, item.Count, item.InstanceId) : null)]
                    );
                }

                break;
            case BuildplateInstancesManager.InstanceType.SHARED_BUILD or BuildplateInstancesManager.InstanceType.SHARED_PLAY:

                {
                    EarthDB.Results results = await new EarthDB.Query(false)
                        .Get("sharedBuildplates", "", typeof(SharedBuildplates))
                        .ExecuteAsync(_earthDB);
                    SharedBuildplates sharedBuildplates = results.Get<SharedBuildplates>("sharedBuildplates");
                    SharedBuildplates.SharedBuildplate? sharedBuildplate = sharedBuildplates.GetSharedBuildplate(instanceInfo.BuildplateId);
                    if (sharedBuildplate is null)
                    {
                        return null;
                    }

                    initialInventoryContents = new InventoryResponse(
                        [.. Enumerable.Concat(
                            sharedBuildplate.Hotbar
                                .Where(item => item is { Count: > 0, InstanceId: null })
                                .GroupBy(item => item!.Uuid)
                                .ToDictionary(
                                    group => group.Key, 
                                    group => group.Sum(item => item!.Count)
                                )
                                .Select(entry => new InventoryResponse.Item(entry.Key, entry.Value, null, 0)),
                            sharedBuildplate.Hotbar
                                .Where(item => item is { Count: > 0, InstanceId: not null })
                                .Select(item => new InventoryResponse.Item(item!.Uuid, 1, item.InstanceId, item.Wear))
                        )],
                        [.. sharedBuildplate.Hotbar.Select(item => item is { Count: > 0 } ? new InventoryResponse.HotbarItem(item.Uuid, item.Count, item.InstanceId) : null)]
                    );
                }

                break;
            default:
                {
                    // shouldn't happen, safe default
                    initialInventoryContents = new InventoryResponse([], new InventoryResponse.HotbarItem[7]);
                }

                break;
        }

        if (DiscardInventories.UsesDiscard(instanceInfo.Type) && initialInventoryContents is not null)
        {
            _discardInventories.Open(instanceId, playerConnectedRequest.Uuid, initialInventoryContents);
        }

        var playerConnectedResponse = new PlayerConnectedResponse(
            true,
            initialInventoryContents
        );

        return playerConnectedResponse;
    }

    private async Task<PlayerDisconnectedResponse?> HandlePlayerDisconnected(string instanceId, PlayerDisconnectedRequest playerDisconnectedRequest, long timestamp)
    {
        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);
        if (instanceInfo is null)
        {
            return null;
        }

        int playedSeconds = _statsSessions.Close(instanceId, playerDisconnectedRequest.PlayerId, timestamp);
        BuildplateInstancesManager.NotifyPlayerPresenceChanged(instanceId, playerDisconnectedRequest.PlayerId);
        if (playedSeconds > 0)
        {
            await PlayerStatsUtils.AddAsync(playerDisconnectedRequest.PlayerId, stats => stats.BuildplateSeconds += playedSeconds, _earthDB);
        }

        if (PlayerHealthPolicy.PersistsOnDisconnect(Program.HealthResetsEachSession, instanceInfo.Type)
            && !TutorialAdventure.IsTutorialTemplate(Program.staticData, instanceInfo.BuildplateId)
            && playerDisconnectedRequest.Health is float health)
        {
            try
            {
                await new EarthDB.Query(true)
                    .Get("profile", playerDisconnectedRequest.PlayerId, typeof(Profile))
                    .Then(results1 =>
                    {
                        Profile profile = results1.Get<Profile>("profile");
                        profile.Health = PlayerHealthPolicy.HealthAfterSession(health);
                        return new EarthDB.Query(true)
                            .Update("profile", playerDisconnectedRequest.PlayerId, profile);
                    })
                    .ExecuteAsync(_earthDB);
            }
            catch (EarthDB.DatabaseException exception)
            {
                Log.Warning(exception, "Could not persist player health after disconnect");
            }
        }

        _discardInventories.Close(instanceId, playerDisconnectedRequest.PlayerId);

        bool usesBackpack = instanceInfo.Type is BuildplateInstancesManager.InstanceType.ENCOUNTER or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE;
        if (usesBackpack)
        {
            _adventureBackpacks.Close(instanceId, playerDisconnectedRequest.PlayerId);

            if (AdventureDeathLoss.IsDead(instanceId, playerDisconnectedRequest.PlayerId))
            {
                TutorialAdventure.RestartAfterDeath(Program.staticData, instanceInfo, Program.buildplateInstancesManager.StopAdventureInstancesAsync);
            }

            InventoryResponse? backpackContents = playerDisconnectedRequest.BackpackContents;
            if (backpackContents is null || AdventureDeathLoss.IsDead(instanceId, playerDisconnectedRequest.PlayerId))
            {
                return new PlayerDisconnectedResponse();
            }

            EarthDB.Results results = await new EarthDB.Query(true)
                .Get("inventory", playerDisconnectedRequest.PlayerId, typeof(Inventory))
                .Get("journal", playerDisconnectedRequest.PlayerId, typeof(Journal))
                .Then(results1 =>
                {
                    Inventory inventory = results1.Get<Inventory>("inventory");
                    Journal journal = results1.Get<Journal>("journal");

                    LinkedList<string> unlockedJournalItems = [];
                    InventoryResponse.Item[] backpackItems = backpackContents.Items ?? [];
                    foreach (InventoryResponse.Item item in backpackItems)
                    {
                        if (item is null || item.Count <= 0)
                        {
                            continue;
                        }

                        Catalog.ItemsCatalogR.Item? catalogItem = _catalog.ItemsCatalog.GetItem(item.Id);
                        if (catalogItem is null)
                        {
                            Log.Error("Backpack contents contained item that is not in item catalog");
                            continue;
                        }

                        if (!catalogItem.Stackable && item.InstanceId is null)
                        {
                            Log.Error("Backpack contents contained non-stackable item without instance ID");
                            continue;
                        }

                        if (catalogItem.Stackable)
                        {
                            inventory.AddItems(item.Id, item.Count);
                        }
                        else
                        {
                            Debug.Assert(item.InstanceId is not null);

                            inventory.AddItems(item.Id, [new NonStackableItemInstance(item.InstanceId, item.Wear)]);
                        }

                        if (journal.AddCollectedItem(item.Id, timestamp, item.Count) == 0)
                        {
                            if (catalogItem.JournalEntry is not null)
                            {
                                unlockedJournalItems.AddLast(item.Id);
                            }
                        }

                    }

                    AdventureCrystals.Trim(inventory, _catalog.ItemsCatalog);

                    var hotbar = new Hotbar();
                    InventoryResponse.HotbarItem?[] backpackHotbar = backpackContents.Hotbar ?? [];
                    for (int index = 0; index < 7 && index < backpackHotbar.Length; index++)
                    {
                        InventoryResponse.HotbarItem? hotbarItem = backpackHotbar[index];
                        if (hotbarItem is not null && _catalog.ItemsCatalog.GetItem(hotbarItem.Id) is not null && hotbarItem.Count > 0)
                        {
                            hotbar.Items[index] = new Hotbar.Item(hotbarItem.Id, hotbarItem.Count, hotbarItem.InstanceId);
                        }
                    }

                    hotbar.LimitToInventory(inventory);

                    EarthDB.Query query = new EarthDB.Query(true)
                            .Update("inventory", playerDisconnectedRequest.PlayerId, inventory)
                            .Update("hotbar", playerDisconnectedRequest.PlayerId, hotbar)
                            .Update("journal", playerDisconnectedRequest.PlayerId, journal);
                    foreach (string itemId in unlockedJournalItems)
                    {
                        query.Then(TokenUtils.AddToken(playerDisconnectedRequest.PlayerId, new Tokens.JournalItemUnlockedToken(itemId)));
                    }

                    return query;
                })
                .ExecuteAsync(_earthDB);
        }

        return new PlayerDisconnectedResponse();
    }

    private async Task<bool?> HandlePlayerDead(string instanceId, string playerId, long currentTime)
    {
        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);
        if (instanceInfo is null)
        {
            return null;
        }

        await PlayerStatsUtils.AddAsync(playerId, stats => stats.Deaths++, _earthDB);

        bool respawn = instanceInfo.Type is BuildplateInstancesManager.InstanceType.BUILD or BuildplateInstancesManager.InstanceType.SHARED_BUILD;
        if (!respawn)
        {
            if (AdventureDeathLoss.RecordDeath(Program.staticData, instanceInfo, playerId))
            {
                if (!AdventureDeathLoss.LosesItems(Program.staticData, instanceInfo))
                {
                    Log.Information($"Player {playerId} died in tutorial instance {instanceId} and keeps their items");
                }
                else
                {
                    try
                    {
                        await LoseAdventureItemsAsync(instanceId, playerId, currentTime);
                    }
                    catch (Exception exception)
                    {
                        AdventureDeathLoss.Revive(instanceId, playerId);
                        Log.Error(exception, "Could not take the adventure items of {PlayerId} who died in instance {InstanceId}", playerId, instanceId);
                    }
                }
            }

            await RecordPlayerDiedAsync(playerId, currentTime);
        }

        return respawn;
    }

    private async Task LoseAdventureItemsAsync(string instanceId, string playerId, long currentTime)
    {
        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", playerId, typeof(Inventory))
            .Get("hotbar", playerId, typeof(Hotbar))
            .Get("boosts", playerId, typeof(Boosts))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                Hotbar hotbar = results1.Get<Hotbar>("hotbar");
                Boosts boosts = results1.Get<Boosts>("boosts");

                BoostUtils.StatModiferValues modifiers = BoostUtils.GetActiveStatModifiers(boosts, currentTime, _catalog.ItemsCatalog);
                Inventory? backpack = _adventureBackpacks.GetContents(instanceId, playerId, inventory);
                if (backpack is null)
                {
                    return new EarthDB.Query(false).Extra("lost", new Inventory());
                }

                Inventory lost = AdventureDeathLoss.Apply(inventory, hotbar, backpack, modifiers.KeepHotbar, modifiers.KeepInventory);

                return new EarthDB.Query(true)
                    .Update("inventory", playerId, inventory)
                    .Update("hotbar", playerId, hotbar)
                    .Extra("lost", lost);
            })
            .ExecuteAsync(_earthDB);

        _adventureBackpacks.Empty(instanceId, playerId);

        var lost = (Inventory)results.GetExtra("lost");
        int stackable = lost.StackableItems.Sum(item => item.Count ?? 0);
        int nonStackable = lost.NonStackableItems.Sum(item => item.Instances.Length);
        Log.Information($"Player {playerId} died in instance {instanceId} and lost {stackable} items and {nonStackable} tools");
    }

    private sealed record EffectInfo(
        long EndTime,
        Catalog.ItemsCatalogR.Item.BoostInfoR.Effect Effect
    );
    private async Task<InitialPlayerStateResponse?> HandleGetInitialPlayerState(string instanceId, string playerId, long currentTime)
    {
        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);

        if (instanceInfo is null)
        {
            return null;
        }

        var (useHealth, useBoosts) = instanceInfo.Type switch
        {
            BuildplateInstancesManager.InstanceType.BUILD => (false, false),
            BuildplateInstancesManager.InstanceType.PLAY => (true, true),
            BuildplateInstancesManager.InstanceType.SHARED_BUILD => (false, false),
            BuildplateInstancesManager.InstanceType.SHARED_PLAY => (true, true),
            BuildplateInstancesManager.InstanceType.ENCOUNTER => (true, true),
            BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE => (true, true),
            _ => (false, false),
        };

        if (!useHealth && !useBoosts)
        {
            return new InitialPlayerStateResponse(20.0f, []);
        }
        else
        {
            if (!useBoosts)
            {
                throw new UnreachableException();
            }

            EarthDB.Results results = await new EarthDB.Query(false)
                .Get("profile", playerId, typeof(Profile))
                .Get("boosts", playerId, typeof(Boosts))
                .ExecuteAsync(_earthDB);
            Profile profile = results.Get<Profile>("profile");
            Boosts boosts = results.Get<Boosts>("boosts");

            float maxHealth = BoostUtils.GetMaxPlayerHealth(boosts, currentTime, _catalog.ItemsCatalog);

            return new InitialPlayerStateResponse(
                TutorialAdventure.IsTutorialTemplate(Program.staticData, instanceInfo.BuildplateId)
                    ? maxHealth
                    : PlayerHealthPolicy.InitialHealth(Program.HealthResetsEachSession, instanceInfo.Type, profile.Health, maxHealth),
                [.. boosts.ActiveBoosts
                .Where(activeBoost => activeBoost is not null)
                .Where(activeBoost => activeBoost!.StartTime + activeBoost.Duration >= currentTime)
                .SelectMany(activeBoost => _catalog.ItemsCatalog.GetItem(activeBoost!.ItemId)!.BoostInfo!.Effects.Select(effect => new EffectInfo(activeBoost.StartTime + activeBoost.Duration, effect)))
                .Where(effectInfo => effectInfo.Effect.Type is CICIBIEType.ADVENTURE_XP or CICIBIEType.DEFENSE or CICIBIEType.EATING or CICIBIEType.HEALTH or CICIBIEType.MINING_SPEED or CICIBIEType.STRENGTH)
                .Select(effectInfo => new InitialPlayerStateResponse.BoostStatusEffect(
                    effectInfo.Effect.Type switch
                    {
                        CICIBIEType.ADVENTURE_XP => InitialPlayerStateResponse.BoostStatusEffect.TypeE.ADVENTURE_XP,
                        CICIBIEType.DEFENSE => InitialPlayerStateResponse.BoostStatusEffect.TypeE.DEFENSE,
                        CICIBIEType.EATING => InitialPlayerStateResponse.BoostStatusEffect.TypeE.EATING,
                        CICIBIEType.HEALTH => InitialPlayerStateResponse.BoostStatusEffect.TypeE.HEALTH,
                        CICIBIEType.MINING_SPEED => InitialPlayerStateResponse.BoostStatusEffect.TypeE.MINING_SPEED,
                        CICIBIEType.STRENGTH => InitialPlayerStateResponse.BoostStatusEffect.TypeE.STRENGTH,
                        _ => throw new UnreachableException(),
                    },
                    effectInfo.Effect.Value,
                    effectInfo.EndTime - currentTime
                ))]
            );
        }
    }

#pragma warning disable IDE0060 // Remove unused parameter
    private async Task<InventoryResponse?> HandleGetInventory(string instanceId, string requestedInventoryPlayerId)
#pragma warning restore IDE0060 // Remove unused parameter
    {
        if (_discardInventories.Get(instanceId, requestedInventoryPlayerId) is { } discardSession)
        {
            return discardSession.Contents();
        }

        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("inventory", requestedInventoryPlayerId, typeof(Inventory))
            .Get("hotbar", requestedInventoryPlayerId, typeof(Hotbar))
            .ExecuteAsync(_earthDB);
        Inventory inventory = results.Get<Inventory>("inventory");
        Hotbar hotbar = results.Get<Hotbar>("hotbar");

        Inventory? backpack = _adventureBackpacks.GetContents(instanceId, requestedInventoryPlayerId, inventory);
        if (backpack is not null)
        {
            inventory = backpack;
            hotbar.LimitToInventory(inventory);
        }

        return ToInventoryResponse(inventory, hotbar);
    }

    internal static InventoryResponse ToInventoryResponse(Inventory inventory, Hotbar hotbar)
        => new(
            [.. Enumerable.Concat(
                inventory.StackableItems
                    .Select(item => new InventoryResponse.Item(item.Id, item.Count ?? 1, null, 0)),
                inventory.NonStackableItems
                    .SelectMany(item => item.Instances
                    .Select(instance => new InventoryResponse.Item(item.Id, 1, instance.InstanceId, instance.Wear)))
            ).Where(item => item.Count > 0)],
            [.. hotbar.Items.Select(item => item is not null && item.Count > 0 ? new InventoryResponse.HotbarItem(item.Uuid, item.Count, item.InstanceId) : null)]
        );

#pragma warning disable IDE0060 // Remove unused parameter
    private async Task<bool> HandleInventoryAdd(string instanceId, InventoryAddItemMessage inventoryAddItemMessage, long timestamp)
#pragma warning restore IDE0060 // Remove unused parameter
    {
        Catalog.ItemsCatalogR.Item? catalogItem = _catalog.ItemsCatalog.GetItem(inventoryAddItemMessage.ItemId);
        if (catalogItem is null)
        {
            return false;
        }

        if (!catalogItem.Stackable && inventoryAddItemMessage.InstanceId is null)
        {
            return false;
        }

        if (AdventureDeathLoss.IsDead(instanceId, inventoryAddItemMessage.PlayerId))
        {
            Log.Information($"Dropping {inventoryAddItemMessage.Count} {inventoryAddItemMessage.ItemId} for player {inventoryAddItemMessage.PlayerId}, who died in instance {instanceId}");
            return true;
        }

        if (_discardInventories.Get(instanceId, inventoryAddItemMessage.PlayerId) is { } discardSession)
        {
            discardSession.Add(inventoryAddItemMessage.ItemId, inventoryAddItemMessage.Count, inventoryAddItemMessage.InstanceId, inventoryAddItemMessage.Wear);
            return true;
        }

        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", inventoryAddItemMessage.PlayerId, typeof(Inventory))
            .Get("journal", inventoryAddItemMessage.PlayerId, typeof(Journal))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                Journal journal = results1.Get<Journal>("journal");

                int kept;
                if (catalogItem.Stackable)
                {
                    kept = AdventureCrystals.AddAndTrim(inventory, inventoryAddItemMessage.ItemId, inventoryAddItemMessage.Count, _catalog.ItemsCatalog);
                }
                else
                {
                    inventory.AddItems(inventoryAddItemMessage.ItemId, [new NonStackableItemInstance(inventoryAddItemMessage.InstanceId!, inventoryAddItemMessage.Wear)]);
                    kept = 1;
                }

                bool journalItemUnlocked = false;
                if (journal.AddCollectedItem(inventoryAddItemMessage.ItemId, timestamp, inventoryAddItemMessage.Count) == 0)
                {
                    if (catalogItem.JournalEntry is not null)
                    {
                        journalItemUnlocked = true;
                    }
                }

                AdventureCrystals.Trim(inventory, _catalog.ItemsCatalog);

                EarthDB.Query query = new EarthDB.Query(true)
                    .Update("inventory", inventoryAddItemMessage.PlayerId, inventory)
                    .Update("journal", inventoryAddItemMessage.PlayerId, journal)
                    .Extra("kept", kept);

                if (journalItemUnlocked)
                {
                    query.Then(TokenUtils.AddToken(inventoryAddItemMessage.PlayerId, new Tokens.JournalItemUnlockedToken(inventoryAddItemMessage.ItemId)), false);
                }

                return query;
            })
            .ExecuteAsync(_earthDB);

        int newlyCollected = _adventureBackpacks.Add(instanceId, inventoryAddItemMessage.PlayerId, inventoryAddItemMessage.ItemId, (int)results.GetExtra("kept"), inventoryAddItemMessage.InstanceId);

        int collectedExperience = await AdventureExperience.AwardCollectedAsync(_earthDB, Program.staticData, BuildplateInstancesManager.GetInstanceInfo(instanceId)?.Type, inventoryAddItemMessage.PlayerId, inventoryAddItemMessage.ItemId, newlyCollected, timestamp);
        await PublishAdventureExperience(_adventureExperienceTotals.Record(instanceId, inventoryAddItemMessage.PlayerId, collectedExperience, false));

        return true;
    }

    private async Task<object> HandleInventoryRemove(string instanceId, InventoryRemoveItemRequest inventoryRemoveItemRequest)
    {
        if (AdventureDeathLoss.IsDead(instanceId, inventoryRemoveItemRequest.PlayerId))
        {
            return AdventureDeathLoss.RemovedFromDeadPlayer(inventoryRemoveItemRequest.InstanceId, inventoryRemoveItemRequest.Count);
        }

        if (_discardInventories.Get(instanceId, inventoryRemoveItemRequest.PlayerId) is { } discardSession)
        {
            return discardSession.Remove(inventoryRemoveItemRequest.ItemId, inventoryRemoveItemRequest.Count, inventoryRemoveItemRequest.InstanceId);
        }

        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", inventoryRemoveItemRequest.PlayerId, typeof(Inventory))
            .Get("hotbar", inventoryRemoveItemRequest.PlayerId, typeof(Hotbar))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                Hotbar hotbar = results1.Get<Hotbar>("hotbar");

                object result = TakeFromInventory(inventory, inventoryRemoveItemRequest.ItemId, inventoryRemoveItemRequest.Count, inventoryRemoveItemRequest.InstanceId, out bool missing);
                if (missing)
                {
                    Log.Warning($"Buildplate instance {instanceId} attempted to remove item {inventoryRemoveItemRequest.ItemId} {(inventoryRemoveItemRequest.InstanceId is not null ? inventoryRemoveItemRequest.InstanceId : inventoryRemoveItemRequest.Count - (int)result)} from player {inventoryRemoveItemRequest.PlayerId} that is not in inventory");
                }

                hotbar.LimitToInventory(inventory);

                return new EarthDB.Query(true)
                    .Update("inventory", inventoryRemoveItemRequest.PlayerId, inventory)
                    .Update("hotbar", inventoryRemoveItemRequest.PlayerId, hotbar)
                    .Extra("result", result);
            })
            .ExecuteAsync(_earthDB);

        _adventureBackpacks.Remove(instanceId, inventoryRemoveItemRequest.PlayerId, inventoryRemoveItemRequest.ItemId, inventoryRemoveItemRequest.Count, inventoryRemoveItemRequest.InstanceId);

        return results.GetExtra("result");
    }

    internal static object TakeFromInventory(Inventory inventory, string itemId, int count, string? instanceId, out bool missing)
    {
        if (instanceId is not null)
        {
            missing = inventory.TakeItems(itemId, [instanceId]) is null;
            return !missing;
        }

        if (inventory.TakeItems(itemId, count))
        {
            missing = false;
            return count;
        }

        int available = inventory.GetItemCount(itemId);
        if (!inventory.TakeItems(itemId, available))
        {
            available = 0;
        }

        missing = true;
        return available;
    }

    internal static bool SetWear(Inventory inventory, string itemId, string instanceId, int wear)
    {
        if (inventory.GetItemInstance(itemId, instanceId) is null)
        {
            return false;
        }

        if (inventory.TakeItems(itemId, [instanceId]) is null)
        {
            throw new InvalidOperationException();
        }

        inventory.AddItems(itemId, [new NonStackableItemInstance(instanceId, wear)]);
        return true;
    }

    internal static Hotbar HotbarFromMessage(Inventory inventory, InventorySetHotbarMessage message)
    {
        var hotbar = new Hotbar();
        InventorySetHotbarMessage.Item[] requestedItems = message.Items ?? [];
        for (int index = 0; index < hotbar.Items.Length; index++)
        {
            InventorySetHotbarMessage.Item? item = index < requestedItems.Length ? requestedItems[index] : null;
            hotbar.Items[index] = item is not null ? new Hotbar.Item(item.ItemId, item.Count, item.InstanceId) : null;
        }

        hotbar.LimitToInventory(inventory);
        return hotbar;
    }

    private async Task<bool> HandleInventoryUpdateWear(string instanceId, InventoryUpdateItemWearMessage inventoryUpdateItemWearMessage)
    {
        if (_discardInventories.Get(instanceId, inventoryUpdateItemWearMessage.PlayerId) is { } discardSession)
        {
            discardSession.UpdateWear(inventoryUpdateItemWearMessage.ItemId, inventoryUpdateItemWearMessage.InstanceId, inventoryUpdateItemWearMessage.Wear);
            return true;
        }

        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", inventoryUpdateItemWearMessage.PlayerId, typeof(Inventory))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");

                if (!SetWear(inventory, inventoryUpdateItemWearMessage.ItemId, inventoryUpdateItemWearMessage.InstanceId, inventoryUpdateItemWearMessage.Wear))
                {
                    Log.Warning($"Buildplate instance {instanceId} attempted to update item wear for item {inventoryUpdateItemWearMessage.ItemId} {inventoryUpdateItemWearMessage.InstanceId} player {inventoryUpdateItemWearMessage.PlayerId} that is not in inventory");
                }

                return new EarthDB.Query(true)
                    .Update("inventory", inventoryUpdateItemWearMessage.PlayerId, inventory);
            })
            .ExecuteAsync(_earthDB);
        return true;
    }

    private async Task<bool> HandleInventorySetHotbar(string instanceId, InventorySetHotbarMessage inventorySetHotbarMessage)
    {
        if (AdventureDeathLoss.IsDead(instanceId, inventorySetHotbarMessage.PlayerId))
        {
            return true;
        }

        if (_discardInventories.Get(instanceId, inventorySetHotbarMessage.PlayerId) is { } discardSession)
        {
            discardSession.SetHotbar(inventorySetHotbarMessage);
            return true;
        }

        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("inventory", inventorySetHotbarMessage.PlayerId, typeof(Inventory))
            .Then(results1 =>
            {
                Inventory inventory = results1.Get<Inventory>("inventory");
                Hotbar hotbar = HotbarFromMessage(inventory, inventorySetHotbarMessage);

                return new EarthDB.Query(true)
                    .Update("hotbar", inventorySetHotbarMessage.PlayerId, hotbar);
            })
            .ExecuteAsync(_earthDB);

        return true;
    }

    // either can be null when the JSON has them as null or leaves them out
    private async Task<bool> HandleAdventureChestBroken(string? instanceId, AdventureChestBrokenMessage? adventureChestBrokenMessage, long timestamp)
    {
        if (instanceId is null || adventureChestBrokenMessage is not { IsComplete: true })
        {
            Log.Error($"Incomplete adventureChestBroken request for instance {instanceId}");
            return false;
        }

        BuildplateInstancesManager.InstanceInfo? instanceInfo = BuildplateInstancesManager.GetInstanceInfo(instanceId);
        if (instanceInfo is null)
        {
            Log.Debug($"Ignoring adventure chest in unknown instance {instanceId}");
            return true;
        }

        if (instanceInfo.Type is not (BuildplateInstancesManager.InstanceType.ENCOUNTER or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE))
        {
            Log.Debug($"Ignoring adventure chest in {instanceInfo.Type} instance {instanceId}");
            return true;
        }

        if (_adventureChestBlocks is null)
        {
            Log.Debug($"Ignoring adventure chest in instance {instanceId}, adventure chests are off");
            return true;
        }

        AdventureChestBlocks.RarityE? rarity = _adventureChestBlocks.GetRarity(adventureChestBrokenMessage.BlockState);
        if (rarity is null)
        {
            Log.Debug($"Ignoring {adventureChestBrokenMessage.BlockState} in instance {instanceId}, it is not an adventure chest block");
            return true;
        }

        // the bridge logs players in with their player ID as their Minecraft name
        string breakerId = adventureChestBrokenMessage.MinecraftName;

        if (!_brokenAdventureChests.TryAdd(instanceId, adventureChestBrokenMessage.X, adventureChestBrokenMessage.Y, adventureChestBrokenMessage.Z, timestamp))
        {
            Log.Debug($"Ignoring adventure chest at {adventureChestBrokenMessage.X} {adventureChestBrokenMessage.Y} {adventureChestBrokenMessage.Z} in instance {instanceId}, it has already been broken");
            return true;
        }

        IReadOnlyList<string> playerIds = BuildplateInstancesManager.GetConnectedPlayers(instanceId, breakerId);
        if (playerIds.Count == 0)
        {
            playerIds = [instanceInfo.PlayerId ?? breakerId];
        }

        Log.Information($"Adventure chest broken in instance {instanceId} by {breakerId} ({rarity.Value}), loot for {string.Join(", ", playerIds)}");
        ChallengeEvents.EventRule? rareChestRule = rarity.Value == AdventureChestBlocks.RarityE.RARE ? ChallengeEvents.GetEventRule("adventure_rare_chest") : null;
        foreach (string playerId in playerIds)
        {
            await ChallengeEvents.RecordAdventureCompletedAsync(playerId, _earthDB);
            if (rareChestRule is not null)
            {
                await ChallengeEvents.RecordChallengeEventAsync(playerId, "adventure_rare_chest", rareChestRule, _earthDB);
            }
        }

        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> loot = await AdventureChestRewards.RollAndShareAsync(playerIds, instanceId, rarity.Value.ToString(), timestamp, instanceInfo.BuildplateId, _adventureBackpacks);
        foreach (string playerId in playerIds)
        {
            IReadOnlyDictionary<string, int>? items = loot.GetValueOrDefault(playerId);
            if (items is not null)
            {
                await PublishAdventureChestLoot(instanceId, AdventureChestLootMessage.Create(playerId, rarity.Value.ToString().ToLowerInvariant(), items));
            }

            await RecordAdventurePlayedAsync(playerId, instanceId, instanceInfo.Type, timestamp, items);
        }

        TutorialAdventure.EndAfterChest(Program.tappablesManager, Program.staticData, instanceInfo);

        return true;
    }

    private async Task RecordAdventurePlayedAsync(string playerId, string instanceId, BuildplateInstancesManager.InstanceType instanceType, long timestamp, IReadOnlyDictionary<string, int>? items)
    {
        string gameplayMode = instanceType == BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE ? ActivityLogUtils.PlayerAdventureGameplayMode : "Encounter";
        try
        {
            await ActivityLogUtils.AddAdventurePlayed(playerId, timestamp, instanceId, gameplayMode, items).ExecuteAsync(_earthDB);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Could not add the adventure of instance {InstanceId} to the activity log of {PlayerId}", instanceId, playerId);
        }
    }

    private async Task RecordPlayerDiedAsync(string playerId, long timestamp)
    {
        try
        {
            await ActivityLogUtils.AddEntry(playerId, new ActivityLog.PlayerDiedEntry(timestamp)).ExecuteAsync(_earthDB);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Could not add a death to the activity log of {PlayerId}", playerId);
        }
    }

    private async Task PublishAdventureChestLoot(string instanceId, AdventureChestLootMessage message)
        => await PublishToInstanceQueues(instanceId, AdventureChestLootMessage.QueueNames(instanceId), AdventureChestLootMessage.EventType, Json.Serialize(message));

    private async Task PublishAdventureExperience(AdventureExperienceMessage? message)
    {
        if (message is not null)
        {
            await PublishToInstanceQueues(message.InstanceId, AdventureExperienceMessage.QueueNames(message.InstanceId), AdventureExperienceMessage.EventType, Json.Serialize(message));
        }
    }

    private async Task OnMobKilled(string playerId, string stat, int kills)
    {
        string? instanceId = _adventureBackpacks.FindInstanceId(playerId);
        if (instanceId is null || !_statsSessions.IsOpen(instanceId, playerId))
        {
            return;
        }

        IReadOnlyList<string> playerIds = BuildplateInstancesManager.GetConnectedPlayers(instanceId, playerId);
        foreach (AdventureExperienceMessage message in await AdventureExperience.AwardSharedKillsAsync(_earthDB, Program.staticData, _adventureExperienceTotals, BuildplateInstancesManager.GetInstanceInfo(instanceId)?.Type, instanceId, playerIds, stat, kills, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
        {
            await PublishAdventureExperience(message);
        }
    }

    private async Task PublishToInstanceQueues(string instanceId, IEnumerable<string> queueNames, string eventType, string json)
    {
        if (_publisher is null)
        {
            return;
        }

        foreach (string queueName in queueNames)
        {
            try
            {
                if (!await _publisher.PublishAsync(queueName, eventType, json))
                {
                    Log.Warning("Could not publish {EventType} of instance {InstanceId} on {QueueName}", eventType, instanceId, queueName);
                }
            }
            catch (Exception exception)
            {
                Log.Warning(exception, "Could not publish {EventType} of instance {InstanceId} on {QueueName}", eventType, instanceId, queueName);
            }
        }
    }

    private static RequestWithInstanceId<T>? ReadRequest<T>(string str)
    {
        try
        {
            RequestWithInstanceId<T>? request = Json.Deserialize<RequestWithInstanceId<T>>(str);
            return request;
        }
        catch (Exception ex)
        {
            Log.Error($"Bad JSON in buildplates event bus request: {ex}");
            return null;
        }
    }

    private static T? ReadRawRequest<T>(string str)
    {
        try
        {
            T? request = Json.Deserialize<T>(str);
            return request;
        }
        catch (Exception ex)
        {
            Log.Error($"Bad JSON in buildplates event bus request: {ex}");
            return default;
        }
    }

    private sealed record RequestWithInstanceId<T>(
        string InstanceId,
        T Request
    );
}
