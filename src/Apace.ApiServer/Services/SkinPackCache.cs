using ILogger = Serilog.ILogger;

namespace Apace.ApiServer.Services;

public sealed class SkinPackCache
{
    private const string PartSuffix = ".part";
    private const string EvictingSuffix = ".evicting";

    private readonly string _directory;
    private readonly ILogger _logger;
    private readonly Func<DateTime> _utcNow;
    private readonly object _pinLock = new();
    private readonly object _trimLock = new();
    private readonly SemaphoreSlim _enforceGate = new(1, 1);
    private readonly Dictionary<string, int> _pins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastUse = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SemaphoreSlim> _gates = new(StringComparer.OrdinalIgnoreCase);
    private Task _trim = Task.CompletedTask;
    private bool _trimRunning;
    private bool _trimAgain;
    private (Func<string, bool> IsEvictable, Func<string, Task<bool>>? CanRefetch) _trimArgs;
    private bool _stuckWarned;

    public SkinPackCache(string directory, long budgetBytes, ILogger logger, Func<DateTime>? utcNow = null)
    {
        _directory = directory;
        BudgetBytes = budgetBytes;
        _logger = logger;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Byte budget for the directory; 0 or less disables eviction.</summary>
    public long BudgetBytes { get; }

    public string PathFor(string offerId) => Path.Combine(_directory, $"{NormalizeId(offerId, lower: false)}.zip");

    /// <summary>
    /// Pins a pack against eviction. With <paramref name="touch"/> it also counts as just used.
    /// </summary>
    public IDisposable Lease(string packId, bool touch = true)
    {
        string id = NormalizeId(packId);
        lock (_pinLock)
        {
            _pins[id] = _pins.GetValueOrDefault(id) + 1;
            if (touch)
            {
                _lastUse[id] = _utcNow();
            }
        }

        if (touch)
        {
            TouchFile(packId);
        }

        return new Pin(this, id);
    }

    /// <summary>Returns once the pack is on disk, fetching it when missing; a finished download schedules a trim.</summary>
    public async Task<bool> EnsureAsync(string offerId, Func<string, Task<bool>> fetch, Func<string, bool> isEvictable, Func<string, Task<bool>>? canRefetch, bool allowEviction, CancellationToken cancellationToken)
    {
        string path = PathFor(offerId);
        using (Lease(offerId, touch: allowEviction))
        {
            var gate = GetGate(NormalizeId(offerId));
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (FileExistsNonEmpty(path))
                {
                    return true;
                }

                Directory.CreateDirectory(_directory);
                bool fetched;
                try
                {
                    fetched = await fetch(path).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    DeleteQuietly(path + PartSuffix);
                    throw;
                }

                if (!fetched)
                {
                    DeleteQuietly(path + PartSuffix);
                    return false;
                }

                if (allowEviction)
                {
                    lock (_pinLock)
                    {
                        _lastUse[NormalizeId(offerId)] = _utcNow();
                    }

                    TouchFile(offerId);
                }
                else
                {
                    SetFileTime(path, _utcNow().AddDays(-30));
                }
            }
            finally
            {
                gate.Release();
            }
        }

        if (allowEviction)
        {
            ScheduleTrim(isEvictable, canRefetch);
        }

        return true;
    }

    /// <summary>Completes once the background trim has caught up.</summary>
    public Task WhenTrimmedAsync()
    {
        lock (_trimLock)
        {
            return _trim;
        }
    }

    /// <summary>Total bytes of everything in the directory, partial downloads included.</summary>
    public long UsedBytes()
    {
        var directory = new DirectoryInfo(_directory);
        return directory.Exists ? directory.EnumerateFiles().Sum(file => file.Length) : 0;
    }

    /// <summary>True while the directory is below 90 % of the budget (always with no budget).</summary>
    public bool HasRoom() => BudgetBytes <= 0 || UsedBytes() < BudgetBytes / 10 * 9;

    /// <summary>Removes least recently used evictable, unpinned packs until the directory fits the budget.</summary>
    public async Task<int> EnforceAsync(Func<string, bool> isEvictable, Func<string, Task<bool>>? canRefetch = null)
    {
        await _enforceGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var directory = new DirectoryInfo(_directory);
            if (!directory.Exists)
            {
                return 0;
            }

            SweepLeftovers(directory, isEvictable);
            if (BudgetBytes <= 0)
            {
                return 0;
            }

            List<FileInfo> files = [.. directory.EnumerateFiles()];
            long total = files.Sum(file => file.Length);
            if (total <= BudgetBytes)
            {
                _stuckWarned = false;
                return 0;
            }

            long before = total;
            int removed = 0;
            var candidates = files
                .Where(file => file.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                .Select(file => (File: file, Id: NormalizeId(Path.GetFileNameWithoutExtension(file.Name)), Length: file.Length))
                .Where(entry => isEvictable(entry.Id))
                .OrderBy(entry => LastUse(entry.Id, entry.File))
                .ToList();

            foreach (var (file, id, length) in candidates)
            {
                if (total <= BudgetBytes)
                {
                    break;
                }

                if (IsPinned(id))
                {
                    continue;
                }

                if (canRefetch is not null && !await canRefetch(id).ConfigureAwait(false))
                {
                    continue;
                }

                string? doomed = Retire(file.FullName, id);
                if (doomed is null)
                {
                    continue;
                }

                total -= length;
                removed++;
                DeleteQuietly(doomed);
            }

            if (removed > 0)
            {
                _logger.Information("Skin pack cache over budget ({Used} MB of {Budget} MB): evicted {Count} least recently used pack(s), freed {Freed} MB, {Left} MB left",
                    before / (1024 * 1024), BudgetBytes / (1024 * 1024), removed, (before - total) / (1024 * 1024), total / (1024 * 1024));
            }

            if (total > BudgetBytes)
            {
                if (!_stuckWarned)
                {
                    _stuckWarned = true;
                    _logger.Warning("Skin pack cache cannot get under budget ({Left} MB of {Budget} MB): the rest is pinned or cannot be fetched again", total / (1024 * 1024), BudgetBytes / (1024 * 1024));
                }
            }
            else
            {
                _stuckWarned = false;
            }

            return removed;
        }
        finally
        {
            _enforceGate.Release();
        }
    }

    private void ScheduleTrim(Func<string, bool> isEvictable, Func<string, Task<bool>>? canRefetch)
    {
        if (BudgetBytes <= 0)
        {
            return;
        }

        lock (_trimLock)
        {
            _trimArgs = (isEvictable, canRefetch);
            if (_trimRunning)
            {
                _trimAgain = true;
                return;
            }

            _trimRunning = true;
            _trim = Task.Run(TrimLoopAsync);
        }
    }

    private async Task TrimLoopAsync()
    {
        while (true)
        {
            (Func<string, bool> isEvictable, Func<string, Task<bool>>? canRefetch) args;
            lock (_trimLock)
            {
                _trimAgain = false;
                args = _trimArgs;
            }

            try
            {
                await EnforceAsync(args.isEvictable, args.canRefetch).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Skin pack cache trim failed");
            }

            lock (_trimLock)
            {
                if (!_trimAgain)
                {
                    _trimRunning = false;
                    return;
                }
            }
        }
    }

    private void SweepLeftovers(DirectoryInfo directory, Func<string, bool> isEvictable)
    {
        foreach (FileInfo file in directory.EnumerateFiles().ToList())
        {
            string stem = file.Name;
            bool leftover = false;
            while (true)
            {
                if (stem.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    stem = stem[..^PartSuffix.Length];
                }
                else if (stem.EndsWith(EvictingSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    stem = stem[..^EvictingSuffix.Length];
                }
                else
                {
                    break;
                }

                leftover = true;
            }

            if (!leftover || !stem.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string id = NormalizeId(stem);
            if (!isEvictable(id))
            {
                continue;
            }

            string? doomed = Retire(file.FullName, id);
            if (doomed is not null)
            {
                DeleteQuietly(doomed);
            }
        }
    }

    private string? Retire(string path, string id)
    {
        lock (_pinLock)
        {
            if (_pins.ContainsKey(id))
            {
                return null;
            }

            string doomed = path.EndsWith(EvictingSuffix, StringComparison.OrdinalIgnoreCase) ? path : path + EvictingSuffix;
            try
            {
                if (!string.Equals(doomed, path, StringComparison.Ordinal))
                {
                    File.Move(path, doomed, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Skin pack {Pack} could not be evicted from the cache", id);
                return null;
            }

            _lastUse.Remove(id);
            return doomed;
        }
    }

    private bool IsPinned(string id)
    {
        lock (_pinLock)
        {
            return _pins.ContainsKey(id);
        }
    }

    private DateTime LastUse(string id, FileInfo file)
    {
        lock (_pinLock)
        {
            if (_lastUse.TryGetValue(id, out DateTime used))
            {
                return used;
            }
        }

        return file.LastWriteTimeUtc;
    }

    private void TouchFile(string packId)
        => SetFileTime(PathFor(packId), _utcNow());

    private static void SetFileTime(string path, DateTime utc)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetLastWriteTimeUtc(path, utc);
            }
        }
        catch (Exception)
        {
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }

    private SemaphoreSlim GetGate(string id)
    {
        lock (_pinLock)
        {
            if (!_gates.TryGetValue(id, out var gate))
            {
                gate = new SemaphoreSlim(1, 1);
                _gates[id] = gate;
            }

            return gate;
        }
    }

    private void Release(string id)
    {
        lock (_pinLock)
        {
            int count = _pins.GetValueOrDefault(id) - 1;
            if (count <= 0)
            {
                _pins.Remove(id);
            }
            else
            {
                _pins[id] = count;
            }
        }
    }

    private static string NormalizeId(string packId, bool lower = true)
    {
        string id = packId.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? packId[..^4] : packId;
        return lower ? id.ToLowerInvariant() : id;
    }

    private static bool FileExistsNonEmpty(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length > 0;
    }

    private sealed class Pin(SkinPackCache cache, string id) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                cache.Release(id);
            }
        }
    }
}

/// <summary>A read stream that keeps its pack pinned until it is disposed.</summary>
public sealed class PinnedFileStream(string path, IDisposable? pin) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true)
{
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            pin?.Dispose();
        }
    }
}
