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

public sealed record FriendPlate(string Model, int Size, int Offset, int Scale);

public sealed record FriendRow(string Id, FriendRowKind Kind, string TargetId, string DisplayName, string Title, FriendSession? Session);

public enum RowActionKind
{
    Done,
    NoChange,
    Join,
    NotFound,
    RateLimited,
}

public sealed record RowActionResult(RowActionKind Kind, InstanceInfo? Instance = null);

public sealed class FriendRows
{
    public const string IdPrefix = "f1f1f1f1-f1f1-5";
    public const string OwnPlateTitle = "Your buildplate";
    public const int MaxPlayerRows = 30;
    public const int MaxScreenTitleLength = 24;

    private const long RemoveConfirmWindowMs = 30_000;
    private const long ListCacheMs = 30_000;
    private const long ResolveCacheMs = 10 * 60_000;
    private const int MaxCachedViewers = 1000;

    private sealed record CacheEntry(long At, IReadOnlyList<FriendRow> Rows, bool Stale = false);

    private readonly FriendsService _friends;
    private readonly byte[] _secret;
    private readonly Func<long> _clock;
    private readonly Func<string, bool> _allowInvite;
    private readonly Func<string, bool> _allowAction;
    private readonly bool _screens;
    private readonly ConcurrentDictionary<string, long> _pendingRemovals = [];
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = [];
    private readonly ConcurrentDictionary<string, int> _generations = [];

    public FriendRows(FriendsService friends, byte[]? secret = null, Func<long>? clock = null, Func<string, bool>? allowInvite = null, Func<string, bool>? allowAction = null, bool screens = false)
    {
        _screens = screens;
        _friends = friends;
        _secret = secret ?? RandomNumberGenerator.GetBytes(32);
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _allowInvite = allowInvite ?? (_ => true);
        _allowAction = allowAction ?? (_ => true);
    }

    public static bool IsRowId(string? id)
        => id is { Length: 36 } && id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<FriendRow>> ListAsync(string viewerId, CancellationToken cancellationToken = default)
    {
        long now = _clock();
        if (_cache.TryGetValue(viewerId, out CacheEntry? cached) && !cached.Stale && now - cached.At < ListCacheMs)
        {
            return cached.Rows;
        }

        int generation = _generations.GetValueOrDefault(viewerId);
        IReadOnlyList<FriendRow> rows = await BuildRowsAsync(viewerId, now, cancellationToken);
        if (_cache.Count >= MaxCachedViewers)
        {
            foreach (var stale in _cache.Where(entry => now - entry.Value.At > ResolveCacheMs).ToList())
            {
                _cache.TryRemove(stale.Key, out _);
            }
        }

        _cache[viewerId] = new CacheEntry(now, rows, _generations.GetValueOrDefault(viewerId) != generation);
        return rows;
    }

    public async Task<IReadOnlyList<FriendRow>> ListPageAsync(string viewerId, CancellationToken cancellationToken = default)
        => PageRows(await ListAsync(viewerId, cancellationToken));

    public async Task<IReadOnlyList<FriendRow>> ListOnlineAsync(string viewerId, CancellationToken cancellationToken = default)
        => OnlineRows(await ListAsync(viewerId, cancellationToken));

    internal static IReadOnlyList<FriendRow> PageRows(IEnumerable<FriendRow> rows)
        => [.. rows.Where(row => row.Kind != FriendRowKind.FriendSession)];

    internal static IReadOnlyList<FriendRow> OnlineRows(IEnumerable<FriendRow> rows)
        => [.. rows.Where(row => row.Kind == FriendRowKind.FriendSession)];

    public async Task<RowActionResult> PlayAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
    {
        if (!_allowAction(viewerId))
        {
            return new RowActionResult(RowActionKind.RateLimited);
        }

        FriendRow? row = Find(viewerId, rowId);
        if (row is null)
        {
            return new RowActionResult(RowActionKind.NotFound);
        }

        switch (row.Kind)
        {
            case FriendRowKind.FriendSession:
                return await JoinAsync(viewerId, row, cancellationToken);
            case FriendRowKind.InviteIn:
                return await DoneAsync(viewerId, row, _friends.AcceptAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.Player:
                if (!_allowInvite(viewerId))
                {
                    return new RowActionResult(RowActionKind.RateLimited);
                }

                return await DoneAsync(viewerId, row, _friends.SendRequestAsync(viewerId, row.TargetId, cancellationToken));
            default:
                return new RowActionResult(RowActionKind.NoChange);
        }
    }

    public async Task<RowActionResult> TapBuildAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
    {
        if (!_allowAction(viewerId))
        {
            return new RowActionResult(RowActionKind.RateLimited);
        }

        FriendRow? row = Find(viewerId, rowId);
        if (row is null)
        {
            return new RowActionResult(RowActionKind.NotFound);
        }

        switch (row.Kind)
        {
            case FriendRowKind.FriendSession:
                return await JoinAsync(viewerId, row, cancellationToken);
            case FriendRowKind.InviteIn:
                return await DoneAsync(viewerId, row, _friends.DeclineAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.InviteOut:
                return await DoneAsync(viewerId, row, _friends.CancelAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.Friend when _screens:
                return await DoneAsync(viewerId, row, _friends.RemoveAsync(viewerId, row.TargetId, cancellationToken));
            case FriendRowKind.Friend:
                string key = RemovalKey(viewerId, row.TargetId);
                long now = _clock();
                PruneRemovals(now);
                if (_pendingRemovals.TryGetValue(key, out long at) && now - at <= RemoveConfirmWindowMs)
                {
                    _pendingRemovals.TryRemove(key, out _);
                    return await DoneAsync(viewerId, row, _friends.RemoveAsync(viewerId, row.TargetId, cancellationToken));
                }

                _pendingRemovals[key] = now;
                Invalidate(viewerId);
                return new RowActionResult(RowActionKind.Done);
            default:
                return new RowActionResult(RowActionKind.NoChange);
        }
    }

    public async Task InvalidateFriendsOfAsync(string playerId, CancellationToken cancellationToken = default)
    {
        Invalidate(playerId);
        foreach (string friendId in await _friends.GetFriendIdsAsync(playerId, cancellationToken))
        {
            Invalidate(friendId);
        }
    }

    public async Task<InstanceInfo?> ResolveJoinAsync(string viewerId, string rowId, CancellationToken cancellationToken = default)
    {
        if (!_allowAction(viewerId))
        {
            return null;
        }

        FriendRow? row = Find(viewerId, rowId);
        return row is { Kind: FriendRowKind.FriendSession } ? (await JoinAsync(viewerId, row, cancellationToken)).Instance : null;
    }

    internal static OwnedBuildplate[] Compose(IReadOnlyList<FriendRow> rows, OwnedBuildplate[] ownedBuildplates, Func<FriendRow, string> modelOf, bool retitleOwnPlates, long now)
    {
        if (rows.Count == 0)
        {
            return ownedBuildplates;
        }

        List<OwnedBuildplate> result = [.. rows.Select((row, index) => ToOwnedBuildplate(row, retitleOwnPlates ? index : 0, modelOf(row), now))];
        result.AddRange(retitleOwnPlates
            ? ownedBuildplates.Select((plate, index) => plate with { TemplateId = OwnPlateTitle, Order = rows.Count + index })
            : ownedBuildplates);
        return [.. result];
    }

    internal static OwnedBuildplate[] ComposeScreen(IReadOnlyList<FriendRow> rows, Func<FriendRow, FriendPlate?> plateOf, long now)
        => [.. rows.Select((row, index) =>
        {
            FriendPlate? plate = plateOf(row);
            OwnedBuildplate card = ToOwnedBuildplate(row, index, plate?.Model ?? "", now - index * 1000L, IsLockedOnScreen(row.Kind));
            if (row.Kind != FriendRowKind.FriendSession)
            {
                int size = KindCode(row.Kind);
                return card with { Dimension = new Dimension(size, size) };
            }

            return plate is null
                ? card
                : card with { Dimension = new Dimension(plate.Size, plate.Size), Offset = new Offset(0, plate.Offset, 0), BlocksPerMeter = plate.Scale };
        })];

    internal static int KindCode(FriendRowKind kind)
        => kind switch
        {
            FriendRowKind.InviteIn => 1,
            FriendRowKind.Friend => 2,
            FriendRowKind.Player => 3,
            FriendRowKind.InviteOut => 4,
            _ => 8,
        };

    internal static bool IsLockedOnScreen(FriendRowKind kind)
        => kind is FriendRowKind.Friend or FriendRowKind.InviteOut;

    internal static string ScreenTitle(string displayName)
        => displayName.Length > MaxScreenTitleLength ? displayName[..MaxScreenTitleLength].TrimEnd() : displayName;

    internal static OwnedBuildplate ToOwnedBuildplate(FriendRow row, int order, string model, long lastUpdated, bool locked = false)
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
            locked,
            0,
            false,
            TimeFormatter.FormatTime(lastUpdated),
            0,
            "");

    private FriendRow? Find(string viewerId, string rowId)
        => IsRowId(rowId) && _cache.TryGetValue(viewerId, out CacheEntry? entry) && _clock() - entry.At <= ResolveCacheMs
            ? entry.Rows.FirstOrDefault(row => string.Equals(row.Id, rowId, StringComparison.OrdinalIgnoreCase))
            : null;

    private async Task<IReadOnlyList<FriendRow>> BuildRowsAsync(string viewerId, long now, CancellationToken cancellationToken)
    {
        FriendsOverview overview = await _friends.GetOverviewAsync(viewerId, cancellationToken);
        IReadOnlyList<PlayerName> players = await _friends.FindActivePlayersAsync(viewerId, MaxPlayerRows, cancellationToken);
        List<FriendRow> rows = [];

        foreach (FriendInfo friend in overview.Friends)
        {
            foreach (FriendSession session in friend.Sessions)
            {
                string what = session.Kind == FriendSessionKind.Adventure ? "in an adventure" : "playing now";
                string title = _screens
                    ? ScreenTitle(friend.DisplayName)
                    : $"{friend.DisplayName} · {what}: tap Play to join";
                rows.Add(Row(viewerId, FriendRowKind.FriendSession, friend.PlayerId, friend.DisplayName, title, session));
            }
        }

        foreach (FriendRequestInfo request in overview.Incoming)
        {
            rows.Add(Row(viewerId, FriendRowKind.InviteIn, request.PlayerId, request.DisplayName, _screens
                ? ScreenTitle(request.DisplayName)
                : $"{request.DisplayName} · wants to be friends: Play = accept, Build = decline"));
        }

        foreach (FriendInfo friend in overview.Friends)
        {
            bool confirming = !_screens && _pendingRemovals.TryGetValue(RemovalKey(viewerId, friend.PlayerId), out long at) && now - at <= RemoveConfirmWindowMs;
            rows.Add(Row(viewerId, FriendRowKind.Friend, friend.PlayerId, friend.DisplayName, _screens
                ? ScreenTitle(friend.DisplayName)
                : confirming ? $"{friend.DisplayName} · tap Build again to remove" : $"{friend.DisplayName} · friend"));
        }

        if (_screens)
        {
            AddPlayerRows(rows, viewerId, players);
            AddOutgoingRows(rows, viewerId, overview);
            return rows;
        }

        AddOutgoingRows(rows, viewerId, overview);
        AddPlayerRows(rows, viewerId, players);

        return rows;
    }

    private void AddOutgoingRows(List<FriendRow> rows, string viewerId, FriendsOverview overview)
    {
        foreach (FriendRequestInfo request in overview.Outgoing)
        {
            rows.Add(Row(viewerId, FriendRowKind.InviteOut, request.PlayerId, request.DisplayName, _screens
                ? ScreenTitle(request.DisplayName)
                : $"{request.DisplayName} · invite sent"));
        }
    }

    private void AddPlayerRows(List<FriendRow> rows, string viewerId, IReadOnlyList<PlayerName> players)
    {
        foreach (PlayerName player in players)
        {
            rows.Add(Row(viewerId, FriendRowKind.Player, player.PlayerId, player.DisplayName, _screens
                ? ScreenTitle(player.DisplayName)
                : $"{player.DisplayName} · tap Play to add as friend"));
        }
    }

    private async Task<RowActionResult> JoinAsync(string viewerId, FriendRow row, CancellationToken cancellationToken)
    {
        InstanceInfo? instance = await _friends.ResolveJoinTargetAsync(viewerId, row.TargetId, row.Session?.InstanceId, cancellationToken);
        return instance is null ? new RowActionResult(RowActionKind.NotFound) : new RowActionResult(RowActionKind.Join, instance);
    }

    private async Task<RowActionResult> DoneAsync(string viewerId, FriendRow row, Task<FriendOutcome> action)
    {
        FriendOutcome outcome = await action;
        Invalidate(viewerId);
        Invalidate(row.TargetId);
        return new RowActionResult(outcome switch
        {
            FriendOutcome.NoSuchPlayer or FriendOutcome.NoSuchRequest or FriendOutcome.Blocked => RowActionKind.NotFound,
            FriendOutcome.Ok or FriendOutcome.AutoAccepted => RowActionKind.Done,
            _ => RowActionKind.NoChange,
        });
    }

    public void Invalidate(string playerId)
    {
        _generations.AddOrUpdate(playerId, 1, (_, value) => value + 1);
        if (_cache.TryGetValue(playerId, out CacheEntry? entry))
        {
            _cache[playerId] = entry with { Stale = true };
        }
    }

    private void PruneRemovals(long now)
    {
        if (_pendingRemovals.Count < 100)
        {
            return;
        }

        foreach (var stale in _pendingRemovals.Where(entry => now - entry.Value > RemoveConfirmWindowMs).ToList())
        {
            _pendingRemovals.TryRemove(stale.Key, out _);
        }
    }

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
}
