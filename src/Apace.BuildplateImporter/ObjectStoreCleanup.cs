using Serilog;
using Apace.ObjectStore.Client;

namespace Apace.BuildplateImporter;

// Cleans object store objects up WITHOUT ever starting anything: the store
// objects are deleted through the protocol (DEL) when the store is already
// reachable — via a caller-supplied connection attempt, never a process start
// — or straight from the volume when it is not: the object store persists one
// file per object in the "{dataDir}/{id[..2]}/{id}" layout
// (Apace.ObjectStore.Server.DataStore), which is safe to touch directly while
// the store process is down (the store has no cache, it reads the files on
// demand). Ids that cannot be confirmed gone — no local file (a store running
// with a different data directory), an I/O error, a refused protocol delete —
// are parked in a <see cref="PendingStoreCleanupQueue"/> and deleted through
// the protocol the next time the store is online. A deleted buildplate is
// therefore never left undeletable, and nothing is ever started on a delete's
// behalf.
public static class ObjectStoreCleanup
{
    /// <summary>
    /// Deletes the given object ids from the object store. <paramref name="connectObjectStore"/>
    /// attempts to connect to the already running store and returns null when it is not
    /// reachable (never starts it); the returned client is disposed here. Ids that could not
    /// be confirmed gone are enqueued in <paramref name="cleanupQueue"/>.
    /// </summary>
    public static async Task CleanupAsync(
        IEnumerable<string> objectIds,
        string objectStoreDataDir,
        Func<Task<ObjectStoreClient?>> connectObjectStore,
        PendingStoreCleanupQueue cleanupQueue,
        ILogger logger)
    {
        List<string> ids = [.. objectIds.Where(id => !string.IsNullOrEmpty(id)).Distinct()];

        if (ids.Count == 0)
        {
            return;
        }

        List<string> remaining = ids;

        ObjectStoreClient? client = null;
        try
        {
            client = await connectObjectStore();
        }
        catch (Exception ex)
        {
            logger.Debug(ex, "Object store is not reachable — cleaning the object files from the volume ({Dir})", objectStoreDataDir);
        }

        if (client is not null)
        {
            remaining = await DeleteViaProtocolAsync(client, ids, logger);
        }

        // Store offline (or a refused protocol delete): delete the object
        // files straight from the volume instead.
        if (remaining.Count > 0)
        {
            remaining = DeleteLocalFiles(remaining, objectStoreDataDir, logger);
        }

        // Whatever could not be confirmed gone waits for the next drain
        // (protocol DEL, once the store is online again).
        if (remaining.Count > 0)
        {
            cleanupQueue.EnqueueAll(remaining);
            logger.Information(
                "{Count} object store object(s) could not be cleaned up yet — they are queued and deleted the next time the object store is online",
                remaining.Count);
        }
        else
        {
            logger.Information("Deleted {Count} object store object(s)", ids.Count);
        }

        if (client is not null)
        {
            await client.DisposeAsync();
        }
    }

    // DEL answers OK even for an object that does not exist (the server side
    // delete is a no-op then), so a succeeded delete removes the id for good.
    private static async Task<List<string>> DeleteViaProtocolAsync(ObjectStoreClient client, IReadOnlyList<string> ids, ILogger logger)
    {
        List<string> failed = [];

        foreach (string id in ids)
        {
            if (!await client.DeleteAsync(id))
            {
                failed.Add(id);
            }
        }

        if (failed.Count > 0)
        {
            logger.Warning("The object store refused to delete {Count} object(s) — trying the volume files instead", failed.Count);
        }

        return failed;
    }

    // The volume half of the cleanup: one file per object in the store's
    // data directory. Only a file that existed and was deleted counts as
    // confirmed gone — an id with no local file could still live in a store
    // running with a different data directory, so it goes to the queue.
    private static List<string> DeleteLocalFiles(IReadOnlyList<string> ids, string objectStoreDataDir, ILogger logger)
    {
        List<string> remaining = [];

        foreach (string id in ids)
        {
            // Not a store object id (shorter than the two hex chars the
            // sharded layout needs) — the online drain sorts it out.
            if (id.Length < 2)
            {
                remaining.Add(id);
                continue;
            }

            try
            {
                var file = new FileInfo(Path.Combine(objectStoreDataDir, id[..2], id));

                if (!file.Exists)
                {
                    remaining.Add(id);
                    continue;
                }

                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.Warning(ex, "Could not delete the object file {Id} from the object store volume {Dir}", id, objectStoreDataDir);
                remaining.Add(id);
            }
        }

        return remaining;
    }
}
