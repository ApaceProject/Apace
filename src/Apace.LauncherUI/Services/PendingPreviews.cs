using Serilog;
using Apace.BuildplateImporter;
using Apace.LauncherUI.Utils;

namespace Apace.LauncherUI.Services;

// Panel-side bookkeeping for buildplate templates that were imported while
// the Buildplate Launcher (the only event-bus "preview" request handler) was
// not running: their world data has not been applied for preview generation
// yet. The queue lives in a JSON file under the data directory so it
// survives panel restarts; it is drained whenever the Buildplate Launcher is
// (or becomes) online. Deliberately invisible in the UI — the import flow
// just reports success.
public static class PendingPreviews
{
    // Throttle for the drain attempts triggered from the panel's frequent
    // component-status refreshes (one attempt per interval at most).
    private const long DrainRetryMs = 30_000;

    private static readonly PendingPreviewQueue Queue = new(Path.Combine(Program.DataDir, "pending-buildplate-previews.json"));
    private static readonly object DrainLock = new();
    private static long _lastDrainAttempt;

    public static bool Enqueue(string templateId)
        => Queue.Enqueue(templateId);

    // A deleted template no longer exists, so a queued preview generation for
    // it is moot — the delete drops it from the queue.
    public static bool Remove(string templateId)
        => Queue.Remove(templateId);

    // Called from ServerManager whenever component statuses were refreshed:
    // applies every pending template while the preview generator (the
    // Buildplate Launcher) is online. Never starts anything itself — if the
    // launcher is not running the queue simply waits.
    public static void DrainIfNeeded(bool previewGeneratorOnline)
    {
        if (!previewGeneratorOnline || Queue.IsEmpty)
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
                Log.Error(ex, "Failed to apply pending buildplate previews");
            }
        });
    }

    private static async Task DrainAsync()
    {
        await using var importer = await Importer.CreateFromSettings(Settings.Instance, Log.Logger);

        foreach (string templateId in Queue.Snapshot())
        {
            // RegenerateTemplatePreviewAsync fetches the stored world data,
            // sends the event-bus "preview" request (answered by the Buildplate
            // Launcher), stores the preview and updates the template row. A
            // null return keeps the id queued for the next drain.
            if (await importer.RegenerateTemplatePreviewAsync(templateId) is not null)
            {
                Queue.Remove(templateId);
            }
        }
    }
}
