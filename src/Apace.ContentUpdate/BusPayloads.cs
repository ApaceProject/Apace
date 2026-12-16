// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

namespace Apace.ContentUpdate;

/// <summary>
/// The event-bus payloads the panel's Tappables triggers publish and the
/// tappables generator parses. They live here - shared by the two processes
/// - so the wire shapes can never drift: both sides serialize and parse
/// through <see cref="Apace.Common.Json"/> (camelCase), exactly like the
/// ApiServer's own nether announcement, which rides the same
/// <see cref="NetherEventWindow"/> shape field for field.
/// </summary>
public static class BusPayloads
{
    /// <summary>The queue (and type) the nether window announcement rides.</summary>
    public const string NetherEventQueue = "nether-event";

    /// <summary>The queue (and type) the panel's tappable spawn trigger rides.</summary>
    public const string TappableSpawnQueue = "tappable-spawn";
}

/// <summary>
/// The nether event window announcement: while it runs the tappables
/// generator opens the lava terrain gate and swaps the served map palette
/// for the nether look, reverting when the window ends. Published by the
/// ApiServer (a player used the nether crystal) and by the panel's
/// Tappables trigger.
/// </summary>
/// <param name="Start">The window's start (epoch ms).</param>
/// <param name="End">The window's end (epoch ms) - the field the generator arms.</param>
public sealed record NetherEventWindow(long Start, long End);

/// <summary>
/// The panel's "spawn a tappable next to the player" trigger: the
/// tappables generator looks the pool entry up by <paramref name="Icon"/>
/// and places it at the exact coordinates for the given minutes.
/// </summary>
/// <param name="Icon">The pool entry's icon, e.g. <c>genoa:cow_tappable_map</c>.</param>
/// <param name="Lat">The exact spawn latitude.</param>
/// <param name="Lon">The exact spawn longitude.</param>
/// <param name="Minutes">How long the spawned tappable stays.</param>
public sealed record TappableSpawnRequest(string Icon, double Lat, double Lon, int Minutes);
