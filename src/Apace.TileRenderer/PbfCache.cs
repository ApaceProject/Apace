using Serilog;

namespace Apace.TileRenderer;

/// <summary>
/// Caches raw vector tile responses by z/x/y: a small in-memory LRU in front of an optional
/// on-disk store that survives restarts. Concurrent requests for the same tile share one fetch.
/// </summary>
internal sealed class PbfCache
{
    private readonly string? _directory;
    private readonly int _maxMemoryEntries;
    private readonly long _maxDiskBytes;

    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, byte[]>>> _memory = new();
    private readonly LinkedList<KeyValuePair<string, byte[]>> _memoryLru = new(); // first = most recently used
    private readonly Dictionary<string, Task<byte[]>> _fetches = new();

    private long _diskBytes;

    public PbfCache(string? directory, int maxMemoryEntries = 64, long maxDiskBytes = 1024L * 1024 * 1024)
    {
        _directory = directory;
        _maxMemoryEntries = Math.Max(1, maxMemoryEntries);
        _maxDiskBytes = maxDiskBytes;

        if (_directory is not null)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                _diskBytes = Directory.EnumerateFiles(_directory, "*.pbf", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
                Log.Information("Tile cache at {Directory} holds {Megabytes:F1} MB", _directory, _diskBytes / 1048576.0);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Tile cache directory {Directory} is not usable, caching in memory only", _directory);
                _directory = null;
            }
        }
    }

    public async Task<byte[]> GetOrFetchAsync(int zoom, int tileX, int tileY, Func<Task<byte[]>> fetch, CancellationToken cancellationToken)
    {
        string key = $"{zoom}/{tileX}/{tileY}";

        Task<byte[]> task;
        lock (_lock)
        {
            if (_memory.TryGetValue(key, out var node))
            {
                _memoryLru.Remove(node);
                _memoryLru.AddFirst(node);
                return node.Value.Value;
            }

            if (!_fetches.TryGetValue(key, out task!))
            {
                task = Task.Run(() => LoadAsync(key, fetch));
                _fetches[key] = task;
            }
        }

        return await task.WaitAsync(cancellationToken);
    }

    public void Invalidate(int zoom, int tileX, int tileY)
    {
        string key = $"{zoom}/{tileX}/{tileY}";
        lock (_lock)
        {
            if (_memory.Remove(key, out var node))
            {
                _memoryLru.Remove(node);
            }
        }

        if (_directory is not null)
        {
            try
            {
                string path = PathFor(key);
                long length = new FileInfo(path).Length;
                File.Delete(path);
                Interlocked.Add(ref _diskBytes, -length);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private async Task<byte[]> LoadAsync(string key, Func<Task<byte[]>> fetch)
    {
        try
        {
            byte[]? data = ReadFromDisk(key);
            if (data is null)
            {
                data = await fetch();
                WriteToDisk(key, data);
            }

            lock (_lock)
            {
                AddToMemory(key, data);
            }

            return data;
        }
        finally
        {
            lock (_lock)
            {
                _fetches.Remove(key);
            }
        }
    }

    private void AddToMemory(string key, byte[] data)
    {
        if (_memory.Remove(key, out var existing))
        {
            _memoryLru.Remove(existing);
        }

        var node = new LinkedListNode<KeyValuePair<string, byte[]>>(new(key, data));
        _memoryLru.AddFirst(node);
        _memory[key] = node;

        while (_memory.Count > _maxMemoryEntries && _memoryLru.Last is { } last)
        {
            _memoryLru.RemoveLast();
            _memory.Remove(last.Value.Key);
        }
    }

    private string PathFor(string key)
        => Path.Combine(_directory!, key.Replace('/', Path.DirectorySeparatorChar) + ".pbf");

    private byte[]? ReadFromDisk(string key)
    {
        if (_directory is null)
        {
            return null;
        }

        try
        {
            string path = PathFor(key);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Could not read cached tile {Key}", key);
            return null;
        }
    }

    private void WriteToDisk(string key, byte[] data)
    {
        if (_directory is null)
        {
            return;
        }

        try
        {
            string path = PathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, overwrite: true);

            if (Interlocked.Add(ref _diskBytes, data.Length) > _maxDiskBytes)
            {
                TrimDisk();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Could not store tile {Key} in the cache", key);
        }
    }

    // Removes the least recently written files until the store is back under 90% of its budget.
    private void TrimDisk()
    {
        try
        {
            var files = new DirectoryInfo(_directory!).EnumerateFiles("*.pbf", SearchOption.AllDirectories).OrderBy(file => file.LastWriteTimeUtc).ToList();
            long total = files.Sum(file => file.Length);
            long target = _maxDiskBytes / 10 * 9;

            foreach (var file in files)
            {
                if (total <= target)
                {
                    break;
                }

                total -= file.Length;
                file.Delete();
            }

            Interlocked.Exchange(ref _diskBytes, total);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Could not trim the tile cache");
        }
    }
}
