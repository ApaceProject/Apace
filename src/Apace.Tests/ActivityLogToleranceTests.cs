using System.Text.Json;
using System.Text.Json.Nodes;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Types.Journal;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.Data.Sqlite;

namespace Apace.Tests;

[Collection("Database")]
public sealed class ActivityLogToleranceTests : IDisposable
{
    private const string PlayerId = "d1f1305ac173cf47";

    private const string Stored = """
        {"entries":[
          {"type":"LEVEL_UP","timestamp":1,"level":3},
          {"type":"SOME_FUTURE_TYPE","timestamp":2,"payload":{"a":1}},
          {"type":"BOOST_ACTIVATED","timestamp":3,"itemId":"boost-1"}
        ]}
        """;

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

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

    private static ActivityLog ReadStored()
        => JsonSerializer.Deserialize<ActivityLog>(Stored, Options)!;

    private static string[] Scenarios(ActivityLog log)
        => [.. log.Entries
            .Select(JournalController.ActivityLogEntryToApiResponse)
            .OfType<JournalRecord.ActivityLogEntry>()
            .Select(entry => JsonNode.Parse(Json.Serialize(entry))!["scenario"]!.GetValue<string>())];

    [Fact]
    public void UnknownStoredTypeDoesNotBreakReading()
    {
        ActivityLog log = ReadStored();

        Assert.Equal(3, log.Entries.Count());
        Assert.Equal(["LevelUp", "BoostActivated"], Scenarios(log));
    }

    [Fact]
    public void UnknownEntryIsSkippedByTheMapper()
        => Assert.Null(JournalController.ActivityLogEntryToApiResponse(new ActivityLog.Entry(1)));

    [Fact]
    public void PruneDropsUnknownEntriesBeforeCapping()
    {
        ActivityLog log = ReadStored();
        log.Prune();

        Assert.Equal(2, log.Entries.Count());
        Assert.DoesNotContain(log.Entries, entry => entry.Type == ActivityLog.Entry.TypeE.UNKNOWN);

        for (int index = 0; index < 50; index++)
        {
            log.AddEntry(new ActivityLog.LevelUpEntry(10 + index, index));
        }

        log.Prune();
        Assert.Equal(40, log.Entries.Count());
        Assert.All(log.Entries, entry => Assert.IsType<ActivityLog.LevelUpEntry>(entry));
    }

    [Fact]
    public async Task UnknownEntryRoundTripsAndIsPrunedByTheNextWrite()
    {
        _data.Write("catalog/items.json", "[]");
        _data.Write("catalog/itemEfficiencyCategories.json", "[]");
        _data.Write("catalog/itemJournalGroups.json", "[]");
        _data.Write("catalog/recipes.json", """{ "crafting": [], "smelting": [] }""");
        _data.Write("catalog/nfc.json", """{ "miniFigs": [] }""");
        EarthDB db = _earthDB = EarthDB.Open(Path.Combine(_data.Root, "earth.db"));

        await new EarthDB.Query(true).Update("activityLog", PlayerId, ReadStored()).ExecuteAsync(db);

        ActivityLog stored = (await new EarthDB.Query(false).Get("activityLog", PlayerId, typeof(ActivityLog)).ExecuteAsync(db)).Get<ActivityLog>("activityLog");
        Assert.Equal(3, stored.Entries.Count());
        Assert.Equal(["LevelUp", "BoostActivated"], Scenarios(stored));

        await ActivityLogUtils.AddEntry(PlayerId, new ActivityLog.LevelUpEntry(4, 4)).ExecuteAsync(db);

        ActivityLog after = (await new EarthDB.Query(false).Get("activityLog", PlayerId, typeof(ActivityLog)).ExecuteAsync(db)).Get<ActivityLog>("activityLog");
        Assert.Equal(3, after.Entries.Count());
        Assert.Equal(["LevelUp", "BoostActivated", "LevelUp"], Scenarios(after));
    }
}
