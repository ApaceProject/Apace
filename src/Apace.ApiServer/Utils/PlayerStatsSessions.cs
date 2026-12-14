namespace Apace.ApiServer.Utils;

internal sealed class PlayerStatsSessions
{
    private const long MaxSessionMilliseconds = 24L * 60 * 60 * 1000;

    private sealed class SessionKeyComparer : IEqualityComparer<(string InstanceId, string PlayerId)>
    {
        public bool Equals((string InstanceId, string PlayerId) x, (string InstanceId, string PlayerId) y)
            => string.Equals(x.InstanceId, y.InstanceId, StringComparison.Ordinal) && string.Equals(x.PlayerId, y.PlayerId, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string InstanceId, string PlayerId) key)
            => HashCode.Combine(StringComparer.Ordinal.GetHashCode(key.InstanceId), StringComparer.OrdinalIgnoreCase.GetHashCode(key.PlayerId));
    }

    private readonly Dictionary<(string InstanceId, string PlayerId), long> _openSessions = new(new SessionKeyComparer());
    private readonly HashSet<(string InstanceId, string PlayerId)> _countedAdventures = new(new SessionKeyComparer());

    public void Open(string instanceId, string playerId, long nowMilliseconds)
    {
        lock (_openSessions)
        {
            _openSessions[(instanceId, playerId)] = nowMilliseconds;
        }
    }

    public bool IsOpen(string instanceId, string playerId)
    {
        lock (_openSessions)
        {
            return _openSessions.ContainsKey((instanceId, playerId));
        }
    }

    public int Close(string instanceId, string playerId, long nowMilliseconds)
    {
        long started;
        lock (_openSessions)
        {
            if (!_openSessions.Remove((instanceId, playerId), out started))
            {
                return 0;
            }
        }

        long elapsed = Math.Clamp(nowMilliseconds - started, 0, MaxSessionMilliseconds);
        return (int)(elapsed / 1000);
    }

    public bool IsOccupiedOrUnvisited(string instanceId)
    {
        lock (_openSessions)
        {
            return _openSessions.Keys.Any(key => key.InstanceId == instanceId) || !_countedAdventures.Any(key => key.InstanceId == instanceId);
        }
    }

    public bool HasVisited(string instanceId, string playerId)
    {
        lock (_openSessions)
        {
            return _countedAdventures.Contains((instanceId, playerId));
        }
    }

    public bool FirstAdventureVisit(string instanceId, string playerId)
    {
        lock (_openSessions)
        {
            return _countedAdventures.Add((instanceId, playerId));
        }
    }

    public void CloseInstance(string instanceId)
    {
        lock (_openSessions)
        {
            foreach (var key in _openSessions.Keys.Where(key => key.InstanceId == instanceId).ToList())
            {
                _openSessions.Remove(key);
            }

            _countedAdventures.RemoveWhere(key => key.InstanceId == instanceId);
        }
    }

    public int Count
    {
        get
        {
            lock (_openSessions)
            {
                return _openSessions.Count + _countedAdventures.Count;
            }
        }
    }
}
