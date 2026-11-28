using Apace.Buildplate.Connector.Model;

namespace Apace.ApiServer.Utils;

internal sealed class AdventureExperienceTotals
{
    public const int MaxKillExperiencePerInstance = 1500;

    private readonly Dictionary<(string InstanceId, string PlayerId), Entry> _entries = [];

    public AdventureExperienceMessage? Record(string instanceId, string playerId, int points, bool fromKills)
    {
        if (points <= 0)
        {
            return null;
        }

        lock (_entries)
        {
            Entry entry = GetEntry(instanceId, playerId);
            entry.Total += points;
            if (fromKills)
            {
                entry.Kills += points;
            }

            return new AdventureExperienceMessage(instanceId, playerId, points, entry.Total);
        }
    }

    public AdventureExperienceMessage? Announcement(string instanceId, string playerId)
    {
        lock (_entries)
        {
            int total = _entries.TryGetValue(Key(instanceId, playerId), out Entry? entry) ? entry.Total : 0;
            return total > 0 ? new AdventureExperienceMessage(instanceId, playerId, 0, total) : null;
        }
    }

    public int ReserveKillExperience(string instanceId, string playerId, int requested)
    {
        lock (_entries)
        {
            Entry entry = GetEntry(instanceId, playerId);
            int granted = Math.Clamp(requested, 0, Math.Max(0, MaxKillExperiencePerInstance - entry.Kills - entry.Reserved));
            entry.Reserved += granted;
            return granted;
        }
    }

    public AdventureExperienceMessage? SettleKillExperience(string instanceId, string playerId, int reserved, int awarded)
    {
        lock (_entries)
        {
            Entry entry = GetEntry(instanceId, playerId);
            entry.Reserved = Math.Max(0, entry.Reserved - reserved);
        }

        return Record(instanceId, playerId, awarded, true);
    }

    public int RemainingKillExperience(string instanceId, string playerId)
    {
        lock (_entries)
        {
            return _entries.TryGetValue(Key(instanceId, playerId), out Entry? entry) ? Math.Max(0, MaxKillExperiencePerInstance - entry.Kills - entry.Reserved) : MaxKillExperiencePerInstance;
        }
    }

    public int Get(string instanceId, string playerId)
    {
        lock (_entries)
        {
            return _entries.TryGetValue(Key(instanceId, playerId), out Entry? entry) ? entry.Total : 0;
        }
    }

    public void CloseInstance(string instanceId)
    {
        lock (_entries)
        {
            foreach (var key in _entries.Keys.Where(key => key.InstanceId == instanceId).ToArray())
            {
                _entries.Remove(key);
            }
        }
    }

    private Entry GetEntry(string instanceId, string playerId)
    {
        var key = Key(instanceId, playerId);
        if (!_entries.TryGetValue(key, out Entry? entry))
        {
            entry = new Entry();
            _entries[key] = entry;
        }

        return entry;
    }

    private static (string InstanceId, string PlayerId) Key(string instanceId, string playerId)
        => (instanceId, playerId.ToLowerInvariant());

    private sealed class Entry
    {
        public int Total { get; set; }
        public int Kills { get; set; }
        public int Reserved { get; set; }
    }
}
