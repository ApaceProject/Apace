// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using Apace.Common;
using Apace.Common.Utils;
using Apace.ContentUpdate;
using Apace.EventBus.Client;
using Apace.StaticData;

namespace Apace.LauncherUI.Services;

/// <summary>
/// The panel's live tappables triggers: opening the nether event window and
/// spawning a tappable at exact coordinates. The panel process does not
/// serve on the event bus - each trigger connects to the bus the children
/// share (the launcher owns the bus server and its port in the settings),
/// publishes one event and closes, exactly like the graceful Fabric server
/// stop does. The payloads are the shared <see cref="BusPayloads"/> shapes
/// the tappables generator parses, so the wire contract cannot drift.
/// </summary>
internal static class ContentTriggers
{
    /// <summary>The nether window's default length; clamped into 1..60.</summary>
    public const int DefaultNetherMinutes = 15;
    public const int MinNetherMinutes = 1;
    public const int MaxNetherMinutes = 60;

    /// <summary>The spawned tappable's default lifetime; clamped into 5..120.</summary>
    public const int DefaultSpawnMinutes = 30;
    public const int MinSpawnMinutes = 5;
    public const int MaxSpawnMinutes = 120;

    /// <summary>Clamps the operator's nether minutes into the allowed range (null = the default).</summary>
    public static int ClampNetherMinutes(int? minutes)
        => Math.Clamp(minutes ?? DefaultNetherMinutes, MinNetherMinutes, MaxNetherMinutes);

    /// <summary>Clamps the operator's spawn minutes into the allowed range (null = the default).</summary>
    public static int ClampSpawnMinutes(int? minutes)
        => Math.Clamp(minutes ?? DefaultSpawnMinutes, MinSpawnMinutes, MaxSpawnMinutes);

    /// <summary>
    /// Opens the nether event window: publishes the same announcement the
    /// nether crystal's use rides (start + end, camelCase), so the running
    /// tappables generator opens the lava terrain gate and swaps the served
    /// map palette for the nether look until the end. Returns the end
    /// timestamp.
    /// </summary>
    public static async Task<long> OpenNetherWindowAsync(int minutes, CancellationToken cancellationToken = default)
    {
        long now = U.CurrentTimeMillis();
        long end = now + minutes * 60_000L;
        await PublishAsync(BusPayloads.NetherEventQueue, Json.Serialize(new NetherEventWindow(now, end)), cancellationToken);
        Log.Information("The panel opened the nether event window for {Minutes} minute(s) - until {End}", minutes, end);
        return end;
    }

    /// <summary>
    /// Publishes the "spawn a tappable here" trigger: the tappables
    /// generator looks the icon up in its pool and places the tappable at
    /// the exact coordinates for the given minutes, on the same tappables
    /// stream the map's own spawns ride.
    /// </summary>
    public static async Task PublishTappableSpawnAsync(string icon, double lat, double lon, int minutes, CancellationToken cancellationToken = default)
    {
        await PublishAsync(BusPayloads.TappableSpawnQueue, Json.Serialize(new TappableSpawnRequest(icon, lat, lon, minutes)), cancellationToken);
        Log.Information("The panel triggered a tappable spawn: {Icon} at lat {Lat:F5}, lon {Lon:F5} for {Minutes} minute(s)", icon, lat, lon, minutes);
    }

    /// <summary>One pool entry the panel can spawn: the raw icon and a label for the dropdown.</summary>
    public sealed record TappablePoolEntry(string Icon, string Label);

    /// <summary>
    /// The served tappable pool the generator reads: every classic
    /// <c>tappables/*.json</c> plus every <c>modern/*.json</c> entry's icon
    /// (the golden marker is skipped - the generator never spawns it as
    /// itself), labeled for the panel's dropdown.
    /// </summary>
    public static IReadOnlyList<TappablePoolEntry> ListTappablePool(string? tappablesDir = null)
    {
        string dir = tappablesDir ?? Path.Combine(Program.StaticDataDir, "tappables");
        var entries = new List<TappablePoolEntry>();
        if (!Directory.Exists(dir))
        {
            return entries;
        }

        foreach (string file in EnumeratePoolFiles(dir))
        {
            try
            {
                JsonNode? root = JsonNode.Parse(File.ReadAllText(file));
                string? icon = root?["icon"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(icon) || icon == TappablesConfig.GoldenIcon)
                {
                    continue;
                }

                entries.Add(new TappablePoolEntry(icon, PoolLabel(icon)));
            }
            catch (JsonException)
            {
                // the pool loader will say it loudly on the next start - the
                // dropdown just skips what it cannot read
            }
        }

        return [.. entries.OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The dropdown label of a pool icon: <c>genoa:tree_oak_a_tappable_map</c>
    /// becomes <c>Tree Oak A</c>.
    /// </summary>
    internal static string PoolLabel(string icon)
    {
        string stem = icon.StartsWith("genoa:", StringComparison.Ordinal)
            ? icon["genoa:".Length..]
            : icon;
        if (stem.EndsWith("_tappable_map", StringComparison.Ordinal))
        {
            stem = stem[..^"_tappable_map".Length];
        }

        return string.Join(' ', stem.Split('_').Select(part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
    }

    private static IEnumerable<string> EnumeratePoolFiles(string dir)
    {
        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            yield return file;
        }

        string modernDir = Path.Combine(dir, "modern");
        if (Directory.Exists(modernDir))
        {
            foreach (string file in Directory.EnumerateFiles(modernDir, "*.json"))
            {
                yield return file;
            }
        }
    }

    private static async Task PublishAsync(string queue, string payload, CancellationToken cancellationToken)
    {
        EventBusClient? eventBus = null;
        try
        {
            ushort port = Settings.Instance.EventBusPort ?? Settings.Default.EventBusPort ?? 5532;
            eventBus = await EventBusClient.ConnectAsync($"localhost:{port}");
            Publisher publisher = await eventBus.AddPublisherAsync();
            if (!await publisher.PublishAsync(queue, queue, payload))
            {
                throw new InvalidOperationException($"The event bus rejected the {queue} event");
            }
        }
        finally
        {
            if (eventBus is not null)
            {
                await eventBus.DisposeAsync();
            }
        }
    }
}
