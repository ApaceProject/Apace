using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Apace.ApiServer.Types.Buildplates;
using Apace.ApiServer.Utils;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.ApiServer.Services;

public enum FriendRowKind
{
    FriendSession,
    InviteIn,
    Friend,
    InviteOut,
    Player,
}

public sealed record FriendRow(string Id, FriendRowKind Kind, string TargetId, string DisplayName, string Title, FriendSession? Session);

public enum RowActionKind
{
    Done,
    Join,
    NotFound,
    RateLimited,
}

public sealed record RowActionResult(RowActionKind Kind, InstanceInfo? Instance = null);

public sealed class FriendRows
{
    public const string IdPrefix = "f1f1f1f1-f1f1-";
    public const string OwnPlateTitle = "Your buildplate";
    public const int MaxPlayerRows = 30;

    private const long RemoveConfirmWindowMs = 30_000;

    private readonly FriendsService _friends;
    private readonly byte[] _secret;
    private readonly Func<long> _clock;
    private readonly Func<string, bool> _allowInvite;
    private readonly ConcurrentDictionary<string, long> _pendingRemovals = [];

    public FriendRows(FriendsService friends, byte[]? secret = null, Func<long>? clock = null, Func<string, bool>? allowInvite = null)
    {
        _friends = friends;
        _secret = secret ?? RandomNumberGenerator.GetBytes(32);
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _allowInvite = allowInvite ?? (_ => true);
    }

    public static bool IsRowId(string? id)
        => id is { Length: 36 } && id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<FriendRow>> ListAsync(string viewerId, CancellationToken cancellationToken = default)
    {
        FriendsOverview overview = await _friends.GetOverviewAsync(viewerId, cancellationToken);
        IReadOnlyList<PlayerName> players = await _friends.FindActivePlayersAsync(viewerId, MaxPlayerRows, cancellationToken);
        long now = _clock();
        List<FriendRow> rows = [];

        foreach (FriendInfo friend in overview.Friends)
        {
            foreach (FriendSession session in friend.Sessions)
            {
                string what = session.Kind == FriendSessionKind.Adventure ? "in an adventure" : "playing now";
                rows.Add(Row(viewerId, FriendRowKind.FriendSession, friend.PlayerId, friend.DisplayName, $"{friend.DisplayName} · {what}: tap Play to join", session));
            }
        }

        foreach (FriendRequestInfo request in overview.Incoming)
        {
            rows.Add(Row(viewerId, FriendRowKind.InviteIn, request.PlayerId, request.DisplayName, $"{request.DisplayName} · wants to be friends: Play = accept, Build = decline"));
        }

        foreach (FriendInfo friend in overview.Friends)
        {
            bool confirming = _pendingRemovals.TryGetValue(RemovalKey(viewerId, friend.PlayerId), out long at) && now - at <= RemoveConfirmWindowMs;
            rows.Add(Row(viewerId, FriendRowKind.Friend, friend.PlayerId, friend.DisplayName, confirming ? $"{friend.DisplayName} · tap Build again to remove" : $"{friend.DisplayName} · friend"));
        }

        foreach (FriendRequestInfo request in overview.Outgoing)
        {
            rows.Add(Row(viewerId, FriendRowKind.InviteOut, request.PlayerId, request.DisplayName, $"{request.DisplayName} · invite sent"));
        }

        foreach (PlayerName player in players)
        {
            rows.Add(Row(viewerId, FriendRowKind.Player, player.PlayerId, player.DisplayName, $"{player.DisplayName} · tap Play to add as friend"));
        }

        return rows;
    }

    public async Task<FriendRow?> FindAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
        => IsRowId(rowId)
            ? (await ListAsync(viewerId, cancellationToken)).FirstOrDefault(row => string.Equals(row.Id, rowId, StringComparison.OrdinalIgnoreCase))
            : null;

    public async Task<RowActionResult> PlayAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
    {
        FriendRow? row = await FindAsync(viewerId, rowId, cancellationToken);
        if (row is null)
        {
            return new RowActionResult(RowActionKind.NotFound);
        }

        switch (row.Kind)
        {
            case FriendRowKind.FriendSession:
                return await JoinAsync(viewerId, row, cancellationToken);
            case FriendRowKind.InviteIn:
                return Done(await _friends.AcceptAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.Player:
                if (!_allowInvite(viewerId))
                {
                    return new RowActionResult(RowActionKind.RateLimited);
                }

                return Done(await _friends.SendRequestAsync(viewerId, row.TargetId, cancellationToken));
            default:
                return new RowActionResult(RowActionKind.Done);
        }
    }

    public async Task<RowActionResult> TapBuildAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
    {
        FriendRow? row = await FindAsync(viewerId, rowId, cancellationToken);
        if (row is null)
        {
            return new RowActionResult(RowActionKind.NotFound);
        }

        switch (row.Kind)
        {
            case FriendRowKind.FriendSession:
                return await JoinAsync(viewerId, row, cancellationToken);
            case FriendRowKind.InviteIn:
                return Done(await _friends.DeclineAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.InviteOut:
                return Done(await _friends.CancelAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.Friend:
                string key = RemovalKey(viewerId, row.TargetId);
                long now = _clock();
                if (_pendingRemovals.TryGetValue(key, out long at) && now - at <= RemoveConfirmWindowMs)
                {
                    _pendingRemovals.TryRemove(key, out _);
                    return Done(await _friends.RemoveAsync(viewerId, row.TargetId, cancellationToken));
                }

                _pendingRemovals[key] = now;
                return new RowActionResult(RowActionKind.Done);
            default:
                return new RowActionResult(RowActionKind.Done);
        }
    }

    private async Task<RowActionResult> JoinAsync(string viewerId, FriendRow row, CancellationToken cancellationToken)
    {
        InstanceInfo? instance = await _friends.ResolveJoinTargetAsync(viewerId, row.TargetId, row.Session?.InstanceId, cancellationToken);
        return instance is null ? new RowActionResult(RowActionKind.NotFound) : new RowActionResult(RowActionKind.Join, instance);
    }

    private static RowActionResult Done(FriendOutcome outcome)
        => new(outcome is FriendOutcome.NoSuchPlayer or FriendOutcome.NoSuchRequest or FriendOutcome.Blocked ? RowActionKind.NotFound : RowActionKind.Done);

    private static string RemovalKey(string viewerId, string targetId)
        => $"{viewerId}|{targetId}";

    private FriendRow Row(string viewerId, FriendRowKind kind, string targetId, string displayName, string title, FriendSession? session = null)
        => new(RowId(viewerId, kind, targetId, session?.InstanceId), kind, targetId, displayName, title, session);

    private string RowId(string viewerId, FriendRowKind kind, string targetId, string? instanceId)
    {
        byte[] hash = HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes($"{viewerId}|{kind}|{targetId}|{instanceId}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[0] = bytes[1] = bytes[2] = bytes[3] = bytes[4] = bytes[5] = 0xf1;
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes, bigEndian: true).ToString();
    }

    internal static OwnedBuildplate ToOwnedBuildplate(FriendRow row, int order, string model, long lastUpdated)
        => new(
            row.Id,
            row.Title,
            new Dimension(8, 8),
            new Offset(0, 0, 0),
            33,
            OwnedBuildplate.TypeE.SURVIVAL,
            SurfaceOrientation.HORIZONTAL,
            model,
            order,
            false,
            0,
            false,
            TimeFormatter.FormatTime(lastUpdated),
            0,
            "");
}
