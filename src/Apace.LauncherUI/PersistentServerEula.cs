using Serilog;

namespace Apace.LauncherUI;

/// <summary>
/// Central Minecraft EULA gate for the persistent Fabric server ("Java Server").
///
/// The java server must never be started before the Minecraft EULA is accepted.
/// The acceptance state lives in <c>eula.txt</c> inside the persistent server's
/// working directory (<see cref="Program.PersistentFabricDir"/> — the same file
/// the vanilla server reads on boot and the same file the launcher's
/// <c>PersistentProcessManager</c> checks before spawning java). The launcher
/// itself used to write "eula=true" there unconditionally; that silent
/// auto-accept was removed and replaced by this gate:
///
///  - Every panel start path (Start All, Restart, per component start, the
///    page-level "wake the shared server" flows and the APACE_AUTOSTART boot)
///    checks <see cref="IsAccepted"/> first and refuses to start when the EULA
///    is not accepted, asking the shared <c>EulaGateModal</c> dialog to show.
///  - Accepting writes "eula=true" into the file (directory is created when
///    missing), so the state persists across panel restarts and the check
///    becomes a cheap file read — the dialog is never shown again until the
///    file disappears. ONE acceptance must satisfy EVERY gate, so
///    <see cref="Accept"/> also syncs "eula=true" into the legacy
///    <see cref="TemplateEulaFilePath"/> (the old FileChecker gate) when that
///    file already exists — otherwise the old "Server eula not accepted"
///    prompt and its yellow banner would re-arm on every start.
///  - Declining (and closing the dialog) aborts the start: nothing is spawned.
///
/// The dialog is rendered app-wide (App.razor), so it also covers the Android
/// WebView panel and the APACE_AUTOSTART case, where no page with its own
/// dialog has been opened yet.
/// </summary>
internal static class PersistentServerEula
{
    private static readonly Lock Lock = new();

    // Result of the currently shown dialog: true = accepted, false = declined.
    // Null (or completed) when no dialog is open.
    private static TaskCompletionSource<bool>? _dialogTcs;

    /// <summary>
    /// The eula.txt file of the persistent Fabric server's working directory —
    /// the exact file the java server reads on boot and the one the launcher's
    /// <c>PersistentProcessManager</c> checks (it no longer auto-accepts).
    /// </summary>
    public static string EulaFilePath { get; } =
        Path.GetFullPath(Path.Combine(Program.PersistentFabricDir, "eula.txt"));

    /// <summary>
    /// The eula.txt of the legacy server template directory
    /// (<c>staticdata/server_template_dir</c>) — the file the old
    /// <c>FileChecker</c> first-run bootstrap flow waits on. ONE acceptance
    /// must satisfy EVERY gate, so <see cref="Accept"/> syncs "eula=true" into
    /// it whenever it already exists. On a pristine install it does not exist
    /// yet and is deliberately NOT created here: FileChecker's bootstrap run
    /// (which pre-downloads the server files into the template) has to create
    /// it first, and FileChecker itself then syncs the acceptance into it.
    /// </summary>
    public static string TemplateEulaFilePath { get; } =
        Path.GetFullPath(Path.Combine(Program.StaticDataDir, "server_template_dir", "eula.txt"));

    /// <summary>
    /// Cheap stat + read check (safe for polling): true only when eula.txt
    /// exists and contains "eula=true". Re-evaluated on every access, so a file
    /// removed later re-arms the gate. Any read failure counts as not accepted.
    /// </summary>
    public static bool IsAccepted
    {
        get
        {
            try
            {
                return File.Exists(EulaFilePath)
                    && File.ReadAllText(EulaFilePath).Contains("eula=true", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Logger.Warning(exception, "Could not read the persistent server EULA file {Path}", EulaFilePath);
                return false;
            }
        }
    }

    /// <summary>Whether the EULA dialog is currently open (drives the modal UI).</summary>
    public static bool DialogPending
    {
        get
        {
            lock (Lock)
            {
                return _dialogTcs is not null && !_dialogTcs.Task.IsCompleted;
            }
        }
    }

    /// <summary>Raised when the dialog is shown or closed — drives the modal UI.</summary>
    public static event Action? StateChanged;

    /// <summary>
    /// Raised exactly once when the currently shown dialog closes.
    /// true = accepted, false = declined / dismissed.
    /// </summary>
    public static event Action<bool>? DialogClosed;

    /// <summary>
    /// Opens the dialog (no-op when it is already open) so the panel user can
    /// accept or decline. Callers must not proceed with any start before
    /// <see cref="IsAccepted"/> turns true.
    /// </summary>
    public static void ShowDialog()
    {
        bool opened;
        lock (Lock)
        {
            opened = _dialogTcs is null || _dialogTcs.Task.IsCompleted;
            if (opened)
            {
                _dialogTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        if (opened)
        {
            Log.Logger.Information("Minecraft EULA is not accepted ({Path}) — showing the EULA dialog", EulaFilePath);
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// Persists the acceptance ("eula=true", directory created when missing),
    /// syncs it into the legacy FileChecker template gate (see
    /// <see cref="TemplateEulaFilePath"/>) and closes the dialog as accepted.
    /// </summary>
    public static void Accept()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(EulaFilePath)!);
            File.WriteAllText(EulaFilePath, "eula=true\n");
            Log.Logger.Information("Minecraft EULA accepted ({Path})", EulaFilePath);
        }
        catch (Exception exception)
        {
            // The gate stays closed on a failed write (IsAccepted re-reads the
            // file), so the next start attempt asks again instead of silently
            // continuing without a persisted acceptance.
            Log.Logger.Error(exception, "Could not write the Minecraft EULA acceptance to {Path}", EulaFilePath);
        }

        SyncTemplateEula();

        CompleteDialog(true);
    }

    /// <summary>
    /// Writes "eula=true" into the legacy template eula.txt when it already
    /// exists, so the old FileChecker gate never re-arms after the panel
    /// acceptance ("Server eula not accepted" + its yellow banner used to come
    /// back on every start because accepting the dialog only wrote the
    /// persistent file). Best effort: FileChecker's own gate re-syncs the file
    /// during its start flow when the write fails here.
    /// </summary>
    private static void SyncTemplateEula()
    {
        try
        {
            if (File.Exists(TemplateEulaFilePath))
            {
                File.WriteAllText(TemplateEulaFilePath, "eula=true\n");
                Log.Logger.Information("Minecraft EULA acceptance synced into the server template ({Path})", TemplateEulaFilePath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Logger.Warning(exception, "Could not sync the Minecraft EULA acceptance into {Path} — FileChecker will retry during the next start", TemplateEulaFilePath);
        }
    }

    /// <summary>Closes the dialog as declined — the caller aborts the start.</summary>
    public static void Decline() => CompleteDialog(false);

    private static void CompleteDialog(bool accepted)
    {
        TaskCompletionSource<bool>? tcs;
        lock (Lock)
        {
            tcs = _dialogTcs;
            _dialogTcs = null;
        }

        tcs?.TrySetResult(accepted);

        StateChanged?.Invoke();
        DialogClosed?.Invoke(accepted);
    }

    /// <summary>
    /// Blocks the caller until the EULA is accepted. Shows the dialog when it
    /// is not accepted yet. Returns false when the dialog was declined (the
    /// caller must abort the start), true once <see cref="IsAccepted"/> holds.
    /// </summary>
    public static async Task<bool> EnsureAcceptedAsync(CancellationToken cancellationToken = default)
    {
        while (!IsAccepted)
        {
            ShowDialog();

            TaskCompletionSource<bool> tcs;
            lock (Lock)
            {
                tcs = _dialogTcs ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            // Poll the file as well as the dialog result: acceptance can also
            // arrive by a manual edit of eula.txt (mirrors the panel prompt in
            // FileChecker) and a failed Accept() write re-opens the dialog.
            Task delay = Task.Delay(1000, cancellationToken);
            if (await Task.WhenAny(tcs.Task, delay) == tcs.Task && !tcs.Task.Result)
            {
                return false; // declined / dismissed
            }
        }

        return true;
    }
}
