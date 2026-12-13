using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Serilog;
using Apace.Common.Utils;
using Apace.LauncherUI.Programs;
using Apace.LauncherUI.Services;
using Apace.LauncherUI.Utils;
using Apace.EventBus.Client;

namespace Apace.LauncherUI;

public sealed class ServerComponent
{
    public string Name { get; }
    public string ExeName { get; }
    public Func<Settings, Serilog.ILogger, Process?> StartAction { get; }
    public int StartupDelayMs { get; }
    public Func<Settings, bool> IsEnabled { get; }

    public ServerStatus Status { get; set; } = ServerStatus.Offline;

    /// <summary>
    /// Set by the <see cref="ServerManager"/> when it launched the component
    /// itself during this panel session. While set, an unexpected death of the
    /// process is followed by an automatic restart (with backoff). Cleared on a
    /// deliberate stop (Stop/KillAll), so a user initiated shutdown is never
    /// undone; a component that was already running when the panel started is
    /// never restarted either.
    /// </summary>
    public bool AutoRestart { get; internal set; }

    public Process? LastProcess { get; private set; }

    public string DescribeLastExit()
    {
        var process = LastProcess;
        if (process is null)
        {
            return "exit code unknown";
        }

        try
        {
            if (!process.HasExited)
            {
                return "exit code unknown";
            }

            int code = process.ExitCode;
            return code > 128 && !OperatingSystem.IsWindows()
                ? $"exit code {code}, signal {code - 128}"
                : $"exit code {code}";
        }
        catch (InvalidOperationException)
        {
            return "exit code unknown";
        }
    }

    public ServerComponent(string name, string exeName, Func<Settings, Serilog.ILogger, Process?> startAction, int startupDelayMs = 0, Func<Settings, bool>? isEnabled = null)
    {
        Name = name;
        ExeName = exeName;
        StartAction = (settings, logger) =>
        {
            var process = startAction(settings, logger);
            LastProcess = process;
            return process;
        };
        StartupDelayMs = startupDelayMs;
        IsEnabled = isEnabled ?? (_ => true);
    }
}

public sealed class ServerManager : IDisposable
{
    public event Action? OnStatusChanged;

    private ServerStatus _status = ServerStatus.Offline;
    public ServerStatus Status
    {
        get => _status;
        private set
        {
            if (_status != value)
            {
                _status = value;
                OnStatusChanged?.Invoke();
            }
        }
    }

    public bool AnyOnline { get; private set; }

    private int _startLockCount;
    public bool StartLocked => Volatile.Read(ref _startLockCount) > 0;

    private int _patchLockCount;

    /// <summary>True while a client patch job is running - the Earth server must not be (re)started then.</summary>
    public bool PatchLocked => Volatile.Read(ref _patchLockCount) > 0;

    public bool CanStart => !StartLocked && !PatchLocked && Status is not (ServerStatus.Starting or ServerStatus.Online);
    public bool CanRestart => Status is not (ServerStatus.Stopping or ServerStatus.Offline);
    public bool CanStop => Status is not (ServerStatus.Stopping or ServerStatus.Offline);

    /// <summary>
    /// True while ANY component is starting, online or stopping — the whole
    /// start flow is busy then. The panel's "Start All" button is disabled in
    /// that state (a start is only allowed from a fully Offline stack), and
    /// the property is recomputed on every component state change because the
    /// UI re-renders on <see cref="OnStatusChanged"/> and the page timers.
    /// </summary>
    public bool AnyComponentBusy => Components.Any(c => c.Status is ServerStatus.Starting or ServerStatus.Online or ServerStatus.Stopping);

    public IReadOnlyList<ServerComponent> Components { get; }

    private readonly Lock _statusLock = new Lock();

    private CancellationTokenSource? _operationTokenSource;

    // ---- Component crash supervision (Tile Renderer) ----
    // The Tile Renderer exits whenever its data source is unavailable (it used
    // to exit fatally on a maptiler outage at startup), which left tiles
    // unrendered until somebody pressed start again. When the manager itself
    // started the component, a death detected by RefreshComponentStatuses is
    // now followed by an automatic restart after a bounded backoff. A component
    // the user stopped on purpose (or one that was already running when the
    // panel started, i.e. never started by this session) is left alone.
    private static readonly int[] RestartBackoffMs = [5_000, 15_000, 30_000];
    private const int RestartBackoffCapMs = 60_000;
    // After running this long a (re)started component counts as stable again
    // and the backoff sequence starts over from the beginning.
    private const int RestartStableAfterMs = 3 * 60_000;

    private sealed class RestartState
    {
        public bool SeenOnline;         // the process was observed running since the last (re)start
        public long OnlineSince;        // Environment.TickCount64 of the first Online observation
        public int ConsecutiveFailures; // restart attempts in a row without reaching RestartStableAfterMs
        public int InFlight;            // Interlocked guard: one restart attempt at a time
    }

    private readonly Lock _restartLock = new Lock();
    private readonly Dictionary<string, RestartState> _restartStates = new();

    private readonly LogsLogService _logsLogService;

    // ---- Java server (persistent Fabric server) readiness ----
    // The Fabric server and its bridge are plain "java" child processes of the
    // Buildplate Launcher, so they are not tracked Components of their own and
    // their stdout is piped into the "Java Server" log component. That log is a
    // 500 entry ring buffer per component, so the marker lines are evicted again
    // during busy output - readiness is therefore latched here (singleton state,
    // it survives a page refresh and a busy log) instead of being re-derived
    // from the log on every refresh.
    // The latch is fed by the OnLogReceived subscription taken in the
    // constructor, so it advances even when no page is open (a page timer is
    // not guaranteed to be running while the server boots).
    private const string JavaServerComponent = "Java Server";
    private const string JavaServerReadyMarker = "For help, type";
    private const string JavaServerCaptureMarker = "Capturing Java process output";

    // Only a fresh *Fabric* capture restarts the boot: the bridge process is
    // started right after the Fabric one and can restart on its own later, so
    // its capture line must not un-ready an already booted server.
    private const string JavaServerFabricCaptureMarker = "[Fabric] " + JavaServerCaptureMarker;

    // PersistentProcessManager.PERSISTENT_FABRIC_PORT (LauncherUI does not
    // reference Apace.Buildplate, so the value is duplicated here).
    private const int JavaServerPort = 25565;
    private const int JavaServerProbeIntervalMs = 1000;
    private const int JavaServerProbeTimeoutMs = 250;

    private readonly Lock _javaServerLock = new Lock();
    private bool _javaServerRunning;
    private int _javaServerReady;
    private long _javaLogLastSeenTicks;
    private long _javaProbedAt;

    /// <summary>Whether a "java" process (Fabric server or bridge) is running at all.</summary>
    public bool JavaServerRunning => _javaServerRunning;

    /// <summary>
    /// Whether the persistent Fabric server finished booting: it either printed
    /// its "Done ... For help" banner or its server port accepted a connection.
    /// Updated live by the <see cref="LogsLogService.OnLogReceived"/>
    /// subscription and by <see cref="RefreshJavaServerStatusAsync"/>.
    /// </summary>
    public bool JavaServerReady => Volatile.Read(ref _javaServerReady) != 0;

    public ServerManager(LogsLogService logsLogService)
    {
        _logsLogService = logsLogService;

        Components =
        [
            new("Event Bus", EventBusServer.ExeName, EventBusServer.Run),
            new("Object Store", ObjectStoreServer.ExeName, ObjectStoreServer.Run, 1000),
            new("Buildplate Launcher", BuildplateLauncher.ExeName, BuildplateLauncher.Run, 1500),
            new("API Server", ApiServer.ExeName, ApiServer.Run),
            new("Tappables Generator", TappablesGenerator.ExeName, TappablesGenerator.Run),
            new("Tile Renderer", TileRenderer.ExeName, TileRenderer.Run, 0, s => s.EnableTileRenderingLabel ?? true)
        ];

        // Feed the readiness latch from the log stream itself, independent of
        // any page: the ServerStatus page only refreshes while it is open, so
        // without this subscription the "For help, type" banner could be
        // evicted from the 500 entry ring buffer before anybody ever looked at
        // it and the startup wait would run into its full timeout.
        _logsLogService.OnLogReceived += ScanJavaServerLogs;

        // Pick up whatever is already in the buffer (this singleton can be
        // created long after the server started printing into it).
        ScanJavaServerLogs();

        RefreshComponentStatuses();
    }

    /// <summary>
    /// Refreshes every component's status. <paramref name="superviseComponents"/>
    /// (default) also runs the crash supervision, which (re)starts components this
    /// panel session itself had started — pages that must never start anything
    /// (the buildplate import) pass false so their status refresh stays a pure
    /// detection: an import must never trigger a restart of a dead panel-started
    /// component, the ApiServer included.
    /// </summary>
    public void RefreshComponentStatuses(bool detectRunning = true, bool preserveCurrentStatus = false, bool superviseComponents = true)
    {
        var settings = Settings.Instance;
        bool anyOnline = false;

        foreach (var comp in Components)
        {
            if (detectRunning)
            {
                bool isRunning = ProcessUtils.GetProgramProcesses(comp.ExeName).Any();

                comp.Status = comp.Status switch
                {
                    ServerStatus.Starting => isRunning ? ServerStatus.Online : ServerStatus.Starting,
                    ServerStatus.Stopping => isRunning ? ServerStatus.Stopping : ServerStatus.Offline,
                    _ => isRunning ? ServerStatus.Online : ServerStatus.Offline,
                };

                if (superviseComponents)
                {
                    SuperviseComponent(comp, settings);
                }
            }

            if (comp.Status is ServerStatus.Online && comp.IsEnabled(settings))
            {
                anyOnline = true;
            }
        }

        AnyOnline = anyOnline;

        // The Buildplate Launcher is the only event-bus "preview" request
        // handler: whenever it is online, apply (drain) any buildplate
        // templates that were imported while it was not running. The drain
        // never starts anything itself.
        Services.PendingPreviews.DrainIfNeeded(
            Components.FirstOrDefault(c => c.ExeName == BuildplateLauncher.ExeName)?.Status == ServerStatus.Online);

        // Object ids that could not be cleaned up while the object store was
        // offline (deleted buildplates) are deleted (protocol DEL) whenever
        // the store is online. The drain never starts anything itself.
        Services.PendingStoreCleanups.DrainIfNeeded(
            Components.FirstOrDefault(c => c.ExeName == ObjectStoreServer.ExeName)?.Status == ServerStatus.Online);
        var newStatus = ComputeGlobalStatus();
        if (preserveCurrentStatus && Status is ServerStatus.Starting && newStatus is ServerStatus.Offline)
        {
            return;
        }

        if (preserveCurrentStatus && Status is ServerStatus.Stopping && newStatus is ServerStatus.Offline)
        {
            return;
        }

        Status = newStatus;
    }

    /// <summary>
    /// Watches a component for an unexpected death and schedules an automatic
    /// restart for it. Called from <see cref="RefreshComponentStatuses"/>, which
    /// <see cref="ComponentSupervisor"/> runs every few seconds.
    /// </summary>
    private void SuperviseComponent(ServerComponent comp, Settings settings)
    {
        if (!comp.AutoRestart)
        {
            return;
        }

        RestartState state;
        lock (_restartLock)
        {
            if (!_restartStates.TryGetValue(comp.ExeName, out state!))
            {
                state = new RestartState();
                _restartStates[comp.ExeName] = state;
            }
        }

        long now = Environment.TickCount64;

        lock (_restartLock)
        {
            if (comp.Status is ServerStatus.Online)
            {
                if (!state.SeenOnline)
                {
                    state.SeenOnline = true;
                    state.OnlineSince = now;
                }
                else if (now - state.OnlineSince >= RestartStableAfterMs)
                {
                    state.ConsecutiveFailures = 0;
                }

                return;
            }

            // Only a component that actually ran and is gone now gets restarted
            // (a start action that never produced a process keeps failing
            // forever and must not be retried in a loop).
            bool shouldRestart = state.SeenOnline
                && Volatile.Read(ref state.InFlight) == 0
                && comp.Status is ServerStatus.Offline
                && comp.IsEnabled(settings);

            if (!shouldRestart)
            {
                return;
            }
        }

        StartComponentRestart(comp, state);
    }

    private void StartComponentRestart(ServerComponent comp, RestartState state)
    {
        if (Interlocked.Exchange(ref state.InFlight, 1) != 0)
        {
            return;
        }

        // Fire and forget: the backoff wait must not block the caller of
        // RefreshComponentStatuses (the UI timer / start flow).
        _ = RestartComponentAsync(comp, state);
    }

    private async Task RestartComponentAsync(ServerComponent comp, RestartState state)
    {
        var logger = Log.Logger;
        try
        {
            int failures;
            int delayMs;
            lock (_restartLock)
            {
                state.SeenOnline = false;
                state.OnlineSince = 0;
                state.ConsecutiveFailures++;
                failures = state.ConsecutiveFailures;
                delayMs = failures <= RestartBackoffMs.Length ? RestartBackoffMs[failures - 1] : RestartBackoffCapMs;
            }

            logger.Warning($"{comp.Name} exited unexpectedly ({comp.DescribeLastExit()}), restarting (attempt {failures})");

            await Task.Delay(delayMs);

            var settings = Settings.Instance;

            bool launch;
            lock (_statusLock)
            {
                // Abort when the component was stopped on purpose (Stop/KillAll
                // clear AutoRestart), when it is disabled now, when somebody
                // else brought it back up, while the panel is shutting down, or
                // while a start/patch lock forbids starting things. Buildplate
                // Launcher additionally waits for the Minecraft EULA: it spawns
                // the persistent Fabric java server, so it must never be
                // (re)started before the EULA is accepted.
                launch = comp.AutoRestart
                    && comp.IsEnabled(settings)
                    && Status is not (ServerStatus.Stopping or ServerStatus.Offline)
                    && !StartLocked
                    && !PatchLocked
                    && comp.Status is ServerStatus.Offline
                    && (comp.ExeName != BuildplateLauncher.ExeName || PersistentServerEula.IsAccepted);
            }

            if (!launch || ProcessUtils.GetProgramProcesses(comp.ExeName).Any())
            {
                if (!launch && comp.ExeName == BuildplateLauncher.ExeName && !PersistentServerEula.IsAccepted)
                {
                    logger.Error("Not restarting {Name}: Minecraft EULA is not accepted ({Path}). Accept the Minecraft EULA in the panel dialog first.",
                        BuildplateLauncher.DispName, PersistentServerEula.EulaFilePath);
                    PersistentServerEula.ShowDialog();
                }

                logger.Debug($"Skipping automatic restart of {comp.Name}");
                return;
            }

            // "Starting" keeps the other start paths (Start All, the per
            // component start button) from launching a duplicate process while
            // this restart is in flight.
            comp.Status = ServerStatus.Starting;
            OnStatusChanged?.Invoke();

            logger.Information($"Restarting {comp.Name}");
            comp.StartAction(settings, logger);

            if (await WaitForProcessStartAsync(comp.ExeName, CancellationToken.None))
            {
                // Remember that it ran even if it dies again before the next
                // status refresh - otherwise a fast crash loop would only ever
                // get a single restart.
                lock (_restartLock)
                {
                    state.SeenOnline = true;
                    state.OnlineSince = Environment.TickCount64;
                }

                comp.Status = ServerStatus.Online;
                AnyOnline = true;
                logger.Information($"{comp.Name} was restarted");
            }
            else
            {
                comp.Status = ServerStatus.Offline;
                logger.Error($"{comp.Name} failed to start after crash, look into logs/{comp.Name}/logxxx for more info");
            }
        }
        catch (Exception ex)
        {
            comp.Status = ServerStatus.Offline;
            logger.Error(ex, $"Automatic restart of {comp.Name} failed");
        }
        finally
        {
            Volatile.Write(ref state.InFlight, 0);
            OnStatusChanged?.Invoke();
        }
    }

    public IDisposable? AcquireStartLock()
    {
        lock (_statusLock)
        {
            if (Status is ServerStatus.Offline)
            {
                return null;
            }

            return new StartLockHandle(this);
        }
    }

    // ── Import-scoped temporary component starts ──
    //
    // The buildplate import is the ONE panel flow that may start a component
    // on its own behalf: whatever the import itself needs (the object store)
    // is started when it is not already running and stopped again once the
    // import is finished — success or error — restoring the state from before
    // the import. A component that was already running is never touched by it,
    // and the preview-only components (the event bus, the Buildplate Launcher
    // which boots the persistent Fabric java server with it) are never started
    // by the import: a preview-less import waits in the pending-preview queue
    // instead. Every other page stays passive (pure detection, no start, no
    // supervised restart — ff6ff9c).
    //
    // The panel session tracks which components IT started with the
    // AutoRestart flag: only a component this session launched (Start All, a
    // per-component Start button, the enabled autostart, a crash restart) is
    // respawned by the crash supervisor when it dies. An import start sets
    // AutoRestart to false on purpose: the component is temporary, so a crash
    // during or after the import is NOT followed by a respawn — otherwise the
    // supervisor would silently resurrect a component the import was about to
    // stop again, or one the user never started.

    /// <summary>
    /// Whether the object store's process is running right now — pure
    /// process-list detection (no status change, no supervision, no start):
    /// the pre-import snapshot of the store the import lifecycle builds on.
    /// </summary>
    public bool IsObjectStoreRunning()
        => ProcessUtils.GetProgramProcesses(ObjectStoreServer.ExeName).Any();

    /// <summary>
    /// Starts the object store for one buildplate import. Returns
    /// <list type="bullet">
    /// <item><c>true</c> — the store was NOT running before the import; the
    /// import started it and must stop it again afterwards
    /// (<see cref="StopObjectStoreAfterImportAsync"/> restores the
    /// pre-import state),</item>
    /// <item><c>false</c> — the store was already running before the import;
    /// the import uses it and leaves it running,</item>
    /// <item><c>null</c> — the start was refused (a start lock or client patch
    /// job is active) or failed; nothing was left behind, the import cannot
    /// run.</item>
    /// </list>
    /// The import's start is temporary: <see cref="ServerComponent.AutoRestart"/>
    /// stays false, so the crash supervisor never respawns it. The start waits
    /// until the store actually accepts connections (the process existing is
    /// not enough — the import connects the moment this returns).
    /// </summary>
    public async Task<bool?> StartObjectStoreForImportAsync()
    {
        var comp = Components.Single(c => c.ExeName == ObjectStoreServer.ExeName);

        var logger = Log.Logger;

        // Pre-import snapshot — pure process-list detection: a store that is
        // already running belongs to the state BEFORE the import, so the
        // import uses it and leaves it exactly as it is.
        if (ProcessUtils.GetProgramProcesses(comp.ExeName).Any())
        {
            comp.Status = ServerStatus.Online;
            return false;
        }

        lock (_statusLock)
        {
            if (StartLocked || PatchLocked)
            {
                logger.Warning("The Object Store cannot be started for the import: a start lock or a client patch job is active.");
                return null;
            }

            if (Status is ServerStatus.Stopping)
            {
                logger.Warning("The Object Store cannot be started for the import: the stack is stopping.");
                return null;
            }
        }

        comp.Status = ServerStatus.Starting;
        OnStatusChanged?.Invoke();

        try
        {
            logger.Information("Temporarily starting the Object Store for the buildplate import — it is stopped again when the import finishes");
            var settings = Settings.Instance;
            comp.StartAction(settings, logger);

            bool processUp = await WaitForProcessStartAsync(comp.ExeName, CancellationToken.None);
            if (!processUp || !await WaitForObjectStorePortAsync(settings, logger))
            {
                throw new IOException(processUp
                    ? "The Object Store process did not open its port within the timeout."
                    : "The Object Store process did not come up within the timeout.");
            }

            lock (_statusLock)
            {
                comp.Status = ServerStatus.Online;
            }

            // We launched it ourselves, but it is the IMPORT's temporary
            // start: a crash is not ours to fix — no supervised respawn.
            comp.AutoRestart = false;
            ClearRestartState(comp);

            RefreshComponentStatuses(superviseComponents: false);
            OnStatusChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Could not temporarily start the Object Store for the import — stopping whatever was started and restoring the state from before the import");
            await StopObjectStoreAfterImportAsync();
            return null;
        }
    }

    /// <summary>
    /// Stops the object store again after an import that started it — restores
    /// the state from before the import (the store was offline then). Safe to
    /// call when the store already died during the import: an import start has
    /// <see cref="ServerComponent.AutoRestart"/> false, so nothing was
    /// respawned — the method only normalizes the status back. AutoRestart is
    /// re-asserted false (never left true for an import start) so a later
    /// supervised refresh can never resurrect the store either.
    /// </summary>
    public async Task StopObjectStoreAfterImportAsync()
    {
        var comp = Components.Single(c => c.ExeName == ObjectStoreServer.ExeName);

        var logger = Log.Logger;

        // Defense in depth: what the import stops on purpose must never be
        // respawned by the crash supervisor, and an import start must never
        // leave AutoRestart behind.
        comp.AutoRestart = false;
        ClearRestartState(comp);

        if (!ProcessUtils.GetProgramProcesses(comp.ExeName).Any())
        {
            // Already gone (crashed during the import — no respawn happened):
            // just normalize the status back to the pre-import state.
            comp.Status = ServerStatus.Offline;
            RefreshComponentStatuses(superviseComponents: false);
            OnStatusChanged?.Invoke();
            return;
        }

        comp.Status = ServerStatus.Stopping;
        OnStatusChanged?.Invoke();

        logger.Information("Stopping the Object Store again — restoring the state from before the import");
        await StopProgram(comp.ExeName, logger, CancellationToken.None);

        comp.Status = ServerStatus.Offline;
        RefreshComponentStatuses(superviseComponents: false);
        OnStatusChanged?.Invoke();
    }

    private void ClearRestartState(ServerComponent comp)
    {
        lock (_restartLock)
        {
            _restartStates.Remove(comp.ExeName);
        }
    }

    /// <summary>
    /// Waits until the object store accepts connections on its configured port.
    /// The import connects the moment its component scope opens, so the start
    /// must wait for the port — the process merely existing is not enough
    /// ("connection refused", the same race the old delete flow had).
    /// </summary>
    private static async Task<bool> WaitForObjectStorePortAsync(Settings settings, Serilog.ILogger logger)
    {
        int port = settings.ObjectStorePort ?? Settings.Default.ObjectStorePort ?? 5396;
        var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        try
        {
            while (!timeoutSource.Token.IsCancellationRequested)
            {
                if (await ProbePortAsync(port, timeoutSource.Token))
                {
                    return true;
                }

                await Task.Delay(250, timeoutSource.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // timed out
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "Error while waiting for the Object Store port");
        }
        finally
        {
            timeoutSource.Dispose();
        }

        return false;
    }

    private static async Task<bool> ProbePortAsync(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var probe = new TcpClient();
            await probe.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            return probe.Connected;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Refused, timed out or filtered - not ready (yet).
            return false;
        }
    }

    /// <summary>
    /// Held for the whole duration of a client patch job (queued or running).
    /// While held, starting the Earth server or any of its components is refused:
    /// MCEPatcher.Core swaps the process working directory and global tool state,
    /// which breaks the server components (DB access etc.).
    /// </summary>
    public IDisposable AcquirePatchLock() => new PatchLockHandle(this);

    private ServerStatus ComputeGlobalStatus()
    {
        if (Components.Any(c => c.Status is ServerStatus.Stopping))
        {
            return ServerStatus.Stopping;
        }

        if (Components.Any(c => c.Status is ServerStatus.Starting))
        {
            return ServerStatus.Starting;
        }

        var enabledComponents = Components.Where(c => c.IsEnabled(Settings.Instance)).ToList();
        var onlineCount = enabledComponents.Count(c => c.Status is ServerStatus.Online);
        var offlineCount = enabledComponents.Count(c => c.Status is ServerStatus.Offline);

        if (enabledComponents.Count == 0)
        {
            return ServerStatus.Offline;
        }

        if (onlineCount > 0 && offlineCount > 0)
        {
            return ServerStatus.PartiallyOnline;
        }

        return onlineCount > 0 ? ServerStatus.Online : ServerStatus.Offline;
    }

    private static async Task<bool> WaitForProcessStartAsync(string exeName, CancellationToken cancellationToken)
    {
        const int intervalMs = 200;
        const int maxAttempts = 50;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ProcessUtils.GetProgramProcesses(exeName).Any())
            {
                return true;
            }

            await Task.Delay(intervalMs, cancellationToken);
        }

        return false;
    }

    /// <summary>
    /// Per-component start for the panel's ▶ buttons: applies the same
    /// resource pack gate as a full start (the server must not come up before
    /// the pack has fully downloaded — cheap no-op once the pack is in place)
    /// and then delegates to <see cref="EnsureComponentsOnline"/>. This and the
    /// Start All button (plus the enabled autostart) are the ONLY paths that
    /// may launch components — pages are passive (pure detection), they never
    /// start anything on their own.
    /// Two-phase start: when the pack had to be fetched, the start stops
    /// after the download — the next start click proceeds.
    /// </summary>
    public async Task<bool> StartComponents(string exeName)
    {
        bool packWasMissing = !FileChecker.ResourcePackValid;

        try
        {
            await FileChecker.EnsureResourcePackReadyAsync();
        }
        catch (OperationCanceledException)
        {
            Log.Logger.Warning("Component start cancelled while waiting for the resource pack.");
            return false;
        }
        catch (Exception ex)
        {
            Log.Logger.Error(ex, "Resource pack is not ready — aborting component start");
            return false;
        }

        if (packWasMissing)
        {
            // Two-phase start: the pack was just fetched (or waited for) — do not boot
            // the server automatically. EULA and the rest run on the NEXT start click.
            Log.Logger.Information("Resource pack downloaded — press Start again to boot the server.");
            return false;
        }

        return await EnsureComponentsOnline(exeName);
    }

    /// <summary>
    /// Restarts ONE component — for settings a component reads at boot (the
    /// Api server's tutorial flag, for instance), so a save in Server Options
    /// takes effect immediately instead of waiting for the operator to bounce
    /// the component. Only a component that is currently Online is restarted;
    /// anything else is left alone. The deliberate stop is invisible to the
    /// crash supervisor (AutoRestart stays off through the stop, and the
    /// StartComponents call re-arms it).
    /// </summary>
    public async Task RestartComponent(string exeName)
    {
        var comp = Components.FirstOrDefault(c => c.ExeName == exeName);
        if (comp is null || comp.Status is not ServerStatus.Online)
        {
            return;
        }

        comp.AutoRestart = false;
        ClearRestartState(comp);
        comp.Status = ServerStatus.Stopping;
        OnStatusChanged?.Invoke();

        await StopProgram(comp.ExeName, Log.Logger, CancellationToken.None);

        comp.Status = ServerStatus.Offline;
        OnStatusChanged?.Invoke();

        await StartComponents(exeName);
    }

    public async Task<bool> EnsureComponentsOnline(params string[] exeNames)
    {
        if (exeNames is null || exeNames.Length == 0)
        {
            return true;
        }

        // Minecraft EULA gate: Buildplate Launcher spawns the persistent Fabric
        // java server, so any start that pulls it in (full start, per component
        // start button, page-level "wake the shared server" flows) waits for
        // the EULA to be accepted first — the whole stack, not just the java
        // process itself. Cheap no-op once accepted: a file read. The shared
        // EULA dialog (EulaGateModal) is shown so the user can accept now.
        if (exeNames.Contains(BuildplateLauncher.ExeName, StringComparer.OrdinalIgnoreCase)
            && !PersistentServerEula.IsAccepted)
        {
            Log.Logger.Error("Minecraft EULA is not accepted ({Path}) — {Name} will not be launched, so the Minecraft java server cannot start. Accept the Minecraft EULA in the panel dialog first.",
                PersistentServerEula.EulaFilePath, BuildplateLauncher.DispName);
            PersistentServerEula.ShowDialog();
            return false;
        }

        List<ServerComponent> targets;
        var reservedToStart = new HashSet<ServerComponent>();

        lock (_statusLock)
        {
            if (StartLocked || PatchLocked)
            {
                Log.Logger.Warning("EnsureComponentsOnline blocked because the server start is locked (start lock or patch in progress).");
                return false;
            }

            // Identify which of our managed components match the requested EXEs
            targets = [.. Components.Where(c => exeNames.Contains(c.ExeName, StringComparer.OrdinalIgnoreCase))];

            if (targets.Count == 0)
            {
                return true;
            }

            if (Status is ServerStatus.Stopping)
            {
                return false;
            }

            foreach (var comp in targets)
            {
                if (comp.Status is ServerStatus.Offline)
                {
                    comp.Status = ServerStatus.Starting;
                    reservedToStart.Add(comp);
                }
            }

            if (targets.All(t => t.Status is ServerStatus.Online))
            {
                return true;
            }

            if (Status is ServerStatus.Offline or ServerStatus.PartiallyOnline)
            {
                Status = ServerStatus.Starting;
            }
        }

        var logger = Log.Logger;
        var settings = Settings.Instance;

        // Derived Mojang assets (e.g. the "Minecraft Default Skins" pack built
        // from the volume's default skin textures) — best-effort, never blocks.
        await Services.MojangAssetPostProcessor.RunAllSafe(
            Services.MojangAssetPaths.MojangAssetsDir, logger);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)); // Safety timeout

        // Live persona marketplace: kick the scheduled catalog sync (every
        // configured interval when the volume index is missing or stale; runs
        // in the background, the ApiServer hot-reloads the index when it lands).
        Services.LivePersonaCatalogSync.EnsureScheduledSyncStarted(settings, logger);

        try
        {
            foreach (var comp in targets)
            {
                if (comp.Status is ServerStatus.Online)
                {
                    continue;
                }

                bool shouldStart = reservedToStart.Contains(comp);
                if (shouldStart)
                {
                    logger.Debug($"Selective component start: Starting {comp.Name}");
                }
                else
                {
                    logger.Debug($"Selective component start: Waiting for {comp.Name} to become online");
                }

                var process = shouldStart ? comp.StartAction(settings, logger) : null;
                if (comp.StartupDelayMs > 0)
                {
                    await Task.Delay(comp.StartupDelayMs, cts.Token);
                }

                if (await WaitForProcessStartAsync(comp.ExeName, cts.Token))
                {
                    comp.Status = ServerStatus.Online;
                    if (shouldStart)
                    {
                        // We launched it ourselves, so a later crash is ours to fix.
                        comp.AutoRestart = true;
                    }
                }
                else
                {
                    comp.Status = ServerStatus.Offline;
                    if (process is not null && process.HasExited)
                    {
                        logger.Error($"{comp.Name} process exited immediately during selective startup.");
                    }
                    else
                    {
                        logger.Error($"{comp.Name} failed to start during selective component startup.");
                    }
                }

                OnStatusChanged?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            logger.Warning("Selective component startup cancelled.");
            return false;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Error during selective component startup");
            return false;
        }
        finally
        {
            RefreshComponentStatuses();
        }

        return targets.All(t => t.Status is ServerStatus.Online);
    }

    public async Task Start(CancellationToken cancellationToken = default)
    {
        lock (_statusLock)
        {
            if (!CanStart)
            {
                return;
            }

            cancellationToken = InitOperation(cancellationToken);
            Status = ServerStatus.Starting;
        }

        try
        {
            await StartInternal(Log.Logger, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await Stop(default);
        }
    }

    public async Task Stop(CancellationToken cancellationToken = default)
    {
        lock (_statusLock)
        {
            if ((Status is ServerStatus.Offline && !AnyOnline) || Status is ServerStatus.Stopping)
            {
                return;
            }

            cancellationToken = InitOperation(cancellationToken);
            Status = ServerStatus.Stopping;

            // A deliberate stop must never be undone by the crash supervisor,
            // so drop the restart flags before anything is killed.
            foreach (var comp in Components)
            {
                comp.AutoRestart = false;
            }
        }

        // The Minecraft Fabric/"MC Java" server is a child of Buildplate
        // Launcher. Ask it first to stop the server gracefully ("stop" on the
        // server console, so the worlds are saved) before the loop below tears
        // everything down. It waits up to 25 s; a little extra margin is added
        // so we never hang here and always fall through to the force kill.
        await TryStopFabricServerGracefully(Log.Logger, cancellationToken);

        foreach (var comp in Components)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (comp.Status is ServerStatus.Offline)
            {
                continue;
            }

            comp.Status = ServerStatus.Stopping;
            OnStatusChanged?.Invoke();

            await StopProgram(comp.ExeName, Log.Logger, cancellationToken);

            comp.Status = ServerStatus.Offline;
            OnStatusChanged?.Invoke();
        }

        // The Minecraft Fabric/"MC Java" server itself is a plain "java"
        // process spawned as a child of Buildplate Launcher — it is not one
        // of the tracked Components above, so stopping Buildplate Launcher
        // alone does not guarantee it dies too (it can be left running as
        // an orphaned process). Explicitly stop it here so the panel's Stop
        // button always actually stops the Java server as well.
        cancellationToken.ThrowIfCancellationRequested();
        await StopProgram("java", Log.Logger, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        AnyOnline = false;
        Status = ServerStatus.Offline;
    }

    public async Task Restart(CancellationToken cancellationToken = default)
    {
        lock (_statusLock)
        {
            if (Status is ServerStatus.Stopping or ServerStatus.Offline)
            {
                return;
            }
        }

        await Stop(cancellationToken);

        lock (_statusLock)
        {
            if (StartLocked)
            {
                Log.Logger.Warning("Restart aborted because server start is locked after stop.");
                return;
            }
        }

        await Start(cancellationToken);
    }

    public async Task KillAll(CancellationToken cancellationToken = default)
    {
        lock (_statusLock)
        {
            cancellationToken = InitOperation(cancellationToken);
            Status = ServerStatus.Stopping;

            // Same as in Stop(): killing everything on purpose must not be undone.
            foreach (var comp in Components)
            {
                comp.AutoRestart = false;
            }
        }

        foreach (var comp in Components)
        {
            cancellationToken.ThrowIfCancellationRequested();

            comp.Status = ServerStatus.Stopping;
            OnStatusChanged?.Invoke();

            await StopProgram(comp.ExeName, Log.Logger, cancellationToken);

            comp.Status = ServerStatus.Offline;
            OnStatusChanged?.Invoke();
        }

        // Same reasoning as in Stop(): "java" (the actual Minecraft server)
        // isn't a tracked Component and must be force-stopped explicitly,
        // otherwise KillAll can leave it running orphaned.
        cancellationToken.ThrowIfCancellationRequested();
        await StopProgram("java", Log.Logger, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        AnyOnline = false;
        Status = ServerStatus.Offline;
    }

    public void Dispose()
    {
        _logsLogService.OnLogReceived -= ScanJavaServerLogs;
        _operationTokenSource?.Dispose();
    }

    private async Task StartInternal(Serilog.ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = Settings.Instance;

        lock (_statusLock)
        {
            if (StartLocked)
            {
                logger.Warning("Start prevented because server start is locked.");
                Status = ServerStatus.Offline;
                return;
            }
        }

        // Minecraft EULA gate: the persistent Fabric server (a child of Buildplate
        // Launcher) must never boot before the Minecraft EULA is accepted, so the
        // whole stack start waits here. The panel UI shows the shared EULA dialog
        // (EulaGateModal); nothing is spawned until the EULA file contains
        // "eula=true" — normally written by the dialog before a start is allowed
        // to reach this point. Defense in depth for the APACE_AUTOSTART boot and
        // any direct Start() calls.
        if (!PersistentServerEula.IsAccepted)
        {
            logger.Error("Minecraft EULA is not accepted ({Path}) — server start aborted. Accept the Minecraft EULA in the panel dialog to start the server.", PersistentServerEula.EulaFilePath);
            PersistentServerEula.ShowDialog();
            Status = ServerStatus.Offline;
            return;
        }

        bool packWasMissing = !FileChecker.ResourcePackValid;

        // Resource pack gate — kept outside FileChecker.CheckAsync on purpose
        // so it also holds when Settings.SkipFileChecks is true: the server
        // must not boot (and the EULA prompt must not appear) before the pack
        // has fully downloaded. Cheap no-op once the pack is in place.
        try
        {
            await FileChecker.EnsureResourcePackReadyAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Resource pack is not ready — aborting server start");
            Status = ServerStatus.Offline;
            return;
        }

        if (packWasMissing)
        {
            // Two-phase start: the pack was just fetched (or waited for) — do not boot
            // the server automatically. EULA and the rest run on the NEXT start click.
            logger.Information("Resource pack downloaded — press Start again to boot the server.");
            Status = ServerStatus.Offline;
            return;
        }

        if (!await FileChecker.CheckAsync(settings, false, logger, cancellationToken))
        {
            logger.Error("File validation failed");
            Status = ServerStatus.Offline;
            return;
        }

        RefreshComponentStatuses(preserveCurrentStatus: true);

        // Java-last coordination: clear a stale start signal so a (re)starting
        // Buildplate Launcher never sees one left over from a previous flow.
        TryDeleteJavaStartSignal(logger);

        foreach (var comp in Components)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!comp.IsEnabled(settings))
            {
                comp.Status = ServerStatus.Offline;
                continue;
            }

            if (comp.Status is ServerStatus.Online)
            {
                logger.Debug($"{comp.Name} is already running.");
                continue;
            }

            // BuildplateLauncher: wait for shared server ready instead of starting duplicate
            if (comp.Name == "Buildplate Launcher" && comp.Status is ServerStatus.Starting)
            {
                logger.Debug($"{comp.Name} is starting (waiting for shared server)...");
                continue;
            }

            comp.Status = ServerStatus.Starting;
            OnStatusChanged?.Invoke();

            // Java-last coordination: in this whole-stack start flow (Start
            // All / Restart / autostart) the Buildplate Launcher is told to
            // defer spawning the persistent Fabric java server and its bridge
            // until the signal file below is written, so the java server
            // always boots LAST. Per-component starts, page-level wake flows
            // and crash restarts launch it without the flag (previous
            // behavior) — the java-last rule applies to the full stack start.
            var process = comp.ExeName == BuildplateLauncher.ExeName
                ? BuildplateLauncher.Run(settings, logger, waitForStartAllSignal: true)
                : comp.StartAction(settings, logger);
            if (comp.StartupDelayMs > 0)
            {
                await Task.Delay(comp.StartupDelayMs, cancellationToken);
            }

            if (await WaitForProcessStartAsync(comp.ExeName, cancellationToken))
            {
                comp.Status = ServerStatus.Online;
                AnyOnline = true;
                // We launched it ourselves, so a later crash is ours to fix.
                comp.AutoRestart = true;
            }
            else
            {
                comp.Status = ServerStatus.Offline;
                if (process is not null && process.HasExited)
                {
                    logger.Error($"{comp.Name} process exited immediately after launch.");
                }
                else
                {
                    logger.Error($"{comp.Name} failed to start.");
                }
            }

            OnStatusChanged?.Invoke();
        }

        // Every component is up (the process-level readiness check the manager
        // already uses waited between the sequential steps above) — signal the
        // deferred Buildplate Launcher to start the java server, so it always
        // boots LAST: Event bus → Object store → Buildplate launcher → API
        // server → Tappables generator → Tile renderer → Java server.
        SignalJavaServerStart(logger);

        await WaitForJavaServerReadyAsync(logger, cancellationToken);
        logger.Information("Waiting for programs to stabilize");
        await Task.Delay(7500, cancellationToken);

        bool error = false;
        foreach (var comp in Components)
        {
            if (!comp.IsEnabled(settings))
            {
                continue;
            }

            if (!ProcessUtils.GetProgramProcesses(comp.ExeName).Any())
            {
                logger.Error($"It was detected that {comp.Name} crashed/exited, make sure all options are set correctly, look into logs/{comp.Name}/logxxx for more info");
                comp.Status = ServerStatus.Offline;
                error = true;
            }
            else
            {
                comp.Status = ServerStatus.Online;
            }
        }

        RefreshComponentStatuses();

        if (!error)
        {
            logger.Information("All required programs have (most likely) running successfully");
        }
    }

    /// <summary>
    /// Refreshes the Java server readiness state: whether a "java" process is
    /// running and whether the persistent Fabric server finished booting. The
    /// "Java Server" log entries are inspected incrementally (only what arrived
    /// since the previous call), so a busy log does not make this expensive.
    /// </summary>
    public async Task RefreshJavaServerStatusAsync()
    {
        bool running = ProcessUtils.GetProgramProcesses("java").Any();

        lock (_javaServerLock)
        {
            _javaServerRunning = running;

            // A dead java process means the next one is a new boot: drop the
            // readiness so the indicator goes back to Starting.
            if (!running)
            {
                Volatile.Write(ref _javaServerReady, 0);
            }
        }

        ScanJavaServerLogs();

        if (running && Volatile.Read(ref _javaServerReady) == 0 && ShouldProbeJavaServerPort())
        {
            // Fallback for a latch that was never armed (LauncherUI restarted
            // while the server was already up, so the banner line was never
            // seen): the Fabric server listens on its port once it is ready.
            if (await ProbeJavaServerPortAsync())
            {
                Volatile.Write(ref _javaServerReady, 1);
            }
        }
    }

    /// <summary>
    /// Applies the ready/reset markers of the "Java Server" log component to
    /// the readiness latch. Also the handler of
    /// <see cref="LogsLogService.OnLogReceived"/>, so it runs for every log
    /// line that arrives, not only when a page refresh asks for it.
    /// </summary>
    private void ScanJavaServerLogs()
    {
        // GetLogsFor returns a snapshot, so entries can keep arriving while the
        // ones since the previous scan are inspected. Entries older than the
        // cursor are skipped; entries sharing its timestamp are inspected again,
        // which is harmless because the newest marker decides the latch.
        lock (_javaServerLock)
        {
            long lastSeenTicks = _javaLogLastSeenTicks;
            bool ready = Volatile.Read(ref _javaServerReady) != 0;
            bool changed = false;

            foreach (LogEvent logEvent in _logsLogService.GetLogsFor(JavaServerComponent))
            {
                long ticks = logEvent.Timestamp.Ticks;
                if (ticks < lastSeenTicks)
                {
                    continue;
                }

                string? message = logEvent.RenderedMessage;
                if (message is null)
                {
                    continue;
                }

                if (message.Contains(JavaServerFabricCaptureMarker))
                {
                    ready = false;
                    changed = true;
                }
                else if (message.Contains(JavaServerReadyMarker))
                {
                    ready = true;
                    changed = true;
                }

                _javaLogLastSeenTicks = ticks;
            }

            // Only written when a marker was seen, so a concurrent probe result
            // is never overwritten.
            if (changed)
            {
                Volatile.Write(ref _javaServerReady, ready ? 1 : 0);
            }
        }
    }

    private bool ShouldProbeJavaServerPort()
    {
        lock (_javaServerLock)
        {
            long now = Environment.TickCount64;
            if (now - _javaProbedAt < JavaServerProbeIntervalMs)
            {
                return false;
            }

            _javaProbedAt = now;
            return true;
        }
    }

    private static async Task<bool> ProbeJavaServerPortAsync()
    {
        using var timeoutSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(JavaServerProbeTimeoutMs));
        try
        {
            using var probe = new TcpClient();
            await probe.ConnectAsync(IPAddress.Loopback, JavaServerPort, timeoutSource.Token);
            return probe.Connected;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Refused, timed out or filtered - the server is not ready (yet).
            return false;
        }
    }

    private async Task WaitForJavaServerReadyAsync(Serilog.ILogger logger, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var lastProgressLog = TimeSpan.Zero;
        bool sawJavaProcess = false;

        while (true)
        {
            // The latch is normally kept up to date by the OnLogReceived
            // subscription, but this refresh also re-arms it through the port
            // probe for a server that was already up before this panel session
            // started (its banner line is then not in the log buffer anymore).
            await RefreshJavaServerStatusAsync();

            if (JavaServerReady)
            {
                return;
            }

            if (!sawJavaProcess && ProcessUtils.GetProgramProcesses("java").Any())
            {
                sawJavaProcess = true;
            }

            // If the java process never even spawned within the first 60 s,
            // there is nothing to wait for.
            if (!sawJavaProcess && stopwatch.Elapsed >= TimeSpan.FromSeconds(60))
            {
                logger.Warning("Java server process did not start, not waiting for it to become ready");
                return;
            }

            if (stopwatch.Elapsed >= TimeSpan.FromSeconds(300))
            {
                logger.Warning("Timed out waiting for Java server to become ready");
                return;
            }

            if (stopwatch.Elapsed - lastProgressLog >= TimeSpan.FromSeconds(15))
            {
                logger.Debug("Still waiting for Java server to finish starting");
                lastProgressLog = stopwatch.Elapsed;
            }

            await Task.Delay(1000, cancellationToken);
        }
    }

    // ── Java-last signal (Start-All java server ordering) ──
    //
    // In the whole-stack start flow the Buildplate Launcher is started with
    // --javaLastSignal (see BuildplateLauncher.Run) and holds its persistent
    // Fabric java server (and bridge) back until this file appears. The file
    // is written here once every component has been started and passed the
    // existing process-up readiness wait, so the boot order is strictly
    // Event bus → Object store → Buildplate launcher → API server → Tappables
    // generator → Tile renderer → Java server (last). The launcher deletes the
    // file when it consumes it, and the flow deletes a stale one up front.

    private static void TryDeleteJavaStartSignal(Serilog.ILogger logger)
    {
        try
        {
            if (File.Exists(BuildplateLauncher.JavaStartSignalPath))
            {
                File.Delete(BuildplateLauncher.JavaStartSignalPath);
                logger.Debug("Deleted the stale java-last start signal {Path}", BuildplateLauncher.JavaStartSignalPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: the launcher's fallback timeout (5 min) covers a
            // signal that can never arrive because the file could not be
            // cleared or written.
            logger.Warning(exception, "Could not delete the stale java-last start signal {Path}", BuildplateLauncher.JavaStartSignalPath);
        }
    }

    private static void SignalJavaServerStart(Serilog.ILogger logger)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BuildplateLauncher.JavaStartSignalPath)!);
            File.WriteAllText(BuildplateLauncher.JavaStartSignalPath, DateTime.UtcNow.ToString("O"));
            logger.Information("All components are up — signaling the Buildplate Launcher to start the java server last ({Path})", BuildplateLauncher.JavaStartSignalPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Fail-open: the launcher stops waiting after its fallback timeout
            // and boots the java server anyway (the stack start itself is not
            // blocked by the ordering signal).
            logger.Warning(exception, "Could not write the java-last start signal {Path} — the Buildplate Launcher will start the java server after its fallback timeout", BuildplateLauncher.JavaStartSignalPath);
        }
    }

    /// <summary>
    /// Asks Buildplate Launcher (over the event bus) to stop the Minecraft
    /// Fabric server gracefully. Best effort: on any failure or timeout we just
    /// log and return, so the caller always continues with the normal stop flow
    /// (which force kills the java processes) and Stop() never hangs.
    /// </summary>
    private static async Task TryStopFabricServerGracefully(Serilog.ILogger logger, CancellationToken cancellationToken)
    {
        // 25 s graceful stop on the launcher side + margin for bus round trips.
        // RequestAsync has no timeout parameter (its own internal cap is 90 s),
        // so the hard cap is enforced here with Task.WhenAny.
        var timeout = TimeSpan.FromSeconds(35);

        EventBusClient? eventBus = null;
        try
        {
            eventBus = await EventBusClient.ConnectAsync($"localhost:{Settings.Instance.EventBusPort}");
            var requestSender = await eventBus.AddRequestSenderAsync();
            Task<string?> requestTask = requestSender.RequestAsync("buildplates", "stopFabricServer", "{}");
            string? response = await Task.WhenAny(requestTask, Task.Delay(timeout, cancellationToken)) == requestTask
                ? await requestTask
                : null;
            if (response is null)
            {
                logger.Warning("Graceful Fabric server stop request failed or timed out, falling back to force kill");
                return;
            }

            logger.Information("Fabric server was stopped gracefully");
        }
        catch (OperationCanceledException)
        {
            logger.Warning("Graceful Fabric server stop request cancelled, falling back to force kill");
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "Graceful Fabric server stop request failed, falling back to force kill");
        }
        finally
        {
            // DisposeAsync on the client (not on the request sender) is
            // intentional: disposing the sender first would FlushAsync() the
            // still pending response and block forever.
            if (eventBus is not null)
            {
                await eventBus.DisposeAsync();
            }
        }
    }

    private static async Task StopProgram(string name, Serilog.ILogger logger, CancellationToken cancellationToken)
    {
        logger.Information($"Stopping {name}");

        int stoppedCount = 0;
        foreach (var process in ProcessUtils.GetProgramProcesses(name))
        {
            await process.StopGracefullyOrKillAndWaitAsync(3000, cancellationToken);
            stoppedCount++;
        }

        logger.Information(stoppedCount switch
        {
            0 => $"No {name} processes found",
            1 => $"Stopped 1 {name} process",
            _ => $"Stopped {stoppedCount} {name} processes",
        });
    }

    private CancellationToken InitOperation(CancellationToken cancellationToken)
    {
        _operationTokenSource?.Cancel();
        _operationTokenSource = null;

        _operationTokenSource = new CancellationTokenSource();
        var combinedSource = CancellationTokenSource.CreateLinkedTokenSource(_operationTokenSource.Token, cancellationToken);
        return combinedSource.Token;
    }

    private sealed class StartLockHandle : IDisposable
    {
        private readonly ServerManager _manager;
        private int _disposed;

        public StartLockHandle(ServerManager manager)
        {
            _manager = manager;
            if (Interlocked.Increment(ref _manager._startLockCount) == 1)
            {
                _manager.OnStatusChanged?.Invoke();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            var remaining = Interlocked.Decrement(ref _manager._startLockCount);
            if (remaining <= 0)
            {
                Interlocked.Exchange(ref _manager._startLockCount, 0);
                _manager.OnStatusChanged?.Invoke();
            }
        }
    }

    private sealed class PatchLockHandle : IDisposable
    {
        private readonly ServerManager _manager;
        private int _disposed;

        public PatchLockHandle(ServerManager manager)
        {
            _manager = manager;
            if (Interlocked.Increment(ref _manager._patchLockCount) == 1)
            {
                _manager.OnStatusChanged?.Invoke();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            var remaining = Interlocked.Decrement(ref _manager._patchLockCount);
            if (remaining <= 0)
            {
                Interlocked.Exchange(ref _manager._patchLockCount, 0);
                _manager.OnStatusChanged?.Invoke();
            }
        }
    }
}

public enum ServerStatus
{
    Online = 0,
    Starting,
    Stopping,
    PartiallyOnline,
    Offline,
}
