// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Serilog;

namespace Apace.TappablesGenerator;

/// <summary>
/// The nether event window: while it runs (a player used the nether crystal
/// - the ApiServer announces the window on the event bus), the lava terrain
/// gate opens and the nether pool entries (the piglins, the hoglins, the
/// strider, the gold blocks, the nether chests) spawn on land. The window is
/// global - the nether surge is a shared spectacle - and expires by itself.
/// </summary>
public static class NetherEvent
{
    private static long _activeUntil;

    public static bool Active(long now)
        => now < Volatile.Read(ref _activeUntil);

    public static void OpenUntil(long until)
    {
        long previous = Interlocked.Exchange(ref _activeUntil, until);
        if (until > previous)
        {
            Log.Information("The nether event is open until {Until} - the nether pool spawns", until);
        }
    }
}
