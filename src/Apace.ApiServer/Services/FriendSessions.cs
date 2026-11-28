using Apace.ApiServer.Utils;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.ApiServer.Services;

public enum FriendSessionKind
{
    Buildplate,
    Adventure,
}

public sealed record PlayerSession(string PlayerId, InstanceInfo Instance, bool IsHost, string JoinCode);

public interface IFriendSessionSource
{
    IReadOnlyList<PlayerSession> GetSessionsOf(IReadOnlyCollection<string> playerIds);
}

public static class FriendSessionRules
{
    public static bool IsJoinableType(InstanceType type)
        => type is InstanceType.BUILD or InstanceType.PLAY or InstanceType.ENCOUNTER or InstanceType.PLAYER_ADVENTURE;

    public static FriendSessionKind KindOf(InstanceType type)
        => type is InstanceType.ENCOUNTER or InstanceType.PLAYER_ADVENTURE ? FriendSessionKind.Adventure : FriendSessionKind.Buildplate;

    public static bool IsJoinable(InstanceInfo instance)
        => !instance.ShuttingDown && IsJoinableType(instance.Type);

    internal static List<(string PlayerId, InstanceInfo Instance, bool IsHost)> Collect(
        IEnumerable<InstanceInfo> instances,
        IReadOnlyDictionary<string, string> guests,
        IReadOnlyCollection<string> playerIds)
    {
        var wanted = playerIds as ISet<string> ?? new HashSet<string>(playerIds);
        List<InstanceInfo> joinable = [.. instances.Where(IsJoinable)];
        Dictionary<string, InstanceInfo> byId = joinable.ToDictionary(instance => instance.InstanceId);
        List<(string, InstanceInfo, bool)> sessions = [];

        foreach (InstanceInfo instance in joinable)
        {
            if (instance.PlayerId is not null && wanted.Contains(instance.PlayerId))
            {
                sessions.Add((instance.PlayerId, instance, true));
            }
        }

        foreach ((string playerId, string instanceId) in guests)
        {
            if (wanted.Contains(playerId) && byId.TryGetValue(instanceId, out InstanceInfo? instance) && instance.PlayerId != playerId)
            {
                sessions.Add((playerId, instance, false));
            }
        }

        return sessions;
    }

    public static IEnumerable<PlayerSession> Order(IEnumerable<PlayerSession> sessions)
        => sessions
            .OrderByDescending(session => session.IsHost)
            .ThenByDescending(session => session.Instance.Ready)
            .ThenBy(session => KindOf(session.Instance.Type) == FriendSessionKind.Adventure ? 0 : 1)
            .ThenBy(session => session.Instance.InstanceId, StringComparer.Ordinal);
}
