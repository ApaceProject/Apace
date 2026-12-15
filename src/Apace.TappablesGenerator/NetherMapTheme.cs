// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Apace.ContentUpdate;
using Serilog;

namespace Apace.TappablesGenerator;

/// <summary>
/// The NE wave's GPS visuals, owned by the generator (the component that
/// already owns the nether event window): when the window opens, the
/// served pack's biome palette swaps to the nether theme - the greens go
/// crimson, the water goes lava, the mountains basalt - and every client
/// redownloads the pack (the manifest version moves); when the window
/// ends, the palette reverts to the steady theme the pack carried before
/// the event. The window (end + steady theme) persists in the staticdata
/// directory, so a generator restart mid-window re-arms the revert and a
/// restart after a missed revert restores the steady theme.
/// </summary>
public static class NetherMapTheme
{
    private static readonly object Lock = new();
    private static CancellationTokenSource? _revert;

    /// <summary>
    /// A nether window opened: swap the palette to nether, remember the
    /// steady theme, persist the window and arm the revert.
    /// </summary>
    public static void OpenWindow(long end, string staticDataDir)
    {
        string packPath = ServedPackPath(staticDataDir);
        lock (Lock)
        {
            _revert?.Cancel();
            _revert?.Dispose();
            _revert = new CancellationTokenSource();

            string steady = ServedPackSurgery.TryReadStampMap(packPath) ?? "plains";
            NetherWindowState.Write(staticDataDir, end, steady);

            try
            {
                ServedPackSurgery.ApplyMapTheme(packPath, "nether", message => Log.Information("{Message}", message));
                Log.Information("The GPS map palette is nether for the event window (steady theme: {Steady}) - clients pick it up on their next pack sync", steady);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not swap the GPS map palette to nether - the event runs without the map visuals");
            }

            long delay = Math.Max(0, end - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _ = RevertAsync(staticDataDir, steady, delay, _revert.Token);
        }
    }

    /// <summary>
    /// At generator startup: re-arm the revert for a window still running
    /// (the palette already carries nether); restore the steady theme when
    /// a window ended but the revert never happened (a crash, a restart).
    /// </summary>
    public static void RestoreAtStartup(string staticDataDir)
    {
        string packPath = ServedPackPath(staticDataDir);
        (long End, string Steady)? window = NetherWindowState.TryRead(staticDataDir);
        if (window is null)
        {
            return;
        }

        lock (Lock)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now < window.Value.End)
            {
                // the window is still running: the palette already carries
                // nether, just re-arm the revert
                _revert?.Cancel();
                _revert?.Dispose();
                _revert = new CancellationTokenSource();
                long delay = window.Value.End - now;
                _ = RevertAsync(staticDataDir, window.Value.Steady, delay, _revert.Token);
                Log.Information("A nether event window is still running (ends in {Seconds}s) - the map palette stays nether, the revert is re-armed", (int)(delay / 1000));
                return;
            }

            // the window ended without the revert landing (a crash, a
            // restart): restore the steady theme now
            try
            {
                string current = ServedPackSurgery.TryReadStampMap(packPath) ?? "plains";
                if (current == "nether")
                {
                    ServedPackSurgery.ApplyMapTheme(packPath, window.Value.Steady, message => Log.Information("{Message}", message));
                    Log.Information("A nether window ended while the generator was down - the GPS map palette is back to '{Steady}'", window.Value.Steady);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not restore the steady GPS map palette after a missed nether revert");
            }

            NetherWindowState.Clear(staticDataDir);
        }
    }

    private static async Task RevertAsync(string staticDataDir, string steady, long delayMs, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            ServedPackSurgery.ApplyMapTheme(ServedPackPath(staticDataDir), steady, message => Log.Information("{Message}", message));
            Log.Information("The nether event window ended - the GPS map palette is back to '{Steady}'", steady);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not revert the GPS map palette to '{Steady}' - it restores at the next generator start", steady);
        }

        NetherWindowState.Clear(staticDataDir);
    }

    private static string ServedPackPath(string staticDataDir)
        => Path.Combine(staticDataDir, "resourcepacks", "vanilla.zip");
}
