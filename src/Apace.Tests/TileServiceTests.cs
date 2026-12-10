using Apace.ApiServer.Utils;

namespace Apace.Tests;

public class TileServiceTests
{
    private static readonly byte[] Png = [1, 2, 3];

    [Fact]
    public async Task CancelledRequestIsNotCachedAsFallback()
    {
        var gate = new TaskCompletionSource();
        var service = new TileService(async (_, _) => { await gate.Task; return Png; }, 1);
        using var cts = new CancellationTokenSource();

        Task<(string, byte[])> request = service.GetTileAsync(1, 2, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        gate.SetResult();
        (_, byte[] png) = await service.GetTileAsync(1, 2, CancellationToken.None);
        Assert.Equal(Png, png);
    }

    [Fact]
    public async Task CancelledWaitingRequestNeverRenders()
    {
        var gate = new TaskCompletionSource();
        int renders = 0;
        var service = new TileService(async (x, _) => { Interlocked.Increment(ref renders); await gate.Task; return Png; }, 1);

        Task<(string, byte[])> first = service.GetTileAsync(1, 1, CancellationToken.None);
        await WaitUntil(() => Volatile.Read(ref renders) == 1);

        using var cts = new CancellationTokenSource();
        Task<(string, byte[])> queued = service.GetTileAsync(2, 2, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);

        gate.SetResult();
        await first;
        await Task.Delay(50);

        Assert.Equal(1, renders);
        Assert.Null(service.LookupCachedTile(2, 2));
    }

    [Fact]
    public async Task FailedRenderServesFallbackAndCachesIt()
    {
        int renders = 0;
        var service = new TileService((_, _) => { renders++; return Task.FromResult<byte[]?>(null); }, 2);

        (string etag, byte[] png) = await service.GetTileAsync(5, 6, CancellationToken.None);
        (string etag2, _) = await service.GetTileAsync(5, 6, CancellationToken.None);

        Assert.NotEmpty(png);
        Assert.Equal(etag, etag2);
        Assert.Equal(1, renders);
    }

    [Fact]
    public async Task ConcurrentRequestsForOneTileShareOneRender()
    {
        var gate = new TaskCompletionSource();
        int renders = 0;
        var service = new TileService(async (_, _) => { Interlocked.Increment(ref renders); await gate.Task; return Png; }, 4);

        var requests = Enumerable.Range(0, 5).Select(_ => service.GetTileAsync(7, 7, CancellationToken.None)).ToList();
        await WaitUntil(() => Volatile.Read(ref renders) == 1);
        gate.SetResult();
        var results = await Task.WhenAll(requests);

        Assert.Equal(1, renders);
        Assert.All(results, result => Assert.Equal(Png, result.Png));
    }

    [Fact]
    public async Task OneCancellingWaiterDoesNotAffectTheOthers()
    {
        var gate = new TaskCompletionSource();
        var service = new TileService(async (_, _) => { await gate.Task; return Png; }, 1);
        using var cts = new CancellationTokenSource();

        Task<(string, byte[])> cancelled = service.GetTileAsync(3, 3, cts.Token);
        Task<(string, byte[])> kept = service.GetTileAsync(3, 3, CancellationToken.None);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        gate.SetResult();
        Assert.Equal(Png, (await kept).Item2);
    }

    [Fact]
    public async Task RendersAreBoundedByTheConcurrencyLimit()
    {
        var gate = new TaskCompletionSource();
        int running = 0, peak = 0;
        var service = new TileService(async (_, _) =>
        {
            int now = Interlocked.Increment(ref running);
            int seen;
            while ((seen = Volatile.Read(ref peak)) < now && Interlocked.CompareExchange(ref peak, now, seen) != seen)
            {
            }

            await gate.Task;
            Interlocked.Decrement(ref running);
            return Png;
        }, 3);

        var requests = Enumerable.Range(0, 10).Select(i => service.GetTileAsync(i, 0, CancellationToken.None)).ToList();
        await WaitUntil(() => Volatile.Read(ref running) == 3);
        await Task.Delay(50);
        Assert.Equal(3, Volatile.Read(ref running));

        gate.SetResult();
        await Task.WhenAll(requests);
        Assert.Equal(3, peak);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
