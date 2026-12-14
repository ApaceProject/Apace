using Microsoft.Data.Sqlite;
using Apace.DB;
using Apace.DB.Models.Global;

namespace Apace.Tests;

// The panel's Buildplates tab only surfaces a freshly imported template if the
// row stays queryable without a preview (imports store the row even when the
// event-bus preview generation fails) and if the newestFirst ordering puts it
// on the first page instead of wherever its random GUID id sorts.
[Collection("Database")]
public sealed class TemplateBuildplateSearchTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-template-search-" + Guid.NewGuid().ToString("N")));
    private readonly EarthDB _earthDB;

    public TemplateBuildplateSearchTests()
    {
        _earthDB = EarthDB.Open(Path.Combine(_root.FullName, "earth.db"));
    }

    public void Dispose()
    {
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _root.Delete(true);
    }

    private static TemplateBuildplate Template(string name, string previewObjectId, long? lastModified = null)
        => new(name, 32, 1, 33, false, "server-data-object", previewObjectId, LastModified: lastModified);

    private Task StoreAsync(string id, TemplateBuildplate template)
        => new EarthDB.ObjectQuery(true)
            .UpdateBuildplate(id, template)
            .ExecuteAsync(_earthDB);

    private async Task<List<(string Id, TemplateBuildplate? Template)>> SearchAsync(bool newestFirst)
    {
        var results = await new EarthDB.ObjectQuery(false)
            .SearchBuildplates(out var arguments, true, false, newestFirst: newestFirst)
            .ExecuteAsync(_earthDB);

        return [.. results.GetBuildplates(arguments).Buildplates];
    }

    [Fact]
    public async Task RowStoredWithoutPreviewStaysQueryable()
    {
        // Importer.StoreTemplate stores the row even when preview generation
        // failed and the preview object content is empty — the row must stay
        // visible and deserializable for the panel.
        await StoreAsync("new-import", Template("Fresh import", "empty-preview-object", 1750000000000));

        List<(string Id, TemplateBuildplate? Template)> rows = await SearchAsync(newestFirst: true);

        _ = Assert.Single(rows);
        Assert.Equal("new-import", rows[0].Id);
        Assert.Equal("Fresh import", rows[0].Template!.Name);
        Assert.Equal("empty-preview-object", rows[0].Template!.PreviewObjectId);
        Assert.Equal(1750000000000, rows[0].Template!.LastModified);
    }

    [Fact]
    public async Task NewestFirstPutsFreshImportsOnTheFirstPage()
    {
        // Legacy rows (stored before LastModified existed) carry no lastModified
        // in their JSON; a fresh import must sort ahead of them despite its GUID
        // id sorting between theirs.
        await StoreAsync("aaa-legacy", Template("Legacy a", "preview-a"));
        await StoreAsync("zzz-legacy", Template("Legacy z", "preview-z"));
        await StoreAsync("m-newer", Template("Newer", "preview-newer", 1750000000000));
        await StoreAsync("b-older", Template("Older", "preview-older", 1740000000000));

        var firstPageResults = await new EarthDB.ObjectQuery(false)
            .SearchBuildplates(out var firstPageArguments, true, true, skip: 0, take: 2, newestFirst: true)
            .ExecuteAsync(_earthDB);
        var (firstPage, _, totalCount) = firstPageResults.GetBuildplates(firstPageArguments);

        Assert.Equal(4, totalCount);
        Assert.Equal(["m-newer", "b-older"], [.. firstPage.Select(row => row.Id)]);

        // NewestFirst ordering: lastModified desc, then legacy rows (NULL last) by id.
        List<(string Id, TemplateBuildplate? Template)> newestFirst = await SearchAsync(newestFirst: true);
        Assert.Equal(["m-newer", "b-older", "aaa-legacy", "zzz-legacy"], [.. newestFirst.Select(row => row.Id)]);

        // Default ordering is untouched: plain id order, legacy rows included.
        List<(string Id, TemplateBuildplate? Template)> byId = await SearchAsync(newestFirst: false);
        Assert.Equal(["aaa-legacy", "b-older", "m-newer", "zzz-legacy"], [.. byId.Select(row => row.Id)]);
    }

    [Fact]
    public async Task LegacyRowDeserializesWithNullLastModified()
    {
        await StoreAsync("legacy", Template("Legacy", "preview"));

        List<(string Id, TemplateBuildplate? Template)> rows = await SearchAsync(newestFirst: true);

        _ = Assert.Single(rows);
        Assert.Null(rows[0].Template!.LastModified);
    }

    [Fact]
    public async Task CommunityCodeSearchFindsOnlyThatCodesImports()
    {
        // The community-code import dedup: re-importing a code must find (and
        // replace) exactly the earlier import of THAT code — every other row,
        // including rows stored before communityCode existed, stays out.
        await StoreAsync("code-a", Template("Desert Dirt House", "preview-a") with { CommunityCode = "W8D-7AY" });
        await StoreAsync("code-b", Template("Well... A well!", "preview-b") with { CommunityCode = "VDX-A3H" });
        await StoreAsync("legacy-file-import", Template("Desert Dirt House", "preview-c"));
        await StoreAsync("panel-import", Template("Sleepy village", "preview-d") with { CommunityCode = null });

        var results = await new EarthDB.ObjectQuery(false)
            .SearchBuildplates(out var arguments, true, false, communityCode: "W8D-7AY")
            .ExecuteAsync(_earthDB);
        List<(string Id, TemplateBuildplate? Template)> matches = [.. results.GetBuildplates(arguments).Buildplates];

        _ = Assert.Single(matches);
        Assert.Equal("code-a", matches[0].Id);
        Assert.Equal("Desert Dirt House", matches[0].Template!.Name);
        Assert.Equal("W8D-7AY", matches[0].Template!.CommunityCode);

        // The legacy row (same plate, stored without a code by an older
        // import) is NOT matched — the dedup never touches untagged rows.
        List<(string Id, TemplateBuildplate? Template)> all = await SearchAsync(newestFirst: false);
        Assert.Equal(4, all.Count);
        Assert.Null(all.First(row => row.Id == "legacy-file-import").Template!.CommunityCode);
    }
}
