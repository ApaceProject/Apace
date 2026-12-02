using System.Collections.Concurrent;

namespace Apace.ApiServer.Utils;

public sealed class VisitedEncounters
{
    public static readonly VisitedEncounters Shared = new();

    private readonly ConcurrentDictionary<string, long> _expiries = new(StringComparer.OrdinalIgnoreCase);

    public void Mark(string encounterId, long expiresAt)
        => _expiries.AddOrUpdate(encounterId, expiresAt, (_, existing) => long.Max(existing, expiresAt));

    public bool IsVisited(string encounterId, long currentTime)
    {
        if (!_expiries.TryGetValue(encounterId, out long expiresAt))
        {
            return false;
        }

        if (expiresAt > currentTime)
        {
            return true;
        }

        _expiries.TryRemove(new KeyValuePair<string, long>(encounterId, expiresAt));
        return false;
    }
}
