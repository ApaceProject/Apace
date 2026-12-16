// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Collections.Concurrent;
using Serilog;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

/// <summary>
/// The players' last known coordinates: the client polls the
/// tappables-around-me GET with its position continuously, and that poll
/// is the one reliable location source the server has. The write is
/// guarded - only a move past ~10 m or an idle minute persists anything -
/// so a stationary player's poll loop never hammers the profile row, and
/// an in-memory cache keeps the close-in-time-and-distance polls away from
/// the database entirely. The panel reads the fields to offer its
/// "spawn a tappable next to the player" trigger.
/// </summary>
internal static class LastPlayerLocation
{
    /// <summary>A move shorter than this (meters) does not count as a move.</summary>
    public const double MinMoveMeters = 10;

    /// <summary>A poll older than this since the stored location still persists (a stationary heartbeat).</summary>
    public const long MinIntervalMs = 60_000;

    private static readonly ConcurrentDictionary<string, (double Lat, double Lon, long At)> Last = [];

    /// <summary>
    /// Records the polled position as the player's last known location -
    /// the guarded write: an in-memory check first (a stationary poll never
    /// touches the database), then the stored profile decides (the first
    /// location is always worth it). Never throws - a failed write only
    /// logs, the tappables response must not fail with it.
    /// </summary>
    public static async Task RecordAsync(EarthDB earthDB, string playerId, double lat, double lon, long now, CancellationToken cancellationToken = default)
    {
        if (Last.TryGetValue(playerId, out (double Lat, double Lon, long At) seen)
            && !ShouldUpdate(seen.Lat, seen.Lon, seen.At, lat, lon, now))
        {
            return;
        }

        try
        {
            await new EarthDB.Query(true)
                .Get("profile", playerId, typeof(Profile))
                .Then(results =>
                {
                    Profile profile = results.Get<Profile>("profile");
                    if (!ShouldUpdate(profile.LastLat, profile.LastLon, profile.LastLocationAt, lat, lon, now))
                    {
                        return null;
                    }

                    profile.LastLat = lat;
                    profile.LastLon = lon;
                    profile.LastLocationAt = now;
                    return new EarthDB.Query(true).Update("profile", playerId, profile);
                })
                .ExecuteAsync(earthDB, cancellationToken);
        }
        catch (EarthDB.DatabaseException ex)
        {
            Log.Warning(ex, "Could not record the last location of player {PlayerId}", playerId);
        }
        finally
        {
            // cache whatever happened: a failing write must not turn the
            // next stationary poll into a retry storm either - the minute
            // gate opens again on its own
            Last[playerId] = (lat, lon, now);
        }
    }

    /// <summary>
    /// Whether the polled position is worth persisting: the first location
    /// always is, and after that only a move past
    /// <see cref="MinMoveMeters"/> or a gap past <see cref="MinIntervalMs"/>
    /// since the last stored one.
    /// </summary>
    public static bool ShouldUpdate(double? lastLat, double? lastLon, long? lastAt, double lat, double lon, long now)
        => lastLat is not { } lat0 || lastLon is not { } lon0 || lastAt is not { } at0
            ? true
            : now - at0 > MinIntervalMs || DistanceMeters(lat0, lon0, lat, lon) > MinMoveMeters;

    /// <summary>The great-circle distance between two coordinates, in meters.</summary>
    internal static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = ToRadians(lat2 - lat1);
        double dLon = ToRadians(lon2 - lon1);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * 6_371_000 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double ToRadians(double degrees)
        => degrees * Math.PI / 180;
}
