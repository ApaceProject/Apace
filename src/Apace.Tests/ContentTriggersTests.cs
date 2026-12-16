// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.ContentUpdate;
using Apace.DB;
using Apace.DB.Models.Player;
using Apace.LauncherUI.Services;
using Apace.TappablesGenerator;
using Microsoft.Data.Sqlite;
using SData = Apace.StaticData.StaticData;

namespace Apace.Tests;

/// <summary>
/// The panel's tappables triggers: the nether window and the spawn payloads
/// round-trip through the generator's parse (the shared records serialize
/// camelCase - the nether one byte-for-byte the ApiServer's own
/// announcement), the spawn handler builds the tappable from the pool entry
/// with the generator's own drop rolling, the last-location guard decides
/// when a poll loop persists, and the panel lists the served tappable pool.
/// </summary>
[Collection("Database")]
public sealed class ContentTriggersTests : IDisposable
{
    private readonly TempStaticData _data = new();
    private EarthDB? _earthDB;

    public void Dispose()
    {
        _earthDB?.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private EarthDB OpenEarthDB()
        => _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));

    private static async Task<Profile> ReadProfile(EarthDB db, string playerId)
        => (await new EarthDB.Query(false).Get("profile", playerId, typeof(Profile)).ExecuteAsync(db)).Get<Profile>("profile");

    // ------------------------------------------------------------------
    // the payloads

    [Fact]
    public void TheNetherPayloadRoundTripsThroughTheGeneratorsParse()
    {
        long now = 1_770_000_000_000;
        long end = now + 15 * 60_000L;

        // the panel's publisher serializes the shared record through
        // Apace.Common.Json: camelCase, the exact wire shape the ApiServer's
        // own announcement rides (NetherEvents.OpenWindow -> the generator's
        // Json.Deserialize<NetherEventWindow> of the same two fields)
        string payload = Json.Serialize(new NetherEventWindow(now, end));
        Assert.Equal($"{{\"start\":{now},\"end\":{end}}}", payload);

        // and the generator's parse reads it back field for field
        NetherEventWindow? window = Json.Deserialize<NetherEventWindow>(payload);
        Assert.NotNull(window);
        Assert.Equal(now, window!.Start);
        Assert.Equal(end, window.End);

        // the case-insensitive parse tolerates the ApiServer-era casing too
        NetherEventWindow? tolerant = Json.Deserialize<NetherEventWindow>($"{{\"Start\":{now},\"End\":{end}}}");
        Assert.Equal(end, tolerant!.End);
    }

    [Fact]
    public void TheSpawnPayloadRoundTripsAndTheMinutesClamp()
    {
        // the trigger the panel publishes: icon, exact coordinates, minutes
        string payload = Json.Serialize(new TappableSpawnRequest("genoa:cow_tappable_map", 52.2297, 21.0122, 30));
        Assert.Equal("{\"icon\":\"genoa:cow_tappable_map\",\"lat\":52.2297,\"lon\":21.0122,\"minutes\":30}", payload);

        TappableSpawnRequest? request = Json.Deserialize<TappableSpawnRequest>(payload);
        Assert.NotNull(request);
        Assert.Equal("genoa:cow_tappable_map", request!.Icon);
        Assert.Equal(52.2297, request.Lat);
        Assert.Equal(21.0122, request.Lon);
        Assert.Equal(30, request.Minutes);

        // the operator's minutes clamp into the windows the panel allows
        Assert.Equal(15, ContentTriggers.ClampNetherMinutes(null));
        Assert.Equal(1, ContentTriggers.ClampNetherMinutes(0));
        Assert.Equal(60, ContentTriggers.ClampNetherMinutes(90));
        Assert.Equal(42, ContentTriggers.ClampNetherMinutes(42));

        Assert.Equal(30, ContentTriggers.ClampSpawnMinutes(null));
        Assert.Equal(5, ContentTriggers.ClampSpawnMinutes(1));
        Assert.Equal(120, ContentTriggers.ClampSpawnMinutes(999));
        Assert.Equal(45, ContentTriggers.ClampSpawnMinutes(45));
    }

    // ------------------------------------------------------------------
    // the generator's spawn handler

    private const string CommonItemId = "11111111-2222-3333-4444-555555555555";
    private const string RareItemId = "11111111-2222-3333-4444-666666666666";

    private SData StaticDataWithPool()
    {
        _data.Write("tappables/cow_tappable_map.json", $$$"""
            {
              "icon": "genoa:cow_tappable_map",
              "dropSets": [
                { "items": [ "{{{CommonItemId}}}"], "chance": 60 },
                { "items": [ "{{{RareItemId}}}", "{{{CommonItemId}}}"], "chance": 40 }
              ],
              "itemCounts": {
                "{{{CommonItemId}}}": { "min": 1, "max": 2 },
                "{{{RareItemId}}}": { "min": 1, "max": 1 }
              }
            }
            """);
        _data.Write("catalog/items.json", $$$"""
            [
              {"id": "{{{CommonItemId}}}", "name": "wheat", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "COMMON", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}},
              {"id": "{{{RareItemId}}}", "name": "horn", "aux": 0, "stackable": true, "type": "ITEM", "category": "ITEMS", "rarity": "RARE", "useType": "NONE", "alternativeUseType": "NONE", "blockInfo": null, "toolInfo": null, "consumeInfo": null, "fuelInfo": null, "projectileInfo": null, "mobInfo": null, "boostInfo": null, "journalEntry": null, "experience": {"tappable": 0, "encounter": 0, "crafting": 0, "journal": 0}}
            ]
            """);
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/recipes.json", "{ \"crafting\": [], \"smelting\": [] }");
        _data.Write("catalog/nfc.json", "{ \"miniFigs\": [] }");
        return _data.Load();
    }

    [Fact]
    public void TheSpawnHandlerBuildsThePoolEntryTappable()
    {
        SData staticData = StaticDataWithPool();
        long now = 1_770_000_000_000;

        Tappable? tappable = TappableSpawnHandler.Build(
            staticData, new TappableSpawnRequest("genoa:cow_tappable_map", 52.2297, 21.0122, 30), now, new Random(7));

        // the entry's icon at the exact coordinates, for exactly the asked
        // minutes, with a rolled drop set of the entry's own table
        Assert.NotNull(tappable);
        Assert.Equal("genoa:cow_tappable_map", tappable!.Icon);
        Assert.Equal((float)52.2297, tappable.Lat);
        Assert.Equal((float)21.0122, tappable.Lon);
        Assert.Equal(now, tappable.SpawnTime);
        Assert.Equal(30 * 60_000L, tappable.ValidFor);
        Assert.NotEqual("", tappable.Id);
        Assert.NotEmpty(tappable.Items);
        Assert.All(
            tappable.Items,
            item => Assert.Contains(item.Id, new[] { CommonItemId, RareItemId }));
        Assert.All(tappable.Items, item => Assert.InRange(item.Count, 1, item.Id == CommonItemId ? 2 : 1));
        // the rarity resolves from the rolled items, like the generator's own spawns
        Tappable.RarityE rarity = Enum.Parse<Tappable.RarityE>(
            tappable.Items.Select(item => staticData.Catalog.ItemsCatalog.GetItem(item.Id)!.Rarity).Max().ToString());
        Assert.Equal(rarity, tappable.Rarity);

        // an icon the pool does not carry builds nothing - the trigger's log
        // says so instead of spawning a hollow tappable
        Assert.Null(TappableSpawnHandler.Build(staticData, new TappableSpawnRequest("genoa:nope_tappable_map", 1, 2, 30), now, new Random(7)));
    }

    // ------------------------------------------------------------------
    // the last-location guard

    [Fact]
    public void TheLastLocationGuardWritesOnFirstAndSkipsWhenClose()
    {
        // the first location is always worth it
        Assert.True(LastPlayerLocation.ShouldUpdate(null, null, null, 52.23, 21.01, 1_000));

        // the same spot seconds later is not
        Assert.False(LastPlayerLocation.ShouldUpdate(52.23, 21.01, 1_000, 52.23, 21.01, 5_000));

        // a real move is, even seconds later (12 m north - past the 10 m
        // threshold, one degree of latitude being ~111 km)
        Assert.True(LastPlayerLocation.ShouldUpdate(52.23, 21.01, 1_000, 52.23 + 12.0 / 111_320, 21.01, 5_000));

        // a sub-threshold wobble is not
        Assert.False(LastPlayerLocation.ShouldUpdate(52.23, 21.01, 1_000, 52.23 + 5.0 / 111_320, 21.01, 5_000));

        // a stationary player still gets their minute heartbeat (the guard's
        // interval is 60 s, so 70 s past the stored location persists)
        Assert.True(LastPlayerLocation.ShouldUpdate(52.23, 21.01, 1_000, 52.23, 21.01, 70_000));

        // the distance is a real great-circle: one degree of latitude is
        // ~111 km, not the naive 10 m
        Assert.InRange(LastPlayerLocation.DistanceMeters(1, 0, 0, 0), 111_100, 111_300);
    }

    [Fact]
    public async Task TheLocationPollPersistsThroughTheGuard()
    {
        EarthDB db = OpenEarthDB();
        string playerId = "trigger-player-" + Guid.NewGuid().ToString("N")[..8];
        long now = 1_770_000_000_000;

        // the first poll writes
        await LastPlayerLocation.RecordAsync(db, playerId, 52.23, 21.01, now);
        Profile profile = await ReadProfile(db, playerId);
        Assert.Equal(52.23, profile.LastLat);
        Assert.Equal(21.01, profile.LastLon);
        Assert.Equal(now, profile.LastLocationAt);

        // a close-in-time-and-distance poll never writes - the stored values
        // (and the stored timestamp) stay exactly as they were
        await LastPlayerLocation.RecordAsync(db, playerId, 52.23, 21.01, now + 5_000);
        profile = await ReadProfile(db, playerId);
        Assert.Equal(now, profile.LastLocationAt);

        // a move past the threshold writes the new position
        await LastPlayerLocation.RecordAsync(db, playerId, 52.231, 21.011, now + 10_000);
        profile = await ReadProfile(db, playerId);
        Assert.Equal(52.231, profile.LastLat);
        Assert.Equal(21.011, profile.LastLon);
        Assert.Equal(now + 10_000, profile.LastLocationAt);

        // the minute heartbeat writes the stationary player too - the panel
        // can trust a last location that is at most a minute old
        await LastPlayerLocation.RecordAsync(db, playerId, 52.231, 21.011, now + 90_000);
        profile = await ReadProfile(db, playerId);
        Assert.Equal(now + 90_000, profile.LastLocationAt);
    }

    // ------------------------------------------------------------------
    // the pool listing

    [Fact]
    public void ThePoolListReadsTheServedConfigs()
    {
        _data.Write("tappables/cow_tappable_map.json", """{ "icon": "genoa:cow_tappable_map", "dropSets": [], "itemCounts": {} }""");
        _data.Write("tappables/chicken_tappable_map.json", """{ "icon": "genoa:chicken_tappable_map", "dropSets": [], "itemCounts": {} }""");
        _data.Write("tappables/golden_tappable_map.json", """{ "icon": "genoa:golden", "dropSets": [], "itemCounts": {} }""");
        _data.Write("tappables/modern/sniffer_tappable_map.json", """{ "icon": "genoa:sniffer_tappable_map", "dropSets": [], "itemCounts": {} }""");
        _data.Write("tappables/broken.json", "{ not json");

        IReadOnlyList<ContentTriggers.TappablePoolEntry> pool = ContentTriggers.ListTappablePool(Path.Combine(_data.Root, "tappables"));

        // the classic entries and the modern ones, sorted by label; the
        // golden marker (never spawned as itself) and the unreadable file
        // stay out
        Assert.Equal(
            ["Chicken", "Cow", "Sniffer"],
            pool.Select(entry => entry.Label));
        Assert.Equal("genoa:chicken_tappable_map", pool[0].Icon);
        Assert.Equal("genoa:cow_tappable_map", pool[1].Icon);
        Assert.Equal("genoa:sniffer_tappable_map", pool[^1].Icon);

        // the label is the icon prettified
        Assert.Equal("Tree Oak A", ContentTriggers.PoolLabel("genoa:tree_oak_a_tappable_map"));

        // a missing tappables directory is an empty list, not a failure
        Assert.Empty(ContentTriggers.ListTappablePool(Path.Combine(_data.Root, "no-such-dir")));
    }
}
