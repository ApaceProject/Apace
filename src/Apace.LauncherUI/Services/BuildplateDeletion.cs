using Microsoft.EntityFrameworkCore;
using Serilog;
using Apace.BuildplateImporter;
using Apace.DB;
using Apace.LauncherUI.Data;
using Apace.ObjectStore.Client;

namespace Apace.LauncherUI.Services;

// Deletes buildplates — templates and player instances — with EVERY component
// offline, and never starts one on a delete's behalf: the earth database is a
// local SQLite file and the object store persists one file per object in the
// volume, so nothing about a delete needs a running server. Store objects are
// deleted through the protocol when the store happens to be online, straight
// from the volume when it is not, and anything that cannot be confirmed gone
// is queued (PendingStoreCleanups) and cleaned up the next time the store is
// online — a buildplate is never left undeletable.
//
// Related entries a delete must clean up as well: the pending-preview queue
// entry (the template no longer exists, its queued preview job is moot) and
// the panel-side preview cache rows (ApplicationDbContext.BuildplatePreviews).
public static class BuildplateDeletion
{
    // The object store's data directory: the panel always launches the store
    // with --dataDir={DataDir}/object_store (Programs.ObjectStoreServer.Run).
    private static string ObjectStoreDataDir => Path.Combine(Program.DataDir, "object_store");

    /// <summary>
    /// Deletes a template buildplate from the earth database (and optionally every
    /// player instance of it), from the pending-preview queue, from the panel-side
    /// preview cache and from the object store. Returns false only when the earth
    /// database refused the removal — the template then still exists. Never starts
    /// anything; works with every component offline.
    /// </summary>
    public static async Task<bool> DeleteTemplateAsync(string templateId, bool removeFromPlayers, IDbContextFactory<ApplicationDbContext> dbFactory, Serilog.ILogger logger)
    {
        TemplateRemoval? removal;
        using (var earthDB = EarthDB.Open(Settings.Instance.EarthDatabaseConnectionString ?? ""))
        {
            removal = await Importer.RemoveTemplateFromDatabaseAsync(earthDB, templateId, removeFromPlayers, logger);
        }

        if (removal is null)
        {
            // The database refused the removal — the template still exists.
            return false;
        }

        // The template no longer exists, so a queued preview generation for it is moot.
        PendingPreviews.Remove(templateId);

        // Panel-side preview cache: the template's card and every removed
        // player instance's card.
        await RemovePreviewCacheRowsAsync(dbFactory, [(null, templateId), .. removal.RemovedInstances], logger);

        // Store objects: the template's data and preview objects plus every
        // removed player instance's data and preview objects.
        await ObjectStoreCleanup.CleanupAsync(removal.ObjectIds, ObjectStoreDataDir, ConnectObjectStoreAsync, PendingStoreCleanups.Queue, logger);

        return true;
    }

    /// <summary>
    /// Deletes one buildplate instance from a player's inventory: earth database,
    /// panel-side preview cache and object store objects. Returns false only when
    /// the earth database refused the removal. Never starts anything; works with
    /// every component offline.
    /// </summary>
    public static async Task<bool> DeletePlayerBuildplateAsync(string playerId, string buildplateId, IDbContextFactory<ApplicationDbContext> dbFactory, Serilog.ILogger logger)
    {
        IReadOnlyList<string>? objectIds;
        using (var earthDB = EarthDB.Open(Settings.Instance.EarthDatabaseConnectionString ?? ""))
        {
            objectIds = await Importer.RemoveBuildplateFromPlayerFromDatabaseAsync(earthDB, buildplateId, playerId, logger);
        }

        if (objectIds is null)
        {
            // The database refused the removal — the instance still exists.
            return false;
        }

        await RemovePreviewCacheRowsAsync(dbFactory, [(playerId, buildplateId)], logger);

        await ObjectStoreCleanup.CleanupAsync(objectIds, ObjectStoreDataDir, ConnectObjectStoreAsync, PendingStoreCleanups.Queue, logger);

        return true;
    }

    // Best effort: a stale cache row only costs a useless regeneration, so a
    // failed cache cleanup must never fail the delete itself.
    private static async Task RemovePreviewCacheRowsAsync(IDbContextFactory<ApplicationDbContext> dbFactory, IReadOnlyList<(string? PlayerId, string BuildplateId)> keys, Serilog.ILogger logger)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();

            foreach (var (playerId, buildplateId) in keys)
            {
                // Template cache rows have PlayerId == null; player instance
                // rows are keyed by (PlayerId, BuildplateId).
                db.BuildplatePreviews.RemoveRange(
                    db.BuildplatePreviews.Where(preview => preview.BuildplateId == buildplateId && preview.PlayerId == playerId));
            }

            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "Could not remove buildplate preview cache rows ({Keys})",
                string.Join(", ", keys.Select(key => $"{key.PlayerId ?? "template"}:{key.BuildplateId}")));
        }
    }

    // Connects to an ALREADY RUNNING object store only — a page-triggered
    // delete must never start one (the old flow did: it called
    // EnsureComponentsOnline, which launched the store process and then raced
    // the delete against the port not listening yet). Null = offline; the
    // caller then deletes the object files straight from the volume.
    private static async Task<ObjectStoreClient?> ConnectObjectStoreAsync()
    {
        try
        {
            return await ObjectStoreClient.ConnectAsync(
                $"localhost:{Settings.Instance.ObjectStorePort ?? Settings.Default.ObjectStorePort}");
        }
        catch (Exception)
        {
            return null;
        }
    }
}
