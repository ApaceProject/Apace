using Serilog;

namespace Apace.BuildplateImporter;

/// <summary>
/// The component lifecycle of one buildplate import. The import starts
/// whatever it needs for its own duration — the object store — and stops it
/// again when the import is finished, success or error: acquiring the scope
/// with <c>await using</c> makes the restore run on every path (finally
/// semantics). A component that was already running before the import is
/// never started by it (and therefore never stopped by it either) — the
/// import uses it and leaves it exactly as it was.
/// Preview-only components (the event bus / Buildplate Launcher) are never
/// started by the import: when they are not running, the preview waits in
/// the pending-preview queue instead, like any other preview-less import.
/// </summary>
public sealed class ImportComponentScope : IAsyncDisposable
{
    private readonly Func<Task> _stopAsync;
    private int _disposed;

    private ImportComponentScope(bool startedByImport, Func<Task> stopAsync)
    {
        StartedByImport = startedByImport;
        _stopAsync = stopAsync;
    }

    /// <summary>
    /// True when the import itself started the component: disposing stops it again,
    /// restoring the state from before the import. False when the component was
    /// already running: disposing is a no-op, the import leaves it running.
    /// </summary>
    public bool StartedByImport { get; }

    /// <summary>
    /// Opens the import's component scope around the object store.
    /// <paramref name="startAsync"/> snapshots and (when needed) starts the
    /// store; it returns <c>true</c> when the import started it, <c>false</c>
    /// when it was already running before the import (left untouched by it),
    /// and <c>null</c> when the start was refused or failed (nothing must be
    /// left behind then). <paramref name="stopAsync"/> stops what
    /// <paramref name="startAsync"/> started (restores the pre-import state) —
    /// it is only ever invoked for a start the import performed.
    /// </summary>
    public static async Task<ImportComponentScope?> OpenAsync(Func<Task<bool?>> startAsync, Func<Task> stopAsync, ILogger logger)
    {
        bool? startedByImport = await startAsync();

        switch (startedByImport)
        {
            case null:
                return null;

            case false:
                logger.Debug("The Object Store is already running — the import uses it and leaves it running");
                return new ImportComponentScope(startedByImport: false, static () => Task.CompletedTask);

            default:
                logger.Information("The Object Store is temporarily running for this import — it is stopped again when the import finishes");
                return new ImportComponentScope(startedByImport: true, stopAsync);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!StartedByImport)
        {
            return;
        }

        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _stopAsync();
    }
}
