using Apace.ApiServer.Utils;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.ApiServer.Services;

public enum FriendSessionKind
{
    Buildplate,
    Adventure,
}

public sealed record PlayerSession(string PlayerId, InstanceInfo Instance);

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

    internal static List<PlayerSession> Collect(IEnumerable<InstanceInfo> instances, IReadOnlyCollection<string> playerIds, Func<string, string, bool> isConnected, Func<InstanceInfo, bool>? isPrivate = null)
    {
        var wanted = playerIds as ISet<string> ?? new HashSet<string>(playerIds);
        return [.. instances
            .Where(instance => IsJoinable(instance) && !(isPrivate?.Invoke(instance) ?? false) && instance.PlayerId is not null && wanted.Contains(instance.PlayerId) && isConnected(instance.InstanceId, instance.PlayerId))
            .Select(instance => new PlayerSession(instance.PlayerId!, instance))];
    }

    public static IEnumerable<PlayerSession> Order(IEnumerable<PlayerSession> sessions)
        => sessions
            .OrderByDescending(session => session.Instance.Ready)
            .ThenBy(session => KindOf(session.Instance.Type) == FriendSessionKind.Adventure ? 0 : 1)
            .ThenBy(session => session.Instance.InstanceId, StringComparer.Ordinal);
}
