using Apace.ApiServer.Services;
using Serilog;

namespace Apace.Tests;

public sealed class SkinPackCacheTests : IDisposable
{
    private const long Mb = 1024 * 1024;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"apace-skinpacks-{Guid.NewGuid():N}");
    private DateTime _now = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

    public SkinPackCacheTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
        => Directory.Delete(_dir, true);

    private SkinPackCache Cache(long budgetMb)
        => new(_dir, budgetMb * Mb, Log.Logger, () => _now = _now.AddMinutes(1));

    private string Pack(string id, long mb, string extension = ".zip")
    {
        string path = Path.Combine(_dir, $"{id}{extension}");
        using (var stream = new FileStream(path, FileMode.Create))
        {
            stream.SetLength(mb * Mb);
        }

        File.SetLastWriteTimeUtc(path, _now = _now.AddMinutes(1));
        return path;
    }

    private static bool All(string id) => true;

    private static Task<bool> Fetch10(string path)
    {
        using var stream = new FileStream(path, FileMode.Create);
        stream.SetLength(10 * Mb);
        return Task.FromResult(true);
    }

    [Fact]
    public async Task EvictsLeastRecentlyUsedFirst()
    {
        var cache = Cache(25);
        string a = Pack("a", 10);
        string b = Pack("b", 10);
        string c = Pack("c", 10);

        cache.Lease("a").Dispose();

        Assert.Equal(1, await cache.EnforceAsync(All));

        Assert.True(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.True(File.Exists(c));
    }

    [Fact]
    public async Task FallsBackToLastWriteTimeForPacksNotSeenThisRun()
    {
        var cache = Cache(15);
        string old = Pack("old", 10);
        string recent = Pack("recent", 10);

        await cache.EnforceAsync(All);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
    }

    [Fact]
    public async Task StaysWithinBudget()
    {
        var cache = Cache(30);
        for (int i = 0; i < 8; i++)
        {
            Pack($"p{i}", 10);
        }

        await cache.EnforceAsync(All);

        Assert.True(cache.UsedBytes() <= 30 * Mb);
        Assert.Equal(3, Directory.GetFiles(_dir, "*.zip").Length);
    }

    [Fact]
    public async Task OnlyEvictablePacksAreCandidates()
    {
        var cache = Cache(5);
        string kept = Pack("kept", 10);
        string spare = Pack("spare", 10);

        await cache.EnforceAsync(id => id != "kept");

        Assert.True(File.Exists(kept));
        Assert.False(File.Exists(spare));
    }

    [Fact]
    public async Task PinnedPacksAreNeverEvicted()
    {
        var cache = Cache(5);
        string pinned = Pack("pinned", 10);
        string spare = Pack("spare", 10);

        var pin = cache.Lease("pinned");
        Assert.Equal(1, await cache.EnforceAsync(All));
        Assert.True(File.Exists(pinned));
        Assert.False(File.Exists(spare));

        pin.Dispose();
        Assert.Equal(1, await cache.EnforceAsync(All));
        Assert.False(File.Exists(pinned));
    }

    [Fact]
    public async Task PinIsReleasedWhenTheStreamIsDisposed()
    {
        var cache = Cache(5);
        string path = Pack("served", 10);

        var stream = new PinnedFileStream(path, cache.Lease("served"));
        Assert.Equal(0, await cache.EnforceAsync(All));
        Assert.True(File.Exists(path));

        await stream.DisposeAsync();
        Assert.Equal(1, await cache.EnforceAsync(All));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CannotGetUnderBudgetWhenEverythingIsProtected()
    {
        var cache = Cache(5);
        string a = Pack("a", 10);
        string b = Pack("b", 10);

        using (cache.Lease("a"))
        {
            Assert.Equal(0, await cache.EnforceAsync(id => id == "a"));
            Assert.Equal(0, await cache.EnforceAsync(id => id == "a"));
        }

        Assert.True(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.True(cache.UsedBytes() > 5 * Mb);
    }

    [Fact]
    public async Task PacksThatCannotBeFetchedAgainAreSkipped()
    {
        var cache = Cache(15);
        string dead = Pack("dead", 10);
        string alive = Pack("alive", 10);

        await cache.EnforceAsync(All, id => Task.FromResult(id != "dead"));

        Assert.True(File.Exists(dead));
        Assert.False(File.Exists(alive));
    }

    [Fact]
    public async Task ZeroBudgetKeepsEverything()
    {
        var cache = Cache(0);
        string path = Pack("a", 50);

        Assert.Equal(0, await cache.EnforceAsync(All));
        Assert.True(File.Exists(path));
        Assert.True(cache.HasRoom());
    }

    [Fact]
    public async Task LeftoverPartialFilesOfEvictablePacksAreSwept()
    {
        var cache = Cache(100);
        string stale = Pack("stale.zip", 1, ".part");
        string pinned = Pack("busy.zip", 1, ".part");
        string foreign = Pack("builder.zip", 1, ".part");

        using (cache.Lease("busy"))
        {
            await cache.EnforceAsync(id => id != "builder");
        }

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(pinned));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task FailedDownloadRemovesItsPartialFile()
    {
        var cache = Cache(15);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.EnsureAsync("a", path =>
        {
            File.WriteAllBytes(path + ".part", new byte[1024]);
            throw new InvalidOperationException();
        }, All, null, true, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task EvictedPackIsFetchedAgainOnRequest()
    {
        var cache = Cache(15);
        int downloads = 0;
        Task<bool> Download(string path)
        {
            downloads++;
            return Fetch10(path);
        }

        Assert.True(await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None));
        Assert.True(await cache.EnsureAsync("b", Download, All, null, true, CancellationToken.None));
        await cache.WhenTrimmedAsync();

        Assert.False(File.Exists(cache.PathFor("a")));
        Assert.True(File.Exists(cache.PathFor("b")));
        Assert.Equal(2, downloads);

        Assert.True(await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None));
        await cache.WhenTrimmedAsync();

        Assert.True(File.Exists(cache.PathFor("a")));
        Assert.False(File.Exists(cache.PathFor("b")));
        Assert.Equal(3, downloads);
    }

    [Fact]
    public async Task CachedPackIsNotFetchedAgain()
    {
        var cache = Cache(15);
        int downloads = 0;
        Task<bool> Download(string path)
        {
            downloads++;
            File.WriteAllBytes(path, new byte[1024]);
            return Task.FromResult(true);
        }

        await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None);
        await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None);

        Assert.Equal(1, downloads);
    }

    [Fact]
    public async Task ConcurrentRequestsShareOneDownload()
    {
        var cache = Cache(15);
        int downloads = 0;
        async Task<bool> Download(string path)
        {
            Interlocked.Increment(ref downloads);
            await Task.Delay(50);
            File.WriteAllBytes(path, new byte[1024]);
            return true;
        }

        bool[] results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None)));

        Assert.All(results, Assert.True);
        Assert.Equal(1, downloads);
    }

    [Fact]
    public async Task PackBeingDownloadedSurvivesEvictionFromAnotherRequest()
    {
        var cache = Cache(15);
        Pack("old", 10);
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();

        async Task<bool> Slow(string path)
        {
            File.WriteAllBytes(path, new byte[(int)(10 * Mb)]);
            started.SetResult();
            await release.Task;
            return true;
        }

        Task<bool> downloading = cache.EnsureAsync("slow", Slow, All, null, true, CancellationToken.None);
        await started.Task;

        Assert.Equal(1, await cache.EnforceAsync(All));
        Assert.True(File.Exists(cache.PathFor("slow")));

        release.SetResult();
        Assert.True(await downloading);
        Assert.True(File.Exists(cache.PathFor("slow")));
    }

    [Fact]
    public async Task FailedDownloadIsReportedAndRetriedLater()
    {
        var cache = Cache(15);
        int downloads = 0;
        Task<bool> Download(string path)
        {
            downloads++;
            if (downloads == 1)
            {
                return Task.FromResult(false);
            }

            File.WriteAllBytes(path, new byte[1024]);
            return Task.FromResult(true);
        }

        Assert.False(await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None));
        Assert.True(await cache.EnsureAsync("a", Download, All, null, true, CancellationToken.None));
        Assert.Equal(2, downloads);
    }

    [Fact]
    public async Task WarmUpDownloadsNeverTriggerEvictionAndGoFirst()
    {
        var cache = Cache(25);
        string requested = Pack("requested", 10);
        cache.Lease("requested").Dispose();

        await cache.EnsureAsync("warm", Fetch10, All, null, false, CancellationToken.None);
        await cache.WhenTrimmedAsync();
        Assert.True(File.Exists(requested));
        Assert.True(File.Exists(cache.PathFor("warm")));

        await cache.EnsureAsync("other", Fetch10, All, null, true, CancellationToken.None);
        await cache.WhenTrimmedAsync();

        Assert.False(File.Exists(cache.PathFor("warm")));
        Assert.True(File.Exists(requested));
        Assert.True(File.Exists(cache.PathFor("other")));
    }

    [Fact]
    public void WarmUpStopsAtNinetyPercentOfTheBudget()
    {
        var cache = Cache(100);
        Pack("a", 85);
        Assert.True(cache.HasRoom());

        Pack("b", 10);
        Assert.False(cache.HasRoom());
    }
}
