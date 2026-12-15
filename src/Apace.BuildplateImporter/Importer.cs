using Serilog;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Apace.Buildplate.Model;
using Apace.Common;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Global;
using Apace.DB.Models.Player;
using Apace.EventBus.Client;
using Apace.ObjectStore.Client;

namespace Apace.BuildplateImporter;

// Outcome of one template import: whether the row was stored and whether the
// event-bus preview generation produced a preview. Preview failure is not a
// storage failure — the row is stored with an empty preview object and the UI
// surfaces the missing preview so it can be regenerated from the panel.
public readonly record struct ImportResult(bool Stored, bool PreviewGenerated)
{
    public static implicit operator bool(ImportResult result) => result.Stored;
}

// Outcome of the database half of a template removal: the object store object
// ids that backed the removed rows (the caller cleans them out of the object
// store) and the player instances that were removed with the template (the
// caller cleans panel-side preview cache rows).
public sealed record TemplateRemoval(IReadOnlyList<string> ObjectIds, IReadOnlyList<(string PlayerId, string BuildplateId)> RemovedInstances);

public sealed class Importer : IAsyncDisposable
{
    public readonly EarthDB EarthDB;
    public readonly EventBusClient? EventBusClient;
    public readonly ObjectStoreClient ObjectStoreClient;
    public readonly ILogger Logger;

    public Importer(EarthDB earthDB, EventBusClient? eventBusClient, ObjectStoreClient objectStoreClient, ILogger logger)
    {
        EarthDB = earthDB;
        EventBusClient = eventBusClient;
        ObjectStoreClient = objectStoreClient;
        Logger = logger;
    }

    public static int ScaleFor(int size)
        => size switch
        {
            8 => 14,
            16 => 33,
            32 => 64,
            _ => 33,
        };

    public async Task<ImportResult> ImportTemplateAsync(string templateId, string name, Stream stream, bool requirePreview = false, int? sizeOverride = null, int? shopPrice = null, string? communityCode = null, CancellationToken cancellationToken = default)
    {
        var worldData = await WorldData.LoadFromZipAsync(stream, Logger, cancellationToken);

        if (worldData is null)
        {
            return new ImportResult(false, false);
        }

        byte[] preview = await GeneratePreview(worldData);

        if (requirePreview && preview.Length == 0)
        {
            return new ImportResult(false, false);
        }

        // Metadata v2 (spec §2): the plate's own display name wins over the
        // caller's fallback (the file name); the suggested price is NOT taken
        // from here — the panel's price field is the authoritative one.
        name = worldData.Metadata?.Name ?? name;

        bool stored = await StoreTemplate(templateId, name, preview, worldData, sizeOverride ?? worldData.Size, shopPrice, communityCode, cancellationToken);

        return new ImportResult(stored, preview.Length > 0);
    }

    public async Task<byte[]?> RegenerateTemplatePreviewAsync(string templateId, CancellationToken cancellationToken = default)
    {
        TemplateBuildplate? template;
        try
        {
            var results = await new EarthDB.ObjectQuery(false)
               .GetBuildplate(templateId)
               .ExecuteAsync(EarthDB, cancellationToken);

            template = results.GetBuildplate(templateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to fetch template {templateId}: {ex}");
            return null;
        }

        if (template is null)
        {
            Logger.Warning($"Template {templateId} does not exist");
            return null;
        }

        if (string.IsNullOrEmpty(template.ServerDataObjectId))
        {
            Logger.Error($"Template '{templateId}' has no associated world data");
            return null;
        }

        var serverData = await ObjectStoreClient.GetAsync(template.ServerDataObjectId);

        if (serverData is null)
        {
            Logger.Error($"Could not get world data for template '{templateId}'");
            return null;
        }

        WorldData? worldData;
        using (var ms = new MemoryStream(serverData))
        {
            worldData = await WorldData.LoadFromZipAsync(ms, Logger, cancellationToken);
        }

        if (worldData is null)
        {
            return null;
        }

        worldData = worldData with { Size = template.Size, Offset = template.Offset, Night = template.Night, };

        byte[] preview = await GeneratePreview(worldData);

        if (preview.Length == 0)
        {
            // Preview generation failed (preview generator not answering on the
            // event bus). Fail the regeneration instead of overwriting whatever
            // preview the template still has with an empty object.
            Logger.Error($"Could not generate preview for template '{templateId}' — keeping the existing preview");
            return null;
        }

        string? newPreviewObjectId = await ObjectStoreClient.StoreAsync(preview);
        if (newPreviewObjectId is null)
        {
            Logger.Error($"Could not store template's preview object in object store '{templateId}'");
            return null;
        }

        var oldPreviewObjectId = template.PreviewObjectId;

        template = template with { PreviewObjectId = newPreviewObjectId, };

        try
        {
            var results = await new EarthDB.ObjectQuery(true)
               .UpdateBuildplate(templateId, template)
               .ExecuteAsync(EarthDB, cancellationToken);

            if (!string.IsNullOrEmpty(oldPreviewObjectId))
            {
                await ObjectStoreClient.DeleteAsync(oldPreviewObjectId);
                Logger.Debug($"Deleted old preview for template '{templateId}'");
            }

            return preview;
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to update template buidplate in database: {ex}");
            await ObjectStoreClient.DeleteAsync(newPreviewObjectId);
            return null;
        }
    }

    public sealed record TemplateWorldRefresh(bool Updated, int PlayerCopiesReplaced, int PlayerCopiesKept);

    public async Task<TemplateWorldRefresh?> RefreshTemplateWorldAsync(string templateId, Stream stream, CancellationToken cancellationToken = default)
    {
        TemplateBuildplate? template;
        try
        {
            var results = await new EarthDB.ObjectQuery(false)
               .GetBuildplate(templateId)
               .ExecuteAsync(EarthDB, cancellationToken);

            template = results.GetBuildplate(templateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to fetch template {templateId}: {ex}");
            return null;
        }

        if (template is null)
        {
            return new TemplateWorldRefresh(false, 0, 0);
        }

        var worldData = await WorldData.LoadFromZipAsync(stream, Logger, cancellationToken);
        if (worldData is null)
        {
            return null;
        }

        byte[]? oldServerData = await ObjectStoreClient.GetAsync(template.ServerDataObjectId);
        if (oldServerData is null)
        {
            Logger.Error($"Could not get world data for template '{templateId}'");
            return null;
        }

        if (WorldBlocks.SameFiles(oldServerData, worldData.ServerData))
        {
            return new TemplateWorldRefresh(false, 0, 0);
        }

        bool blocksChanged = !WorldBlocks.SameBlocks(oldServerData, worldData.ServerData);
        Logger.Information($"World of template {templateId} changed, storing the new world");

        byte[] preview = [];
        for (int attempt = 0; attempt < 6 && preview.Length == 0; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }

            preview = await GeneratePreview(worldData with { Size = template.Size, Offset = template.Offset, Night = template.Night });
        }

        if (preview.Length == 0)
        {
            Logger.Error($"Could not generate preview for template '{templateId}', keeping the old world");
            return null;
        }

        int replaced = 0;
        int kept = 0;
        if (blocksChanged)
        {
            var copies = await FindPlayerCopiesAsync(EarthDB, templateId, Logger, cancellationToken);
            if (copies is null)
            {
                return null;
            }

            foreach (var (playerId, buildplateId) in copies)
            {
                bool replacedCopy;
                try
                {
                    replacedCopy = await ReplaceUntouchedCopyAsync(playerId, buildplateId, oldServerData, worldData.ServerData, preview, cancellationToken);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Failed to check buildplate {buildplateId} of player {playerId}, keeping it: {ex}");
                    replacedCopy = false;
                }

                if (replacedCopy)
                {
                    replaced++;
                }
                else
                {
                    kept++;
                }
            }
        }

        string? serverDataObjectId = await ObjectStoreClient.StoreAsync(worldData.ServerData);
        string? previewObjectId = serverDataObjectId is null ? null : await ObjectStoreClient.StoreAsync(preview);
        if (serverDataObjectId is null || previewObjectId is null)
        {
            Logger.Error($"Could not store the new world of template '{templateId}' in object store");
            if (serverDataObjectId is not null)
            {
                await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            }

            return null;
        }

        try
        {
            await new EarthDB.ObjectQuery(true)
               .UpdateBuildplate(templateId, template with { ServerDataObjectId = serverDataObjectId, PreviewObjectId = previewObjectId })
               .ExecuteAsync(EarthDB, cancellationToken);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to update template {templateId}: {ex}");
            await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            await ObjectStoreClient.DeleteAsync(previewObjectId);
            return null;
        }

        await ObjectStoreClient.DeleteAsync(template.ServerDataObjectId);
        await ObjectStoreClient.DeleteAsync(template.PreviewObjectId);

        Logger.Information($"Template {templateId} has the new world; player copies replaced: {replaced}, kept because they were built on: {kept}");
        return new TemplateWorldRefresh(true, replaced, kept);
    }

    private async Task<bool> ReplaceUntouchedCopyAsync(string playerId, string buildplateId, byte[] oldTemplateData, byte[] newServerData, byte[] preview, CancellationToken cancellationToken)
    {
        Buildplates.Buildplate? copy;
        try
        {
            copy = (await new EarthDB.Query(false)
                .Get("buildplates", playerId, typeof(Buildplates))
                .ExecuteAsync(EarthDB, cancellationToken))
                .Get<Buildplates>("buildplates")
                .GetBuildplate(buildplateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to get buildplate {buildplateId} of player {playerId}: {ex}");
            return false;
        }

        if (copy is null)
        {
            return false;
        }

        byte[]? copyData = await ObjectStoreClient.GetAsync(copy.ServerDataObjectId);
        if (copyData is null || !WorldBlocks.OnlySettled(oldTemplateData, copyData))
        {
            return false;
        }

        string? serverDataObjectId = await ObjectStoreClient.StoreAsync(newServerData);
        string? previewObjectId = serverDataObjectId is null ? null : await ObjectStoreClient.StoreAsync(preview);
        if (serverDataObjectId is null || previewObjectId is null)
        {
            if (serverDataObjectId is not null)
            {
                await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            }

            return false;
        }

        bool updated = false;
        try
        {
            await new EarthDB.Query(true)
                .Get("buildplates", playerId, typeof(Buildplates))
                .Then(results =>
                {
                    Buildplates buildplates = results.Get<Buildplates>("buildplates");
                    var current = buildplates.GetBuildplate(buildplateId);
                    if (current is null || current.ServerDataObjectId != copy.ServerDataObjectId)
                    {
                        return null;
                    }

                    buildplates.RemoveBuildplate(buildplateId);
                    buildplates.AddBuildplate(buildplateId, current with
                    {
                        ServerDataObjectId = serverDataObjectId,
                        PreviewObjectId = previewObjectId,
                        LastModified = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    });
                    updated = true;

                    return new EarthDB.Query(true)
                        .Update("buildplates", playerId, buildplates);
                })
                .ExecuteAsync(EarthDB, cancellationToken);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to replace buildplate {buildplateId} of player {playerId}: {ex}");
            updated = false;
        }

        if (!updated)
        {
            await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            await ObjectStoreClient.DeleteAsync(previewObjectId);
            return false;
        }

        await ObjectStoreClient.DeleteAsync(copy.ServerDataObjectId);
        if (!string.IsNullOrEmpty(copy.PreviewObjectId))
        {
            await ObjectStoreClient.DeleteAsync(copy.PreviewObjectId);
        }

        Logger.Information($"Replaced untouched buildplate {buildplateId} of player {playerId} with the new world");
        return true;
    }

    private static async Task<List<(string PlayerId, string BuildplateId)>?> FindPlayerCopiesAsync(EarthDB earthDB, string templateId, ILogger logger, CancellationToken cancellationToken)
    {
        var instances = new List<(string PlayerId, string BuildplateId)>();

        try
        {
            using var connection = earthDB.OpenConnection(false);
            using var command = connection.CreateCommand();

            command.CommandText = """
                SELECT objects.id, json_each.key 
                FROM objects, json_each(objects.value, '$.buildplates')
                WHERE objects.type = 'buildplates' 
                AND json_extract(json_each.value, '$.templateId') = $templateId
                """;

            var param = command.CreateParameter();
            param.ParameterName = "$templateId";
            param.Value = templateId;
            command.Parameters.Add(param);

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                instances.Add((reader.GetString(0), reader.GetString(1)));
            }
        }
        catch (Exception ex)
        {
            logger.Error($"Error scanning players for template {templateId}: {ex}");
            return null;
        }

        return instances;
    }

    /// <summary>
    /// Removes a template buildplate (and optionally every player instance of it) from
    /// the earth database ONLY — no object store client, no event bus, no running
    /// component involved, so this works with everything offline. Returns what the
    /// caller still has to clean up (the store object ids and the removed player
    /// instances), or null when the database refused the removal (the template then
    /// still exists and the delete is reported as failed). A template that does not
    /// exist is a successful no-op with nothing to clean.
    /// </summary>
    public static async Task<TemplateRemoval?> RemoveTemplateFromDatabaseAsync(EarthDB earthDB, string templateId, bool removeFromPlayers, ILogger logger, CancellationToken cancellationToken = default)
    {
        logger.Information($"Starting removal of template {templateId}");

        TemplateBuildplate? template;
        try
        {
            var results = await new EarthDB.ObjectQuery(false)
               .GetBuildplate(templateId)
               .ExecuteAsync(earthDB, cancellationToken);

            template = results.GetBuildplate(templateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            logger.Error($"Failed to fetch template {templateId}: {ex}");
            return null;
        }

        if (template is null)
        {
            logger.Warning($"Template {templateId} does not exist. Skipping.");
            return new TemplateRemoval([], []);
        }

        List<string> objectIds = [];
        List<(string PlayerId, string BuildplateId)> removedInstances = [];

        if (removeFromPlayers)
        {
            var instances = await FindPlayerCopiesAsync(earthDB, templateId, logger, cancellationToken);
            if (instances is null)
            {
                return null;
            }

            logger.Information($"Found {instances.Count} player buildplates to remove.");

            foreach (var (playerId, buildplateId) in instances)
            {
                IReadOnlyList<string>? instanceObjectIds = await RemoveBuildplateFromPlayerFromDatabaseAsync(earthDB, buildplateId, playerId, logger, cancellationToken);
                if (instanceObjectIds is not null)
                {
                    removedInstances.Add((playerId, buildplateId));
                    objectIds.AddRange(instanceObjectIds);
                }
            }
        }

        try
        {
            await new EarthDB.ObjectQuery(true)
                .UpdateBuildplate(templateId, null)
                .ExecuteAsync(earthDB, cancellationToken);
        }
        catch (EarthDB.DatabaseException ex)
        {
            logger.Error($"Failed to remove template {templateId} from DB: {ex}");
            return null;
        }

        if (!string.IsNullOrEmpty(template.ServerDataObjectId))
        {
            objectIds.Add(template.ServerDataObjectId);
        }

        if (!string.IsNullOrEmpty(template.PreviewObjectId))
        {
            objectIds.Add(template.PreviewObjectId);
        }

        logger.Information($"Removed template {templateId} from the database ({objectIds.Count} store objects and {removedInstances.Count} player instances to clean up).");

        return new TemplateRemoval(objectIds, removedInstances);
    }


    public async Task<string?> AddBuidplateToPlayer(string templateId, string playerId, CancellationToken cancellationToken = default)
    {
        TemplateBuildplate? template;
        try
        {
            var results = await new EarthDB.ObjectQuery(false)
               .GetBuildplate(templateId)
               .ExecuteAsync(EarthDB, cancellationToken);

            template = results.GetBuildplate(templateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to get template buildplate '{templateId}': {ex}");
            return null;
        }

        if (template is null)
        {
            Logger.Error($"Template buildplate {templateId} not found");
            return null;
        }

        byte[]? serverData = await ObjectStoreClient.GetAsync(template.ServerDataObjectId);

        if (serverData is null)
        {
            Logger.Error($"Could not get server data for template buildplate '{templateId}'");
            return null;
        }

        byte[]? preview = await ObjectStoreClient.GetAsync(template.PreviewObjectId);

        if (preview is null || preview.Length == 0)
        {
            Logger.Warning($"Could not get preview for template buildplate {templateId}");
            preview = await GeneratePreview(new WorldData(serverData, template.Size, template.Offset, template.Night));
        }

        string buidplateId = U.RandomUuid().ToString();

        if (!await StoreBuildplate(templateId, playerId, buidplateId, template, serverData, preview, cancellationToken))
        {
            return null;
        }

        return buidplateId;
    }

    public async Task<bool> RegeneratePlayerBuildplatePreviewAsync(string playerId, string buildplateId, CancellationToken cancellationToken = default)
    {
        Buildplates playerBuildplates;

        try
        {
            playerBuildplates = (await new EarthDB.Query(true)
                .Get("buildplates", playerId, typeof(Buildplates))
                .ExecuteAsync(EarthDB, cancellationToken))
                .Get<Buildplates>("buildplates");

        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to remove buildplate '{buildplateId}' from database for player '{playerId}': {ex}");
            return false;
        }

        var buildplate = playerBuildplates.GetBuildplate(buildplateId);

        if (buildplate is null)
        {
            Logger.Warning($"Player buildplate {buildplateId} does not exist");
            return false;
        }

        if (string.IsNullOrEmpty(buildplate.ServerDataObjectId))
        {
            Logger.Error($"Player buildplate '{buildplateId}' has no associated world data");
            return false;
        }

        var serverData = await ObjectStoreClient.GetAsync(buildplate.ServerDataObjectId);

        if (serverData is null)
        {
            Logger.Error($"Could not get world data for player buildplate '{buildplateId}'");
            return false;
        }

        WorldData? worldData;
        using (var ms = new MemoryStream(serverData))
        {
            worldData = await WorldData.LoadFromZipAsync(ms, Logger, cancellationToken);
        }

        if (worldData is null)
        {
            return false;
        }

        worldData = worldData with { Size = buildplate.Size, Offset = buildplate.Offset, Night = buildplate.Night, };

        byte[] preview = await GeneratePreview(worldData);

        if (preview.Length == 0)
        {
            // Preview generation failed (preview generator not answering on the
            // event bus). Fail the regeneration instead of overwriting whatever
            // preview the buildplate still has with an empty object.
            Logger.Error($"Could not generate preview for player buildplate '{buildplateId}' — keeping the existing preview");
            return false;
        }

        string? newPreviewObjectId = await ObjectStoreClient.StoreAsync(preview);
        if (newPreviewObjectId is null)
        {
            Logger.Error($"Could not store player buildplate's preview object in object store '{buildplateId}'");
            return false;
        }

        var oldPreviewObjectId = buildplate.PreviewObjectId;

        buildplate = buildplate with { PreviewObjectId = newPreviewObjectId, };

        playerBuildplates.AddBuildplate(buildplateId, buildplate);

        try
        {
            await new EarthDB.Query(true)
                .Update("buildplates", playerId, playerBuildplates)
                .ExecuteAsync(EarthDB, cancellationToken);

            if (!string.IsNullOrEmpty(oldPreviewObjectId))
            {
                await ObjectStoreClient.DeleteAsync(oldPreviewObjectId);
                Logger.Debug($"Deleted old preview for player buildplate '{buildplateId}'");
            }

            return true;
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to update player buildplates in database: {ex}");
            await ObjectStoreClient.DeleteAsync(newPreviewObjectId);
            return false;
        }
    }

    /// <summary>
    /// Removes one buildplate instance from a player's inventory in the earth database
    /// ONLY — the object store is not touched, so this works with every component
    /// offline. Returns the removed instance's object store object ids (the caller
    /// cleans them up), an empty list when the instance does not exist (nothing was
    /// removed), or null when the database refused the removal.
    /// </summary>
    public static async Task<IReadOnlyList<string>?> RemoveBuildplateFromPlayerFromDatabaseAsync(EarthDB earthDB, string buildplateId, string playerId, ILogger logger, CancellationToken cancellationToken = default)
    {
        logger.Information($"Removing buildplate {buildplateId} from player {playerId}");

        string? serverDataObjectId = null;
        string? previewObjectId = null;

        try
        {
            await new EarthDB.Query(true)
                .Get("buildplates", playerId, typeof(Buildplates))
                .Then(results =>
                {
                    Buildplates buildplates = results.Get<Buildplates>("buildplates");

                    var buildplate = buildplates.GetBuildplate(buildplateId);
                    if (buildplate == null)
                    {
                        logger.Warning($"Buildplate {buildplateId} not found for player {playerId}. Nothing to remove.");
                        return null;
                    }

                    serverDataObjectId = buildplate.ServerDataObjectId;
                    previewObjectId = buildplate.PreviewObjectId;

                    buildplates.RemoveBuildplate(buildplateId);

                    return new EarthDB.Query(true)
                        .Update("buildplates", playerId, buildplates);
                })
                .ExecuteAsync(earthDB, cancellationToken);
        }
        catch (EarthDB.DatabaseException ex)
        {
            logger.Error($"Failed to remove buildplate '{buildplateId}' from database for player '{playerId}': {ex}");
            return null;
        }
        catch (Exception ex)
        {
            logger.Error($"An unexpected error occurred while removing buildplate '{buildplateId}': {ex}");
            return null;
        }

        List<string> objectIds = [];

        if (!string.IsNullOrEmpty(serverDataObjectId))
        {
            objectIds.Add(serverDataObjectId);
        }

        if (!string.IsNullOrEmpty(previewObjectId))
        {
            objectIds.Add(previewObjectId);
        }

        return objectIds;
    }

    public async ValueTask DisposeAsync()
    {
        EarthDB.Dispose();
        if (EventBusClient is not null)
        {
            await EventBusClient.DisposeAsync();
        }

        await ObjectStoreClient.DisposeAsync();
    }

    private async Task<byte[]> GeneratePreview(WorldData worldData)
    {
        string? preview;
        if (EventBusClient is not null)
        {
            Logger.Information("Generating preview");
            RequestSender requestSender = await EventBusClient.AddRequestSenderAsync();
            preview = await requestSender.RequestAsync("buildplates", "preview", JsonSerializer.Serialize(new PreviewRequest(Convert.ToBase64String(worldData.ServerData), worldData.Night)));
            await requestSender.CloseAsync();

            if (preview is null)
            {
                Logger.Warning("Could not get preview for buildplate (preview generator did not respond to event bus request)");
            }
        }
        else
        {
            Logger.Information("Preview was not generated because event bus is not connected");
            preview = null;
        }

        return preview is not null ? Encoding.ASCII.GetBytes(preview) : [];
    }

    private async Task<bool> StoreTemplate(string templateId, string name, byte[] preview, WorldData worldData, int size, int? shopPrice, string? communityCode, CancellationToken cancellationToken)
    {
        TemplateBuildplate? template;
        try
        {
            var results = await new EarthDB.ObjectQuery(false)
               .GetBuildplate(templateId)
               .ExecuteAsync(EarthDB, cancellationToken);

            template = results.GetBuildplate(templateId);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to get template buildplate: {ex}");
            return false;
        }

        if (template is not null)
        {
            Logger.Error("Template buidplate already exists");
            return false;
            /*_logger.Information("Template buildplate found, updating");

            _logger.Information("Storing template world");
            string? serverDataObjectId = (string?)await objectStoreClient.Store(worldData.ServerData).Task;
            if (serverDataObjectId is null)
            {
                _logger.Error("Could not store template data object in object store");
                return false;
            }

            _logger.Information("Storing template preview");
            string? previewObjectId = (string?)await objectStoreClient.Store(preview).Task;
            if (previewObjectId is null)
            {
                _logger.Error("Could not store template preview object in object store");
                return false;
            }

            _logger.Information("Updating template object ids");
            string oldDataObjectId = template.ServerDataObjectId;
            string oldPreviewObjectId = template.PreviewObjectId;

            template = template with
            {
                ServerDataObjectId = serverDataObjectId,
                PreviewObjectId = previewObjectId
            };

            try
            {
                var results = await new EarthDB.ObjectQuery(true)
                   .UpdateBuildplate(templateId, template)
                   .ExecuteAsync(earthDB, cancellationToken);
            }
            catch (EarthDB.DatabaseException ex)
            {
                _logger.Error($"Failed to update template buildplate: {ex}");
                return false;
            }

            _logger.Information("Deleting old template objects");
            await objectStoreClient.Delete(oldDataObjectId).Task;
            await objectStoreClient.Delete(oldPreviewObjectId).Task;*/
        }
        else
        {

            Logger.Information("Template buildplate not found");

            Logger.Information("Storing template world");
            string? serverDataObjectId = await ObjectStoreClient.StoreAsync(worldData.ServerData);
            if (serverDataObjectId is null)
            {
                Logger.Error("Could not store template data object in object store");
                return false;
            }

            Logger.Information("Storing template preview");
            string? previewObjectId = await ObjectStoreClient.StoreAsync(preview);
            if (previewObjectId is null)
            {
                Logger.Error("Could not store template preview object in object store");
                return false;
            }

            template = new TemplateBuildplate(
                name,
                size,
                worldData.Offset,
                ScaleFor(size),
                worldData.Night,
                serverDataObjectId,
                previewObjectId,
                shopPrice,
                LastModified: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Description: worldData.Metadata?.Description,
                Tags: worldData.Metadata?.Tags,
                Type: worldData.Metadata?.Type,
                Author: worldData.Metadata?.Author,
                RecommendedItems: worldData.Metadata?.RecommendedItems,
                CommunityCode: communityCode);

            try
            {
                var results = await new EarthDB.ObjectQuery(true)
                   .UpdateBuildplate(templateId, template)
                   .ExecuteAsync(EarthDB, cancellationToken);
            }
            catch (EarthDB.DatabaseException ex)
            {
                Logger.Error($"Failed to store template buidplate in database: {ex}");
                await ObjectStoreClient.DeleteAsync(serverDataObjectId);
                await ObjectStoreClient.DeleteAsync(previewObjectId);
                return false;
            }
        }

        return true;
    }

    private async Task<bool> StoreBuildplate(string templateId, string playerId, string buildplateId, TemplateBuildplate template, byte[] serverData, byte[] preview, CancellationToken cancellationToken)
    {
        Logger.Information("Storing world");
        string? serverDataObjectId = await ObjectStoreClient.StoreAsync(serverData);
        if (serverDataObjectId is null)
        {
            Logger.Error("Could not store data object in object store");
            return false;
        }

        Logger.Information("Storing preview");
        string? previewObjectId = await ObjectStoreClient.StoreAsync(preview);
        if (previewObjectId is null)
        {
            Logger.Error("Could not store preview object in object store");
            await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            return false;
        }

        try
        {
            EarthDB.Results results = await new EarthDB.Query(true)
                .Get("buildplates", playerId, typeof(Buildplates))
                .Then(results1 =>
                {
                    Buildplates buildplates = results1.Get<Buildplates>("buildplates");

                    long lastModified = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                    var buildplate = new Buildplates.Buildplate(templateId, template.Name, template.Size, template.Offset, template.Scale, template.Night, lastModified, serverDataObjectId, previewObjectId);

                    buildplates.AddBuildplate(buildplateId, buildplate);

                    return new EarthDB.Query(true)
                        .Update("buildplates", playerId, buildplates);
                })
                .ExecuteAsync(EarthDB, cancellationToken);

            return true;
        }
        catch (EarthDB.DatabaseException ex)
        {
            Logger.Error($"Failed to store buildplate in database: {ex}");
            await ObjectStoreClient.DeleteAsync(serverDataObjectId);
            await ObjectStoreClient.DeleteAsync(previewObjectId);
            return false;
        }
    }
}