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
    Profile,
    RemoveFriend,
    BackToFriends,
    ConfirmRemove,
    SearchCard,
    NoResults,
    SearchLimited,
    Found,
}

public enum PageMode
{
    List,
    Profile,
    ConfirmRemove,
    Search,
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
    private const long RepeatedTapWindowMs = 1500;
    private const long ListCacheMs = 30_000;
    private const long ResolveCacheMs = 10 * 60_000;
    private const int MaxCachedViewers = 1000;

    private sealed record CacheEntry(long At, IReadOnlyList<FriendRow> Rows, bool Stale = false);

    private sealed record SearchState(string Query, IReadOnlyList<PlayerName> Found, bool Limited);

    private sealed record PageState(long At, PageMode Mode, string? TargetId, IReadOnlyList<FriendRow> Rows, string? LastTap, long LastTapAt, bool Rich, SearchState? Search);

    public const int MaxSearchRows = 10;

    private readonly FriendsService _friends;
    private readonly byte[] _secret;
    private readonly Func<long> _clock;
    private readonly Func<string, bool> _allowInvite;
    private readonly Func<string, bool> _allowAction;
    private readonly Func<string, bool> _allowSearch;
    private readonly bool _screens;
    private readonly ConcurrentDictionary<string, long> _pendingRemovals = [];
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = [];
    private readonly ConcurrentDictionary<string, int> _generations = [];
    private readonly ConcurrentDictionary<string, PageState> _pages = [];

    public FriendRows(FriendsService friends, byte[]? secret = null, Func<long>? clock = null, Func<string, bool>? allowInvite = null, Func<string, bool>? allowAction = null, bool screens = false, Func<string, bool>? allowSearch = null)
    {
        _screens = screens;
        _friends = friends;
        _secret = secret ?? RandomNumberGenerator.GetBytes(32);
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _allowInvite = allowInvite ?? (_ => true);
        _allowAction = allowAction ?? (_ => true);
        _allowSearch = allowSearch ?? (_ => true);
    }

    public static bool TryParsePageTap(string? code, out bool play, out int index)
    {
        play = false;
        index = -1;
        if (code is not { Length: 4 } || code[0] is not ('p' or 'b') || code.Skip(1).Any(c => c is < 'a' or > 'p'))
        {
            return false;
        }

        play = code[0] == 'p';
        index = (code[1] - 'a') * 256 + (code[2] - 'a') * 16 + (code[3] - 'a');
        return true;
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

    public async Task<IReadOnlyList<FriendRow>> ListPageAsync(string viewerId, CancellationToken cancellationToken = default, bool rich = false)
        => await ShowPageAsync(viewerId, PageMode.List, null, cancellationToken, rich: rich);

    public async Task<IReadOnlyList<FriendRow>> SearchPageAsync(string viewerId, string query, CancellationToken cancellationToken = default)
    {
        string fragment = NormalizeSearch(query);
        bool valid = fragment.Count(c => c != '-') >= _friends.MinSearchLength;
        bool limited = valid && !_allowSearch(viewerId);
        IReadOnlyList<PlayerName> found = limited || !valid ? [] : await _friends.SearchFragmentAsync(viewerId, fragment, MaxSearchRows, cancellationToken);
        return await ShowPageAsync(viewerId, PageMode.Search, null, cancellationToken, rich: true, search: new SearchState(fragment, found, limited));
    }

    public static string NormalizeSearch(string? query)
    {
        var text = new StringBuilder();
        foreach (char c in (query ?? "").Trim().ToLowerInvariant())
        {
            text.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-');
        }

        return text.ToString().TrimEnd('-');
    }

    public async Task<IReadOnlyList<FriendRow>> TapPageAsync(string viewerId, bool play, int index, CancellationToken cancellationToken = default)
    {
        if (!_pages.TryGetValue(viewerId, out PageState? page) || _clock() - page.At > ResolveCacheMs)
        {
            return await ShowPageAsync(viewerId, PageMode.List, null, cancellationToken, rich: page?.Rich ?? false);
        }

        string tap = $"{play}:{index}";
        FriendRow? row = index >= 0 && index < page.Rows.Count ? page.Rows[index] : null;
        bool repeated = page.LastTap == tap && _clock() - page.LastTapAt <= RepeatedTapWindowMs;
        if (row is null || repeated || (ChangesFriends(row.Kind, play) && !_allowAction(viewerId)))
        {
            return await ShowPageAsync(viewerId, page.Mode, page.TargetId, cancellationToken, page.LastTap, page.LastTapAt, page.Rich, page.Search);
        }

        (PageMode mode, string? target) = (page.Mode, page.TargetId);
        switch (row.Kind, play)
        {
            case (FriendRowKind.InviteIn, true):
                await DoneAsync(viewerId, row, _friends.AcceptAsync(viewerId, row.TargetId, cancellationToken));
                break;
            case (FriendRowKind.InviteIn, false):
                await DoneAsync(viewerId, row, _friends.DeclineAsync(viewerId, row.TargetId, cancellationToken));
                break;
            case (FriendRowKind.Player or FriendRowKind.Found, true) when _allowInvite(viewerId):
                await DoneAsync(viewerId, row, _friends.SendRequestAsync(viewerId, row.TargetId, cancellationToken));
                break;
            case (FriendRowKind.InviteOut, false):
                await DoneAsync(viewerId, row, _friends.CancelAsync(viewerId, row.TargetId, cancellationToken));
                break;
            case (FriendRowKind.Friend, true):
                (mode, target) = (PageMode.Profile, row.TargetId);
                break;
            case (FriendRowKind.RemoveFriend, false):
                (mode, target) = (PageMode.ConfirmRemove, row.TargetId);
                break;
            case (FriendRowKind.BackToFriends, true):
                (mode, target) = (PageMode.List, null);
                break;
            case (FriendRowKind.ConfirmRemove, false):
                await DoneAsync(viewerId, row, _friends.RemoveAsync(viewerId, row.TargetId, cancellationToken));
                (mode, target) = (PageMode.List, null);
                break;
            case (FriendRowKind.ConfirmRemove, true):
                (mode, target) = (PageMode.Profile, row.TargetId);
                break;
        }

        bool changed = ChangesFriends(row.Kind, play);
        return await ShowPageAsync(viewerId, mode, target, cancellationToken, changed ? tap : null, changed ? _clock() : 0, page.Rich, mode == PageMode.Search ? page.Search : null);
    }

    internal static bool ChangesFriends(FriendRowKind kind, bool play)
        => (kind, play) is (FriendRowKind.InviteIn, _) or (FriendRowKind.Player or FriendRowKind.Found, true) or (FriendRowKind.InviteOut, false) or (FriendRowKind.ConfirmRemove, false);

    private async Task<IReadOnlyList<FriendRow>> ShowPageAsync(string viewerId, PageMode mode, string? targetId, CancellationToken cancellationToken, string? tap = null, long tapAt = 0, bool rich = false, SearchState? search = null)
    {
        IReadOnlyList<FriendRow> rows = await ListAsync(viewerId, cancellationToken);
        FriendRow? friend = mode is PageMode.Profile or PageMode.ConfirmRemove ? rows.FirstOrDefault(row => row.Kind == FriendRowKind.Friend && row.TargetId == targetId) : null;
        IReadOnlyList<FriendRow> page;
        if (mode == PageMode.Search && search is not null)
        {
            targetId = null;
            page = await SearchRowsAsync(viewerId, search, cancellationToken);
        }
        else if (friend is null)
        {
            (mode, targetId, search) = (PageMode.List, null, null);
            page = rich ? [Row(viewerId, FriendRowKind.SearchCard, "", "", ""), .. PageRows(rows)] : PageRows(rows);
        }
        else
        {
            search = null;
            FriendRow Detail(FriendRowKind kind)
            {
                return Row(viewerId, kind, friend.TargetId, friend.DisplayName, friend.Title);
            }

            page = mode == PageMode.Profile
                ? [Detail(FriendRowKind.Profile), Detail(FriendRowKind.RemoveFriend), .. SessionsOf(rows, friend.TargetId).Where(_ => rich), Detail(FriendRowKind.BackToFriends)]
                : [Detail(FriendRowKind.Profile), Detail(FriendRowKind.BackToFriends), Detail(FriendRowKind.ConfirmRemove)];
        }

        long now = _clock();
        if (_pages.Count >= MaxCachedViewers)
        {
            foreach (var stale in _pages.Where(entry => now - entry.Value.At > ResolveCacheMs).ToList())
            {
                _pages.TryRemove(stale.Key, out _);
            }
        }

        _pages[viewerId] = new PageState(now, mode, targetId, page, tap, tapAt, rich, search);
        return page;
    }

    private async Task<IReadOnlyList<FriendRow>> SearchRowsAsync(string viewerId, SearchState search, CancellationToken cancellationToken)
    {
        List<FriendRow> page = [Row(viewerId, FriendRowKind.SearchCard, "", "", search.Query)];
        IReadOnlyList<PlayerName> found = [];
        if (search.Limited)
        {
            page.Add(Row(viewerId, FriendRowKind.SearchLimited, "", "", ""));
        }
        else if ((found = await _friends.RemoveBlockedAsync(viewerId, search.Found, cancellationToken)).Count == 0)
        {
            page.Add(Row(viewerId, FriendRowKind.NoResults, "", "", ""));
        }
        else
        {
            FriendsOverview overview = await _friends.GetOverviewAsync(viewerId, cancellationToken);
            foreach (PlayerName player in found)
            {
                FriendRowKind kind = overview.Friends.Any(friend => friend.PlayerId == player.PlayerId) ? FriendRowKind.Friend
                    : overview.Incoming.Any(request => request.PlayerId == player.PlayerId) ? FriendRowKind.InviteIn
                    : overview.Outgoing.Any(request => request.PlayerId == player.PlayerId) ? FriendRowKind.InviteOut
                    : FriendRowKind.Found;
                page.Add(Row(viewerId, kind, player.PlayerId, player.DisplayName, ScreenTitle(player.DisplayName)));
            }
        }

        page.Add(Row(viewerId, FriendRowKind.BackToFriends, "", "", ""));
        return page;
    }

    public async Task<IReadOnlyList<FriendRow>> ListOnlineAsync(string viewerId, CancellationToken cancellationToken = default)
        => OnlineRows(await ListAsync(viewerId, cancellationToken));

    internal static IReadOnlyList<FriendRow> PageRows(IEnumerable<FriendRow> rows)
        => [.. rows.Where(row => row.Kind != FriendRowKind.FriendSession)];

    internal static IReadOnlyList<FriendRow> OnlineRows(IEnumerable<FriendRow> rows)
        => [.. rows.Where(row => row.Kind == FriendRowKind.FriendSession)];

    private static IEnumerable<FriendRow> SessionsOf(IEnumerable<FriendRow> rows, string friendId)
        => rows.Where(row => row.Kind == FriendRowKind.FriendSession && row.TargetId == friendId);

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
                return new RowActionResult(RowActionKind.NoChange);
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

    public const int PageCardWidth = 8;

    internal static OwnedBuildplate[] ComposeScreen(IReadOnlyList<FriendRow> rows, Func<FriendRow, FriendPlate?> plateOf, long now, bool page = false)
        => [.. rows.Select((row, index) =>
        {
            FriendPlate? plate = plateOf(row);
            OwnedBuildplate card = ToOwnedBuildplate(row, index, plate?.Model ?? "", now - index * 1000L);
            if (page && row.Kind == FriendRowKind.FriendSession)
            {
                return card with { Model = "", Dimension = new Dimension(PageCardWidth, SessionKindCode(row.Session)) };
            }

            if (row.Kind != FriendRowKind.FriendSession)
            {
                card = card with { Dimension = new Dimension(PageCardWidth, KindCode(row.Kind)) };
                return plate is null ? card : card with { Offset = new Offset(0, plate.Offset, 0), BlocksPerMeter = plate.Scale };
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
            FriendRowKind.Profile => 5,
            FriendRowKind.RemoveFriend => 6,
            FriendRowKind.BackToFriends => 7,
            FriendRowKind.ConfirmRemove => 8,
            FriendRowKind.SearchCard => 11,
            FriendRowKind.NoResults => 12,
            FriendRowKind.SearchLimited => 13,
            FriendRowKind.Found => 14,
            _ => 0,
        };

    internal static int SessionKindCode(FriendSession? session)
        => session?.Kind == FriendSessionKind.Adventure ? AdventureSessionKind : BuildplateSessionKind;

    public const int BuildplateSessionKind = 9;
    public const int AdventureSessionKind = 10;

    internal static bool ShowsFace(FriendRowKind kind)
        => kind is FriendRowKind.InviteIn or FriendRowKind.Friend or FriendRowKind.Player or FriendRowKind.Found or FriendRowKind.InviteOut or FriendRowKind.Profile or FriendRowKind.ConfirmRemove;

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
