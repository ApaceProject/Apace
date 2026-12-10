using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Serilog;

namespace Apace.ApiServer.Utils;

internal sealed class TileService
{
    private static readonly byte[] EmptyTilePng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAIAAAACACAYAAADDPmHLAAABOklEQVR4nO3SMQ0AAAwCoNm/9HI83BLIOQmtnpnZB4CjEwABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEgABEoAB1XQB3P+pKnEAAAAASUVORK5CYII=");

    // Rendered tiles only depend on their coordinates and zoom, and map data never
    // changes, so they are cached without an expiry. Fallback (empty) tiles do expire,
    // so a tile that failed to render while the renderer was down is retried later.
    private const int MaxCachedTiles = 512;
    private static readonly TimeSpan FallbackTileTtl = TimeSpan.FromMinutes(10);

    private readonly Func<int, int, Task<byte[]?>> _render;
    private readonly SemaphoreSlim _slots;

    private readonly object _cacheLock = new();
    private readonly Dictionary<long, LinkedListNode<CachedTile>> _cache = new();
    private readonly LinkedList<CachedTile> _cacheLru = new(); // first = most recently used

    private readonly object _flightLock = new();
    private readonly Dictionary<long, Flight> _flights = new();

    public readonly record struct CachedTileHit(string ETag, byte[] Png);

    private sealed class CachedTile
    {
        public required long Key { get; init; }
        public required string ETag { get; init; }
        public required byte[] Png { get; init; }
        public required bool IsFallback { get; init; }
        public required DateTimeOffset StoredAt { get; init; }

        public bool IsExpired => IsFallback && DateTimeOffset.UtcNow - StoredAt > FallbackTileTtl;
    }

    private sealed class Flight
    {
        public required CancellationTokenSource Cts { get; init; }
        public Task<CachedTile> Task { get; set; } = null!;
        public int Waiters { get; set; }
        public bool Started { get; set; }
    }

    /// <param name="render">Renders one tile; returns null when the renderer failed or did not answer in time.</param>
    /// <param name="maxConcurrentRenders">Upper bound for renders running at the same time.</param>
    public TileService(Func<int, int, Task<byte[]?>> render, int maxConcurrentRenders)
    {
        _render = render;
        _slots = new SemaphoreSlim(Math.Max(1, maxConcurrentRenders));
    }

    /// <summary>
    /// Looks a tile up in the in-memory cache without any I/O (no event bus, no renderer).
    /// Returns null when the tile has not been rendered yet (or its fallback entry expired).
    /// </summary>
    public CachedTileHit? LookupCachedTile(int tileX, int tileY)
    {
        lock (_cacheLock)
        {
            if (!_cache.TryGetValue(ToCacheKey(tileX, tileY), out var node) || node.Value.IsExpired)
            {
                if (node is not null)
                {
                    _cacheLru.Remove(node);
                    _cache.Remove(node.Value.Key);
                }

                return null;
            }

            _cacheLru.Remove(node);
            _cacheLru.AddFirst(node);
            return new CachedTileHit(node.Value.ETag, node.Value.Png);
        }
    }

    /// <summary>
    /// Gets a tile PNG and its ETag, rendering it on a cache miss. Concurrent requests for the
    /// same tile share one render. A caller that cancels stops waiting; the render is only
    /// dropped when it has not started yet and nobody is waiting for it any more, and a
    /// cancellation never produces a fallback tile.
    /// </summary>
    public async Task<(string ETag, byte[] Png)> GetTileAsync(int tileX, int tileY, CancellationToken cancellationToken)
    {
        if (LookupCachedTile(tileX, tileY) is { } cached)
        {
            return (cached.ETag, cached.Png);
        }

        cancellationToken.ThrowIfCancellationRequested();

        long key = ToCacheKey(tileX, tileY);
        Flight flight;
        lock (_flightLock)
        {
            if (!_flights.TryGetValue(key, out flight!) || flight.Cts.IsCancellationRequested)
            {
                flight = new Flight { Cts = new CancellationTokenSource() };
                _flights[key] = flight;
                var created = flight;
                flight.Task = Task.Run(() => RunFlightAsync(created, key, tileX, tileY));
            }

            flight.Waiters++;
        }

        try
        {
            CachedTile tile = await flight.Task.WaitAsync(cancellationToken);
            return (tile.ETag, tile.Png);
        }
        finally
        {
            lock (_flightLock)
            {
                if (--flight.Waiters == 0 && !flight.Started && !flight.Task.IsCompleted)
                {
                    flight.Cts.Cancel();
                }
            }
        }
    }

    private async Task<CachedTile> RunFlightAsync(Flight flight, long key, int tileX, int tileY)
    {
        try
        {
            await _slots.WaitAsync(flight.Cts.Token);
            lock (_flightLock)
            {
                flight.Started = true;
            }

            byte[]? tilePng;
            try
            {
                tilePng = await _render(tileX, tileY);
            }
            finally
            {
                _slots.Release();
            }

            bool isFallback = tilePng is null;
            if (isFallback)
            {
                Log.Warning("Serving fallback tile {TileX},{TileY}", tileX, tileY);
                tilePng = EmptyTilePng;
            }

            var tile = new CachedTile
            {
                Key = key,
                ETag = ComputeETag(tilePng!),
                Png = tilePng!,
                IsFallback = isFallback,
                StoredAt = DateTimeOffset.UtcNow,
            };

            Store(tile);
            return tile;
        }
        finally
        {
            lock (_flightLock)
            {
                if (_flights.TryGetValue(key, out var current) && current == flight)
                {
                    _flights.Remove(key);
                }
            }
        }
    }

    private void Store(CachedTile tile)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(tile.Key, out var existing))
            {
                _cacheLru.Remove(existing);
            }

            var node = new LinkedListNode<CachedTile>(tile);
            _cacheLru.AddFirst(node);
            _cache[tile.Key] = node;

            while (_cache.Count > MaxCachedTiles && _cacheLru.Last is { } lru)
            {
                _cacheLru.RemoveLast();
                _cache.Remove(lru.Value.Key);
            }
        }
    }

    private static string ComputeETag(byte[] png)
    {
#pragma warning disable CA5350 // Do Not Use Weak Cryptographic Algorithms - ok for etag
        byte[] hash = SHA1.HashData(png);
#pragma warning restore CA5350
        return $"\"{WebEncoders.Base64UrlEncode(hash)}\"";
    }

    private static long ToCacheKey(int tileX, int tileY)
        => unchecked((long)tileX | ((long)tileY << 32));
}
