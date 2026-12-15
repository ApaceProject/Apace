using System.Net;
using Apace.TileRenderer;

namespace Apace.Tests;

public class MaptilerCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apace-pbf-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public async Task FetchesOnceAndServesFromMemory()
    {
        var cache = new PbfCache(null);
        int fetches = 0;
        Task<byte[]> Fetch() { fetches++; return Task.FromResult<byte[]>([9]); }

        await cache.GetOrFetchAsync(14, 1, 2, Fetch, default);
        byte[] again = await cache.GetOrFetchAsync(14, 1, 2, Fetch, default);

        Assert.Equal(1, fetches);
        Assert.Equal([9], again);
    }

    [Fact]
    public async Task SurvivesRestartThroughTheDisk()
    {
        int fetches = 0;
        Task<byte[]> Fetch() { fetches++; return Task.FromResult<byte[]>([4, 5, 6]); }

        await new PbfCache(_dir).GetOrFetchAsync(14, 3, 4, Fetch, default);
        byte[] fromDisk = await new PbfCache(_dir).GetOrFetchAsync(14, 3, 4, Fetch, default);

        Assert.Equal(1, fetches);
        Assert.Equal([4, 5, 6], fromDisk);
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ConcurrentRequestsShareOneFetch()
    {
        var cache = new PbfCache(_dir);
        var gate = new TaskCompletionSource();
        int fetches = 0;
        async Task<byte[]> Fetch() { Interlocked.Increment(ref fetches); await gate.Task; return [1]; }

        var requests = Enumerable.Range(0, 6).Select(_ => cache.GetOrFetchAsync(14, 0, 0, Fetch, default)).ToList();
        gate.SetResult();
        await Task.WhenAll(requests);

        Assert.Equal(1, fetches);
    }

    [Fact]
    public async Task FailedFetchIsNotCached()
    {
        var cache = new PbfCache(_dir);
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.GetOrFetchAsync(14, 0, 0, () => throw new HttpRequestException(), default));

        byte[] data = await cache.GetOrFetchAsync(14, 0, 0, () => Task.FromResult<byte[]>([7]), default);
        Assert.Equal([7], data);
    }

    [Fact]
    public async Task InvalidatedEntryIsFetchedAgain()
    {
        var cache = new PbfCache(_dir);
        int fetches = 0;
        Task<byte[]> Fetch() { fetches++; return Task.FromResult<byte[]>([1]); }

        await cache.GetOrFetchAsync(14, 0, 0, Fetch, default);
        cache.Invalidate(14, 0, 0);
        await cache.GetOrFetchAsync(14, 0, 0, Fetch, default);

        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task DiskStoreStaysUnderItsBudget()
    {
        var cache = new PbfCache(_dir, maxDiskBytes: 100);
        for (int i = 0; i < 10; i++)
        {
            await cache.GetOrFetchAsync(14, i, 0, () => Task.FromResult(new byte[40]), default);

            // distinct write times, set explicitly: the trimmer orders by
            // LastWriteTimeUtc and a filesystem with coarse timestamps (NTFS's
            // 100 ms, overlayfs batching) would tie the files and make the
            // eviction order - and the test - a coin flip
            File.SetLastWriteTimeUtc(
                Path.Combine(_dir, "14", i.ToString(), "0.pbf"),
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i));
        }

        // the store trims back under 90% of the budget, evicting the
        // least-recently-written tiles: only the two newest survive
        long total = Directory.EnumerateFiles(_dir, "*.pbf", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.True(total <= 100);
        Assert.True(File.Exists(Path.Combine(_dir, "14", "9", "0.pbf")));
    }

    private sealed class ScriptedHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        public int Peak;
        private int _running;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int call = Interlocked.Increment(ref Calls);
            int now = Interlocked.Increment(ref _running);
            int seen;
            while ((seen = Volatile.Read(ref Peak)) < now && Interlocked.CompareExchange(ref Peak, now, seen) != seen)
            {
            }

            await Task.Delay(20, cancellationToken);
            Interlocked.Decrement(ref _running);
            return respond(call);
        }
    }

    private static MaptilerTileDataSource NewSource(ScriptedHandler handler, PbfCache cache, int concurrency = 2)
        => new("key", 14, new HttpClient(handler), cache, concurrency, TimeSpan.FromMilliseconds(5));

    [Fact]
    public async Task RateLimitedRequestIsRetriedAfterABackoff()
    {
        var handler = new ScriptedHandler(call => new HttpResponseMessage(call < 3 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK) { Content = new ByteArrayContent([]) });
        var source = NewSource(handler, new PbfCache(null));

        var layers = await source.GetTileAsync(new RenderContext(new(), new()), 14, 1, 1);

        Assert.Equal(3, handler.Calls);
        Assert.NotNull(layers);
    }

    [Fact]
    public async Task RateLimitGivesUpAfterTheRetries()
    {
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var source = NewSource(handler, new PbfCache(null));

        await Assert.ThrowsAsync<HttpRequestException>(() => source.GetTileAsync(new RenderContext(new(), new()), 14, 1, 1));
        Assert.Equal(5, handler.Calls);
    }

    [Fact]
    public async Task SeveralZ16TilesShareOneMaptilerRequest()
    {
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) });
        var source = NewSource(handler, new PbfCache(_dir));
        var ctx = new RenderContext(new(), new());

        await Task.WhenAll(source.GetTileAsync(ctx, 16, 4, 4), source.GetTileAsync(ctx, 16, 5, 5), source.GetTileAsync(ctx, 16, 7, 6));

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RequestsTowardsMaptilerAreBounded()
    {
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) });
        var source = NewSource(handler, new PbfCache(null), concurrency: 2);
        var ctx = new RenderContext(new(), new());

        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => source.GetTileAsync(ctx, 14, i, 0)));

        Assert.Equal(12, handler.Calls);
        Assert.True(handler.Peak <= 2);
    }
}
