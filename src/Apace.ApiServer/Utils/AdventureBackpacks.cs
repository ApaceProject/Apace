using Apace.DB.Models.Common;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

internal sealed class AdventureBackpacks
{
    private readonly Dictionary<(string InstanceId, string PlayerId), Backpack> _backpacks = [];
    private readonly Dictionary<(string InstanceId, string PlayerId), Marks> _marks = [];
    private readonly long _marksExpiryMillis;
    private readonly Func<long> _clock;

    public AdventureBackpacks()
        : this(TimeSpan.FromHours(2), () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
    {
    }

    public AdventureBackpacks(TimeSpan marksExpiry, Func<long> clock)
    {
        _marksExpiryMillis = (long)marksExpiry.TotalMilliseconds;
        _clock = clock;
    }

    public void Open(string instanceId, string playerId, Hotbar hotbar)
    {
        Marks marks;
        lock (_backpacks)
        {
            marks = GetMarks(instanceId, playerId);
        }

        var backpack = new Backpack(marks);
        foreach (Hotbar.Item? item in hotbar.Items)
        {
            if (item is not null && item.Count > 0)
            {
                backpack.Add(item.Uuid, item.Count, item.InstanceId);
            }
        }

        lock (_backpacks)
        {
            if (_backpacks.TryGetValue((instanceId, playerId), out Backpack? existing) && existing.Dead)
            {
                _backpacks[(instanceId, playerId)] = backpack;
            }
            else
            {
                _backpacks.TryAdd((instanceId, playerId), backpack);
            }
        }
    }

    public void Close(string instanceId, string playerId)
    {
        lock (_backpacks)
        {
            _backpacks.Remove((instanceId, playerId));
        }
    }

    public void CloseInstance(string instanceId)
    {
        lock (_backpacks)
        {
            foreach (var key in _backpacks.Keys.Where(key => key.InstanceId == instanceId).ToArray())
            {
                _backpacks.Remove(key);
            }

            foreach (var key in _marks.Keys.Where(key => key.InstanceId == instanceId).ToArray())
            {
                _marks.Remove(key);
            }
        }
    }

    public string? FindInstanceId(string playerId)
    {
        lock (_backpacks)
        {
            return _backpacks.Keys
                .Where(key => string.Equals(key.PlayerId, playerId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(key => _marks.TryGetValue(key, out Marks? marks) ? marks.LastUsed : 0)
                .Select(key => key.InstanceId)
                .FirstOrDefault();
        }
    }

    public int Add(string instanceId, string playerId, string itemId, int count, string? itemInstanceId)
    {
        lock (_backpacks)
        {
            if (!_backpacks.TryGetValue((instanceId, playerId), out Backpack? backpack))
            {
                return 0;
            }

            if (_marks.TryGetValue((instanceId, playerId), out Marks? marks))
            {
                marks.LastUsed = _clock();
            }

            return backpack.Add(itemId, count, itemInstanceId);
        }
    }

    private Marks GetMarks(string instanceId, string playerId)
    {
        long now = _clock();
        foreach (var entry in _marks.Where(entry => now - entry.Value.LastUsed >= _marksExpiryMillis && !_backpacks.ContainsKey(entry.Key)).ToArray())
        {
            _marks.Remove(entry.Key);
        }

        if (!_marks.TryGetValue((instanceId, playerId), out Marks? marks))
        {
            marks = new Marks();
            _marks[(instanceId, playerId)] = marks;
        }

        marks.LastUsed = now;
        return marks;
    }

    private sealed class Marks
    {
        public Dictionary<string, int> HighestCounts { get; } = [];
        public Dictionary<string, HashSet<string>> SeenInstances { get; } = [];
        public long LastUsed { get; set; }
    }

    public void Remove(string instanceId, string playerId, string itemId, int count, string? itemInstanceId)
    {
        lock (_backpacks)
        {
            if (_backpacks.TryGetValue((instanceId, playerId), out Backpack? backpack))
            {
                backpack.Remove(itemId, count, itemInstanceId);
            }
        }
    }

    public Inventory? GetContents(string instanceId, string playerId, Inventory inventory)
    {
        lock (_backpacks)
        {
            return _backpacks.TryGetValue((instanceId, playerId), out Backpack? backpack) ? backpack.LimitTo(inventory) : null;
        }
    }

    public Inventory? TakeOnDeath(string instanceId, string playerId, Inventory inventory)
    {
        lock (_backpacks)
        {
            if (!_backpacks.TryGetValue((instanceId, playerId), out Backpack? backpack))
            {
                return null;
            }

            Inventory contents = backpack.LimitTo(inventory);
            backpack.Empty();
            backpack.Dead = true;
            return contents;
        }
    }

    public bool IsDead(string instanceId, string playerId)
    {
        lock (_backpacks)
        {
            return _backpacks.TryGetValue((instanceId, playerId), out Backpack? backpack) && backpack.Dead;
        }
    }

    private sealed class Backpack(Marks marks)
    {
        private readonly Dictionary<string, int> _counts = [];
        private readonly Dictionary<string, HashSet<string>> _instances = [];
        private readonly Dictionary<string, int> _highestCounts = marks.HighestCounts;
        private readonly Dictionary<string, HashSet<string>> _seenInstances = marks.SeenInstances;

        public bool Dead { get; set; }

        public void Empty()
        {
            _counts.Clear();
            _instances.Clear();
        }

        public int Add(string itemId, int count, string? itemInstanceId)
        {
            if (itemInstanceId is not null)
            {
                if (!_instances.TryGetValue(itemId, out HashSet<string>? instances))
                {
                    instances = [];
                    _instances[itemId] = instances;
                }

                instances.Add(itemInstanceId);

                if (!_seenInstances.TryGetValue(itemId, out HashSet<string>? seen))
                {
                    seen = [];
                    _seenInstances[itemId] = seen;
                }

                return seen.Add(itemInstanceId) ? 1 : 0;
            }

            if (count <= 0)
            {
                return 0;
            }

            int total = _counts.GetValueOrDefault(itemId) + count;
            _counts[itemId] = total;
            int highest = _highestCounts.GetValueOrDefault(itemId);
            if (total <= highest)
            {
                return 0;
            }

            _highestCounts[itemId] = total;
            return total - highest;
        }

        public void Remove(string itemId, int count, string? itemInstanceId)
        {
            if (itemInstanceId is not null)
            {
                if (_instances.TryGetValue(itemId, out HashSet<string>? instances))
                {
                    instances.Remove(itemInstanceId);
                }
            }
            else if (_counts.TryGetValue(itemId, out int current))
            {
                _counts[itemId] = Math.Max(0, current - count);
            }
        }

        public Inventory LimitTo(Inventory inventory)
        {
            var contents = new Inventory();
            foreach (var (itemId, count) in _counts)
            {
                int owned = Math.Min(count, inventory.GetItemCount(itemId));
                if (owned > 0)
                {
                    contents.AddItems(itemId, owned);
                }
            }

            foreach (var (itemId, instanceIds) in _instances)
            {
                NonStackableItemInstance[] owned = [.. inventory.GetItemInstances(itemId).Where(instance => instanceIds.Contains(instance.InstanceId))];
                if (owned.Length > 0)
                {
                    contents.AddItems(itemId, owned);
                }
            }

            return contents;
        }
    }
}
