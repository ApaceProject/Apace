using Serilog;
using Apace.BuildplateImporter;
using Apace.LauncherUI.Utils;
using Apace.ObjectStore.Client;

namespace Apace.LauncherUI.Services;

// Panel-side bookkeeping for object store objects that could not be cleaned
// up while the object store was offline or unreachable (buildplate deletions
// delete their objects straight from the volume then, but an id that is not
// in the volume either can only be deleted through the protocol). The queue
// lives in a JSON file under the data directory so it survives panel
// restarts; it is drained whenever the object store is (or becomes) online.
// Deliberately invisible in the UI — the delete flow just reports success.
public static class PendingStoreCleanups
{
    // Throttle for the drain attempts triggered from the panel's frequent
    // component-status refreshes (one attempt per interval at most).
    private const long DrainRetryMs = 30_000;

    internal static readonly PendingStoreCleanupQueue Queue = new(Path.Combine(Program.DataDir, "pending-objectstore-deletions.json"));

    private static readonly object DrainLock = new();
    private static long _lastDrainAttempt;

    public static void EnqueueAll(IEnumerable<string> objectIds)
        => Queue.EnqueueAll(objectIds);

    // Called from ServerManager whenever component statuses were refreshed:
    // deletes every queued object id while the object store is online. Never
    // starts anything itself — if the store is not running the queue simply
    // waits.
    public static void DrainIfNeeded(bool objectStoreOnline)
    {
        if (!objectStoreOnline || Queue.IsEmpty)
        {
            return;
        }

        lock (DrainLock)
        {
            if (Environment.TickCount64 - Volatile.Read(ref _lastDrainAttempt) < DrainRetryMs)
            {
                return;
            }

            Volatile.Write(ref _lastDrainAttempt, Environment.TickCount64);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await DrainAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to delete pending object store objects");
            }
        });
    }

    private static async Task DrainAsync()
    {
        await using var client = await ObjectStoreClient.ConnectAsync(
            $"localhost:{Settings.Instance.ObjectStorePort ?? Settings.Default.ObjectStorePort}");

        foreach (string objectId in Queue.Snapshot())
        {
            // DEL answers OK even for an object that does not exist, so a
            // succeeded delete removes the id for good. A failure (store died
            // in between) keeps the id queued for the next drain.
            if (await client.DeleteAsync(objectId))
            {
                Queue.Remove(objectId);
            }
        }
    }
}
